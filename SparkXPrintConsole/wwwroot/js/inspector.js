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
    byId('modalFilename').textContent = `${j.filename} \u2022 #${j.job_id}`;
    byId('archiveBox').hidden = !job.is_archived;
    byId('modalImgWrap').innerHTML = thumbnailHtml(j);
    const hasFile = Boolean(j.filename) && fileExists(j);
    byId('btnDrawerReprint').disabled = !hasFile;
    byId('btnDrawerDownload').disabled = !hasFile;
    // Writing the same text again would move the caret
    if (byId('noteInput').value !== noteOf(job)) byId('noteInput').value = noteOf(job);
    redraw('modalFacts', factsHtml(j, isLive, otherPrints));
    redraw('modalDetails', [
        filamentSection(j, isLive),
        breakdownSection(j, isLive),
        usageSection(j, isLive),
        fileSection(j),
        geometrySection(j),
        motionSection(j),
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

const PLAN_NOTE = 'previsti per l&#39;intero file';

const section = (iconName, title, html, note = '') => `
    <h3 class="section-title">${icon(iconName)}${title}${note ? `<span class="section-note">${note}</span>` : ''}</h3>
    ${html}`;
const row = (label, html) => `<div class="row"><span class="row-label">${label}</span><span class="row-value">${html}</span></div>`;
const rowsSection = (iconName, title, rows) => section(iconName, title, `<div class="rows-2">${rows.join('')}</div>`);

const fact = (label, html, note = '') => `
    <div class="fact">
        <div class="fact-label">${label}</div>
        <div class="fact-value">${html}</div>
        <div class="fact-note">${note || '&nbsp;'}</div>
    </div>`;

// The first things that one wants to know of a print, next to its picture
function factsHtml(j, isLive, otherPrints) {
    const shown = displayOf(j, isLive);
    const estimate = hasValue(j.time_est_str) ? `stima ${withoutSeconds(textOf(j.time_est_str))}` : '';
    const count = otherPrints.length === 1 ? 'Un&#39;altra stampa' : `Altre ${otherPrints.length} stampe`;
    const link = otherPrints.length > 0
        ? `<button type="button" class="text-button" id="otherPrintsLink" onclick="byId('otherPrints').scrollIntoView({ behavior: 'smooth' })">${count} di questo progetto</button>`
        : '';
    return `
        ${shown.badge}
        <div class="fact-dates">
            <div><small>Inizio</small>${dateHtml(j)}</div>
            <div><small>Fine</small>${isLive ? liveSpan('end') : escapeHtml(formatItalianDate(endOf(j), j.end_time))}</div>
        </div>
        ${link}
        <div class="fact-grid">
            ${fact('Durata', shown.duration, estimate + (isLive ? '' : ` ${deltaHtml(j)}`))}
            ${fact('Filamento', shown.grams, shown.meters)}
            ${fact('Costo', shown.cost, `a ${priceText(pricePerKg(j))}`)}
            ${fact('Altezza', withUnit(j.max_z, ' mm'), hasValue(j.total_layers) ? `${textOf(j.total_layers)} layer` : '')}
        </div>`;
}

const fileSection = j => rowsSection('file', 'File e profilo', [
    row('Profilo di processo', textOf(j.print_profile)),
    row('Profilo stampante', textOf(j.printer_profile)),
    row('Slicer', textOf(j.slicer)),
    row('Piano di stampa', textOf(j.bed_type)),
    row('Dimensione', withUnit(j.file_size_mb, ' MB') + (fileExists(j) ? '' : ' (non più sulla stampante)')),
    row('Costo secondo lo slicer', j.slicer_cost_eur > 0 ? euroText(j.slicer_cost_eur) : 'N/D')
]);

const geometrySection = j => rowsSection('layers', 'Geometria e supporti', [
    row('Ugello', withUnit(j.nozzle_diameter, ' mm')),
    row('Altezza del layer', withFirstLayer(j.layer_height, j.first_layer_height, '&nbsp;mm')),
    row('Pareti', textOf(j.wall_loops)),
    row('Riempimento', infillText(j)),
    row('Supporti', supportsText(j)),
    row('Stiratura', labelOf(IRONING_TYPES, j.ironing_type)),
    row('Brim', brimText(j)),
    row('Cucitura', labelOf(SEAM_POSITIONS, j.seam_position))
]);

const motionSection = j => rowsSection('speed', 'Velocità e temperature', [
    row('Temperatura ugello', withFirstLayer(j.nozzle_temp, j.first_layer_nozzle_temp, '&nbsp;°C')),
    row('Temperatura piatto', withFirstLayer(j.bed_temp, j.first_layer_bed_temp, '&nbsp;°C')),
    row('Parete esterna', withUnit(j.outer_wall_speed, ' mm/s')),
    row('Parete interna', withUnit(j.inner_wall_speed, ' mm/s')),
    row('Riempimento', withUnit(j.infill_speed, ' mm/s')),
    row('Spostamenti', withUnit(j.travel_speed, ' mm/s')),
    row('Ventola', withUnit(j.fan_speed, '%'))
]);

// The other part of an interrupted print. After a reset the printer gives its ID to other jobs: the nearest one is the right one
function linkedJobHtml(j, jobId) {
    const distance = other => Math.abs(other.timestamp - j.timestamp);
    const [linked] = allJobs
        .filter(other => other.job_id === jobId && baseName(other.filename) === baseName(j.filename))
        .sort((a, b) => distance(a) - distance(b));
    return linked ? jobLink(linked) : `#${escapeHtml(jobId)}`;
}

// Only what the facts next to the picture leave out
function usageSection(j, isLive) {
    return rowsSection('clock', 'Tempi e consumi', [
        row('Durata con riscaldamento e pause', isLive ? 'In corso' : durationText(j, j.total_duration_str)),
        row('Stima dello slicer', textOf(j.time_est_str)),
        row('Filamento del file intero', j.planned_g > 0 ? weightText(j.planned_g) + (isLive ? '' : plannedNote(j)) : 'N/D'),
        row('Prezzo del filamento', priceText(pricePerKg(j))),
        j.resumes ? row('Riprende il lavoro', `${linkedJobHtml(j, j.resumes)} (tempo e filamento compresi)`) : '',
        j.resumed_by ? row('Ripresa nel lavoro', `${linkedJobHtml(j, j.resumed_by)} (che ne conta tempo e filamento)`) : ''
    ]);
}

const MAX_OTHER_PRINTS = 6;

// The slicer settings that can tell a print from another one of the same project
const COMPARED_SETTINGS = {
    'Profilo': j => textOf(j.print_profile),
    'Filamento': j => [...new Set(j.filaments.map(filamentKey))].sort()
        .map(filamentHtml).join(' ') || 'N/D',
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
    'Spostamenti': j => withUnit(j.travel_speed, ' mm/s'),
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
        return tag(label, there, '', `In questa stampa: ${here.replace(/<[^>]*>/g, '').trim()}`);
    });
}

function comparisonHtml(job, other) {
    const plainTag = text => tag('', text);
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
                <div class="tags">${comparisonHtml(job, other)}</div>
                ${noteLine(other)}
            </div>`;
    });
    const prints = [job, ...otherPrints];
    return `
        <div id="otherPrints"></div>
        ${section('list', 'Altre stampe di questo progetto', `
            <p class="hint">In tutto ${jobsText(prints.length)}: ${usageText(totalsOf(prints))}. Di ogni stampa si vede ciò che cambia rispetto a questa.</p>
            ${rows.join('')}
            <button type="button" class="btn btn-small other-prints-button" id="btnShowProject" onclick="showProject()">Mostra nell&#39;elenco (${jobsText(prints.length)})</button>`)}`;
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

    const changes = j.filament_changes > 0 ? changesText(j) : '';
    const slots = j.filaments.map(f => `
        <div class="slot-row">
            <span class="dot" style="background:${safeColor(f.color_hex)};"></span>
            <span class="part-name">${escapeHtml(filamentText(filamentKey(f)))}<small>Slot ${f.index + 1} &bull; ${textOf(f.type)} &bull; ${textOf(f.name)}</small></span>
            <span class="part-amount"><strong>${gramsText(j, f.used_g)}</strong> (${pctText(f.pct)})<br>${metersText(j, f.used_m)} &bull; ${usageKnown(j) ? euroText(f.used_g * priceOf(filamentName(f)) / 1000) : 'n.d.'}</span>
        </div>`);
    const slices = j.filaments.map(f =>
        `<div style="width:${f.pct}%; background:${safeColor(f.color_hex)};" title="${filamentSummary(j, f)}"></div>`);
    const bar = isMulticolor(j) ? `<div class="share-bar">${slices.join('')}</div>` : '';
    return section('spool', isMulticolor(j) ? `Filamenti (${j.filaments.length})` : 'Filamento', bar + slots.join(''),
        [changes, isLive ? PLAN_NOTE : ''].filter(Boolean).join(' &bull; '));
}
