using System.Globalization;
using System.Text.Json;

namespace SparkXPrintConsole
{
    // The history of the prints: the stored one, the one of the printer and how they become a single one
    public static partial class PrinterService
    {
        public const string HistoryFile = "history_cache.json";
        private const int HistoryPageSize = 100;
        private const double FirstValidTime = JobIdentity.FirstValidTime;
        private const double ResumeToleranceSec = 120;
        private const double PartialPrintRatio = 0.9;

        /// <summary>The stored history, empty at the first start. Fails when its file is damaged, or cannot be read.</summary>
        public static List<PrintJob> LoadHistory()
        {
            var json = UserData.Read(HistoryFile);
            if (json == null) return new();

            var jobs = JsonSerializer.Deserialize<List<PrintJob>>(json) ?? new();
            // Only once: a second conversion would start from the values rounded by the first one
            if (!json.Contains("\"details_version\"")) jobs.ForEach(CompleteOldDetails);
            return jobs;
        }

        /// <summary>
        /// Brings up to date the details stored by the first versions. The plan of the slicer, that they did not
        /// store, comes from the usage.
        /// </summary>
        private static void CompleteOldDetails(PrintJob job)
        {
            job.UsageRecorded = job.FilamentG > 0 || job.PrintDuration > 0 || job.EndTime != NotAvailable;
            if (!job.HasDetails)
            {
                // Typical values were in the place of the ones that could not be read
                job.Filaments = new List<FilamentColorInfo>();
                job.FilamentName = job.FilamentType = job.Slicer = job.PrintProfile = job.PrinterProfile =
                    job.NozzleDiameter = job.BedType = job.SupportType = job.IroningType = NotAvailable;
                return;
            }

            if (job.Status == "completed") job.PlannedG = job.FilamentG;
            // The length can leave out the purge of the colors, or the excluded objects: only a weight that a filament can have
            var gramsPerMeter = job.FilamentMm > 0 ? job.FilamentG / job.FilamentMm * 1000.0 : 0;
            if (gramsPerMeter is > 2.0 and < 3.5) job.GramsPerMeter = gramsPerMeter;

            var isUsed = job.Filaments.Any(slot => slot.UsedG > 0);
            foreach (var slot in job.Filaments) slot.PlannedG = isUsed ? slot.UsedG : slot.Pct;

            job.Slicer = CleanSlicerName(job.Slicer);
            job.LayerHeight = TrimZeros(job.LayerHeight);
            job.FirstLayerHeight = TrimZeros(job.FirstLayerHeight);
            job.FanSpeed = GcodeSettings.JoinSlotValues(job.FanSpeed, job.Filaments.Select(slot => slot.Index).ToList());
        }

        public static void SaveHistory(List<PrintJob> jobs) =>
            UserData.Write(HistoryFile, JsonSerializer.Serialize(jobs, FileFormat));

        /// <summary>
        /// Reads the history again, newest first. A known job keeps its details: the file it printed may have been
        /// deleted, or replaced by another one with the same name. The ones that the printer no longer has stay, as archived.
        /// </summary>
        public static async Task<List<PrintJob>> SyncHistoryAsync(
            string ip, int port, double costPerKg, IReadOnlyCollection<PrintJob> knownJobs)
        {
            var baseUrl = $"http://{ip}:{port}";
            var records = await FetchHistoryJobsAsync(baseUrl);
            var runningJobId = await FindRunningJobIdAsync(baseUrl, records);

            var identities = records.Select(GetIdentity).ToDictionary(identity => identity.JobId);
            bool IsOnPrinter(PrintJob job) => identities.TryGetValue(job.JobId, out var identity) && job.Identity.IsStill(identity);
            var knownById = knownJobs.Where(IsOnPrinter).ToLookup(job => job.JobId);
            PrintJob? FindKnownJob(JsonElement record) => knownById[GetString(record, "job_id")].FirstOrDefault();
            var archivedJobs = knownJobs.Where(job => !IsOnPrinter(job)).ToList();

            var filesToRead = records
                .Where(record => FindKnownJob(record)?.DetailsVersion != DetailsVersion)
                .Select(record => GetString(record, "filename"))
                .Where(filename => filename.Length > 0)
                .ToHashSet();
            var fileSizes = filesToRead.Count > 0 || archivedJobs.Count > 0 ? await FetchFileSizesAsync(baseUrl) : new();
            var readFiles = await ReadFilesAsync(ip, port, filesToRead, fileSizes.Keys);

            var resumedJobs = FindResumedJobs(records);
            KeepArchivedLinks(resumedJobs, knownJobs.Where(IsOnPrinter).ToList(), archivedJobs);

            var breakdownCache = LoadFeatureBreakdownCache();
            var jobs = records.Select(record =>
            {
                var known = FindKnownJob(record);
                var read = readFiles.GetValueOrDefault(GetString(record, "filename"));
                // A failed reading still tells something about a job without details
                var isReadBetter = known?.DetailsVersion != DetailsVersion &&
                    (read?.DetailsVersion == DetailsVersion || known is not { HasDetails: true });

                var job = ((isReadBetter ? read ?? known : known) ?? new PrintJob()).Copy();
                job.Key = known?.Key ?? PrintJob.NewKey();
                ApplyRecord(job, record, runningJobId, resumedJobs, costPerKg, breakdownCache);
                return job;
            });
            return jobs
                .Concat(archivedJobs.Select(job => ArchiveJob(job, fileSizes, costPerKg, breakdownCache)))
                .OrderByDescending(job => job.Timestamp)
                .ToList();
        }

        /// <summary>A job that the printer no longer has in its history. Its file may still be there.</summary>
        private static PrintJob ArchiveJob(
            PrintJob known, Dictionary<string, double> fileSizes, double costPerKg,
            Dictionary<string, FeatureBreakdownPercentCache> breakdownCache)
        {
            var job = known.Copy();
            job.IsArchived = true;
            job.ProjectName = GetProjectName(job.Filename);
            if (job.Status == "in_progress")
            {
                job.Status = "interrupted"; // Nobody can tell how it ended
                job.StatusLabel = GetStatusLabel(job.Status);
            }

            // Another file can have the same name
            job.FileExists = fileSizes.TryGetValue(job.Filename, out var size) &&
                (job.FileSizeMb == NotAvailable || job.FileSizeMb == FormatMegabytes((long)size));
            SetUsage(job, job.FilamentG, job.FilamentMm / 1000.0, costPerKg, breakdownCache);
            return job;
        }

        /// <summary>
        /// Of a print and the one that resumes it, the printer may have lost only one. Without their link the time and the
        /// filament of the first would be counted twice.
        /// </summary>
        private static void KeepArchivedLinks(
            Dictionary<string, string> resumedJobs, List<PrintJob> jobsOnPrinter, List<PrintJob> archivedJobs)
        {
            var idsOnPrinter = jobsOnPrinter.Select(job => job.JobId).ToHashSet();
            var archivedIds = archivedJobs.Select(job => job.JobId).ToHashSet();
            foreach (var job in jobsOnPrinter)
            {
                // It continues that one even after the user deletes it
                if (job.Resumes != null && !idsOnPrinter.Contains(job.Resumes)) resumedJobs[job.JobId] = job.Resumes;
                if (job.ResumedBy != null && archivedIds.Contains(job.ResumedBy)) resumedJobs[job.ResumedBy] = job.JobId;
            }
        }

        /// <summary>Reads the whole print history page by page, newest first.</summary>
        private static async Task<List<JsonElement>> FetchHistoryJobsAsync(string baseUrl)
        {
            var jobs = new List<JsonElement>();
            var seenIds = new HashSet<string>();
            var start = 0;
            while (true)
            {
                var json = await GetStringAsync($"{baseUrl}/server/history/list?limit={HistoryPageSize}&start={start}", ReadTimeout);
                using var doc = JsonDocument.Parse(json);
                var page = doc.RootElement.GetProperty("result").GetProperty("jobs");

                // A print that starts meanwhile shifts the pages, so records can come back twice
                var newJobs = page.EnumerateArray()
                    .Where(j => seenIds.Add(GetString(j, "job_id")))
                    .Select(j => j.Clone())
                    .ToList();
                if (newJobs.Count == 0) return jobs;

                jobs.AddRange(newJobs);
                start += page.GetArrayLength();
            }
        }

        /// <summary>
        /// ID of the job being printed, or of the one that has just ended: the printer closes its record a little later.
        /// Records left "in_progress" by a power cut do not count: the printer is then in "standby".
        /// </summary>
        private static async Task<string?> FindRunningJobIdAsync(string baseUrl, List<JsonElement> jobs)
        {
            if (jobs.Count == 0) return null;

            // The IDs always grow, while the clock of the printer can be wrong until it reaches the network
            var latest = jobs.MaxBy(j => long.TryParse(GetString(j, "job_id"), NumberStyles.HexNumber, null, out var number) ? number : 0);
            if (GetString(latest, "status") != "in_progress") return null;

            var latestId = GetString(latest, "job_id");
            try
            {
                var json = await GetStringAsync($"{baseUrl}/printer/objects/query?print_stats", LiveTimeout);
                using var doc = JsonDocument.Parse(json);
                var printStats = doc.RootElement.GetProperty("result").GetProperty("status").GetProperty("print_stats");
                if (GetString(printStats, "state") is not ("printing" or "paused" or "complete" or "cancelled" or "error")) return null;

                var activeFile = Path.GetFileName(GetString(printStats, "filename"));
                var latestFile = Path.GetFileName(GetString(latest, "filename"));
                return activeFile.Length == 0 || activeFile == latestFile ? latestId : null;
            }
            catch
            {
                return latestId;
            }
        }

        /// <summary>
        /// Start and end of a job, 0 when unknown. A print can start before the printer knows the time: its start then
        /// comes from the end.
        /// </summary>
        private static (double start, double end) GetJobTimes(JsonElement record)
        {
            var start = GetNumber(record, "start_time");
            var end = GetNumber(record, "end_time");
            if (end < FirstValidTime) end = 0;
            if (start < FirstValidTime) start = end > 0 ? end - GetNumber(record, "total_duration") : 0;
            return (start, end);
        }

        private static JobIdentity GetIdentity(JsonElement record) =>
            new(GetString(record, "job_id"), GetString(record, "filename"), GetJobTimes(record).start);

        /// <summary>
        /// Prints resumed after a power cut or a shutdown: ID of the interrupted job by ID of the one that continues it.
        /// The printer opens a new record, whose time and filament include those of the interrupted job. What gives it
        /// away is a duration longer than the time between its start and its end.
        /// </summary>
        private static Dictionary<string, string> FindResumedJobs(List<JsonElement> records)
        {
            var resumedJobs = new Dictionary<string, string>();
            var nextStart = 0.0;
            foreach (var (record, previous) in records.Zip(records.Skip(1)))
            {
                var (start, end) = GetJobTimes(record);
                // A job that was never closed was over when the next one started
                if (end == 0) end = nextStart;
                nextStart = start;

                var isTooLong = start > 0 && end > start && GetNumber(record, "total_duration") > end - start + ResumeToleranceSec;
                var isSameFile = GetString(record, "filename") == GetString(previous, "filename");
                if (isTooLong && isSameFile && GetString(previous, "status") != "completed")
                {
                    resumedJobs[GetString(record, "job_id")] = GetString(previous, "job_id");
                }
            }
            return resumedJobs;
        }

        /// <summary>Completes the details of a file with what the history tells about one of its prints.</summary>
        private static void ApplyRecord(
            PrintJob job, JsonElement record, string? runningJobId, Dictionary<string, string> resumedJobs,
            double costPerKg, Dictionary<string, FeatureBreakdownPercentCache> breakdownCache)
        {
            var (startTime, endTime) = GetJobTimes(record);

            job.IsArchived = false;
            job.JobId = GetString(record, "job_id");
            job.Resumes = resumedJobs.GetValueOrDefault(job.JobId);
            job.ResumedBy = resumedJobs.FirstOrDefault(pair => pair.Value == job.JobId).Key;
            // The time and the filament of a job continued by another one are counted there
            double GetUsage(string name) => job.ResumedBy == null ? GetNumber(record, name) : 0;

            job.Filename = GetString(record, "filename");
            job.FileExists = GetValue(record, "exists").ValueKind != JsonValueKind.False;
            job.ProjectName = GetProjectName(job.Filename);
            job.Status = GetString(record, "status");
            if (job.Status == "in_progress" && job.JobId != runningJobId) job.Status = "interrupted";
            job.StatusLabel = GetStatusLabel(job.Status);
            job.StartTime = FormatTimestamp(startTime);
            job.EndTime = FormatTimestamp(endTime);
            job.Timestamp = startTime;
            job.PrintDuration = GetUsage("print_duration");
            job.PrintDurationStr = FormatDuration(job.PrintDuration);
            job.TotalDuration = GetUsage("total_duration");
            job.TotalDurationStr = FormatDuration(job.TotalDuration);

            // A print stopped before the first extrusion can log only its initial retraction
            var extrudedMm = Math.Max(GetUsage("filament_used"), 0.0);
            job.FilamentMm = Math.Round(extrudedMm, 1);
            job.FilamentM = Math.Round(extrudedMm / 1000.0, 2);

            // Completed prints follow the slicer weight, the others only what was really extruded
            var extrudedG = extrudedMm / 1000.0 * job.GramsPerMeter;
            var isWhole = job.Status == "completed" && !HasExcludedObjects(job, extrudedG);
            var usedG = isWhole && job.PlannedG > 0 ? job.PlannedG : extrudedG;
            SetUsage(job, usedG, extrudedMm / 1000.0, costPerKg, breakdownCache);

            job.DeltaPct = null;
            job.DeltaStr = "";
            if (isWhole && job.PrintDuration > 10 && ParseTimeStrToSeconds(job.TimeEstStr) is { } estimatedSec)
            {
                var delta = (job.PrintDuration - estimatedSec) / estimatedSec * 100.0;
                job.DeltaPct = delta;
                job.DeltaStr = delta.ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture) + "%"; // Never "-0.0%"
            }
            // A record without end time was never closed: its zeros are missing data, not real values
            job.UsageRecorded = job.FilamentG > 0 || job.PrintDuration > 0 || GetUsage("end_time") > 0;
        }

        /// <summary>
        /// The history does not tell whether some objects were excluded during a print. Both its filament and its time
        /// are then well below the plan. One of them is not enough: the purge of the colors can be missing from the
        /// filament, a higher speed shortens the time.
        /// </summary>
        private static bool HasExcludedObjects(PrintJob job, double extrudedG) =>
            extrudedG > 0 && extrudedG < job.PlannedG * PartialPrintRatio &&
            job.PrintDuration < ParseTimeStrToSeconds(job.TimeEstStr) * PartialPrintRatio;

        /// <summary>
        /// Sets weight and cost of a job, split among slots and features in the proportions of the whole file:
        /// an interrupted job consumed only a share of it.
        /// </summary>
        private static void SetUsage(
            PrintJob job, double usedG, double usedM, double costPerKg,
            Dictionary<string, FeatureBreakdownPercentCache> breakdownCache)
        {
            job.FilamentG = Math.Round(usedG, 2);
            job.FilamentCostEur = Math.Round(job.FilamentG * costPerKg / 1000.0, 2);

            // New objects: the copies of a job share the old ones
            var plannedG = job.Filaments.Sum(slot => slot.PlannedG);
            job.Filaments = job.Filaments.Select(slot =>
            {
                var share = plannedG > 0 ? slot.PlannedG / plannedG : 1.0 / job.Filaments.Count;
                return new FilamentColorInfo
                {
                    Index = slot.Index,
                    ColorHex = slot.ColorHex,
                    Name = slot.Name,
                    Type = slot.Type,
                    PlannedG = slot.PlannedG,
                    UsedG = Math.Round(job.FilamentG * share, 2),
                    UsedM = Math.Round(usedM * share, 2),
                    CostEur = Math.Round(job.FilamentG * share * costPerKg / 1000.0, 2),
                    Pct = Math.Round(share * 100.0, 1)
                };
            }).ToList();

            var percentages = FindCachedBreakdown(job, breakdownCache);
            if (percentages == null && job.Breakdown != null)
            {
                percentages = new FeatureBreakdownPercentCache
                {
                    ModelPct = job.Breakdown.ModelPct,
                    SupportPct = job.Breakdown.SupportPct,
                    PrimeTowerPct = job.Breakdown.PrimeTowerPct,
                    BrimPct = job.Breakdown.BrimPct
                };
            }
            job.Breakdown = percentages == null ? null : BuildBreakdown(percentages, job.FilamentG, costPerKg);
        }

        private static string GetStatusLabel(string status) => status switch
        {
            "completed" => "Completata",
            "cancelled" => "Annullata",
            "in_progress" => "In corso",
            "interrupted" => "Interrotta",
            "error" => "Errore",
            "klippy_shutdown" => "Arresto Klipper",
            "klippy_disconnect" => "Disconnessa",
            "server_exit" => "Interrotta",
            "" => "Sconosciuto",
            _ => char.ToUpperInvariant(status[0]) + status[1..].Replace('_', ' ')
        };
    }
}
