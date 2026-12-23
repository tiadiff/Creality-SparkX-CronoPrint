"""A printer that is not there: it answers like Moonraker, so that the console can be tried without a real one.

    python demo/simulated_printer.py                          the printer alone, until Ctrl+C
    python demo/simulated_printer.py --console <program>      with a console that knows only this printer

It listens on 127.0.0.77, an address of this PC only, on ports that no real printer uses: a console connected to it never
finds the real one, not even when it searches the network. It needs nothing but Python.
"""
import argparse
import json
import math
import os
import random
import shutil
import subprocess
import sys
import threading
import time
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from urllib.parse import parse_qs, unquote, urlsplit

import demo_prints

FOLDER = Path(__file__).resolve().parent
DATA_FOLDER = FOLDER / "data"  # Of the console of the demo: made again at every start, and ignored by Git
CAMERA_FOLDER = FOLDER / "camera"
CAMERA_FRAMES = [0.08, 0.25, 0.42, 0.58, 0.75, 0.92]  # Shares of the print in the pictures. One more shows it finished

SECONDS_BETWEEN_PRINTS = 45

CAMERA_PAGE = """<!doctype html>
<html lang="it">
<head>
<meta charset="utf-8">
<title>Telecamera simulata</title>
<style>
html, body { margin: 0; height: 100%; background: #1a1f28; overflow: hidden; }
img { width: 100%; height: 100%; object-fit: cover; display: block; }
</style>
</head>
<body>
<img id="view" src="frame" alt="">
<script>
setInterval(() => {
    const next = new Image();
    next.onload = () => { document.getElementById('view').src = next.src; };
    next.src = 'frame?' + Date.now();
}, 3000);
</script>
</body>
</html>
"""


class SimulatedPrinter:
    """State of the printer: the commands below change it, and the requests of the console read it."""

    def __init__(self, host="127.0.0.77", port=17125, camera_port=8000, speed=1.0):
        self.host, self.port, self.camera_port = host, port, camera_port
        self.speed = speed  # Seconds of print in a second
        self.lock = threading.RLock()
        self.jobs = []  # Newest first
        self.files = {}
        self.models = {}  # Of the files, to print them again
        self.live = None  # The print in progress
        self.idle_state = "standby"
        self.last_picture = None
        self.next_id = 1
        self._servers = []

        # For the tests: what the console has asked, and what may go wrong
        self.requests = []
        self.started = []
        self.obeys = False  # A reprint asked by the console really starts
        self.is_down = False  # Closes the connections without an answer
        self.is_camera_down = False
        self.refuses_prints = False
        self.history_delay = 0  # Seconds before the history knows that a print has ended

    # ---------- History ----------

    def add_file(self, path, gcode, model=None):
        self.files[path] = gcode
        self.models[path] = model

    def add_job(self, path, start, print_seconds, millimeters, status="completed", pause=300, job_id=None):
        """Adds a print that has ended. The start is in seconds since 1970."""
        total = print_seconds + pause
        job = {
            "job_id": job_id or f"{self.next_id:06X}",
            "exists": path in self.files,
            "end_time": start + total,
            "filament_used": millimeters,
            "filename": path,
            "print_duration": print_seconds,
            "status": status,
            "start_time": start,
            "total_duration": total,
        }
        self.next_id += 1
        with self.lock:
            self.jobs.insert(0, job)
        return job

    # ---------- Print in progress ----------

    def start_print(self, path, planned_seconds, planned_millimeters, layers, elapsed=0.0, pause=300, layer_height=0.2, picture=None):
        """
        Starts a print, or finds it already started: elapsed are the seconds of print behind it. When its hours take minutes
        it seems to have started before, or they would not fit between its start and its end.
        """
        now = time.time()
        end = now + (planned_seconds - elapsed) / self.speed
        job = {
            "job_id": f"{self.next_id:06X}", "exists": True, "end_time": None, "filament_used": 0.0, "filename": path,
            "print_duration": 0.0, "status": "in_progress", "start_time": end - planned_seconds - pause, "total_duration": 0.0,
        }
        self.next_id += 1
        with self.lock:
            self.live = {
                "path": path, "planned_seconds": planned_seconds, "planned_mm": planned_millimeters, "layers": layers,
                "layer_height": layer_height, "elapsed": elapsed, "since": now, "state": "printing", "job": job,
                "filament_factor": 1.0, "picture": picture,
            }
            self.jobs.insert(0, job)
        return job

    def _elapsed(self, live):
        running = (time.time() - live["since"]) * self.speed if live["state"] == "printing" else 0.0
        return live["elapsed"] + running

    def pause_print(self):
        with self.lock:
            self.live["elapsed"] = self._elapsed(self.live)
            self.live["state"] = "paused"

    def resume_print(self):
        with self.lock:
            self.live["since"] = time.time()
            self.live["state"] = "printing"

    def jump_to(self, elapsed):
        """Takes the print in progress to another moment. Its start moves with it."""
        with self.lock:
            live = self.live
            live["job"]["start_time"] -= elapsed - self._elapsed(live)
            live["elapsed"] = elapsed
            live["since"] = time.time()

    def finish_print(self, status="completed"):
        with self.lock:
            live = self.live
            elapsed = self._elapsed(live)
            self.live = None
            self.idle_state = {"completed": "complete", "cancelled": "cancelled", "error": "error"}.get(status, "standby")
            self.last_picture = live["picture"]

            def close_job():
                job = live["job"]
                job.update(
                    status=status, end_time=time.time(), print_duration=elapsed,
                    total_duration=time.time() - job["start_time"], filament_used=self._used_mm(live, elapsed))

            if self.history_delay:
                threading.Timer(self.history_delay, close_job).start()
            else:
                close_job()

    @staticmethod
    def _progress(live, elapsed):
        return min(1.0, elapsed / live["planned_seconds"])

    def _used_mm(self, live, elapsed):
        return self._progress(live, elapsed) * live["planned_mm"] * live["filament_factor"]

    def is_finished(self):
        with self.lock:
            return self.live is not None and self._elapsed(self.live) >= self.live["planned_seconds"]

    def objects(self):
        """The objects of Klipper that the console reads."""
        with self.lock:
            live = self.live
            if live is None:
                return {
                    "print_stats": {
                        "state": self.idle_state, "filename": "", "print_duration": 0.0, "filament_used": 0.0,
                        "z_pos": 0.0, "info": {"current_layer": None, "total_layer": None}},
                    "extruder": {"temperature": 24.6, "target": 0.0},
                    "heater_bed": {"temperature": 23.9, "target": 0.0},
                    "virtual_sdcard": {"progress": 0.0, "is_active": False, "file_path": None},
                    "idle_timeout": {"state": "Idle", "printing_time": 0.0},
                    "display_status": {"progress": 0.0},
                }

            elapsed = self._elapsed(live)
            progress = self._progress(live, elapsed)
            layer = max(1, round(progress * live["layers"]))
            model = self.models.get(live["path"])
            filament = model.filaments[0][0] if model else demo_prints.WHITE
            wave = math.sin(time.time() / 7)  # A heater is never still
            return {
                "print_stats": {
                    "state": live["state"], "filename": live["path"], "print_duration": elapsed,
                    "filament_used": self._used_mm(live, elapsed), "z_pos": layer * live["layer_height"],
                    "info": {"current_layer": layer, "total_layer": live["layers"]}},
                "extruder": {"temperature": filament.nozzle + 0.3 * wave, "target": float(filament.nozzle)},
                "heater_bed": {"temperature": filament.bed + 0.1 * wave, "target": float(filament.bed)},
                "virtual_sdcard": {
                    "progress": progress, "is_active": live["state"] == "printing",
                    "file_path": f"/usr/data/printer_data/gcodes/{live['path']}"},
                "idle_timeout": {"state": "Printing", "printing_time": elapsed},
                "display_status": {"progress": progress},
            }

    def camera_picture(self):
        """The print as far as it has got, the last one when it has ended, or an empty plate."""
        with self.lock:
            name, frame = "empty", None
            if self.live and self.live["picture"]:
                progress = self._progress(self.live, self._elapsed(self.live))
                name, frame = self.live["picture"], max(0, sum(share <= progress + 0.04 for share in CAMERA_FRAMES) - 1)
            elif self.last_picture:
                name, frame = self.last_picture, len(CAMERA_FRAMES)
        file = CAMERA_FOLDER / (f"{name}.webp" if frame is None else f"{name}_{frame}.webp")
        return file.read_bytes() if file.exists() else b""

    def ask_to_print(self, path):
        """A print asked by the console: what is wrong with it, or None when it starts."""
        self.started.append(path)
        if self.refuses_prints or self.live is not None:
            return "SD busy"
        if path not in self.files:
            return "Unable to open file"
        if self.obeys:
            key = next(key for key, model in demo_prints.MODELS.items() if model.path == path)
            demo_prints.start_model(self, key)
        return None

    # ---------- Server ----------

    def start(self):
        self.is_down = False
        for port, handler in ((self.port, ApiHandler), (self.camera_port, CameraHandler)):
            server = PrinterServer((self.host, port), handler)
            server.printer = self
            threading.Thread(target=server.serve_forever, name=f"simulated-printer-{port}", daemon=True).start()
            self._servers.append(server)
        self.port, self.camera_port = (server.server_address[1] for server in self._servers)  # Port 0 takes a free one

    def stop(self):
        self.is_down = True  # Or the connections still open would go on answering
        for server in self._servers:
            server.shutdown()
            server.server_close()
        self._servers = []


class PrinterServer(ThreadingHTTPServer):
    daemon_threads = True
    allow_reuse_address = False  # On Windows two printers could share the port, and answer in turn

    def handle_error(self, request, client_address):
        pass  # The console has closed the connection


class BaseHandler(BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"

    def log_message(self, *args):
        pass

    def send_content(self, content, content_type, status=200):
        self.send_response(status)
        self.send_header("Content-Type", content_type)
        self.send_header("Content-Length", str(len(content)))
        self.end_headers()
        self.wfile.write(content)

    def send_json(self, value, status=200):
        self.send_content(json.dumps(value).encode(), "application/json", status)

    def send_error_message(self, code, message):
        self.send_json({"error": {"code": code, "message": message}}, code)


class CameraHandler(BaseHandler):
    def do_GET(self):
        printer = self.server.printer
        if printer.is_camera_down:
            self.close_connection = True
        elif urlsplit(self.path).path == "/frame":
            self.send_content(printer.camera_picture(), "image/webp")
        else:
            self.send_content(CAMERA_PAGE.encode(), "text/html; charset=utf-8")


class ApiHandler(BaseHandler):
    def is_dropped(self):
        printer = self.server.printer
        printer.requests.append((time.time(), self.command, self.path))
        self.close_connection = self.close_connection or printer.is_down
        return printer.is_down

    def do_GET(self):
        if self.is_dropped():
            return
        printer = self.server.printer
        url = urlsplit(self.path)
        query = parse_qs(url.query, keep_blank_values=True)

        if url.path == "/server/info":
            self.send_json({"result": {"klippy_connected": True, "klippy_state": "ready"}})
        elif url.path == "/server/history/list":
            limit, start = int(query["limit"][0]), int(query["start"][0])
            with printer.lock:
                page = [dict(job) for job in printer.jobs[start:start + limit]]
            self.send_json({"result": {"count": len(printer.jobs), "jobs": page}})
        elif url.path == "/printer/objects/query":
            objects = printer.objects()
            status = {name: objects[name] for name in query if name in objects}
            self.send_json({"result": {"eventtime": time.time(), "status": status}})
        elif url.path == "/server/files/list":
            files = [{"path": path, "size": gcode.size, "modified": 0} for path, gcode in printer.files.items()]
            self.send_json({"result": files})
        elif url.path.startswith("/server/files/gcodes/"):
            self.send_file(printer.files.get(unquote(url.path.removeprefix("/server/files/gcodes/"))))
        else:
            self.send_error_message(404, "Not Found")

    def send_file(self, gcode):
        if gcode is None:
            self.send_error_message(404, "File does not exist")
            return
        first, last = 0, gcode.size - 1
        wanted = self.headers.get("Range")
        if wanted:
            first_text, last_text = wanted.removeprefix("bytes=").split("-")
            first, last = int(first_text), min(int(last_text or last), last)
        self.send_response(206 if wanted else 200)
        self.send_header("Content-Type", "text/plain")
        self.send_header("Content-Length", str(last - first + 1))
        if wanted:
            self.send_header("Content-Range", f"bytes {first}-{last}/{gcode.size}")
        self.end_headers()
        for piece in gcode.read(first, last):
            self.wfile.write(piece)

    def do_POST(self):
        content = self.rfile.read(int(self.headers.get("Content-Length") or 0))
        if self.is_dropped():
            return
        if self.path != "/printer/print/start":
            self.send_error_message(404, "Not Found")
            return
        problem = self.server.printer.ask_to_print(json.loads(content)["filename"])
        if problem:
            self.send_error_message(400, problem)
        else:
            self.send_json({"result": "ok"})


# ---------- Demo ----------

def make_demo(key="luna", progress=0.62, days=400, **options):
    """A printer with a year of history and a print in progress."""
    printer = SimulatedPrinter(**options)
    demo_prints.add_files(printer)
    pace = 1.04
    behind = demo_prints.MODELS[key].seconds * pace * progress
    demo_prints.fill_history(printer, time.time() - behind - 3600, days)
    demo_prints.start_model(printer, key, progress, pace)
    printer.obeys = True
    return printer


def keep_printing(printer, is_over):
    """Ends the prints that have got to the end, and starts another one after a while."""
    keys = [key for key, model in demo_prints.MODELS.items() if not model.is_deleted]
    idle_since = None
    while not is_over.wait(0.5):
        if printer.is_finished():
            printer.finish_print()
        if printer.live is not None:
            idle_since = None
        elif idle_since is None:
            idle_since = time.time()
        elif time.time() - idle_since > SECONDS_BETWEEN_PRINTS:
            demo_prints.start_model(printer, random.choice(keys))


def run_console(program, printer):
    """Starts a console with a data folder of its own, and waits for it to be closed."""
    if DATA_FOLDER.exists():
        shutil.rmtree(DATA_FOLDER)
    temporary = DATA_FOLDER / "temp"
    temporary.mkdir(parents=True)
    for name, content in demo_prints.console_data(printer).items():
        (DATA_FOLDER / name).write_text(json.dumps(content, indent=2, ensure_ascii=False), encoding="utf-8")
    environment = dict(os.environ, SPARKX_CONSOLE_DATA=str(DATA_FOLDER), TEMP=str(temporary), TMP=str(temporary))
    subprocess.run([str(program)], cwd=Path(program).parent, env=environment)


def main():
    parser = argparse.ArgumentParser(description="Stampante simulata, per provare la console senza una stampante vera.")
    parser.add_argument("--console", type=Path, help="programma della console da aprire: quando si chiude, finisce la prova")
    parser.add_argument("--print", dest="key", default="luna", choices=list(demo_prints.MODELS), help="modello in stampa")
    parser.add_argument("--progress", type=float, default=0.62, help="parte già stampata, da 0 a 1")
    parser.add_argument("--speed", type=float, default=1.0, help="quante volte più in fretta di una stampa vera")
    parser.add_argument("--days", type=int, default=400, help="giorni di storico")
    parser.add_argument("--port", type=int, default=17125, help="porta di Moonraker")
    options = parser.parse_args()
    if options.console and not options.console.exists():
        sys.exit(f"[ERRORE] Il programma non c'è: {options.console}")

    printer = make_demo(options.key, options.progress, options.days, port=options.port, speed=options.speed)
    try:
        printer.start()
    except OSError as problem:
        sys.exit(f"[ERRORE] La stampante simulata non può partire: forse è già in funzione.\n{problem}")
    is_over = threading.Event()
    threading.Thread(target=keep_printing, args=(printer, is_over), daemon=True).start()
    print(f"[OK] Stampante simulata su http://{printer.host}:{printer.port}, con {len(printer.jobs)} stampe inventate.")
    try:
        if options.console:
            print("La prova finisce quando si chiude la console.")
            run_console(options.console, printer)
        else:
            print("Ctrl+C per spegnerla.")
            while True:
                time.sleep(1)
    except KeyboardInterrupt:
        pass
    is_over.set()
    printer.stop()


if __name__ == "__main__":
    main()
