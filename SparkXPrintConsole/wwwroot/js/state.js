// STATE OF THE PAGE, AND WHAT EVERY OTHER SCRIPT NEEDS

let allJobs = [];
let shownJobs = []; // What the filters keep, in the chosen order
let searchTexts = new Map(); // What the search box looks into, by key of the job
let currentStatusFilter = 'all';
let currentView = 'list';
let costPerKg = 20.0; // Euro, for the filaments without a price of their own
let filamentPrices = new Map(); // The others, by the name of the filament
let printerIp = '192.168.78.50';
let printerPort = 7125;
let pollInterval = 3;
let notifyPrintEvents = true;
let isSyncing = false;
let activeLiveStatus = null;
let selectedKey = null;
const pendingBreakdowns = new Set();
const breakdownErrors = new Map();
let analysis = null; // Of the missing G-Codes, while it runs: the job of the moment, the ones waiting and the outcomes
const pickedRows = {}; // The row chosen in a ranking of the statistics, by kind of ranking
const expandedRankings = new Set();
let notes = new Map(); // The personal notes that the console keeps, by key of the job
const unsavedNotes = new Map(); // The ones whose last change the console has not confirmed yet
let endedJobKeys = []; // Told by the notice that is still open
let maintenance = []; // What to do every so many hours of print
let maintenanceError = null; // Why the console cannot read it
let spools = []; // The ones in use, with the filament that was on them at a given time
let spoolsError = null;
let dataFolder = ''; // Where the console keeps its files
let lastBackup = 0; // When it made the last daily copy of them, 0 when there is none

const byId = id => document.getElementById(id);

// By the key of the console: after a reset the printer gives the same IDs to other jobs
const findJob = key => allJobs.find(j => j.key === key);

// Draws a part of the page again. The focus goes back where it was, on the new version of the element that had it
function redraw(id, html) {
    const container = byId(id);
    const old = container.contains(document.activeElement) ? document.activeElement : null;
    container.innerHTML = html;
    if (!old) return;

    const isSame = element => element.id === old.id && ['job', 'pick', 'key'].every(name => element.dataset[name] === old.dataset[name]);
    [...container.querySelectorAll('[id], [data-job], [data-pick]')].find(isSame)?.focus({ preventScroll: true });
}
