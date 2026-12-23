"""The prints that the simulated printer makes up: filaments, sliced files, and more than a year of history.

The objects are the solids of models/build_models.py. What a print weighs and how long it takes comes from their measures,
in models/measures.json, reckoned as a slicer does: walls, infill, and what does not end up in the object.
"""
import base64
import json
import math
import random
from dataclasses import dataclass, field
from datetime import datetime, timedelta
from pathlib import Path

FOLDER = Path(__file__).resolve().parent
MEASURES = json.loads((FOLDER / "models" / "measures.json").read_text(encoding="utf-8"))

SLOT_COUNT = 4
LINE_WIDTH = 0.45  # mm
FIRST_LAYER = 0.2  # mm
SECONDS_PER_LAYER = 2.5  # To move away, cool down and start the next one
FILAMENT_SECTION = math.pi * 1.75 ** 2 / 4  # mm²
DENSITIES = {"PLA": 1.24, "PETG": 1.27, "TPU": 1.21}  # g/cm³


@dataclass(frozen=True)
class Filament:
    """A spool loaded in a slot of the printer."""
    name: str
    color: str
    slot: int
    material: str = "PLA"
    nozzle: int = 220
    bed: int = 60

    @property
    def grams_per_meter(self):
        return FILAMENT_SECTION * DENSITIES[self.material]

    @property
    def label(self):
        """As the console tells it apart from the others."""
        return f"{self.name} {self.color}"


@dataclass
class Model:
    """A sliced file: what the slicer writes in its G-code."""
    key: str  # In measures.json
    name: str
    filaments: list  # Pairs of filament and share of the object
    flow: float = 8.0  # mm³/s, on average
    layer: float = 0.2
    infill: int = 15
    pattern: str = "grid"
    walls: int = 2
    support: str = ""
    brim: str = "auto_brim"
    ironing: str = "no ironing"
    profile: str = "0.20mm Standard @SPARKX i7 0.4"
    waste: dict = field(default_factory=dict)  # Shares of support, tower and brim
    weight: int = 6  # How often it is printed
    is_deleted: bool = False  # The file is no longer on the printer
    picture: str = ""  # In thumbnails and camera

    @property
    def height(self):
        return MEASURES[self.key]["size_mm"][2]

    @property
    def layers(self):
        return round((self.height - FIRST_LAYER) / self.layer) + 1

    @property
    def extruded(self):
        """Everything that leaves the nozzle, in mm³."""
        volume = MEASURES[self.key]["volume_mm3"]
        shell = min(volume, MEASURES[self.key]["area_mm2"] * self.walls * LINE_WIDTH)
        return (shell + (volume - shell) * self.infill / 100) / (1 - sum(self.waste.values()))

    @property
    def usage(self):
        """Pairs of filament and grams."""
        return [
            (filament, round(self.extruded * share / 1000 * DENSITIES[filament.material], 2))
            for filament, share in self.filaments
        ]

    @property
    def millimeters(self):
        return sum(grams / filament.grams_per_meter * 1000 for filament, grams in self.usage)

    @property
    def seconds(self):
        """The estimate of the slicer."""
        return round(self.extruded / self.flow + self.layers * SECONDS_PER_LAYER)

    @property
    def path(self):
        hours, minutes = divmod(round(self.seconds / 60), 60)
        duration = f"{hours}h{minutes}m" if hours else f"{minutes}m"
        return f"{self.name}_{self.filaments[0][0].material}_{duration}.gcode"


# ---------- Filaments and files ----------

TEAL = Filament("Hyper PLA", "#14B8A6", 0)
WHITE = Filament("Hyper PLA", "#F1F5F9", 1)
ORANGE = Filament("Hyper PLA", "#F97316", 2)
PINK = Filament("Hyper PLA", "#EC4899", 0)
BLACK = Filament("Hyper PLA", "#1E293B", 3)
TERRACOTTA = Filament("PLA Matte", "#C2683C", 3, nozzle=215)
GREEN = Filament("PLA Matte", "#22C55E", 1, nozzle=215)
YELLOW = Filament("PLA Silk", "#FACC15", 2, nozzle=225)
VIOLET = Filament("PLA Silk", "#6D4AA5", 3, nozzle=225)
BLUE = Filament("PETG", "#2563EB", 0, material="PETG", nozzle=245, bed=70)
SLATE = Filament("PETG", "#475569", 1, material="PETG", nozzle=245, bed=70)
RED = Filament("PETG", "#DC2626", 2, material="PETG", nozzle=245, bed=70)
SKY = Filament("TPU 95A", "#0EA5E9", 3, material="TPU", nozzle=228, bed=45)

FINE = "0.12mm Fine @SPARKX i7 0.4"
DRAFT = "0.28mm Draft @SPARKX i7 0.4"
STRONG = "0.20mm Strength @SPARKX i7 0.4"

MODELS = {
    "vaso": Model("vaso", "Vaso a spirale", [(TEAL, 1)], infill=0, walls=1, brim="no_brim", weight=9),
    "vaso_bozza": Model(
        "vaso", "Vaso a spirale", [(ORANGE, 1)], flow=10.5, layer=0.28, infill=0, walls=1, brim="outer_only", profile=DRAFT,
        waste={"brim": 0.02}, weight=4),
    "luna": Model(
        "luna", "Lampada luna", [(WHITE, 1)], flow=5.0, layer=0.12, infill=10, pattern="gyroid", support="tree(auto)",
        profile=FINE, waste={"support": 0.09, "brim": 0.01}, weight=4),
    "sottovaso": Model("sottovaso", "Sottovaso", [(TERRACOTTA, 1)], walls=3, waste={"brim": 0.02}, weight=7),
    "ciotola": Model(
        "ciotola", "Ciotola svuotatasche", [(ORANGE, 1)], infill=20, pattern="gyroid", ironing="top", weight=6),
    "scatola": Model(
        "scatola", "Scatola con coperchio", [(BLUE, 1)], walls=3, brim="outer_only", waste={"brim": 0.03}, weight=6),
    "supporto": Model(
        "supporto", "Supporto telefono", [(PINK, 1)], infill=25, support="tree(auto)", waste={"support": 0.14}, weight=8),
    "supporto_petg": Model(
        "supporto", "Supporto telefono", [(SLATE, 1)], flow=7.0, infill=35, walls=3, support="tree(auto)", profile=STRONG,
        waste={"support": 0.13}, weight=3),
    "ingranaggio": Model(
        "ingranaggio", "Ingranaggio 24 denti", [(GREEN, 1)], flow=7.0, infill=40, pattern="cubic", walls=4, brim="no_brim",
        weight=9),
    "puzzle": Model(
        "puzzle", "Puzzle bicolore", [(YELLOW, 5 / 9), (VIOLET, 4 / 9)], flow=5.5, waste={"tower": 0.18, "brim": 0.01}, weight=4),
    "organizer": Model("organizer", "Organizer cassetto", [(SLATE, 1)], walls=3, weight=5),
    "portapenne": Model("portapenne", "Portapenne", [(PINK, 1)], infill=10, weight=7),
    "gancio": Model("gancio", "Gancio da parete", [(SLATE, 1)], flow=6.5, infill=60, walls=5, brim="no_brim", weight=9),
    "fermacavi": Model("fermacavi", "Fermacavi scrivania", [(GREEN, 1)], flow=6.5, weight=9),
    "cubo": Model("cubo", "Cubo di calibrazione", [(WHITE, 1)], flow=5.0, brim="no_brim", weight=7),
    "fermaporta": Model(
        "fermaporta", "Fermaporta", [(SKY, 1)], flow=3.2, infill=20, pattern="gyroid", walls=3, brim="no_brim", weight=4),
    "staffa": Model("staffa", "Staffa rinforzata", [(RED, 1)], flow=7.0, infill=40, pattern="gyroid", walls=4, profile=STRONG, weight=7),
    "portachiavi": Model(
        "portachiavi", "Portachiavi", [(BLACK, 0.92), (TEAL, 0.08)], flow=4.5, infill=100, waste={"tower": 0.12}, weight=8),
    "portapenne_vecchio": Model("portapenne", "Portapenne", [(TEAL, 1)], infill=20, walls=3, weight=3, is_deleted=True),
}
for name, sliced in MODELS.items():
    sliced.picture = name


# ---------- G-code ----------

class GcodeFile:
    """A G-code as large as it has to be, without keeping it all in memory: a start, a piece that repeats, and an end."""

    def __init__(self, head, pattern, repeats, tail):
        self.head, self.pattern, self.repeats, self.tail = head, pattern, repeats, tail
        self.size = len(head) + len(pattern) * repeats + len(tail)

    def _piece_at(self, position):
        if position < len(self.head):
            return self.head[position:]
        position -= len(self.head)
        middle = len(self.pattern) * self.repeats
        if position < middle:
            return self.pattern[position % len(self.pattern):]
        return self.tail[position - middle:]

    def read(self, first, last):
        """The bytes from first to last, the last one included, in pieces."""
        last = min(last, self.size - 1)
        while first <= last:
            piece = self._piece_at(first)[:last - first + 1]
            yield piece
            first += len(piece)


def slicer_time(seconds):
    hours, rest = divmod(int(seconds), 3600)
    minutes, seconds = divmod(rest, 60)
    days, hours = divmod(hours, 24)
    parts = [(days, "d"), (hours, "h"), (minutes, "m"), (seconds, "s")]
    return " ".join(f"{value}{unit}" for value, unit in parts if value) or "0s"


def build_gcode(model):
    """A G-code like those of Creality Print, with the shares of object, supports, tower and brim that the model asks for."""
    head = [
        "; HEADER_BLOCK_START",
        "; generated by Creality_Print V7.3.2.6412 on 2026-12-21 at 05:42:19",
        f"; total layer number: {model.layers}",
        f"; max_z_height: {model.height:.2f}",
        "; HEADER_BLOCK_END",
        "",
    ]
    picture = FOLDER / "thumbnails" / f"{model.picture}.png"
    if picture.exists():
        text = base64.b64encode(picture.read_bytes()).decode()
        head += ["; THUMBNAIL_BLOCK_START", f"; thumbnail begin 300x300 {len(text)}"]
        head += [f"; {text[i:i + 78]}" for i in range(0, len(text), 78)]
        head += ["; thumbnail end", "; THUMBNAIL_BLOCK_END"]
    head += ["", "M83", "G90", ""]

    features = {
        "Outer wall": 1 - sum(model.waste.values()),
        "Support": model.waste.get("support", 0),
        "Prime tower": model.waste.get("tower", 0),
        "Brim": model.waste.get("brim", 0),
    }
    moves = []
    for name, share in features.items():
        count = round(3000 * share)
        if count:
            moves.append(f";TYPE:{name}")
            moves += [f"G1 X{100 + i % 57}.123 Y{90 + i % 41}.456 E0.12500" for i in range(count)]
    pattern = ("\n".join(moves) + "\n").encode()

    # An array for every setting of the filaments, with a value for each slot
    slots = [None] * SLOT_COUNT
    grams = [0.0] * SLOT_COUNT
    for filament, weight in model.usage:
        slots[filament.slot], grams[filament.slot] = filament, weight
    shown = [slot or WHITE for slot in slots]
    changes = model.layers // 3 * (len(model.filaments) - 1)
    lengths = [weight / filament.grams_per_meter * 1000 for filament, weight in zip(shown, grams)]
    names = ";".join(f'"{filament.name} @SPARKX i7 0.4 nozzle"' for filament in shown)
    nozzles = ",".join(str(filament.nozzle) for filament in shown)
    beds = ",".join(str(filament.bed) for filament in shown)
    settings = {
        "filament used [mm]": ", ".join(f"{length:.2f}" for length in lengths),
        "filament used [g]": ", ".join(f"{weight:.2f}" for weight in grams),
        "filament cost": ", ".join(f"{weight * 0.02:.2f}" for weight in grams),
        "total filament used [g]": f"{sum(grams):.2f}",
        "total filament cost": f"{sum(grams) * 0.02:.2f}",
        "total filament change": str(changes),
        "estimated printing time (normal mode)": slicer_time(model.seconds),
        "filament_type": ";".join(filament.material for filament in shown),
        "filament_settings_id": names,
        "filament_colour": ";".join(slot.color if slot else "#FFFFFF" for slot in slots),
        "print_settings_id": model.profile,
        "printer_settings_id": "SPARKX i7 0.4 nozzle",
        "nozzle_diameter": "0.4",
        "layer_height": f"{model.layer}",
        "initial_layer_print_height": f"{FIRST_LAYER}",
        "sparse_infill_density": f"{model.infill}%",
        "sparse_infill_pattern": model.pattern,
        "wall_loops": str(model.walls),
        "outer_wall_speed": "200",
        "inner_wall_speed": "300",
        "sparse_infill_speed": "270",
        "travel_speed": "500",
        "seam_position": "aligned",
        "fan_max_speed": ",".join(["100"] * SLOT_COUNT),
        "nozzle_temperature": nozzles,
        "nozzle_temperature_initial_layer": nozzles,
        "curr_bed_type": "Textured PEI Plate",
        "textured_plate_temp": beds,
        "textured_plate_temp_initial_layer": beds,
        "ironing_type": model.ironing,
        "brim_type": model.brim,
        "brim_width": "5" if model.brim != "no_brim" else "0",
        "enable_support": "1" if model.support else "0",
        "support_type": model.support or "tree(auto)",
        "enable_prime_tower": "1" if "tower" in model.waste else "0",
    }
    tail = ["", "; CONFIG_BLOCK_START"] + [f"; {key} = {value}" for key, value in settings.items()] + ["; CONFIG_BLOCK_END", ""]

    head_bytes, tail_bytes = "\n".join(head).encode(), "\n".join(tail).encode()
    size = 1024 * 1024 * (0.4 + model.extruded / 1000 * 0.07 + model.layers * 0.004)
    return GcodeFile(head_bytes, pattern, max(1, round((size - len(head_bytes) - len(tail_bytes)) / len(pattern))), tail_bytes)


# ---------- History ----------

OUTCOMES = ["completed"] * 85 + ["cancelled"] * 10 + ["error"] * 4 + ["klippy_shutdown"]

# The last days are always the same, and the prints of the ones before are made up: days ago, start, model and outcome
LAST_DAYS = [
    (4, "09:10", "portapenne", "completed"), (4, "15:20", "ingranaggio", "completed"),
    (3, "08:45", "scatola", "completed"), (3, "18:20", "gancio", "completed"),
    (2, "09:30", "puzzle", "completed"), (2, "14:40", "fermacavi", "cancelled"), (2, "15:05", "fermacavi", "completed"),
    (2, "17:30", "ciotola", "completed"),
    (1, "08:50", "staffa", "completed"), (1, "11:15", "portachiavi", "completed"), (1, "14:05", "vaso", "completed"),
]


def add_files(printer):
    for model in MODELS.values():
        if not model.is_deleted:
            printer.add_file(model.path, build_gcode(model), model)


def prints_of_a_day(day, rng):
    """More on a weekend and in winter, none in the middle of August."""
    if day.month == 8 and 8 <= day.day <= 23:
        return 0
    winter = 0.5 + 0.5 * math.cos(math.tau * (day.timetuple().tm_yday - 15) / 365)
    average = (1.15 if day.weekday() >= 5 else 0.55) * (0.6 + 0.8 * winter)
    count, chance = 0, math.exp(-average)
    left = rng.random() - chance
    while left > 0 and count < 4:
        count += 1
        chance *= average / count
        left -= chance
    return count


def fill_history(printer, until, days=400, seed=7):
    """Prints made up from some days ago to a moment, that is in seconds since 1970."""
    rng = random.Random(seed)
    end = datetime.fromtimestamp(until)
    today = end.replace(hour=0, minute=0, second=0, microsecond=0)
    keys = list(MODELS)
    free_from = today - timedelta(days=days)

    def add(model, start, status):
        """Adds a print, unless it would not have ended yet: tells when the printer is free again."""
        share = 1.0 if status == "completed" else rng.uniform(0.02, 0.6)
        seconds = model.seconds * share * rng.uniform(0.96, 1.12)
        pause = rng.uniform(240, 400)
        finish = start + timedelta(seconds=seconds + pause)
        if finish < end:
            printer.add_job(model.path, start.timestamp(), seconds, model.millimeters * share, status, pause)
        return finish

    for days_ago in range(days, LAST_DAYS[0][0], -1):
        day = today - timedelta(days=days_ago)
        clock = day + timedelta(hours=rng.uniform(7.5, 18))
        weights = [0 if model.is_deleted and days_ago < days * 0.6 else model.weight for model in MODELS.values()]
        for _ in range(prints_of_a_day(day, rng)):
            start = max(clock, free_from + timedelta(minutes=rng.uniform(6, 40)))
            free_from = add(MODELS[rng.choices(keys, weights)[0]], start, rng.choice(OUTCOMES))
            clock = free_from + timedelta(minutes=rng.uniform(10, 200))
    for days_ago, clock, key, status in LAST_DAYS:
        hour, minute = map(int, clock.split(":"))
        start = today - timedelta(days=days_ago) + timedelta(hours=hour, minutes=minute, seconds=rng.uniform(0, 59))
        free_from = add(MODELS[key], max(start, free_from + timedelta(minutes=5)), status)


def start_model(printer, key, progress=0.0, pace=1.04):
    """Starts one of the models, already printed up to a share. The pace is how much longer than its estimate it takes."""
    model = MODELS[key]
    planned = model.seconds * pace
    return printer.start_print(
        model.path, planned, model.millimeters, model.layers, elapsed=planned * progress, layer_height=model.layer, picture=model.picture)


# ---------- What the console remembers ----------

NOTES = [
    ("vaso", "completed", "Riuscito al primo colpo: piatto lavato e ventola al 100%."),
    ("luna", "completed", "Con il layer da 0,12 i crateri si vedono molto meglio. Supporti facili da togliere."),
    ("staffa", "completed", "Regge bene la mensola del garage: quattro pareti sono abbastanza."),
    ("puzzle", "completed", "Cambi di colore puliti, ma la torre pesa quasi quanto due tessere."),
    ("fermacavi", "cancelled", "Staccato a metà: la prossima volta aggiungere il brim."),
]

SPOOLS = [(TEAL, 610), (WHITE, 540), (PINK, 385), (SLATE, 290), (BLUE, 68), (RED, 720), (GREEN, 455)]  # Grams left

MAINTENANCE = [  # Task, hours between a time and the next one, hours since the last one
    ("Pulizia di ugello ed estrusore", 100, 104),
    ("Olio sulla guida X e sulle barre Y", 200, 131),
    ("Pulizia delle ventole", 200, 88),
    ("Controllo della tensione delle cinghie", 300, 172),
    ("Grasso sulle due viti Z", 500, 236),
]


def moment_when(jobs, amount_of, wanted, may_exceed=False):
    """Going back from the newest job, the moment from which their amounts make the wanted one, or a little less."""
    total = 0.0
    moment = jobs[0]["start_time"]
    for job in jobs:
        amount = amount_of(job)
        if total >= wanted or (total + amount > wanted and not may_exceed):
            break
        total += amount
        moment = job["start_time"]
    return moment - 1800


def console_data(printer):
    """The files of a console in use for some time, with what each one contains."""
    models = {model.path: model for model in MODELS.values()}
    ended = [job for job in printer.jobs if job["status"] != "in_progress"]

    def grams_of(filament):
        def used(job):
            model = models[job["filename"]]
            planned = dict(model.usage).get(filament, 0.0)
            return planned * job["filament_used"] / model.millimeters
        return used

    def hours_of(job):
        return job["print_duration"] / 3600

    notes = []
    for key, status, text in NOTES:
        job = next((job for job in ended if job["filename"] == MODELS[key].path and job["status"] == status), None)
        if job:
            notes.append({"job_id": job["job_id"], "filename": job["filename"], "timestamp": job["start_time"], "note": text})
    return {
        "appsettings.json": {
            "PrinterIp": printer.host, "PrinterPort": printer.port, "CostPerKg": 20,
            "FilamentPrices": {"PLA Silk": 26, "PETG": 22, "TPU 95A": 34},
        },
        "job_notes.json": notes,
        "spools.json": [
            {"filament": filament.label, "grams": 1000, "since": moment_when(ended, grams_of(filament), 1000 - left)}
            for filament, left in SPOOLS
        ],
        "maintenance.json": [
            {"name": name, "every_hours": every, "done_at": moment_when(ended, hours_of, since, True), "deleted_hours": 0}
            for name, every, since in MAINTENANCE
        ],
    }
