// THE PRINT IN PROGRESS

// The states in which the printer is working, and the other ones that it can have
const LIVE_STATES = {
    printing: { css: 'in_progress', label: 'In stampa' },
    paused: { css: 'paused', label: 'In pausa' },
    preparing: { css: 'preparing', label: 'In preparazione' }
};
const IDLE_STATES = {
    offline: { css: 'offline', label: 'Non raggiungibile' },
    error: { css: 'error', label: 'Errore' }
};
const READY_STATE = { css: 'ready', label: 'Pronta' };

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

    const progress = Math.min(100, st.progress_pct).toFixed(1);
    const [percent, decimals] = progress.split('.');
    // "domani alle 03:10", or only the time for today
    const [, endDay = 'oggi', endTime] = (st.end_time_str || '').match(/^(?:(.+) alle )?(.+)$/) ?? [];
    const values = {
        duration: st.print_duration_str,
        remaining: st.remaining_str || 'N/D',
        end: st.end_time_str || 'N/D',
        endTime,
        endDay,
        percent,
        decimals: `,${decimals}%`,
        layer: st.current_layer,
        layers: `di ${st.total_layers}`,
        z: `${fixed(st.current_z, 2)} mm`,
        grams: `${fixed(st.filament_used_g, 1)} g`,
        meters: `${fixed(st.filament_used_m, 2)} m`,
        cost: euroText(costOf(getLivePrint(), st.filament_used_g)),
        nozzle: `${fixed(st.nozzle_temp, 1)}°`,
        nozzleTarget: `di ${fixed(st.nozzle_target, 0)}°`,
        bed: `${fixed(st.bed_temp, 1)}°`,
        bedTarget: `di ${fixed(st.bed_target, 0)}°`
    };
    document.querySelectorAll('[data-live]').forEach(element => {
        element.textContent = values[element.dataset.live];
    });

    const hasProgress = st.total_layers > 0 || st.progress_pct > 0;
    byId('connText').textContent = hasProgress ? `${liveState().label} \u2022 ${percent}%` : liveState().label;
    byId('livePercent').hidden = !hasProgress;
    byId('liveProgressBar').style.width = `${progress}%`;
    byId('liveLayerBox').hidden = !(st.total_layers > 0);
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

    byId('liveBanner').hidden = !st.is_printing;
    setFrameUrl('liveCameraFrame', st.is_printing ? cameraUrl() : 'about:blank');
    if (!st.is_printing) {
        const { css, label } = IDLE_STATES[st.state] ?? READY_STATE;
        byId('connPill').className = `conn-pill ${css}`;
        byId('connText').textContent = label;
        return;
    }

    const print = getLivePrint();
    const { css, label } = liveState();
    byId('connPill').className = `conn-pill ${css}`;
    byId('liveBanner').className = `live-card ${css}`;
    byId('liveBadge').outerHTML = statusBadge(css, label).replace('<span ', '<span id="liveBadge" ');
    byId('liveThumb').innerHTML = thumbnailHtml(print);
    byId('liveProjectName').textContent = print.project_name;
    byId('liveTimeEst').textContent = hasValue(print.time_est_str) ? `stima ${withoutSeconds(print.time_est_str)}` : '';
    byId('liveTags').innerHTML = [filamentTag(print), fileTags(print), breakdownTag(print)].join('');

    // Its details are in the drawer, as soon as the history has it
    const head = byId('liveHead');
    head.toggleAttribute('data-job', Boolean(print.key));
    head.toggleAttribute('tabindex', Boolean(print.key));
    if (print.key) {
        head.dataset.job = print.key;
        head.tabIndex = 0;
    }
}
