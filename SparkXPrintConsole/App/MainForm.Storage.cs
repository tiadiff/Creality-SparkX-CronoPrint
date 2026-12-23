using System.Text.Json;

namespace SparkXPrintConsole
{
    // What the console keeps on the disk: settings, history and notes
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
    }
}
