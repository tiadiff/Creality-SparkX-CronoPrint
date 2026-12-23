"""Builds the objects of the demo again, checks them, and renders all of its pictures.

    blender --background --python demo/models/make_pictures.py

It writes measures.json, the thumbnails and the pictures of the camera. The Blender file with the models stays out of Git:
this script makes it.
"""
import json
from pathlib import Path

import bpy

MODELS_FOLDER = Path(__file__).resolve().parent


def load(name):
    path = MODELS_FOLDER / name
    exec(compile(path.read_text(encoding="utf-8"), str(path), "exec"), globals())


def write_measures():
    """What the simulated printer has to know about every model. Stops when one of them could not be printed."""
    results = check_all()
    problems = {key: result["problems"] for key, result in results.items() if result["problems"] or result["lowest"]}
    if problems:
        raise ValueError(f"these models are not closed solids on the plate: {problems}")
    measures = [
        f'  "{key}": ' + json.dumps({
            "size_mm": result["size"],
            "volume_mm3": round(result["volume"]),
            "area_mm2": round(result["area"]),
            "thinnest_wall_mm": round(result["wall"], 2),
            "parts": result["parts"],
        })
        for key, result in results.items()
    ]
    text = "{\n" + ",\n".join(measures) + "\n}\n"
    (MODELS_FOLDER / "measures.json").write_text(text, encoding="utf-8", newline="\n")


def make_pictures():
    build_all()
    write_measures()
    demo = MODELS_FOLDER.parent
    for name in PICTURES:
        render_thumbnail(name, demo / "thumbnails" / f"{name}.png")
    render_camera_frames(demo / "camera")
    tidy_file()
    bpy.ops.wm.save_as_mainfile(filepath=str(MODELS_FOLDER / "demo_models.blend"), compress=True)


load("build_models.py")
load("camera_frames.py")
if __name__ == "__main__":
    for item in list(bpy.data.objects):  # The cube, the light and the camera of a new file
        bpy.data.objects.remove(item, do_unlink=True)
    make_pictures()
