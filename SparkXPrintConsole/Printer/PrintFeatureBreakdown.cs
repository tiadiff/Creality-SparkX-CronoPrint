using System.Text.Json.Serialization;

namespace SparkXPrintConsole
{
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
