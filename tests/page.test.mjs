// The page of the console without a browser: node --test tests/page.test.mjs
//
// The scripts of the page share their names, as in the browser: a test reads and calls them by name, in the same context.
import assert from 'node:assert/strict';
import { readdirSync, readFileSync } from 'node:fs';
import test from 'node:test';
import vm from 'node:vm';

const WWWROOT = new URL('../SparkXPrintConsole/wwwroot/', import.meta.url);
const read = name => readFileSync(new URL(name, WWWROOT), 'utf8');
const html = read('index.html');
const scriptNames = [...html.matchAll(/<script src="([^"]+)">/g)].map(([, name]) => name);

// It starts the page: it needs its elements as soon as it is read. The others only define what it uses
const START_SCRIPT = 'js/main.js';

function openPage({ createdAt } = {}) {
    const written = [];
    const link = { click: () => {} };
    const context = vm.createContext({
        console, Intl, setTimeout, clearTimeout,
        URL: { createObjectURL: blob => written.push(blob), revokeObjectURL: () => {} },
        Blob: class { constructor(parts) { this.text = parts.join(''); } },
        document: { getElementById: () => null, createElement: () => link, activeElement: null }
    });
    vm.runInContext(`const report = ${createdAt ? `{ createdAt: ${createdAt} }` : 'null'};`, context);
    for (const name of scriptNames.filter(name => name !== START_SCRIPT)) vm.runInContext(read(name), context, { filename: name });
    const page = expression => vm.runInContext(expression, context);
    page.written = written;
    page.set = (name, value) => { context.given = value; page(`${name} = given`); };
    return page;
}

const slot = (name, color, pct, used_g, index = 0) =>
    ({ index, name, color_hex: color, type: 'PLA', pct, used_g, used_m: used_g / 3, planned_g: used_g });

const makeJob = (changes = {}) => ({
    key: '1', job_id: '0000A1', project_name: 'Vaso', filename: 'Vaso_PLA_1h2m.gcode', status: 'completed',
    status_group: 'completed', status_label: 'Completata', timestamp: 0, start_time: 'N/D', end_time: 'N/D',
    print_duration: 3600, print_duration_str: '1h 0m', total_duration: 3900, filament_g: 100, filament_m: 33.5,
    usage_recorded: true, nozzle_diameter: '0.4', layer_height: '0.2', is_archived: false, resumes: null,
    filaments: [slot('Hyper PLA @SPARKX i7', '#14B8A6', 100, 100)], ...changes
});

test('every script of the page can be read', () => {
    const files = readdirSync(new URL('js/', WWWROOT)).map(name => `js/${name}`).sort();
    assert.deepEqual([...scriptNames].sort(), files, 'index.html loads every script, once');
    for (const name of scriptNames) new vm.Script(read(name), { filename: name });
});

test('the page has every element that its scripts ask for', () => {
    const code = scriptNames.map(read).join('\n');
    const known = new Set([...(html + code).matchAll(/\bid="([\w-]+)"/g)].map(([, id]) => id));
    const wanted = new Set([...code.matchAll(/\bbyId\('([\w-]+)'\)/g)].map(([, id]) => id));
    assert.ok(wanted.size > 50);
    assert.deepEqual([...wanted].filter(id => !known.has(id)), []);
});

test('the page has every icon that it shows, and no other', () => {
    const known = [...html.matchAll(/<symbol id="icon-([\w-]+)"/g)].map(([, name]) => name);
    const code = scriptNames.map(read).join('\n');
    const wanted = [...(html + code).matchAll(/\bicon\('([\w-]+)'\)|#icon-([\w-]+)/g)].map(([, one, other]) => one ?? other);
    assert.ok(known.length > 0);
    assert.deepEqual(wanted.filter(name => !known.includes(name)), []);
    // The name of an icon can also be a value, as in statsPanel('cube', …)
    assert.deepEqual(known.filter(name => !wanted.includes(name) && !code.includes(`'${name}'`)), []);
});

test('numbers are written in Italian', () => {
    const page = openPage();
    assert.equal(page('weightText(86.04)'), '86,0 g');
    assert.equal(page('weightText(999.97)'), '1,00 kg');
    assert.equal(page('weightText(1234.5)'), '1,23 kg');
    assert.equal(page('euroText(1234.5)'), '€1.234,50');
    assert.equal(page('fixed(-0.01, 1)'), '0,0');
    assert.equal(page('hoursText(93784)'), '26h 3m');
    assert.equal(page('secondsOf("1d 5h 40m 57s")'), 106857);
});

test('a filament is told by its name and its color', () => {
    const page = openPage();
    const texts = {
        'Hyper PLA #14B8A6': 'Hyper PLA turchese', 'PETG #2563EB': 'PETG blu', 'PETG #475569': 'PETG grigio scuro',
        'TPU 95A #0EA5E9': 'TPU 95A azzurro', 'PLA RED #FF0000': 'PLA RED', 'PLA #FFFFFF': 'PLA bianco', PLA: 'PLA',
        'PLA #1E293B': 'PLA grigio scuro', 'PLA #000080': 'PLA blu', 'PLA #0A0A0C': 'PLA nero'
    };
    for (const [key, text] of Object.entries(texts)) {
        assert.equal(page(`filamentText(${JSON.stringify(key)})`), text);
    }
    page.set('globalThis.slot', slot('PLA RED(vase.3mf)', '#ff0000', 100, 10));
    assert.equal(page('filamentKey(slot)'), 'PLA RED #FF0000');
    page.set('globalThis.slot', slot('PLA', '#64748B', 100, 10)); // What the console writes when it does not know it
    assert.equal(page('filamentKey(slot)'), 'PLA');
});

test('every filament costs its own price', () => {
    const page = openPage();
    page.set('globalThis.job', makeJob({
        filaments: [
            slot('PLA Silk @SPARKX i7', '#FACC15', 75, 75), slot('PLA Silk @SPARKX i7', '#6D4AA5', 15, 15, 1),
            slot('PETG', '#2563EB', 10, 10, 2)
        ]
    }));
    assert.equal(page('costOf(job)').toFixed(2), '2.00');
    page.set('filamentPrices', new Map([['PLA Silk', 30]]));
    assert.equal(page('costOf(job)').toFixed(2), '2.90'); // 90 g at 30 €/kg and 10 g at 20 €/kg
    assert.equal(page('costOf(job, 50)').toFixed(2), '1.45');
    assert.equal(page('priceRange()'), 'da 20,00 a 30,00 €/kg');
    page.set('globalThis.job', makeJob({ filaments: [] }));
    assert.equal(page('costOf(job)').toFixed(2), '2.00');
});

test('days and periods follow the calendar', () => {
    const page = openPage({ createdAt: new Date(2026, 2, 30, 9).getTime() / 1000 });
    assert.equal(page('today()'), '2026-03-30');
    assert.equal(page('shiftDay("2026-03-28", 2)'), '2026-03-30'); // Over the change to daylight saving time
    assert.equal(page('shiftDay("2024-02-28", 1)'), '2024-02-29');
    assert.deepEqual([...page('periodRange("2026-02")')], ['2026-02-01', '2026-02-28']);
    assert.deepEqual([...page('periodRange("last7")')], ['2026-03-24', '2026-03-30']);
    assert.deepEqual([...page('periodRange("2025")')], ['2025-01-01', '2025-12-31']);
    assert.equal(page('monthText("2026-12-01")'), 'Dicembre 2026');
    assert.equal(page('nearTimeText(new Date(2026, 2, 31, 3, 5))'), 'domani alle 03:05');
    assert.equal(page('nearTimeText(new Date(2026, 3, 2, 17, 45))'), 'giovedì 2 alle 17:45');
});

test('a resumed print is counted back from its end', () => {
    const page = openPage();
    page.set('globalThis.job', makeJob({
        timestamp: 1_780_000_000, end_time: '2026-06-01 12:00', total_duration: 36000, resumes: '0000A0'
    }));
    const { start, end } = page('runOf(job)');
    assert.equal(end, new Date(2026, 5, 1, 12).getTime());
    assert.equal(end - start, 36_000_000);
});

test('the search finds words, accents, decimals and colors', () => {
    const page = openPage();
    page.set('globalThis.job', makeJob({
        timestamp: new Date(2026, 10, 6, 17, 32).getTime() / 1000, filaments: [slot('PETG', '#2563EB', 100, 100)]
    }));
    const found = page('searchTextOf(job)');
    for (const words of ['venerdì 6 novembre', '0,4 mm', 'petg blu', '#0000a1', 'completata']) {
        assert.ok(found.includes(page(`normalizeText(${JSON.stringify(words)})`)), words);
    }
    assert.ok(!found.includes('archivio'));
});

test('the jobs are sorted, with the unknown values last', () => {
    const page = openPage();
    page.set('globalThis.jobs', [
        makeJob({ key: 'a', project_name: 'Vite 10', print_duration: 500 }),
        makeJob({ key: 'b', project_name: 'vite 9', print_duration: 0, usage_recorded: false }),
        makeJob({ key: 'c', project_name: 'Anello', print_duration: 90 })
    ]);
    const keysBy = order => page(`[...jobs].sort(SORT_ORDERS.${order}).map(j => j.key).join('')`);
    assert.equal(keysBy('name_asc'), 'cba');
    assert.equal(keysBy('name_desc'), 'abc');
    assert.equal(keysBy('dur_desc'), 'acb');
    assert.equal(keysBy('dur_asc'), 'cab');
});

test('the CSV can be opened by a spreadsheet', () => {
    const page = openPage();
    page.set('allJobs', [
        makeJob({ project_name: '=2+3', filename: 'uno;due,"tre".gcode' }), makeJob({ usage_recorded: false })
    ]);
    page('shownJobs = allJobs');
    page('downloadCsv()');
    const [blob] = page.written;
    const lines = blob.text.split('\r\n');
    assert.ok(blob.text.startsWith('\ufeffID'));
    assert.equal(lines.length, 4); // The names, two jobs and the end of the last line
    assert.ok(lines[1].includes('\t=2+3'), 'not a formula');
    assert.ok(lines[1].includes('"uno;due,""tre"".gcode"'));
    assert.match(lines[1], /[;,]"?2[,.]00"?[;,]/); // The cost, with the separators of the language
});

test('a text of the user is never read as HTML', () => {
    const page = openPage();
    page.set('globalThis.job', makeJob({ project_name: '<img src=x onerror=alert(1)>' }));
    page('allJobs = [job]');
    for (const view of ['jobRow(job)', 'jobCard(job)', 'tableRow(job)']) {
        assert.ok(!page(view).includes('<img src=x'), view);
    }
});

test('the statistics add up the jobs and find the middle', () => {
    const page = openPage();
    assert.equal(page('medianOf([9, 1, 5])'), 5);
    assert.equal(page('medianOf([4, 1, 3, 2])'), 2.5);
    page.set('globalThis.jobs', [makeJob(), makeJob({ print_duration: 1800, filament_g: 50 })]);
    const totals = page('totalsOf(jobs)');
    assert.deepEqual({ ...totals, cost: totals.cost.toFixed(2) }, { jobs: 2, seconds: 5400, grams: 150, cost: '3.00' });
});
