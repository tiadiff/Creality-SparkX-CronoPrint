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
        measure: totals => totals.cost,
        describe: totals => euroText(totals.cost),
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

const statsPanel = (iconName, title, html, css = '') =>
    `<section class="panel ${css}"><h2 class="section-title">${icon(iconName)}${title}</h2>${html}</section>`;

// A print in progress has neither an outcome nor its final usage
function renderStats(jobs) {
    const ended = jobs.filter(hasEnded);
    const metric = METRICS[byId('metricSelect').value];
    const pieces = ended.filter(dayOf).flatMap(dailyPieces);
    redraw('statsContainer', ended.length === 0 ? emptyView() : [
        trendPanel(pieces, metric),
        calendarPanel(pieces, metric),
        outcomePanel(ended),
        breakdownPanel(ended),
        rankingPanel('filament', ended, metric),
        rankingPanel('project', ended, metric)
    ].join(''));
}

const startOfMonth = day => `${day.slice(0, 7)}-01`;
const startOfWeek = day => shiftDay(day, -((dateOf(day).getDay() + 6) % 7)); // Monday
const shortDay = day => `${+day.slice(8)}/${+day.slice(5, 7)}`;

// What a column of the chart stands for: the longer the history, the longer the unit
const CHART_UNITS = [
    {
        name: 'giorno',
        maxDays: 62,
        startOf: day => day,
        next: day => shiftDay(day, 1),
        label: shortDay
    },
    {
        name: 'settimana',
        maxDays: 371,
        startOf: startOfWeek,
        next: day => shiftDay(day, 7),
        label: shortDay
    },
    {
        name: 'mese',
        maxDays: Infinity,
        startOf: startOfMonth,
        next: day => startOfMonth(shiftDay(day, 31)),
        label: day => `${monthText(day).slice(0, 3)} ${day.slice(2, 4)}`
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
            filament_g: j.filament_g * share,
            filaments: j.filaments
        });
        from = to;
    }
    return pieces;
}

// A job counts in the day of its start
const totalsOfPieces = pieces => ({ ...totalsOf(pieces), jobs: pieces.filter(({ isStart }) => isStart).length });

const earliest = (...days) => days.sort()[0];
const latest = (...days) => days.sort().at(-1);

// The days of the charts: the chosen period inside the history, or up to today, with every piece
function chartRange(pieces) {
    const days = pieces.map(({ day }) => day).sort();
    const period = byId('periodFilter').value;
    const [start, end] = period === 'all' ? [days[0], today()] : periodRange(period);
    return [
        earliest(days[0], latest(start, daysOf(allJobs)[0])),
        latest(days.at(-1), earliest(end, today()))
    ];
}

// Distance between the lines of the chart: about four of them, at round values
function axisStep(highest, { minStep, steps = [] }) {
    const quarter = Math.max(highest / 4, minStep);
    const power = 10 ** Math.floor(Math.log10(quarter));
    const roundStep = ([1, 2, 5].find(factor => factor * power >= quarter) ?? 10) * power;
    return steps.find(step => step >= quarter) ?? roundStep;
}

// A click on some days shows their jobs
const daysText = (first, last) => first === last ? longDate(dateOf(first)) : `Dal ${longDate(dateOf(first))} al ${longDate(dateOf(last))}`;
const pickDays = (first, last) => `data-pick="days" data-key="${first}/${last}"`;
const daysTitle = (first, last, totals) => [daysText(first, last), `Lavori avviati: ${totals.jobs}`, usageText(totals)].join('\n');

function trendPanel(pieces, metric) {
    if (pieces.length === 0) {
        return statsPanel('chart', metric.title, '<p class="hint">Nessuno di questi lavori ha una data.</p>', 'wide');
    }

    const [first, last] = chartRange(pieces);
    const dayCount = Math.round((dateOf(last) - dateOf(first)) / 86400000) + 1;
    const unit = CHART_UNITS.find(({ maxDays }) => dayCount <= maxDays);

    const piecesByColumn = Map.groupBy(pieces, ({ day }) => unit.startOf(day));
    const columns = [];
    for (let start = unit.startOf(first); start <= last; start = unit.next(start)) {
        const group = piecesByColumn.get(start) ?? [];
        columns.push({
            start,
            end: shiftDay(unit.next(start), -1),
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

    const bar = (css, totals) => {
        const height = metric.measure(totals) / (lineCount * step) * 100;
        return `<div class="chart-bar ${css} ${height > 0 ? '' : 'is-empty'}" style="height:${height}%;"></div>`;
    };
    const labelStep = Math.ceil(columns.length / 12);
    const bars = columns.map(({ start, end, all, completed, cancelled }, i) => `
        <div class="chart-column" ${all.jobs > 0 ? `${pickDays(start, end)} tabindex="0"` : ''} title="${daysTitle(start, end, all)}">
            ${bar('fill-cancelled', cancelled)}
            ${bar('fill-completed', completed)}
            ${(columns.length - 1 - i) % labelStep === 0 ? `<span class="chart-label">${unit.label(start)}</span>` : ''}
        </div>`);

    const totals = totalsOfPieces(pieces);
    const average = Object.fromEntries(Object.entries(totals).map(([name, value]) => [name, value / dayCount]));
    const title = `${metric.title} per ${unit.name}`;
    return statsPanel('chart', title, `
        <div class="legend">
            <span><span class="dot fill-completed"></span>Stampe completate</span>
            <span><span class="dot fill-cancelled"></span>Stampe interrotte</span>
            <span class="legend-end">In media ${metric.describe(average)} al giorno</span>
        </div>
        <div class="chart" role="group" aria-label="${title}, da ${longDate(dateOf(first))} a ${longDate(dateOf(last))}">
            <div class="chart-plot">${lines.join('')}${bars.join('')}</div>
        </div>`, 'wide');
}

const CALENDAR_WEEKS = 53;
const CALENDAR_LEVELS = 4;

// A year up to the last day of the chart, a square for every day: the days without prints show up too
function calendarPanel(pieces, metric) {
    if (pieces.length === 0) return '';

    const [, last] = chartRange(pieces);
    const start = shiftDay(startOfWeek(last), -7 * (CALENDAR_WEEKS - 1));
    const totalsByDay = new Map([...Map.groupBy(pieces, ({ day }) => day)].map(([day, group]) => [day, totalsOfPieces(group)]));
    const active = [...totalsByDay].filter(([day, totals]) => day >= start && metric.measure(totals) > 0);
    const ranked = active.map(([, totals]) => metric.measure(totals)).sort((a, b) => a - b);

    // A quarter of the days for every shade: a single very long day does not make the others pale
    const levelOf = value => value > 0 ? Math.ceil((ranked.lastIndexOf(value) + 1) / ranked.length * CALENDAR_LEVELS) : 0;
    const square = day => {
        if (day > last) return '<span></span>';
        const totals = totalsByDay.get(day);
        if (!totals) return `<span class="calendar-day" title="${longDate(dateOf(day))}\nNessuna stampa"></span>`;
        return `<span class="calendar-day" data-level="${levelOf(metric.measure(totals))}" ${pickDays(day, day)} title="${daysTitle(day, day, totals)}"></span>`;
    };

    const weekdays = ['Lun', '', 'Mer', '', 'Ven', '', 'Dom'].map(name => `<span class="calendar-weekday">${name}</span>`);
    const weeks = Array.from({ length: CALENDAR_WEEKS }, (_, week) => {
        const days = Array.from({ length: 7 }, (_, i) => shiftDay(start, week * 7 + i));
        const firstOfMonth = days.find(day => day.endsWith('-01'));
        const name = firstOfMonth ? monthText(firstOfMonth).slice(0, 3) : '';
        return `<span class="calendar-month">${name}</span>${days.map(square).join('')}`;
    });

    const [busiestDay, busiest] = active.toSorted(([, a], [, b]) => metric.measure(b) - metric.measure(a))[0] ?? [];
    const summary = busiest
        ? `${active.length === 1 ? '1 giorno' : `${active.length} giorni`} con stampe. Il più intenso: ${longDate(dateOf(busiestDay))}, ${metric.describe(busiest)}`
        : '';
    return statsPanel('calendar', 'Un anno di stampe', `
        <div class="legend">
            <span>${summary}</span>
            <span class="legend-end calendar-scale">Meno ${'<i></i>'.repeat(CALENDAR_LEVELS + 1)} Di più</span>
        </div>
        <div class="calendar" role="img" aria-label="${metric.title} di ogni giorno: ${summary}"><span></span>${weekdays.join('')}${weeks.join('')}</div>`, 'wide calendar-panel');
}

// Of an even number of values, the average of the two in the middle
function medianOf(values) {
    const sorted = [...values].sort((a, b) => a - b);
    const middle = (sorted.length - 1) / 2;
    return (sorted[Math.floor(middle)] + sorted[Math.ceil(middle)]) / 2;
}

const statsRow = (label, html) => `<div class="row"><span class="row-label">${label}</span><span class="row-value">${html}</span></div>`;

function outcomePanel(jobs) {
    const completed = jobs.filter(j => j.status_group === 'completed');
    const cancelled = jobs.filter(j => j.status_group === 'cancelled');
    const pctOf = group => (group.length / jobs.length * 100).toFixed(1);
    const card = (css, name, group) => shareCard(css, name, group.length, pctOf(group), usageText(totalsOf(group)));
    const slice = (css, group) => group.length > 0 ? `<div class="${css}" style="width:${pctOf(group)}%;"></div>` : '';

    const reasons = [...Map.groupBy(cancelled, j => j.status_label)].sort(([, a], [, b]) => b.length - a.length);
    const deltas = completed.filter(j => j.delta_str).map(j => j.delta_pct);
    const medianDelta = medianOf(deltas);
    const longest = [...jobs].sort(SORT_ORDERS.dur_desc)[0];

    return statsPanel('check', 'Esito delle stampe', `
        <div class="share-bar">${slice('fill-completed', completed)}${slice('fill-cancelled', cancelled)}</div>
        <div class="share-cards">
            ${card('completed', 'Completate', completed)}
            ${card('waste', 'Interrotte', cancelled)}
        </div>
        ${statsRow('Motivi delle interruzioni', reasons.map(([label, group]) => `${escapeHtml(label)}: ${group.length}`).join(' &bull; ') || 'Nessuna')}
        ${statsRow('Durata media di una stampa completata', completed.length > 0 ? hoursText(totalsOf(completed).seconds / completed.length) : 'N/D')}
        ${statsRow('Durata reale rispetto alla stima (mediana)', deltas.length > 0 ? `${medianDelta >= 0.05 ? '+' : ''}${fixed(medianDelta, 1)}%` : 'N/D')}
        ${statsRow('Stampa più lunga', `${jobLink(longest, longest.project_name)} (${durationText(longest).replace(' ', '&nbsp;')})`)}`);
}

const MAX_RANKING_ROWS = 8;

// How the filament of a job is shared, as [key, grams, cost], and how a key is shown
const RANKINGS = {
    filament: {
        icon: 'spool',
        title: 'Filamenti usati',
        label: 'Filamento',
        sharesOf: j => filamentShares(j).map(([key, grams]) => [key, grams, grams * priceOf(partsOfKey(key).name) / 1000]),
        nameOf: filamentHtml
    },
    project: {
        icon: 'cube',
        title: 'Progetti',
        label: 'Progetto',
        sharesOf: j => [[j.project_name, j.filament_g, costOf(j)]],
        nameOf: escapeHtml
    }
};

function rankingPanel(kind, jobs, metric) {
    const { icon: iconName, title: name, label, sharesOf, nameOf } = RANKINGS[kind];
    const totals = new Map();
    for (const j of jobs) {
        for (const [key, grams, cost] of sharesOf(j)) {
            if (!totals.has(key)) totals.set(key, { jobs: 0, seconds: 0, grams: 0, cost: 0 });
            const row = totals.get(key);
            row.jobs++;
            row.seconds += j.print_duration;
            row.grams += grams;
            row.cost += cost;
        }
    }
    if (totals.size === 0) return statsPanel(iconName, name, '<p class="hint">Nessun filamento registrato.</p>');

    const ranking = [...totals].sort(([, a], [, b]) => metric.measure(b) - metric.measure(a));
    const highest = metric.measure(ranking[0][1]);
    const isExpanded = expandedRankings.has(kind);
    const rows = ranking.slice(0, isExpanded ? undefined : MAX_RANKING_ROWS).map(([key, row]) => `
        <tr data-pick="${kind}" data-key="${escapeHtml(key)}" tabindex="0" title="Mostra i lavori">
            <td>
                ${nameOf(key)}
                <div class="level-bar"><div style="width:${highest > 0 ? metric.measure(row) / highest * 100 : 0}%;"></div></div>
            </td>
            <td>${row.jobs}</td>
            <td>${hoursText(row.seconds)}</td>
            <td>${weightText(row.grams)}</td>
            <td>${euroText(row.cost)}</td>
        </tr>`);
    const button = ranking.length > MAX_RANKING_ROWS
        ? `<button type="button" class="btn btn-small" id="${kind}Toggle" onclick="toggleRanking('${kind}')">${isExpanded ? 'Mostra meno' : `Mostra tutti (${ranking.length})`}</button>`
        : '';
    return statsPanel(iconName, name, `
        <table class="ranking">
            <thead><tr><th>${label}</th><th>Lavori</th><th>Durata</th><th>Massa</th><th>Costo</th></tr></thead>
            <tbody>${rows.join('')}</tbody>
        </table>
        ${button}`);
}

function toggleRanking(kind) {
    if (!expandedRankings.delete(kind)) expandedRankings.add(kind);
    filterJobs();
}

// What can be picked in the statistics to see its jobs: its words, and which jobs it keeps
const PICKS = {
    filament: {
        label: filamentText,
        keeps: (j, filament) => filamentShares(j).some(([key]) => key === filament)
    },
    project: {
        label: project => `Progetto: ${project}`,
        keeps: (j, project) => j.project_name === project
    },
    days: {
        label: days => daysText(...days.split('/')),
        keeps: (j, days) => {
            const [first, last] = days.split('/');
            return Boolean(dayOf(j)) && dailyPieces(j).some(({ day }) => day >= first && day <= last);
        }
    }
};

function pickRow(kind, key) {
    pickedRows[kind] = key;
    setViewMode('list');
    window.scrollTo(0, 0);
    byId('filterChips').querySelector('button').focus({ preventScroll: true }); // The pressed row is gone
}
