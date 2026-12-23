using System.Text.Json;

namespace SparkXPrintConsole
{
    public class AppSettings
    {
        public const string SettingsFile = "appsettings.json";

        public string PrinterIp { get; set; } = "192.168.78.50";
        public int PrinterPort { get; set; } = 7125;

        /// <summary>Euro / kg, for the filaments without a price of their own.</summary>
        public double CostPerKg { get; set; } = 20.0;

        /// <summary>The other prices, by the name of the filament without its color.</summary>
        public Dictionary<string, double> FilamentPrices { get; set; } = new();

        public int PollIntervalSeconds { get; set; } = 3;
        public string LastViewMode { get; set; } = "list";
        public string Theme { get; set; } = "dark";
        public bool NotifyPrintEvents { get; set; } = true;

        /// <summary>The stored settings, or the initial ones. Fails when their file is damaged, or cannot be read.</summary>
        public static AppSettings Load()
        {
            var json = UserData.Read(SettingsFile);
            var settings = json == null ? new() : JsonSerializer.Deserialize<AppSettings>(json) ?? new();
            settings.FilamentPrices ??= new();
            return settings;
        }

        public void Save() =>
            UserData.Write(SettingsFile, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));

        /// <summary>
        /// Cost of the filament of a job, with the rule of prices.js: a print with more filaments costs in proportion to
        /// what it takes of each one.
        /// </summary>
        public double GetCost(PrintJob job)
        {
            var total = job.Filaments.Sum(slot => slot.Pct);
            var price = total > 0
                ? job.Filaments.Sum(slot => slot.Pct * FilamentPrices.GetValueOrDefault(slot.ShortName, CostPerKg)) / total
                : CostPerKg;
            return job.FilamentG * price / 1000.0;
        }
    }
}
