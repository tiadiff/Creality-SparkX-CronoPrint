// SPOOLS

const FULL_SPOOL_G = 1000;
const LOW_SPOOL_G = 100;
const aboutGrams = grams => `circa ${Math.round(grams)} g`;

const gramsTaken = (spool, jobs) => jobs.reduce((sum, j) => {
    const share = shareSince(j, spool.since);
    return share > 0 ? sum + share * (new Map(filamentShares(j)).get(spool.filament) ?? 0) : sum;
}, 0);

// What the print in progress has taken of every filament, and what it still needs if the plan of its file is known
function liveUsage() {
    const st = activeLiveStatus;
    const slots = getLivePrint()?.filaments ?? [];
    return new Map([...Map.groupBy(slots, filamentKey)].map(([filament, sameSlots]) => {
        const sumOf = name => sameSlots.reduce((sum, f) => sum + f[name], 0);
        const used = st.filament_used_g * sumOf('pct') / 100;
        return [filament, { used, needed: st.filaments?.length > 0 ? Math.max(0, sumOf('used_g') - used) : 0 }];
    }));
}

function gramsLeft(spool, live = liveUsage()) {
    const liveGrams = live.has(spool.filament) ? live.get(spool.filament).used * liveShareSince(spool.since) : 0;
    return Math.max(0, spool.grams - gramsTaken(spool, pastJobs()) - liveGrams);
}

function spoolStates() {
    const live = liveUsage();
    return spools.map(spool => {
        const left = gramsLeft(spool, live);
        const needed = live.get(spool.filament)?.needed ?? 0;
        return { ...spool, left, needed, isShort: needed > left, isLow: needed > left || left < LOW_SPOOL_G };
    });
}

// The filaments of the prints that have no spool yet, the last used first
function filamentsWithoutSpool() {
    const jobs = [getLivePrint(), ...allJobs].filter(Boolean);
    const slots = jobs.flatMap(j => j.filaments).filter(f => hasValue(f.name) || hasValue(f.type));
    const filaments = new Set(slots.map(filamentKey));
    for (const { filament } of spools) filaments.delete(filament);
    return [...filaments];
}

function openSpools() {
    byId('spoolSelect').replaceChildren(); // Whatever it said before, it starts from the filament in use
    renderSpools();
    showOverlay('spoolsModal');
}

function renderSpools() {
    byId('spoolList').innerHTML = listRows(
        spoolsError, spools.map(spoolRow), 'Nessuna bobina. Si possono aggiungere quelle dei filamenti già usati nelle stampe dello storico.');
    renderSpoolOptions();
    refreshSpools();
}

function renderSpoolOptions() {
    const select = byId('spoolSelect');
    const selected = select.value;
    const filaments = spoolsError ? [] : filamentsWithoutSpool();
    select.replaceChildren(...filaments.map(filament =>
        new Option([filamentText(filament), partsOfKey(filament).color].filter(Boolean).join(' \u2022 '), filament)));
    if (filaments.includes(selected)) select.value = selected;
    byId('spoolAdder').hidden = filaments.length === 0;
}

function spoolRow({ filament }, index) {
    const field = (name, attributes) => fieldHtml('spools', index, name, attributes);
    return `
        <div class="task-row" data-spool>
            <div class="task-line">
                <span class="spool-name">${filamentHtml(filament)}</span>
                <button type="button" class="btn" onclick="renewSpool(${index})" title="Il conto riparte da una bobina piena">Nuova bobina</button>
                <button type="button" class="drawer-close" onclick="deleteSpool(${index})" aria-label="Togli la bobina" title="Togli la bobina">&times;</button>
            </div>
            <div class="ranking-bar"><div></div></div>
            <div class="task-line">
                <label><span class="task-state">Restano circa</span>${field('left', 'type="number" min="0" step="10"')}g</label>
                <label><span class="spool-start"></span>${field('since', `type="datetime-local" min="${FIRST_DAY}T00:00" max="${today()}T23:59"`)}</label>
            </div>
        </div>`;
}

// The button of the page tells which ones are running out. In the window the numbers follow the print in progress
function refreshSpools() {
    const states = spoolStates();
    const emptiestFirst = [...states].sort((a, b) => a.left - b.left);
    const low = emptiestFirst.filter(({ isLow }) => isLow);
    const describe = ({ filament, left }) => `${filamentText(filament)} (restano ${aboutGrams(left)})`;

    const button = byId('btnSpools');
    button.classList.toggle('btn-amber', low.length > 0);
    button.textContent = low.length > 0 ? `Bobine (${low.length})` : 'Bobine';
    if (low.length > 0) button.title = `Da controllare: ${low.map(describe).join(', ')}`;
    else if (states.length > 0) button.title = `La più vuota: ${describe(emptiestFirst[0])}`;
    else button.title = 'Quanto filamento resta sulle bobine in uso';

    byId('spoolList').querySelectorAll('[data-spool]').forEach((row, index) => {
        const { grams, left, isLow } = states[index];
        row.classList.toggle('due', isLow);
        row.querySelector('.ranking-bar div').style.width = `${left / Math.max(grams, FULL_SPOOL_G) * 100}%`;
        row.querySelector('.spool-start').textContent = `Erano ${Math.round(grams)} g il`;
        for (const input of row.querySelectorAll('input')) {
            if (input !== document.activeElement) input.value = findField(input).show(spools[index]);
        }
    });
    showShortSpools(states.filter(({ isShort }) => isShort));
}

const toldSpools = new Set(); // Windows tells them only once for every print

// The ones that may end before the print in progress
function showShortSpools(shortSpools) {
    if (activeLiveStatus?.is_connected && !activeLiveStatus.is_printing) toldSpools.clear();

    const warningText = states => states.map(({ filament, needed, left }) =>
        `${filamentText(filament)} potrebbe non bastare: ne servono ancora ${aboutGrams(needed)}, ne restano ${aboutGrams(left)}`).join('\n');
    byId('liveSpoolWarning').textContent = warningText(shortSpools);
    byId('liveSpoolWarning').hidden = shortSpools.length === 0;

    const newOnes = shortSpools.filter(({ filament }) => !toldSpools.has(filament));
    if (newOnes.length === 0) return;
    for (const { filament } of newOnes) toldSpools.add(filament);
    const names = newOnes.map(({ filament }) => filamentText(filament));
    const isLong = newOnes.length > 2; // Windows cuts a text of more than 255 characters
    sendToHost('spool_short', { text: isLong ? `Potrebbero non bastare: ${names.join(', ')}.` : warningText(newOnes) });
}

function saveSpools() {
    sendToHost('spools_changed', { spools });
    refreshSpools();
}

// From now on the prints take their filament from that weight
function weighSpool(spool, grams) {
    spool.grams = grams;
    spool.since = Math.floor(Date.now() / 1000);
}

// Not every spool is full, or weighs the same: the weight is ready to be written over
function addSpool() {
    const spool = { filament: byId('spoolSelect').value };
    weighSpool(spool, FULL_SPOOL_G);
    spools.push(spool);
    renderSpools();
    saveSpools();
    selectField('spools', 'left', spools.length - 1);
}

function renewSpool(index) {
    const spool = spools[index];
    const left = gramsLeft(spool);
    if (left >= LOW_SPOOL_G && !confirm(`Di "${filamentText(spool.filament)}" restano ${aboutGrams(left)}. Iniziare comunque una bobina nuova?`)) return;
    weighSpool(spool, FULL_SPOOL_G);
    saveSpools();
    selectField('spools', 'left', index);
}

function deleteSpool(index) {
    if (!confirm(`Togliere la bobina di "${filamentText(spools[index].filament)}"?`)) return;
    spools.splice(index, 1);
    renderSpools();
    saveSpools();
    byId('spoolsModal').querySelector('[tabindex]').focus(); // The pressed button is gone
}
