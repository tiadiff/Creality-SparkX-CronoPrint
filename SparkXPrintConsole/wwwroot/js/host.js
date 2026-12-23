// MESSAGES OF THE C# HOST

const HOST_MESSAGES = {
    init(msg) {
        dataFolder = msg.dataFolder;
        maintenance = msg.maintenance ?? [];
        maintenanceError = msg.maintenanceError && `Manutenzione non letta: ${msg.maintenanceError}`;
        showNotice('maintenance', maintenanceError, 'error');
        spools = msg.spools ?? [];
        spoolsError = msg.spoolsError && `Bobine non lette: ${msg.spoolsError}`;
        showNotice('spools', spoolsError, 'error');
        applySettings(msg);
        showView(msg.viewMode);
        showJobs(msg);
    },
    settings_updated(msg) {
        applySettings(msg);
        renderAll();
    },
    sync_started(msg) {
        setSyncing(true);
        showNotice('sync', msg.message, 'busy');
    },
    history_updated(msg) {
        setSyncing(false);
        showNotice('sync', msg.notice);
        showJobs(msg);
        showEndedJobs(msg.endedJobKeys);
    },
    jobs_deleted(msg) {
        const oldJobs = allJobs;
        showJobs(msg);
        keepUsage(oldJobs.filter(j => !findJob(j.key)));
        for (const key of unsavedNotes.keys()) if (!findJob(key)) unsavedNotes.delete(key);
    },
    sync_failed(msg) {
        setSyncing(false);
        showNotice('sync', msg.message, 'error');
    },
    notice(msg) {
        showNotice(msg.source, msg.message, msg.kind);
    },
    live_status(msg) {
        updateLiveStatus(msg.status);
    },
    breakdown_ready(msg) {
        pendingBreakdowns.delete(msg.jobKey);
        if (msg.error) breakdownErrors.set(msg.jobKey, msg.error);
        const job = findJob(msg.jobKey);
        if (job && msg.breakdown) job.breakdown = msg.breakdown;

        if (msg.jobKey === analysis?.current.key) goOnWithAnalysis(msg);
        else filterJobs();
        if (msg.jobKey === selectedKey) refreshInspector();
    },
    note_saved(msg) {
        confirmNote(msg);
    },
    backup_saved(msg) {
        lastBackup = msg.lastBackup;
        updateDataRows();
    },
    camera_content(msg) {
        if (frameUrls[msg.frameId] === cameraUrl()) showCameraState(msg.frameId, !msg.isError);
    },
    // Pressed in the camera too, where the page does not see the keys
    escape_pressed() {
        if (openOverlayId === 'cameraModal') closeOverlay();
    },
    test_conn_result(msg) {
        byId('btnTestConnection').disabled = false;
        if (msg.success) showSettingsMessage(`Stampante raggiunta a ${testedAddress}.`, 'success');
        else showSettingsMessage(`Nessuna stampante risponde a ${testedAddress}.`, 'error');
    }
};

function sendToHost(action, payload = {}) {
    window.chrome?.webview?.postMessage({ action, ...payload });
}

// Without the stored notes, because their file cannot be read, the ones on screen stay
function showJobs({ jobs, notes: storedNotes, notesError }) {
    allJobs = jobs ?? [];
    if (storedNotes) notes = new Map(Object.entries(storedNotes));
    showNotice('notes', notesError, 'error');
    searchTexts = new Map(allJobs.map(j => [j.key, searchTextOf(j)]));
    updateFilterOptions();
    renderAll();
}

function renderAll() {
    updateTabs();
    renderLiveBanner();
    filterJobs();
    updateLiveValues();
    refreshInspector();
    refreshMaintenance();
    renderSpoolOptions();
    refreshSpools();
    updateDataRows();
}

function applySettings(settings) {
    costPerKg = settings.costPerKg || costPerKg;
    if (settings.filamentPrices) filamentPrices = new Map(Object.entries(settings.filamentPrices));
    printerIp = settings.printerIp || printerIp;
    printerPort = settings.printerPort || printerPort;
    pollInterval = settings.pollInterval || pollInterval;
    notifyPrintEvents = settings.notifyPrintEvents ?? notifyPrintEvents;
}
