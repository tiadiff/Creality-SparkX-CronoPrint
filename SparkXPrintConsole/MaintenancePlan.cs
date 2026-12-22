using System.Collections.Generic;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SparkXPrintConsole
{
    public class MaintenanceTask
    {
        [JsonPropertyName("name")]
        public string Name { get; set; } = "";

        /// <summary>Hours of print between a time and the next one.</summary>
        [JsonPropertyName("every_hours")]
        public double EveryHours { get; set; }

        /// <summary>Unix time of the last time, 0 when nobody has recorded one yet.</summary>
        [JsonPropertyName("done_at")]
        public double DoneAt { get; set; }
    }

    /// <summary>What the printer needs every so many hours of print. The page counts the hours, from the history.</summary>
    public static class MaintenancePlan
    {
        private const string PlanFile = "maintenance.json";

        private static readonly JsonSerializerOptions FileFormat = new()
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        /// <summary>The plan of the user, or one to start from.</summary>
        public static List<MaintenanceTask> Load() => UserData.ReadJson<List<MaintenanceTask>>(PlanFile) ?? CreateFirstPlan();

        public static void Save(List<MaintenanceTask> tasks) =>
            UserData.Write(PlanFile, JsonSerializer.Serialize(tasks, FileFormat));

        /// <summary>
        /// The hours are only a starting point: for the i7 Creality gives none, and asks to follow the message that the
        /// printer shows when it needs oil.
        /// </summary>
        private static List<MaintenanceTask> CreateFirstPlan() => new()
        {
            new() { Name = "Pulizia di ugello ed estrusore", EveryHours = 100 },
            new() { Name = "Olio sulla guida X e sulle barre Y", EveryHours = 200 },
            new() { Name = "Pulizia delle ventole", EveryHours = 200 },
            new() { Name = "Controllo della tensione delle cinghie", EveryHours = 300 },
            new() { Name = "Grasso sulle due viti Z", EveryHours = 500 }
        };
    }
}
