using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace SparkXPrintConsole
{
    /// <summary>The spool in use of a filament.</summary>
    public class Spool
    {
        /// <summary>Name and color, as the page shows them: "PLA RED #FF0000".</summary>
        [JsonPropertyName("filament")]
        public string Filament { get; set; } = "";

        /// <summary>Weight of the filament at the time of "since", without the empty spool.</summary>
        [JsonPropertyName("grams")]
        public double Grams { get; set; }

        /// <summary>Unix time from which the prints take their filament from this spool.</summary>
        [JsonPropertyName("since")]
        public double Since { get; set; }
    }

    /// <summary>The spools of the user. The page counts what the prints have left on them, from the history.</summary>
    public static class SpoolRack
    {
        private const string SpoolsFile = "spools.json";

        public static List<Spool> Load() => UserData.ReadJson<List<Spool>>(SpoolsFile) ?? new();

        public static void Save(List<Spool> spools) => UserData.WriteJson(SpoolsFile, spools);
    }
}
