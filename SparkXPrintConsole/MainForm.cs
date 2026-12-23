using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace SparkXPrintConsole
{
    public class MainForm : Form
    {
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        private const int FailuresBeforeOffline = 3;

        /// <summary>With the PC asleep nobody asks the printer: in more time than this a print can start and end unseen.</summary>
        private static readonly TimeSpan UnseenTime = TimeSpan.FromMinutes(2);

        /// <summary>The printer writes its history some time after a change of state: when it is still old, it is read again.</summary>
        private static readonly TimeSpan[] HistoryUpdateDelays =
        {
            TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(12), TimeSpan.FromSeconds(45)
        };

        /// <summary>A shorter pause is not worth a notice: the printer went on, or somebody is next to it.</summary>
        private static readonly TimeSpan PauseToNotify = TimeSpan.FromMinutes(1);

        /// <summary>When the page closes twice in so little time, the user decides whether to try again.</summary>
        private static readonly TimeSpan PageFailureInterval = TimeSpan.FromSeconds(30);

        private readonly DesktopStatus _desktop;
        private WebView2? _webView;
        private DateTime _lastPageFailure = DateTime.MinValue;
        private AppSettings _settings = new();
        private List<PrintJob> _currentJobs = new();
        private readonly System.Windows.Forms.Timer _pollTimer = new();
        private bool _isSyncing = false;
        private bool _resyncRequested = false;

        /// <summary>Until the stored history is read, the console must not save another one in its place.</summary>
        private bool _isHistoryLoaded = false;

        /// <summary>
        /// Why the stored settings are not in use, null when they are. Until the user confirms the others, the console must
        /// not save them.
        /// </summary>
        private string? _settingsError = null;

        /// <summary>Address of the poll that is waiting for its answer.</summary>
        private (string ip, int port)? _pollInFlight = null;
        private int _consecutivePollFailures = 0;
        private bool _isOffline = false;

        /// <summary>Last answer of the printer, null before the first one.</summary>
        private LivePrinterStatus? _lastStatus = null;
        private DateTime _lastAnswerUtc = DateTime.MinValue;

        /// <summary>Print in progress at the last sync, until its end is told.</summary>
        private PrintJob? _runningJob = null;

        /// <summary>Start of the pause that is still to be told.</summary>
        private DateTime? _pausedSince = null;

        /// <summary>Notes that the user is writing, by the key of their job.</summary>
        private readonly Dictionary<string, string> _unsavedNotes = new();

        /// <summary>It starts again at every key: when it ends, the user has stopped writing.</summary>
        private readonly System.Windows.Forms.Timer _noteTimer = new() { Interval = 400 };

        private (string ip, int port) PrinterAddress => (_settings.PrinterIp, _settings.PrinterPort);

        public MainForm()
        {
            InitializeComponent();
            ApplyDarkTitleBar();
            _desktop = new DesktopStatus(this);
            this.FormClosed += (s, e) => _desktop.Dispose();
            LoadSettings();

            _pollTimer.Interval = Math.Max(1000, _settings.PollIntervalSeconds * 1000);
            _pollTimer.Tick += async (s, e) => await PollLiveStatusAsync();

            _noteTimer.Tick += (s, e) => SaveNotes();
            this.FormClosing += (s, e) => SaveNotes();
        }

        private void InitializeComponent()
        {
            using (var icon = typeof(MainForm).Assembly.GetManifestResourceStream("app.ico")!) this.Icon = new Icon(icon);
            this.Text = DesktopStatus.DefaultTitle;
            this.MinimumSize = FitToScreen(1000, 650);
            this.Size = FitToScreen(1400, 900);
            this.StartPosition = FormStartPosition.CenterScreen;
            this.BackColor = Color.FromArgb(7, 9, 12);

            this.Load += async (s, e) => await OpenPageAsync();
        }

        /// <summary>Window size for the scale of the screen, never larger than the screen itself.</summary>
        private Size FitToScreen(int width, int height)
        {
            var scale = this.DeviceDpi / 96.0;
            var available = Screen.FromPoint(Cursor.Position).WorkingArea;
            return new Size(
                Math.Min((int)(width * scale), available.Width),
                Math.Min((int)(height * scale), available.Height));
        }

        private void ApplyDarkTitleBar()
        {
            try
            {
                int darkMode = 1;
                DwmSetWindowAttribute(this.Handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref darkMode, sizeof(int));
            }
            catch { }
        }

        /// <summary>A new control starts new processes: this opens the page again too, when the ones it had are gone.</summary>
        private async Task OpenPageAsync()
        {
            try
            {
                var wwwroot = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "wwwroot");
                if (!File.Exists(Path.Combine(wwwroot, "index.html")))
                {
                    MessageBox.Show(this, $"Pagina della console non trovata in {wwwroot}.", "Errore", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }

                var webView = new WebView2
                {
                    Dock = DockStyle.Fill,
                    DefaultBackgroundColor = this.BackColor, // No white flash before the page
                    AllowExternalDrop = false // A file dropped by mistake would replace the console
                };
                _webView = webView;
                this.Controls.Add(webView);

                var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(Path.GetTempPath(), "SparkXPrintConsole_UserData"));
                await webView.EnsureCoreWebView2Async(env);

                webView.CoreWebView2.WebMessageReceived += OnWebMessageReceived;
                webView.CoreWebView2.ProcessFailed += async (_, failure) => await RecoverPageAsync(webView, failure);
                webView.NavigationCompleted += OnNavigationCompleted;
                WatchCamera(webView);

                // Not a ".local" name: it would be searched in the network first, and the page would show two seconds later
                webView.CoreWebView2.SetVirtualHostNameToFolderMapping(
                    "sparkx.example", wwwroot, CoreWebView2HostResourceAccessKind.Allow);
                webView.CoreWebView2.Navigate("http://sparkx.example/index.html");
            }
            catch (Exception ex)
            {
                if (IsDisposed) return; // Closed in the meantime
                MessageBox.Show(this, $"Inizializzazione WebView2 fallita: {ex.Message}", "Errore", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        /// <summary>Without its processes the page would stay empty, while the console goes on.</summary>
        private async Task RecoverPageAsync(WebView2 webView, CoreWebView2ProcessFailedEventArgs failure)
        {
            if (failure.ProcessFailedKind == CoreWebView2ProcessFailedKind.FrameRenderProcessExited)
            {
                foreach (var frame in failure.FrameInfosForFailedProcess) PostCameraContent(frame.Name, isError: true);
                return;
            }

            var isPageGone = failure.ProcessFailedKind is
                CoreWebView2ProcessFailedKind.RenderProcessExited or CoreWebView2ProcessFailedKind.BrowserProcessExited;
            await Task.Yield(); // The control cannot be disposed during one of its events
            if (!isPageGone || IsDisposed || webView != _webView) return;

            _webView = null;
            webView.Dispose();

            var isRepeated = DateTime.Now - _lastPageFailure < PageFailureInterval;
            _lastPageFailure = DateTime.Now;
            if (isRepeated)
            {
                var answer = MessageBox.Show(
                    this, "La pagina della console si è chiusa di nuovo in modo imprevisto. Riaprirla?", this.Text,
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (answer != DialogResult.Yes) return;
            }
            await OpenPageAsync();
        }

        /// <summary>
        /// The camera is another site, in frames of the page: the page cannot know whether it answered,
        /// nor see the keys that are pressed in it.
        /// </summary>
        private void WatchCamera(WebView2 webView)
        {
            webView.CoreWebView2.FrameCreated += (_, created) =>
                created.Frame.ContentLoading += (_, content) => PostCameraContent(created.Frame.Name, content.IsErrorPage);

            webView.KeyDown += (_, key) =>
            {
                if (key.KeyCode == Keys.Escape) PostJsonToWeb(new { type = "escape_pressed" });
            };
        }

        private void PostCameraContent(string frameId, bool isError) =>
            PostJsonToWeb(new { type = "camera_content", frameId, isError });

        private async void OnNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
        {
            // 1. First send cached history immediately so the user sees everything instantly
            LoadHistory();
            SaveNotes();

            var (notes, notesError) = ReadNotes();
            var (maintenance, maintenanceError) = TryRead(MaintenancePlan.Load);
            var (spools, spoolsError) = TryRead(SpoolRack.Load);
            var initPayload = new
            {
                type = "init",
                jobs = _currentJobs,
                notes,
                notesError,
                costPerKg = _settings.CostPerKg,
                printerIp = _settings.PrinterIp,
                printerPort = _settings.PrinterPort,
                pollInterval = _settings.PollIntervalSeconds,
                notifyPrintEvents = _settings.NotifyPrintEvents,
                viewMode = _settings.LastViewMode,
                maintenance,
                maintenanceError,
                spools,
                spoolsError,
                dataFolder = UserData.Folder
            };
            PostJsonToWeb(initPayload);
            if (_settingsError != null) PostNotice(_settingsError, "error", "settings");

            // 2. Start polling timer for live print telemetries
            _pollTimer.Start();

            // 3. Read the live status and trigger the initial background sync
            await Task.WhenAll(PollLiveStatusAsync(), SyncWithPrinterAsync());
        }

        private void PostSettings()
        {
            PostJsonToWeb(new
            {
                type = "settings_updated",
                costPerKg = _settings.CostPerKg,
                printerIp = _settings.PrinterIp,
                printerPort = _settings.PrinterPort,
                pollInterval = _settings.PollIntervalSeconds,
                notifyPrintEvents = _settings.NotifyPrintEvents
            });
        }

        /// <summary>
        /// Every source has one notice: the next one takes its place, and a null message removes it. An "info" goes away by
        /// itself, a "busy" with the next notice, an "error" and a "summary" when the user closes them.
        /// </summary>
        private void PostNotice(string? message, string kind = "info", string source = "action") =>
            PostJsonToWeb(new { type = "notice", message, kind, source });

        private void LoadSettings()
        {
            try
            {
                _settings = AppSettings.Load();
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                _settingsError = $"Impossibile leggere {UserData.PathOf(AppSettings.SettingsFile)}: la console usa le impostazioni iniziali, finché non le salvi di nuovo.";
            }
        }

        private void SaveSettings()
        {
            if (_settingsError == null) SaveFile("settings", "Impostazioni non salvate", _settings.Save);
        }

        /// <summary>Only the first time that it can: while another program keeps the file busy, every sync tries again.</summary>
        private void LoadHistory()
        {
            if (_isHistoryLoaded) return;

            try
            {
                _currentJobs = ReadStoredHistory();
                _isHistoryLoaded = true;
                PostNotice(null, source: "history");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                PostNotice(
                    $"Impossibile leggere {UserData.PathOf(PrinterService.HistoryFile)}: forse è aperto in un altro programma. Finché non riesce a leggerlo, la console non salva lo storico.",
                    "error", "history");
            }
        }

        private List<PrintJob> ReadStoredHistory()
        {
            try
            {
                return PrinterService.LoadHistory();
            }
            catch (JsonException)
            {
                var damagedPath = UserData.SetAside(PrinterService.HistoryFile);
                PostNotice(
                    $"Lo storico della console era danneggiato: riparte da quello della stampante. Il file danneggiato è in {damagedPath}",
                    "error", "history_damaged");
                return new();
            }
        }

        private void SaveHistory()
        {
            if (_isHistoryLoaded) SaveFile("history", "Storico non salvato", () => PrinterService.SaveHistory(_currentJobs));
        }

        /// <summary>A failure stays on screen until a later try succeeds, or the user closes its notice.</summary>
        private void SaveFile(string source, string failure, Action save)
        {
            try
            {
                save();
                PostNotice(null, source: source);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                PostNotice($"{failure} in {UserData.Folder}: {DescribeError(ex)}", "error", source);
            }
        }

        private async Task PollLiveStatusAsync()
        {
            var address = PrinterAddress;
            if (_pollInFlight == address) return; // A slow printer does not need more requests

            _pollInFlight = address;
            try
            {
                var status = await PrinterService.GetLiveStatusAsync(address.ip, address.port, _settings.CostPerKg);
                // The address changed while waiting: this answer is about the previous one
                if (address == PrinterAddress) ShowLiveStatus(status);
            }
            finally
            {
                if (_pollInFlight == address) _pollInFlight = null;
            }
        }

        private void ShowLiveStatus(LivePrinterStatus status)
        {
            if (status.IsConnected)
            {
                // A print that started or ended changed the history, and so may have done the time without answers
                var isUnseen = DateTime.UtcNow - _lastAnswerUtc > UnseenTime;
                var isHistoryOld = _isOffline || (_lastStatus != null && (isUnseen || !status.IsSamePrint(_lastStatus)));

                NotifyLongPause(status);
                _isOffline = false;
                _consecutivePollFailures = 0;
                _lastStatus = status;
                _lastAnswerUtc = DateTime.UtcNow;
                if (isHistoryOld) _ = SyncSoonAsync();
            }
            else
            {
                _consecutivePollFailures++;
                // Only show the offline state after some consecutive failed polls to prevent transient banner flickering
                if (_consecutivePollFailures < FailuresBeforeOffline && _lastStatus != null) return;

                _isOffline = true;
            }

            _desktop.Show(status);
            PostJsonToWeb(new
            {
                type = "live_status",
                status
            });
        }

        /// <summary>To be called when the address changes: what the polls learned is about the previous one.</summary>
        private void ForgetLiveStatus()
        {
            _isOffline = false;
            _consecutivePollFailures = 0;
            _lastStatus = null;
            _pausedSince = null;
        }

        private void NotifyLongPause(LivePrinterStatus status)
        {
            if (status.State != "paused") _pausedSince = null;
            else if (_lastStatus?.State == "printing") _pausedSince = DateTime.Now;

            if (DateTime.Now - _pausedSince >= PauseToNotify)
            {
                _pausedSince = null;
                if (_settings.NotifyPrintEvents) _desktop.NotifyPause(status);
            }
        }

        /// <summary>
        /// To be called after every sync: the history tells how the print that was running ended. Until the printer had all
        /// the time it needs, a print without its usage is one that the printer has not closed yet: afterwards it is one that
        /// a power cut interrupted.
        /// </summary>
        private void NotifyPrintEnd(bool isHistoryFinal = false)
        {
            var endedJob = _currentJobs.FirstOrDefault(job => job.Key == _runningJob?.Key && job.Status != "in_progress");
            if (endedJob is { IsArchived: true })
            {
                _runningJob = null; // The printer has forgotten it: nobody can tell how it ended
            }
            else if (endedJob != null && (endedJob.UsageRecorded || isHistoryFinal))
            {
                _runningJob = null;
                if (_settings.NotifyPrintEvents) _desktop.NotifyPrintEnd(endedJob);
            }

            _runningJob = _currentJobs.FirstOrDefault(job => job.Status == "in_progress") ?? _runningJob;
        }

        /// <summary>Keys of the prints that ended since the last sync, for example while the console was closed.</summary>
        private List<string> FindEndedJobs(List<PrintJob> knownJobs, List<PrintJob> jobs)
        {
            var knownByKey = knownJobs.ToLookup(job => job.Key);
            var jobsOnPrinter = jobs.Where(job => !job.IsArchived).ToList();

            // At the first sync, or with another printer, the whole history is new
            if (!jobsOnPrinter.Any(job => knownByKey.Contains(job.Key))) return new();

            var endedJobKeys = jobsOnPrinter
                .Where(job => job.Status != "in_progress" && job.ResumedBy == null)
                .Where(job => knownByKey[job.Key].FirstOrDefault() is null or { Status: "in_progress" })
                .Select(job => job.Key)
                .ToList();
            // The end of the print that was running has its own notification
            return endedJobKeys.All(key => key == _runningJob?.Key) ? new() : endedJobKeys;
        }

        /// <summary>The printer was reset, or somebody cleaned its history: the user has to know that nothing was lost.</summary>
        private void TellArchivedJobs(List<PrintJob> knownJobs, List<PrintJob> jobs)
        {
            var archivedKeys = knownJobs.Where(job => job.IsArchived).Select(job => job.Key).ToHashSet();
            var count = jobs.Count(job => job.IsArchived && !archivedKeys.Contains(job.Key));
            if (count == 0)
            {
                // The printer can give its history back: what the notice says is no longer true
                if (jobs.Any(job => !job.IsArchived && archivedKeys.Contains(job.Key))) PostNotice(null, source: "archive");
                return;
            }

            PostNotice(
                count == 1
                    ? "Un lavoro non è più nello storico della stampante: la console lo conserva nell'archivio."
                    : $"{count} lavori non sono più nello storico della stampante: la console li conserva nell'archivio.",
                "summary", "archive");
        }

        private async Task SyncSoonAsync()
        {
            foreach (var delay in HistoryUpdateDelays)
            {
                await Task.Delay(delay);
                if (_isOffline) return; // The history is read when the printer comes back

                await SyncWithPrinterAsync(repeatIfRunning: true);
                if (!IsHistoryBehind()) return;
            }
            NotifyPrintEnd(isHistoryFinal: true);
        }

        /// <summary>The history does not know yet that a print has started, or how it ended.</summary>
        private bool IsHistoryBehind()
        {
            var isPrinting = _lastStatus?.PrintingFile.Length > 0;
            var hasPrint = _currentJobs.Any(job => job.Status == "in_progress");
            return isPrinting != hasPrint || (!isPrinting && _runningJob != null);
        }

        /// <summary>Reads the history from the printer. What changes during a sync may need another one.</summary>
        private async Task SyncWithPrinterAsync(bool repeatIfRunning = false)
        {
            if (_isSyncing)
            {
                _resyncRequested |= repeatIfRunning;
                return;
            }

            _isSyncing = true;
            try
            {
                do
                {
                    _resyncRequested = false;
                    PostJsonToWeb(new { type = "sync_started" });
                    await SyncOnceAsync();
                }
                while (_resyncRequested);
            }
            finally
            {
                _isSyncing = false;
            }
        }

        /// <summary>Always ends with "history_updated" or "sync_failed", unless the address changes: the sync is then repeated.</summary>
        private async Task SyncOnceAsync()
        {
            try
            {
                LoadHistory();
                string? notice = null;
                var address = PrinterAddress;

                if (!await PrinterDiscovery.IsMoonrakerAsync(address.ip, address.port))
                {
                    PostJsonToWeb(new
                    {
                        type = "sync_started",
                        message = $"Stampante non raggiungibile a {address.ip}:{address.port}: ricerca nella rete locale in corso..."
                    });
                    var foundIp = await PrinterDiscovery.FindAsync(address.ip, address.port);
                    if (address != PrinterAddress) return;

                    if (foundIp == null)
                    {
                        PostSyncFailed($"Stampante non trovata nella rete locale sulla porta {address.port}. Controlla che sia accesa e collegata, oppure correggi l'indirizzo in Impostazioni.");
                        return;
                    }

                    if (foundIp != address.ip)
                    {
                        address.ip = foundIp;
                        _settings.PrinterIp = foundIp;
                        SaveSettings();
                        PostSettings();
                        notice = $"Stampante trovata all'indirizzo {foundIp}: configurazione aggiornata.";
                        ForgetLiveStatus();
                        _ = PollLiveStatusAsync();
                    }
                }

                var costPerKg = _settings.CostPerKg;
                var knownJobs = _currentJobs;
                var jobs = await Task.Run(() => PrinterService.SyncHistoryAsync(address.ip, address.port, costPerKg, knownJobs));
                if (address != PrinterAddress) return;

                // The user may have deleted some of them in the meantime
                var currentKeys = _currentJobs.Select(job => job.Key).ToHashSet();
                jobs.RemoveAll(job => job.IsArchived && !currentKeys.Contains(job.Key));

                var endedJobKeys = FindEndedJobs(knownJobs, jobs);
                _currentJobs = jobs;
                SaveHistory();
                NotifyPrintEnd();
                var (notes, notesError) = ReadNotes();
                PostJsonToWeb(new
                {
                    type = "history_updated",
                    jobs = _currentJobs,
                    notes,
                    notesError,
                    endedJobKeys,
                    notice
                });
                TellArchivedJobs(knownJobs, jobs);
            }
            catch (Exception ex)
            {
                PostSyncFailed($"Sincronizzazione non riuscita: {DescribeError(ex)}");
            }
        }

        /// <summary>Notes by the key of their job, or why their file cannot be read.</summary>
        private (Dictionary<string, string>? notes, string? error) ReadNotes()
        {
            var (notes, error) = TryRead(() => JobNotes.Find(_currentJobs));
            return (notes, error == null ? null : $"Note personali non lette: {error}");
        }

        /// <summary>What the user wrote, or why it cannot be read.</summary>
        private static (T? content, string? error) TryRead<T>(Func<T> read) where T : class
        {
            try
            {
                return (read(), null);
            }
            catch (InvalidDataException ex)
            {
                return (null, ex.Message);
            }
        }

        /// <summary>To be called when the user stops writing, closes the window or needs the notes in their file.</summary>
        private void SaveNotes()
        {
            _noteTimer.Stop();
            foreach (var (jobKey, text) in _unsavedNotes) SaveNote(jobKey, text);
            _unsavedNotes.Clear();
        }

        /// <summary>Always answers with "note_saved", because the page keeps the text until it knows that it is safe.</summary>
        private void SaveNote(string jobKey, string text)
        {
            string? error = null;
            try
            {
                var job = FindJob(jobKey) ?? throw new InvalidOperationException("la stampa non è più nello storico.");
                JobNotes.Save(job, text);
            }
            catch (Exception ex)
            {
                error = DescribeError(ex);
            }
            PostJsonToWeb(new { type = "note_saved", jobKey, text, error });
        }

        private PrintJob? FindJob(string jobKey) => _currentJobs.FirstOrDefault(job => job.Key == jobKey);

        /// <summary>With their notes. Only the archived ones: a sync would bring the others back.</summary>
        private void DeleteArchivedJobs(IEnumerable<string> jobKeys)
        {
            SaveNotes();
            var keys = jobKeys.ToHashSet();
            var deletedJobs = _currentJobs.Where(job => job.IsArchived && keys.Contains(job.Key)).ToList();
            JobNotes.Delete(deletedJobs);

            // A sync may be reading the old list
            _currentJobs = _currentJobs.Except(deletedJobs).ToList();
            SaveHistory();

            var (notes, notesError) = ReadNotes();
            PostJsonToWeb(new { type = "jobs_deleted", jobs = _currentJobs, notes, notesError });
            PostNotice(deletedJobs.Count == 1
                ? "Eliminato 1 lavoro dall'archivio."
                : $"Eliminati {deletedJobs.Count} lavori dall'archivio.");
        }

        private void PostSyncFailed(string reason)
        {
            var message = _currentJobs.Count > 0
                ? $"{reason} I dati mostrati sono quelli dell'ultima sincronizzazione."
                : reason;
            PostJsonToWeb(new { type = "sync_failed", message });
        }

        private async Task SendBreakdownAsync(string jobKey)
        {
            PrintFeatureBreakdown? breakdown = null;
            string? printerError = null;
            var job = FindJob(jobKey);
            if (job != null)
            {
                var address = PrinterAddress;
                var costPerKg = _settings.CostPerKg;
                try
                {
                    breakdown = await Task.Run(() => PrinterService.ComputeFeatureBreakdownAsync(address.ip, address.port, job, costPerKg));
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
                    _settings.CostPerKg = message.GetProperty("costPerKg").GetDouble();
                    _settings.PollIntervalSeconds = message.GetProperty("pollInterval").GetInt32();
                    _settings.NotifyPrintEvents = message.GetProperty("notifyPrintEvents").GetBoolean();
                    _settingsError = null;
                    SaveSettings();

                    _pollTimer.Interval = Math.Max(1000, _settings.PollIntervalSeconds * 1000);
                    ForgetLiveStatus();
                    PostSettings();
                    await Task.WhenAll(PollLiveStatusAsync(), SyncWithPrinterAsync(repeatIfRunning: true));
                    break;

                case "cost_changed":
                    _settings.CostPerKg = message.GetProperty("costPerKg").GetDouble();
                    SaveSettings();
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
                    Process.Start(new ProcessStartInfo(UserData.Folder) { UseShellExecute = true })?.Dispose();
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

        private static IEnumerable<string> ReadJobKeys(JsonElement message) =>
            message.GetProperty("jobKeys").EnumerateArray().Select(key => key.GetString() ?? "");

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

            // A spreadsheet expects the separators of the language of the PC
            var culture = CultureInfo.CurrentCulture;
            var decimalSeparator = culture.NumberFormat.NumberDecimalSeparator;
            var separator = culture.TextInfo.ListSeparator;
            if (separator == decimalSeparator) separator = ";";

            var header = new[]
            {
                "ID", "Progetto", "NomeFile", "Stato", "DataAvvio", "DataFine", "NozzleMm", "LayerMm",
                "ProfiloProcesso", "ProfiloStampante", "InfillPct", "TramaInfill", "Pareti", "Supporti", "Stiratura",
                "DurataSecondi", "DurataFormattata", "StimaSlicer", "FilamentoGrammi", "FilamentoMetri", "CostoEUR",
                "TipoFilamento", "ProfiloFilamento", "TempNozzle", "TempPiatto", "VelocitaPareteMmS", "VelocitaTravelMmS",
                "Note"
            };
            var rows = jobs.Select(j =>
            {
                // A job that was never closed has no recorded duration and usage: empty cells, not zeros
                string Recorded(string value) => j.UsageRecorded ? value : "";
                var cost = j.FilamentG * _settings.CostPerKg / 1000.0;

                return new[]
                {
                    // With the "#" a spreadsheet does not read 0000E1 as a number
                    $"#{j.JobId}", j.ProjectName, j.Filename, j.Status, j.StartTime, j.EndTime,
                    j.NozzleDiameter, j.LayerHeight, j.PrintProfile, j.PrinterProfile,
                    j.InfillDensity, j.InfillPattern, j.WallLoops, j.SupportLabel, j.IroningType,
                    Recorded(j.PrintDuration.ToString("0.##", culture)), Recorded(j.PrintDurationStr), j.TimeEstStr,
                    Recorded(j.FilamentG.ToString("0.##", culture)), Recorded(j.FilamentM.ToString("0.##", culture)),
                    Recorded(cost.ToString("F2", culture)), j.FilamentType, j.FilamentName,
                    j.NozzleTemp, j.BedTemp, j.OuterWallSpeed, j.TravelSpeed,
                    notes.GetValueOrDefault(j.Key, "")
                };
            });

            string FormatField(string value)
            {
                // The settings read from the G-Code always have the point
                if (Regex.IsMatch(value, @"^\d+\.\d+%?$")) value = value.Replace(".", decimalSeparator);

                // A spreadsheet runs what looks like a formula, unless it follows a tab. The tab is not shown
                if (value.Length > 0 && "=+-@".Contains(value[0])) value = "\t" + value;

                var needsQuotes = value.Contains(separator) || value.IndexOfAny(new[] { '"', '\t', '\r', '\n' }) >= 0;
                return needsQuotes ? $"\"{value.Replace("\"", "\"\"")}\"" : value;
            }

            var lines = rows.Prepend(header).Select(fields => string.Join(separator, fields.Select(FormatField)));
            File.WriteAllLines(dialog.FileName, lines, Encoding.UTF8);
            PostNotice($"{(jobs.Count == 1 ? "Esportato 1 lavoro" : $"Esportati {jobs.Count} lavori")} in {dialog.FileName}");
        }

        /// <summary>Reason of a failure, to complete the sentence that tells what failed.</summary>
        private static string DescribeError(Exception ex) => ex switch
        {
            HttpRequestException { StatusCode: { } code } => $"la stampante ha risposto con l'errore {(int)code}.",
            HttpRequestException or HttpIOException or OperationCanceledException
                or IOException { InnerException: SocketException } => "la stampante non risponde.",
            JsonException or KeyNotFoundException => "la stampante ha dato una risposta inattesa.",
            IOException or UnauthorizedAccessException =>
                "impossibile scrivere il file. Potrebbe essere aperto in un altro programma, o la cartella non è accessibile.",
            _ => ex.Message
        };

        private void PostJsonToWeb(object obj)
        {
            try
            {
                _webView?.CoreWebView2?.PostWebMessageAsJson(JsonSerializer.Serialize(obj));
            }
            catch { } // The window can be closed while a request to the printer is running
        }
    }
}
