// THE OBJECT AGAINST SUPPORTS, TOWER AND BRIM, AND THE ANALYSIS OF THE G-CODES

const FEATURES = [
    { key: 'model', color: '#10B981', label: 'Oggetto Stampato (Modello Effettivo)' },
    { key: 'prime_tower', color: '#8B5CF6', label: 'Prime Tower (Torre di Spurgo Cambi Colore)' },
    { key: 'support', color: '#F59E0B', label: 'Supporti &amp; Strutture di Sostegno' },
    { key: 'brim', color: '#3B82F6', label: 'Brim &amp; Skirt (Adesione al Piatto)' }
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

const breakdownPanel = jobs => statsPanel('Oggetto stampato e scarto', `
    <div id="breakdownContent">${breakdownContent(jobs)}</div>
    ${analysisControls(jobs)}`);

// The object against supports, tower and brim, for the jobs whose G-Code was analyzed
function breakdownContent(jobs) {
    const analyzed = jobs.filter(j => j.breakdown?.has_breakdown && usageKnown(j));
    const coverage = analyzed.length > 0
        ? `Calcolata su ${jobsText(analyzed.length)} di ${jobs.length}: per il resto`
        : 'Non calcolata:';
    const need = jobs.some(canBeAnalyzed)
        ? `serve l'analisi dei G-Code${report ? ', che si avvia dalla console' : ''}`
        : 'manca il G-Code sulla stampante, o il consumo';
    return `
        <div class="stats-note">${analyzed.length < jobs.length ? `${coverage} ${need}.` : ''}</div>
        ${analyzed.length > 0 ? breakdownDetails({ breakdown: sumBreakdowns(analyzed) }) : ''}`;
}

// An analysis can be stopped even when the filters do not show its jobs any more
function analysisControls(jobs) {
    if (report || !(analysis || jobs.some(canBeAnalyzed))) return '';
    const button = (label, css = '') =>
        `<button class="btn ${css}" id="btnAnalysis" onclick="toggleAnalysis()">${label}</button>`;
    return `
        <div class="analysis-box">
            ${analysis
                ? `<div style="margin-bottom:8px;" id="analysisText">${escapeHtml(analysisText())}</div>${button('<span class="live-pulse"></span>Interrompi')}`
                : button('⚡ Analizza i G-Code mancanti', 'btn-green')}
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

function breakdownSection(j, isLive) {
    const title = 'Ripartizione: Oggetto Stampato vs Supporti &amp; Scarto';
    return j.breakdown?.has_breakdown
        ? `<div class="spec-block-title">${title}${planNote(isLive)}</div>${breakdownDetails(j)}`
        : `<div class="spec-block-title">${title}</div>${analysisBox(j)}`;
}

const shareCard = (css, title, amount, pct, note) => `
    <div class="breakdown-card ${css}">
        <div class="breakdown-card-title">${title}</div>
        <div class="breakdown-card-num">${amount} <span class="breakdown-card-pct">(${pctText(pct)})</span></div>
        <div class="breakdown-card-sub">${note}</div>
    </div>`;

// The finished model against supports, tower and brim
function breakdownDetails(j) {
    const bd = j.breakdown;
    const slices = FEATURES.map(({ key, color, label }) =>
        `<div class="segment-bar-slice" style="width:${bd[`${key}_pct`]}%; background:${color};" title="${label}: ${gramsText(j, bd[`${key}_g`])} (${pctText(bd[`${key}_pct`])})"></div>`
    );
    const rows = FEATURES.filter(({ key }) => key === 'model' || bd[`${key}_pct`] > 0).map(({ key, color, label }) => `
        <div class="breakdown-item-row">
            <div style="display:flex; align-items:center; gap:8px;">
                <span class="color-dot" style="background:${color};"></span>
                <span style="font-weight:600; color:var(--fg-white);">${label}</span>
            </div>
            <div style="font-family:var(--font-mono); text-align:right;">
                <strong>${gramsText(j, bd[`${key}_g`])}</strong> (${pctText(bd[`${key}_pct`])}) &bull; <span style="color:var(${key === 'model' ? '--green-bright' : '--fg-muted'});">${costText(j, bd[`${key}_g`])}</span>
            </div>
        </div>`);

    return `
        <div class="segment-bar">${slices.join('')}</div>
        <div class="breakdown-summary-grid">
            ${shareCard('model', '📦 Oggetto finito (netto)', gramsText(j, bd.model_g), bd.model_pct, `Costo filamento: ${costText(j, bd.model_g)}`)}
            ${shareCard('waste', '🌲 Scarto &amp; ausiliari (totale)', gramsText(j, bd.waste_total_g), bd.waste_total_pct, `Costo ausiliari: ${costText(j, bd.waste_total_g)}`)}
        </div>
        <div style="margin-top:8px;">${rows.join('')}</div>`;
}

function analysisBox(j) {
    const cannotStart = text => `<div class="analysis-box">${text}</div>`;
    if (!fileExists(j)) return cannotStart('Non calcolata: il G-Code di questa stampa non è più sulla stampante.');
    if (report) return cannotStart('Non ancora calcolata per questo file: l&#39;analisi del G-Code si avvia dalla console.');

    const isPending = pendingBreakdowns.has(j.key);
    const error = breakdownErrors.get(j.key);
    const buttonContent = isPending
        ? '<span class="live-pulse"></span>Analisi G-Code e ripartizione in corso...'
        : '⚡ Analizza G-Code &amp; Calcola Ripartizione';
    return `
        <div class="analysis-box">
            <div style="margin-bottom:8px;">Vuoi calcolare la suddivisione esatta tra filamento dell'oggetto e filamento consumato in supporti, torre di spurgo e brim?</div>
            ${error ? `<div style="color:#F59E0B; margin-bottom:8px;">${escapeHtml(error)}</div>` : ''}
            <button class="btn btn-green" id="btnDrawerAnalysis" onclick="requestBreakdown(selectedKey)" ${isPending ? 'disabled' : ''}>${buttonContent}</button>
        </div>`;
}
