using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;

namespace SparkXPrintConsole
{
    // The live status: what the printer is doing now, and when it will have finished
    public static partial class PrinterService
    {
        private const double ProgressToTellPace = 0.05;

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
    }
}
