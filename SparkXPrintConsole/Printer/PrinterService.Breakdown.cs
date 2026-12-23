using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SparkXPrintConsole
{
    // How much filament of a print goes in the model, in the supports, in the prime tower and in the brim
    public static partial class PrinterService
    {
        private const string BreakdownCacheFile = "feature_breakdown_cache.json";
        private static readonly object BreakdownCacheLock = new();

        /// <summary>
        /// Splits the filament of a job among model, supports, tower and brim, reading its whole G-Code if needed.
        /// Null when that file is gone, or is no longer the one that was printed. Fails when the printer does not answer.
        /// </summary>
        public static async Task<PrintFeatureBreakdown?> ComputeFeatureBreakdownAsync(
            string ip, int port, PrintJob job, double costPerKg)
        {
            var percentages = FindCachedBreakdown(job, LoadFeatureBreakdownCache());
            if (percentages == null)
            {
                percentages = await AnalyzeExtrusionAsync(ip, port, job);
                if (percentages == null) return null;

                AddToFeatureBreakdownCache(Path.GetFileName(job.Filename), percentages);
            }
            return BuildBreakdown(percentages, job.FilamentG, costPerKg);
        }

        private static async Task<FeatureBreakdownPercentCache?> AnalyzeExtrusionAsync(string ip, int port, PrintJob job)
        {
            using var limit = new CancellationTokenSource(WholeFileTimeout);
            using var resp = await Http.GetAsync(
                GetFileUrl(ip, port, job.Filename), HttpCompletionOption.ResponseHeadersRead, limit.Token);
            if (resp.StatusCode == HttpStatusCode.NotFound) return null;
            resp.EnsureSuccessStatusCode();

            var size = resp.Content.Headers.ContentLength;
            var fileSizeMb = size.HasValue ? FormatMegabytes(size.Value) : job.FileSizeMb;
            if (job.FileSizeMb != NotAvailable && job.FileSizeMb != fileSizeMb) return null;

            using var stream = await resp.Content.ReadAsStreamAsync(limit.Token);
            using var reader = new StreamReader(stream, Encoding.UTF8, false, 65536);

            var extruder = new ExtruderTracker();
            string currentFeature = "model";
            double mmModel = 0.0;
            double mmTower = 0.0;
            double mmSupport = 0.0;
            double mmBrim = 0.0;

            string? line;
            while ((line = await reader.ReadLineAsync(limit.Token)) != null)
            {
                var trimmed = line.Trim();
                if (trimmed.Length == 0) continue;

                if (trimmed.StartsWith(";TYPE:", StringComparison.OrdinalIgnoreCase))
                {
                    // PRIME-TOWER for Cura, Prime tower for the others
                    var feature = trimmed.Substring(6).Trim().ToLowerInvariant().Replace('-', ' ');
                    if (feature.Contains("prime tower") || feature.Contains("wipe tower"))
                        currentFeature = "tower";
                    else if (feature.Contains("support"))
                        currentFeature = "support";
                    else if (feature.Contains("brim") || feature.Contains("skirt"))
                        currentFeature = "brim";
                    else
                        currentFeature = "model";
                    continue;
                }

                if (trimmed.StartsWith(";"))
                {
                    if (trimmed.StartsWith("; filament used [", StringComparison.OrdinalIgnoreCase) ||
                        trimmed.StartsWith("; total filament used", StringComparison.OrdinalIgnoreCase))
                    {
                        break;
                    }
                    continue;
                }

                var length = extruder.Read(trimmed);
                if (Math.Abs(length) < 200.0)
                {
                    switch (currentFeature)
                    {
                        case "tower": mmTower += length; break;
                        case "support": mmSupport += length; break;
                        case "brim": mmBrim += length; break;
                        default: mmModel += length; break;
                    }
                }
            }

            // A retraction can fall under another feature than its recovery: tiny features must not go below zero
            mmModel = Math.Max(0.0, mmModel);
            mmTower = Math.Max(0.0, mmTower);
            mmSupport = Math.Max(0.0, mmSupport);
            mmBrim = Math.Max(0.0, mmBrim);

            double totalMm = mmModel + mmTower + mmSupport + mmBrim;
            if (totalMm <= 0) return null;

            return new FeatureBreakdownPercentCache
            {
                ModelPct = Math.Round((mmModel / totalMm) * 100.0, 1),
                SupportPct = Math.Round((mmSupport / totalMm) * 100.0, 1),
                PrimeTowerPct = Math.Round((mmTower / totalMm) * 100.0, 1),
                BrimPct = Math.Round((mmBrim / totalMm) * 100.0, 1),
                FileSizeMb = fileSizeMb == NotAvailable ? null : fileSizeMb
            };
        }

        /// <summary>
        /// Follows the extruder through a G-Code: the E of a move is the length to extrude for some slicers, the position
        /// to reach for others.
        /// </summary>
        private sealed class ExtruderTracker
        {
            // Arcs (G2/G3) extrude too
            private static readonly Regex CommandRegex = new(
                @"^(M8[23]|G9[0-2]|G[0-3])(?![\d.])(?:[^;]*?\bE(-?\d*\.?\d+))?", RegexOptions.Compiled | RegexOptions.IgnoreCase);

            private bool _hasRelativeExtruder = true;
            private bool _hasRelativeAxes = false;
            private double _position = 0.0;

            /// <summary>
            /// Millimetres of filament extruded by a line. Those of a retraction are negative: the next recovery gives them back.
            /// </summary>
            public double Read(string line)
            {
                var command = CommandRegex.Match(line);
                if (!command.Success) return 0.0;

                switch (command.Groups[1].Value.ToUpperInvariant())
                {
                    case "M82": _hasRelativeExtruder = false; return 0.0;
                    case "M83": _hasRelativeExtruder = true; return 0.0;
                    case "G90": _hasRelativeAxes = false; return 0.0;
                    case "G91": _hasRelativeAxes = true; return 0.0;
                }

                if (!double.TryParse(command.Groups[2].Value, CultureInfo.InvariantCulture, out var value)) return 0.0;

                if (command.Groups[1].Value.EndsWith("92"))
                {
                    _position = value;
                    return 0.0;
                }

                // The printer moves the extruder like the axes after a G91, whatever M82 or M83 said
                var length = _hasRelativeExtruder || _hasRelativeAxes ? value : value - _position;
                _position += length;
                return length;
            }
        }

        private static PrintFeatureBreakdown BuildBreakdown(FeatureBreakdownPercentCache percentages, double totalG, double costPerKg)
        {
            double GetGrams(double pct) => Math.Round(totalG * pct / 100.0, 1);
            double GetCost(double pct) => Math.Round(totalG * costPerKg / 1000.0 * pct / 100.0, 2);

            var breakdown = new PrintFeatureBreakdown
            {
                ModelG = GetGrams(percentages.ModelPct),
                ModelPct = Math.Round(percentages.ModelPct, 1),
                ModelCostEur = GetCost(percentages.ModelPct),
                SupportG = GetGrams(percentages.SupportPct),
                SupportPct = Math.Round(percentages.SupportPct, 1),
                SupportCostEur = GetCost(percentages.SupportPct),
                PrimeTowerG = GetGrams(percentages.PrimeTowerPct),
                PrimeTowerPct = Math.Round(percentages.PrimeTowerPct, 1),
                PrimeTowerCostEur = GetCost(percentages.PrimeTowerPct),
                BrimG = GetGrams(percentages.BrimPct),
                BrimPct = Math.Round(percentages.BrimPct, 1),
                BrimCostEur = GetCost(percentages.BrimPct)
            };
            breakdown.WasteTotalG = Math.Round(breakdown.SupportG + breakdown.PrimeTowerG + breakdown.BrimG, 1);
            breakdown.WasteTotalPct = Math.Round(breakdown.SupportPct + breakdown.PrimeTowerPct + breakdown.BrimPct, 1);
            breakdown.WasteTotalCostEur = Math.Round(breakdown.SupportCostEur + breakdown.PrimeTowerCostEur + breakdown.BrimCostEur, 2);
            return breakdown;
        }

        private static FeatureBreakdownPercentCache? FindCachedBreakdown(
            PrintJob job, Dictionary<string, FeatureBreakdownPercentCache> cache)
        {
            if (!cache.TryGetValue(Path.GetFileName(job.Filename), out var entry)) return null;

            var isOtherFile = entry.FileSizeMb != null && job.FileSizeMb != NotAvailable && entry.FileSizeMb != job.FileSizeMb;
            return isOtherFile ? null : entry;
        }

        private static Dictionary<string, FeatureBreakdownPercentCache> LoadFeatureBreakdownCache()
        {
            try
            {
                return ReadFeatureBreakdownCache();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return new(); // Every job has its own copy of what it needs
            }
        }

        private static Dictionary<string, FeatureBreakdownPercentCache> ReadFeatureBreakdownCache()
        {
            var json = UserData.Read(BreakdownCacheFile);
            try
            {
                return json == null ? new() : JsonSerializer.Deserialize<Dictionary<string, FeatureBreakdownPercentCache>>(json) ?? new();
            }
            catch (JsonException)
            {
                return new(); // The analyses can be made again
            }
        }

        private static void AddToFeatureBreakdownCache(string key, FeatureBreakdownPercentCache entry)
        {
            lock (BreakdownCacheLock)
            {
                try
                {
                    // Read again right before writing: another analysis may have ended in the meantime
                    var cache = ReadFeatureBreakdownCache();
                    cache[key] = entry;
                    UserData.Write(BreakdownCacheFile, JsonSerializer.Serialize(cache, FileFormat));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Without the other analyses this one must not take their place: only its job will remember it
                }
            }
        }
    }
}
