using System.IO;

namespace SparkXPrintConsole
{
    public static class SafeFile
    {
        /// <summary>Replaces a file in one step: closing the app while it writes cannot leave half of it.</summary>
        public static void WriteAllText(string path, string text)
        {
            var temporaryPath = path + ".tmp";
            File.WriteAllText(temporaryPath, text);
            File.Move(temporaryPath, path, overwrite: true);
        }
    }
}
