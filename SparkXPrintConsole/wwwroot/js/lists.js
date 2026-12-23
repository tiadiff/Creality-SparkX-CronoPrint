// LISTS OF THE USER: MAINTENANCE AND SPOOLS

const FIRST_DAY = '2020-01-01'; // The digits of a year come one at a time: "0202-12-22" is not a date yet

const showDay = time => time > 0 ? dayText(new Date(time * 1000)) : '';
const showMinute = time => minuteText(new Date(time * 1000));

// What a field says, null when it cannot be used
const readText = ({ value }) => value.trim() || null;
const readHours = ({ valueAsNumber: hours }) => hours > 0 ? hours : null;
const readGrams = ({ valueAsNumber: grams }) => grams >= 0 ? grams : null;

// A day without the time starts at midnight
function readTime({ value, validity }, whenEmpty) {
    if (!value && !validity.badInput) return whenEmpty;
    const isPast = value >= FIRST_DAY && value <= minuteText(new Date());
    return isPast ? Date.parse(value.includes('T') ? value : `${value}T00:00`) / 1000 : null;
}

// What the user can change in a list: how a field shows its item, how it is read and what its value does to the item
const LISTS = {
    maintenance: {
        items: () => maintenance,
        save: saveTasks,
        fields: {
            name: {
                show: task => task.name,
                read: readText,
                write: (task, name) => { task.name = name; }
            },
            every_hours: {
                show: task => String(task.every_hours),
                read: readHours,
                write: (task, hours) => { task.every_hours = hours; }
            },
            done_at: {
                show: task => showDay(task.done_at),
                read: input => readTime(input, 0), // Emptied: nobody knows when
                write: recordTask
            }
        }
    },
    spools: {
        items: () => spools,
        save: saveSpools,
        fields: {
            left: {
                show: spool => String(Math.round(gramsLeft(spool))),
                read: readGrams,
                write: weighSpool
            },
            since: {
                show: spool => showMinute(spool.since),
                read: input => readTime(input, null),
                write: (spool, time) => { spool.since = time; }
            }
        }
    }
};

let itemBefore = null; // The item of the field in use, as it was when the user entered it

function findField({ dataset }) {
    const { items, save, fields } = LISTS[dataset.list];
    return { item: items()[dataset.index], save, ...fields[dataset.field] };
}

function fieldHtml(list, index, name, attributes) {
    const { items, fields } = LISTS[list];
    return `<input class="field" data-list="${list}" data-index="${index}" data-field="${name}" value="${escapeHtml(fields[name].show(items()[index]))}"
        onfocus="enterField(this)" onchange="changeField(this)" onblur="leaveField(this)" ${attributes}>`;
}

const fieldOf = (list, name, index) =>
    document.querySelector(`[data-list="${list}"][data-field="${name}"][data-index="${index}"]`);

// The user can write over it right away
function selectField(list, name, index) {
    const input = fieldOf(list, name, index);
    input.select();
    input.closest('.task-row').scrollIntoView({ block: 'nearest' });
}

function enterField(input) {
    itemBefore = { ...findField(input).item };
}

function changeField(input) {
    const { item, save, show, read, write } = findField(input);
    const value = read(input);
    if (value === null || input.value === show(item)) return;
    write(item, value);
    save();
}

// What cannot be used stays in the field only as long as the user is there, then the item is as it was before:
// a wrong date can be a good one for a while, like "31/01" on the way to "31/12"
function leaveField(input) {
    const { item, save, show, read } = findField(input);
    if (!item) return; // Its row is being deleted

    if (read(input) === null) {
        Object.assign(item, itemBefore);
        save();
    } else if (!input.value) {
        changeField(input); // Emptied piece by piece: the browser tells nothing about the last one of a date
    }
    input.value = show(item);
}

// The rows of a list. Without its file there are none: saving would write over what could not be read
function listRows(error, rows, emptyText) {
    if (error) return `<div class="form-message error">${escapeHtml(error)} Sistema o elimina quel file, poi riapri la console.</div>`;
    return rows.join('') || `<p class="task-row hint">${emptyText}</p>`;
}

// On the button of the page that opens the list, how many of its items need the user
function showDue(buttonId, countId, count) {
    byId(buttonId).classList.toggle('btn-warning', count > 0);
    byId(countId).textContent = count;
    byId(countId).hidden = count === 0;
}

// How much of a print came after a given time. Its pauses are taken as earlier: the spool is changed during one of them
const shareAfter = (time, end, duration) => Math.min(1, Math.max(0, end - time) / Math.max(duration, 1));
const shareSince = (j, time) => shareAfter(time, runOf(j).end / 1000, j.print_duration);
const liveShareSince = time => shareAfter(time, Date.now() / 1000, activeLiveStatus.print_duration_sec);

// Without the print in progress: the live status knows more about it
function pastJobs() {
    const liveJob = getLiveJob();
    return allJobs.filter(j => j !== liveJob);
}

// The jobs that the user deletes have used the filament and the printer all the same
function keepUsage(deletedJobs) {
    for (const spool of spools) spool.grams = Math.max(0, spool.grams - gramsTaken(spool, deletedJobs));
    for (const task of maintenance) {
        if (task.done_at > 0) task.deleted_hours += hoursSince(task.done_at, deletedJobs);
    }
    if (spools.length > 0) saveSpools();
    if (maintenance.length > 0) saveTasks();
}
