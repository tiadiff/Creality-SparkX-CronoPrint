using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace SparkXPrintConsole
{
    /// <summary>The jobs as a table for a spreadsheet.</summary>
    public static class JobsCsv
    {
        private static readonly string[] Header =
        {
            "ID", "Progetto", "NomeFile", "Stato", "DataAvvio", "DataFine", "NozzleMm", "LayerMm",
            "ProfiloProcesso", "ProfiloStampante", "InfillPct", "TramaInfill", "Pareti", "Supporti", "Stiratura",
            "DurataSecondi", "DurataFormattata", "StimaSlicer", "FilamentoGrammi", "FilamentoMetri", "CostoEUR",
            "TipoFilamento", "ProfiloFilamento", "TempNozzle", "TempPiatto", "VelocitaPareteMmS", "VelocitaTravelMmS",
            "Note"
        };

        public static void Write(string path, IEnumerable<PrintJob> jobs, IReadOnlyDictionary<string, string> notes, double costPerKg)
        {
            // A spreadsheet expects the separators of the language of the PC
            var culture = CultureInfo.CurrentCulture;
            var decimalSeparator = culture.NumberFormat.NumberDecimalSeparator;
            var separator = culture.TextInfo.ListSeparator;
            if (separator == decimalSeparator) separator = ";";

            var lines = jobs
                .Select(job => GetFields(job, notes.GetValueOrDefault(job.Key, ""), costPerKg, culture))
                .Prepend(Header)
                .Select(fields => string.Join(separator, fields.Select(field => FormatField(field, separator, decimalSeparator))));
            File.WriteAllLines(path, lines, Encoding.UTF8);
        }

        private static string[] GetFields(PrintJob job, string note, double costPerKg, CultureInfo culture)
        {
            // A job that was never closed has no recorded duration and usage: empty cells, not zeros
            string Recorded(string value) => job.UsageRecorded ? value : "";
            var cost = job.FilamentG * costPerKg / 1000.0;

            return new[]
            {
                // With the "#" a spreadsheet does not read 0000E1 as a number
                $"#{job.JobId}", job.ProjectName, job.Filename, job.Status, job.StartTime, job.EndTime,
                job.NozzleDiameter, job.LayerHeight, job.PrintProfile, job.PrinterProfile,
                job.InfillDensity, job.InfillPattern, job.WallLoops, job.SupportLabel, job.IroningType,
                Recorded(job.PrintDuration.ToString("0.##", culture)), Recorded(job.PrintDurationStr), job.TimeEstStr,
                Recorded(job.FilamentG.ToString("0.##", culture)), Recorded(job.FilamentM.ToString("0.##", culture)),
                Recorded(cost.ToString("F2", culture)), job.FilamentType, job.FilamentName,
                job.NozzleTemp, job.BedTemp, job.OuterWallSpeed, job.TravelSpeed,
                note
            };
        }

        private static string FormatField(string value, string separator, string decimalSeparator)
        {
            // The settings read from the G-Code always have the point
            if (Regex.IsMatch(value, @"^\d+\.\d+%?$")) value = value.Replace(".", decimalSeparator);

            // A spreadsheet runs what looks like a formula, unless it follows a tab. The tab is not shown
            if (value.Length > 0 && "=+-@".Contains(value[0])) value = "\t" + value;

            var needsQuotes = value.Contains(separator) || value.IndexOfAny(new[] { '"', '\t', '\r', '\n' }) >= 0;
            return needsQuotes ? $"\"{value.Replace("\"", "\"\"")}\"" : value;
        }
    }
}
