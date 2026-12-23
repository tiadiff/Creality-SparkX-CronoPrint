using System;
using System.IO;
using System.Text;
using System.Threading;

namespace SparkXPrintConsole
{
    public static class SafeFile
    {
        private const int MaxAttempts = 5;
        private static readonly TimeSpan AttemptPause = TimeSpan.FromMilliseconds(100);

        public static string ReadAllText(string path) => Retry(() => File.ReadAllText(path));

        /// <summary>
        /// Replaces a file in one step, creating its folder if needed: closing the app while it writes, or a power cut,
        /// cannot leave half of it.
        /// </summary>
        public static void WriteAllText(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temporaryPath = path + ".tmp";
            Retry(() =>
            {
                using (var stream = File.Create(temporaryPath))
                {
                    stream.Write(Encoding.UTF8.GetBytes(text));
                    stream.Flush(flushToDisk: true); // The new name must not reach the disk before the text
                }
                File.Move(temporaryPath, path, overwrite: true);
                return true;
            });
        }

        /// <summary>An antivirus, a backup or another thread can keep a file busy for a moment.</summary>
        private static T Retry<T>(Func<T> action)
        {
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    return action();
                }
                catch (Exception ex) when (attempt < MaxAttempts && ex is IOException or UnauthorizedAccessException)
                {
                    Thread.Sleep(AttemptPause);
                }
            }
        }
    }
}
