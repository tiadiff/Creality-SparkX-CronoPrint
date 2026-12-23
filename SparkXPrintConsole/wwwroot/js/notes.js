// PERSONAL NOTES, AND THE ARCHIVE OF THE JOBS THAT THE PRINTER HAS FORGOTTEN

const noteOf = j => unsavedNotes.get(j.key) ?? notes.get(j.key) ?? '';

function onNoteInput() {
    const text = byId('noteInput').value;
    unsavedNotes.set(selectedKey, text.trim() ? text : '');
    byId('noteState').textContent = '';
    sendNotes();
}

// At every key: the console saves a note when the user stops writing, or closes the window before that.
// The ones that could not be saved are sent again
function sendNotes() {
    for (const [jobKey, text] of unsavedNotes) sendToHost('note_changed', { jobKey, text });
}

// To be called with the answer of the console. The user may have gone on writing, or opened another job
function confirmNote({ jobKey, text, error }) {
    const job = findJob(jobKey);
    const state = jobKey === selectedKey ? byId('noteState') : null;
    if (error) {
        showNotice('note', `Nota ${job ? `di «${job.project_name}» ` : ''}non salvata: ${error}`, 'error');
        if (state) state.textContent = 'Non salvata';
        if (!job) unsavedNotes.delete(jobKey);
        return;
    }

    showNotice('note'); // Removes the reason of an earlier failure
    notes.set(jobKey, text);
    if (unsavedNotes.get(jobKey) === text) unsavedNotes.delete(jobKey);
    if (state && !unsavedNotes.has(jobKey)) state.textContent = 'Salvata';
    if (!job) return;

    searchTexts.set(jobKey, searchTextOf(job));
    filterJobs();
    refreshInspector();
}

// What the settings tell about the data of the console
function updateDataRows() {
    const count = archivedJobs().length;
    byId('archiveRow').hidden = count === 0;
    byId('archiveText').textContent = `In archivio, perché non più nello storico della stampante: ${jobsText(count)}`;
    byId('priceSummary').textContent = priceSummary();
    const last = lastBackup > 0 ? `, l'ultima ${nearTimeText(new Date(lastBackup * 1000))}` : '';
    byId('backupText').textContent = `Copia di sicurezza: una al giorno${last}`;
}

function deleteCurrentJob() {
    const job = findJob(selectedKey);
    if (job) deleteArchived([job], `"${job.project_name}"`);
}

const deleteArchive = () => deleteArchived(archivedJobs(), `tutto l'archivio (${jobsText(archivedJobs().length)})`);

// Nothing can bring them back. The other jobs cannot be deleted: the next sync would
function deleteArchived(jobs, description) {
    const noteCount = jobs.filter(noteOf).length;
    const noteWarning = noteCount > 0 ? `, con ${noteCount === 1 ? 'una nota personale' : `${noteCount} note personali`}` : '';
    if (confirm(`Eliminare dalla console ${description}${noteWarning}?\n\nLa stampante non ne ha più traccia: non si potrà tornare indietro.`)) {
        sendToHost('delete_jobs', { jobKeys: jobs.map(j => j.key) });
    }
}
