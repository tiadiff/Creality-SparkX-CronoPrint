// DATES AND PERIODS

const WEEKDAYS = ['Domenica', 'Lunedì', 'Martedì', 'Mercoledì', 'Giovedì', 'Venerdì', 'Sabato'];
const MONTHS = ['Gennaio', 'Febbraio', 'Marzo', 'Aprile', 'Maggio', 'Giugno', 'Luglio', 'Agosto', 'Settembre', 'Ottobre', 'Novembre', 'Dicembre'];

const twoDigits = number => String(number).padStart(2, '0');
const clockText = date => `${twoDigits(date.getHours())}:${twoDigits(date.getMinutes())}`;
const longDate = date => `${WEEKDAYS[date.getDay()]} ${date.getDate()} ${MONTHS[date.getMonth()]} ${date.getFullYear()}`;

// Extended Italian date, as in "Venerdì 6 Novembre 2026, 17:32"
function formatItalianDate(timestamp, fallbackStr) {
    if (!(timestamp > 0)) return hasValue(fallbackStr) ? fallbackStr : 'Data non disponibile';

    const date = new Date(timestamp * 1000);
    return `${longDate(date)}, ${clockText(date)}`;
}

// A day is a text like "2026-12-22": sorting and comparing the texts gives the order of the days
const dayText = date => `${date.getFullYear()}-${twoDigits(date.getMonth() + 1)}-${twoDigits(date.getDate())}`;
const minuteText = date => `${dayText(date)}T${clockText(date)}`;
const dateOf = day => new Date(`${day}T12:00`); // At noon daylight saving time does not change the day
const dayOf = j => j.timestamp > 0 ? dayText(new Date(j.timestamp * 1000)) : '';
const daysOf = jobs => jobs.map(dayOf).filter(Boolean).sort();
const endOf = j => Date.parse(j.end_time.replace(' ', 'T')) / 1000 || 0; // 0 when unknown, as the start
const today = () => dayText(report ? new Date(report.createdAt * 1000) : new Date());
const monthText = day => `${MONTHS[day.slice(5, 7) - 1]} ${day.slice(0, 4)}`;

function shiftDay(day, count) {
    const date = dateOf(day);
    date.setDate(date.getDate() + count);
    return dayText(date);
}

// As in "oggi alle 17:45", "domani alle 03:10" and "giovedì 24 alle 09:10"
function nearTimeText(date) {
    const names = { [today()]: 'oggi', [shiftDay(today(), 1)]: 'domani' };
    const name = names[dayText(date)] ?? `${WEEKDAYS[date.getDay()].toLowerCase()} ${date.getDate()}`;
    return `${name} alle ${clockText(date)}`;
}

// The first and the last day of "last7", "last30", "2026" and "2026-12", the values of the filter
function periodRange(period) {
    if (period.startsWith('last')) return [shiftDay(today(), 1 - period.slice(4)), today()];

    const [year, month] = period.split('-');
    if (!month) return [`${year}-01-01`, `${year}-12-31`];
    return [`${period}-01`, dayText(new Date(year, month, 0))];
}

// Start and end of a print, in milliseconds. The duration of a resumed one includes what came before the interruption:
// it is counted back from the end
function runOf(j) {
    const duration = Math.max(j.total_duration, j.print_duration, 1) * 1000;
    const start = j.resumes ? (endOf(j) || j.timestamp) * 1000 - duration : j.timestamp * 1000;
    return { start, end: start + duration };
}
