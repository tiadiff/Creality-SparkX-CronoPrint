// ACTIONS: SYNC, REPRINT, DOWNLOAD AND EXPORT

function setSyncing(value) {
    isSyncing = value;
    const button = byId('btnSync');
    button.disabled = value;
    button.textContent = value ? 'Sincronizzazione...' : 'Aggiorna (F5)';
    if (allJobs.length === 0) filterJobs(); // The empty view tells what is going on
}

function triggerSync() {
    if (isSyncing) return;
    setSyncing(true);
    sendToHost('sync');
}

// Why the printer cannot do what it is asked for, if there is a reason
function printerIssue() {
    if (!activeLiveStatus?.is_connected) return 'Stampante non raggiungibile';
    return activeLiveStatus.is_printing ? 'La stampante è al lavoro' : '';
}

const UNIT_SECONDS = { d: 86400, h: 3600, m: 60, s: 1 };

// Seconds of a duration like "1d 5h 40m 57s", 0 when it is not known
const secondsOf = text => [...text.matchAll(/(\d+)([dhms])/g)].reduce((sum, [, count, unit]) => sum + count * UNIT_SECONDS[unit], 0);

// With what the print takes. Of the earlier ones of the same file the shortest tells the time: a pause lengthens the others
function reprintQuestion(job) {
    const durations = allJobs
        .filter(j => j.status === 'completed' && j.filename === job.filename && j.file_size_mb === job.file_size_mb)
        .map(j => j.total_duration)
        .filter(duration => duration > 0);
    const seconds = durations.length > 0 ? Math.min(...durations) : secondsOf(job.time_est_str);
    const source = durations.length > 0 ? 'come è già successo' : 'secondo lo slicer';
    const end = new Date(Date.now() + seconds * 1000);
    const hasPlan = job.planned_g > 0; // Without it the slots know only their shares
    const slotWeight = f => hasPlan && isMulticolor(job) ? `, ${weightText(f.planned_g)}` : '';
    const needs = [
        seconds > 0 ? `Durata: circa ${hoursText(seconds)}, ${source}. Se parte adesso finisce ${nearTimeText(end)}.` : '',
        hasPlan ? `Filamento: ${weightText(job.planned_g)}, ${euroText(costOf(job.planned_g))}.` : '',
        ...job.filaments.map(f => `Slot ${f.index + 1}: ${filamentText(filamentKey(f))}${slotWeight(f)}`)
    ].filter(Boolean);
    const warnings = (hasPlan ? filamentShares(job, 'planned_g') : []).flatMap(([filament, grams]) => {
        const spool = spools.find(other => other.filament === filament);
        if (!spool || gramsLeft(spool) >= grams) return [];
        return `Attenzione: sulla bobina di ${filamentText(filament)} restano ${aboutGrams(gramsLeft(spool))}, ne servono ${aboutGrams(grams)}.`;
    });

    return [
        `Avviare subito la stampa di "${job.project_name}"?`,
        needs.join('\n'),
        warnings.join('\n'),
        'Controlla prima che il piatto sia libero e che sia caricato il filamento giusto.'
    ].filter(Boolean).join('\n\n');
}

function reprintCurrentJob() {
    const job = findJob(selectedKey);
    if (!job) return;

    const issue = printerIssue();
    if (issue) {
        showNotice('action', `${issue}: ristampa non avviata.`, 'error');
    } else if (confirm(reprintQuestion(job))) {
        sendToHost('reprint', { filename: job.filename });
    }
}

function downloadCurrentGcode() {
    const job = findJob(selectedKey);
    if (job) sendToHost('download_gcode', { filename: job.filename });
}

// The jobs that the filters keep. The console asks where to save the file, a report leaves it to the browser
function exportCsv() {
    if (shownJobs.length === 0) showNotice('action', 'Nessun lavoro da esportare.', 'error');
    else if (report) downloadCsv();
    else sendToHost('export_csv', { jobKeys: shownJobs.map(j => j.key) });
}

// The same table as JobsCsv.cs, but without the personal notes: a report is made to be shared
function downloadCsv() {
    const columns = {
        ID: j => `#${j.job_id}`, // With the "#" a spreadsheet does not read 0000E1 as a number
        Progetto: j => j.project_name,
        NomeFile: j => j.filename,
        Stato: j => j.status,
        DataAvvio: j => j.start_time,
        DataFine: j => j.end_time,
        NozzleMm: j => j.nozzle_diameter,
        LayerMm: j => j.layer_height,
        ProfiloProcesso: j => j.print_profile,
        ProfiloStampante: j => j.printer_profile,
        InfillPct: j => j.infill_density,
        TramaInfill: j => j.infill_pattern,
        Pareti: j => j.wall_loops,
        Supporti: j => j.support_label,
        Stiratura: j => j.ironing_type,
        DurataSecondi: j => usageKnown(j) ? +j.print_duration.toFixed(2) : '',
        DurataFormattata: j => usageKnown(j) ? j.print_duration_str : '',
        StimaSlicer: j => j.time_est_str,
        FilamentoGrammi: j => usageKnown(j) ? j.filament_g : '',
        FilamentoMetri: j => usageKnown(j) ? j.filament_m : '',
        CostoEUR: j => usageKnown(j) ? costOf(j.filament_g).toFixed(2) : '',
        TipoFilamento: j => j.filament_type,
        ProfiloFilamento: j => j.filament_name,
        TempNozzle: j => j.nozzle_temp,
        TempPiatto: j => j.bed_temp,
        VelocitaPareteMmS: j => j.outer_wall_speed,
        VelocitaTravelMmS: j => j.travel_speed
    };

    // A spreadsheet expects the separators of the language of the PC
    const decimalSeparator = (0.5).toLocaleString().charAt(1);
    const separator = decimalSeparator === ',' ? ';' : ',';
    const formatField = value => {
        let text = String(value).replace(/^(\d+)\.(\d+%?)$/, `$1${decimalSeparator}$2`);
        if (/^[=+\-@]/.test(text)) text = `\t${text}`; // It would be run as a formula. The tab is not shown
        const needsQuotes = text.includes(separator) || /["\t\r\n]/.test(text);
        return needsQuotes ? `"${text.replaceAll('"', '""')}"` : text;
    };
    const rows = shownJobs.map(j => Object.values(columns).map(valueOf => valueOf(j)));
    const lines = [Object.keys(columns), ...rows].map(row => row.map(formatField).join(separator) + '\r\n');

    const link = document.createElement('a');
    link.href = URL.createObjectURL(new Blob(['\ufeff', ...lines], { type: 'text/csv' }));
    const now = new Date().toLocaleString('sv'); // As in "2026-12-22 17:32:05"
    link.download = `registro_stampe_${now.slice(0, 16).replace(/[-:]/g, '').replace(' ', '_')}.csv`;
    link.click();
    setTimeout(() => URL.revokeObjectURL(link.href), 1000);
}
