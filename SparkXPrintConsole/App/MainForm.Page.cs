using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace SparkXPrintConsole
{
    // The page: how it opens, what it needs at the beginning and what happens when its processes end
    public partial class MainForm
    {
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
                OpenPage();
            }
            catch (Exception ex)
            {
                if (IsDisposed) return; // Closed in the meantime
                MessageBox.Show(this, $"Inizializzazione WebView2 fallita: {ex.Message}", "Errore", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        /// <summary>From the beginning: everything it needs comes when it has loaded. The theme is there before anything is drawn.</summary>
        private void OpenPage() =>
            _webView?.CoreWebView2?.Navigate($"http://sparkx.example/index.html?theme={(IsLightTheme ? "light" : "dark")}");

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
                filamentPrices = _settings.FilamentPrices,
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
            if (_noticeAfterReload != null) PostNotice(_noticeAfterReload);
            _noticeAfterReload = null;

            // 2. Start polling timer for live print telemetries
            StartPolling();

            // 3. Read the live status, trigger the initial background sync and make the copy of the day
            await Task.WhenAll(PollLiveStatusAsync(), SyncWithPrinterAsync(), SaveDailyBackupAsync());
        }

        private void PostSettings()
        {
            PostJsonToWeb(new
            {
                type = "settings_updated",
                costPerKg = _settings.CostPerKg,
                filamentPrices = _settings.FilamentPrices,
                printerIp = _settings.PrinterIp,
                printerPort = _settings.PrinterPort,
                pollInterval = _settings.PollIntervalSeconds,
                notifyPrintEvents = _settings.NotifyPrintEvents
            });
        }
    }
}
