// MAINTENANCE

const hoursSince = (time, jobs) => jobs.reduce((sum, j) => sum + j.print_duration * shareSince(j, time), 0) / 3600;

function printedHoursSince(time) {
    const live = activeLiveStatus?.is_printing ? activeLiveStatus.print_duration_sec * liveShareSince(time) : 0;
    return hoursSince(time, pastJobs()) + live / 3600;
}

function openMaintenance() {
    renderTasks();
    showOverlay('maintenanceModal');
}

// Only when the tasks themselves change: a field would lose the focus and what is being written
function renderTasks() {
    byId('btnAddTask').hidden = Boolean(maintenanceError);
    byId('maintenanceList').innerHTML =
        listRows(maintenanceError, maintenance.map(taskRow), 'Nessuna voce: aggiungi quello che vuoi ricordare.');
    refreshMaintenance();
}

function taskRow(task, index) {
    const field = (name, attributes) => fieldHtml('maintenance', index, name, attributes);
    return `
        <div class="task-row" data-task>
            <div class="task-line">
                ${field('name', 'type="text" maxlength="100" aria-label="Cosa fare" autocomplete="off" spellcheck="false"')}
                <button type="button" class="btn" onclick="finishTask(${index})" title="Il conteggio delle ore riparte da adesso">Fatta oggi</button>
                <button type="button" class="drawer-close" onclick="deleteTask(${index})" aria-label="Elimina la voce" title="Elimina la voce">&times;</button>
            </div>
            <div class="ranking-bar"><div></div></div>
            <div class="task-line">
                <label><span class="task-state"></span>${field('every_hours', 'type="number" min="10" step="10" aria-label="Ore di stampa tra una volta e l&#39;altra"')}h</label>
                <label>Ultima volta${field('done_at', `type="date" min="${FIRST_DAY}" max="${today()}"`)}</label>
            </div>
        </div>`;
}

// The button of the page tells what is due. In the window only the hours change, not the fields
function refreshMaintenance() {
    const states = maintenance.map(task => {
        const hours = printedHoursSince(task.done_at) + task.deleted_hours;
        return { ...task, hours, left: task.every_hours - hours, isRecorded: task.done_at > 0 };
    });
    const recorded = states.filter(({ isRecorded }) => isRecorded).sort((a, b) => a.left - b.left);
    const due = recorded.filter(({ left }) => left <= 0);

    const button = byId('btnMaintenance');
    button.classList.toggle('btn-amber', due.length > 0);
    button.textContent = due.length > 0 ? `Manutenzione (${due.length})` : 'Manutenzione';
    if (due.length > 0) button.title = `Da fare: ${due.map(({ name }) => name).join(', ')}`;
    else if (recorded.length > 0) button.title = `La prossima: ${recorded[0].name}, tra ${Math.ceil(recorded[0].left)} h di stampa`;
    else button.title = 'Cosa fare ogni tante ore di stampa';

    byId('maintenanceList').querySelectorAll('[data-task]').forEach((row, index) => {
        const { hours, left, every_hours: everyHours, isRecorded } = states[index];
        row.classList.toggle('due', isRecorded && left <= 0);
        row.querySelector('.task-state').textContent = isRecorded
            ? `${Math.floor(hours)} h di stampa su`
            : `Mai registrata (${Math.floor(hours)} h nello storico), ogni`;
        row.querySelector('.ranking-bar div').style.width = `${isRecorded ? Math.min(100, hours / everyHours * 100) : 0}%`;
    });
}

function saveTasks() {
    sendToHost('maintenance_changed', { tasks: maintenance });
    refreshMaintenance();
}

// The hours start again from there
function recordTask(task, time) {
    task.done_at = time;
    task.deleted_hours = 0;
}

function finishTask(index) {
    recordTask(maintenance[index], Math.floor(Date.now() / 1000));
    fieldOf('maintenance', 'done_at', index).value = today();
    saveTasks();
}

function addTask() {
    maintenance.push({ name: 'Nuova voce', every_hours: 100, done_at: 0, deleted_hours: 0 });
    renderTasks();
    saveTasks();
    selectField('maintenance', 'name', maintenance.length - 1);
}

function deleteTask(index) {
    if (!confirm(`Eliminare la voce "${maintenance[index].name}"?`)) return;
    maintenance.splice(index, 1);
    renderTasks();
    saveTasks();
    byId('btnAddTask').focus(); // The pressed button is gone
}
