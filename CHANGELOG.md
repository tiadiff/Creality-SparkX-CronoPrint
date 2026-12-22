# Changelog

## 2026-12-22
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

## 2026-12-21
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
