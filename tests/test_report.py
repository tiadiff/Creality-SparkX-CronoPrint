"""The standalone report, made from the history of the simulated printer: python -m unittest discover -s tests"""
import contextlib
import io
import json
import sys
import tempfile
import time
import unittest
from pathlib import Path
from unittest import mock

ROOT = Path(__file__).resolve().parent.parent
sys.path[:0] = [str(ROOT), str(ROOT / "demo")]

import demo_prints
import generate_printer_report as report
import simulated_printer

DAY = 86400
VASE, MOON, PUZZLE = (demo_prints.MODELS[key] for key in ("vaso", "luna", "puzzle"))


class ReportTest(unittest.TestCase):
    def setUp(self):
        self.printer = simulated_printer.SimulatedPrinter(host="127.0.0.1", port=0, camera_port=0)
        demo_prints.add_files(self.printer)
        self.printer.start()
        self.addCleanup(self.printer.stop)

        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.folder = Path(folder.name)
        for name, value in (("CONSOLE_DATA_DIRS", [folder.name]), ("IP_CACHE_FILE", str(self.folder / "ip.cache"))):
            patch = mock.patch.object(report, name, value)
            patch.start()
            self.addCleanup(patch.stop)
        self.start = time.time() - 30 * DAY

    def add_job(self, model, status="completed", share=1.0, **options):
        """A print that takes what its file tells, one day after the last one."""
        job = self.printer.add_job(model.path, self.start, model.seconds * share, model.millimeters * share, status, **options)
        self.start += DAY
        return job

    def make_report(self, *arguments):
        """What the script writes into the page."""
        output = self.folder / "report.html"
        command = ["report", "--ip", self.printer.host, "--port", str(self.printer.port), "--output", str(output), *arguments]
        with mock.patch.object(sys, "argv", command), contextlib.redirect_stdout(io.StringIO()):
            report.main()
        self.page = output.read_text(encoding="utf-8")
        content, _ = json.JSONDecoder().raw_decode(self.page.split("const report = ", 1)[1])
        return content

    def test_completed_print(self):
        self.add_job(VASE)
        [job] = self.make_report()["jobs"]
        self.assertEqual(job["project_name"], "Vaso a spirale")
        self.assertEqual((job["status_group"], job["status_label"]), ("completed", "Completata"))
        self.assertAlmostEqual(job["filament_g"], VASE.usage[0][1], delta=0.01)
        self.assertAlmostEqual(job["filament_m"], VASE.millimeters / 1000, delta=0.01)
        self.assertEqual((job["layer_height"], job["infill_density"], job["wall_loops"]), ("0.2", "0%", "1"))
        self.assertEqual(job["total_layers"], str(VASE.layers))
        self.assertEqual(job["delta_str"], "0.0%")
        self.assertTrue(job["thumbnail"].startswith("data:image/png;base64,iVBOR"))
        self.assertEqual(job["breakdown"]["model_pct"], 100)  # Without supports, tower and brim nothing is wasted

    def test_interrupted_print_counts_what_it_extruded(self):
        self.add_job(MOON, "cancelled", share=0.25)
        [job] = self.make_report()["jobs"]
        self.assertEqual(job["status_group"], "cancelled")
        self.assertAlmostEqual(job["filament_g"], MOON.usage[0][1] / 4, delta=0.02)
        self.assertEqual(job["delta_str"], "")

    def test_two_colors_share_the_print(self):
        self.add_job(PUZZLE)
        [job] = self.make_report()["jobs"]
        self.assertEqual([slot["color_hex"] for slot in job["filaments"]], ["#FACC15", "#6D4AA5"])
        planned = [grams for _, grams in PUZZLE.usage]
        self.assertEqual([slot["pct"] for slot in job["filaments"]], [round(100 * grams / sum(planned), 1) for grams in planned])
        self.assertAlmostEqual(sum(slot["used_g"] for slot in job["filaments"]), job["filament_g"], delta=0.02)

    def test_resumed_print_is_counted_once(self):
        first = self.add_job(MOON, "klippy_shutdown", share=0.5)
        self.start = first["end_time"] + 3600
        second = self.add_job(MOON)
        second["end_time"] = second["start_time"] + MOON.seconds / 2  # The second half: its record tells the time of both
        jobs = self.make_report()["jobs"]
        self.assertEqual([job["resumes"] for job in jobs], [first["job_id"], None])
        self.assertAlmostEqual(sum(job["filament_g"] for job in jobs), MOON.usage[0][1], delta=0.02)
        self.assertAlmostEqual(sum(job["print_duration"] for job in jobs), MOON.seconds, delta=1)

    def test_deleted_file(self):
        self.add_job(demo_prints.MODELS["portapenne_vecchio"])
        [job] = self.make_report()["jobs"]
        self.assertEqual((job["project_name"], job["file_exists"], job["layer_height"]), ("Portapenne", False, "N/D"))
        self.assertGreater(job["filament_g"], 0)

    def test_long_history(self):
        for _ in range(230):
            self.add_job(VASE)
        self.assertEqual(len(self.make_report()["jobs"]), 230)
        newest = self.make_report("--limit", "5")["jobs"]
        self.assertEqual(len(newest), 5)
        self.assertEqual(newest, sorted(newest, key=lambda job: -job["timestamp"]))

    def test_what_the_console_remembers(self):
        self.add_job(VASE)
        self.add_job(PUZZLE)
        known = self.make_report()["jobs"]
        settings = {"CostPerKg": 25, "FilamentPrices": {"PLA Silk": 31.5}}
        for name, content in (("history_cache.json", known), ("appsettings.json", settings)):
            (self.folder / name).write_text(json.dumps(content), encoding="utf-8")
        self.printer.jobs.pop()  # The oldest one, that the printer forgets
        content = self.make_report()
        self.assertEqual([job["is_archived"] for job in content["jobs"]], [False, True])
        self.assertEqual((content["costPerKg"], content["filamentPrices"]), (25, {"PLA Silk": 31.5}))

    def test_report_is_a_single_file(self):
        self.printer.add_job("</script><b>.gcode", self.start, 600, 1000)
        [job] = self.make_report()["jobs"]
        self.assertEqual(job["filename"], "</script><b>.gcode")
        self.assertNotIn("</script><b>", self.page)
        self.assertNotRegex(self.page, r'<link rel="stylesheet"|<script src=')

    def test_printer_that_does_not_answer(self):
        self.printer.stop()
        with self.assertRaisesRegex(SystemExit, "Report non generato"):
            self.make_report()


class TextTest(unittest.TestCase):
    def test_project_names(self):
        names = {
            "Vaso a spirale_PLA_2h36m.gcode": "Vaso a spirale",
            "models/porta_vaso_PLA-CF_12m.gcode": "porta vaso",
            "supporto_pc.gcode": "supporto pc",
            "Gancio.stl_PETG_1h.gcode": "Gancio",
            "cubo_plate_2.gcode": "cubo",
            "scatola_PLA.gcode.3mf": "scatola",
            "": "File sconosciuto",
        }
        for filename, name in names.items():
            self.assertEqual(report.get_project_name(filename), name, filename)

    def test_durations(self):
        texts = {0: "0s", 59: "59s", 90: "1m 30s", 300: "5m", 3600: "1h 0m", 93784: "26h 3m"}
        for seconds, text in texts.items():
            self.assertEqual(report.format_duration(seconds), text)
        self.assertEqual(report.parse_time_str_to_seconds("1d 5h 40m 57s"), 106857)
        self.assertIsNone(report.parse_time_str_to_seconds("N/D"))


if __name__ == "__main__":
    unittest.main()
