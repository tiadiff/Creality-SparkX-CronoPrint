using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace SparkXPrintConsole
{
    /// <summary>
    /// Folder of what has to outlive the program: settings, history, notes, maintenance and spools stay in the profile of
    /// the user, so a new version of the console, unzipped anywhere, goes on with them.
    /// </summary>
    public static class UserData
    {
        /// <summary>Chooses another folder, for example for a second printer.</summary>
        private const string FolderVariable = "SPARKX_CONSOLE_DATA";

        private const string LockFile = "console.lock";
        private const int SharingViolation = unchecked((int)0x80070020);

        /// <summary>Easy to read, and to correct by hand.</summary>
        private static readonly JsonSerializerOptions FileFormat = new()
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        private static readonly string DefaultFolder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SparkXPrintConsole");

        public static readonly string Folder = Environment.GetEnvironmentVariable(FolderVariable) is { Length: > 0 } folder
            ? Path.GetFullPath(folder)
            : DefaultFolder;

        /// <summary>Open as long as the program runs.</summary>
        private static FileStream? _lock;

        public static string PathOf(string filename) => Path.Combine(Folder, filename);

        /// <summary>
        /// Text of a file, null when there is none. The first versions kept their files next to the program: they are
        /// copied the first time, and stay there for those who go back to an old version.
        /// </summary>
        public static string? Read(string filename)
        {
            var path = PathOf(filename);
            if (!File.Exists(path))
            {
                var oldPath = Path.Combine(AppContext.BaseDirectory, filename);
                if (Folder != DefaultFolder || !File.Exists(oldPath)) return null;

                Write(filename, SafeFile.ReadAllText(oldPath));
            }
            return SafeFile.ReadAllText(path);
        }

        /// <summary>
        /// Content of a file, null when there is none. Fails with a message for the user when it cannot be read: taking it
        /// for an empty one would lose what the user wrote at the next save.
        /// </summary>
        public static T? ReadJson<T>(string filename) where T : class
        {
            try
            {
                return Read(filename) is { } json ? JsonSerializer.Deserialize<T>(json) : null;
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                throw new InvalidDataException($"impossibile leggere {PathOf(filename)}.", ex);
            }
        }

        public static void Write(string filename, string text) => SafeFile.WriteAllText(PathOf(filename), text);

        public static void WriteJson<T>(string filename, T content) =>
            Write(filename, JsonSerializer.Serialize(content, FileFormat));

        /// <summary>Renames a damaged file, that somebody could still repair. Returns its new path.</summary>
        public static string SetAside(string filename)
        {
            var name = Path.GetFileNameWithoutExtension(filename);
            var newPath = PathOf($"{name}_danneggiato_{DateTime.Now:yyyyMMdd_HHmmss}{Path.GetExtension(filename)}");
            File.Move(PathOf(filename), newPath);
            return newPath;
        }

        /// <summary>
        /// Only one console works on a folder: two of them would write the same files, and tell the end of every print
        /// twice. False when another one is open. Windows frees the folder even after a crash.
        /// </summary>
        public static bool TryLock()
        {
            try
            {
                Directory.CreateDirectory(Folder);
                _lock = new FileStream(
                    PathOf(LockFile), FileMode.Create, FileAccess.Write, FileShare.Read, 4096, FileOptions.DeleteOnClose);
                _lock.Write(Encoding.ASCII.GetBytes(Environment.ProcessId.ToString()));
                _lock.Flush();
                return true;
            }
            catch (IOException ex) when (ex.HResult == SharingViolation)
            {
                return false;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return true; // The folder cannot be written: the console will tell it when it has something to save
            }
        }

        /// <summary>The console that is using the folder, null when it cannot be found.</summary>
        public static Process? FindOwner()
        {
            try
            {
                using var stream = new FileStream(
                    PathOf(LockFile), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                return int.TryParse(reader.ReadToEnd(), out var processId) ? Process.GetProcessById(processId) : null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                return null; // Closed in the meantime
            }
        }
    }
}
