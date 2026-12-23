// THE OBJECT AGAINST SUPPORTS, TOWER AND BRIM, AND THE ANALYSIS OF THE G-CODES

const FEATURES = [
    { key: 'model', color: '#10B981', label: 'Oggetto stampato', note: 'Pareti, riempimento, superfici' },
    { key: 'prime_tower', color: '#8B5CF6', label: 'Torre di spurgo', note: 'Pulizia dell&#39;ugello ai cambi di colore' },
    { key: 'support', color: '#F59E0B', label: 'Supporti', note: 'Strutture di sostegno, da staccare' },
    { key: 'brim', color: '#3B82F6', label: 'Brim e skirt', note: 'Adesione al piatto' }
];

const canBeAnalyzed = j => hasEnded(j) && usageKnown(j) && fileExists(j) && !j.breakdown?.has_breakdown;

function requestBreakdown(jobKey) {
    breakdownErrors.delete(jobKey);
    if (!pendingBreakdowns.has(jobKey)) {
        pendingBreakdowns.add(jobKey);
        sendToHost('get_breakdown', { jobKey });
    }
    if (jobKey === selectedKey) refreshInspector();
}

// The button of the statistics
function toggleAnalysis() {
    if (analysis) endAnalysis(); // The file being read will still count
    else startAnalysis();
}

// The shown jobs without a breakdown, one at a time: the printer has to send their whole files
function startAnalysis() {
    const issue = printerIssue();
    if (issue) {
        showNotice('analysis', `${issue}: analisi dei G-Code non avviata.`, 'error');
        return;
    }

    const jobs = shownJobs.filter(canBeAnalyzed);
    const fileSizes = new Map(jobs.map(j => [j.filename, parseFloat(j.file_size_mb) || 0]));
    const totalSize = [...fileSizes.values()].reduce((sum, size) => sum + size, 0);
    const question = `Leggere dalla stampante i G-Code di ${jobsText(jobs.length)} (${fileSizes.size} file, ${sizeText(totalSize)})?`;
    if (!confirm(`${question}\n\nPuò durare parecchi minuti: intanto la console si può usare, e i risultati già calcolati restano anche se interrompi.`)) return;

    showNotice('analysis'); // Removes the outcome of the previous one
    analysis = { waiting: jobs, total: jobs.length, unreadable: [] };
    analyzeNext();
    filterJobs();
}

function analyzeNext() {
    analysis.current = analysis.waiting.shift();
    requestBreakdown(analysis.current.key);
}

// To be called with the outcome of the job of the moment. Without its file the others can still be read
function goOnWithAnalysis({ error, isPrinterFailure }) {
    if (isPrinterFailure) {
        suspendAnalysis('La stampante non risponde');
        return;
    }

    const { waiting, total, unreadable } = analysis;
    if (error) unreadable.push(`#${analysis.current.job_id}`);
    if (waiting.length > 0) {
        analyzeNext();
        showAnalysisStep();
    } else if (unreadable.length === 0) {
        endAnalysis(`Analisi dei G-Code completata: ${jobsText(total)}.`);
    } else {
        const names = unreadable.slice(0, 5).join(', ') + (unreadable.length > 5 ? '...' : '');
        endAnalysis(`Analisi dei G-Code completata. Per ${jobsText(unreadable.length)} su ${total} il file non è più sulla stampante, o è stato sostituito: ${names}`, 'error');
    }
}

function suspendAnalysis(reason) {
    const done = analysis.total - analysis.waiting.length - 1;
    endAnalysis(`${reason}: analisi dei G-Code sospesa dopo ${jobsText(done)} su ${analysis.total}.`, 'error');
}

function endAnalysis(message, kind) {
    analysis = null;
    showNotice('analysis', message, kind);
    filterJobs();
}

const analysisText = () =>
    `Analisi in corso: ${analysis.total - analysis.waiting.length} di ${analysis.total} \u2022 ${analysis.current.project_name}`;

// The button stays the same: a click or the focus would get lost at every file
function showAnalysisStep() {
    if (!byId('analysisText')) return;
    byId('analysisText').textContent = analysisText();
    byId('breakdownContent').innerHTML = breakdownContent(shownJobs.filter(hasEnded));
}

const breakdownPanel = jobs => statsPanel('cube', 'Oggetto e scarto', `
    <div id="breakdownContent">${breakdownContent(jobs)}</div>
    ${analysisControls(jobs)}`);

// The object against supports, tower and brim, for the jobs whose G-Code was analyzed
function breakdownContent(jobs) {
    const analyzed = jobs.filter(j => j.breakdown?.has_breakdown && usageKnown(j));
    const coverage = analyzed.length > 0
        ? `Calcolato su ${jobsText(analyzed.length)} di ${jobs.length}: per il resto`
        : 'Non calcolato:';
    const need = jobs.some(canBeAnalyzed)
        ? `serve l'analisi dei G-code${report ? ', che si avvia dalla console' : ''}`
        : 'manca il G-code sulla stampante, o il consumo';
    return `
        ${analyzed.length > 0 ? breakdownDetails({ breakdown: sumBreakdowns(analyzed), filaments: [] }, costsOfParts(analyzed)) : ''}
        ${analyzed.length < jobs.length ? `<p class="hint">${coverage} ${need}.</p>` : ''}`;
}

// An analysis can be stopped even when the filters do not show its jobs any more
function analysisControls(jobs) {
    if (report || !(analysis || jobs.some(canBeAnalyzed))) return '';
    const button = label => `<button type="button" class="btn btn-small" id="btnAnalysis" onclick="toggleAnalysis()">${label}</button>`;
    return `
        <div class="analysis-box">
            ${analysis
                ? `<span id="analysisText">${escapeHtml(analysisText())}</span>${button('<span class="live-pulse"></span>Interrompi')}`
                : `<span>Legge dalla stampante i G-code che mancano, uno alla volta.</span>${button(`${icon('bolt')}Analizza`)}`}
        </div>`;
}

function sumBreakdowns(jobs) {
    const sum = {};
    const addShare = (key, grams, total) => {
        sum[`${key}_g`] = grams;
        sum[`${key}_pct`] = total > 0 ? +(grams / total * 100).toFixed(1) : 0;
    };
    const gramsOf = key => jobs.reduce((grams, { breakdown }) => grams + breakdown[`${key}_g`], 0);
    const total = gramsOf('model') + gramsOf('waste_total');
    for (const key of ['waste_total', ...FEATURES.map(feature => feature.key)]) addShare(key, gramsOf(key), total);
    return sum;
}

// Every job has its own price for the filament
function costsOfParts(jobs) {
    const costOfPart = key => jobs.reduce((sum, j) => sum + costOf(j, j.breakdown[`${key}_g`]), 0);
    return Object.fromEntries(['waste_total', ...FEATURES.map(({ key }) => key)].map(key => [key, euroText(costOfPart(key))]));
}

function breakdownSection(j, isLive) {
    const note = j.breakdown?.has_breakdown && isLive ? PLAN_NOTE : '';
    return section('cube', 'Oggetto e scarto', j.breakdown?.has_breakdown ? breakdownDetails(j) : analysisBox(j), note);
}

const shareCard = (css, name, amount, pct, note) => `
    <div class="share-card ${css}">
        <div class="share-title">${name}</div>
        <div class="share-amount">${amount} <small>${pctText(pct)}</small></div>
        <div class="share-note">${note}</div>
    </div>`;

// The finished model against supports, tower and brim
function breakdownDetails(j, costs) {
    const bd = j.breakdown;
    const gramsOf = key => gramsText(j, bd[`${key}_g`]);
    const costOfPart = key => costs?.[key] ?? costText(j, bd[`${key}_g`]);
    const slices = FEATURES.filter(({ key }) => bd[`${key}_pct`] > 0).map(({ key, color, label }) =>
        `<div style="width:${bd[`${key}_pct`]}%; background:${color};" title="${label}: ${gramsOf(key)} (${pctText(bd[`${key}_pct`])})"></div>`
    );
    const rows = FEATURES.filter(({ key }) => key !== 'model' && bd[`${key}_pct`] > 0).map(({ key, color, label, note }) => `
        <div class="part-row">
            <span class="dot" style="background:${color};"></span>
            <span class="part-name">${label}<small>${note}</small></span>
            <span class="part-amount"><strong>${gramsOf(key)}</strong> (${pctText(bd[`${key}_pct`])}) &bull; ${costOfPart(key)}</span>
        </div>`);

    return `
        <div class="share-bar">${slices.join('')}</div>
        <div class="share-cards">
            ${shareCard('completed', 'Oggetto finito', gramsOf('model'), bd.model_pct, costOfPart('model'))}
            ${shareCard('waste', 'Scarto', gramsOf('waste_total'), bd.waste_total_pct, costOfPart('waste_total'))}
        </div>
        ${rows.join('')}`;
}

function analysisBox(j) {
    const cannotStart = text => `<div class="analysis-box">${text}</div>`;
    if (!fileExists(j)) return cannotStart('Non calcolato: il G-code di questa stampa non è più sulla stampante.');
    if (report) return cannotStart('Non ancora calcolato per questo file: l&#39;analisi del G-code si avvia dalla console.');

    const isPending = pendingBreakdowns.has(j.key);
    const error = breakdownErrors.get(j.key);
    const text = error
        ? `<span class="error-text">${escapeHtml(error)}</span>`
        : '<span>Quanto filamento va nell&#39;oggetto, e quanto in supporti, torre di spurgo e brim.</span>';
    const label = isPending ? '<span class="live-pulse"></span>Analisi in corso…' : `${icon('bolt')}Analizza il G-code`;
    return `
        <div class="analysis-box">
            ${text}
            <button type="button" class="btn btn-small" id="btnDrawerAnalysis" onclick="requestBreakdown(selectedKey)" ${isPending ? 'disabled' : ''}>${label}</button>
        </div>`;
}
