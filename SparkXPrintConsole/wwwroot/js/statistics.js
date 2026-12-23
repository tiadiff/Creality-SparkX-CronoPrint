// STATISTICS

// What the statistics can measure
const METRICS = {
    hours: {
        title: 'Ore di stampa',
        measure: totals => totals.seconds / 3600,
        describe: totals => hoursText(totals.seconds),
        axisText: value => `${decimalText(value)} h`,
        minStep: 0.25,
        steps: [0.25, 0.5, 1, 2, 3, 6, 12, 24, 48] // They divide a day evenly: one of the lines is at 24 h
    },
    grams: {
        title: 'Filamento',
        measure: totals => totals.grams,
        describe: totals => weightText(totals.grams),
        axisText: value => value < 1000 ? `${decimalText(value)} g` : `${decimalText(value / 1000)} kg`,
        minStep: 1
    },
    cost: {
        title: 'Spesa',
        measure: totals => costOf(totals.grams),
        describe: totals => euroText(costOf(totals.grams)),
        axisText: value => `€${decimalText(value)}`,
        minStep: 0.01
    },
    jobs: {
        title: 'Lavori avviati',
        measure: totals => totals.jobs,
        describe: totals => jobsText(+totals.jobs.toFixed(1)),
        axisText: value => value,
        minStep: 1
    }
};

const statsPanel = (title, html, css = '') =>
    `<section class="stats-panel ${css}"><div class="spec-block-title">${title}</div>${html}</section>`;

// A print in progress has neither an outcome nor its final usage
function renderStats(jobs, livePrint) {
    const ended = jobs.filter(hasEnded);
    const metric = METRICS[byId('metricSelect').value];
    redraw('statsContainer', ended.length === 0
        ? `<div class="empty-view">${livePrint ? 'LA STAMPA IN CORSO SI CONTA QUANDO FINISCE' : emptyMessage()}</div>`
        : [
            trendPanel(ended, metric),
            outcomePanel(ended),
            breakdownPanel(ended),
            rankingPanel('filament', ended, metric),
            rankingPanel('project', ended, metric)
        ].join(''));
}

const startOfMonth = day => `${day.slice(0, 7)}-01`;
const shortDay = day => `${+day.slice(8)}/${+day.slice(5, 7)}`;

// What a column of the chart stands for: the longer the history, the longer the unit
const CHART_UNITS = [
    {
        name: 'giorno',
        maxDays: 62,
        startOf: day => day,
        next: day => shiftDay(day, 1),
        label: shortDay,
        title: day => longDate(dateOf(day))
    },
    {
        name: 'settimana',
        maxDays: 371,
        startOf: day => shiftDay(day, -((dateOf(day).getDay() + 6) % 7)), // Monday
        next: day => shiftDay(day, 7),
        label: shortDay,
        title: day => `Settimana da ${longDate(dateOf(day))}`
    },
    {
        name: 'mese',
        maxDays: Infinity,
        startOf: startOfMonth,
        next: day => startOfMonth(shiftDay(day, 31)),
        label: day => `${monthText(day).slice(0, 3)} ${day.slice(2, 4)}`,
        title: monthText
    }
];

// A print can last for days: its pieces, one for each day, share its duration and its filament
function dailyPieces(j) {
    const { start, end } = runOf(j);
    const pieces = [];
    for (let from = start; from < end;) {
        const to = Math.min(end, new Date(from).setHours(24, 0, 0, 0));
        const day = dayText(new Date(from));
        const share = (to - from) / (end - start);
        pieces.push({
            day,
            isStart: day === dayOf(j),
            status_group: j.status_group,
            print_duration: j.print_duration * share,
            filament_g: j.filament_g * share
        });
        from = to;
    }
    return pieces;
}

const earliest = (...days) => days.sort()[0];
const latest = (...days) => days.sort().at(-1);

// The days of the chart: the chosen period inside the history, or up to today, with every piece
function chartRange(firstDay, lastDay) {
    const period = byId('periodFilter').value;
    const [start, end] = period === 'all' ? [firstDay, today()] : periodRange(period);
    return [
        earliest(firstDay, latest(start, daysOf(allJobs)[0])),
        latest(lastDay, earliest(end, today()))
    ];
}

// Distance between the lines of the chart: about four of them, at round values
function axisStep(highest, { minStep, steps = [] }) {
    const quarter = Math.max(highest / 4, minStep);
    const power = 10 ** Math.floor(Math.log10(quarter));
    const roundStep = ([1, 2, 5].find(factor => factor * power >= quarter) ?? 10) * power;
    return steps.find(step => step >= quarter) ?? roundStep;
}

function trendPanel(jobs, metric) {
    const pieces = jobs.filter(dayOf).flatMap(dailyPieces);
    if (pieces.length === 0) {
        return statsPanel(metric.title, '<div class="stats-note">Nessuno di questi lavori ha una data.</div>', 'wide');
    }

    const days = pieces.map(({ day }) => day).sort();
    const [first, last] = chartRange(days[0], days.at(-1));
    const dayCount = Math.round((dateOf(last) - dateOf(first)) / 86400000) + 1;
    const unit = CHART_UNITS.find(({ maxDays }) => dayCount <= maxDays);

    const piecesByColumn = Map.groupBy(pieces, ({ day }) => unit.startOf(day));
    const totalsOfPieces = group => ({ ...totalsOf(group), jobs: group.filter(({ isStart }) => isStart).length });
    const columns = [];
    for (let start = unit.startOf(first); start <= last; start = unit.next(start)) {
        const group = piecesByColumn.get(start) ?? [];
        columns.push({
            start,
            all: totalsOfPieces(group),
            completed: totalsOfPieces(group.filter(piece => piece.status_group === 'completed')),
            cancelled: totalsOfPieces(group.filter(piece => piece.status_group === 'cancelled'))
        });
    }

    const highest = Math.max(...columns.map(({ all }) => metric.measure(all)));
    const step = axisStep(highest, metric);
    const lineCount = Math.max(1, Math.ceil(highest / step));
    const lines = Array.from({ length: lineCount + 1 }, (_, i) => `
        <div class="chart-line" style="bottom:${i / lineCount * 100}%;"><span>${metric.axisText(+(i * step).toPrecision(6))}</span></div>`);

    const bar = (css, totals) =>
        `<div class="chart-bar ${css}" style="height:${metric.measure(totals) / (lineCount * step) * 100}%;"></div>`;
    const columnTitle = ({ start, all, cancelled }) => [
        unit.title(start),
        `Lavori avviati: ${all.jobs}${cancelled.jobs > 0 ? ` (interrotti: ${cancelled.jobs})` : ''}`,
        usageText(all)
    ].join('\n');
    const labelStep = Math.ceil(columns.length / 12);
    const bars = columns.map((column, i) => `
        <div class="chart-column" title="${columnTitle(column)}">
            ${bar('fill-cancelled', column.cancelled)}
            ${bar('fill-completed', column.completed)}
            ${(columns.length - 1 - i) % labelStep === 0 ? `<span class="chart-label">${unit.label(column.start)}</span>` : ''}
        </div>`);

    const { jobs: count, seconds, grams } = totalsOfPieces(pieces);
    const average = metric.describe({ jobs: count / dayCount, seconds: seconds / dayCount, grams: grams / dayCount });
    const title = `${metric.title} per ${unit.name}`;
    return statsPanel(title, `
        <div class="chart-legend">
            <span><span class="color-dot fill-completed"></span>Stampe completate</span>
            <span><span class="color-dot fill-cancelled"></span>Stampe interrotte</span>
            <span class="chart-average">In media ${average} al giorno</span>
        </div>
        <div class="chart" role="img" aria-label="${title}, da ${longDate(dateOf(first))} a ${longDate(dateOf(last))}">
            <div class="chart-plot">${lines.join('')}${bars.join('')}</div>
        </div>`, 'wide');
}

// Of an even number of values, the average of the two in the middle
function medianOf(values) {
    const sorted = [...values].sort((a, b) => a - b);
    const middle = (sorted.length - 1) / 2;
    return (sorted[Math.floor(middle)] + sorted[Math.ceil(middle)]) / 2;
}

function outcomePanel(jobs) {
    const completed = jobs.filter(j => j.status_group === 'completed');
    const cancelled = jobs.filter(j => j.status_group === 'cancelled');
    const pctOf = group => (group.length / jobs.length * 100).toFixed(1);
    const card = (css, title, group) => shareCard(css, title, group.length, pctOf(group), usageText(totalsOf(group)));
    const slice = (css, group) => `<div class="segment-bar-slice ${css}" style="width:${pctOf(group)}%;"></div>`;

    const reasons = [...Map.groupBy(cancelled, j => j.status_label)].sort(([, a], [, b]) => b.length - a.length);
    const deltas = completed.filter(j => j.delta_str).map(j => j.delta_pct);
    const medianDelta = medianOf(deltas);
    const longest = [...jobs].sort(SORT_ORDERS.dur_desc)[0];

    return statsPanel('Esito delle stampe', `
        <div class="segment-bar">${slice('fill-completed', completed)}${slice('fill-cancelled', cancelled)}</div>
        <div class="breakdown-summary-grid">
            ${card('model', 'Completate', completed)}
            ${card('waste', 'Interrotte', cancelled)}
        </div>
        ${specRow('Motivi delle interruzioni', reasons.map(([label, group]) => `${escapeHtml(label)}: ${group.length}`).join(' &bull; ') || 'Nessuna')}
        ${specRow('Durata media di una stampa completata', completed.length > 0 ? hoursText(totalsOf(completed).seconds / completed.length) : 'N/D')}
        ${specRow('Durata reale rispetto alla stima (mediana)', deltas.length > 0 ? `${medianDelta >= 0.05 ? '+' : ''}${fixed(medianDelta, 1)}%` : 'N/D')}
        ${specRow('Stampa più lunga', `${jobLink(longest, longest.project_name)} (${durationText(longest).replace(' ', '&nbsp;')})`)}`);
}

const MAX_RANKING_ROWS = 8;

// How the filament of a job is shared, as [key, grams] pairs, and how a key is shown
const RANKINGS = {
    filament: {
        title: 'Filamenti usati',
        label: 'Filamento',
        sharesOf: filamentShares,
        nameOf: filamentHtml
    },
    project: {
        title: 'Progetti',
        label: 'Progetto',
        sharesOf: j => [[j.project_name, j.filament_g]],
        nameOf: escapeHtml
    }
};

function rankingPanel(kind, jobs, metric) {
    const { title, label, sharesOf, nameOf } = RANKINGS[kind];
    const totals = new Map();
    for (const j of jobs) {
        for (const [key, grams] of sharesOf(j)) {
            if (!totals.has(key)) totals.set(key, { jobs: 0, seconds: 0, grams: 0 });
            const row = totals.get(key);
            row.jobs++;
            row.seconds += j.print_duration;
            row.grams += grams;
        }
    }
    if (totals.size === 0) return statsPanel(title, '<div class="stats-note">Nessun filamento registrato.</div>');

    const ranking = [...totals].sort(([, a], [, b]) => metric.measure(b) - metric.measure(a));
    const highest = metric.measure(ranking[0][1]);
    const isExpanded = expandedRankings.has(kind);
    const rows = ranking.slice(0, isExpanded ? undefined : MAX_RANKING_ROWS).map(([key, row]) => `
        <tr data-pick="${kind}" data-key="${escapeHtml(key)}" tabindex="0" title="Mostra i lavori">
            <td>
                ${nameOf(key)}
                <div class="ranking-bar"><div style="width:${highest > 0 ? metric.measure(row) / highest * 100 : 0}%;"></div></div>
            </td>
            <td>${row.jobs}</td>
            <td>${hoursText(row.seconds)}</td>
            <td>${weightText(row.grams)}</td>
            <td>${euroText(costOf(row.grams))}</td>
        </tr>`);
    const button = ranking.length > MAX_RANKING_ROWS
        ? `<button class="btn" id="${kind}Toggle" onclick="toggleRanking('${kind}')">${isExpanded ? 'Mostra meno' : `Mostra tutti (${ranking.length})`}</button>`
        : '';
    return statsPanel(title, `
        <table class="stats-table">
            <thead><tr><th>${label}</th><th>Lavori</th><th>Durata</th><th>Massa</th><th>Costo</th></tr></thead>
            <tbody>${rows.join('')}</tbody>
        </table>
        ${button}`);
}

function toggleRanking(kind) {
    if (!expandedRankings.delete(kind)) expandedRankings.add(kind);
    filterJobs();
}

// From a row of a ranking to its jobs
function pickRow(kind, key) {
    pickedRows[kind] = key;
    setViewMode('list');
    window.scrollTo(0, 0);
    byId('resultsFilters').querySelector('button').focus({ preventScroll: true }); // The pressed row is gone
}
