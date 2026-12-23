namespace SparkXPrintConsole
{
    // The history of the printer: when it is read, and what changed since the last time
    public partial class MainForm
    {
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

        private void PostSyncFailed(string reason)
        {
            var message = _currentJobs.Count > 0
                ? $"{reason} I dati mostrati sono quelli dell'ultima sincronizzazione."
                : reason;
            PostJsonToWeb(new { type = "sync_failed", message });
        }
    }
}
