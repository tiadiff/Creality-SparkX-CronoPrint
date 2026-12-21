# Changelog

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
