using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SparkXPrintConsole
{
    /// <summary>What Windows shows of the printer outside the page: title, taskbar, notification area and its notices.</summary>
    public sealed class DesktopStatus : IDisposable
    {
        public const string DefaultTitle = "SparkX i7 • Telemetria & Registro Stampe";

        private const string AppName = "SparkX i7";
        private const int NoticeMilliseconds = 10000;
        private const int MaxTooltipLength = 127;
        private const int MaxProjectLength = 80;
        private const int ShowRestored = 9;

        private readonly Form _window;
        private readonly NotifyIcon _trayIcon;
        private readonly ContextMenuStrip _trayMenu = new();
        private readonly ITaskbarList3? _taskbar;

        public DesktopStatus(Form window)
        {
            _window = window;

            var openItem = _trayMenu.Items.Add("Apri", null, (s, e) => BringToFront(_window.Handle));
            openItem.Font = new Font(openItem.Font, FontStyle.Bold); // What a click on the icon does
            _trayMenu.Items.Add("Chiudi", null, (s, e) => CloseWindow());

            _trayIcon = new NotifyIcon
            {
                Icon = new Icon(window.Icon!, SystemInformation.SmallIconSize),
                Text = AppName,
                ContextMenuStrip = _trayMenu,
                Visible = true
            };
            _trayIcon.MouseClick += (s, e) =>
            {
                if (e.Button == MouseButtons.Left) BringToFront(_window.Handle); // The right button opens the menu
            };
            _trayIcon.BalloonTipClicked += (s, e) => BringToFront(_window.Handle);

            try
            {
                _taskbar = (ITaskbarList3)new TaskbarList();
                _taskbar.HrInit();
            }
            catch (COMException) { } // Without the taskbar there is nothing to show on it
        }

        public void Dispose()
        {
            _trayIcon.Icon?.Dispose();
            _trayIcon.Dispose();
            _trayMenu.Dispose();
        }

        /// <summary>A dialog of the console that is still open needs its answer first.</summary>
        private void CloseWindow()
        {
            if (_window.CanFocus) _window.Close();
            else BringToFront(_window.Handle);
        }

        public void Show(LivePrinterStatus status)
        {
            if (_window.IsDisposed) return; // Closed while a request to the printer was running

            _window.Text = GetTitle(status);
            _trayIcon.Text = GetTooltip(status);
            ShowTaskbarProgress(status);
        }

        public void Notify(string title, string text, ToolTipIcon icon = ToolTipIcon.Info) =>
            _trayIcon.ShowBalloonTip(NoticeMilliseconds, title, text, icon);

        public void NotifyPrintEnd(PrintJob job)
        {
            var title = job.Status switch
            {
                "completed" => "Stampa completata",
                "cancelled" => "Stampa annullata",
                _ => "Stampa interrotta"
            };
            // "Arresto Klipper" tells something more, "Interrotta" does not
            var reason = title.EndsWith(job.StatusLabel, StringComparison.OrdinalIgnoreCase) ? "" : job.StatusLabel;
            var grams = job.FilamentG.ToString("0.#", PrinterService.Italian);
            var cost = job.FilamentCostEur.ToString("F2", PrinterService.Italian);
            var outcome = job.UsageRecorded
                ? Join(reason, job.PrintDurationStr, $"{grams} g", $"€{cost}")
                : "La stampante si è spenta o riavviata: il consumo non è stato registrato.";

            Notify(
                title,
                $"{Shorten(job.ProjectName, MaxProjectLength)}\n{outcome}",
                job.Status == "completed" ? ToolTipIcon.Info : ToolTipIcon.Warning);
        }

        public void NotifyPause(LivePrinterStatus status)
        {
            var remaining = status.RemainingStr.Length > 0 ? $"Residuo: {status.RemainingStr}" : "";
            Notify(
                "Stampa in pausa",
                $"{Shorten(status.ProjectName, MaxProjectLength)}\n{Join(FormatProgress(status), remaining)}",
                ToolTipIcon.Warning);
        }

        private static string GetTitle(LivePrinterStatus status) => status.State switch
        {
            "printing" => Join(FormatProgress(status), status.ProjectName, AppName),
            "paused" => Join($"{FormatProgress(status)} in pausa", status.ProjectName, AppName),
            "preparing" => Join("In preparazione", status.ProjectName, AppName),
            _ => DefaultTitle
        };

        private static string GetTooltip(LivePrinterStatus status)
        {
            var detail = status.State switch
            {
                "printing" => Join(FormatProgress(status), status.EndTimeStr.Length > 0 ? $"Fine prevista: {status.EndTimeStr}" : ""),
                "paused" => Join(FormatProgress(status), status.StateLabel),
                _ => status.StateLabel
            };
            var subject = status.IsPrinting && status.ProjectName.Length > 0 ? status.ProjectName : AppName;
            return $"{Shorten(subject, MaxTooltipLength - detail.Length - 1)}\n{detail}";
        }

        private void ShowTaskbarProgress(LivePrinterStatus status)
        {
            var state = status.State switch
            {
                "printing" => TaskbarState.Normal,
                "paused" => TaskbarState.Paused,
                "error" => TaskbarState.Error,
                _ => TaskbarState.None
            };
            // An error can come before any progress: the whole button becomes red
            var progress = state == TaskbarState.Error ? 100.0 : Math.Clamp(status.ProgressPct, 0.0, 100.0);

            if (state != TaskbarState.None) _taskbar?.SetProgressValue(_window.Handle, (ulong)progress, 100);
            _taskbar?.SetProgressState(_window.Handle, state);
        }

        /// <summary>The window can be the one of another process.</summary>
        public static void BringToFront(IntPtr window)
        {
            // Back to the size it had before, that can be the whole screen
            if (IsIconic(window)) ShowWindow(window, ShowRestored);
            SetForegroundWindow(window);
        }

        /// <summary>Truncated: a print is at 100% only when it is over.</summary>
        private static string FormatProgress(LivePrinterStatus status) => $"{(int)status.ProgressPct}%";

        private static string Join(params string[] parts) => string.Join(" • ", parts.Where(part => part.Length > 0));

        private static string Shorten(string text, int maxLength) =>
            text.Length <= maxLength ? text : text[..(maxLength - 1)] + "…";

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr window);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr window, int command);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr window);

        private enum TaskbarState { None = 0, Normal = 2, Error = 4, Paused = 8 }

        [ComImport, Guid("56FDF344-FD6D-11D0-958A-006097C9A090")]
        private class TaskbarList { }

        /// <summary>The methods are found by their position. A failure is ignored: the next poll tries again.</summary>
        [ComImport, Guid("EA1AFB91-9E28-4B86-90E9-9E9F8A5EEFAF"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ITaskbarList3
        {
            [PreserveSig] int HrInit();
            [PreserveSig] int AddTab(IntPtr window);
            [PreserveSig] int DeleteTab(IntPtr window);
            [PreserveSig] int ActivateTab(IntPtr window);
            [PreserveSig] int SetActiveAlt(IntPtr window);
            [PreserveSig] int MarkFullscreenWindow(IntPtr window, [MarshalAs(UnmanagedType.Bool)] bool isFullscreen);
            [PreserveSig] int SetProgressValue(IntPtr window, ulong completed, ulong total);
            [PreserveSig] int SetProgressState(IntPtr window, TaskbarState state);
        }
    }
}
