# Creality SparkX CronoPrint: Telemetry Console & Print History Suite

### High-Performance Desktop Telemetry, Range-Based G-Code Inspection & Real-Time Monitoring for Creality 3D Printers

**Creality SparkX CronoPrint** is a high-performance desktop application (.NET 8 WinForms + embedded Chromium WebView2) and telemetry analytics suite engineered specifically for the **Creality SparkX i7** and **K1 / K1 Max** CoreXY ecosystem running Moonraker and Klipper firmware.

<img width="822" height="629" alt="image" src="https://github.com/user-attachments/assets/72968ff5-c0ec-4edb-a905-e8d247fcce9e" />

The suite provides real-time print telemetry, integrated live chamber video monitoring, cost accounting, and ultra-fast G-code metadata extraction directly from remote printer storage without downloading multi-megabyte print files.

---

## Architecture & Range-Based Data Flow

Instead of saturating Wi-Fi networks by transferring full G-code files, CronoPrint reads only the two ends of each one through HTTP byte-range requests, at most eight files at a time:

```
                             CRONOPRINT ARCHITECTURE
 ┌──────────────────────┐         HTTP GET (List)          ┌───────────────────────────┐
 │ Moonraker History DB │ ───────────────────────────────> │ C# .NET 8 Telemetry Core  │
 └──────────────────────┘                                  │ (8 Parallel Range Reads)  │
 ┌──────────────────────┐   HTTP Range [0..128KB] Thumb    │                           │
 │ G-Code Storage       │ ───────────────────────────────> │  - Base64 PNG Extraction  │
 │ (Remote Filesystem)  │ ─> HTTP Range [EOF-160KB..EOF] ─>│  - Slicer Config Parsing  │
 └──────────────────────┘                                  └─────────────┬─────────────┘
 ┌──────────────────────┐         WebRTC Stream                  Bidirectional Bridge
 │ Chamber Live Camera  │ ───────────────────────────────>         (PostMessage)
 └──────────────────────┘                                                │
                                                           ┌─────────────▼─────────────┐
                                                           │ Chromium WebView2 UI View │
                                                           │ (Dark High-Contrast Theme)│
                                                           └───────────────────────────┘
```

---

## Core Capabilities

### 1. Ultra-Fast Range-Based G-Code Metadata Extraction
* **Embedded Thumbnail Extraction:** Inspects the first 128 KB of each G-code file to extract its largest embedded base64 PNG thumbnail in milliseconds.
* **Slicer Profile Parsing:** Reads the final 160 KB of G-code footers to parse exact slicing parameters from Creality Print, OrcaSlicer, and PrusaSlicer:
  * Nozzle diameter and layer height (first layer and normal layers)
  * Infill density and infill geometry pattern
  * Wall loops / perimeter count and maximum Z-height
  * Ironing toggle and surface ironing type
  * Support enable flag and structure classification (Standard / Tree)
  * Extruder and heated bed temperatures of the filaments really used
* **Details Read Once:** What is read from a file is kept in `history_cache.json`: a sync reads only the files it does not know yet, and a job stays complete after its file is deleted from the printer.

### 2. Multi-Filament & Multi-Color Accounting
* **Per-Spool Telemetry:** Parses multi-color arrays from modern slicer footers (Creality Print, OrcaSlicer) to track every filament used in a single print job:
  * Hexadecimal color swatch and display name (`filament_colour`, `default_filament_colour`)
  * Material classification (`filament_type`, e.g., PLA, PETG, ABS, TPU)
  * Filament spool preset identification (`filament_settings_id`)
  * Itemized usage per color in grams (`g`), percentage (`%`), and length (`m`)
  * Accurate financial cost attribution per color and cumulative print cost
  * Total toolhead filament swap count (`total filament change`)
* **Multi-Color Visual Breakdown:** Interactive multi-color segmented progress bars and individual filament cards in the Slide-Over Inspector drawer, list feed, and plate gallery.

### 3. Finished Model vs. Waste Feature Breakdown (Prime Tower, Support, Brim)
* **Extrusion Move Classifier:** Follows the extruder through the moves of the file (`G0`-`G3 ... E<val>`, relative or absolute, arcs and retractions included) along G-code feature tags:
  * **Finished Model:** Outer wall, Inner wall, Sparse infill, Solid infill, Top surface, Bridge infill
  * **Prime / Wipe Tower:** Toolhead purge and purge tower volume during color changes
  * **Supports:** Tree support, Standard support, and Support interface structures
  * **Brim / Skirt:** Bed adhesion structures
* **Zero-Overhead Fast Path:** Automatically detects single-structure jobs when supports, prime towers, and brims are disabled in slicer parameters (0 ms overhead).
* **Cost & Weight Accounting:** Accurately calculates how much weight and money went into the actual physical part versus auxiliary print waste.
* **Persistent Cache & On-Demand Engine:** Analyzed feature breakdowns are persisted to `feature_breakdown_cache.json` for zero-latency retrieval. The analysis is started from the desktop Inspector drawer for a single job, or from the Statistics view for all the jobs shown that miss it: one file at a time, stopping when a print starts or when the printer does not answer.

### 4. Live Print Status, Chamber Camera & Windows Notices
* **Expected End:** Shows the time left and the expected end of the print in progress, weighing the slicer estimate against the real pace of the print.
* **Progress Outside the Page:** Repeats the progress in the window title, on the taskbar and in the notification area, where a menu opens or closes the console.
* **Windows Notices:** Tells when a print ends, is interrupted, stays paused for more than a minute or may run out of filament. The notices can be turned off in the settings.
* **Automatic Sync:** Updates the history when a print starts or ends, and when the printer is back online.
* **Prints Ended Meanwhile:** After a time without the console or the printer, lists the prints that ended since the last sync, with their outcome and a link to each one.
* **Page Recovery:** When the processes of the page end unexpectedly, the console opens it again by itself. If it happens twice within 30 seconds, it asks first.
* **Chamber Camera:** Directly embeds the printer's WebRTC video stream (port 8000) alongside active print metrics, with a single-click full-screen modal viewport and backdrop blur for detailed first-layer and print progress monitoring. A camera that does not answer is tried again every 30 seconds.

### 5. Comprehensive Print Telemetry Views
* **Horizontal Feed View:** Production-oriented list format displaying thumbnails, project filenames, slicer profiles, execution dates, duration, multi-filament swatches, feature breakdown badges, filament consumption, and calculated cost.
* **Plate Gallery View:** Responsive visual card grid focusing on 3D rendered thumbnails, multi-color badges, and rapid visual status assessment.
* **Data Table View:** High-density tabular layout with sortable columns, multi-color indicators, and nozzle/support details.
* **Statistics View:** Hours, filament, cost or number of jobs by day, week or month; outcomes and reasons of the interruptions; real duration against the slicer estimate; finished model against waste; rankings of filaments and projects that open their jobs with a click.
* **Slide-Over Inspector Drawer:** Detailed side panel exposing deep slicer parameters, multi-filament itemized cards, model vs. waste breakdown bars, mechanical kinematics, temperatures, and remote reprint via Moonraker, as long as the file is still on the printer. Two buttons and the arrow keys move to the previous or next job of the list.
* **Reprint Confirmation:** Before a reprint starts, the console tells how long it takes (from the earlier prints of the same file, or from the slicer), when it would end, the filament it needs with its cost, and what goes in every slot.
* **Other Prints of the Project:** The Inspector drawer lists the other prints of the same project, with their outcome, duration and cost, and only the settings that differ from the job on screen.
* **Personal Notes:** Every job has room for a note, such as how the print went or what to change. It is saved while it is written, shown in the list, found by the text search and exported to CSV.
* **Archive:** The jobs that the printer removes from its history stay in the console, marked with 🗄️. They still count in the statistics, the text search finds them as `archivio`, and they can be deleted one by one or all together.
* **Filters & Totals:** Status, period, nozzle, supports, and text search (`0,4` or `0.4`) apply to every view. A bar shows how many jobs they keep, with their totals, and the CSV export writes only those jobs, in the same order and with the separators of the PC language.
* **Resumed Prints Counted Once:** The record of a print resumed after an interruption already includes what came before: its time and filament are counted once, and the Inspector drawer links the two jobs.
* **Excluded Objects:** The printer does not record the objects that are excluded during a print. When filament and time of a completed print are both below 90% of the slicer plan, the job counts only what it really extruded, and the Inspector drawer shows the planned weight next to it.

![Statistics view](docs/statistics.png)

![Inspector drawer with a note and the other prints of the project](docs/inspector.png)

*The prints in the screenshots are made up.*

### 6. Maintenance Plan
* **Hours from the History:** The `Manutenzione` window lists what the printer needs every so many hours of print, such as cleaning the nozzle or greasing the Z screws. The hours since the last time are counted from the print history, jobs deleted by the user included, and the button tells how many tasks are due.
* **A Plan to Adapt:** The tasks can be added, changed and deleted. Each one counts from the day written in it, and `Fatta oggi` starts it again from now; without a day it is never due. The intervals of the first plan are only a starting point, not figures of the manufacturer: for the SparkX i7, Creality asks to follow the message that the printer shows when it needs oil.

![Maintenance window](docs/maintenance.png)

### 7. Filament Spools
* **What Is Left:** The `Bobine` window tells how much filament is left on the spools in use. Every print of the history, and the one in progress, takes what it used from the spool with the same filament name and color in the slicer: two spools of the same filament and color count as one.
* **A New Spool:** `Nuova bobina` starts again from 1000 g. Weight, day and time can be corrected, for a spool of another size, already on the printer or just weighed; the weight never includes the empty spool.
* **Before It Runs Out:** The button tells how many spools have less than 100 g, or not enough for the print in progress. In the second case a line next to the live status and a Windows notice tell it too, and the confirmation of a reprint checks the spools it needs.

![Spools window](docs/spools.png)

### 8. Extended Italian Localization & Typographic Contrast
* Italian extended date format (e.g., `Lunedi 7 Gennaio 2026, 17:32`).
* Distinct, unambiguous badge labels for `Ugello` (Nozzle), `Layer` (Height), `Infill` (Density/Pattern), and `Supporti` (Supports).

### 9. Standalone HTML Snapshot Generator
* Includes a lightweight Python script (`generate_printer_report.py`) and Windows batch runner (`Genera_Report_Stampe.bat`) to generate offline, self-contained HTML reports (`printer_history.html`) with full multi-filament and breakdown visualization without compiling .NET binaries.
* The report is the page of the console (`SparkXPrintConsole/wwwroot/index.html`) filled with the data: it has the same views, filters and statistics, without the actions that need the printer.
* What the console remembers completes it: the archived jobs, the details of the files deleted from the printer, and the feature breakdowns. The personal notes stay out, because a report is made to be shared.

---

## Installation & Setup

### Prerequisites
* Windows 10 or Windows 11 (64-bit)
* [.NET 8.0 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) or .NET 8.0 Desktop Runtime
* [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/en-us/microsoft-edge/webview2/) (pre-installed on Windows 11 and modern Windows 10)

### Quick Start (Release Package)
Unzip the package of the [latest release](https://github.com/tiadiff/Creality-SparkX-CronoPrint/releases/latest) and launch `SparkXPrintConsole.exe`.

To update from version 1.3.0 or earlier, unzip the new one over it: those versions kept settings and history next to the program, and the first start copies them to their new place. From then on, a new version can be unzipped anywhere.

### Quick Start (Desktop Console)
Launch the desktop console via the included batch script:
```powershell
.\deletable_Avvia_SparkX_Console.bat
```
*(This opens the command prompt, compiles the sources that changed since the last start, and launches `SparkXPrintConsole.exe` directly, providing embedded real-time live telemetry, webcam streaming, and job history inside the desktop application window without launching any external browser).*

If the printer does not answer at the configured address, the console searches the local network for it and stores the new address. Only one console works on the same data: launching it again brings the open one to the front.

Alternatively, build and run from source in Release configuration:
```powershell
dotnet build SparkXPrintConsole -c Release
.\SparkXPrintConsole\bin\Release\net8.0-windows\SparkXPrintConsole.exe
```

### Data of the Console
The console keeps its data in `%APPDATA%\SparkXPrintConsole`, where every version finds it. A button in the settings opens the folder.

| File | Content |
| --- | --- |
| `appsettings.json` | Settings |
| `history_cache.json` | Print history with the details of every G-code, archive included |
| `feature_breakdown_cache.json` | Feature breakdowns already calculated |
| `job_notes.json` | Personal notes |
| `maintenance.json` | Maintenance plan |
| `spools.json` | Spools in use |

The environment variable `SPARKX_CONSOLE_DATA` chooses another folder, for console and report. Use one for each printer: in the same folder, the history of the second one would join that of the first.

### Release Package
The package of a release (`v<version>.zip`, without the data of the PC that builds it) is made with:
```powershell
dotnet build SparkXPrintConsole -c Release -t:ReleaseZip
```

### Standalone HTML Report
If you want to generate a static HTML report snapshot and view it in your default web browser:
```powershell
.\Genera_Report_Stampe.bat
```
or via Python CLI:
```powershell
python generate_printer_report.py --open
```
This queries Moonraker, extracts G-code metadata, produces `printer_history.html`, and opens it in your default web browser. Git ignores the report, so it does not end up in the repository.

| Option | Meaning |
| --- | --- |
| `--ip <address>` | Address of the printer. Without it, the script tries the known ones, then searches the local network |
| `--port <number>` | Port of Moonraker. Without it, the one set in the console, or 7125 |
| `--limit <number>` | Maximum number of jobs, newest first. Without it, all of them |
| `--output <file>` | File to write, `printer_history.html` when missing |
| `--open` | Opens the report in the browser |

---

## Release Notes

### Version 1.5.0
- Added the spools: how much filament is left on the ones in use, with a warning when one may not be enough for the print in progress or for a reprint.
- Added a menu to the icon in the notification area, and made the page open again by itself when its processes end unexpectedly.
- Read the history again until the printer has updated it: a print that has just ended is no longer shown as interrupted, without its filament.
- Told the end of the prints that a power cut interrupted, and of those that ended while the PC was asleep.
- Counted only the filament really extruded by the prints completed without some of their objects.
- Counted in the maintenance also the jobs that the user deletes from the history.
- Added the color to the names of the filaments, wrote `Ugello` in the whole interface, and showed in red the prints stopped by an error.
- Printed the PDF with white margins, and kept the messages of the page from covering the buttons of its windows.

### Version 1.4.0
- Moved settings, history and feature breakdowns to `%APPDATA%\SparkXPrintConsole`, so that a new version, unzipped anywhere, goes on with them.
- Kept the history when its file is damaged or in use by another program, instead of starting again from the jobs still on the printer, and reported the saves that fail.
- Added the archive of the jobs that the printer removes from its history.
- Added the maintenance plan, which counts the hours of print from the history.
- Added duration, end, filament and cost to the confirmation of a reprint.
- Told apart the jobs with the same ID, which the printer uses again after a reset of its history.
- Wrote every decimal with the comma, and the totals of 1 kg or more in kilograms.
- Completed the standalone report with what the console remembers, and added its `--port` option.
- Stopped publishing the print history of the author: the screenshots show made-up prints.

### Version 1.3.0
- Fixed the syntax error that kept the page of the console from starting in v1.2.0 and v1.2.1.
- Added the Statistics view, the period filter, and a bar with the count and the totals of the jobs shown.
- Added personal notes, the comparison with the other prints of the same project, and a summary of the prints that ended while the console was closed.
- Added Windows notices when a print ends, is interrupted or stays paused, the progress on the taskbar, the expected end of the print in progress, and the automatic sync when a print starts or ends.
- Corrected costs and usage: interrupted prints count only the filament really extruded, resumed prints are counted once, and the current rate applies everywhere.
- Read the complete print history instead of its first 100 records, and kept the details of the jobs whose file was deleted from the printer.
- Made the console find the printer again when its address changes, and report the syncs that fail.
- Built the standalone report from the page of the console, with the same views, filters and statistics.
- Left the settings and the history of the PC that builds it out of the release package.

### Version 1.2.1
- Added dynamic multi-subnet Moonraker printer IP auto-discovery with local caching (`printer_ip.cache`) in `generate_printer_report.py`, scanning both known (`192.168.78.0/24`) and local IPv4 subnets on port `7125` with tuned concurrency and timeout.
- Redesigned `@media print` PDF export layout with ultra-compact horizontal rows using `max-content` metrics and status columns to prevent overlap and fit many more entries per A4 page.
- Fixed responsive thumbnail overlap, removed lazy-loading on inline base64 thumbnails, replaced the hardcoded header IP with the discovered address, and localized `in_progress` status labels.
- Escaped the `&` character in `Genera_Report_Stampe.bat` header output.

### Version 1.2.0
- Added Multi-Filament and Multi-Color spool accounting: itemized usage per color in grams, percentage, and length, with individual filament cards and multi-color segmented progress bars.
- Added Finished Model vs. Waste Feature Breakdown: streaming relative extrusion analysis classifying Outer/Inner walls, Infill, Top surface, Prime/Wipe towers, Supports, and Brims.
- Added accurate cost and weight separation between actual physical parts and auxiliary print waste.
- Added persistent breakdown caching in `feature_breakdown_cache.json` with on-demand computation engine.
- Enhanced Slide-Over Inspector drawer, Horizontal Feed, and Plate Gallery with multi-color swatches and breakdown badges.
- Updated standalone Python Moonraker history extractor (`generate_printer_report.py`) and offline HTML snapshot (`printer_history.html`).

---

## File System Manifest

```
├── SparkXPrintConsole/             # C# .NET 8 WinForms + WebView2 desktop application
│   ├── Program.cs                  # High-DPI application entry point, one open console for each data folder
│   ├── MainForm.cs                 # WinForms host window with DWM dark titlebar & WebView2 bridge
│   ├── DesktopStatus.cs            # Progress in title, taskbar & notification area, Windows notices
│   ├── PrinterService.cs           # Concurrent Moonraker HTTP range parser & live telemetry engine
│   ├── PrinterDiscovery.cs         # Local network search when the printer changes address
│   ├── Models.cs                   # Strongly-typed print job & telemetry entities
│   ├── UserData.cs                 # Data folder in the user profile: settings, history, notes, maintenance, spools
│   ├── AppSettings.cs              # JSON configuration persistence
│   ├── JobNotes.cs                 # Personal notes about the prints
│   ├── MaintenancePlan.cs          # What the printer needs every so many hours of print
│   ├── SpoolRack.cs                # Spools in use, with the filament that was on them at a given time
│   ├── SafeFile.cs                 # File writes that an interruption cannot leave half done
│   ├── app.ico                     # Application icon
│   └── wwwroot/index.html          # High-contrast dark-mode dashboard UI (emerald accents), also used by the report
├── docs/statistics.png             # Statistics view shown in this document
├── docs/inspector.png              # Inspector drawer shown in this document
├── docs/maintenance.png            # Maintenance window shown in this document
├── docs/spools.png                 # Spools window shown in this document
├── deletable_Avvia_SparkX_Console.bat  # Launcher script: compiles the sources and starts SparkXPrintConsole.exe
├── Genera_Report_Stampe.bat        # Batch script: generates standalone printer_history.html & opens browser
├── generate_printer_report.py      # Standalone Python Moonraker history & range extractor
├── .gitignore                      # Git exclusion rules for .NET and temp files
├── CHANGELOG.md                    # Changes by date
├── LICENSE                         # MIT Open Source License
└── README.md                       # Complete technical specification
```

---

## License

Distributed under the **MIT License**. See [`LICENSE`](LICENSE) for complete details.

*Disclaimer: Creality, Creality Print, K1, K1 Max, and SparkX i7 are trademarks or registered trademarks of Shenzhen Creality 3D Technology Co., Ltd. Creality SparkX CronoPrint is an independent, non-affiliated open-source software project.*
