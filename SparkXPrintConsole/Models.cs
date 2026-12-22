using System;
using System.Text.Json.Serialization;

namespace SparkXPrintConsole
{
    /// <summary>What tells a job of the printer from another one: the IDs start again when the printer is reset.</summary>
    public readonly record struct JobIdentity(string JobId, string Filename, double Timestamp)
    {
        /// <summary>2024-01-01: the printer writes older dates until it gets the time from the network.</summary>
        public const double FirstValidTime = 1704067200;

        /// <summary>
        /// To be asked to the one that was stored first: a start that was unknown can be known now, not the contrary.
        /// </summary>
        public bool IsStill(JobIdentity current) =>
            JobId == current.JobId &&
            (Timestamp >= FirstValidTime ? Math.Abs(Timestamp - current.Timestamp) < 1.0 : Filename == current.Filename);
    }

    public class PrintJob
    {
        /// <summary>1.75 mm PLA (1.24 g/cm3), for the files that do not tell their own weight.</summary>
        public const double DefaultGramsPerMeter = Math.PI * 0.875 * 0.875 * 1.24;

        /// <summary>Of the console, for the jobs that the printer gave the same ID before and after a reset.</summary>
        [JsonPropertyName("key")]
        public string Key { get; set; } = NewKey();

        [JsonPropertyName("job_id")]
        public string JobId { get; set; } = "";

        [JsonPropertyName("filename")]
        public string Filename { get; set; } = "";

        /// <summary>True when the job is no longer in the history of the printer: only the console remembers it.</summary>
        [JsonPropertyName("is_archived")]
        public bool IsArchived { get; set; }

        /// <summary>False when the G-Code is no longer on the printer.</summary>
        [JsonPropertyName("file_exists")]
        public bool FileExists { get; set; } = true;

        [JsonPropertyName("project_name")]
        public string ProjectName { get; set; } = "";

        [JsonPropertyName("status")]
        public string Status { get; set; } = "";

        [JsonPropertyName("status_label")]
        public string StatusLabel { get; set; } = "";

        /// <summary>Tab of the job: whatever neither finished nor is running was interrupted.</summary>
        [JsonPropertyName("status_group")]
        public string StatusGroup => Status is "completed" or "in_progress" ? Status : "cancelled";

        [JsonPropertyName("start_time")]
        public string StartTime { get; set; } = "N/D";

        [JsonPropertyName("end_time")]
        public string EndTime { get; set; } = "N/D";

        [JsonPropertyName("timestamp")]
        public double Timestamp { get; set; }

        [JsonPropertyName("print_duration")]
        public double PrintDuration { get; set; }

        [JsonPropertyName("print_duration_str")]
        public string PrintDurationStr { get; set; } = "0s";

        [JsonPropertyName("total_duration")]
        public double TotalDuration { get; set; }

        [JsonPropertyName("total_duration_str")]
        public string TotalDurationStr { get; set; } = "0s";

        [JsonPropertyName("time_est_str")]
        public string TimeEstStr { get; set; } = "N/D";

        [JsonPropertyName("delta_str")]
        public string DeltaStr { get; set; } = "";

        [JsonPropertyName("delta_pct")]
        public double? DeltaPct { get; set; }

        [JsonPropertyName("filament_mm")]
        public double FilamentMm { get; set; }

        [JsonPropertyName("filament_m")]
        public double FilamentM { get; set; }

        [JsonPropertyName("filament_g")]
        public double FilamentG { get; set; }

        [JsonPropertyName("filament_cost_eur")]
        public double FilamentCostEur { get; set; }

        /// <summary>False when nothing is known about the usage: the job was never closed, or another one includes it.</summary>
        [JsonPropertyName("usage_recorded")]
        public bool UsageRecorded { get; set; } = true;

        /// <summary>ID of the interrupted job that this one continues: its time and its filament are counted here.</summary>
        [JsonPropertyName("resumes")]
        public string? Resumes { get; set; }

        /// <summary>ID of the job that continues this one.</summary>
        [JsonPropertyName("resumed_by")]
        public string? ResumedBy { get; set; }

        /// <summary>Cost given by the slicer for the whole file.</summary>
        [JsonPropertyName("slicer_cost_eur")]
        public double? SlicerCostEur { get; set; }

        /// <summary>Weight given by the slicer for the whole file, 0 when unknown.</summary>
        [JsonPropertyName("planned_g")]
        public double PlannedG { get; set; }

        /// <summary>Weighs the filament extruded by the jobs that did not reach the end of the file.</summary>
        [JsonPropertyName("grams_per_meter")]
        public double GramsPerMeter { get; set; } = DefaultGramsPerMeter;

        [JsonPropertyName("filament_type")]
        public string FilamentType { get; set; } = "N/D";

        [JsonPropertyName("filament_name")]
        public string FilamentName { get; set; } = "N/D";

        [JsonPropertyName("filaments")]
        public List<FilamentColorInfo> Filaments { get; set; } = new();

        [JsonPropertyName("is_multicolor")]
        public bool IsMulticolor { get; set; }

        [JsonPropertyName("filament_changes")]
        public int FilamentChanges { get; set; }

        [JsonPropertyName("breakdown")]
        public PrintFeatureBreakdown? Breakdown { get; set; }

        [JsonPropertyName("thumbnail")]
        public string? Thumbnail { get; set; }

        [JsonPropertyName("slicer")]
        public string Slicer { get; set; } = "N/D";

        [JsonPropertyName("total_layers")]
        public string TotalLayers { get; set; } = "N/D";

        [JsonPropertyName("max_z")]
        public string MaxZ { get; set; } = "N/D";

        [JsonPropertyName("nozzle_temp")]
        public string NozzleTemp { get; set; } = "N/D";

        [JsonPropertyName("first_layer_nozzle_temp")]
        public string FirstLayerNozzleTemp { get; set; } = "N/D";

        [JsonPropertyName("bed_temp")]
        public string BedTemp { get; set; } = "N/D";

        [JsonPropertyName("first_layer_bed_temp")]
        public string FirstLayerBedTemp { get; set; } = "N/D";

        [JsonPropertyName("print_profile")]
        public string PrintProfile { get; set; } = "N/D";

        [JsonPropertyName("printer_profile")]
        public string PrinterProfile { get; set; } = "N/D";

        [JsonPropertyName("nozzle_diameter")]
        public string NozzleDiameter { get; set; } = "N/D";

        [JsonPropertyName("layer_height")]
        public string LayerHeight { get; set; } = "N/D";

        [JsonPropertyName("first_layer_height")]
        public string FirstLayerHeight { get; set; } = "N/D";

        [JsonPropertyName("infill_density")]
        public string InfillDensity { get; set; } = "N/D";

        [JsonPropertyName("infill_pattern")]
        public string InfillPattern { get; set; } = "N/D";

        [JsonPropertyName("wall_loops")]
        public string WallLoops { get; set; } = "N/D";

        [JsonPropertyName("supports_enabled")]
        public bool SupportsEnabled { get; set; }

        [JsonPropertyName("support_label")]
        public string SupportLabel { get; set; } = "N/D";

        [JsonPropertyName("support_type")]
        public string SupportType { get; set; } = "N/D";

        [JsonPropertyName("bed_type")]
        public string BedType { get; set; } = "N/D";

        [JsonPropertyName("has_ironing")]
        public bool HasIroning { get; set; }

        [JsonPropertyName("ironing_type")]
        public string IroningType { get; set; } = "N/D";

        [JsonPropertyName("brim_type")]
        public string BrimType { get; set; } = "N/D";

        [JsonPropertyName("brim_width")]
        public string BrimWidth { get; set; } = "N/D";

        [JsonPropertyName("outer_wall_speed")]
        public string OuterWallSpeed { get; set; } = "N/D";

        [JsonPropertyName("inner_wall_speed")]
        public string InnerWallSpeed { get; set; } = "N/D";

        [JsonPropertyName("infill_speed")]
        public string InfillSpeed { get; set; } = "N/D";

        [JsonPropertyName("travel_speed")]
        public string TravelSpeed { get; set; } = "N/D";

        [JsonPropertyName("fan_speed")]
        public string FanSpeed { get; set; } = "N/D";

        [JsonPropertyName("seam_position")]
        public string SeamPosition { get; set; } = "N/D";

        [JsonPropertyName("file_size_mb")]
        public string FileSizeMb { get; set; } = "N/D";

        /// <summary>Version of the code that read the details from the G-Code, 0 until the whole file is read.</summary>
        [JsonPropertyName("details_version")]
        public int DetailsVersion { get; set; }

        /// <summary>The first caches have no version, but every sliced file has a layer height.</summary>
        [JsonIgnore]
        public bool HasDetails => DetailsVersion > 0 || LayerHeight != "N/D";

        [JsonIgnore]
        public JobIdentity Identity => new(JobId, Filename, Timestamp);

        public static string NewKey() => Guid.NewGuid().ToString("N");

        public PrintJob Copy() => (PrintJob)MemberwiseClone();
    }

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

    public class FilamentColorInfo
    {
        public const string UnknownColor = "#64748B";

        [JsonPropertyName("index")]
        public int Index { get; set; }

        [JsonPropertyName("color_hex")]
        public string ColorHex { get; set; } = UnknownColor;

        [JsonPropertyName("name")]
        public string Name { get; set; } = "N/D";

        [JsonPropertyName("type")]
        public string Type { get; set; } = "N/D";

        /// <summary>Weight given by the slicer to this slot for the whole file.</summary>
        [JsonPropertyName("planned_g")]
        public double PlannedG { get; set; }

        [JsonPropertyName("used_g")]
        public double UsedG { get; set; }

        [JsonPropertyName("used_m")]
        public double UsedM { get; set; }

        [JsonPropertyName("cost_eur")]
        public double CostEur { get; set; }

        [JsonPropertyName("pct")]
        public double Pct { get; set; }
    }

    public class PrintFeatureBreakdown
    {
        [JsonPropertyName("model_g")]
        public double ModelG { get; set; }

        [JsonPropertyName("model_pct")]
        public double ModelPct { get; set; }

        [JsonPropertyName("model_cost_eur")]
        public double ModelCostEur { get; set; }

        [JsonPropertyName("support_g")]
        public double SupportG { get; set; }

        [JsonPropertyName("support_pct")]
        public double SupportPct { get; set; }

        [JsonPropertyName("support_cost_eur")]
        public double SupportCostEur { get; set; }

        [JsonPropertyName("prime_tower_g")]
        public double PrimeTowerG { get; set; }

        [JsonPropertyName("prime_tower_pct")]
        public double PrimeTowerPct { get; set; }

        [JsonPropertyName("prime_tower_cost_eur")]
        public double PrimeTowerCostEur { get; set; }

        [JsonPropertyName("brim_g")]
        public double BrimG { get; set; }

        [JsonPropertyName("brim_pct")]
        public double BrimPct { get; set; }

        [JsonPropertyName("brim_cost_eur")]
        public double BrimCostEur { get; set; }

        [JsonPropertyName("waste_total_g")]
        public double WasteTotalG { get; set; }

        [JsonPropertyName("waste_total_pct")]
        public double WasteTotalPct { get; set; }

        [JsonPropertyName("waste_total_cost_eur")]
        public double WasteTotalCostEur { get; set; }

        [JsonPropertyName("has_breakdown")]
        public bool HasBreakdown { get; set; } = true;
    }

    public class FeatureBreakdownPercentCache
    {
        [JsonPropertyName("model_pct")]
        public double ModelPct { get; set; }

        [JsonPropertyName("support_pct")]
        public double SupportPct { get; set; }

        [JsonPropertyName("prime_tower_pct")]
        public double PrimeTowerPct { get; set; }

        [JsonPropertyName("brim_pct")]
        public double BrimPct { get; set; }

        /// <summary>Size of the analyzed file: another file with the same name needs its own analysis.</summary>
        [JsonPropertyName("file_size_mb")]
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? FileSizeMb { get; set; }
    }
}

