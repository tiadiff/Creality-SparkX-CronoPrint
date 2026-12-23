// WHAT THE FILAMENT COSTS. The same rule is in AppSettings.cs

// Every filament can have a price of its own, by its name without the color. The others follow the standard one
const priceOf = name => filamentPrices.get(name) ?? costPerKg;

// A print with more filaments costs in proportion to what it takes of each one
function pricePerKg(j) {
    const total = j.filaments.reduce((sum, f) => sum + f.pct, 0);
    if (!(total > 0)) return costPerKg;
    return j.filaments.reduce((sum, f) => sum + f.pct * priceOf(filamentName(f)), 0) / total;
}

const costOf = (j, grams = j.filament_g) => grams * pricePerKg(j) / 1000;
const priceText = price => `${fixed(price, 2)} €/kg`;

function priceSummary() {
    const count = filamentPrices.size;
    if (count === 0) return `${priceText(costPerKg)} per ogni filamento`;
    return `${priceText(costPerKg)}, ${count === 1 ? '1 filamento ha un prezzo suo' : `${count} filamenti hanno un prezzo loro`}`;
}

function priceRange() {
    const prices = [costPerKg, ...filamentPrices.values()];
    const [lowest, highest] = [Math.min(...prices), Math.max(...prices)];
    return lowest === highest ? `a ${priceText(lowest)}` : `da ${fixed(lowest, 2)} a ${priceText(highest)}`;
}

// What the prints have used of every filament, the most used first. The ones with a price of their own stay in any case
function pricedFilaments() {
    const filaments = new Map([...filamentPrices.keys()].map(name => [name, { grams: 0, colors: new Set() }]));
    for (const j of allJobs) {
        for (const f of j.filaments) {
            const name = filamentName(f);
            if (!filaments.has(name)) filaments.set(name, { grams: 0, colors: new Set() });
            const filament = filaments.get(name);
            filament.grams += f.used_g;
            filament.colors.add(safeColor(f.color_hex).toUpperCase());
        }
    }
    return [...filaments].sort(([, a], [, b]) => b.grams - a.grams);
}

const MAX_PRICE_COLORS = 6;

function priceRow([name, { grams, colors }], index) {
    const dots = [...colors].slice(0, MAX_PRICE_COLORS).map(color => `<span class="dot" style="background:${color};"></span>`);
    const price = filamentPrices.get(name);
    return `
        <div class="price-row">
            <label class="price-name" for="price${index}">${escapeHtml(name)}<small><span class="dots">${dots.join('')}</span> ${weightText(grams)} usati</small></label>
            <span class="price-input">
                <input type="number" class="field" id="price${index}" data-filament="${escapeHtml(name)}" value="${price?.toFixed(2) ?? ''}"
                    step="0.5" min="0.5" onchange="changeFilamentPrice(this)">€/kg
            </span>
        </div>`;
}

// From the settings it goes back to them, with what the user was writing there
function openPrices() {
    byId('pricesHint').textContent = 'Chi non ha un prezzo suo segue quello standard. I prezzi valgono per tutte le stampe, anche quelle già fatte.'
        + (report ? ' In questo report cambiano solo ciò che vedi.' : '');
    byId('costPerKgInput').value = costPerKg.toFixed(2);
    byId('priceList').innerHTML = pricedFilaments().map(priceRow).join('');
    showStandardPrice();
    showOverlay('pricesModal', { isOver: openOverlayId === 'settingsModal' });
}

// The empty fields tell the price that they follow
function showStandardPrice() {
    byId('priceList').querySelectorAll('input').forEach(input => { input.placeholder = fixed(costPerKg, 2); });
}

const parsePrice = text => Math.round(parseFloat(text) * 100) / 100;

// What is not a price stays out: the field goes back to the one in use
function changeStandardPrice(input) {
    const price = parsePrice(input.value);
    if (price > 0) costPerKg = price;
    input.value = costPerKg.toFixed(2);
    showStandardPrice();
    if (price > 0) savePrices();
}

function changeFilamentPrice(input) {
    const { filament } = input.dataset;
    const price = parsePrice(input.value);
    const isEmptied = !input.value && !input.validity.badInput;
    if (price > 0) filamentPrices.set(filament, price);
    else if (isEmptied) filamentPrices.delete(filament);
    input.value = filamentPrices.get(filament)?.toFixed(2) ?? '';
    if (price > 0 || isEmptied) savePrices();
}

function savePrices() {
    renderAll();
    sendToHost('prices_changed', { costPerKg, filamentPrices: Object.fromEntries(filamentPrices) });
}
