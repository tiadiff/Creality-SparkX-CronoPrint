// OVERLAYS: DRAWER, CAMERA, SETTINGS, MAINTENANCE AND SPOOLS

let openOverlayId = null;
let overlayBehind = null; // The window to go back to, that stays as the user left it
let focusBeforeOverlay = null;

function showOverlay(id, { isOver = false } = {}) {
    const behind = isOver ? openOverlayId : null;
    hideOverlay();
    overlayBehind = behind;
    openOverlayId = id;
    if (!behind) focusBeforeOverlay = document.activeElement;
    holdNotices(true);
    document.querySelector('.console-root').inert = true;
    const root = document.documentElement;
    root.classList.toggle('has-scrollbar', window.innerWidth > root.clientWidth);
    root.classList.add('overlay-open');

    const overlay = byId(id);
    overlay.hidden = false;
    overlay.querySelector('input, [tabindex]').focus();
}

function hideOverlay() {
    if (!openOverlayId) return;
    if (openOverlayId === 'cameraModal') setFrameUrl('cameraModalFrame', 'about:blank');

    document.activeElement.blur(); // What was being written in a field counts
    byId(openOverlayId).hidden = true;
    openOverlayId = null;
    holdNotices(false);
    document.documentElement.classList.remove('overlay-open');
    document.querySelector('.console-root').inert = false;
}

function closeOverlay() {
    if (!openOverlayId) return;
    const isInspector = openOverlayId === 'inspectorDrawer';
    const behind = overlayBehind;
    hideOverlay();
    if (behind) {
        const origin = focusBeforeOverlay;
        showOverlay(behind);
        focusBeforeOverlay = origin;
    } else if (isInspector) returnFromInspector();
    else focusBeforeOverlay.focus({ preventScroll: true });
}

const CAMERA_RETRY_MS = 30000;
const cameraUrl = () => `http://${printerIp}:8000/`;
const frameUrls = {};
const cameraRetries = {};

function setFrameUrl(id, url) {
    if ((frameUrls[id] ?? 'about:blank') === url) return;
    frameUrls[id] = url;
    showCameraState(id, true);
    loadFrame(id);
}

// "replace" adds nothing to the history: the back button of the mouse would otherwise empty the camera
const loadFrame = id => byId(id).contentWindow.location.replace(frameUrls[id]);

// A camera that does not answer is tried again, for as long as its frame is in use
function showCameraState(id, isReachable) {
    byId(id).parentElement.classList.toggle('camera-unreachable', !isReachable);
    clearTimeout(cameraRetries[id]);
    if (!isReachable) cameraRetries[id] = setTimeout(loadFrame, CAMERA_RETRY_MS, id);
}

function openCameraFullscreen() {
    setFrameUrl('cameraModalFrame', cameraUrl());
    showOverlay('cameraModal');
}
