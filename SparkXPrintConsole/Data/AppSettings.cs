using System.Text.Json;

namespace SparkXPrintConsole
{
    public class AppSettings
    {
        public const string SettingsFile = "appsettings.json";

        public string PrinterIp { get; set; } = "192.168.78.50";
        public int PrinterPort { get; set; } = 7125;
        public double CostPerKg { get; set; } = 20.0;
        public int PollIntervalSeconds { get; set; } = 3;
        public string LastViewMode { get; set; } = "list";
        public bool NotifyPrintEvents { get; set; } = true;

        /// <summary>The stored settings, or the initial ones. Fails when their file is damaged, or cannot be read.</summary>
        public static AppSettings Load()
        {
            var json = UserData.Read(SettingsFile);
            return json == null ? new() : JsonSerializer.Deserialize<AppSettings>(json) ?? new();
        }

        public void Save() =>
            UserData.Write(SettingsFile, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }
}
