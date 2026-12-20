# Changelog

## 2026-12-20
### Added
- Added dynamic Moonraker printer IP auto-discovery with local cache (`printer_ip.cache`) in `generate_printer_report.py` and updated `Genera_Report_Stampe.bat`.
### Fixed
- Escaped `&` character in `Genera_Report_Stampe.bat` header output.
- Updated `discover_printer_ip` in `generate_printer_report.py` to also scan the printer's known subnet (`192.168.78.0/24`) with lower concurrency and longer timeout.
