// LIVE STATUS

// The states of the live status in which the printer is working
const LIVE_STATES = {
    printing: { css: 'in_progress', label: 'In Stampa', pill: 'STAMPA ATTIVA', badge: 'LIVE • STAMPA IN CORSO' },
    paused: { css: 'paused', label: 'In Pausa', pill: 'IN PAUSA', badge: 'LIVE • STAMPA IN PAUSA' },
    preparing: { css: 'preparing', label: 'In Preparazione', pill: 'IN PREPARAZIONE', badge: 'LIVE • IN PREPARAZIONE / RISCALDAMENTO' }
};

const baseName = path => path.split('/').pop();
const liveState = () => LIVE_STATES[activeLiveStatus.state] ?? LIVE_STATES.printing;

// The record of the history about the print in progress
function getLiveJob() {
    const st = activeLiveStatus;
    if (!st?.is_printing || !st.filename) return null;
    return allJobs.find(j => j.status === 'in_progress' && baseName(j.filename) === baseName(st.filename)) ?? null;
}

// The print in progress as a job. Its filaments and its breakdown are the ones planned for the whole file
function getLivePrint() {
    const st = activeLiveStatus;
    if (!st?.is_printing) return null;

    const job = getLiveJob();
    const plan = st.filaments?.length > 0 ? st : job;
    return {
        ...job,
        project_name: st.project_name || 'Operazione in corso',
        filename: st.filename,
        thumbnail: st.thumbnail || job?.thumbnail,
        time_est_str: hasValue(st.time_est_str) ? st.time_est_str : job?.time_est_str,
        filaments: plan?.filaments ?? [],
        filament_changes: plan?.filament_changes ?? 0,
        breakdown: plan?.breakdown,
        usage_recorded: plan === st || job?.usage_recorded
    };
}

// Filled in by updateLiveValues at every poll
const liveSpan = name => `<span data-live="${name}"></span>`;

function updateLiveValues() {
    const st = activeLiveStatus;
    if (!st?.is_printing) return;

    const temperature = (value, target) => `${fixed(value, 1)}° / ${fixed(target, 0)}°`;
    const progress = Math.min(100, st.progress_pct).toFixed(1);
    const values = {
        duration: st.print_duration_str,
        z: `${fixed(st.current_z, 2)} mm`,
        layer: st.total_layers > 0 ? `${st.current_layer} / ${st.total_layers}` : 'N/D',
        progress: pctText(progress),
        grams: `${fixed(st.filament_used_g, 1)} g`,
        meters: `${fixed(st.filament_used_m, 2)} m`,
        cost: euroText(costOf(st.filament_used_g)),
        nozzle: temperature(st.nozzle_temp, st.nozzle_target),
        bed: temperature(st.bed_temp, st.bed_target),
        end: st.end_time_str || 'N/D',
        remaining: st.remaining_str || 'N/D'
    };
    document.querySelectorAll('[data-live]').forEach(element => {
        element.textContent = values[element.dataset.live];
    });
    byId('liveLayerBox').hidden = !(st.total_layers > 0);
    byId('liveProgressContainer').hidden = !(st.total_layers > 0 || st.progress_pct > 0);
    byId('liveProgressBar').style.width = `${progress}%`;
    byId('liveTimeLeftBox').hidden = !st.remaining_str;
    byId('liveEndBox').hidden = !st.end_time_str; // Nobody knows it while the print is paused
}

let lastLiveKey = '';

// The page is drawn again only when something changes besides the values that updateLiveValues fills in
function updateLiveStatus(st) {
    activeLiveStatus = st;
    if (analysis && printerIssue()) suspendAnalysis(printerIssue());

    const liveKey = JSON.stringify([
        st.is_printing, st.state, st.filename, st.time_est_str,
        Boolean(st.thumbnail), st.filaments?.length, Boolean(st.breakdown)
    ]);
    if (liveKey === lastLiveKey) {
        updateLiveValues();
        refreshMaintenance(); // The hours go on with the print, and so does the filament
        refreshSpools();
    } else {
        lastLiveKey = liveKey;
        renderAll();
    }
}

function renderLiveBanner() {
    const st = activeLiveStatus;
    if (!st) return;

    byId('connPill').className = `conn-pill ${st.state}`;
    byId('liveBanner').hidden = !st.is_printing;
    setFrameUrl('liveCameraFrame', st.is_printing ? cameraUrl() : 'about:blank');
    if (!st.is_printing) {
        byId('connText').textContent = { offline: 'OFFLINE', error: 'ERRORE' }[st.state] ?? 'PRONTA';
        return;
    }

    const print = getLivePrint();
    const { css, pill, badge } = liveState();
    byId('connText').textContent = pill;
    byId('liveBadge').className = `live-badge ${css}`;
    byId('livePulse').className = `live-pulse ${css}`;
    byId('liveBadgeText').textContent = badge;
    byId('liveProjectName').textContent = print.project_name;
    byId('liveTimeEst').textContent = print.time_est_str;
    byId('liveTimeEstBox').hidden = !hasValue(print.time_est_str);

    const tags = filamentTag(print) + breakdownTag(print);
    byId('liveFilamentRow').innerHTML = tags;
    byId('liveFilamentRow').hidden = !tags;
}
