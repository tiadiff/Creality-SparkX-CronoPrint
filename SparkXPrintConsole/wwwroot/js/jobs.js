// WHAT EVERY VIEW SHOWS OF A JOB: TAGS, BADGES, PREVIEW AND VALUES

const svgPlaceholder = `<svg class="placeholder-svg" viewBox="0 0 80 80" fill="none" xmlns="http://www.w3.org/2000/svg">
  <path d="M16 66h48M20 66V16h40v50M16 32h48" stroke="#2d3340" stroke-width="2" stroke-linecap="round"/>
  <rect x="34" y="27" width="12" height="10" rx="1.5" fill="#14171f" stroke="#4b5563" stroke-width="1.5"/>
  <path d="M38 37l2 4.5h-4l2-4.5z" fill="#10b981"/>
  <path d="M40 21v6" stroke="#10b981" stroke-width="1.5" stroke-dasharray="2 2"/>
  <path d="M40 46l12 6.5-12 6.5-12-6.5L40 46z" fill="#181e28" stroke="#10b981" stroke-width="1.5"/>
  <path d="M28 52.5v7l12 6.5v-7l-12-6.5z" fill="#11141c" stroke="#374151" stroke-width="1.5"/>
  <path d="M52 52.5v7l-12 6.5v-7l12-6.5z" fill="#161b24" stroke="#374151" stroke-width="1.5"/>
  <line x1="28" y1="56" x2="40" y2="62.5" stroke="#252c38" stroke-width="1"/>
  <line x1="40" y1="62.5" x2="52" y2="56" stroke="#252c38" stroke-width="1"/>
</svg>`;

const tag = (label, html, css = '', title = '') =>
    `<span class="tag-pill ${css}" ${title ? `title="${title}"` : ''}><strong>${label}:</strong> ${html}</span>`;
const statusBadge = (css, label) => `<span class="status-badge ${css}">${escapeHtml(label)}</span>`;

const noteLine = j => noteOf(j) ? `<div class="job-note" title="${escapeHtml(noteOf(j))}">📝 ${escapeHtml(noteOf(j))}</div>` : '';
const noteMark = j => noteOf(j) ? `<span title="${escapeHtml(noteOf(j))}">📝</span>` : '';

const thumbnailHtml = (j, css = '') => j.thumbnail
    ? `<img class="${css}" src="${j.thumbnail}" alt="Anteprima">`
    : svgPlaceholder;

const filamentSummary = (j, f) => `${textOf(f.name)}: ${gramsText(j, f.used_g)} (${pctText(f.pct)})`;
const colorDot = (j, f) => `<span class="color-dot" style="background:${safeColor(f.color_hex)};" title="${filamentSummary(j, f)}"></span>`;
const colorDots = j => `<span class="color-dots-group">${j.filaments.map(f => colorDot(j, f)).join('')}</span>`;

function filamentTag(j) {
    if (isMulticolor(j)) {
        const changes = j.filament_changes > 0 ? ` (${changesText(j)})` : '';
        return `<span class="tag-pill green">${colorDots(j)}<strong>Multicolore:</strong> ${j.filaments.length} Colori${changes}</span>`;
    }
    const name = [j.filaments[0]?.name, j.filament_name, j.filament_type].find(hasValue);
    return name ? `<span class="tag-pill green">${escapeHtml(name)}</span>` : '';
}

function breakdownTag(j) {
    const bd = j.breakdown;
    if (!bd?.has_breakdown) return '';
    const summary = `Oggetto: ${gramsText(j, bd.model_g)} (${pctText(bd.model_pct)}) &bull; Supporti/Torre/Brim: ${gramsText(j, bd.waste_total_g)} (${pctText(bd.waste_total_pct)})`;
    return `<span class="tag-pill" title="${summary}">📦 <strong>Oggetto:</strong> ${pctText(bd.model_pct)} &bull; 🌲 <strong>Scarto:</strong> ${pctText(bd.waste_total_pct)}</span>`;
}

// Only what is known of the file: the G-Code of an old job may have been deleted before it could be read
function fileTags(j) {
    return [
        hasValue(j.nozzle_diameter) ? tag('Ugello', withUnit(j.nozzle_diameter, 'mm'), 'highlight') : '',
        hasValue(j.layer_height) ? tag('Layer', withUnit(j.layer_height, 'mm'), 'highlight') : ''
    ].join('');
}

function jobTags(j) {
    const tags = [
        filamentTag(j),
        fileTags(j),
        hasValue(j.infill_density) ? tag('Infill', infillText(j)) : '',
        j.supports_enabled ? tag('Supporti', textOf(j.support_label).toUpperCase(), 'green') : '',
        j.has_ironing ? '<span class="tag-pill green">STIRATURA</span>' : '',
        breakdownTag(j),
        j.resumes ? tag('Riprende', `#${escapeHtml(j.resumes)}`) : '',
        j.resumed_by ? tag('Ripresa in', `#${escapeHtml(j.resumed_by)}`) : '',
        archiveTag(j)
    ];
    return tags.join('') || '<span class="tag-pill">Dettagli del file non disponibili</span>';
}

const ARCHIVE_TITLE = 'Non è più nello storico della stampante: lo ricorda solo la console';
const archiveTag = j => j.is_archived ? `<span class="tag-pill" title="${ARCHIVE_TITLE}">🗄️ Archivio</span>` : '';
const archiveMark = j => j.is_archived ? `<span title="${ARCHIVE_TITLE}">🗄️</span>` : '';
const archivedJobs = () => allJobs.filter(j => j.is_archived);

const FAILED_STATUSES = ['error', 'klippy_shutdown', 'klippy_disconnect']; // Not stopped by the user
const badgeCss = j => FAILED_STATUSES.includes(j.status) ? 'failed' : j.status_group;

// What the views show of a job: the values of the print in progress come from the polls
function displayOf(j, isLive) {
    if (!isLive) {
        return {
            css: '',
            pulse: '',
            badge: statusBadge(badgeCss(j), j.status_label),
            duration: durationText(j),
            grams: gramsText(j),
            meters: metersText(j),
            cost: costText(j),
            date: escapeHtml(formatItalianDate(j.timestamp, j.start_time))
        };
    }

    const { css, label } = liveState();
    return {
        css: `active-print-row ${css}`,
        pulse: `<span class="live-pulse ${css}"></span>`,
        badge: statusBadge(css, label),
        duration: liveSpan('duration'),
        grams: liveSpan('grams'),
        meters: liveSpan('meters'),
        cost: liveSpan('cost'),
        date: 'ADESSO IN MACCHINA'
    };
}

// Makes an element open the drawer, unless the history does not have the job yet
const jobAttributes = j => j.key ? `data-job="${escapeHtml(j.key)}" tabindex="0"` : '';
const jobLink = (j, text = `#${j.job_id}`) => `<span class="job-link" ${jobAttributes(j)}>${escapeHtml(text)}</span>`;
