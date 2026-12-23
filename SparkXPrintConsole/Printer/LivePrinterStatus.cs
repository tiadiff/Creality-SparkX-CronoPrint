using System.Text.Json.Serialization;

namespace SparkXPrintConsole
{
    public class LivePrinterStatus
    {
        [JsonPropertyName("is_connected")]
        public bool IsConnected { get; set; }

        [JsonPropertyName("is_printing")]
        public bool IsPrinting { get; set; }

        [JsonPropertyName("state")]
        public string State { get; set; } = "offline";

        [JsonPropertyName("state_label")]
        public string StateLabel { get; set; } = "Pronta";

        [JsonPropertyName("filename")]
        public string Filename { get; set; } = "";

        [JsonPropertyName("project_name")]
        public string ProjectName { get; set; } = "";

        [JsonPropertyName("print_duration_sec")]
        public double PrintDurationSec { get; set; }

        [JsonPropertyName("print_duration_str")]
        public string PrintDurationStr { get; set; } = "0s";

        [JsonPropertyName("time_est_str")]
        public string TimeEstStr { get; set; } = "N/D";

        [JsonPropertyName("progress_pct")]
        public double ProgressPct { get; set; }

        /// <summary>Time left to the end of the print, null when nothing can tell it.</summary>
        [JsonPropertyName("remaining_sec")]
        public double? RemainingSec { get; set; }

        [JsonPropertyName("remaining_str")]
        public string RemainingStr { get; set; } = "";

        /// <summary>"17:45" or "domani alle 03:10", empty while the print is paused.</summary>
        [JsonPropertyName("end_time_str")]
        public string EndTimeStr { get; set; } = "";

        [JsonPropertyName("current_layer")]
        public int CurrentLayer { get; set; }

        [JsonPropertyName("total_layers")]
        public int TotalLayers { get; set; }

        [JsonPropertyName("filament_used_m")]
        public double FilamentUsedM { get; set; }

        [JsonPropertyName("filament_used_g")]
        public double FilamentUsedG { get; set; }

        [JsonPropertyName("current_z")]
        public double CurrentZ { get; set; }

        [JsonPropertyName("nozzle_temp")]
        public double NozzleTemp { get; set; }

        [JsonPropertyName("nozzle_target")]
        public double NozzleTarget { get; set; }

        [JsonPropertyName("bed_temp")]
        public double BedTemp { get; set; }

        [JsonPropertyName("bed_target")]
        public double BedTarget { get; set; }

        [JsonPropertyName("thumbnail")]
        public string? Thumbnail { get; set; }

        [JsonPropertyName("filaments")]
        public List<FilamentColorInfo> Filaments { get; set; } = new();

        [JsonPropertyName("is_multicolor")]
        public bool IsMulticolor { get; set; }

        [JsonPropertyName("filament_changes")]
        public int FilamentChanges { get; set; }

        [JsonPropertyName("breakdown")]
        public PrintFeatureBreakdown? Breakdown { get; set; }

        /// <summary>File of the print in progress, empty when there is none.</summary>
        [JsonIgnore]
        public string PrintingFile => State is "printing" or "paused" ? Filename : "";

        /// <summary>True when both are about the same print, or both about none.</summary>
        public bool IsSamePrint(LivePrinterStatus previous)
        {
            // The same file can be printed again while the PC sleeps: its time then starts again from zero
            var isRestarted = PrintingFile.Length > 0 && PrintDurationSec < previous.PrintDurationSec - 1.0;
            return PrintingFile == previous.PrintingFile && !isRestarted;
        }
    }
}
