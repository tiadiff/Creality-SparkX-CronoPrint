# Changelog

## 2026-12-23 (v1.6.0)
### Added
- Added a price of its own for every filament (`Prezzi del filamento`, from the settings or from the total cost): the others follow the standard one. A print with more filaments costs in proportion to what it takes of each one, in the page, in the notices, in the CSV and in the report.
- Added the light theme, with a button that changes it. The window of the console follows it.
- Added the daily backup of the data (`DataBackup.cs`): a ZIP file a day in `backup`, the last ten are kept. `Salva copia` makes one anywhere; `Ripristina` checks a copy before putting it back, and keeps aside what it replaces.
- Added to the statistics the calendar of the last year: a click on a day opens its prints.
- Added a summary of the prints shown (completed, hours, filament, cost) and the totals of every month, when the order is by date.
- Added more orders, by cost and by name too, and the sorting from the headers of the table. The search finds the filaments by their color (`petg blu`).
- Added an illustrated guide in Italian (`docs/Guida_SparkX_Console.pdf`), that `F1` and a button open from the console.
- Added a demo (`Prova_Senza_Stampante.bat`, `demo/`): the console with a simulated printer, more than a year of made-up prints, one in progress and a camera. Its sixteen objects are solids built in Blender from their measures, and the weight and the time of their prints come from their volume.
- Added tests of the calculations of the page and of the report (`tests/`), that GitHub runs with the build at every push.
### Changed
- Redesigned the page: the print in progress has a card of its own with the camera, instead of a row in every view; one set of icons and one font, clearer headers, windows, notices and empty views, a drawer that starts from the main facts, a more compact PDF.
- Split the page into styles and scripts by topic, and the sources into `App`, `Printer` and `Data`. The report is still a single file.
- Renamed `deletable_Avvia_SparkX_Console.bat` to `Avvia_SparkX_Console.bat`.
- Kept the costs out of the stored history: they follow the prices.
- Let a later .NET run the console when .NET 8, that Microsoft no longer updates since November 2026, is missing.
- Rewrote `README.md` with new pictures, and moved here the notes of the earlier versions.
### Fixed
- Raised the contrast of the faintest texts to at least 4.5 in both themes.
- Wrote `1,00 kg` instead of `1000,0 g` for a weight just below one kilogram.
- Called grey or black the darkest filaments, instead of naming a color that the eye does not see in them.
- Left out of the list the waste of the prints that have none, and out of the table the pattern of an infill of 0%.

## 2026-12-23 (v1.5.0)
### Added
- Added the spools (`SpoolRack.cs`, `spools.json`): the `Bobine` window tells how much filament is left on the ones in use, by what the prints of the history and the one in progress have taken since each spool was loaded. `Nuova bobina` starts again from a full one; weight, day and time can be corrected. The button tells how many spools are running out.
- Added the warning that a spool may not be enough for the print in progress, next to the live status and as a Windows notice, and for a reprint, in its confirmation.
- Added a menu to the icon in the notification area, which opens or closes the console.
- Opened the page again by itself when its processes end unexpectedly, instead of leaving the window empty; when it happens twice within 30 seconds, the console asks first. A camera that ends the same way is tried again like one that does not answer.
- Added to the inspector the planned weight of the prints that used less filament than their file (`36,1 g di 86,0 g previsti`).
- Added the icon of the console to the tab of the report.
### Changed
- Added the color to the names of the filaments, in Italian (`PETG blu`), in rankings, spools, notices and in the confirmation of a reprint.
- Wrote `Ugello` instead of `Nozzle` in the whole interface.
- Showed in red the prints stopped by an error or by Klipper, apart from the ones that the user cancelled.
- Removed material and time from the project names of more materials (PLA-CF, PA, PC, PVA and others), also for the archived jobs.
- Raised the contrast of the faintest texts.
- Added v1.5.0 release notes to `README.md` and prepared GitHub release `v1.5.0`.
### Fixed
- Read the history again after 3, 12 and 45 seconds when the printer has not updated it yet: the start or the end of a print could stay unseen until the next sync.
- Stopped showing a print that has just ended as interrupted, with no filament, until the printer closes its record.
- Told the end of the prints that a power cut interrupted: the printer never records their usage, and the notice waited for it forever.
- Read the history when the PC wakes up: a print could start and end while it was asleep.
- Counted only the filament really extruded by the prints completed without some of their objects, instead of the whole plan, and left them out of the comparison with the slicer estimate. The printer does not record which objects were excluded: filament and time have both to be below 90% of the plan.
- Counted in the hours of the maintenance also the jobs that the user deletes from the history: the printer worked all the same.
- Used the grams per meter of an older history only when a filament can have them (from 2.0 to 3.5): the length can leave out the purge of the colors.
- Kept the messages of the page from covering the buttons of its windows: those that do not come from the open window wait until it closes.
- Printed the page and its PDF with white margins instead of a black frame.
- Accepted the day of a maintenance task emptied from the keyboard.
- Left out the color code of the filaments whose color is unknown: the grey of the placeholder looked like a real one.
- Kept the folder of the sources, with the name of the Windows user, out of the program of the release.

## 2026-12-22 (v1.4.0)
### Added
- Added the maintenance plan (`MaintenancePlan.cs`): the `Manutenzione` button tells how many tasks are due, by the hours of print that the history counts since the last time; the tasks can be added, changed, deleted and marked as done. The intervals of the first plan are only a starting point, not figures of the manufacturer.
- Added the archive: the jobs that the printer removes from its history stay in the console, marked with 🗄️, found by searching `archivio` and counted in statistics and maintenance; they can be deleted one by one or all together.
- Added to the confirmation of a reprint how long it takes, when it would end, the filament it needs with its cost, and what goes in every slot.
- Added to the settings the folder of the data of the console, with a button that opens it.
- Added the environment variable `SPARKX_CONSOLE_DATA`, which chooses another data folder for console and report, for example for a second printer.
- Added to the printed page and its PDF the date of the data.
- Added to `generate_printer_report.py` what the console remembers: the archived jobs, the details of the files deleted from the printer, the analyses, and the address, port and rate of its settings. Added its `--port` option.
### Changed
- Moved settings, history and feature breakdowns to `%APPDATA%\SparkXPrintConsole` (`UserData.cs`), where the personal notes already were: a new version, unzipped anywhere, goes on with them. The first start copies the files that the earlier versions kept next to the program, and leaves the originals there.
- Allowed one open console for each data folder: when the open one is another copy of the program, a message tells where it is.
- Wrote every decimal with the comma, and the totals of 1 kg or more in kilograms; the search finds both `0,4` and `0.4`.
- Stopped publishing `printer_history.html` and `feature_breakdown_cache.json`, now ignored by Git, and took the screenshots of `README.md` again with made-up prints.
- Added v1.4.0 release notes to `README.md` and prepared GitHub release `v1.4.0`.
### Fixed
- Kept the history when its file cannot be read, instead of starting again from the jobs still on the printer: a damaged file is set aside with the date in its name (`history_cache_danneggiato_<date>.json`), and one in use by another program is left as it is and tried again at every sync.
- Kept the feature breakdowns already calculated when their file cannot be read: the next analysis replaced them all.
- Stopped replacing the settings that cannot be read with the initial ones.
- Tried again to write a file in use by another program, and reported the saves that fail in the end (`SafeFile.cs`).
- Told apart the jobs with the same ID: the printer counts from the start again when its history is reset.
- Kept the link between a resumed print and the one it comes from when only one of them is still on the printer.
- Removed the minus sign from the differences that round to zero (`-0,0%`).
- Made `generate_printer_report.py` report the damaged files of the console and go on without them.

## 2026-12-22 (v1.3.0)
### Added
- Added the `Statistiche` view: hours, filament, cost or jobs by day, week or month, outcomes and reasons of the interruptions, printed object against waste, rankings of filaments and projects that open their jobs.
- Added the period filter, and a bar with the count and the totals of the jobs that the filters keep.
- Added the analysis of all the missing G-code breakdowns, one file at a time; it stops when asked, when a print starts or when the printer does not answer.
- Added the expected end and the time left of the print in progress.
- Added Windows notices when a print ends, is interrupted or stays paused for more than a minute, and the progress in the window title, on the taskbar and in the notification area (`DesktopStatus.cs`); the notices can be turned off in the settings.
- Added the automatic sync when a print starts or ends and when the printer is back online.
- Added personal notes about the prints (`JobNotes.cs`): saved while they are written, even if the window is closed right after the last key, shown in the list, found by the search and exported to CSV, but left out of the report. They stay in `%APPDATA%\SparkXPrintConsole`, where every version of the console finds them.
- Added to the inspector the other prints of the same project, with the settings that differ, and the previous and next job, also with the arrow keys.
- Added a summary of the prints that ended while the console was closed or the printer was unreachable.
- Added the `ReleaseZip` target to `SparkXPrintConsole.csproj`, which makes the package of a release without the settings and the history of the PC that builds it.
- Added the application icon (`app.ico`), and screenshots of the statistics and of the inspector to `README.md` (`docs/statistics.png`, `docs/inspector.png`).
### Changed
- Kept the details read from every G-code in `history_cache.json`: a sync reads only the files it does not know, and the jobs whose file was deleted from the printer stay complete.
- Read the first 128 KB and the last 160 KB of each file, eight files at a time.
- Made `generate_printer_report.py` fill the page of the console (`SparkXPrintConsole/wwwroot/index.html`) instead of a copy of its own, and use the breakdowns calculated by the console.
- Exported to CSV only the jobs shown, in the same order and with the separators of the PC language.
- Showed `N/D` for what a G-code does not tell, instead of typical values.
- Showed the messages of the console inside the page instead of in dialog boxes, remembered the last view and fitted the window to the screen.
- Allowed only one open console: another launch brings it to the front.
- Disabled reprint and download when the file is no longer on the printer.
- Compiled the sources at every start of `deletable_Avvia_SparkX_Console.bat`, which opens the last compiled version when it cannot.
- Added v1.3.0 release notes to `README.md` and prepared GitHub release `v1.3.0`.
### Fixed
- Removed a duplicated block in `SparkXPrintConsole/wwwroot/index.html` whose syntax error kept the whole console page from starting.
- Read the complete print history page by page instead of the first 100 (console) or 200 (`generate_printer_report.py`) records.
- Computed every cost as grams used x current rate, in all views, sorting, totals and CSV exports; the slicer cost is shown separately in the inspector.
- Charged interrupted prints only for the filament really extruded, also in the per-slot shares, which could exceed 100%; jobs that were never closed show `n.d.` for duration and usage.
- Counted once the time and the filament of the prints resumed after an interruption: the record of the resumed print already includes what came before.
- Ignored the negative usage logged by prints stopped before the first extrusion.
- Took filament name, type and temperatures from the slots really used instead of always the first one.
- Counted arcs (`G2`/`G3`) and retractions in the feature breakdown and recalculated the entries of `feature_breakdown_cache.json`.
- Followed absolute extrusion (`M82`, `G92`) in the feature breakdown, and recognized the prime tower of Cura.
- Matched breakdown results by job ID instead of file name, refused the analysis of a file replaced after the print, and reported failed analyses instead of leaving the button waiting.
- Included days in slicer time estimates and in file name cleanup (e.g. `1d5h40m57s`).
- Marked as interrupted the jobs left `in_progress` by a power cut, grouped the other interrupted states under the same tab and used the same status and support labels in console and report.
- Made the console search the local network when the printer changes address (`PrinterDiscovery.cs`), and report failed syncs instead of failing silently.
- Loaded, validated and applied all the console settings, including port and polling interval, and kept the live rows and the camera in step with the printer.
- Gave every request to the printer a time limit of its own: large downloads were cut, and the polls of a slow printer piled up.
- Wrote settings, caches and downloads to a temporary file first, so that an interruption cannot leave half of them (`SafeFile.cs`).
- Escaped quotes and separators in the CSV exports, and the texts that a spreadsheet would run as formulas.
- Opened the inspector from its top instead of where the previous job was left, and gave a paused print its own colors.
- Tried again every 30 seconds a camera that does not answer, with a message instead of the error page of the browser; the enlarged camera now opens and closes from the keyboard too.
- Made table, inspector and dialogs usable from the keyboard and in narrow windows; the focus stays where it is when the page is updated, and the page no longer scrolls behind the inspector.
- Widened the rate field, which cut off its last digits in console and report.
- Made `generate_printer_report.py` tell when Moonraker does not answer at the given address instead of stopping with a traceback.
- Left the WPF control of WebView2, which the console does not use, out of the build: it caused a warning.
- Escaped the `&` characters, replaced the `•` character that made `cmd` misread the file, removed the fixed IP and fixed the build error check in `deletable_Avvia_SparkX_Console.bat`; corrected its name in `README.md`.
- Regenerated `printer_history.html` with the corrected data (207 jobs).

## 2026-12-21 (v1.2.1)
### Changed
- Added v1.2.1 release notes to `README.md` and prepared GitHub release `v1.2.1`.

## 2026-12-20
### Added
- Added dynamic Moonraker printer IP auto-discovery with local cache (`printer_ip.cache`) in `generate_printer_report.py` and updated `Genera_Report_Stampe.bat`.
### Fixed
- Escaped `&` character in `Genera_Report_Stampe.bat` header output.
- Updated `discover_printer_ip` in `generate_printer_report.py` to also scan the printer's known subnet (`192.168.78.0/24`) with lower concurrency and longer timeout.
- Added compact `@media print` PDF layout in `generate_printer_report.py`, fixed responsive thumbnail overlap, removed lazy-loading on inline base64 thumbnails, replaced hardcoded header IP with discovered IP, and localized `in_progress` status label.
- Switched print row metrics/status columns to `max-content` in `generate_printer_report.py` and `printer_history.html` to prevent date/duration text overlap.

## 2026-11-10 (v1.2.0)
### Added
- Added Multi-Filament and Multi-Color spool accounting: itemized usage per color in grams, percentage, and length, with individual filament cards and multi-color segmented progress bars.
- Added Finished Model vs. Waste Feature Breakdown: streaming relative extrusion analysis classifying Outer/Inner walls, Infill, Top surface, Prime/Wipe towers, Supports, and Brims.
- Added accurate cost and weight separation between actual physical parts and auxiliary print waste.
- Added persistent breakdown caching in `feature_breakdown_cache.json` with on-demand computation engine.
- Enhanced Slide-Over Inspector drawer, Horizontal Feed, and Plate Gallery with multi-color swatches and breakdown badges.
- Updated standalone Python Moonraker history extractor (`generate_printer_report.py`) and offline HTML snapshot (`printer_history.html`).
