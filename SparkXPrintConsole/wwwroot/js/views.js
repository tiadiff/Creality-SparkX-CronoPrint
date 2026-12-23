// VIEWS: LIST, GALLERY AND TABLE

// The print in progress has a place of its own, above every view
function emptyMessage() {
    if (activeFilters().length > 0) {
        return `${icon('search')}Nessun lavoro corrisponde ai filtri.<button type="button" class="text-button" onclick="clearFilters()">Azzera filtri</button>`;
    }
    if (isSyncing) return `${icon('sync')}Lettura dello storico in corso…`;
    return `${icon('cube')}${getLivePrint() ? 'Quella in corso è la prima stampa: le altre compariranno qui.' : 'Nessuna stampa nello storico.'}`;
}

const emptyView = () => `<div class="empty-view">${emptyMessage()}</div>`;

const monthOf = j => dayOf(j).slice(0, 7);

// In the order of the dates every month has a title, with its totals
function withMonths(jobs, htmlOf, titleOf) {
    const months = Map.groupBy(jobs, monthOf);
    if (months.size < 2 || !byId('sortSelect').value.startsWith('date')) return jobs.map(htmlOf);
    return [...months].flatMap(([month, sameMonth]) => {
        const totals = totalsOf(sameMonth);
        return [
            titleOf(month ? monthText(month) : 'Senza data', `${jobsText(totals.jobs)} &bull; ${usageText(totals)}`),
            ...sameMonth.map(htmlOf)
        ];
    });
}

const monthTitle = (name, totals) => `<h2 class="month-title">${name}<span>${totals}</span></h2>`;

// The name of the printer is the same for every profile: "0.20mm Standard @SPARKX i7 0.4" is "0.20mm Standard"
const profileText = j => textOf(j.print_profile).replace(/\s*@.*$/, '');

const spec = (label, html) => `<div><dt>${label}</dt><dd>${html}</dd></div>`;

function jobRow(j) {
    const name = escapeHtml(j.project_name);
    let usage = `${gramsText(j)} &bull; ${metersText(j)}`;
    if (!usageKnown(j)) usage = hasEnded(j) ? 'Consumo non registrato' : 'Ancora in stampa'; // In a report
    return `
        <div class="job-row" ${jobAttributes(j)}>
            <div class="thumb">${thumbnailHtml(j)}</div>

            <div class="job-main">
                <div class="job-title" title="${name}"><span class="title-text">${name}</span>${archiveMark(j)}</div>
                <div class="job-date">${dateHtml(j)} ${idHtml(j)}</div>
                <div class="tags">${jobTags(j)}</div>
                ${noteLine(j)}
            </div>

            <dl class="job-specs">
                ${spec('Profilo', profileText(j))}
                ${spec('Temperature', temperaturesText(j))}
                ${spec('Velocità pareti', withUnit(j.outer_wall_speed, ' mm/s'))}
                ${spec('Altezza', withUnit(j.max_z, ' mm'))}
            </dl>

            <div class="job-usage">
                <div class="job-duration">${durationText(j)} ${deltaHtml(j)}</div>
                <div>${usage}</div>
                <div class="cost">${costText(j)}</div>
            </div>

            <div class="job-state">${jobBadge(j)}</div>
        </div>`;
}

const renderList = jobs => redraw('feedContainer', withMonths(jobs, jobRow, monthTitle).join('') || emptyView());

function jobCard(j) {
    const name = escapeHtml(j.project_name);
    return `
        <div class="job-card" ${jobAttributes(j)}>
            <div class="card-picture"><div class="thumb">${thumbnailHtml(j)}</div>${jobBadge(j)}</div>
            <div class="card-body">
                <div class="job-title" title="${name}"><span class="title-text">${name}</span>${noteMark(j)}${archiveMark(j)}</div>
                <div class="card-usage"><span>${durationText(j)}</span><span>${gramsText(j)}</span><span class="cost">${costText(j)}</span></div>
                <div class="tags">${filamentTag(j)}${fileTags(j)}</div>
                <div class="job-date">${dateHtml(j)}</div>
            </div>
        </div>`;
}

const renderGallery = jobs => redraw('galleryContainer', withMonths(jobs, jobCard, monthTitle).join('') || emptyView());

const TABLE_COLUMNS = 14;

function tableRow(j) {
    const supports = hasValue(j.support_label) && !j.supports_enabled ? 'No' : textOf(j.support_label);
    const pattern = hasValue(j.infill_pattern) ? `<div class="cell-pattern">${textOf(j.infill_pattern)}</div>` : '';
    return `
        <tr ${jobAttributes(j)}>
            <td><div class="thumb">${thumbnailHtml(j)}</div></td>
            <td class="cell-project">${escapeHtml(j.project_name)} ${noteMark(j)} ${archiveMark(j)}</td>
            <td>${jobBadge(j)}</td>
            <td class="cell-date">${dateHtml(j)}</td>
            <td class="number">${withUnit(j.nozzle_diameter, ' mm')}</td>
            <td class="number">${withUnit(j.layer_height, ' mm')}</td>
            <td class="cell-profile optional">${profileText(j)}</td>
            <td>${withUnit(j.infill_density, '')}${pattern}</td>
            <td class="optional">${supports}</td>
            <td class="number cell-strong">${durationText(j)}</td>
            <td class="number cell-faint optional">${withoutSeconds(textOf(j.time_est_str))}</td>
            <td class="number">${gramsText(j)}</td>
            <td class="number cost">${costText(j)}</td>
            <td class="cell-filament">${filamentLabel(j) || 'N/D'}</td>
        </tr>`;
}

const monthRow = (name, totals) => `<tr class="month-row"><td colspan="${TABLE_COLUMNS}">${name}<span>${totals}</span></td></tr>`;

function renderTable(jobs) {
    redraw('tableBody', withMonths(jobs, tableRow, monthRow).join('') || `<tr><td colspan="${TABLE_COLUMNS}">${emptyView()}</td></tr>`);

    const [field, direction] = byId('sortSelect').value.split('_');
    document.querySelectorAll('th[data-sort]').forEach(header => {
        const isSorted = header.dataset.sort === field;
        const label = header.textContent.trim();
        const arrow = isSorted ? icon(direction === 'asc' ? 'up' : 'down') : '';
        if (isSorted) header.ariaSort = direction === 'asc' ? 'ascending' : 'descending';
        else header.removeAttribute('aria-sort');
        const button = header.querySelector('button') ?? header.appendChild(document.createElement('button'));
        header.replaceChildren(button);
        button.className = 'sort-button';
        button.type = 'button';
        button.onclick = () => sortBy(header.dataset.sort);
        button.innerHTML = label + arrow;
    });
}

// The names start from the A, the rest from the highest value. The second time it is the other way round
function sortBy(field) {
    const directions = field === 'name' ? ['asc', 'desc'] : ['desc', 'asc'];
    const select = byId('sortSelect');
    select.value = `${field}_${select.value === `${field}_${directions[0]}` ? directions[1] : directions[0]}`;
    filterJobs();
}

const VIEW_RENDERERS = { list: renderList, gallery: renderGallery, table: renderTable, stats: renderStats };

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
