// START: MESSAGES, MOUSE, KEYBOARD AND REPORT

window.chrome?.webview?.addEventListener('message', event => HOST_MESSAGES[event.data.type]?.(event.data));

const activate = ({ dataset }) => dataset.job ? openInspector(dataset.job) : pickRow(dataset.pick, dataset.key);

let pressedElement = null;
document.addEventListener('mousedown', event => {
    pressedElement = event.target;
});

document.addEventListener('click', event => {
    // A text selection that starts in the dialog and ends on the backdrop does not close it
    const isBackdrop = event.target.classList.contains('overlay') && event.target === pressedElement;
    if (isBackdrop) closeOverlay();

    const item = event.target.closest('[data-job], [data-pick]');
    if (item) activate(item);
});

const NEIGHBOUR_BUTTONS = { ArrowLeft: 'btnPreviousJob', ArrowRight: 'btnNextJob' };

document.addEventListener('keydown', event => {
    if (event.key === 'Escape') {
        closeOverlay();
    } else if (event.key === 'Enter' && event.target.matches('[data-job], [data-pick]')) {
        activate(event.target);
    } else if (NEIGHBOUR_BUTTONS[event.key] && openOverlayId === 'inspectorDrawer' &&
        !(event.ctrlKey || event.altKey || event.shiftKey || event.metaKey) && !event.target.matches('input, textarea, select')) {
        event.preventDefault();
        byId(NEIGHBOUR_BUTTONS[event.key]).click(); // Nothing happens when it is disabled
    } else if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === 'f' && !openOverlayId) {
        event.preventDefault();
        byId('searchInput').focus();
        byId('searchInput').select();
    } else if (event.key === 'F5' && !report) {
        event.preventDefault();
        triggerSync();
    } else if (event.key === 'F1' && !report) {
        event.preventDefault();
        sendToHost('open_guide');
    }
});

// A printed page tells how old its numbers are
window.addEventListener('beforeprint', () => {
    byId('printDate').textContent = formatItalianDate(report?.createdAt ?? Date.now() / 1000);
});

showThemeButton();

if (report) {
    document.documentElement.classList.add('report');
    byId('connPill').className = 'conn-pill ready';
    byId('connPill').title = `Dati letti dalla stampante ${report.printerIp}:${report.printerPort}`;
    const createdAt = new Date(report.createdAt * 1000).toLocaleString('it-IT').slice(0, -3); // Without the seconds
    byId('connText').textContent = `Report del ${createdAt}`;
    applySettings(report);
    showJobs(report);
}
