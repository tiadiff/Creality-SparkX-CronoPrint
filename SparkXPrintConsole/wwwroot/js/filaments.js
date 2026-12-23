// FILAMENTS: THEIR NAMES AND THEIR COLORS

// The slicer adds the printer or the project to the name: "PLA RED @SPARKX i7" and "PLA RED(vase.3mf)" are "PLA RED"
function filamentName(f) {
    const name = [f.name, f.type].find(hasValue) ?? 'Filamento sconosciuto';
    return name.replace(/\s*@.*$/, '').replace(/\s*\(.*\.3mf\)$/i, '') || name;
}

// As in "PETG #2563EB". Without the color when nobody knows it
function filamentKey(f) {
    const color = safeColor(f.color_hex).toUpperCase();
    return color === UNKNOWN_COLOR ? filamentName(f) : `${filamentName(f)} ${color}`;
}

const partsOfKey = key => key.match(/^(?<name>.*?) ?(?<color>#\w+)?$/).groups;

// What the print used of every filament, or what the slicer planned. Two slots can have the same one
function filamentShares(j, weight = 'used_g') {
    if (j.filaments.length === 0) return j.filament_g > 0 ? [['Filamento sconosciuto', j.filament_g]] : [];
    return [...Map.groupBy(j.filaments, filamentKey)].map(([key, slots]) =>
        [key, slots.reduce((sum, f) => sum + f[weight], 0)]);
}

// The words for the colors, up to a lightness or to a hue, and how the names of the filaments can say them already
const GREYS = [[0.16, 'nero'], [0.4, 'grigio scuro'], [0.66, 'grigio'], [0.92, 'grigio chiaro'], [1, 'bianco']];
const HUES = [
    [15, 'rosso'], [45, 'arancione'], [70, 'giallo'], [165, 'verde'], [190, 'turchese'],
    [255, 'blu'], [290, 'viola'], [345, 'rosa'], [360, 'rosso']
];
const COLOR_WORDS = {
    nero: 'ner|black',
    grigio: 'grigi|gr[ae]y|argento|silver',
    bianco: 'bianc|white',
    rosso: 'ross|red',
    arancione: 'aranc|orange',
    marrone: 'marron|brown',
    beige: 'beige',
    giallo: 'giall|yellow|oro|gold',
    verde: 'verd|green',
    turchese: 'turches|cyan',
    azzurro: 'azzurr|celeste',
    blu: 'blu',
    viola: 'viola|purple',
    rosa: 'rosa|pink'
};

function colorName(hex) {
    const [red, green, blue] = [1, 3, 5].map(start => parseInt(hex.slice(start, start + 2), 16) / 255);
    const brightest = Math.max(red, green, blue);
    const darkest = Math.min(red, green, blue);
    const lightness = (brightest + darkest) / 2;
    const chroma = brightest - darkest;
    const nameUpTo = (names, value) => names.find(([limit]) => value <= limit)[1];
    // In the dark a little color is not seen
    if (chroma < (lightness < 0.2 ? 0.15 : 0.08)) return nameUpTo(GREYS, lightness);

    let hue = (red - green) / chroma + 4;
    if (brightest === red) hue = ((green - blue) / chroma + 6) % 6;
    else if (brightest === green) hue = (blue - red) / chroma + 2;
    hue *= 60;

    const isWarm = hue > 15 && hue <= 70;
    if (isWarm && lightness > 0.6 && chroma < 0.3) return 'beige';
    if (isWarm && lightness < 0.4 && hue <= 45) return 'marrone';

    // Slate and steel are greys, with a little blue in them
    const saturation = chroma / (1 - Math.abs(2 * lightness - 1));
    if (hue > 180 && hue <= 260 && saturation < 0.3) return nameUpTo(GREYS, lightness);

    // The lighter a blue is, the more of its hues are "azzurro"
    if (hue > 190 && hue <= 210 + (lightness - 0.5) * 100) return 'azzurro';
    return nameUpTo(HUES, hue);
}

// For the user, who does not know a color by its code: "PETG blu", but not "PLA RED rosso"
function filamentText(key) {
    const { name, color } = partsOfKey(key);
    if (!color) return name;
    const word = colorName(color);
    const isSaid = new RegExp(`\\b(${COLOR_WORDS[word.split(' ')[0]]})`, 'i').test(name);
    return isSaid ? name : `${name} ${word}`;
}

function filamentHtml(key) {
    const { color } = partsOfKey(key);
    if (!color) return escapeHtml(key);
    return `<span class="dot" style="background:${color};"></span>${escapeHtml(filamentText(key))} <span class="color-code">${color}</span>`;
}
