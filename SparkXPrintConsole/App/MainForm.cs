using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Web.WebView2.WinForms;

namespace SparkXPrintConsole
{
    /// <summary>The window of the console. Its page is in wwwroot: they talk through messages in JSON.</summary>
    public partial class MainForm : Form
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

        /// <summary>To be shown by the page when it opens again.</summary>
        private string? _noticeAfterReload = null;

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
        private bool IsLightTheme => _settings.Theme == "light";

        public MainForm()
        {
            InitializeComponent();
            _desktop = new DesktopStatus(this);
            this.FormClosed += (s, e) => _desktop.Dispose();
            LoadSettings();
            ApplyTheme();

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

        /// <summary>What is around the page. The page has its own colors: these are its background, --bg-base in base.css.</summary>
        private void ApplyTheme()
        {
            this.BackColor = IsLightTheme ? Color.FromArgb(241, 244, 248) : Color.FromArgb(11, 13, 17);
            try
            {
                int darkMode = IsLightTheme ? 0 : 1;
                DwmSetWindowAttribute(this.Handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref darkMode, sizeof(int));
            }
            catch { }
        }

        /// <summary>
        /// Every source has one notice: the next one takes its place, and a null message removes it. An "info" goes away by
        /// itself, a "busy" with the next notice, an "error" and a "summary" when the user closes them.
        /// </summary>
        private void PostNotice(string? message, string kind = "info", string source = "action") =>
            PostJsonToWeb(new { type = "notice", message, kind, source });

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
