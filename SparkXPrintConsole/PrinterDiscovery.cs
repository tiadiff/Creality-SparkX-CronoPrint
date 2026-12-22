using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SparkXPrintConsole
{
    /// <summary>Finds the printer in the local network when it does not answer at the configured address.</summary>
    public static class PrinterDiscovery
    {
        private const string IpCacheFileName = "printer_ip.cache";
        private const int ParallelProbes = 24;

        private static readonly TimeSpan KnownHostTimeout = TimeSpan.FromSeconds(3);
        private static readonly TimeSpan ScanTimeout = TimeSpan.FromSeconds(1.5);
        private static readonly HttpClient Http = new(new SocketsHttpHandler { ConnectTimeout = KnownHostTimeout });

        public static Task<bool> IsMoonrakerAsync(string host, int port) =>
            ProbeAsync(host, port, KnownHostTimeout, CancellationToken.None);

        /// <summary>Tries the address found by the report script, then every host of the known networks.</summary>
        public static async Task<string?> FindAsync(string configuredHost, int port)
        {
            var cachedIp = ReadCachedIp();
            if (cachedIp != null && cachedIp != configuredHost && await IsMoonrakerAsync(cachedIp, port)) return cachedIp;

            var networks = new[] { configuredHost, cachedIp, GetLocalIp() }
                .Select(GetNetworkPrefix)
                .OfType<string>()
                .Distinct();
            foreach (var network in networks)
            {
                var foundIp = await ScanNetworkAsync(network, port);
                if (foundIp != null) return foundIp;
            }
            return null;
        }

        private static async Task<string?> ScanNetworkAsync(string networkPrefix, int port)
        {
            string? foundIp = null;
            using var stop = new CancellationTokenSource();
            var options = new ParallelOptions { MaxDegreeOfParallelism = ParallelProbes, CancellationToken = stop.Token };
            var hosts = Enumerable.Range(1, 254).Select(number => $"{networkPrefix}.{number}");
            try
            {
                await Parallel.ForEachAsync(hosts, options, async (host, cancellation) =>
                {
                    if (await ProbeAsync(host, port, ScanTimeout, cancellation))
                    {
                        Interlocked.CompareExchange(ref foundIp, host, null);
                        stop.Cancel();
                    }
                });
            }
            catch (OperationCanceledException) { } // Found: the remaining hosts are not needed
            return foundIp;
        }

        private static async Task<bool> ProbeAsync(string host, int port, TimeSpan timeout, CancellationToken cancellation)
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            limit.CancelAfter(timeout);
            try
            {
                var json = await Http.GetStringAsync($"http://{host}:{port}/server/info", limit.Token);
                using var doc = JsonDocument.Parse(json);
                return doc.RootElement.TryGetProperty("result", out _);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>Address stored by generate_printer_report.py, in this folder or in one that contains it.</summary>
        private static string? ReadCachedIp()
        {
            try
            {
                for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder != null; folder = folder.Parent)
                {
                    var path = Path.Combine(folder.FullName, IpCacheFileName);
                    if (!File.Exists(path)) continue;

                    var ip = File.ReadAllText(path).Trim();
                    return IPAddress.TryParse(ip, out _) ? ip : null;
                }
            }
            catch { }
            return null;
        }

        private static string? GetLocalIp()
        {
            try
            {
                // Connecting a UDP socket sends nothing: it only selects the network card in use
                using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                socket.Connect("8.8.8.8", 80);
                return ((IPEndPoint)socket.LocalEndPoint!).Address.ToString();
            }
            catch
            {
                return null;
            }
        }

        private static string? GetNetworkPrefix(string? host)
        {
            if (!IPAddress.TryParse(host, out var address) || address.AddressFamily != AddressFamily.InterNetwork) return null;
            return string.Join('.', address.GetAddressBytes().Take(3));
        }
    }
}
