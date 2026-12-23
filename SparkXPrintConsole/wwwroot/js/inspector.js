// INSPECTOR DRAWER

function openInspector(key) {
    if (!findJob(key)) return;
    selectedKey = key;
    byId('noteState').textContent = '';
    if (openOverlayId !== 'inspectorDrawer') showOverlay('inspectorDrawer');
    renderInspector();
    document.querySelector('.drawer-panel').scrollTop = 0; // It would stay where the previous job left it
}

// The jobs before and after the one on screen, in the order of the page behind
function openNeighbour(step) {
    const position = shownJobs.findIndex(j => j.key === selectedKey);
    openInspector(shownJobs[position + step].key);
}

// The page behind may have been drawn again, and the drawer may have gone on to another job
function returnFromInspector() {
    const isSameJob = focusBeforeOverlay.dataset.job === selectedKey;
    const rows = document.querySelectorAll(`.console-root [data-job="${CSS.escape(selectedKey)}"]`);
    const candidates = isSameJob ? [focusBeforeOverlay, ...rows] : [...rows, focusBeforeOverlay];
    const target = candidates.find(element => element.getClientRects().length > 0); // The hidden views have rows too
    target?.focus({ preventScroll: true });
    if (!isSameJob) target?.scrollIntoView({ block: 'nearest' });
}

// To be called when the jobs change: the one on screen may be gone
function refreshInspector() {
    if (openOverlayId === 'inspectorDrawer' && !renderInspector()) closeOverlay();
}

function renderInspector() {
    const job = findJob(selectedKey);
    if (!job) return false;

    const isLive = job === getLiveJob();
    const j = isLive ? getLivePrint() : job;
    const otherPrints = otherPrintsOf(job);

    const position = shownJobs.indexOf(job);
    byId('jobPosition').textContent = position >= 0 ? `${position + 1} di ${shownJobs.length}` : '';
    byId('btnPreviousJob').disabled = position <= 0;
    byId('btnNextJob').disabled = position < 0 || position === shownJobs.length - 1;

    byId('modalTitle').textContent = j.project_name;
    byId('modalFilename').textContent = `${j.filename} \u2022 Job\u00a0#${j.job_id}${job.is_archived ? ' \u2022 Archivio' : ''}`;
    byId('archiveBox').hidden = !job.is_archived;
    byId('modalImgWrap').innerHTML = thumbnailHtml(j);
    const hasFile = Boolean(j.filename) && fileExists(j);
    byId('btnDrawerReprint').disabled = !hasFile;
    byId('btnDrawerDownload').disabled = !hasFile;
    byId('otherPrintsLink').hidden = otherPrints.length === 0;
    byId('otherPrintsLink').textContent = otherPrints.length === 1
        ? 'Un\'altra stampa di questo progetto \u2193'
        : `Altre ${otherPrints.length} stampe di questo progetto \u2193`;
    // Writing the same text again would move the caret
    if (byId('noteInput').value !== noteOf(job)) byId('noteInput').value = noteOf(job);
    redraw('modalDetails', [
        slicerSection(j),
        filamentSection(j, isLive),
        breakdownSection(j, isLive),
        geometrySection(j),
        motionSection(j),
        usageSection(j, isLive),
        otherPrintsSection(job, otherPrints)
    ].join(''));
    updateLiveValues();

    // The element that had the focus may be gone, or disabled
    const { activeElement } = document;
    if (activeElement === document.body || activeElement.disabled) {
        document.querySelector('.drawer-panel').focus({ preventScroll: true });
    }
    return true;
}

const specRow = (label, html, css = '') =>
    `<div class="spec-row"><span class="spec-k">${label}</span><span class="spec-v ${css}">${html}</span></div>`;
const specSection = (title, rows) =>
    `<div class="spec-block-title">${title}</div><div class="spec-grid-2">${rows.join('')}</div>`;
const planNote = isLive => isLive ? ' &bull; previsti per l&#39;intero file' : '';

const slicerSection = j => specSection('Configurazione Slicer &amp; Profilazione', [
    specRow('Profilo di processo', textOf(j.print_profile), 'green'),
    specRow('Profilo stampante', textOf(j.printer_profile)),
    specRow('Diametro Ugello', withUnit(j.nozzle_diameter, ' mm')),
    specRow('Software Slicer', textOf(j.slicer)),
    specRow('Piano di Stampa', textOf(j.bed_type)),
    specRow('Dimensione G-Code', withUnit(j.file_size_mb, ' MB') + (fileExists(j) ? '' : ' (non più sulla stampante)'))
]);

const geometrySection = j => specSection('Geometria, Struttura &amp; Supporti', [
    specRow('Altezza Layer (Strato)', withFirstLayer(j.layer_height, j.first_layer_height, '&nbsp;mm')),
    specRow('Totale Layer / Quota Z Max', `${textOf(j.total_layers)} / ${withUnit(j.max_z, ' mm')}`),
    specRow('Pareti Perimetriche', textOf(j.wall_loops)),
    specRow('Riempimento (Infill)', infillText(j)),
    specRow('Supporti', supportsText(j)),
    specRow('Stiratura Superfici (Ironing)', labelOf(IRONING_TYPES, j.ironing_type)),
    specRow('Adesione Piatto (Brim)', brimText(j)),
    specRow('Cucitura Z (Seam)', labelOf(SEAM_POSITIONS, j.seam_position))
]);

const motionSection = j => specSection('Parametri Cinematica &amp; Termica', [
    specRow('Temperatura Ugello', withFirstLayer(j.nozzle_temp, j.first_layer_nozzle_temp, '&nbsp;°C')),
    specRow('Temperatura Piatto', withFirstLayer(j.bed_temp, j.first_layer_bed_temp, '&nbsp;°C')),
    specRow('Velocità Parete Esterna', withUnit(j.outer_wall_speed, ' mm/s')),
    specRow('Velocità Riempimento', withUnit(j.infill_speed, ' mm/s')),
    specRow('Velocità Travel (Rapidi)', withUnit(j.travel_speed, ' mm/s')),
    specRow('Ventola Raffreddamento', withUnit(j.fan_speed, '%'))
]);

// The other part of an interrupted print. After a reset the printer gives its ID to other jobs: the nearest one is the right one
function linkedJobHtml(j, jobId) {
    const distance = other => Math.abs(other.timestamp - j.timestamp);
    const [linked] = allJobs
        .filter(other => other.job_id === jobId && baseName(other.filename) === baseName(j.filename))
        .sort((a, b) => distance(a) - distance(b));
    return linked ? jobLink(linked) : `#${escapeHtml(jobId)}`;
}

function usageSection(j, isLive) {
    const shown = displayOf(j, isLive);
    const type = hasValue(j.filament_type) ? ` (${textOf(j.filament_type)})` : '';
    const delta = !isLive && j.delta_str ? ` (${escapeHtml(decimalText(j.delta_str))})` : '';
    return specSection('Consumi &amp; Telemetria Esecuzione', [
        specRow('Filamento Estruso (Massa)', shown.grams + (isLive ? '' : plannedText(j))),
        specRow('Filamento Estruso (Lunghezza)', shown.meters),
        specRow('Costo Calcolato', `${shown.cost} (@${euroText(costPerKg)}/kg)`, 'green'),
        specRow('Costo Slicer (file intero)', j.slicer_cost_eur > 0 ? euroText(j.slicer_cost_eur) : 'N/D'),
        specRow('Identificativo Filamento', textOf(j.filament_name) + type),
        specRow('Durata Stampa Reale', shown.duration),
        specRow('Stima Slicer vs Reale', textOf(j.time_est_str) + delta),
        specRow('Durata Totale (con warm-up)', isLive ? 'In corso' : durationText(j, j.total_duration_str)),
        specRow('Inizio Esecuzione', escapeHtml(formatItalianDate(j.timestamp, j.start_time))),
        isLive
            ? specRow('Fine Prevista', liveSpan('end'))
            : specRow('Fine Esecuzione', escapeHtml(formatItalianDate(endOf(j), j.end_time))),
        j.resumes ? specRow('Riprende il Lavoro', `${linkedJobHtml(j, j.resumes)} (tempo e filamento compresi)`) : '',
        j.resumed_by ? specRow('Ripresa nel Lavoro', `${linkedJobHtml(j, j.resumed_by)} (che ne conta tempo e filamento)`) : ''
    ]);
}

const MAX_OTHER_PRINTS = 6;

// The slicer settings that can tell a print from another one of the same project
const COMPARED_SETTINGS = {
    'Profilo': j => textOf(j.print_profile),
    'Filamento': j => [...new Set(j.filaments.map(filamentKey))].sort()
        .map(key => `<span class="other-print-filament">${filamentHtml(key)}</span>`).join(' ') || 'N/D',
    'Ugello': j => withUnit(j.nozzle_diameter, ' mm'),
    'Layer': j => withUnit(j.layer_height, ' mm'),
    'Pareti': j => textOf(j.wall_loops),
    'Infill': infillText,
    'Supporti': supportsText,
    'Stiratura': j => labelOf(IRONING_TYPES, j.ironing_type),
    'Brim': brimText,
    'Cucitura': j => labelOf(SEAM_POSITIONS, j.seam_position),
    'Piano': j => textOf(j.bed_type),
    'Temp. ugello': j => withUnit(j.nozzle_temp, '°'),
    'Temp. piatto': j => withUnit(j.bed_temp, '°'),
    'Parete esterna': j => withUnit(j.outer_wall_speed, ' mm/s'),
    'Parete interna': j => withUnit(j.inner_wall_speed, ' mm/s'),
    'Velocità infill': j => withUnit(j.infill_speed, ' mm/s'),
    'Rapidi': j => withUnit(j.travel_speed, ' mm/s'),
    'Ventola': j => withUnit(j.fan_speed, '%')
};

// What they lead to. With the same settings, another scale or more copies of the model show up here
const COMPARED_RESULTS = {
    'Altezza Z': j => withUnit(j.max_z, ' mm'),
    'Stima': j => textOf(j.time_est_str),
    'Peso previsto': j => j.planned_g > 0 ? weightText(j.planned_g) : 'N/D'
};

const otherPrintsOf = job =>
    allJobs.filter(j => j.filename && j.project_name === job.project_name && j.key !== job.key);

// A tag for every value of the other print that is not the one of the print on screen
function differenceTags(comparisons, job, other) {
    return Object.entries(comparisons).flatMap(([label, textFor]) => {
        const [here, there] = [textFor(job), textFor(other)];
        if (here === there || here === 'N/D' || there === 'N/D') return [];
        return tag(label, there, '', `In questa stampa: ${here.replace(/<[^>]*>/g, '')}`);
    });
}

function comparisonHtml(job, other) {
    const plainTag = text => `<span class="tag-pill">${text}</span>`;
    if (!hasValue(job.layer_height) || !hasValue(other.layer_height)) return plainTag('Impostazioni non disponibili');

    const settings = differenceTags(COMPARED_SETTINGS, job, other);
    const results = differenceTags(COMPARED_RESULTS, job, other);
    const isSameFile = other.filename === job.filename && results.length === 0;
    if (settings.length === 0) settings.push(plainTag(isSameFile ? 'Stesso file' : 'Stesse impostazioni'));
    return [...settings, ...results].join('');
}

// The other attempts at the same project, with what was changed
function otherPrintsSection(job, otherPrints) {
    if (otherPrints.length === 0) return '';

    const rows = otherPrints.slice(0, MAX_OTHER_PRINTS).map(other => {
        const shown = displayOf(other, other === getLiveJob());
        const usage = usageKnown(other) || !hasEnded(other)
            ? `${shown.duration} &bull; ${shown.grams} &bull; ${shown.cost}`
            : 'Consumo n.d.';
        return `
            <div class="other-print" ${jobAttributes(other)}>
                <div class="other-print-head">${shown.badge}<span>${shown.date}</span><span class="other-print-usage">${usage}</span></div>
                <div class="feed-tags">${comparisonHtml(job, other)}</div>
                ${noteLine(other)}
            </div>`;
    });
    const prints = [job, ...otherPrints];
    return `
        <div class="spec-block-title" id="otherPrints">Altre stampe di questo progetto (${otherPrints.length})</div>
        <div class="stats-note">In tutto ${jobsText(prints.length)}: ${usageText(totalsOf(prints))}. Di ogni stampa si vede ciò che cambia rispetto a questa.</div>
        ${rows.join('')}
        <button class="btn other-prints-button" id="btnShowProject" onclick="showProject()">Mostra nell&#39;elenco (${jobsText(prints.length)})</button>`;
}

// Every print of the project on screen: the other filters could hide some of them
function showProject() {
    const { project_name: project } = findJob(selectedKey);
    closeOverlay();
    activeFilters().forEach(({ remove }) => remove());
    pickRow('project', project);
}

// The colors and the materials of the print, slot by slot
function filamentSection(j, isLive) {
    if (j.filaments.length === 0) return '';

    const changes = j.filament_changes > 0 ? ` &bull; ${changesText(j)}` : '';
    const title = isMulticolor(j)
        ? `Multi-Filamento &amp; Colori Usati (${j.filaments.length} Colori${changes})`
        : 'Filamento &amp; Materiale Usato';
    const sumOf = key => j.filaments.reduce((sum, f) => sum + f[key], 0);
    const totalG = isLive ? sumOf('used_g') : j.filament_g;
    const totalM = isLive ? sumOf('used_m') : j.filament_m;

    const slices = j.filaments.map(f =>
        `<div class="segment-bar-slice" style="width:${f.pct}%; background:${safeColor(f.color_hex)};" title="${filamentSummary(j, f)}"></div>`
    );
    const cards = j.filaments.map(f => `
        <div class="filament-card-row">
            <div style="display:flex; align-items:center; gap:10px;">
                <span class="color-dot large" style="background:${safeColor(f.color_hex)};"></span>
                <div>
                    <div style="font-weight:700; color:var(--fg-white); font-size:13px;">${textOf(f.name)}</div>
                    <div style="font-family:var(--font-mono); font-size:11px; color:var(--fg-muted);">Slot #${f.index + 1} &bull; ${textOf(f.type)} &bull; ${safeColor(f.color_hex)}</div>
                </div>
            </div>
            <div style="text-align:right; font-family:var(--font-mono);">
                <div style="font-weight:700; color:var(--fg-white); font-size:13px;">${gramsText(j, f.used_g)} <span style="color:var(--green-bright); font-size:12px;">(${pctText(f.pct)})</span></div>
                <div style="font-size:11px; color:var(--fg-muted);">${metersText(j, f.used_m)} &bull; ${costText(j, f.used_g)}</div>
            </div>
        </div>`);

    return `
        <div class="spec-block-title">${title}${planNote(isLive)}</div>
        <div class="segment-bar">${slices.join('')}</div>
        <div style="margin-top:8px;">${cards.join('')}</div>
        <div style="display:flex; justify-content:space-between; gap:0.75rem; font-family:var(--font-mono); font-size:12px; padding:6px 10px; background:var(--bg-base); border-radius:4px; border:1px solid var(--border); margin-top:4px;">
            <span style="color:var(--fg-muted);">Totale Filamento: <strong style="color:var(--fg-white);">${gramsText(j, totalG)}</strong> (${metersText(j, totalM)})</span>
            <span style="color:var(--green-bright); font-weight:700;">Spesa Filamento: ${costText(j, totalG)}</span>
        </div>`;
}
