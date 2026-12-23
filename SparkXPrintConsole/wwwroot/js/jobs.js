// WHAT EVERY VIEW SHOWS OF A JOB: TAGS, BADGES, PREVIEW AND VALUES

const thumbnailHtml = j => j.thumbnail ? `<img src="${j.thumbnail}" alt="Anteprima">` : icon('cube');

const tag = (label, html, css = '', title = '') =>
    `<span class="tag ${css}" ${title ? `title="${title}"` : ''}>${label ? `<span class="tag-label">${label}</span>` : ''}${html}</span>`;

const BADGE_ICONS = { completed: 'check', cancelled: 'stop', failed: 'alert', paused: 'pause', preparing: 'clock' };
const statusBadge = (css, label) =>
    `<span class="badge ${css}">${BADGE_ICONS[css] ? icon(BADGE_ICONS[css]) : '<span class="live-pulse"></span>'}${escapeHtml(label)}</span>`;

const noteLine = j => noteOf(j) ? `<div class="job-note" title="${escapeHtml(noteOf(j))}">${escapeHtml(noteOf(j))}</div>` : '';
const noteMark = j => noteOf(j) ? `<span title="${escapeHtml(noteOf(j))}">${icon('note')}</span>` : '';

const filamentSummary = (j, f) => `${textOf(f.name)}: ${gramsText(j, f.used_g)} (${pctText(f.pct)})`;
const colorDot = (j, f) => `<span class="dot" style="background:${safeColor(f.color_hex)};" title="${filamentSummary(j, f)}"></span>`;
const colorDots = j => `<span class="dots">${j.filaments.map(f => colorDot(j, f)).join('')}</span>`;

// "PLA turchese" for a filament, how many they are for more of them
function filamentLabel(j) {
    if (isMulticolor(j)) return `${colorDots(j)}${j.filaments.length} filamenti`;
    const [slot] = j.filaments;
    if (slot) return `${colorDot(j, slot)}${escapeHtml(filamentText(filamentKey(slot)))}`;
    return hasValue(j.filament_type) ? escapeHtml(j.filament_type) : '';
}

function filamentTag(j) {
    const label = filamentLabel(j);
    const changes = isMulticolor(j) && j.filament_changes > 0 ? `<span class="tag-label">${changesText(j)}</span>` : '';
    return label ? tag('', label + changes) : '';
}

function breakdownTag(j) {
    const bd = j.breakdown;
    if (!bd?.has_breakdown || bd.waste_total_g <= 0) return '';
    const summary = `Oggetto: ${gramsText(j, bd.model_g)} (${pctText(bd.model_pct)}) &bull; Supporti, torre e brim: ${gramsText(j, bd.waste_total_g)} (${pctText(bd.waste_total_pct)})`;
    return tag('Scarto', pctText(bd.waste_total_pct), '', summary);
}

// Only what is known of the file: the G-Code of an old job may have been deleted before it could be read
function fileTags(j) {
    return [
        hasValue(j.nozzle_diameter) ? tag('Ugello', withUnit(j.nozzle_diameter, ' mm')) : '',
        hasValue(j.layer_height) ? tag('Layer', withUnit(j.layer_height, ' mm')) : ''
    ].join('');
}

function jobTags(j) {
    const tags = [
        filamentTag(j),
        fileTags(j),
        hasValue(j.wall_loops) ? tag('Pareti', textOf(j.wall_loops)) : '',
        hasValue(j.infill_density) ? tag('Infill', infillText(j)) : '',
        j.supports_enabled ? tag('Supporti', textOf(j.support_label), 'accent') : '',
        j.has_ironing ? tag('', 'Stiratura', 'accent') : '',
        breakdownTag(j),
        j.resumes ? tag('Riprende', `#${escapeHtml(j.resumes)}`) : '',
        j.resumed_by ? tag('Ripresa in', `#${escapeHtml(j.resumed_by)}`) : ''
    ];
    return tags.join('') || tag('', 'Dettagli del file non disponibili');
}

const ARCHIVE_TITLE = 'Non è più nello storico della stampante: lo ricorda solo la console';
const archiveMark = j => j.is_archived ? `<span title="${ARCHIVE_TITLE}">${icon('archive')}</span>` : '';
const archivedJobs = () => allJobs.filter(j => j.is_archived);

const FAILED_STATUSES = ['error', 'klippy_shutdown', 'klippy_disconnect']; // Not stopped by the user
const badgeCss = j => FAILED_STATUSES.includes(j.status) ? 'failed' : j.status_group;
const jobBadge = j => statusBadge(badgeCss(j), j.status_label);
const dateHtml = j => escapeHtml(formatItalianDate(j.timestamp, j.start_time));
const idHtml = j => j.job_id ? `<span class="job-id">#${escapeHtml(j.job_id)}</span>` : '';

// How far the print was from the estimate of the slicer
const deltaHtml = j => j.delta_str
    ? `<span class="delta ${j.delta_pct > 5 ? 'slower' : ''}" title="Rispetto alla stima dello slicer">${escapeHtml(decimalText(j.delta_str))}</span>`
    : '';

// What the windows show of a job: the values of the print in progress come from the polls
function displayOf(j, isLive) {
    if (!isLive) {
        return {
            badge: jobBadge(j),
            duration: durationText(j),
            grams: gramsText(j),
            meters: metersText(j),
            cost: costText(j),
            date: dateHtml(j)
        };
    }

    const { css, label } = liveState();
    return {
        badge: statusBadge(css, label),
        duration: liveSpan('duration'),
        grams: liveSpan('grams'),
        meters: liveSpan('meters'),
        cost: liveSpan('cost'),
        date: 'Adesso in macchina'
    };
}

// Makes an element open the drawer, unless the history does not have the job yet
const jobAttributes = j => j.key ? `data-job="${escapeHtml(j.key)}" tabindex="0"` : '';
const jobLink = (j, text = `#${j.job_id}`) => `<span class="job-link" ${jobAttributes(j)}>${escapeHtml(text)}</span>`;
