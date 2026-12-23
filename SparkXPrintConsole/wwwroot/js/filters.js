// SUMMARY, SEARCH AND FILTERS

const SORT_ORDERS = {
    date_desc: (a, b) => b.timestamp - a.timestamp,
    date_asc: (a, b) => (a.timestamp || Infinity) - (b.timestamp || Infinity) || 0, // Unknown dates come last
    dur_desc: (a, b) => b.print_duration - a.print_duration,
    dur_asc: (a, b) => usageKnown(b) - usageKnown(a) || a.print_duration - b.print_duration, // "n.d." comes last
    fil_desc: (a, b) => b.filament_g - a.filament_g,
    cost_desc: (a, b) => b.filament_g - a.filament_g, // The rate is the same for every job
    name_asc: (a, b) => a.project_name.localeCompare(b.project_name, 'it', { numeric: true, sensitivity: 'base' })
};

function updateSummaryKpis() {
    const total = allJobs.length;
    const completed = allJobs.filter(j => j.status_group === 'completed').length;
    const cancelled = allJobs.filter(j => j.status_group === 'cancelled').length;
    const ended = completed + cancelled; // The print in progress is neither a success nor a failure

    const { seconds, grams } = totalsOf(allJobs);

    byId('stat-total-jobs').textContent = total;
    byId('stat-success-rate').textContent = `${fixed(ended > 0 ? completed / ended * 100.0 : 0, 1)}%`;
    byId('stat-runtime').textContent = hoursText(seconds);
    byId('stat-filament').textContent = `${fixed(grams / 1000.0, 2)} kg`;
    byId('stat-total-cost').textContent = euroText(costOf(grams));

    byId('tabAll').textContent = `Tutti (${total})`;
    byId('tabCompleted').textContent = `Completati (${completed})`;
    byId('tabCancelled').textContent = `Interrotti (${cancelled})`;
}

// Lower case, without accents and with the decimal point: "venerdi" finds "Venerdì", "0,4" finds "0.4"
const normalizeText = text => text.normalize('NFD').replace(/[\u0300-\u036f]/g, '').replace(/(\d),(?=\d)/g, '$1.').toLowerCase();

function searchTextOf(j) {
    return normalizeText([
        j.project_name, j.filename, j.print_profile, j.infill_pattern, j.status_label,
        j.filament_name, j.filament_type,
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
    setOptions('nozzleFilter', diameters.map(diameter => [diameter, `Ugello: ${decimalText(diameter)} mm`]));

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
            label: `${RANKINGS[kind].label}: ${key}`,
            test: j => RANKINGS[kind].sharesOf(j).some(([share]) => share === key),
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
    updateResultsBar(filters);

    // Nothing but the name of the print in progress is known until the history has it
    const isLiveShown = liveJob ? shownJobs.includes(liveJob) : filters.length === 0;
    const livePrint = isLiveShown ? getLivePrint() : null;

    VIEW_RENDERERS[currentView](shownJobs.filter(j => j !== liveJob), livePrint);
    updateLiveValues();
}

function updateResultsBar(filters) {
    byId('resultsBar').hidden = filters.length === 0;
    byId('resultsSummary').innerHTML =
        `<strong>${jobsText(shownJobs.length)}</strong> su ${allJobs.length} &bull; ${usageText(totalsOf(shownJobs))}`;
    byId('resultsFilters').innerHTML = filters.map(({ label }, position) =>
        `<button class="filter-chip" onclick="clearFilters(${position})" title="Togli questo filtro">${escapeHtml(label)}</button>`
    ).join('');
}

function showStatusFilter(status) {
    currentStatusFilter = status;
    document.querySelectorAll('.tab-item').forEach(item => item.classList.toggle('active', item.dataset.filter === status));
}

function setStatusFilter(status) {
    showStatusFilter(status);
    filterJobs();
}
