using System.Globalization;
using System.IO.Compression;
using System.Text.Json;

namespace SparkXPrintConsole
{
    /// <summary>
    /// Copies of the data of the console, each one in a ZIP: one a day by itself, the others when the user asks. Notes,
    /// spools and jobs that the printer has forgotten are nowhere else.
    /// </summary>
    public static class DataBackup
    {
        private const string DailyPrefix = "sparkx_giornaliera_";
        private const string DayFormat = "yyyy-MM-dd";
        private const int KeptDailyCopies = 10;

        private static readonly string[] DataFiles =
        {
            AppSettings.SettingsFile, PrinterService.HistoryFile, PrinterService.BreakdownCacheFile,
            JobNotes.NotesFile, MaintenancePlan.PlanFile, SpoolRack.SpoolsFile
        };

        public static readonly string Folder = UserData.PathOf("backup");

        public static string NewName => $"sparkx_{DateTime.Now:yyyy-MM-dd_HHmm}.zip";

        /// <summary>Copies the data, unless they already have the copy of today, and deletes the oldest daily copies.</summary>
        public static void SaveDaily()
        {
            var path = Path.Combine(Folder, $"{DailyPrefix}{DateTime.Now.ToString(DayFormat, CultureInfo.InvariantCulture)}.zip");
            if (File.Exists(path) || !DataFiles.Any(name => File.Exists(UserData.PathOf(name)))) return;

            Save(path);
            foreach (var oldPath in FindDailyCopies().SkipLast(KeptDailyCopies)) File.Delete(oldPath);
        }

        /// <summary>Time of the last daily copy, null when there is none.</summary>
        public static DateTime? FindLastDaily() =>
            FindDailyCopies().LastOrDefault() is { } path ? File.GetLastWriteTime(path) : null;

        /// <summary>The names have the date in them: in their order the oldest one comes first.</summary>
        private static List<string> FindDailyCopies() => Directory.Exists(Folder)
            ? Directory.GetFiles(Folder, $"{DailyPrefix}????-??-??.zip").Order(StringComparer.Ordinal).ToList()
            : new();

        public static void Save(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            // A copy that stops half way must not look like a good one
            var temporaryPath = path + ".tmp";
            try
            {
                using (var stream = File.Create(temporaryPath))
                using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
                {
                    foreach (var name in DataFiles.Where(name => File.Exists(UserData.PathOf(name))))
                    {
                        using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                        writer.Write(SafeFile.ReadAllText(UserData.PathOf(name)));
                    }
                }
                File.Move(temporaryPath, path, overwrite: true);
            }
            finally
            {
                File.Delete(temporaryPath);
            }
        }

        /// <summary>
        /// Puts the data of a copy in the place of the current ones, that go in a copy of their own: returns its path.
        /// Fails with a message for the user, without changing anything, when the file is not a copy.
        /// </summary>
        public static string Restore(string path)
        {
            var contents = Read(path);
            var currentCopy = Path.Combine(Folder, $"sparkx_prima_del_ripristino_{DateTime.Now:yyyy-MM-dd_HHmmss}.zip");
            Save(currentCopy);

            foreach (var name in DataFiles)
            {
                if (contents.TryGetValue(name, out var text)) UserData.Write(name, text);
                else File.Delete(UserData.PathOf(name)); // There was none at the time
            }
            return currentCopy;
        }

        private static Dictionary<string, string> Read(string path)
        {
            try
            {
                using var zip = ZipFile.OpenRead(path);
                var contents = new Dictionary<string, string>();
                foreach (var name in DataFiles)
                {
                    if (zip.GetEntry(name) is not { } entry) continue;

                    using var reader = new StreamReader(entry.Open());
                    contents[name] = reader.ReadToEnd();
                    using var _ = JsonDocument.Parse(contents[name]);
                }
                if (contents.Count > 0) return contents;
            }
            catch (Exception ex) when (ex is InvalidDataException or JsonException)
            {
                throw new InvalidDataException($"{Path.GetFileName(path)} è danneggiato.", ex);
            }
            throw new InvalidDataException($"{Path.GetFileName(path)} non è una copia dei dati della console.");
        }
    }
}
