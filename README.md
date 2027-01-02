# Creality SparkX CronoPrint: 3D print history, costs and statistics

**A Windows console for the prints of a Creality SparkX i7: live status and camera, the whole history, costs, filament spools, statistics and maintenance, read straight from the printer.**

[![Build and test](https://github.com/tiadiff/Creality-SparkX-CronoPrint/actions/workflows/build.yml/badge.svg)](https://github.com/tiadiff/Creality-SparkX-CronoPrint/actions/workflows/build.yml)
[![Latest release](https://img.shields.io/github/v/release/tiadiff/Creality-SparkX-CronoPrint?label=release)](https://github.com/tiadiff/Creality-SparkX-CronoPrint/releases/latest)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue)](LICENSE)

<picture>
  <source media="(prefers-color-scheme: light)" srcset="docs/console_light.png">
  <img src="docs/console_dark.png" alt="The console with a print in progress, the camera and the list of the prints">
</picture>

[**Download**](https://github.com/tiadiff/Creality-SparkX-CronoPrint/releases/latest) · [**Illustrated guide** (PDF, in Italian)](docs/Guida_SparkX_Console.pdf) · [**Try it without a printer**](#try-it-without-a-printer) · [**Changes**](CHANGELOG.md) · [**Privacy** (EN / IT)](PRIVACY.md)

It is a desktop application (.NET 8 WinForms with an embedded WebView2 page) for the **SparkX i7** and the **K1 / K1 Max** family, running Moonraker and Klipper. The interface is in Italian. It only reads from the printer: the one command that it sends is a reprint, after a confirmation. *The prints in the pictures are made up.*

---

## What It Does

### The Print in Progress
* **Expected end:** time left and expected end, weighing the estimate of the slicer against the real pace of the print. Layer, height, filament and cost so far, and temperatures are next to it.
* **Chamber camera:** the video of the printer (port 8000), that a click enlarges. A camera that does not answer is tried again every 30 seconds.
* **Outside the page:** progress in the window title, on the taskbar and in the notification area, where a menu opens or closes the console.
* **Windows notices:** when a print ends, with its duration, filament and cost, is interrupted, stays paused for more than a minute or may run out of filament.
* **Prints ended meanwhile:** after a time without the console or the printer, the list of the prints that ended since the last sync, with their outcome.

### Every Print, in Four Views
* **List, gallery, table and statistics,** in a dark or a light theme. In the order of the dates every month has its totals; the headers of the table sort it.
* **Search and filters:** status, period, nozzle, supports, and a search that finds words, dates, notes, materials and colors (`petg blu`). The summary, the statistics and the exports follow them.
* **CSV and PDF** of the prints shown, in the same order, with the separators of the PC language.

### The Drawer of a Print
* **Everything about the file:** profile, nozzle, layers, infill, supports, speeds, temperatures, plate, and every filament with its color, weight, length and cost.
* **Object and waste:** how much filament went into the object, and how much into supports, purge tower and brim.
* **Reprint:** the confirmation tells how long it takes (from the earlier prints of the same file, or from the slicer), when it would end, the filament it needs with its cost, what goes in every slot, and whether a spool may run out.
* **Personal notes,** saved while they are written, and **the other prints of the project,** with only the settings that differ.

<img src="docs/inspector.png" width="62%" alt="The drawer of a print, with its note, its filaments and its waste">

### Statistics
Hours, filament, cost or number of prints by day, week or month; a calendar of the last year; outcomes and reasons of the interruptions; real duration against the estimate; object against waste; rankings of filaments and projects. A click on a day, a column or a row opens its prints.

![The statistics of a year of prints](docs/statistics.png)

### Prices, Spools and Maintenance
* **Prices:** a standard price per kilo, and one of its own for the filaments that cost more or less. They apply to every print, also to the ones already made.
* **Spools:** how much filament is left on the ones in use. Every print takes what it used from the spool with the same name and color in the slicer.
* **Maintenance:** what the printer needs every so many hours of print. The hours are counted from the history. The first intervals are only a starting point, not figures of the manufacturer.

<p>
  <img src="docs/prices.png" width="29%" alt="Prices of the filaments">
  <img src="docs/spools.png" width="33%" alt="Spools in use">
  <img src="docs/maintenance.png" width="35%" alt="Maintenance plan">
</p>

### Data That Stay
* **Details read once:** a print stays complete after its file is deleted from the printer, and **archived** when the printer removes it from its history.
* **Daily backup:** settings, history, notes, spools and maintenance in a ZIP file, once a day; the last ten are kept. A copy can be saved anywhere and restored, also on another PC.
* **Honest numbers:** a resumed print is counted once, an interrupted one counts only the filament that it extruded, and a completed one that skipped some objects does not count the whole plan.

---

## Installation

The console needs Windows 10 or 11 (64-bit), the [.NET Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0), version 8 or later, and the [WebView2 Runtime](https://developer.microsoft.com/en-us/microsoft-edge/webview2/), which Windows 11 already has. Microsoft no longer updates .NET 8: on a new PC, choose .NET 10.

1. Unzip the package of the [latest release](https://github.com/tiadiff/Creality-SparkX-CronoPrint/releases/latest) anywhere.
2. Launch `SparkXPrintConsole.exe`. If the printer does not answer at the known address, the console searches the local network for it.
3. Press `F1` for the illustrated guide.

A new version can be unzipped anywhere: it finds the data of the earlier ones. To update from version 1.3.0 or earlier, unzip the new one over it, because those versions kept settings and history next to the program.

**From the sources,** with the .NET SDK, version 8 or later, `Avvia_SparkX_Console.bat` compiles what changed since the last start and opens the console.

### Try It Without a Printer
`Prova_Senza_Stampante.bat` opens the console with a [simulated printer](demo/README.md): more than a year of made-up prints, one in progress and a camera. It needs the .NET SDK and Python 3.9 or later. It never touches the real printer, nor the data of the real console.

![The sixteen objects of the demo](docs/demo_models.png)

---

## How It Works

Instead of copying whole G-code files over Wi-Fi, the console reads only their two ends through HTTP byte ranges, eight files at a time:

```
 ┌──────────────────────┐          print history           ┌───────────────────────────┐
 │ Moonraker            │ ───────────────────────────────> │ Console (C#, .NET 8)      │
 │                      │           live status            │                           │
 │                      │ ───────────────────────────────> │  Printer/  what it reads  │
 └──────────────────────┘                                  │  Data/     what it keeps  │
 ┌──────────────────────┐   first 128 KB: the thumbnail    │  App/      window, taskbar│
 │ G-code files         │ ───────────────────────────────> │            and notices    │
 │                      │   last 160 KB: slicer settings   └─────────────┬─────────────┘
 │                      │ ───────────────────────────────>          messages, both ways
 └──────────────────────┘                                  ┌─────────────▼─────────────┐
 ┌──────────────────────┐              video               │ Page (WebView2)           │
 │ Camera               │ ───────────────────────────────> │  wwwroot/  HTML, CSS, JS  │
 └──────────────────────┘                                  └───────────────────────────┘
```

* **Slicer settings** come from the files of Creality Print, OrcaSlicer and PrusaSlicer, with up to one filament for every slot.
* **Object and waste** need the whole file. The analysis follows the extruder through every move (`G0`-`G3`, relative or absolute, arcs and retractions included) along the feature tags of the slicer. It runs once for each file, and only when asked; for many files at a time the printer has to be idle. A file without supports, tower and brim needs none.
* **A print that has just ended** is read again until the printer has closed its record: it is never shown as interrupted by mistake.
* **The page recovers by itself** when its processes end unexpectedly.

### Data of the Console
The console keeps its data in `%APPDATA%\SparkXPrintConsole`. A button in the settings opens the folder.

| File | Content |
| --- | --- |
| `appsettings.json` | Settings and prices |
| `history_cache.json` | Print history with the details of every G-code, archive included |
| `feature_breakdown_cache.json` | Analyses of object and waste |
| `job_notes.json` | Personal notes |
| `maintenance.json` | Maintenance plan |
| `spools.json` | Spools in use |
| `backup\` | The last ten daily copies |

The environment variable `SPARKX_CONSOLE_DATA` chooses another folder, for console and report. Use one for each printer: in the same folder, the history of the second one would join that of the first.

---

## Standalone HTML Report

`Genera_Report_Stampe.bat`, or the Python script that it runs, writes a single HTML file that works offline, without the console and without the printer. It is the page of the console filled with the data: same views, filters and statistics, without the actions that need the printer. What the console remembers completes it. The personal notes stay out, because a report is made to be shared.

```powershell
python generate_printer_report.py --open
```

| Option | Meaning |
| --- | --- |
| `--ip <address>` | Address of the printer. Without it, the script tries the known ones, then searches the local network |
| `--port <number>` | Port of Moonraker. Without it, the one set in the console, or 7125 |
| `--limit <number>` | Maximum number of jobs, newest first. Without it, all of them |
| `--output <file>` | File to write, `printer_history.html` when missing. Git ignores this one |
| `--open` | Opens the report in the browser |

---

## Development

```powershell
dotnet build SparkXPrintConsole -c Release                       # The console
node --test tests/page.test.mjs                                  # The calculations of its page
python -m unittest discover -s tests                             # The report, against the simulated printer
dotnet build SparkXPrintConsole -c Release -t:ReleaseZip         # The package of a release, without the data of this PC
```

GitHub runs the first three at every push. The rules of the calculations are the same in three places, and a change in one belongs in the others: `SparkXPrintConsole/Printer`, `SparkXPrintConsole/wwwroot/js` and `generate_printer_report.py`.

```
├── SparkXPrintConsole/             # The console: C#, .NET 8 WinForms and WebView2
│   ├── App/                        # The program: entry point, window, progress on the taskbar, Windows notices
│   ├── Printer/                    # Moonraker: live status, history, G-code reading, analyses, discovery
│   ├── Data/                       # What stays on the PC: settings, notes, maintenance, spools, backups, CSV export
│   └── wwwroot/                    # The page of the console, also used by the report
│       ├── index.html              # Structure of the page
│       ├── css/                    # Styles: base, components, page, views, statistics, windows, print
│       └── js/                     # Scripts, one for each topic
├── demo/                           # The simulated printer, its made-up prints and the objects that it prints
├── tests/                          # Tests of the page and of the report
├── docs/                           # The illustrated guide and the pictures of this document
├── Avvia_SparkX_Console.bat        # Compiles the sources that changed and starts the console
├── Prova_Senza_Stampante.bat       # Opens the console with the simulated printer
├── Genera_Report_Stampe.bat        # Makes the standalone report and opens it
├── generate_printer_report.py      # The standalone report
└── printer_ip.cache                # Last known address of the printer, for the report
```

---

## What Is New in Version 1.6.0

- **New look,** clearer and lighter to read: the print in progress in a card of its own with the camera, a summary that follows the filters, months with their totals, and a **light theme**.
- **A price for every filament,** a **calendar** of the last year in the statistics, and more ways to sort, also from the headers of the table.
- **Daily backups** of the data, with a copy to save anywhere and to restore, also on another PC.
- An **illustrated guide,** that `F1` opens, and a **demo** with a simulated printer.
- It runs with .NET 10 and 11 too, and its sources are split by topic, with tests that run at every push.

[`CHANGELOG.md`](CHANGELOG.md) tells every change, also of the earlier versions.

---

## More for the Creality SparkX i7

[**Awesome SparkX i7**](https://github.com/tiadiff/awesome-sparkx-i7) collects the tools, models and guides that everybody has made for this printer. These are mine:

| Project | What it is for |
| :--- | :--- |
| [Vision AI](https://github.com/tiadiff/Creality-Print-VisionAI) | Spaghetti detection and a sharper camera inside Creality Print |
| [Tray widget](https://github.com/tiadiff/creality-sparkx-widgety) | The state of the print next to the Windows clock |
| [Melody Studio](https://github.com/tiadiff/Creality-PrintMelody) | Your own start, end and alert sounds |
| [Pen Plotter Studio](https://github.com/tiadiff/Creality-SparkX-PenPlotter) | Drawings on paper, with a pen beside the nozzle |
| [Creality Print optimizer](https://github.com/tiadiff/Creality-SparkX-Optimizer) | Fixes for slow startup, freezes and crashes of Creality Print 7.3 |
| [CAD and STL models](https://github.com/tiadiff/SPARKX-i7-CFS-Nano-CAD-Files) | The printer with and without CFS Nano, for FreeCAD and Blender |

---

## License

Distributed under the **MIT License**. See [`LICENSE`](LICENSE) for complete details.

*Disclaimer: Creality, Creality Print, K1, K1 Max, and SparkX i7 are trademarks or registered trademarks of Shenzhen Creality 3D Technology Co., Ltd. Creality SparkX CronoPrint is an independent, non-affiliated open-source software project.*
