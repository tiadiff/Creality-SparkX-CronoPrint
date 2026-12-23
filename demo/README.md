# Demo: the console without a printer

`Prova_Senza_Stampante.bat`, in the folder above, opens the console with a simulated printer: more than a year of made-up
prints, one in progress, a camera, and some notes, spools and maintenance tasks. It needs the .NET 8 SDK and Python 3.9 or
later, with nothing to install.

* The simulated printer answers like Moonraker, at an address of the PC itself (`127.0.0.77`, ports 17125 and 8000). The
  console of the demo knows only that one: it never looks for a real printer.
* The console of the demo keeps its data in `demo/data`, made again at every start. Those of the real console stay as they
  are, and the two can be open together.
* A reprint really starts, on the simulated printer, once the print in progress has ended.

```powershell
.\Prova_Senza_Stampante.bat --speed 60                      # A minute of print every second
.\Prova_Senza_Stampante.bat --print vaso --progress 0.97    # Almost at the end of the vase
python demo\simulated_printer.py                            # Only the printer, until Ctrl+C
python generate_printer_report.py --ip 127.0.0.77 --port 17125 --output demo\data\report.html
```

## What is inside

| File | Content |
| --- | --- |
| `simulated_printer.py` | The printer: history, files, live status and camera |
| `demo_prints.py` | The filaments, the sliced files and the history that it makes up |
| `thumbnails/` | The pictures of the slicer |
| `camera/` | What the camera sees, at seven moments of every print |
| `models/` | The scripts that build the objects in Blender, and their measures |

## The objects

Sixteen solids, built from measures in millimetres by `models/build_models.py` and checked one by one: closed, with no
crossing faces, standing on the plate. The weight and the duration of their prints come from their volume and surface, with
the walls and the infill of each print. They have never been printed for real.

![The sixteen objects of the demo](../docs/demo_models.png)

This Blender command builds them again, with all the pictures and a file to open, `models/demo_models.blend`:

```powershell
blender --background --python demo/models/make_pictures.py
```

The printer in the pictures of the camera is only a stage: it has the measures of no real machine.
