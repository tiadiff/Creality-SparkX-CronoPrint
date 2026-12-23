using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace SparkXPrintConsole
{
    /// <summary>
    /// What the console asks Moonraker, the server of the printer. The rules are the same as in
    /// generate_printer_report.py: a change here belongs there too.
    /// </summary>
    public static partial class PrinterService
    {
        private const string NotAvailable = "N/D";

        /// <summary>Of the texts of the console, whatever the language of Windows.</summary>
        public static readonly CultureInfo Italian = CultureInfo.GetCultureInfo("it-IT");

        private static readonly TimeSpan LiveTimeout = TimeSpan.FromSeconds(4);
        private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(10);
        private static readonly TimeSpan PrintStartTimeout = TimeSpan.FromSeconds(30);
        private static readonly TimeSpan WholeFileTimeout = TimeSpan.FromMinutes(10);
        private static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };
        private static readonly JsonSerializerOptions FileFormat = new() { WriteIndented = true };

        /// <summary>Prints a file of the printer again. Fails when the printer refuses it.</summary>
        public static async Task StartReprintAsync(string ip, int port, string filename)
        {
            using var limit = new CancellationTokenSource(PrintStartTimeout);
            using var content = new StringContent(JsonSerializer.Serialize(new { filename }), Encoding.UTF8, "application/json");
            using var response = await Http.PostAsync($"http://{ip}:{port}/printer/print/start", content, limit.Token);
            response.EnsureSuccessStatusCode();
        }

        public static async Task DownloadGcodeAsync(string ip, int port, string filename, string targetLocalPath)
        {
            // An interrupted download must not look like a complete file
            var partialPath = targetLocalPath + ".part";
            try
            {
                using var limit = new CancellationTokenSource(WholeFileTimeout);
                using (var stream = await Http.GetStreamAsync(GetFileUrl(ip, port, filename), limit.Token))
                using (var fileStream = File.Create(partialPath))
                {
                    await stream.CopyToAsync(fileStream, limit.Token);
                }
                File.Move(partialPath, targetLocalPath, overwrite: true);
            }
            catch
            {
                File.Delete(partialPath);
                throw;
            }
        }

        private static async Task<string> GetStringAsync(string url, TimeSpan timeout)
        {
            using var limit = new CancellationTokenSource(timeout);
            return await Http.GetStringAsync(url, limit.Token);
        }

        /// <summary>Reads a part of a file, and the size of the whole file.</summary>
        private static async Task<(string text, long size)> ReadRangeAsync(string url, long first, long last)
        {
            using var limit = new CancellationTokenSource(ReadTimeout);
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Range = new RangeHeaderValue(first, last);
            using var response = await Http.SendAsync(request, limit.Token);
            response.EnsureSuccessStatusCode();

            var text = await response.Content.ReadAsStringAsync(limit.Token);
            return (text, response.Content.Headers.ContentRange?.Length ?? response.Content.Headers.ContentLength ?? 0);
        }

        private static string GetFileUrl(string ip, int port, string path) =>
            $"http://{ip}:{port}/server/files/gcodes/{Uri.EscapeDataString(path)}";

        private static JsonElement GetValue(JsonElement element, string name) =>
            element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) ? value : default;

        private static string GetString(JsonElement element, string name) => GetValue(element, name).ToString();

        private static double GetNumber(JsonElement element, string name)
        {
            var value = GetValue(element, name);
            return value.ValueKind == JsonValueKind.Number ? value.GetDouble() : 0.0;
        }
    }
}
