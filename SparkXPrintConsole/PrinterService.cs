using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SparkXPrintConsole
{
    public class PrinterService
    {
        /// <summary>To be raised when the reading of the files changes: the stored details are then read again.</summary>
        private const int DetailsVersion = 1;

        private const int HistoryPageSize = 100;
        private const int ParallelFileReads = 8;
        private const int HeadBytes = 128 * 1024; // The largest thumbnails end after the first 50 KB
        private const int TailBytes = 160 * 1024;
        private const string NotAvailable = "N/D";
        private const double FirstValidTime = JobIdentity.FirstValidTime;
        private const double ProgressToTellPace = 0.05;
        private const double ResumeToleranceSec = 120;
        private const double PartialPrintRatio = 0.9;

        /// <summary>Of the texts of the console, whatever the language of Windows.</summary>
        public static readonly CultureInfo Italian = CultureInfo.GetCultureInfo("it-IT");

        private const string MaterialGrade = @"(?:-(?:CF|GF|AERO|AMS|HF|HS|HT|ESD|FR|S)\d*)?";

        /// <summary>
        /// What the slicer adds to the name of a project: the material and the expected time. The time can be missing only
        /// after the common materials: the others look like a word of the user, as in "supporto_pc".
        /// </summary>
        private static readonly Regex SlicerSuffix = new(
            "_(?:" +
            $"(?:PLA|PETG|ABS|TPU|ASA){MaterialGrade}(?:_[0-9dhms]+)?|" +
            $@"(?:PA\d*|PAHT|PC|PP|PE|PET|PPS|PPA|PVA|HIPS|PCTG|PVB|BVOH|EVA|PHA|FLEX){MaterialGrade}_(?:\d+[dhms])+" +
            ")$",
            RegexOptions.IgnoreCase);

        private static readonly TimeSpan LiveTimeout = TimeSpan.FromSeconds(4);
        private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(10);
        private static readonly TimeSpan PrintStartTimeout = TimeSpan.FromSeconds(30);
        private static readonly TimeSpan WholeFileTimeout = TimeSpan.FromMinutes(10);
        private static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };

        public const string HistoryFile = "history_cache.json";
        private const string BreakdownCacheFile = "feature_breakdown_cache.json";
        private static readonly JsonSerializerOptions FileFormat = new() { WriteIndented = true };
        private static readonly object BreakdownCacheLock = new();
        private static readonly ConcurrentDictionary<string, PrintJob> ActiveFiles = new();
        private static readonly ConcurrentDictionary<string, bool> ActiveFileRequests = new();

        public static async Task<LivePrinterStatus> GetLiveStatusAsync(string ip, int port, double costPerKg)
        {
            try
            {
                var json = await GetStringAsync(
                    $"http://{ip}:{port}/printer/objects/query?print_stats&extruder&heater_bed&virtual_sdcard&idle_timeout&display_status",
                    LiveTimeout);
                using var doc = JsonDocument.Parse(json);
                return ReadLiveStatus(ip, port, costPerKg, doc.RootElement.GetProperty("result").GetProperty("status"));
            }
            catch
            {
                return new LivePrinterStatus { State = "offline", StateLabel = "Disconnessa" };
            }
        }

        private static LivePrinterStatus ReadLiveStatus(string ip, int port, double costPerKg, JsonElement objects)
        {
            var printStats = GetValue(objects, "print_stats");
            var layers = GetValue(printStats, "info");
            var sdCard = GetValue(objects, "virtual_sdcard");
            var display = GetValue(objects, "display_status");
            var extruder = GetValue(objects, "extruder");
            var bed = GetValue(objects, "heater_bed");
            var idle = GetValue(objects, "idle_timeout");

            var filename = GetString(printStats, "filename");
            if (filename.Length == 0) filename = Path.GetFileName(GetString(sdCard, "file_path"));

            var status = new LivePrinterStatus
            {
                IsConnected = true,
                Filename = filename,
                ProjectName = CleanProjectName(filename),
                PrintDurationSec = GetNumber(printStats, "print_duration"),
                ProgressPct = Math.Round(Math.Max(GetNumber(sdCard, "progress"), GetNumber(display, "progress")) * 100.0, 1),
                CurrentLayer = (int)Math.Max(GetNumber(layers, "current_layer"), GetNumber(sdCard, "layer")),
                TotalLayers = (int)Math.Max(GetNumber(layers, "total_layer"), GetNumber(sdCard, "layer_count")),
                CurrentZ = Math.Round(GetNumber(printStats, "z_pos"), 2),
                NozzleTemp = Math.Round(GetNumber(extruder, "temperature"), 1),
                NozzleTarget = Math.Round(GetNumber(extruder, "target"), 1),
                BedTemp = Math.Round(GetNumber(bed, "temperature"), 1),
                BedTarget = Math.Round(GetNumber(bed, "target"), 1)
            };

            var isHeating = status.NozzleTarget > 0 || status.BedTarget > 0;
            var isPreparing = GetString(idle, "state") == "Printing" ||
                GetValue(sdCard, "is_active").ValueKind == JsonValueKind.True ||
                (isHeating && filename.Length > 0);
            (status.State, status.StateLabel) = GetString(printStats, "state").ToLowerInvariant() switch
            {
                "printing" => ("printing", "In Stampa"),
                "paused" => ("paused", "In Pausa"),
                "standby" when isPreparing => ("preparing", "In Preparazione / Riscaldamento"),
                "complete" => ("completed", "Completata"),
                "cancelled" => ("cancelled", "Annullata"),
                "error" => ("error", "Errore"),
                _ => ("ready", "Pronta")
            };
            status.IsPrinting = status.State is "printing" or "paused" or "preparing";

            if (status.State == "preparing" && status.PrintDurationSec <= 0) status.PrintDurationSec = GetNumber(idle, "printing_time");
            status.PrintDurationStr = FormatDuration(status.PrintDurationSec);

            // The next print can use another file with the same name
            if (!status.IsPrinting) ActiveFiles.Clear();
            var file = status.IsPrinting ? GetActiveFile(ip, port, filename) : null;

            var extrudedM = Math.Max(GetNumber(printStats, "filament_used"), 0.0) / 1000.0;
            status.FilamentUsedM = Math.Round(extrudedM, 2);
            status.FilamentUsedG = Math.Round(extrudedM * (file?.GramsPerMeter ?? PrintJob.DefaultGramsPerMeter), 1);
            if (file != null) ApplyPlan(status, file, costPerKg);

            // The display follows the time, when the slicer writes it in the file, and the card only the bytes that were read
            var displayProgress = GetNumber(display, "progress");
            if (status.PrintingFile.Length > 0) SetTimeLeft(status, displayProgress > 0 ? displayProgress : GetNumber(sdCard, "progress"));
            return status;
        }

        /// <summary>Adds the plan of the slicer for the whole file, next to what was extruded up to now.</summary>
        private static void ApplyPlan(LivePrinterStatus status, PrintJob file, double costPerKg)
        {
            var plan = file.Copy();
            SetUsage(plan, file.PlannedG, file.PlannedG / file.GramsPerMeter, costPerKg, LoadFeatureBreakdownCache());
            status.Filaments = plan.Filaments;
            status.IsMulticolor = plan.IsMulticolor;
            status.FilamentChanges = plan.FilamentChanges;
            status.Breakdown = plan.Breakdown;
            status.Thumbnail = plan.Thumbnail;
            status.TimeEstStr = plan.TimeEstStr;
            if (status.TotalLayers == 0 && int.TryParse(plan.TotalLayers, out var plannedLayers)) status.TotalLayers = plannedLayers;
        }

        private static void SetTimeLeft(LivePrinterStatus status, double progress)
        {
            if (EstimateRemainingSec(progress, status.PrintDurationSec, ParseTimeStrToSeconds(status.TimeEstStr)) is not { } remainingSec) return;

            status.RemainingSec = Math.Round(remainingSec);
            status.RemainingStr = FormatDuration(remainingSec);
            // Nobody knows when a paused print will go on
            if (status.State == "printing") status.EndTimeStr = FormatEndTime(DateTime.Now, remainingSec);
        }

        /// <summary>
        /// Time left of a print. The slicer tells (1 - progress) * its estimate, the pace up to now tells
        /// elapsed * (1 - progress) / progress. The estimates miss even by half, while the pace means little at the
        /// beginning: this is their average, where the pace weighs as much as the progress.
        /// </summary>
        private static double? EstimateRemainingSec(double progress, double elapsedSec, int? slicerSec)
        {
            var left = Math.Clamp(1.0 - progress, 0.0, 1.0);
            if (left == 0.0) return 0.0;
            if (slicerSec != null) return left * (elapsedSec + left * slicerSec.Value);
            return progress >= ProgressToTellPace ? elapsedSec * left / progress : null;
        }

        /// <summary>"17:45" for today, then "domani alle 03:10" and "giovedì 24 alle 09:10".</summary>
        private static string FormatEndTime(DateTime now, double remainingSec)
        {
            var end = now.AddSeconds(remainingSec);
            var time = end.ToString("HH:mm", CultureInfo.InvariantCulture);
            return (end.Date - now.Date).Days switch
            {
                0 => time,
                1 => $"domani alle {time}",
                _ => $"{end.ToString("dddd d", Italian)} alle {time}"
            };
        }

        /// <summary>Details of the file being printed, null until they are read: the polls do not wait for them.</summary>
        private static PrintJob? GetActiveFile(string ip, int port, string filename)
        {
            if (ActiveFiles.TryGetValue(filename, out var file)) return file;

            if (filename.Length > 0 && ActiveFileRequests.TryAdd(filename, true))
            {
                // A failed reading is repeated by the next polls
                _ = Task.Run(async () =>
                {
                    try
                    {
                        var details = await ReadFileDetailsAsync(ip, port, filename);
                        if (details.DetailsVersion == DetailsVersion) ActiveFiles[filename] = details;
                    }
                    finally
                    {
                        ActiveFileRequests.TryRemove(filename, out _);
                    }
                });
            }
            return null;
        }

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

        /// <summary>Sizes in bytes of the files on the printer, by path.</summary>
        private static async Task<Dictionary<string, double>> FetchFileSizesAsync(string baseUrl)
        {
            var json = await GetStringAsync($"{baseUrl}/server/files/list?root=gcodes", ReadTimeout);
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.GetProperty("result").EnumerateArray()
                .DistinctBy(file => GetString(file, "path"))
                .ToDictionary(file => GetString(file, "path"), file => GetNumber(file, "size"));
        }

        /// <summary>Reads the details of the files, leaving out those that are no longer on the printer.</summary>
        private static async Task<IReadOnlyDictionary<string, PrintJob>> ReadFilesAsync(
            string ip, int port, HashSet<string> filenames, IReadOnlyCollection<string> pathsOnPrinter)
        {
            var details = new ConcurrentDictionary<string, PrintJob>();
            var paths = pathsOnPrinter.ToHashSet();
            var pathsByName = paths.DistinctBy(path => Path.GetFileName(path)).ToDictionary(path => Path.GetFileName(path));

            var options = new ParallelOptions { MaxDegreeOfParallelism = ParallelFileReads };
            await Parallel.ForEachAsync(filenames, options, async (filename, _) =>
            {
                // A file moved to another folder is still known by its name
                var path = paths.Contains(filename) ? filename : pathsByName.GetValueOrDefault(Path.GetFileName(filename));
                if (path != null) details[filename] = await ReadFileDetailsAsync(ip, port, path);
            });
            return details;
        }

        /// <summary>Reads only the head and the tail of a G-Code. What a failed reading misses is "N/D".</summary>
        private static async Task<PrintJob> ReadFileDetailsAsync(string ip, int port, string path)
        {
            var url = GetFileUrl(ip, port, path);
            var details = new PrintJob();
            try
            {
                var (head, size) = await ReadRangeAsync(url, 0, HeadBytes - 1);
                DescribeHead(details, head, size);

                var (tail, _) = await ReadRangeAsync(url, Math.Max(0, size - TailBytes), size);
                DescribeTail(details, new GcodeSettings(tail));
                details.DetailsVersion = DetailsVersion;
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException) { }
            return details;
        }

        private static void DescribeHead(PrintJob details, string head, long size)
        {
            details.FileSizeMb = FormatMegabytes(size);

            var thumbnail = Regex.Matches(head, @";\s*thumbnail begin\s+(\d+)x\d+\s+\d+\s*\n((?:;[^\n]*\n)+?);\s*thumbnail end")
                .MaxBy(match => int.Parse(match.Groups[1].Value));
            if (thumbnail != null)
            {
                details.Thumbnail = "data:image/png;base64," + Regex.Replace(thumbnail.Groups[2].Value, "[^A-Za-z0-9+/=]", "");
            }

            var slicer = Regex.Match(head, @";\s*generated by\s+([^\n]+)");
            if (slicer.Success) details.Slicer = CleanSlicerName(slicer.Groups[1].Value);

            var layers = Regex.Match(head, @";\s*total layer number:\s*(\d+)");
            if (layers.Success) details.TotalLayers = layers.Groups[1].Value;

            var maxZ = Regex.Match(head, @";\s*max_z_height:\s*([\d.]+)");
            if (maxZ.Success) details.MaxZ = TrimZeros(maxZ.Groups[1].Value);
        }

        private static void DescribeTail(PrintJob details, GcodeSettings settings)
        {
            DescribeFilaments(details, settings);
            var slots = details.Filaments.Select(slot => slot.Index).ToList();

            details.TimeEstStr = settings.Get("estimated printing time (normal mode)", "estimated printing time (silent mode)");
            details.PrintProfile = settings.Get("print_settings_id");
            details.PrinterProfile = settings.Get("printer_settings_id");
            details.NozzleDiameter = settings.GetForSlots(new[] { 0 }, "nozzle_diameter");
            details.LayerHeight = TrimZeros(settings.Get("layer_height"));
            details.FirstLayerHeight = TrimZeros(settings.Get("first_layer_height", "initial_layer_print_height"));
            details.InfillDensity = settings.Get("sparse_infill_density");
            details.InfillPattern = settings.Get("sparse_infill_pattern");
            details.WallLoops = settings.Get("wall_loops");
            details.OuterWallSpeed = settings.Get("outer_wall_speed");
            details.InnerWallSpeed = settings.Get("inner_wall_speed");
            details.InfillSpeed = settings.Get("sparse_infill_speed");
            details.TravelSpeed = settings.Get("travel_speed");
            details.SeamPosition = settings.Get("seam_position");
            details.FanSpeed = settings.GetForSlots(slots, "fan_max_speed");
            details.NozzleTemp = settings.GetForSlots(slots, "nozzle_temperature");
            details.FirstLayerNozzleTemp = settings.GetForSlots(slots, "nozzle_temperature_initial_layer", "first_layer_temperature");

            details.BedType = settings.Get("curr_bed_type");
            var plate = GetPlateSetting(details.BedType);
            details.BedTemp = settings.GetForSlots(slots, plate, "bed_temperature");
            details.FirstLayerBedTemp = settings.GetForSlots(slots, $"{plate}_initial_layer", "first_layer_bed_temperature");

            details.IroningType = settings.Get("ironing_type");
            details.HasIroning = details.IroningType is not (NotAvailable or "no ironing" or "none");
            details.BrimType = settings.Get("brim_type");
            details.BrimWidth = settings.Get("brim_width");

            var enableSupport = settings.Get("enable_support");
            details.SupportsEnabled = enableSupport == "1";
            details.SupportType = settings.Get("support_type");
            details.SupportLabel = enableSupport switch
            {
                NotAvailable => NotAvailable,
                "1" => details.SupportType.Contains("tree", StringComparison.OrdinalIgnoreCase) ? "Tree" : "Standard",
                _ => "Nessuno"
            };

            // These files need no analysis: there is nothing but the model
            var hasNoBrim = details.BrimType == "no_brim" || details.BrimWidth is "0" or NotAvailable;
            if (enableSupport == "0" && hasNoBrim && settings.Get("enable_prime_tower") != "1")
            {
                details.Breakdown = new PrintFeatureBreakdown { ModelPct = 100.0 };
            }
        }

        private static void DescribeFilaments(PrintJob details, GcodeSettings settings)
        {
            var grams = settings.GetNumbers("filament used [g]");
            var meters = settings.GetNumbers("filament used [mm]").Sum() / 1000.0;
            var types = settings.GetList("filament_type");
            var names = settings.GetList("filament_settings_id");
            var colors = settings.GetList("filament_colour", "default_filament_colour");

            // A single-color print can use any slot, not only the first
            var slots = Enumerable.Range(0, grams.Count).Where(slot => grams[slot] > 0.05).ToList();
            if (slots.Count == 0 && types.Count == 1) slots.Add(0);

            static string GetText(List<string> texts, int slot, string fallback) =>
                texts.ElementAtOrDefault(slot) is { Length: > 0 } text ? text : fallback;

            details.Filaments = slots.Select(slot => new FilamentColorInfo
            {
                Index = slot,
                ColorHex = GetText(colors, slot, FilamentColorInfo.UnknownColor),
                Name = GetText(names, slot, NotAvailable),
                Type = GetText(types, slot, NotAvailable),
                PlannedG = grams.ElementAtOrDefault(slot)
            }).ToList();
            details.IsMulticolor = slots.Count > 1;
            if (slots.Count > 0)
            {
                var slotNames = string.Join(", ", details.Filaments.Select(slot => slot.Name));
                details.FilamentName = details.IsMulticolor ? $"{slots.Count} Colori ({slotNames})" : slotNames;
                details.FilamentType = string.Join(", ", details.Filaments.Select(slot => slot.Type).Distinct());
            }

            var totalG = settings.GetNumbers("total filament used [g]").FirstOrDefault();
            details.PlannedG = totalG > 0 ? totalG : grams.Sum();
            if (grams.Sum() > 0 && meters > 0) details.GramsPerMeter = grams.Sum() / meters;
            details.FilamentChanges = (int)settings.GetNumbers("total filament change").FirstOrDefault();

            var costs = settings.GetNumbers("total filament cost");
            if (costs.Count == 0) costs = settings.GetNumbers("filament cost");
            details.SlicerCostEur = costs.Count > 0 ? Math.Round(costs.Sum(), 2) : null;
        }

        /// <summary>Name of the setting with the temperature of the plate in use.</summary>
        private static string GetPlateSetting(string bedType) => bedType switch
        {
            NotAvailable or "Textured PEI Plate" => "textured_plate_temp",
            "High Temp Plate" => "hot_plate_temp",
            "Engineering Plate" => "eng_plate_temp",
            _ => bedType.ToLowerInvariant().Replace(' ', '_') + "_temp"
        };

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

        /// <summary>Prints a file of the printer again. Fails when the printer refuses it.</summary>
        public static async Task StartReprintAsync(string ip, int port, string filename)
        {
            using var limit = new CancellationTokenSource(PrintStartTimeout);
            using var content = new StringContent(JsonSerializer.Serialize(new { filename }), Encoding.UTF8, "application/json");
            using var response = await Http.PostAsync($"http://{ip}:{port}/printer/print/start", content, limit.Token);
            response.EnsureSuccessStatusCode();
        }

        public static async Task DownloadGcodeAsync(string ip, int port, string filename, string targetLocalPath)
        {
            // An interrupted download must not look like a complete file
            var partialPath = targetLocalPath + ".part";
            try
            {
                using var limit = new CancellationTokenSource(WholeFileTimeout);
                using (var stream = await Http.GetStreamAsync(GetFileUrl(ip, port, filename), limit.Token))
                using (var fileStream = File.Create(partialPath))
                {
                    await stream.CopyToAsync(fileStream, limit.Token);
                }
                File.Move(partialPath, targetLocalPath, overwrite: true);
            }
            catch
            {
                File.Delete(partialPath);
                throw;
            }
        }

        private static Dictionary<string, FeatureBreakdownPercentCache> LoadFeatureBreakdownCache()
        {
            try
            {
                return ReadFeatureBreakdownCache();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return new(); // Every job has its own copy of what it needs
            }
        }

        private static Dictionary<string, FeatureBreakdownPercentCache> ReadFeatureBreakdownCache()
        {
            var json = UserData.Read(BreakdownCacheFile);
            try
            {
                return json == null ? new() : JsonSerializer.Deserialize<Dictionary<string, FeatureBreakdownPercentCache>>(json) ?? new();
            }
            catch (JsonException)
            {
                return new(); // The analyses can be made again
            }
        }

        private static void AddToFeatureBreakdownCache(string key, FeatureBreakdownPercentCache entry)
        {
            lock (BreakdownCacheLock)
            {
                try
                {
                    // Read again right before writing: another analysis may have ended in the meantime
                    var cache = ReadFeatureBreakdownCache();
                    cache[key] = entry;
                    UserData.Write(BreakdownCacheFile, JsonSerializer.Serialize(cache, FileFormat));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Without the other analyses this one must not take their place: only its job will remember it
                }
            }
        }

        private static FeatureBreakdownPercentCache? FindCachedBreakdown(
            PrintJob job, Dictionary<string, FeatureBreakdownPercentCache> cache)
        {
            if (!cache.TryGetValue(Path.GetFileName(job.Filename), out var entry)) return null;

            var isOtherFile = entry.FileSizeMb != null && job.FileSizeMb != NotAvailable && entry.FileSizeMb != job.FileSizeMb;
            return isOtherFile ? null : entry;
        }

        private static PrintFeatureBreakdown BuildBreakdown(FeatureBreakdownPercentCache percentages, double totalG, double costPerKg)
        {
            double GetGrams(double pct) => Math.Round(totalG * pct / 100.0, 1);
            double GetCost(double pct) => Math.Round(totalG * costPerKg / 1000.0 * pct / 100.0, 2);

            var breakdown = new PrintFeatureBreakdown
            {
                ModelG = GetGrams(percentages.ModelPct),
                ModelPct = Math.Round(percentages.ModelPct, 1),
                ModelCostEur = GetCost(percentages.ModelPct),
                SupportG = GetGrams(percentages.SupportPct),
                SupportPct = Math.Round(percentages.SupportPct, 1),
                SupportCostEur = GetCost(percentages.SupportPct),
                PrimeTowerG = GetGrams(percentages.PrimeTowerPct),
                PrimeTowerPct = Math.Round(percentages.PrimeTowerPct, 1),
                PrimeTowerCostEur = GetCost(percentages.PrimeTowerPct),
                BrimG = GetGrams(percentages.BrimPct),
                BrimPct = Math.Round(percentages.BrimPct, 1),
                BrimCostEur = GetCost(percentages.BrimPct)
            };
            breakdown.WasteTotalG = Math.Round(breakdown.SupportG + breakdown.PrimeTowerG + breakdown.BrimG, 1);
            breakdown.WasteTotalPct = Math.Round(breakdown.SupportPct + breakdown.PrimeTowerPct + breakdown.BrimPct, 1);
            breakdown.WasteTotalCostEur = Math.Round(breakdown.SupportCostEur + breakdown.PrimeTowerCostEur + breakdown.BrimCostEur, 2);
            return breakdown;
        }

        /// <summary>
        /// Splits the filament of a job among model, supports, tower and brim, reading its whole G-Code if needed.
        /// Null when that file is gone, or is no longer the one that was printed. Fails when the printer does not answer.
        /// </summary>
        public static async Task<PrintFeatureBreakdown?> ComputeFeatureBreakdownAsync(
            string ip, int port, PrintJob job, double costPerKg)
        {
            var percentages = FindCachedBreakdown(job, LoadFeatureBreakdownCache());
            if (percentages == null)
            {
                percentages = await AnalyzeExtrusionAsync(ip, port, job);
                if (percentages == null) return null;

                AddToFeatureBreakdownCache(Path.GetFileName(job.Filename), percentages);
            }
            return BuildBreakdown(percentages, job.FilamentG, costPerKg);
        }

        /// <summary>
        /// Follows the extruder through a G-Code: the E of a move is the length to extrude for some slicers, the position
        /// to reach for others.
        /// </summary>
        private sealed class ExtruderTracker
        {
            // Arcs (G2/G3) extrude too
            private static readonly Regex CommandRegex = new(
                @"^(M8[23]|G9[0-2]|G[0-3])(?![\d.])(?:[^;]*?\bE(-?\d*\.?\d+))?", RegexOptions.Compiled | RegexOptions.IgnoreCase);

            private bool _hasRelativeExtruder = true;
            private bool _hasRelativeAxes = false;
            private double _position = 0.0;

            /// <summary>
            /// Millimetres of filament extruded by a line. Those of a retraction are negative: the next recovery gives them back.
            /// </summary>
            public double Read(string line)
            {
                var command = CommandRegex.Match(line);
                if (!command.Success) return 0.0;

                switch (command.Groups[1].Value.ToUpperInvariant())
                {
                    case "M82": _hasRelativeExtruder = false; return 0.0;
                    case "M83": _hasRelativeExtruder = true; return 0.0;
                    case "G90": _hasRelativeAxes = false; return 0.0;
                    case "G91": _hasRelativeAxes = true; return 0.0;
                }

                if (!double.TryParse(command.Groups[2].Value, CultureInfo.InvariantCulture, out var value)) return 0.0;

                if (command.Groups[1].Value.EndsWith("92"))
                {
                    _position = value;
                    return 0.0;
                }

                // The printer moves the extruder like the axes after a G91, whatever M82 or M83 said
                var length = _hasRelativeExtruder || _hasRelativeAxes ? value : value - _position;
                _position += length;
                return length;
            }
        }

        private static async Task<FeatureBreakdownPercentCache?> AnalyzeExtrusionAsync(string ip, int port, PrintJob job)
        {
            using var limit = new CancellationTokenSource(WholeFileTimeout);
            using var resp = await Http.GetAsync(
                GetFileUrl(ip, port, job.Filename), HttpCompletionOption.ResponseHeadersRead, limit.Token);
            if (resp.StatusCode == HttpStatusCode.NotFound) return null;
            resp.EnsureSuccessStatusCode();

            var size = resp.Content.Headers.ContentLength;
            var fileSizeMb = size.HasValue ? FormatMegabytes(size.Value) : job.FileSizeMb;
            if (job.FileSizeMb != NotAvailable && job.FileSizeMb != fileSizeMb) return null;

            using var stream = await resp.Content.ReadAsStreamAsync(limit.Token);
            using var reader = new StreamReader(stream, Encoding.UTF8, false, 65536);

            var extruder = new ExtruderTracker();
            string currentFeature = "model";
            double mmModel = 0.0;
            double mmTower = 0.0;
            double mmSupport = 0.0;
            double mmBrim = 0.0;

            string? line;
            while ((line = await reader.ReadLineAsync(limit.Token)) != null)
            {
                var trimmed = line.Trim();
                if (trimmed.Length == 0) continue;

                if (trimmed.StartsWith(";TYPE:", StringComparison.OrdinalIgnoreCase))
                {
                    // PRIME-TOWER for Cura, Prime tower for the others
                    var feature = trimmed.Substring(6).Trim().ToLowerInvariant().Replace('-', ' ');
                    if (feature.Contains("prime tower") || feature.Contains("wipe tower"))
                        currentFeature = "tower";
                    else if (feature.Contains("support"))
                        currentFeature = "support";
                    else if (feature.Contains("brim") || feature.Contains("skirt"))
                        currentFeature = "brim";
                    else
                        currentFeature = "model";
                    continue;
                }

                if (trimmed.StartsWith(";"))
                {
                    if (trimmed.StartsWith("; filament used [", StringComparison.OrdinalIgnoreCase) ||
                        trimmed.StartsWith("; total filament used", StringComparison.OrdinalIgnoreCase))
                    {
                        break;
                    }
                    continue;
                }

                var length = extruder.Read(trimmed);
                if (Math.Abs(length) < 200.0)
                {
                    switch (currentFeature)
                    {
                        case "tower": mmTower += length; break;
                        case "support": mmSupport += length; break;
                        case "brim": mmBrim += length; break;
                        default: mmModel += length; break;
                    }
                }
            }

            // A retraction can fall under another feature than its recovery: tiny features must not go below zero
            mmModel = Math.Max(0.0, mmModel);
            mmTower = Math.Max(0.0, mmTower);
            mmSupport = Math.Max(0.0, mmSupport);
            mmBrim = Math.Max(0.0, mmBrim);

            double totalMm = mmModel + mmTower + mmSupport + mmBrim;
            if (totalMm <= 0) return null;

            return new FeatureBreakdownPercentCache
            {
                ModelPct = Math.Round((mmModel / totalMm) * 100.0, 1),
                SupportPct = Math.Round((mmSupport / totalMm) * 100.0, 1),
                PrimeTowerPct = Math.Round((mmTower / totalMm) * 100.0, 1),
                BrimPct = Math.Round((mmBrim / totalMm) * 100.0, 1),
                FileSizeMb = fileSizeMb == NotAvailable ? null : fileSizeMb
            };
        }

        private static async Task<string> GetStringAsync(string url, TimeSpan timeout)
        {
            using var limit = new CancellationTokenSource(timeout);
            return await Http.GetStringAsync(url, limit.Token);
        }

        /// <summary>Reads a part of a file, and the size of the whole file.</summary>
        private static async Task<(string text, long size)> ReadRangeAsync(string url, long first, long last)
        {
            using var limit = new CancellationTokenSource(ReadTimeout);
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Range = new RangeHeaderValue(first, last);
            using var response = await Http.SendAsync(request, limit.Token);
            response.EnsureSuccessStatusCode();

            var text = await response.Content.ReadAsStringAsync(limit.Token);
            return (text, response.Content.Headers.ContentRange?.Length ?? response.Content.Headers.ContentLength ?? 0);
        }

        private static string GetFileUrl(string ip, int port, string path) =>
            $"http://{ip}:{port}/server/files/gcodes/{Uri.EscapeDataString(path)}";

        private static JsonElement GetValue(JsonElement element, string name) =>
            element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) ? value : default;

        private static string GetString(JsonElement element, string name) => GetValue(element, name).ToString();

        private static double GetNumber(JsonElement element, string name)
        {
            var value = GetValue(element, name);
            return value.ValueKind == JsonValueKind.Number ? value.GetDouble() : 0.0;
        }

        private static string GetProjectName(string filename) =>
            filename.Length > 0 ? CleanProjectName(filename) : "File sconosciuto";

        private static string CleanProjectName(string filename)
        {
            var name = Path.GetFileName(filename);
            name = Regex.Replace(name, @"_plate_\d+\.gcode$", "", RegexOptions.IgnoreCase);
            name = Regex.Replace(name, @"\.gcode(?:\.3mf)?$", "", RegexOptions.IgnoreCase);
            name = SlicerSuffix.Replace(name, "");
            name = Regex.Replace(name, @"\.stl$", "", RegexOptions.IgnoreCase);
            name = name.Replace('_', ' ').Replace('+', ' ').Trim();
            return string.IsNullOrEmpty(name) ? Path.GetFileName(filename) : name;
        }

        private static int? ParseTimeStrToSeconds(string timeStr)
        {
            int total = 0;
            var dm = Regex.Match(timeStr, @"(\d+)\s*d");
            var hm = Regex.Match(timeStr, @"(\d+)\s*h");
            var mm = Regex.Match(timeStr, @"(\d+)\s*m");
            var sm = Regex.Match(timeStr, @"(\d+)\s*s");
            if (dm.Success) total += int.Parse(dm.Groups[1].Value) * 86400;
            if (hm.Success) total += int.Parse(hm.Groups[1].Value) * 3600;
            if (mm.Success) total += int.Parse(mm.Groups[1].Value) * 60;
            if (sm.Success) total += int.Parse(sm.Groups[1].Value);
            return total > 0 ? total : null;
        }

        private static string FormatDuration(double seconds)
        {
            if (seconds <= 0) return "0s";
            var sec = (int)seconds;
            var hours = sec / 3600;
            var minutes = (sec % 3600) / 60;
            var remSec = sec % 60;
            var list = new List<string>();
            if (hours > 0) list.Add($"{hours}h");
            if (minutes > 0 || hours > 0) list.Add($"{minutes}m");
            if (hours == 0 && minutes < 5) list.Add($"{remSec}s");
            return list.Count > 0 ? string.Join(" ", list) : "0s";
        }

        private static string FormatTimestamp(double seconds) => seconds > 0
            ? DateTimeOffset.FromUnixTimeSeconds((long)seconds).ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
            : NotAvailable;

        private static string FormatMegabytes(long bytes) => (bytes / (1024.0 * 1024.0)).ToString("F2", CultureInfo.InvariantCulture);

        /// <summary>"Creality_Print V7.3.2.6412 on 2026-12-21 at 05:42:19": the date is the one of the slicing.</summary>
        private static string CleanSlicerName(string text) =>
            Regex.Replace(text, @"\s+on\s+\d.*", "").Replace('_', ' ').Trim();

        /// <summary>"0.200" becomes "0.2". Whatever is not a number stays as it is.</summary>
        private static string TrimZeros(string number) =>
            double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
                ? value.ToString("0.###", CultureInfo.InvariantCulture)
                : number;

        /// <summary>The "; key = value" lines at the end of a G-Code: slicer statistics and settings.</summary>
        private class GcodeSettings
        {
            private readonly Dictionary<string, string> _values = new();

            public GcodeSettings(string tail)
            {
                foreach (var line in tail.Split('\n').Select(line => line.Trim()).Where(line => line.StartsWith(';')))
                {
                    var parts = line.TrimStart(';').Split('=', 2);
                    if (parts.Length == 2) _values[parts[0].Trim()] = parts[1].Trim().Trim('"');
                }
            }

            /// <summary>Value of the first setting that has one, or "N/D".</summary>
            public string Get(params string[] keys) =>
                keys.Select(key => _values.GetValueOrDefault(key)).FirstOrDefault(value => !string.IsNullOrEmpty(value)) ?? NotAvailable;

            /// <summary>Texts of the slots. The empty ones stay: every text belongs to the slot of its position.</summary>
            public List<string> GetList(params string[] keys) => Split(Get(keys), ';');

            /// <summary>Numbers of the slots, 0 where there is none.</summary>
            public List<double> GetNumbers(string key) => Split(Get(key), ',')
                .Select(text => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : 0.0)
                .ToList();

            /// <summary>Setting that can change with the slot: "210/240" when the slots in use do not agree.</summary>
            public string GetForSlots(IReadOnlyCollection<int> slots, params string[] keys) => JoinSlotValues(Get(keys), slots);

            public static string JoinSlotValues(string list, IReadOnlyCollection<int> slots)
            {
                var values = Split(list, ',');
                if (values.Count == 0) return NotAvailable;

                // A list shorter than the slots repeats its first value
                var usedValues = slots.Count > 0 ? slots.Select(slot => values[slot < values.Count ? slot : 0]) : values;
                return string.Join("/", usedValues.Distinct());
            }

            private static List<string> Split(string value, char separator) => value == NotAvailable
                ? new List<string>()
                : value.Split(separator).Select(text => text.Trim().Trim('"')).ToList();
        }
    }
}
