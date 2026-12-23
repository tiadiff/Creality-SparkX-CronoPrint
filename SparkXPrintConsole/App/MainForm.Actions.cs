using System.Diagnostics;
using System.Net;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;

namespace SparkXPrintConsole
{
    // What the page asks for
    public partial class MainForm
    {
        private async void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            string? action = null;
            try
            {
                using var doc = JsonDocument.Parse(e.WebMessageAsJson);
                action = doc.RootElement.GetProperty("action").GetString();

                // WebView2 delivers nothing else until this handler returns: the dialogs have to open after it
                await Task.Yield();
                await RunActionAsync(action, doc.RootElement);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"WebMessage error: {ex}");
                var failure = action switch
                {
                    "download_gcode" => "Download non riuscito",
                    "export_csv" => "Esportazione non riuscita",
                    "delete_jobs" => "Eliminazione non riuscita",
                    "save_backup" => "Copia non riuscita",
                    "restore_backup" => "Ripristino non riuscito",
                    "open_guide" => "Guida non aperta",
                    _ => "Operazione non riuscita"
                };
                PostNotice($"{failure}: {DescribeError(ex)}", "error");
            }
        }

        private async Task RunActionAsync(string? action, JsonElement message)
        {
            switch (action)
            {
                case "sync":
                    await SyncWithPrinterAsync();
                    break;

                case "reprint":
                    await ReprintAsync(message.GetProperty("filename").GetString() ?? "");
                    break;

                case "download_gcode":
                    await DownloadGcodeAsync(message.GetProperty("filename").GetString() ?? "");
                    break;

                case "export_csv":
                    var jobsByKey = _currentJobs.ToLookup(job => job.Key);
                    ExportJobsToCsv(ReadJobKeys(message).SelectMany(key => jobsByKey[key]).ToList());
                    break;

                case "delete_jobs":
                    DeleteArchivedJobs(ReadJobKeys(message));
                    break;

                case "test_notification":
                    _desktop.Notify("Avviso di prova", "Gli avvisi della console appariranno qui.");
                    break;

                case "test_connection":
                    var testIp = message.GetProperty("ip").GetString() ?? "";
                    var testPort = message.GetProperty("port").GetInt32();
                    PostJsonToWeb(new { type = "test_conn_result", success = await PrinterDiscovery.IsMoonrakerAsync(testIp, testPort) });
                    break;

                case "save_settings":
                    _settings.PrinterIp = message.GetProperty("ip").GetString() ?? _settings.PrinterIp;
                    _settings.PrinterPort = message.GetProperty("port").GetInt32();
                    _settings.PollIntervalSeconds = message.GetProperty("pollInterval").GetInt32();
                    _settings.NotifyPrintEvents = message.GetProperty("notifyPrintEvents").GetBoolean();
                    _settingsError = null;
                    SaveSettings();

                    StartPolling();
                    ForgetLiveStatus();
                    PostSettings();
                    await Task.WhenAll(PollLiveStatusAsync(), SyncWithPrinterAsync(repeatIfRunning: true));
                    break;

                case "prices_changed":
                    _settings.CostPerKg = message.GetProperty("costPerKg").GetDouble();
                    _settings.FilamentPrices = message.GetProperty("filamentPrices").Deserialize<Dictionary<string, double>>() ?? new();
                    SaveSettings();
                    break;

                case "theme_changed":
                    _settings.Theme = message.GetProperty("theme").GetString() ?? _settings.Theme;
                    SaveSettings();
                    ApplyTheme();
                    break;

                case "view_changed":
                    _settings.LastViewMode = message.GetProperty("viewMode").GetString() ?? _settings.LastViewMode;
                    SaveSettings();
                    break;

                case "maintenance_changed":
                    var tasks = message.GetProperty("tasks").Deserialize<List<MaintenanceTask>>() ?? new();
                    SaveFile("maintenance", "Manutenzione non salvata", () => MaintenancePlan.Save(tasks));
                    break;

                case "spools_changed":
                    var spools = message.GetProperty("spools").Deserialize<List<Spool>>() ?? new();
                    SaveFile("spools", "Bobine non salvate", () => SpoolRack.Save(spools));
                    break;

                case "spool_short":
                    var warning = message.GetProperty("text").GetString() ?? "";
                    if (_settings.NotifyPrintEvents) _desktop.Notify("Filamento in esaurimento", warning, ToolTipIcon.Warning);
                    break;

                case "open_data_folder":
                    Directory.CreateDirectory(UserData.Folder);
                    OpenWithWindows(UserData.Folder);
                    break;

                case "open_guide":
                    var guide = Path.Combine(AppContext.BaseDirectory, "Guida_SparkX_Console.pdf");
                    if (File.Exists(guide)) OpenWithWindows(guide);
                    else PostNotice("La guida non è accanto al programma: scaricala di nuovo con la console.", "error");
                    break;

                case "save_backup":
                    SaveBackup();
                    break;

                case "restore_backup":
                    RestoreBackup();
                    break;

                case "note_changed":
                    _unsavedNotes[message.GetProperty("jobKey").GetString() ?? ""] = message.GetProperty("text").GetString() ?? "";
                    _noteTimer.Stop();
                    _noteTimer.Start();
                    break;

                case "get_breakdown":
                    await SendBreakdownAsync(message.GetProperty("jobKey").GetString() ?? "");
                    break;
            }
        }

        /// <summary>A folder or a document, with the program that Windows uses for it.</summary>
        private static void OpenWithWindows(string path) =>
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();

        private static IEnumerable<string> ReadJobKeys(JsonElement message) =>
            message.GetProperty("jobKeys").EnumerateArray().Select(key => key.GetString() ?? "");

        private async Task SendBreakdownAsync(string jobKey)
        {
            PrintFeatureBreakdown? breakdown = null;
            string? printerError = null;
            var job = FindJob(jobKey);
            if (job != null)
            {
                var address = PrinterAddress;
                try
                {
                    breakdown = await Task.Run(() => PrinterService.ComputeFeatureBreakdownAsync(address.ip, address.port, job));
                }
                catch (Exception ex)
                {
                    printerError = DescribeError(ex);
                }
            }

            // A sync may have replaced the list during the analysis
            var currentJob = FindJob(jobKey);
            if (breakdown != null && currentJob != null)
            {
                currentJob.Breakdown = breakdown;
                SaveHistory();
                // The page shows the breakdown of the print in progress from its live status
                if (currentJob.Status == "in_progress") await PollLiveStatusAsync();
            }

            PostJsonToWeb(new
            {
                type = "breakdown_ready",
                jobKey,
                breakdown,
                error = breakdown == null
                    ? $"Analisi non riuscita: {printerError ?? "il G-Code di questa stampa non è più sulla stampante, o è stato sostituito."}"
                    : null,
                isPrinterFailure = printerError != null
            });
        }

        private async Task ReprintAsync(string filename)
        {
            var name = Path.GetFileName(filename);
            try
            {
                PostNotice($"Avvio della stampa di {name}...", "busy");
                await PrinterService.StartReprintAsync(_settings.PrinterIp, _settings.PrinterPort, filename);
                PostNotice($"Stampa avviata: {name}");
            }
            catch (HttpRequestException ex) when (ex.StatusCode != null)
            {
                PostNotice($"La stampante ha rifiutato la stampa di {name}: verifica che sia pronta e che il file sia ancora nella sua memoria.", "error");
            }
            catch (OperationCanceledException)
            {
                PostNotice($"La stampante non ha confermato l'avvio di {name}: controlla sul suo display se la stampa è partita prima di riprovare.", "error");
            }
            await PollLiveStatusAsync();
        }

        private async Task DownloadGcodeAsync(string filename)
        {
            var name = Path.GetFileName(filename);
            using var dialog = new SaveFileDialog
            {
                FileName = name,
                Filter = "File G-code (*.gcode)|*.gcode|Tutti i file (*.*)|*.*",
                Title = "Salva file G-code"
            };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;

            try
            {
                PostNotice($"Download di {name} in corso...", "busy");
                await PrinterService.DownloadGcodeAsync(_settings.PrinterIp, _settings.PrinterPort, filename, dialog.FileName);
                PostNotice($"G-code salvato in {dialog.FileName}");
            }
            catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
            {
                PostNotice($"{name} non è più nella memoria della stampante.", "error");
            }
        }

        private void ExportJobsToCsv(List<PrintJob> jobs)
        {
            SaveNotes();
            var notes = JobNotes.Find(jobs);
            using var dialog = new SaveFileDialog
            {
                FileName = $"registro_stampe_{DateTime.Now:yyyyMMdd_HHmm}.csv",
                Filter = "File CSV (*.csv)|*.csv|Tutti i file (*.*)|*.*",
                Title = "Esporta registro in CSV"
            };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;

            JobsCsv.Write(dialog.FileName, jobs, notes, _settings);
            PostNotice($"{(jobs.Count == 1 ? "Esportato 1 lavoro" : $"Esportati {jobs.Count} lavori")} in {dialog.FileName}");
        }
    }
}
