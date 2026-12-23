"""
SparkX i7 print history report.

Reads the print history and the details of the G-Codes from Moonraker, and writes them into a copy of the page of
the desktop console (SparkXPrintConsole/wwwroot): a single file, that works offline and without the console.
What the console remembers completes them: the jobs that the printer has forgotten, the details of the deleted files
and the analyses. Its personal notes stay out: a report is made to be shared.
The rules are the same as in SparkXPrintConsole/Printer: a change here belongs there too.
"""

import argparse
import datetime
import json
import math
import os
import re
import socket
import sys
import time
import urllib.parse
import urllib.request
import webbrowser
from concurrent.futures import ThreadPoolExecutor
from http.client import HTTPException
from pathlib import Path

SCRIPT_DIR = os.path.dirname(os.path.abspath(__file__))
CONSOLE_DIR = os.path.join(SCRIPT_DIR, "SparkXPrintConsole")
IP_CACHE_FILE = os.path.join(SCRIPT_DIR, "printer_ip.cache")

PAGE_DIR = os.path.join(CONSOLE_DIR, "wwwroot")
PAGE_DATA_MARKER = "const report = null;"
PAGE_STYLE = re.compile(r'<link rel="stylesheet" href="([^"]+)">')
PAGE_SCRIPT = re.compile(r'<script src="([^"]+)"></script>')

# Folders where the console can have its data, see Data/UserData.cs
if os.environ.get("SPARKX_CONSOLE_DATA"):
    CONSOLE_DATA_DIRS = [os.environ["SPARKX_CONSOLE_DATA"]]
else:
    CONSOLE_DATA_DIRS = [
        os.path.expandvars(r"%APPDATA%\SparkXPrintConsole"),
        # Its first versions kept them next to the program
        os.path.join(CONSOLE_DIR, "bin", "Release", "net8.0-windows"),
    ]

# For those who do not use the console
DEFAULT_SETTINGS = {
    "PrinterIp": "192.168.78.50",
    "PrinterPort": 7125,
    "CostPerKg": 20.0,  # Euro / kg, it can be changed in the page
    "FilamentPrices": {},  # The filaments with a price of their own
}

HISTORY_PAGE_SIZE = 100
PARALLEL_FILE_READS = 8
HEAD_BYTES = 128 * 1024  # The largest thumbnails end after the first 50 KB
TAIL_BYTES = 160 * 1024
READ_TIMEOUT = 10
FIRST_VALID_TIME = 1704067200  # 2024-01-01: the printer writes older dates until it gets the time from the network
RESUME_TOLERANCE_SEC = 120
PARTIAL_PRINT_RATIO = 0.9

# What the slicer adds to the name of a project: the material and the expected time. The time can be missing only after
# the common materials: the others look like a word of the user, as in "supporto_pc".
MATERIAL_GRADE = r"(?:-(?:CF|GF|AERO|AMS|HF|HS|HT|ESD|FR|S)\d*)?"
SLICER_SUFFIX = re.compile(
    r"_(?:"
    rf"(?:PLA|PETG|ABS|TPU|ASA){MATERIAL_GRADE}(?:_[0-9dhms]+)?|"
    rf"(?:PA\d*|PAHT|PC|PP|PE|PET|PPS|PPA|PVA|HIPS|PCTG|PVB|BVOH|EVA|PHA|FLEX){MATERIAL_GRADE}_(?:\d+[dhms])+"
    r")$",
    re.IGNORECASE)

DETAILS_VERSION = 1  # The one of PrinterService.Files.cs: the console can have read the same details
NOT_AVAILABLE = "N/D"
UNKNOWN_COLOR = "#64748B"
DEFAULT_GRAMS_PER_METER = math.pi * 0.875 ** 2 * 1.24  # 1.75 mm PLA, for the files that do not tell their own weight

STATUS_LABELS = {
    "completed": "Completata",
    "cancelled": "Annullata",
    "in_progress": "In corso",
    "interrupted": "Interrotta",
    "error": "Errore",
    "klippy_shutdown": "Arresto Klipper",
    "klippy_disconnect": "Disconnessa",
    "server_exit": "Interrotta",
    "": "Sconosciuto",
}

# Settings that change the temperature of the plate, by plate
PLATE_SETTINGS = {
    NOT_AVAILABLE: "textured_plate_temp",
    "Textured PEI Plate": "textured_plate_temp",
    "High Temp Plate": "hot_plate_temp",
    "Engineering Plate": "eng_plate_temp",
}

# Details of a file that cannot be read
UNKNOWN_DETAILS = {
    "details_version": 0,
    **dict.fromkeys((
        "time_est_str", "filament_type", "filament_name", "slicer", "total_layers", "max_z", "nozzle_temp",
        "first_layer_nozzle_temp", "bed_temp", "first_layer_bed_temp", "print_profile", "printer_profile",
        "nozzle_diameter", "layer_height", "first_layer_height", "infill_density", "infill_pattern", "wall_loops",
        "support_label", "support_type", "bed_type", "ironing_type", "brim_type", "brim_width", "outer_wall_speed",
        "inner_wall_speed", "infill_speed", "travel_speed", "fan_speed", "seam_position", "file_size_mb",
    ), NOT_AVAILABLE),
    "thumbnail": None,
    "filaments": [],
    "filament_changes": 0,
    "slicer_cost_eur": None,
    "supports_enabled": False,
    "has_ironing": False,
    "breakdown": None,
    "planned_g": 0.0,
    "grams_per_meter": DEFAULT_GRAMS_PER_METER,
}


# ---------- DATA OF THE CONSOLE ----------

def read_console_file(name, kind):
    """Content of a file of the console, an empty one when it is missing or damaged."""
    for path in (Path(folder, name) for folder in CONSOLE_DATA_DIRS):
        try:
            content = json.loads(path.read_text(encoding="utf-8-sig"))
        except FileNotFoundError:
            continue
        except (OSError, ValueError):
            content = None
        if isinstance(content, kind):
            return content
        print(f"Attenzione: {path} non è leggibile, il report ne fa a meno.")
        break
    return kind()


def load_known_jobs():
    """Jobs that the console remembers. It has still to convert those of its first versions, without details version."""
    return [job for job in read_console_file("history_cache.json", list) if "details_version" in job]


# ---------- PRINTER ADDRESS ----------

def load_cached_ip():
    try:
        with open(IP_CACHE_FILE, encoding="utf-8") as f:
            return f.read().strip()
    except OSError:
        return ""


def save_cached_ip(ip):
    try:
        with open(IP_CACHE_FILE, "w", encoding="utf-8") as f:
            f.write(ip)
    except OSError:
        pass


def is_moonraker_host(ip, port, timeout):
    try:
        with socket.create_connection((ip, port), timeout=timeout):
            pass
        with urllib.request.urlopen(f"http://{ip}:{port}/server/info", timeout=1.5) as response:
            return "result" in json.loads(response.read())
    except (OSError, HTTPException, ValueError):
        return False


def get_local_ip():
    try:
        with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as s:
            s.connect(("8.8.8.8", 80))  # Sends nothing: it only selects the network card in use
            return s.getsockname()[0]
    except OSError:
        return ""


def discover_printer_ip(console_ip, port):
    """Try the known addresses, then every host of their networks and of the one of this PC."""
    known_ips = list(dict.fromkeys(ip for ip in (console_ip, load_cached_ip()) if ip))
    for ip in known_ips:
        if is_moonraker_host(ip, port, timeout=0.8):
            return ip

    networks = [ip.rpartition(".")[0] for ip in (*known_ips, get_local_ip()) if ip.count(".") == 3]
    for network in dict.fromkeys(networks):
        print(f"Stampante non raggiungibile agli IP noti. Scansione rete {network}.0/24 sulla porta {port}...")
        hosts = [f"{network}.{number}" for number in range(1, 255)]
        with ThreadPoolExecutor(max_workers=24) as pool:
            for ip, is_printer in zip(hosts, pool.map(lambda host: is_moonraker_host(host, port, timeout=1.5), hosts)):
                if is_printer:
                    pool.shutdown(wait=False, cancel_futures=True)
                    print(f"Stampante trovata: {ip}:{port}")
                    return ip

    raise RuntimeError(f"nessuna stampante trovata sulla porta {port} della rete locale.")


# ---------- FORMATTING ----------

def get_project_name(filename):
    return clean_project_name(filename) if filename else "File sconosciuto"


def clean_project_name(filename):
    name = os.path.basename(filename)
    name = re.sub(r"_plate_\d+\.gcode$", "", name, flags=re.IGNORECASE)
    name = re.sub(r"\.gcode(?:\.3mf)?$", "", name, flags=re.IGNORECASE)
    name = SLICER_SUFFIX.sub("", name)
    name = re.sub(r"\.stl$", "", name, flags=re.IGNORECASE)
    name = name.replace("_", " ").replace("+", " ").strip()
    return name or os.path.basename(filename)


def parse_time_str_to_seconds(time_str):
    """Parse strings like "1d 5h 40m 57s", "15h 39m 16s", "45s". Return None when there is no time in them."""
    total = 0
    for unit, seconds in (("d", 86400), ("h", 3600), ("m", 60), ("s", 1)):
        amount = re.search(rf"(\d+)\s*{unit}", time_str)
        if amount:
            total += int(amount.group(1)) * seconds
    return total or None


def format_duration(seconds):
    if seconds <= 0:
        return "0s"
    minutes, rem_sec = divmod(int(seconds), 60)
    hours, minutes = divmod(minutes, 60)
    parts = []
    if hours > 0:
        parts.append(f"{hours}h")
    if minutes > 0 or hours > 0:
        parts.append(f"{minutes}m")
    if hours == 0 and minutes < 5:
        parts.append(f"{rem_sec}s")
    return " ".join(parts)


def format_megabytes(size):
    return f"{size / (1024 * 1024):.2f}"


def format_timestamp(seconds):
    return datetime.datetime.fromtimestamp(seconds).strftime("%Y-%m-%d %H:%M") if seconds > 0 else NOT_AVAILABLE


def trim_zeros(number):
    """Turn "0.200" into "0.2". Whatever is not a number stays as it is."""
    try:
        return f"{float(number):.3f}".rstrip("0").rstrip(".")
    except ValueError:
        return number


def get_status_label(status):
    return STATUS_LABELS.get(status) or status.replace("_", " ").capitalize()


def get_status_group(status):
    """Tab of the job: whatever neither finished nor is running was interrupted."""
    return status if status in ("completed", "in_progress") else "cancelled"


# ---------- G-CODE DETAILS ----------

def split_values(value, separator):
    return [] if value == NOT_AVAILABLE else [text.strip().strip('"') for text in value.split(separator)]


def to_number(text):
    try:
        return float(text)
    except ValueError:
        return 0.0


class GcodeSettings:
    """The "; key = value" lines at the end of a G-Code: slicer statistics and settings."""

    def __init__(self, tail):
        self.values = {}
        for line in map(str.strip, tail.split("\n")):
            key, equals, value = line.lstrip(";").partition("=")
            if line.startswith(";") and equals:
                self.values[key.strip()] = value.strip().strip('"')

    def get(self, *keys):
        """Value of the first setting that has one, or "N/D"."""
        return next((self.values[key] for key in keys if self.values.get(key)), NOT_AVAILABLE)

    def get_list(self, *keys):
        """Texts of the slots. The empty ones stay: every text belongs to the slot of its position."""
        return split_values(self.get(*keys), ";")

    def get_numbers(self, key):
        """Numbers of the slots, 0 where there is none."""
        return [to_number(text) for text in split_values(self.get(key), ",")]

    def get_for_slots(self, slots, *keys):
        """Setting that can change with the slot: "210/240" when the slots in use do not agree."""
        values = split_values(self.get(*keys), ",")
        if not values:
            return NOT_AVAILABLE
        # A list shorter than the slots repeats its first value
        used_values = [values[slot if slot < len(values) else 0] for slot in slots] or values
        return "/".join(dict.fromkeys(used_values))


def read_range(url, first, last):
    """Read a part of a file, and the size of the whole file."""
    request = urllib.request.Request(url, headers={"Range": f"bytes={first}-{last}"})
    with urllib.request.urlopen(request, timeout=READ_TIMEOUT) as response:
        size = response.headers.get("Content-Range", "").rpartition("/")[2] or response.headers.get("Content-Length")
        return response.read().decode("utf-8", errors="ignore"), int(size or 0)


def read_file_details(base_url, path):
    """Read only the head and the tail of a G-Code. What a failed reading misses is "N/D"."""
    url = f"{base_url}/server/files/gcodes/{urllib.parse.quote(path)}"
    details = dict(UNKNOWN_DETAILS)
    try:
        head, size = read_range(url, 0, HEAD_BYTES - 1)
        details.update(describe_head(head, size))
        tail, _ = read_range(url, max(0, size - TAIL_BYTES), size)
        details.update(describe_tail(GcodeSettings(tail)), details_version=DETAILS_VERSION)
    except (OSError, HTTPException):
        pass
    return details


def describe_head(head, size):
    details = {"file_size_mb": format_megabytes(size)}

    thumbnails = re.findall(r";\s*thumbnail begin\s+(\d+)x\d+\s+\d+\s*\n((?:;[^\n]*\n)+?);\s*thumbnail end", head)
    if thumbnails:
        _, widest = max(thumbnails, key=lambda thumbnail: int(thumbnail[0]))
        details["thumbnail"] = "data:image/png;base64," + re.sub(r"[^A-Za-z0-9+/=]", "", widest)

    slicer = re.search(r";\s*generated by\s+([^\n]+)", head)
    if slicer:
        # "Creality_Print V7.3.2.6412 on 2026-12-21 at 05:42:19": the date is the one of the slicing
        details["slicer"] = re.sub(r"\s+on\s+\d.*", "", slicer.group(1)).replace("_", " ").strip()

    layers = re.search(r";\s*total layer number:\s*(\d+)", head)
    if layers:
        details["total_layers"] = layers.group(1)

    max_z = re.search(r";\s*max_z_height:\s*([\d.]+)", head)
    if max_z:
        details["max_z"] = trim_zeros(max_z.group(1))
    return details


def describe_tail(settings):
    details = describe_filaments(settings)
    slots = [slot["index"] for slot in details["filaments"]]

    bed_type = settings.get("curr_bed_type")
    plate = PLATE_SETTINGS.get(bed_type) or bed_type.lower().replace(" ", "_") + "_temp"

    ironing_type = settings.get("ironing_type")
    brim_type = settings.get("brim_type")
    brim_width = settings.get("brim_width")

    enable_support = settings.get("enable_support")
    support_type = settings.get("support_type")
    if enable_support == NOT_AVAILABLE:
        support_label = NOT_AVAILABLE
    elif enable_support != "1":
        support_label = "Nessuno"
    else:
        support_label = "Tree" if "tree" in support_type.lower() else "Standard"

    # These files need no analysis: there is nothing but the model
    has_no_brim = brim_type == "no_brim" or brim_width in ("0", NOT_AVAILABLE)
    if enable_support == "0" and has_no_brim and settings.get("enable_prime_tower") != "1":
        details["breakdown"] = {"model_pct": 100.0, "support_pct": 0.0, "prime_tower_pct": 0.0, "brim_pct": 0.0}

    details.update({
        "time_est_str": settings.get("estimated printing time (normal mode)", "estimated printing time (silent mode)"),
        "print_profile": settings.get("print_settings_id"),
        "printer_profile": settings.get("printer_settings_id"),
        "nozzle_diameter": settings.get_for_slots([0], "nozzle_diameter"),
        "layer_height": trim_zeros(settings.get("layer_height")),
        "first_layer_height": trim_zeros(settings.get("first_layer_height", "initial_layer_print_height")),
        "infill_density": settings.get("sparse_infill_density"),
        "infill_pattern": settings.get("sparse_infill_pattern"),
        "wall_loops": settings.get("wall_loops"),
        "outer_wall_speed": settings.get("outer_wall_speed"),
        "inner_wall_speed": settings.get("inner_wall_speed"),
        "infill_speed": settings.get("sparse_infill_speed"),
        "travel_speed": settings.get("travel_speed"),
        "seam_position": settings.get("seam_position"),
        "fan_speed": settings.get_for_slots(slots, "fan_max_speed"),
        "nozzle_temp": settings.get_for_slots(slots, "nozzle_temperature"),
        "first_layer_nozzle_temp": settings.get_for_slots(
            slots, "nozzle_temperature_initial_layer", "first_layer_temperature"
        ),
        "bed_type": bed_type,
        "bed_temp": settings.get_for_slots(slots, plate, "bed_temperature"),
        "first_layer_bed_temp": settings.get_for_slots(slots, f"{plate}_initial_layer", "first_layer_bed_temperature"),
        "ironing_type": ironing_type,
        "has_ironing": ironing_type not in (NOT_AVAILABLE, "no ironing", "none"),
        "brim_type": brim_type,
        "brim_width": brim_width,
        "supports_enabled": enable_support == "1",
        "support_type": support_type,
        "support_label": support_label,
    })
    return details


def describe_filaments(settings):
    grams = settings.get_numbers("filament used [g]")
    meters = sum(settings.get_numbers("filament used [mm]")) / 1000
    types = settings.get_list("filament_type")
    names = settings.get_list("filament_settings_id")
    colors = settings.get_list("filament_colour", "default_filament_colour")

    # A single-color print can use any slot, not only the first
    slots = [slot for slot, used_g in enumerate(grams) if used_g > 0.05]
    if not slots and len(types) == 1:
        slots = [0]

    def text_of(texts, slot, fallback):
        return (texts[slot] if slot < len(texts) else "") or fallback

    details = {
        "filaments": [
            {
                "index": slot,
                "color_hex": text_of(colors, slot, UNKNOWN_COLOR),
                "name": text_of(names, slot, NOT_AVAILABLE),
                "type": text_of(types, slot, NOT_AVAILABLE),
                "planned_g": grams[slot] if slot < len(grams) else 0.0,
            }
            for slot in slots
        ],
        "filament_changes": int(sum(settings.get_numbers("total filament change")[:1])),
    }
    if slots:
        slot_names = ", ".join(slot["name"] for slot in details["filaments"])
        details["filament_name"] = f"{len(slots)} Colori ({slot_names})" if len(slots) > 1 else slot_names
        details["filament_type"] = ", ".join(dict.fromkeys(slot["type"] for slot in details["filaments"]))

    total_g = sum(settings.get_numbers("total filament used [g]")[:1])
    details["planned_g"] = total_g if total_g > 0 else sum(grams)
    if sum(grams) > 0 and meters > 0:
        details["grams_per_meter"] = sum(grams) / meters

    costs = settings.get_numbers("total filament cost") or settings.get_numbers("filament cost")
    if costs:
        details["slicer_cost_eur"] = round(sum(costs), 2)
    return details


# ---------- FEATURE BREAKDOWN ----------

def find_percentages(filename, details, breakdown_cache):
    """Shares of model, supports, tower and brim in a file, or None when only an analysis can tell them."""
    entry = breakdown_cache.get(os.path.basename(filename))
    if entry:
        # The analysis can be about another file with the same name
        sizes = {entry.get("file_size_mb"), details["file_size_mb"]} - {None, NOT_AVAILABLE}
        if len(sizes) < 2:
            return entry
    return details["breakdown"]


def build_breakdown(filename, details, used_g, breakdown_cache):
    percentages = find_percentages(filename, details, breakdown_cache)
    if not percentages:
        return None

    waste = ("support", "prime_tower", "brim")
    breakdown = {"has_breakdown": True}
    for feature in ("model", *waste):
        pct = percentages[f"{feature}_pct"]
        breakdown[f"{feature}_pct"] = round(pct, 1)
        breakdown[f"{feature}_g"] = round(used_g * pct / 100, 1)
    for unit in ("pct", "g"):
        breakdown[f"waste_total_{unit}"] = round(sum(breakdown[f"{feature}_{unit}"] for feature in waste), 1)
    return breakdown


# ---------- PRINT HISTORY ----------

def fetch_moonraker(base_url, endpoint):
    with urllib.request.urlopen(f"{base_url}/{endpoint}", timeout=READ_TIMEOUT) as response:
        answer = response.read()
    try:
        return json.loads(answer)["result"]
    except (ValueError, LookupError, TypeError):
        raise RuntimeError(f"a {base_url} non risponde Moonraker.") from None


def fetch_history_jobs(base_url):
    """Read the whole print history page by page, newest first."""
    jobs = []
    seen_ids = set()
    while True:
        page = fetch_moonraker(base_url, f"server/history/list?limit={HISTORY_PAGE_SIZE}&start={len(jobs)}")["jobs"]
        # A print that starts meanwhile shifts the pages, so records can come back twice
        new_jobs = [job for job in page if job["job_id"] not in seen_ids]
        if not new_jobs:
            return jobs
        jobs.extend(new_jobs)
        seen_ids.update(job["job_id"] for job in new_jobs)


def find_running_job_id(base_url, jobs):
    """ID of the job being printed, or of the one that has just ended: the printer closes its record a little later.

    Records left "in_progress" by a power cut do not count: the printer is then in "standby".
    """
    # The IDs always grow, while the clock of the printer can be wrong until it reaches the network
    latest = max(jobs, key=lambda job: int(job["job_id"], 16), default=None)
    if latest is None or latest.get("status") != "in_progress":
        return None
    try:
        print_stats = fetch_moonraker(base_url, "printer/objects/query?print_stats")["status"]["print_stats"]
    except (OSError, HTTPException, RuntimeError, LookupError):
        return latest["job_id"]
    if print_stats.get("state") not in ("printing", "paused", "complete", "cancelled", "error"):
        return None
    active_file = os.path.basename(print_stats.get("filename") or "")
    latest_file = os.path.basename(latest.get("filename") or "")
    return latest["job_id"] if active_file in ("", latest_file) else None


def fetch_file_sizes(base_url):
    """Sizes in bytes of the files on the printer, by path."""
    return {file["path"]: file["size"] for file in fetch_moonraker(base_url, "server/files/list?root=gcodes")}


def read_files(base_url, filenames, paths_on_printer):
    """Details of the files that are still on the printer, by their name in the history."""
    paths_by_name = {os.path.basename(path): path for path in reversed(paths_on_printer)}

    # A file moved to another folder is still known by its name
    known_paths = {
        filename: filename if filename in paths_on_printer else paths_by_name.get(os.path.basename(filename))
        for filename in filenames
    }
    found = {filename: path for filename, path in known_paths.items() if path}
    print(f"Lettura dei dettagli di {len(found)} file G-Code...")
    with ThreadPoolExecutor(max_workers=PARALLEL_FILE_READS) as pool:
        return dict(zip(found, pool.map(lambda path: read_file_details(base_url, path), found.values())))


def split_usage(filaments, used_g, used_m):
    """Split the usage in the proportions of the whole file: an interrupted job consumed only a share of it."""
    planned_g = sum(slot["planned_g"] for slot in filaments)
    slots = []
    for slot in filaments:
        share = slot["planned_g"] / planned_g if planned_g > 0 else 1 / len(filaments)
        slots.append({
            **slot,
            "used_g": round(used_g * share, 2),
            "used_m": round(used_m * share, 2),
            "pct": round(share * 100, 1),
        })
    return slots


def get_job_times(record):
    """Start and end of a job, 0 when unknown.

    A print can start before the printer knows the time: its start then comes from the end.
    """
    start_time = record.get("start_time") or 0
    end_time = record.get("end_time") or 0
    if end_time < FIRST_VALID_TIME:
        end_time = 0
    if start_time < FIRST_VALID_TIME:
        start_time = end_time - (record.get("total_duration") or 0) if end_time else 0
    return start_time, end_time


def find_resumed_jobs(records):
    """Prints resumed after a power cut or a shutdown: ID of the interrupted job by ID of the one that continues it.

    The printer opens a new record, whose time and filament include those of the interrupted job. What gives it away
    is a duration longer than the time between its start and its end.
    """
    resumed_jobs = {}
    next_start = 0
    for record, previous in zip(records, records[1:]):
        start_time, end_time = get_job_times(record)
        # A job that was never closed was over when the next one started
        end_time = end_time or next_start
        next_start = start_time

        total_duration = record.get("total_duration") or 0
        is_too_long = 0 < start_time < end_time and total_duration > end_time - start_time + RESUME_TOLERANCE_SEC
        is_same_file = record.get("filename") == previous.get("filename")
        if is_too_long and is_same_file and previous.get("status") != "completed":
            resumed_jobs[record["job_id"]] = previous["job_id"]
    return resumed_jobs


def is_same_job(known, record):
    """The ID is not enough: the IDs start again when the printer is reset."""
    if known["timestamp"] >= FIRST_VALID_TIME:
        return abs(known["timestamp"] - get_job_times(record)[0]) < 1
    return known["filename"] == (record.get("filename") or "")


def split_known_jobs(known_jobs, records):
    """Jobs of the console that are still on the printer, by ID, and those that only the console remembers."""
    records_by_id = {record["job_id"]: record for record in records}
    jobs_on_printer = {}
    archived_jobs = []
    for job in known_jobs:
        record = records_by_id.get(job["job_id"])
        if record and is_same_job(job, record):
            jobs_on_printer[job["job_id"]] = job
        else:
            archived_jobs.append(job)
    return jobs_on_printer, archived_jobs


def keep_archived_links(resumed_jobs, jobs_on_printer, archived_jobs):
    """Of a print and the one that resumes it, the printer may have lost only one.

    Without their link the time and the filament of the first would be counted twice.
    """
    archived_ids = {job["job_id"] for job in archived_jobs}
    for job_id, job in jobs_on_printer.items():
        if job["resumes"] and job["resumes"] not in jobs_on_printer:
            resumed_jobs[job_id] = job["resumes"]
        if job["resumed_by"] in archived_ids:
            resumed_jobs[job["resumed_by"]] = job_id


def choose_details(known, read):
    """What the console has read comes first: the file can have been deleted since then, or replaced by another one."""
    choices = [details for details in (known, read) if details]
    complete = [details for details in choices if details["details_version"] == DETAILS_VERSION]
    chosen = next(iter(complete + choices), {})
    return {name: chosen.get(name, unknown) for name, unknown in UNKNOWN_DETAILS.items()}


def has_excluded_objects(details, extruded_g, print_duration):
    """The history does not tell whether some objects were excluded during a print.

    Both its filament and its time are then well below the plan. One of them is not enough: the purge of the colors can be
    missing from the filament, a higher speed shortens the time.
    """
    estimated_sec = parse_time_str_to_seconds(details["time_est_str"]) or 0
    return (0 < extruded_g < details["planned_g"] * PARTIAL_PRINT_RATIO
            and print_duration < estimated_sec * PARTIAL_PRINT_RATIO)


def build_job(record, details, running_job_id, resumed_jobs, breakdown_cache):
    """Complete the details of a file with what the history tells about one of its prints."""
    job_id = record["job_id"]
    filename = record.get("filename") or ""
    start_time, end_time = get_job_times(record)

    resumed_by = next((new_id for new_id, old_id in resumed_jobs.items() if old_id == job_id), None)
    # The time and the filament of a job continued by another one are counted there
    usage = {} if resumed_by else record
    print_duration = usage.get("print_duration") or 0
    total_duration = usage.get("total_duration") or 0

    status = record.get("status") or ""
    if status == "in_progress" and job_id != running_job_id:
        status = "interrupted"

    # A print stopped before the first extrusion can log only its initial retraction
    extruded_m = max(usage.get("filament_used") or 0, 0) / 1000
    # Completed prints follow the slicer weight, the others only what was really extruded
    extruded_g = extruded_m * details["grams_per_meter"]
    is_whole = status == "completed" and not has_excluded_objects(details, extruded_g, print_duration)
    used_g = round(details["planned_g"] if is_whole and details["planned_g"] > 0 else extruded_g, 2)

    delta_pct = None
    delta_str = ""
    estimated_sec = parse_time_str_to_seconds(details["time_est_str"])
    if is_whole and print_duration > 10 and estimated_sec:
        delta_pct = (print_duration - estimated_sec) / estimated_sec * 100
        delta_str = f"{delta_pct:+.1f}%" if round(delta_pct, 1) else "0.0%"  # Never "-0.0%"

    return {
        **details,
        "job_id": job_id,
        "is_archived": False,
        "resumes": resumed_jobs.get(job_id),
        "resumed_by": resumed_by,
        "filename": filename,
        "file_exists": record.get("exists") is not False,
        "project_name": get_project_name(filename),
        "status": status,
        "status_group": get_status_group(status),
        "status_label": get_status_label(status),
        "timestamp": start_time,
        "start_time": format_timestamp(start_time),
        "end_time": format_timestamp(end_time),
        "print_duration": print_duration,
        "print_duration_str": format_duration(print_duration),
        "total_duration": total_duration,
        "total_duration_str": format_duration(total_duration),
        "delta_pct": delta_pct,
        "delta_str": delta_str,
        "filament_m": round(extruded_m, 2),
        "filament_g": used_g,
        # A record without end time was never closed: its zeros are missing data, not real values
        "usage_recorded": used_g > 0 or print_duration > 0 or (usage.get("end_time") or 0) > 0,
        "filaments": split_usage(details["filaments"], used_g, extruded_m),
        "breakdown": build_breakdown(filename, details, used_g, breakdown_cache),
    }


def build_archived_job(known, file_sizes, breakdown_cache):
    """A job that the printer no longer has in its history. Its file may still be there."""
    status = "interrupted" if known["status"] == "in_progress" else known["status"]  # Nobody can tell how it ended
    size = file_sizes.get(known["filename"])
    return {
        **known,
        "is_archived": True,
        "project_name": get_project_name(known["filename"]),
        # Another file can have the same name
        "file_exists": size is not None and known["file_size_mb"] in (NOT_AVAILABLE, format_megabytes(size)),
        "status": status,
        "status_group": get_status_group(status),
        "status_label": get_status_label(status),
        "breakdown": build_breakdown(known["filename"], known, known["filament_g"], breakdown_cache),
    }


def fetch_printer_history(ip, port, limit=0):
    """Jobs of the printer, and those that only the console remembers, newest first. limit=0 returns all of them."""
    base_url = f"http://{ip}:{port}"
    print(f"Lettura dello storico da {ip}:{port}...")
    # All of it, even with a limit: the jobs of the console that are not there are taken for archived ones
    records = fetch_history_jobs(base_url)
    known_jobs, archived_jobs = split_known_jobs(load_known_jobs(), records)
    print(f"Lavori nello storico: {len(records)}, solo nell'archivio della console: {len(archived_jobs)}")

    running_job_id = find_running_job_id(base_url, records)
    resumed_jobs = find_resumed_jobs(records)
    keep_archived_links(resumed_jobs, known_jobs, archived_jobs)

    entries = [(get_job_times(record)[0], record, known_jobs.get(record["job_id"])) for record in records]
    entries += [(job["timestamp"], None, job) for job in archived_jobs]
    entries.sort(key=lambda entry: entry[0], reverse=True)
    if limit > 0:
        entries = entries[:limit]

    file_sizes = fetch_file_sizes(base_url)
    files = read_files(base_url, {
        record["filename"]
        for _, record, known in entries
        if record and record.get("filename") and not (known and known["details_version"] == DETAILS_VERSION)
    }, file_sizes)

    breakdown_cache = read_console_file("feature_breakdown_cache.json", dict)
    jobs = []
    for _, record, known in entries:
        if record:
            details = choose_details(known, files.get(record.get("filename")))
            jobs.append(build_job(record, details, running_job_id, resumed_jobs, breakdown_cache))
        else:
            jobs.append(build_archived_job(known, file_sizes, breakdown_cache))
    for number, job in enumerate(jobs):
        job["key"] = str(number)  # For the page: an archived job can have the same ID of another one
    return jobs


# ---------- REPORT ----------

def read_page_file(name):
    with open(os.path.join(PAGE_DIR, name), encoding="utf-8") as f:
        return f.read()


def load_page():
    """The page of the console with its styles and scripts inside, so that the report is a single file."""
    page = read_page_file("index.html")
    if page.count(PAGE_DATA_MARKER) != 1:
        raise RuntimeError(f'"{PAGE_DATA_MARKER}" deve comparire una volta sola in index.html.')
    page = PAGE_STYLE.sub(lambda link: f"<style>\n{read_page_file(link[1])}</style>", page)
    return PAGE_SCRIPT.sub(lambda script: f"<script>\n{read_page_file(script[1])}</script>", page)


def write_report(page, report, output_path):
    # Escaped: a "</script>" in the name of a file would end the script of the page
    data = json.dumps(report).replace("<", "\\u003c")
    with open(output_path, "w", encoding="utf-8", newline="\n") as f:
        f.write(page.replace(PAGE_DATA_MARKER, f"const report = {data};"))


def main():
    parser = argparse.ArgumentParser(description="Genera il report HTML dello storico stampe della SparkX i7.")
    parser.add_argument("--ip", help="indirizzo della stampante (se manca viene cercata nella rete locale)")
    parser.add_argument("--port", type=int, help="porta di Moonraker (se manca vale quella della console)")
    parser.add_argument("--limit", type=int, default=0, help="numero massimo di lavori nel report (0 = tutti)")
    parser.add_argument("--output", default="printer_history.html", help="file HTML da scrivere")
    parser.add_argument("--open", action="store_true", help="apre il report nel browser")
    args = parser.parse_args()

    output_path = Path(args.output).resolve()
    settings = {**DEFAULT_SETTINGS, **read_console_file("appsettings.json", dict)}
    port = args.port or settings["PrinterPort"]
    try:
        page = load_page()
        printer_ip = args.ip or discover_printer_ip(settings["PrinterIp"], port)
        jobs = fetch_printer_history(printer_ip, port, args.limit)
        save_cached_ip(printer_ip)
        report = {
            "createdAt": int(time.time()),
            "printerIp": printer_ip,
            "printerPort": port,
            "costPerKg": settings["CostPerKg"],
            "filamentPrices": settings["FilamentPrices"] or {},
            "jobs": jobs,
        }
        write_report(page, report, output_path)
    except (OSError, HTTPException, RuntimeError) as error:
        sys.exit(f"Report non generato: {error}")

    print(f"Report salvato in {output_path}")
    if args.open:
        webbrowser.open(output_path.as_uri())


if __name__ == "__main__":
    main()
