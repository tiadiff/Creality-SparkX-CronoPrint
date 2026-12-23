// SUMMARY, SEARCH AND FILTERS

const byName = (a, b) => a.project_name.localeCompare(b.project_name, 'it', { numeric: true, sensitivity: 'base' });
const recordedFirst = (a, b) => usageKnown(b) - usageKnown(a); // "n.d." comes last

const SORT_ORDERS = {
    date_desc: (a, b) => b.timestamp - a.timestamp,
    date_asc: (a, b) => (a.timestamp || Infinity) - (b.timestamp || Infinity) || 0, // Unknown dates come last
    dur_desc: (a, b) => b.print_duration - a.print_duration,
    dur_asc: (a, b) => recordedFirst(a, b) || a.print_duration - b.print_duration,
    fil_desc: (a, b) => b.filament_g - a.filament_g,
    fil_asc: (a, b) => recordedFirst(a, b) || a.filament_g - b.filament_g,
    cost_desc: (a, b) => costOf(b) - costOf(a),
    cost_asc: (a, b) => recordedFirst(a, b) || costOf(a) - costOf(b),
    name_asc: byName,
    name_desc: (a, b) => byName(b, a)
};

const countOf = (jobs, group) => jobs.filter(j => j.status_group === group).length;

function updateTabs() {
    byId('countAll').textContent = allJobs.length;
    byId('countCompleted').textContent = countOf(allJobs, 'completed');
    byId('countCancelled').textContent = countOf(allJobs, 'cancelled');
}

// The totals of the jobs that the filters keep
function renderSummary(isFiltered) {
    const totals = totalsOf(shownJobs);
    const completed = countOf(shownJobs, 'completed');
    const ended = completed + countOf(shownJobs, 'cancelled'); // The print in progress is neither a success nor a failure
    const meters = shownJobs.reduce((sum, j) => sum + j.filament_m, 0);
    const [firstDay] = daysOf(shownJobs);
    const since = firstDay ? `dal ${+firstDay.slice(8)} ${monthText(firstDay).toLowerCase()}` : '';

    const item = (iconName, label, value, note) => `
        <div class="summary-label">${icon(iconName)}${label}</div>
        <div class="summary-value">${value}</div>
        <div class="summary-note">${note || '&nbsp;'}</div>`;
    const items = [
        item('cube', 'Lavori', totals.jobs, isFiltered ? `su ${allJobs.length} nello storico` : since),
        item('check', 'Completati', ended > 0 ? pctText(fixed(completed / ended * 100, 1)) : 'N/D', ended > 0 ? `${completed} su ${ended} finiti` : ''),
        item('clock', 'Ore di stampa', hoursText(totals.seconds), ended > 0 ? `${hoursText(totals.seconds / totals.jobs)} in media` : ''),
        item('spool', 'Filamento', weightText(totals.grams), `${grouped(fixed(meters, 0))} m`)
    ].map(html => `<div class="summary-item">${html}</div>`);
    const cost = item('euro', 'Spesa', euroText(totals.cost), priceRange());
    redraw('summary', `${items.join('')}
        <button type="button" class="summary-item" id="btnPrices" onclick="openPrices()" title="Cambia i prezzi del filamento">${cost}</button>`);
}

// Lower case, without accents and with the decimal point: "venerdi" finds "Venerdì", "0,4" finds "0.4"
const normalizeText = text => text.normalize('NFD').replace(/[\u0300-\u036f]/g, '').replace(/(\d),(?=\d)/g, '$1.').toLowerCase();

function searchTextOf(j) {
    return normalizeText([
        j.project_name, j.filename, j.print_profile, j.infill_pattern, j.status_label,
        j.filament_name, j.filament_type, ...j.filaments.map(f => `${f.type} ${filamentText(filamentKey(f))}`),
        `#${j.job_id}`, j.start_time, formatItalianDate(j.timestamp, j.start_time),
        withUnit(j.nozzle_diameter, 'mm'), withUnit(j.nozzle_diameter, ' mm'),
        j.is_archived ? 'archivio' : '',
        noteOf(j)
    ].join(' '));
}

// The first option is in the page. A choice that is no longer in the list goes back to it
function setOptions(id, options) {
    const select = byId(id);
    const selected = select.value;
    select.length = 1;
    select.append(...options.map(([value, label]) => new Option(label, value)));
    select.value = options.some(([value]) => value === selected) ? selected : 'all';
}

function updateFilterOptions() {
    const diameters = [...new Set(allJobs.map(j => j.nozzle_diameter).filter(hasValue))].sort();
    setOptions('nozzleFilter', diameters.map(diameter => [diameter, `Ugello ${decimalText(diameter)} mm`]));

    const months = [...new Set(daysOf(allJobs).map(day => day.slice(0, 7)))].reverse();
    const years = [...new Set(months.map(month => month.slice(0, 4)))];
    setOptions('periodFilter', [
        ['last7', 'Ultimi 7 giorni'],
        ['last30', 'Ultimi 30 giorni'],
        ...(years.length > 1 ? years.map(year => [year, `Anno ${year}`]) : []),
        ...months.map(month => [month, monthText(month)])
    ]);
}

// What narrows the history: the words that tell it, the test of a job and how to remove it.
// The search comes last: its words can change before the page shows them
function activeFilters() {
    const filters = [];
    const addChoice = (id, testFor) => {
        const select = byId(id);
        select.classList.toggle('active', select.value !== 'all');
        if (select.value === 'all') return;
        filters.push({
            label: select.selectedOptions[0].text,
            test: testFor(select.value),
            remove: () => { select.value = 'all'; }
        });
    };

    if (currentStatusFilter !== 'all') {
        const status = currentStatusFilter;
        filters.push({
            label: status === 'completed' ? 'Completati' : 'Interrotti',
            test: j => j.status_group === status,
            remove: () => showStatusFilter('all')
        });
    }
    addChoice('periodFilter', period => {
        const [first, last] = periodRange(period);
        return j => dayOf(j) >= first && dayOf(j) <= last;
    });
    addChoice('nozzleFilter', nozzle => j => j.nozzle_diameter === nozzle);
    addChoice('supportFilter', support => j =>
        hasValue(j.support_label) && j.supports_enabled === (support === 'with_support'));

    for (const [kind, key] of Object.entries(pickedRows)) {
        filters.push({
            label: PICKS[kind].label(key),
            isPicked: true,
            test: j => PICKS[kind].keeps(j, key),
            remove: () => { delete pickedRows[kind]; }
        });
    }

    const search = byId('searchInput');
    const words = normalizeText(search.value).split(/\s+/).filter(Boolean);
    if (words.length > 0) {
        filters.push({
            label: `«${search.value.trim()}»`,
            test: j => words.every(word => searchTexts.get(j.key).includes(word)),
            remove: () => { search.value = ''; }
        });
    }
    return filters;
}

// Removes the filter at the given position, or all of them
function clearFilters(position) {
    const filters = activeFilters();
    const removed = position === undefined ? filters : filters.slice(position, position + 1);
    removed.forEach(({ remove }) => remove());
    filterJobs();
    byId('searchInput').focus(); // The pressed button is gone
}

let searchTimer = 0;

function onSearchInput() {
    clearTimeout(searchTimer);
    searchTimer = setTimeout(filterJobs, 150);
}

function filterJobs() {
    const filters = activeFilters();
    const liveJob = getLiveJob();
    const order = SORT_ORDERS[byId('sortSelect').value];
    shownJobs = allJobs
        .filter(j => filters.every(({ test }) => test(j)))
        .sort((a, b) => (b === liveJob) - (a === liveJob) || order(a, b)); // The print in progress is always the first
    showFilters(filters);
    renderSummary(filters.length > 0);
    VIEW_RENDERERS[currentView](shownJobs.filter(j => j !== liveJob)); // It is in the live card
}

// The tabs, the lists and the search box show their own choice: what comes from a ranking needs a place.
// On paper there are none of them
function showFilters(filters) {
    byId('activeFilters').hidden = filters.length === 0;
    byId('filterChips').innerHTML = filters.map(({ label, isPicked }, position) => isPicked
        ? `<button type="button" class="filter-chip" onclick="clearFilters(${position})" title="Togli questo filtro">${escapeHtml(label)}${icon('close')}</button>`
        : '').join('');
    byId('printFilters').textContent = filters.length > 0 ? `Filtri: ${filters.map(({ label }) => label).join(', ')}` : '';
}

function showStatusFilter(status) {
    currentStatusFilter = status;
    document.querySelectorAll('.tab-item').forEach(item => item.classList.toggle('active', item.dataset.filter === status));
}

function setStatusFilter(status) {
    showStatusFilter(status);
    filterJobs();
}
