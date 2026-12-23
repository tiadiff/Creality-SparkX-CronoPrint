namespace SparkXPrintConsole
{
    // The live status of the printer, and the notifications of Windows about the print in progress
    public partial class MainForm
    {
        private void StartPolling()
        {
            _pollTimer.Interval = Math.Max(1000, _settings.PollIntervalSeconds * 1000);
            _pollTimer.Start();
        }

        private async Task PollLiveStatusAsync()
        {
            var address = PrinterAddress;
            if (_pollInFlight == address) return; // A slow printer does not need more requests

            _pollInFlight = address;
            try
            {
                var status = await PrinterService.GetLiveStatusAsync(address.ip, address.port);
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
                if (_settings.NotifyPrintEvents) _desktop.NotifyPrintEnd(endedJob, _settings.GetCost(endedJob));
            }

            _runningJob = _currentJobs.FirstOrDefault(job => job.Status == "in_progress") ?? _runningJob;
        }
    }
}
