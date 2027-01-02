# CronoPrint privacy policy · Informativa sulla privacy

[English](#english) · [Italiano](#italiano)

## English

**CronoPrint 1.6.0 for Windows** (`tiadiff.CronoPrint`) · Published by tiadiff · 2 January 2027

CronoPrint keeps your print records on your PC by default. It needs no CronoPrint account and does not send your print history, notes, printer address or camera feed to the developer. The app has no advertising or usage analytics service.

### What the console reads and why

- **Printer and network.** The console contacts Moonraker at the configured address and port. If the printer does not respond, it can check a previously saved address and ask other devices on the relevant networks whether they run Moonraker. Those devices can see your PC’s network address. Printer and camera connections use unencrypted HTTP. Use a trusted network and check the selected printer.
- **Prints.** The console reads live status, temperatures, job IDs, project and file names, times, outcomes, material use and slicer settings to show progress, costs and statistics. It reads parts of G-code files for settings and thumbnails. A waste analysis or download can read the whole file. When you confirm a reprint, the console sends the selected filename and a start request to the printer.
- **Camera.** During a print, the console displays the printer’s live camera page in WebView2. It uses the page’s loading or error status to retry the connection. CronoPrint does not record video or save camera frames in history or backups. Saved thumbnails come from G-code, not the camera.

### What stays on the PC

The console saves the printer address and port, preferences, print history and thumbnails, material analyses, prices, spool balances, maintenance tasks and personal notes. This lets you review past jobs and track supplies and maintenance even after the printer removes a job. Windows notifications can show project names and print details. You can turn them off under **Impostazioni → Avvisi di Windows**.

The default data folder is `%APPDATA%\SparkXPrintConsole`. You can choose another with `SPARKX_CONSOLE_DATA`. Records remain until changed or removed. The console keeps the **10 most recent daily ZIP backups**. Copies you save yourself and the copy made before a restore are separate and do not expire automatically. CronoPrint does not encrypt its JSON files or ZIP backups. Protect access to them. A shared or synced folder can make them available to other people or services.

### Exports and deletion

- **Review files before sharing.** CSV exports include a notes column, and a printed view or PDF can show notes. You choose where to save exports, G-code downloads and manual backups. The optional HTML report tool in the source repository remembers the printer address beside the script. The report includes printer address, port, prices and job data, but omits personal notes.
- **Remove individual records.** Clear a note to delete it. You can delete archived jobs with their notes, individually or with **Elimina l’archivio**. This does not change the printer or erase existing backups. Jobs still on the printer can return on the next sync.
- **Remove local data.** Open **Impostazioni → Dati della console → Apri la cartella**, then close CronoPrint and remove its data and backups from that folder. WebView2 may keep browser data in `%TEMP%\SparkXPrintConsole_UserData`. Remove that profile separately if needed, along with any exports, downloads, other backups, report files, cached printer address and old data left beside earlier versions of the app.

For privacy questions, contact tiadiff through [CronoPrint issues](https://github.com/tiadiff/Creality-SparkX-CronoPrint/issues). Issues are public. Please do not post private data, screenshots or backups.

---

## Italiano

**CronoPrint 1.6.0 per Windows** (`tiadiff.CronoPrint`) · Pubblicato da tiadiff · 2 gennaio 2027

Per impostazione predefinita, CronoPrint conserva i dati delle stampe sul tuo PC. Non richiede un account CronoPrint e non invia allo sviluppatore lo storico, le note, l’indirizzo della stampante o il video della telecamera. L’app non usa servizi pubblicitari né di analisi dell’utilizzo.

### Che cosa legge la console e perché

- **Stampante e rete.** La console contatta Moonraker all’indirizzo e alla porta configurati. Se la stampante non risponde, può provare un indirizzo salvato in precedenza e chiedere ad altri dispositivi delle reti interessate se eseguono Moonraker. Questi dispositivi possono vedere l’indirizzo di rete del PC. Le connessioni alla stampante e alla telecamera usano HTTP non cifrato. Usa una rete fidata e verifica quale stampante è selezionata.
- **Stampe.** La console legge stato in tempo reale, temperature, identificativi dei lavori, nomi dei progetti e dei file, tempi, esiti, consumi e impostazioni dello slicer per mostrare avanzamento, costi e statistiche. Legge parti dei file G-code per ricavare impostazioni e miniature. L’analisi degli scarti o il download possono richiedere la lettura dell’intero file. Quando confermi una ristampa, la console invia alla stampante il nome del file e il comando di avvio.
- **Telecamera.** Durante la stampa, la console mostra in diretta la pagina della telecamera della stampante tramite WebView2. Usa lo stato di caricamento o di errore della pagina per riprovare la connessione. CronoPrint non registra video né salva fotogrammi nello storico o nei backup. Le miniature salvate provengono dal G-code, non dalla telecamera.

### Che cosa resta sul PC

La console salva indirizzo e porta della stampante, preferenze, storico e miniature, analisi dei materiali, prezzi, quantità residue sulle bobine, attività di manutenzione e note personali. Questi dati ti permettono di consultare i lavori e seguire consumi e manutenzione anche quando la stampante rimuove una stampa dal proprio storico. Gli avvisi di Windows possono mostrare nomi dei progetti e dettagli delle stampe. Puoi disattivarli in **Impostazioni → Avvisi di Windows**.

La cartella predefinita è `%APPDATA%\SparkXPrintConsole`. Puoi sceglierne un’altra con `SPARKX_CONSOLE_DATA`. I dati restano finché non li modifichi o elimini. La console conserva le **10 copie ZIP giornaliere più recenti**. Le copie che salvi tu e quella creata prima di un ripristino sono separate e non scadono automaticamente. CronoPrint non cifra i file JSON né le copie ZIP. Proteggi l’accesso a questi file. Una cartella condivisa o sincronizzata può renderli accessibili ad altre persone o servizi.

### Esportazione e cancellazione

- **Controlla i file prima di condividerli.** Il CSV include la colonna delle note e la vista stampata o salvata in PDF può mostrarle. Scegli tu dove salvare esportazioni, G-code scaricati e copie manuali. Lo strumento facoltativo per il report HTML, disponibile tra i sorgenti, memorizza l’indirizzo della stampante accanto allo script. Il report include indirizzo, porta, prezzi e dati delle stampe, ma esclude le note personali.
- **Elimina singoli dati.** Svuota una nota per cancellarla. Puoi eliminare i lavori archiviati insieme alle loro note, singolarmente o con **Elimina l’archivio**. Questo non modifica i dati sulla stampante né cancella i backup esistenti. I lavori ancora presenti sulla stampante possono ricomparire alla sincronizzazione successiva.
- **Rimuovi i dati locali.** Vai in **Impostazioni → Dati della console → Apri la cartella**, poi chiudi CronoPrint ed elimina da quella cartella i dati e i backup della console. WebView2 può conservare dati di navigazione in `%TEMP%\SparkXPrintConsole_UserData`. Se necessario, elimina separatamente quel profilo, le esportazioni, i download, le altre copie, i report, l’indirizzo della stampante memorizzato dallo script ed eventuali dati rimasti accanto a vecchie versioni dell’app.

Per domande sulla privacy, contatta tiadiff tramite le [segnalazioni di CronoPrint](https://github.com/tiadiff/Creality-SparkX-CronoPrint/issues). Le segnalazioni sono pubbliche. Non allegare dati privati, schermate o backup.
