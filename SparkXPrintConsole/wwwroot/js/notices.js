// NOTICES

const findNotice = source => byId('noticeStack').querySelector(`[data-source="${source}"]`);
const showNotice = (source, message, kind) => showNoticeHtml(source, message && escapeHtml(message), kind);

// The notices of what the user does in a window come over it. The others would cover its buttons: they wait until it closes
const SOURCES_IN_WINDOWS = ['action', 'note', 'maintenance', 'spools', 'settings'];

function holdNotices(isHeld) {
    for (const notice of byId('noticeStack').children) notice.hidden = isHeld;
}

// Every source has a notice of its own: the outcome of a sync does not hide the one of a download
function showNoticeHtml(source, html, kind = 'info') {
    findNotice(source)?.remove();
    if (!html) return;

    const notice = document.createElement('div');
    notice.className = `notice ${kind}`;
    notice.dataset.source = source;
    notice.hidden = Boolean(openOverlayId) && !SOURCES_IN_WINDOWS.includes(source);
    const mark = kind === 'busy' ? '<span class="live-pulse"></span>' : icon(kind === 'error' ? 'alert' : 'check');
    notice.innerHTML = `
        ${mark}
        <span class="notice-text">${html}</span>
        <button type="button" class="btn btn-icon" onclick="this.parentElement.remove()" aria-label="Chiudi">${icon('close')}</button>`;
    byId('noticeStack').append(notice);
    if (kind === 'info') removeLater(notice);
}

// Not before it has been on screen
function removeLater(notice) {
    setTimeout(() => notice.hidden && notice.isConnected ? removeLater(notice) : notice.remove(), 8000);
}

const MAX_ENDED_JOBS = 5;

// What happened while the console was closed, or without the printer. A notice that is still open takes in the new ones
function showEndedJobs(jobKeys = []) {
    if (jobKeys.length === 0) return;

    endedJobKeys = [...new Set([...jobKeys, ...(findNotice('ended') ? endedJobKeys : [])])];
    const jobs = endedJobKeys.map(findJob).filter(Boolean);
    const outcomeOf = j => j.status_label.charAt(0).toLowerCase() + j.status_label.slice(1);
    const names = jobs.slice(0, MAX_ENDED_JOBS).map(j => `${jobLink(j, j.project_name)} (${escapeHtml(outcomeOf(j))})`);
    const others = jobs.length > MAX_ENDED_JOBS ? ` e altre ${jobs.length - MAX_ENDED_JOBS}` : '';
    const count = jobs.length === 1 ? '1 stampa finita' : `${jobs.length} stampe finite`;
    showNoticeHtml('ended', `${count} dall&#39;ultima sincronizzazione: ${names.join(', ')}${others}.`, 'summary');
}
