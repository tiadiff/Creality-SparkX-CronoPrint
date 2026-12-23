using System.Text.Json;

namespace SparkXPrintConsole
{
    // What the console keeps on the disk: settings, history, notes and their copies
    public partial class MainForm
    {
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
                var help = DataBackup.FindLastDaily() == null ? "" : " Se manca qualcosa, dalle impostazioni si può ripristinare una copia.";
                PostNotice(
                    $"Lo storico della console era danneggiato: riparte da quello della stampante. Il file danneggiato è in {damagedPath}.{help}",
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

        /// <summary>Always tells the page when the last copy was made. Without the history, a copy would miss the best part.</summary>
        private async Task SaveDailyBackupAsync()
        {
            try
            {
                if (_isHistoryLoaded) await Task.Run(DataBackup.SaveDaily);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                PostNotice($"Copia di sicurezza di oggi non riuscita in {DataBackup.Folder}: {DescribeError(ex)}", "error", "backup");
            }
            var lastBackup = DataBackup.FindLastDaily() is { } time ? new DateTimeOffset(time).ToUnixTimeSeconds() : 0;
            PostJsonToWeb(new { type = "backup_saved", lastBackup });
        }

        private void SaveBackup()
        {
            SaveNotes();
            using var dialog = new SaveFileDialog
            {
                FileName = DataBackup.NewName,
                Filter = "Copia dei dati (*.zip)|*.zip",
                Title = "Salva una copia dei dati della console"
            };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;

            DataBackup.Save(dialog.FileName);
            PostNotice($"Copia dei dati salvata in {dialog.FileName}");
        }

        private void RestoreBackup()
        {
            using var dialog = new OpenFileDialog
            {
                InitialDirectory = Directory.Exists(DataBackup.Folder) ? DataBackup.Folder : "",
                Filter = "Copia dei dati (*.zip)|*.zip",
                Title = "Ripristina una copia dei dati della console"
            };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;

            var copy = DataBackup.Open(dialog.FileName);
            var answer = MessageBox.Show(
                this,
                $"Sostituire i dati della console con quelli della copia del {copy.Time:dd/MM/yyyy} alle {copy.Time:HH:mm}?\n\n" +
                "Storico, note, bobine, manutenzione e impostazioni tornano come erano allora. I dati di adesso restano in una copia.",
                this.Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (answer != DialogResult.Yes) return;

            // Its end would write the history of before over the restored one
            if (_isSyncing) throw new InvalidOperationException("è in corso una sincronizzazione. Riprova quando finisce.");

            SaveNotes();
            var currentCopy = DataBackup.Restore(copy);
            _pollTimer.Stop();
            _currentJobs = new();
            _isHistoryLoaded = false;
            _runningJob = null;
            _settingsError = null;
            ForgetLiveStatus();
            LoadSettings();
            ApplyTheme();
            _noticeAfterReload = $"Dati ripristinati. Quelli di prima sono in {currentCopy}";
            OpenPage();
        }
    }
}
