using System.Globalization;
using System.Text.RegularExpressions;

namespace SparkXPrintConsole
{
    // Names, times and sizes, as the console writes them
    public static partial class PrinterService
    {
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

        /// <summary>"Creality_Print V7.3.2.6412 on 2026-12-21 at 05:42:19": the date is the one of the slicing.</summary>
        private static string CleanSlicerName(string text) =>
            Regex.Replace(text, @"\s+on\s+\d.*", "").Replace('_', ' ').Trim();

        /// <summary>"0.200" becomes "0.2". Whatever is not a number stays as it is.</summary>
        private static string TrimZeros(string number) =>
            double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
                ? value.ToString("0.###", CultureInfo.InvariantCulture)
                : number;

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
    }
}
