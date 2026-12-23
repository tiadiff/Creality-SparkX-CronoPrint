// FORMATTING: THESE FUNCTIONS RETURN HTML READY FOR THE PAGE

// Slicer values in Italian: the ones that are not here are shown as they are
const SUPPORT_TYPES = {
    'tree(auto)': 'Ad albero (automatici)',
    'tree(manual)': 'Ad albero (manuali)',
    'normal(auto)': 'Normali (automatici)',
    'normal(manual)': 'Normali (manuali)'
};
const IRONING_TYPES = {
    'no ironing': 'Nessuna',
    top: 'Superfici superiori',
    topmost: 'Solo l\'ultima superficie',
    solid: 'Tutte le superfici piene'
};
const BRIM_TYPES = {
    auto_brim: 'Automatico',
    no_brim: 'Nessuno',
    outer_only: 'Esterno',
    inner_only: 'Interno',
    outer_and_inner: 'Esterno e interno',
    brim_ears: 'Orecchie',
    painted: 'Dipinto'
};
const SEAM_POSITIONS = {
    random: 'Casuale',
    aligned: 'Allineata',
    aligned_back: 'Allineata sul retro',
    nearest: 'Più vicina',
    back: 'Sul retro'
};

const escapeHtml = value => String(value).replace(/[&<>"']/g, char => `&#${char.charCodeAt(0)};`);
const hasValue = value => value !== null && value !== undefined && value !== '' && value !== 'N/D';
const textOf = value => hasValue(value) ? escapeHtml(value) : 'N/D';
// The slicer and the calculations give numbers with a point: the page shows them with a comma
const decimalText = value => String(value).replace(/(\d)\.(?=\d)/g, '$1,');
const fixed = (number, digits) => (+number.toFixed(digits) || 0).toFixed(digits).replace('.', ','); // Never "-0,0"
const pctText = value => `${decimalText(value)}%`;
const withUnit = (value, unit) => hasValue(value) ? escapeHtml(decimalText(value)) + unit : 'N/D';
const labelOf = (labels, value) => textOf(labels[value] ?? value);
const UNKNOWN_COLOR = '#64748B'; // The console and the report write it too
const safeColor = color => /^#([0-9a-f]{6}|[0-9a-f]{8})$/i.test(color) ? color : UNKNOWN_COLOR;

// One rule for every view: cost = grams used x current rate. A job that was never closed has nothing recorded
const costOf = grams => grams * costPerKg / 1000.0;
const euroText = amount => `€${fixed(amount, 2)}`;
const usageKnown = j => j.usage_recorded !== false;
const fileExists = j => j.file_exists !== false;
const hasEnded = j => j.status_group !== 'in_progress';
const costText = (j, grams = j.filament_g) => usageKnown(j) ? euroText(costOf(grams)) : 'n.d.';
const gramsText = (j, grams = j.filament_g) => usageKnown(j) ? weightText(grams) : 'n.d.';
const metersText = (j, meters = j.filament_m) => usageKnown(j) ? `${fixed(meters, 2)} m` : 'n.d.';
const durationText = (j, duration = j.print_duration_str) => usageKnown(j) ? textOf(duration) : 'n.d.';

const totalsOf = jobs => ({
    jobs: jobs.length,
    seconds: jobs.reduce((sum, j) => sum + j.print_duration, 0),
    grams: jobs.reduce((sum, j) => sum + j.filament_g, 0)
});
const jobsText = count => count === 1 ? '1 lavoro' : `${decimalText(count)} lavori`;
const hoursText = seconds => `${Math.floor(seconds / 3600)}h ${Math.floor(seconds % 3600 / 60)}m`;
const sizeText = megabytes => megabytes < 1000 ? `${decimalText(+megabytes.toFixed(1))} MB` : `${fixed(megabytes / 1024, 1)} GB`;
const weightText = grams => grams < 1000 ? `${fixed(grams, 1)} g` : `${fixed(grams / 1000.0, 2)} kg`;
// A print that was stopped, or whose objects were excluded on the way, uses less than its file
const plannedText = j => usageKnown(j) && j.planned_g > j.filament_g * 1.01 ? ` di ${weightText(j.planned_g)} previsti` : '';
const usageText = ({ seconds, grams }) => [hoursText(seconds), weightText(grams), euroText(costOf(grams))].join(' &bull; ');

const isMulticolor = j => j.filaments.length > 1;
const changesText = j => j.filament_changes === 1 ? '1 cambio' : `${j.filament_changes} cambi`;

const infillText = j => hasValue(j.infill_density) && hasValue(j.infill_pattern)
    ? `${withUnit(j.infill_density, '')} (${textOf(j.infill_pattern)})`
    : withUnit(j.infill_density, '');

// The slots of a multicolor print can have different temperatures, as in "220/230"
const temperaturesText = j => hasValue(j.nozzle_temp) || hasValue(j.bed_temp)
    ? `${withUnit(j.nozzle_temp, '°')} &bull; ${withUnit(j.bed_temp, '°')}`
    : 'N/D';

const withFirstLayer = (value, firstLayer, unit) => hasValue(value) && hasValue(firstLayer)
    ? `${withUnit(value, unit)} (1° layer: ${withUnit(firstLayer, unit)})`
    : withUnit(value, unit);

function brimText(j) {
    const hasOwnWidth = hasValue(j.brim_type) && !['auto_brim', 'no_brim'].includes(j.brim_type) && hasValue(j.brim_width);
    return labelOf(BRIM_TYPES, j.brim_type) + (hasOwnWidth ? ` (${withUnit(j.brim_width, ' mm')})` : '');
}

function supportsText(j) {
    if (j.supports_enabled) return labelOf(SUPPORT_TYPES, j.support_type);
    return hasValue(j.support_label) ? 'Nessuno' : 'N/D';
}
