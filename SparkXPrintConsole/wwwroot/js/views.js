// VIEWS: LIST, GALLERY AND TABLE

function emptyMessage() {
    if (allJobs.length > 0) return 'NESSUN RECORD CORRISPONDENTE';
    return isSyncing ? 'LETTURA DELLO STORICO IN CORSO...' : 'NESSUNA STAMPA NELLO STORICO';
}

const specLine = (label, html, css = '') =>
    `<div class="spec-line"><span class="spec-label">${label}</span><span class="spec-val ${css}">${html}</span></div>`;

function feedRow(j, isLive = false) {
    const shown = displayOf(j, isLive);
    const name = escapeHtml(j.project_name);
    const profile = !isLive && hasValue(j.print_profile) ? j.print_profile : j.filename;
    const delta = !isLive && j.delta_str
        ? `<span class="metric-delta ${j.delta_pct > 5 ? 'slower' : ''}" title="Rispetto alla stima dello slicer">(${escapeHtml(decimalText(j.delta_str))})</span>`
        : '';

    const tags = !isLive ? jobTags(j) : [
        filamentTag(j),
        tag('Quota Z', liveSpan('z'), 'highlight'),
        tag('Layer', liveSpan('layer'), 'highlight'),
        tag('Avanzamento', liveSpan('progress')),
        hasValue(j.time_est_str) ? tag('Stima Slicer', textOf(j.time_est_str)) : ''
    ].join('');
    const specs = isLive ? [
        specLine('Ugello', liveSpan('nozzle'), 'green'),
        specLine('Piatto', liveSpan('bed'), 'green'),
        specLine('Estruso', shown.meters)
    ] : [
        specLine('Pareti', textOf(j.wall_loops)),
        specLine('Velocità', withUnit(j.outer_wall_speed, ' mm/s')),
        specLine('Termica', temperaturesText(j)),
        specLine('Altezza Z', withUnit(j.max_z, ' mm'))
    ];
    let usage = `${shown.grams} &bull; ${shown.meters}`;
    if (isLive) usage = `${shown.grams} consumati`;
    else if (!usageKnown(j)) usage = 'Consumo n.d.';

    return `
        <div class="feed-row ${shown.css}" ${jobAttributes(j)}>
            <div class="feed-thumb-box">${thumbnailHtml(j, 'feed-thumb-img')}</div>

            <div class="feed-col-primary">
                <div class="feed-title title-with-side" title="${name}">${shown.pulse}<span class="title-text">${name}</span></div>
                <div class="feed-file" title="${escapeHtml(j.filename)}">${escapeHtml(profile)}</div>
                <div class="feed-tags">${tags}</div>
                ${noteLine(j)}
            </div>

            <div class="feed-col-specs">${specs.join('')}</div>

            <div class="feed-col-metrics">
                <div class="metric-duration">${shown.duration} ${delta}</div>
                <div class="metric-grams">${usage}</div>
                <div class="metric-cost">${shown.cost}</div>
            </div>

            <div class="feed-col-status">
                ${shown.badge}
                <div class="feed-date">${shown.date}</div>
                ${j.job_id ? `<span class="feed-job-id">#${escapeHtml(j.job_id)}</span>` : ''}
            </div>
        </div>`;
}

function renderFeed(jobs, livePrint) {
    const rows = jobs.map(j => feedRow(j));
    if (livePrint) {
        const divider = '<div class="feed-history-divider"><span>Storico Lavori Precedenti</span></div>';
        rows.unshift(feedRow(livePrint, true), jobs.length > 0 ? divider : '');
    }
    redraw('feedContainer', rows.join('') || `<div class="empty-view">${emptyMessage()}</div>`);
}

function galleryCard(j, isLive = false) {
    const shown = displayOf(j, isLive);
    const name = escapeHtml(j.project_name);
    const bd = j.breakdown;
    return `
        <div class="gallery-item ${shown.css}" ${jobAttributes(j)}>
            <div class="gallery-viewport">${thumbnailHtml(j)}${shown.badge}</div>
            <div class="gallery-body">
                <div class="gallery-title title-with-side" title="${name}">
                    <span class="title-text">${name}</span>
                    ${isMulticolor(j) ? colorDots(j) : ''}
                </div>
                <div class="gallery-metrics"><span>${shown.duration}</span><span class="metric-cost">${shown.cost}</span></div>
                <div class="feed-tags">
                    ${fileTags(j)}
                    ${isLive ? tag('Avanzamento', liveSpan('progress')) : ''}
                    ${bd?.has_breakdown ? `<span class="tag-pill" title="Quota di filamento finita nell&#39;oggetto">📦 ${pctText(bd.model_pct)}</span>` : ''}
                    ${archiveTag(j)}
                    ${noteMark(j)}
                </div>
                <div class="gallery-date">${shown.date}</div>
            </div>
        </div>`;
}

function renderGallery(jobs, livePrint) {
    const cards = jobs.map(j => galleryCard(j));
    if (livePrint) cards.unshift(galleryCard(livePrint, true));
    redraw('galleryContainer', cards.join('') || `<div class="empty-view">${emptyMessage()}</div>`);
}

function tableRow(j, isLive = false) {
    const shown = displayOf(j, isLive);
    const supports = hasValue(j.support_label) && !j.supports_enabled ? 'No' : textOf(j.support_label);
    const pattern = hasValue(j.infill_pattern) ? `<div class="cell-pattern">${textOf(j.infill_pattern)}</div>` : '';
    const estimate = textOf(j.time_est_str).replace(/ \d+s$/, ''); // Without seconds, like the duration
    const material = isMulticolor(j)
        ? `${colorDots(j)} ${j.filaments.length} Colori`
        : textOf(j.filament_type ?? j.filaments[0]?.type);
    return `
        <tr class="${isLive ? 'live-table-row' : ''}" ${jobAttributes(j)}>
            <td><div class="table-thumb">${thumbnailHtml(j)}</div></td>
            <td class="cell-title">${isLive ? '● ' : ''}${escapeHtml(j.project_name)} ${noteMark(j)} ${archiveMark(j)}</td>
            <td>${shown.badge}</td>
            <td class="cell-date">${isLive ? `In macchina &bull; ${liveSpan('progress')}` : shown.date}</td>
            <td class="cell-mono">${withUnit(j.nozzle_diameter, ' mm')}</td>
            <td class="cell-mono">${withUnit(j.layer_height, ' mm')}</td>
            <td class="cell-mono cell-profile">${textOf(j.print_profile)}</td>
            <td class="cell-mono">${withUnit(j.infill_density, '')}${pattern}</td>
            <td>${supports}</td>
            <td class="cell-duration">${shown.duration}</td>
            <td class="cell-mono cell-estimate">${estimate}</td>
            <td class="cell-mono">${shown.grams}</td>
            <td class="cell-cost">${shown.cost}</td>
            <td><span class="tag-pill green" title="${textOf(j.filament_name)}">${material}</span></td>
        </tr>`;
}

function renderTable(jobs, livePrint) {
    const rows = jobs.map(j => tableRow(j));
    if (livePrint) rows.unshift(tableRow(livePrint, true));
    redraw('tableBody', rows.join('') || `<tr><td colspan="14" class="empty-view">${emptyMessage()}</td></tr>`);
}

const VIEW_RENDERERS = { list: renderFeed, gallery: renderGallery, table: renderTable, stats: renderStats };

function showView(mode) {
    currentView = Object.hasOwn(VIEW_RENDERERS, mode) ? mode : 'list';
    document.body.className = `${currentView}-view`;
    document.querySelectorAll('.view-pill').forEach(pill => pill.classList.toggle('active', pill.dataset.view === currentView));
    byId('tablePageStyle').media = currentView === 'table' ? 'print' : 'not all';
    filterJobs();
}

function setViewMode(mode) {
    showView(mode);
    sendToHost('view_changed', { viewMode: mode });
}
