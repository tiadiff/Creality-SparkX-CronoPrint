// SETTINGS

let testedAddress = '';

function openSettings() {
    byId('cfgIp').value = printerIp;
    byId('cfgPort').value = printerPort;
    byId('cfgPoll').value = pollInterval;
    byId('cfgNotify').checked = notifyPrintEvents;
    byId('dataFolderText').innerHTML = escapeHtml(dataFolder).replaceAll('\\', '\\<wbr>'); // It wraps between two folders
    showSettingsMessage('');
    showOverlay('settingsModal');
}

function showSettingsMessage(message, kind = '') {
    const line = byId('settingsMessage');
    line.className = `form-message ${kind}`;
    line.textContent = message;
}

function rejectField(id, reason) {
    showSettingsMessage(reason, 'error');
    byId(id).focus();
}

// Returns null, after telling what to fix, when the address or the port cannot be used
function readConnectionFields() {
    const ip = byId('cfgIp').value.trim();
    if (!/^[\w.-]+$/.test(ip)) {
        rejectField('cfgIp', 'Indirizzo non valido: scrivi solo l\'IP della stampante, ad esempio 192.168.1.50.');
        return null;
    }

    const port = Number(byId('cfgPort').value);
    if (!Number.isInteger(port) || port < 1 || port > 65535) {
        rejectField('cfgPort', 'Porta non valida: scrivi un numero intero tra 1 e 65535.');
        return null;
    }
    return { ip, port };
}

function testConnection() {
    const connection = readConnectionFields();
    if (!connection) return;

    testedAddress = `${connection.ip}:${connection.port}`;
    byId('btnTestConnection').disabled = true;
    showSettingsMessage(`Prova di connessione a ${testedAddress}...`);
    sendToHost('test_connection', connection);
}

// The host stores the values and sends them back with "settings_updated"
function saveSettings() {
    const connection = readConnectionFields();
    if (!connection) return;

    const poll = Number(byId('cfgPoll').value);
    if (!Number.isInteger(poll) || poll < 1 || poll > 60) {
        rejectField('cfgPoll', 'Intervallo non valido: scrivi un numero intero di secondi tra 1 e 60.');
        return;
    }

    closeOverlay();
    sendToHost('save_settings', {
        ...connection,
        pollInterval: poll,
        notifyPrintEvents: byId('cfgNotify').checked
    });
}

// ---------- Theme ----------

const isLightTheme = () => document.documentElement.classList.contains('light');

function showThemeButton() {
    const button = byId('btnTheme');
    button.innerHTML = icon(isLightTheme() ? 'moon' : 'sun');
    button.title = isLightTheme() ? 'Passa al tema scuro' : 'Passa al tema chiaro';
    button.ariaLabel = button.title;
}

function toggleTheme() {
    document.documentElement.classList.toggle('light');
    showThemeButton();
    sendToHost('theme_changed', { theme: isLightTheme() ? 'light' : 'dark' });
}
