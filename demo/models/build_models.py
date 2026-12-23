"""The objects of the demo: printable solids, in millimetres, for the prints that the simulated printer makes up.

Run it inside Blender, in demo_models.blend: it builds every object again from the measures written here.
    exec(compile(open(path, encoding="utf-8").read(), path, "exec"))
    build_all()
    check_all()

The surfaces are made of closed rings of vertices joined by walls and caps, so a solid is closed by construction. Only
where a hole crosses a curved or a slanted part the work is left to an exact boolean.
"""
import math
import struct
import zlib
from itertools import pairwise
from pathlib import Path

import bmesh
import bpy
import numpy as np
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree
from mathutils.geometry import tessellate_polygon

TAU = math.tau


# ---------- Outlines, as lists of 2D points ----------

def circle(radius, count=64, center=(0, 0), start=0.0):
    return [
        (center[0] + radius * math.cos(start + TAU * i / count), center[1] + radius * math.sin(start + TAU * i / count))
        for i in range(count)
    ]


def rounded_rectangle(width, depth, radius, center=(0, 0), steps=8):
    """Corners with a radius: a slicer prints them faster, and they do not cut the hands."""
    points = []
    for corner, (sx, sy) in enumerate(((1, 1), (-1, 1), (-1, -1), (1, -1))):
        cx = center[0] + sx * (width / 2 - radius)
        cy = center[1] + sy * (depth / 2 - radius)
        for i in range(steps + 1):
            angle = TAU / 4 * (corner + i / steps)
            points.append((cx + radius * math.cos(angle), cy + radius * math.sin(angle)))
    return points


def involute_gear(teeth, module, pressure_angle=math.radians(20), steps=6):
    """Outline of a spur gear, with a straight root where the involute starts."""
    pitch = teeth * module / 2
    base = pitch * math.cos(pressure_angle)
    root = pitch - 1.25 * module
    tip = pitch + module

    def involute(radius):
        """Angle of the flank at a radius, from the point where it leaves the base circle."""
        pressure = math.acos(min(1.0, base / radius))
        return math.tan(pressure) - pressure

    half_tooth = math.pi / 2 / teeth + involute(pitch)
    start = max(base, root)
    radii = [start + (tip - start) * i / steps for i in range(steps + 1)]
    points = []
    for tooth in range(teeth):
        middle = TAU * tooth / teeth
        flank = [(root, half_tooth)] if root < start else []
        flank += [(radius, half_tooth - involute(radius)) for radius in radii]
        points += [(radius * math.cos(middle - angle), radius * math.sin(middle - angle)) for radius, angle in flank]
        points += [(radius * math.cos(middle + angle), radius * math.sin(middle + angle)) for radius, angle in reversed(flank)]
    return points


# ---------- Solids ----------

class Solid:
    """Closed rings of vertices, joined by walls and closed by caps. Everything shares its vertices: no gaps, no doubles."""

    def __init__(self):
        self.bm = bmesh.new()

    def ring(self, points, z=None):
        """Vertices of an outline: 2D points at a height, or 3D points."""
        return [self.bm.verts.new((x[0], x[1], z) if z is not None else x) for x in points]

    def wall(self, lower, upper):
        for i in range(len(lower)):
            j = (i + 1) % len(lower)
            self.bm.faces.new((lower[i], lower[j], upper[j], upper[i]))

    def cap(self, outline, *holes, plan=None):
        """A flat face, with its holes. The plan is where its points are taken to be while it is cut into triangles."""
        loops = [outline, *holes]
        vertices = [vertex for loop in loops for vertex in loop]
        place = plan or (lambda point: point)
        for triangle in tessellate_polygon([[place(vertex.co) for vertex in loop] for loop in loops]):
            self.bm.faces.new([vertices[i] for i in triangle])

    def fan(self, ring, tip):
        """A cone: the ring joined to a single point."""
        vertex = self.bm.verts.new(tip)
        for i in range(len(ring)):
            self.bm.faces.new((ring[i], ring[(i + 1) % len(ring)], vertex))

    def prism(self, points, z0, z1, holes=()):
        """An outline pulled up, with holes from side to side."""
        lower, upper = self.ring(points, z0), self.ring(points, z1)
        self.wall(lower, upper)
        lower_holes = [self.ring(hole, z0) for hole in holes]
        upper_holes = [self.ring(hole, z1) for hole in holes]
        for low, high in zip(lower_holes, upper_holes):
            self.wall(low, high)
        self.cap(lower, *lower_holes)
        self.cap(upper, *upper_holes)

    def finish(self, name, matrix=None):
        """The object, with every face looking outwards and its lowest point on the plate."""
        bm = self.bm
        if matrix is not None:
            bm.transform(matrix)
        bmesh.ops.triangulate(bm, faces=[face for face in bm.faces if len(face.verts) > 3])
        bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
        if bm.calc_volume(signed=True) < 0:
            bmesh.ops.reverse_faces(bm, faces=bm.faces)
        bmesh.ops.translate(bm, verts=bm.verts, vec=(0, 0, -min(vertex.co.z for vertex in bm.verts)))
        mesh = bpy.data.meshes.new(name)
        bm.to_mesh(mesh)
        bm.free()
        return bpy.data.objects.new(name, mesh)


def boolean(target, tools, operation="DIFFERENCE"):
    """Cuts or joins with an exact solver, and leaves a plain mesh."""
    scene = bpy.context.scene
    for item in (target, *tools):
        if item.name not in scene.collection.objects:
            scene.collection.objects.link(item)
    for tool in tools:
        modifier = target.modifiers.new(operation.title(), "BOOLEAN")
        modifier.operation = operation
        modifier.solver = "EXACT"
        modifier.object = tool
    bpy.context.view_layer.update()
    evaluated = target.evaluated_get(bpy.context.evaluated_depsgraph_get())
    mesh = bpy.data.meshes.new_from_object(evaluated)
    target.modifiers.clear()
    old_mesh, target.data = target.data, mesh
    mesh.name = target.name
    bpy.data.meshes.remove(old_mesh)
    for tool in tools:
        tool_mesh = tool.data
        bpy.data.objects.remove(tool, do_unlink=True)
        bpy.data.meshes.remove(tool_mesh)
    clean(target)
    return target


def clean(item):
    """Joins the vertices that a boolean leaves on top of each other, and drops the edges without a length."""
    bm = bmesh.new()
    bm.from_mesh(item.data)
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-4)
    bmesh.ops.dissolve_degenerate(bm, edges=bm.edges, dist=1e-4)
    bmesh.ops.triangulate(bm, faces=[face for face in bm.faces if len(face.verts) > 3])
    # Three vertices in a row make a triangle without an area: turning its longest edge shares them out better
    for face in [face for face in bm.faces if face.calc_area() < 1e-6]:
        if face.is_valid:
            bmesh.utils.edge_rotate(max(face.edges, key=lambda edge: edge.calc_length()))
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.to_mesh(item.data)
    bm.free()


def solid_box(size, center):
    solid = Solid()
    width, depth, height = size
    points = [(-width / 2, -depth / 2), (width / 2, -depth / 2), (width / 2, depth / 2), (-width / 2, depth / 2)]
    solid.prism(points, 0, height)
    item = solid.finish("Tool")
    item.data.transform(Matrix.Translation(center) @ Matrix.Translation((0, 0, -height / 2)))
    return item


def solid_cone(radius_low, radius_high, height, matrix, count=40):
    """A cylinder or a cone for a hole, that starts from the origin of its matrix and goes along its Z."""
    solid = Solid()
    low, high = solid.ring(circle(radius_low, count), 0), solid.ring(circle(radius_high, count), height)
    solid.wall(low, high)
    solid.cap(low)
    solid.cap(high)
    item = solid.finish("Tool")
    item.data.transform(matrix)
    return item


def solid_screw_hole(radius, head_radius, head_depth, length, matrix, count=40):
    """A hole with its countersink, that starts from the head and goes along the Z of its matrix."""
    solid = Solid()
    profile = [(head_radius, 0), (radius, head_depth), (radius, length)]
    rings = [solid.ring(circle(r, count), z) for r, z in profile]
    for low, high in pairwise(rings):
        solid.wall(low, high)
    solid.cap(rings[0])
    solid.cap(rings[-1])
    item = solid.finish("Tool")
    item.data.transform(matrix)
    return item


def solid_text(text, size, depth, matrix, bold=True):
    """Letters with a thickness, centred on their matrix."""
    curve = bpy.data.curves.new("Text", "FONT")
    curve.body = text
    curve.size = size
    curve.extrude = depth / 2
    curve.offset = 0.008 * size if bold else 0.0
    curve.space_character = 1.12  # Two letters that touch would not be two solids
    curve.align_x = "CENTER"
    curve.align_y = "CENTER"
    curve.resolution_u = 6
    holder = bpy.data.objects.new("Text", curve)
    bpy.context.scene.collection.objects.link(holder)
    bpy.context.view_layer.update()
    mesh = bpy.data.meshes.new_from_object(holder.evaluated_get(bpy.context.evaluated_depsgraph_get()))
    bpy.data.objects.remove(holder, do_unlink=True)
    bpy.data.curves.remove(curve)
    bm = bmesh.new()
    bm.from_mesh(mesh)
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-4)
    bmesh.ops.triangulate(bm, faces=bm.faces)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    middle_x = (min(v.co.x for v in bm.verts) + max(v.co.x for v in bm.verts)) / 2
    middle_y = (min(v.co.y for v in bm.verts) + max(v.co.y for v in bm.verts)) / 2
    bm.transform(matrix @ Matrix.Translation((-middle_x, -middle_y, 0)))
    bm.to_mesh(mesh)
    bm.free()
    mesh.materials.clear()
    return bpy.data.objects.new("Text", mesh)


# ---------- The objects ----------

def smooth_profile(knots, z):
    """Radius at a height, along a curve through the given (height, radius) knots."""
    for (z0, r0), (z1, r1) in pairwise(knots):
        if z <= z1:
            t = (z - z0) / (z1 - z0)
            return r0 + (r1 - r0) * (3 - 2 * t) * t * t
    return knots[-1][1]


def build_vaso(height=180.0, wall=0.9, floor=1.2, lobes=14, depth=2.6, twist=math.radians(75)):
    """Vaso a spirale: a twisted vase, as thin as two lines of a 0.4 mm nozzle."""
    knots = [(0, 36), (92, 58), (158, 33), (height, 41)]
    count, levels = 224, 90

    def outline(z):
        radius = smooth_profile(knots, z)
        fade = min(1.0, z / 14)  # The base is round: it sticks better
        turn = twist * z / height
        points = []
        for i in range(count):
            angle = TAU * i / count
            r = radius + depth * fade * math.cos(lobes * (angle + turn))
            points.append((r * math.cos(angle), r * math.sin(angle)))
        return points

    def inside(z):
        """At the same distance from the outside everywhere, on the flanks of the lobes too."""
        return inset_outline(outline(z), wall)

    solid = Solid()
    heights = [height * i / levels for i in range(levels + 1)]
    outer = [solid.ring(outline(z), z) for z in heights]
    for low, high in pairwise(outer):
        solid.wall(low, high)
    inner_heights = [floor, *[z for z in heights if z > floor + 0.5]]
    inner = [solid.ring(inside(z), z) for z in inner_heights]
    for low, high in pairwise(inner):
        solid.wall(low, high)
    solid.wall(outer[-1], inner[-1])
    solid.cap(outer[0])
    solid.cap(inner[0])
    return [solid.finish("Vaso a spirale")]


def build_luna(diameter=140.0, wall=2.2, hole=46.0, relief_depth=3.2):
    """Lampada luna: a sphere with craters, open at the bottom for the lamp. The wall follows them: the light is even."""
    radius = diameter / 2
    craters = []
    seed = 11
    for i in range(46):
        seed = (seed * 1103515245 + 12345) % 2 ** 31
        z = 1 - 2 * (i + 0.5) / 46
        turn = i * 2.399963 + (seed % 1000) / 1000
        flat = math.sqrt(max(0.0, 1 - z * z))
        size = math.radians(5 + 15 * ((seed // 1000) % 1000 / 1000) ** 2)
        craters.append((Vector((flat * math.cos(turn), flat * math.sin(turn), z)), size))

    def surface(direction):
        """Height of the ground: a bowl with a low rim for every crater. Of two bowls the deeper one counts, not their sum."""
        bowl, rim = 0.0, 0.0
        for center, size in craters:
            distance = direction.angle(center) / size
            if distance < 1:
                bowl = min(bowl, -relief_depth * min(1.0, size / 0.2) * (1 - distance ** 3))
            elif distance < 1.3:
                rim = max(rim, 0.8 * (1 - (distance - 1) / 0.3))
        return bowl if bowl < 0 else rim

    count, levels = 160, 80
    lowest = math.asin(hole / 2 / radius)  # From the south pole
    solid = Solid()

    def shell(inset):
        rings = []
        for level in range(levels):
            polar = lowest + (math.pi - lowest) * level / levels
            ring = []
            for i in range(count):
                angle = TAU * i / count
                direction = Vector((math.sin(polar) * math.cos(angle), math.sin(polar) * math.sin(angle), -math.cos(polar)))
                ground = surface(direction) * min(1.0, level / 6)  # The edge of the hole stays flat
                ring.append(direction * (radius - inset + ground))
            rings.append(solid.ring(ring))
        for low, high in pairwise(rings):
            solid.wall(low, high)
        top = Vector((0, 0, 1))
        solid.fan(rings[-1], top * (radius - inset + surface(top)))
        return rings

    outer = shell(0.0)
    inner = shell(wall)
    solid.wall(outer[0], inner[0])
    item = solid.finish("Lampada luna")
    # A flat ring to stand on
    cut = solid_box((diameter, diameter, 4), (0, 0, 0))
    lowest_flat = 0.6
    cut.data.transform(Matrix.Translation((0, 0, lowest_flat - 2)))
    boolean(item, [cut])
    drop_to_plate(item)
    return [item]


def build_sottovaso(diameter=150.0, height=22.0, wall=2.4, floor=2.0, ribs=3):
    """Sottovaso: a saucer with a slanted edge, and rings that let the water run under the pot."""
    solid = Solid()
    base, top, count = diameter / 2 - 8, diameter / 2, 128
    profile = [(base, 0), (top, height - 3), (top, height), (top - wall, height), (top - wall, height - 3), (base - wall, floor)]
    radius = base - wall
    step = radius / (ribs + 1)
    for i in range(ribs):
        middle = radius - step * (i + 1)
        profile += [(middle + 2.0, floor), (middle + 1.0, floor + 2.2), (middle - 1.0, floor + 2.2), (middle - 2.0, floor)]
    rings = [solid.ring(circle(r, count), z) for r, z in profile]
    for low, high in pairwise(rings):
        solid.wall(low, high)
    solid.cap(rings[0])
    solid.cap(rings[-1])
    return [solid.finish("Sottovaso")]


def build_ciotola(diameter=150.0, height=55.0, wall=2.4, floor=2.4, sides=18):
    """Ciotola svuotatasche: a bowl with triangular facets."""
    levels = [(0.0, 0.52), (0.18, 0.72), (0.42, 0.88), (0.70, 0.97), (1.0, 1.0)]
    solid = Solid()

    def shell(inset, lowest):
        rings = []
        for level, (share, width) in enumerate(levels):
            z = max(lowest, height * share)
            turn = TAU / sides / 2 * level
            rings.append(solid.ring(circle(diameter / 2 * width - inset, sides, start=turn), z))
        for level, (low, high) in enumerate(pairwise(rings)):
            for i in range(sides):
                j = (i + 1) % sides
                solid.bm.faces.new((low[i], low[j], high[i]))
                solid.bm.faces.new((low[j], high[j], high[i]))
        return rings

    outer = shell(0.0, 0.0)
    inner = shell(wall, floor)
    solid.wall(outer[-1], inner[-1])
    solid.cap(outer[0])
    solid.cap(inner[0])
    return [solid.finish("Ciotola svuotatasche")]


def build_scatola(width=118.0, depth=82.0, height=70.0, wall=2.4, radius=9.0, gap=0.25):
    """Scatola con coperchio: the box and its lid, next to each other on the plate. The lid fits with a gap on each side."""
    box = Solid()
    outline = rounded_rectangle(width, depth, radius)
    inside = rounded_rectangle(width - 2 * wall, depth - 2 * wall, radius - wall)
    low, high = box.ring(outline, 0), box.ring(outline, height)
    inner_low, inner_high = box.ring(inside, wall), box.ring(inside, height)
    box.wall(low, high)
    box.wall(inner_low, inner_high)
    box.cap(low)
    box.cap(inner_low)
    box.cap(high, inner_high)
    box = box.finish("Scatola")

    lid = Solid()
    lip_width, lip_depth = width - 2 * (wall + gap), depth - 2 * (wall + gap)
    lip = rounded_rectangle(lip_width, lip_depth, radius - wall - gap)
    lip_inside = rounded_rectangle(lip_width - 2 * wall, lip_depth - 2 * wall, radius - 2 * wall - gap)
    low, high = lid.ring(outline, 0), lid.ring(outline, 3.0)
    lip_low, lip_high = lid.ring(lip, 3.0), lid.ring(lip, 9.0)
    in_low, in_high = lid.ring(lip_inside, 3.0), lid.ring(lip_inside, 9.0)
    lid.wall(low, high)
    lid.wall(lip_low, lip_high)
    lid.wall(in_low, in_high)
    lid.cap(low)
    lid.cap(high, lip_low)
    lid.cap(in_low)
    lid.cap(lip_high, in_high)
    lid = lid.finish("Coperchio")
    box.location = (0, depth / 2 + 5, 0)
    lid.location = (0, -depth / 2 - 5, 0)
    return [box, lid]


def offset_line(points, distance):
    """The points moved to their left, for the other side of a band."""
    moved = []
    for i, point in enumerate(points):
        before = Vector(points[max(i - 1, 0)])
        after = Vector(points[min(i + 1, len(points) - 1)])
        here = Vector(point)
        first = (here - before).normalized() if i > 0 else (after - here).normalized()
        second = (after - here).normalized() if i < len(points) - 1 else first
        normal = Vector((-(first.y + second.y), first.x + second.x)).normalized()
        cosine = max(0.35, normal.dot(Vector((-first.y, first.x))))
        moved.append(tuple(here + normal * distance / cosine))
    return moved


def bend(center, radius, start, end, steps=10):
    return [
        (center[0] + radius * math.cos(math.radians(start + (end - start) * i / steps)),
         center[1] + radius * math.sin(math.radians(start + (end - start) * i / steps)))
        for i in range(steps + 1)
    ]


def build_supporto(width=74.0, thickness=5.0):
    """Supporto telefono: a band bent into a stand, printed upright, with the hole for the cable."""
    # Side view: x is the depth, y the height. The band goes from the lip to the foot behind
    line = [(6, 24), *bend((13, 12), 7, 180, 270), *bend((22, 12), 7, 270, 340, 5)]
    back_top = (62, 104)
    line += [(32, 26), back_top, *bend((68, 101.5), 6.5, 157, 20, 8), (92, 4), (92, 0)]
    band = line + offset_line(line, thickness)[::-1]
    solid = Solid()
    solid.prism(band, 0, width)
    item = solid.finish("Supporto telefono", Matrix.Rotation(math.radians(90), 4, "X"))
    center_shift = Matrix.Translation((-50, width / 2, 0))
    item.data.transform(center_shift)
    slot = solid_box((60, 13, 30), (-36, 0, 14))
    boolean(item, [slot])
    drop_to_plate(item)
    return [item]


def build_ingranaggio(teeth=24, module=2.5, height=12.0, web=7.0, bore=4.0):
    """Ingranaggio 24 denti: an involute gear with a hub and six holes in its web."""
    solid = Solid()
    gear = involute_gear(teeth, module)
    rim = circle(22.0, 72)
    hub = circle(9.0, 48)
    shaft = circle(bore, 40)
    holes = [circle(4.4, 32, (15.5 * math.cos(TAU * i / 6), 15.5 * math.sin(TAU * i / 6))) for i in range(6)]

    gear_low, gear_high = solid.ring(gear, 0), solid.ring(gear, height)
    rim_low, rim_high = solid.ring(rim, web), solid.ring(rim, height)
    hub_low, hub_high = solid.ring(hub, web), solid.ring(hub, height)
    shaft_low, shaft_high = solid.ring(shaft, 0), solid.ring(shaft, height)
    holes_low, holes_high = [solid.ring(hole, 0) for hole in holes], [solid.ring(hole, web) for hole in holes]
    for low, high in ((gear_low, gear_high), (rim_low, rim_high), (hub_low, hub_high), (shaft_low, shaft_high)):
        solid.wall(low, high)
    for low, high in zip(holes_low, holes_high):
        solid.wall(low, high)
    solid.cap(gear_low, shaft_low, *holes_low)
    solid.cap(rim_low, hub_low, *holes_high)
    solid.cap(gear_high, rim_high)
    solid.cap(hub_high, shaft_high)
    return [solid.finish("Ingranaggio 24 denti")]


def jigsaw_edge(start, end, side, tab=6.2, steps=18):
    """From a corner to the next one: straight when side is 0, else with a tab outwards (1) or a socket (-1)."""
    start, end = Vector(start), Vector(end)
    if side == 0:
        return [tuple(start)]
    along = (end - start).normalized()
    out = Vector((along.y, -along.x)) * side
    middle = (start + end) / 2
    center = middle + out * tab * 1.05
    points = [tuple(start)]
    opening = math.radians(48)
    for i in range(steps + 1):
        angle = -math.pi / 2 - opening + (-(TAU - 2 * opening)) * i / steps
        points.append(tuple(center + along * math.cos(angle) * tab + out * math.sin(angle) * tab))
    return points


def inset_outline(points, distance):
    """Every point moved inside: the room that two pieces need to slide into each other."""
    count = len(points)
    area = sum(points[i][0] * points[(i + 1) % count][1] - points[(i + 1) % count][0] * points[i][1] for i in range(count))
    turn = 1 if area > 0 else -1
    moved = []
    for i, point in enumerate(points):
        here = Vector(point)
        first = (here - Vector(points[i - 1])).normalized()
        second = (Vector(points[(i + 1) % count]) - here).normalized()
        normal = Vector((-(first.y + second.y), first.x + second.x)).normalized() * turn
        cosine = max(0.4, normal.dot(Vector((-first.y, first.x)) * turn))
        moved.append(tuple(here + normal * distance / cosine))
    return moved


def build_puzzle(size=38.0, height=8.0, cells=3, gap=0.12):
    """Puzzle bicolore: nine pieces of two colors, already in their place."""
    pieces = []
    for row in range(cells):
        for column in range(cells):
            x, y = (column - cells / 2) * size, (row - cells / 2) * size
            corners = [(x, y), (x + size, y), (x + size, y + size), (x, y + size)]
            sign = 1 if (row + column) % 2 == 0 else -1
            sides = [
                0 if row == 0 else sign, 0 if column == cells - 1 else -sign,
                0 if row == cells - 1 else sign, 0 if column == 0 else -sign
            ]
            outline = []
            for i in range(4):
                outline += jigsaw_edge(corners[i], corners[(i + 1) % 4], sides[i])
            solid = Solid()
            solid.prism(inset_outline(outline, gap), 0, height)
            piece = solid.finish(f"Tessera {row + 1}{column + 1}")
            piece["color"] = (row + column) % 2
            pieces.append(piece)
    return pieces


def build_organizer(width=200.0, depth=132.0, height=48.0, wall=1.6):
    """Organizer cassetto: a tray with a long compartment, two square ones and three small ones."""
    solid = Solid()
    outline = rounded_rectangle(width, depth, 7)
    inner_width, inner_depth = width - 2 * wall, depth - 2 * wall
    rows = [(0.36, [1.0]), (0.36, [0.5, 0.5]), (0.28, [0.4, 0.3, 0.3])]
    compartments = []
    y = -inner_depth / 2
    for share, columns in rows:
        row_depth = (inner_depth - wall * (len(rows) - 1)) * share
        x = -inner_width / 2
        for part in columns:
            cell = (inner_width - wall * (len(columns) - 1)) * part
            compartments.append(rounded_rectangle(cell, row_depth, 5.4, (x + cell / 2, y + row_depth / 2)))
            x += cell + wall
        y += row_depth + wall
    low, high = solid.ring(outline, 0), solid.ring(outline, height)
    floors, tops = [solid.ring(cell, wall) for cell in compartments], [solid.ring(cell, height) for cell in compartments]
    solid.wall(low, high)
    solid.cap(low)
    solid.cap(high, *tops)
    for floor, top in zip(floors, tops):
        solid.wall(floor, top)
        solid.cap(floor)
    return [solid.finish("Organizer cassetto")]


def build_portapenne(side=44.0, height=100.0, wall=3.0, floor=3.0, cell=4.3, rib=2.0):
    """Portapenne: a hexagonal cup, its walls crossed by a honeycomb."""
    solid = Solid()
    outer = circle(side, 6)
    apothem = side * math.sqrt(3) / 2
    inner = circle(side * (apothem - wall) / apothem, 6)
    outer_low, outer_high = solid.ring(outer, 0), solid.ring(outer, height)
    inner_low, inner_high = solid.ring(inner, floor), solid.ring(inner, height)
    solid.cap(outer_low)
    solid.cap(inner_low)
    solid.cap(outer_high, inner_high)

    # The cells, in the plane of a wall: u goes along it, z upwards. Their points look up: no bridge to print
    pitch_u = cell * math.sqrt(3) + rib
    pitch_z = pitch_u * math.sqrt(3) / 2
    centers = []
    rows = int((height - 28) / pitch_z) + 1
    for row in range(rows):
        shift = pitch_u / 2 if row % 2 else 0.0
        z = height / 2 + 3 + (row - (rows - 1) / 2) * pitch_z
        limit = side / 2 - cell - 5.5
        for column in range(-3, 4):
            u = column * pitch_u + shift
            if abs(u) <= limit:
                centers.append((u, z))
    for i in range(6):
        j = (i + 1) % 6
        start, end = Vector((*outer[i], 0)), Vector((*outer[j], 0))
        along = (end - start).normalized()
        middle = (start + end) / 2
        out = middle.normalized()

        def hexagons(distance):
            return [
                solid.ring([
                    middle + out * distance + along * (u + cell * math.cos(TAU * k / 6 + TAU / 12)) + Vector((0, 0, z + cell * math.sin(TAU * k / 6 + TAU / 12)))
                    for k in range(6)
                ])
                for u, z in centers
            ]

        def plan(point):
            """The cells of a row are aligned: bending the rows a little, no triangle has the tip of a cell on its edge."""
            u, z = (point - middle).dot(along), point.z
            return Vector((u, z + 0.002 * u * u * (height / 2 - z) / height, 0))

        outside, inside = hexagons(0.0), hexagons(-wall)
        solid.cap([outer_low[i], outer_low[j], outer_high[j], outer_high[i]], *outside, plan=plan)
        solid.cap([inner_low[i], inner_low[j], inner_high[j], inner_high[i]], *inside, plan=plan)
        for one, other in zip(outside, inside):
            solid.wall(one, other)
    return [solid.finish("Portapenne")]


def build_gancio(width=22.0, thickness=6.0):
    """Gancio da parete: plate and hook in a single profile, printed on its side, with two countersunk holes."""
    line = [(3, 66), *bend((14, 14), 11, 180, 270, 8), *bend((26, 17), 14, 270, 380, 12)]
    band = line + offset_line(line, thickness)[::-1]
    solid = Solid()
    solid.prism(band, 0, width)
    item = solid.finish("Gancio da parete")
    holes = []
    for y in (32.0, 56.0):
        # The plate goes from the wall, at x = 3, to the side of the screw heads: the countersink starts there
        front = 3 + thickness
        inwards = Matrix.Translation((front + 0.01, y, width / 2)) @ Matrix.Rotation(math.radians(-90), 4, "Y")
        holes.append(solid_screw_hole(2.25, 4.7, 2.6, thickness + 4, inwards))
    boolean(item, holes)
    center_on_plate(item)
    return [item]


def build_fermacavi(length=92.0, depth=24.0, height=14.0, slots=5, cable=3.1, mouth=2.0):
    """Fermacavi scrivania: channels that a cable enters from above and does not leave by itself."""
    outline = [(-length / 2 + 1.5, 0), (length / 2 - 1.5, 0), (length / 2, 1.5), (length / 2, height - 2), (length / 2 - 2, height)]
    pitch = (length - 12) / slots
    middle = height - 5.4
    opening = math.degrees(math.asin(mouth / cable))
    for i in reversed(range(slots)):
        x = (i - (slots - 1) / 2) * pitch
        outline += [(x + mouth + 1.3, height), (x + mouth, height - 1.3)]
        outline += bend((x, middle), cable, 90 - opening, -270 + opening, 18)
        outline += [(x - mouth, height - 1.3), (x - mouth - 1.3, height)]
    outline += [(-length / 2 + 2, height), (-length / 2, height - 2), (-length / 2, 1.5)]
    solid = Solid()
    solid.prism(outline, 0, depth)
    item = solid.finish("Fermacavi scrivania", Matrix.Translation((0, depth / 2, 0)) @ Matrix.Rotation(math.radians(90), 4, "X"))
    return [item]


def build_cubo(size=20.0, depth=0.8):
    """Cubo di calibrazione: three sides tell their axis."""
    solid = Solid()
    solid.prism(rounded_rectangle(size, size, 0.8, steps=3), 0, size)
    item = solid.finish("Cubo di calibrazione")
    half = size / 2
    front = Matrix.Translation((0, -half, half)) @ Matrix.Rotation(math.radians(90), 4, "X")
    right = Matrix.Translation((half, 0, half)) @ Matrix.Rotation(math.radians(90), 4, "Z") @ Matrix.Rotation(math.radians(90), 4, "X")
    top = Matrix.Translation((0, 0, size))
    letters = [solid_text(letter, 14, 2 * depth, matrix) for letter, matrix in (("X", front), ("Y", right), ("Z", top))]
    boolean(item, letters)
    return [item]


def build_fermaporta(length=122.0, width=44.0, height=34.0, tip=3.0, teeth=9):
    """Fermaporta: a soft wedge with steps on top, that hold the door."""
    outline = [(0, 0), (length, 0), (length, height), (length - 14, height)]
    slope_start, slope_end = length - 14, 8.0
    run = (slope_start - slope_end) / teeth
    rise = (height - tip) / teeth
    for i in range(teeth):
        x = slope_start - run * i
        z = height - rise * i
        outline += [(x - run + 1.2, z - rise + 1.4), (x - run, z - rise)]
    outline.append((0, tip))
    solid = Solid()
    solid.prism(outline, 0, width)
    item = solid.finish("Fermaporta", Matrix.Rotation(math.radians(90), 4, "X"))
    center_on_plate(item)
    return [item]


def build_staffa(size=62.0, width=42.0, thickness=5.0):
    """Staffa rinforzata: an angle bracket with two ribs and four screw holes."""
    corner = [(0, 0), (size, 0), (size, thickness), (thickness + 4, thickness), *bend((thickness + 4, thickness + 4), 4, 270, 180, 6)[1:],
              (thickness, size), (0, size)]
    solid = Solid()
    solid.prism(corner, 0, width)
    upright = Matrix.Translation((0, width / 2, 0)) @ Matrix.Rotation(math.radians(90), 4, "X")
    item = solid.finish("Staffa rinforzata", upright)
    ribs = []
    for y in (-width / 2 + 3.5, width / 2 - 3.5):  # Inside the sides: two faces in the same plane confuse a boolean
        rib = Solid()
        rib.prism([(thickness - 1, thickness - 1), (size - 9, thickness - 1), (size - 9, thickness + 3), (thickness + 3, size - 9), (thickness - 1, size - 9)], 0, 4)
        rib = rib.finish("Tool", Matrix.Rotation(math.radians(90), 4, "X"))
        lowest = min(vertex.co.z for vertex in rib.data.vertices)
        rib.data.transform(Matrix.Translation((0, y + 2, thickness - 1 - lowest)))
        ribs.append(rib)
    boolean(item, ribs, "UNION")
    holes = []
    for distance in (26.0, 46.0):
        holes.append(solid_cone(2.7, 2.7, 20, Matrix.Translation((distance, 0, -5))))
        holes.append(solid_cone(2.7, 2.7, 20, Matrix.Translation((-5, 0, distance)) @ Matrix.Rotation(math.radians(90), 4, "Y")))
    boolean(item, holes)
    center_on_plate(item)
    return [item]


def build_portachiavi(width=74.0, depth=25.0, height=3.0, text="SPARKX", relief=1.2):
    """Portachiavi: a plate and its raised letters, in another color. One change of filament is enough."""
    solid = Solid()
    solid.prism(rounded_rectangle(width, depth, 7), 0, height, [circle(2.8, 32, (-width / 2 + 7.5, 0))])
    plate = solid.finish("Portachiavi")
    letters = solid_text(text, 14.5, relief, Matrix.Translation((5.5, 0, height + relief / 2)))
    letters.name = letters.data.name = "Scritta"
    plate["color"], letters["color"] = 0, 1
    return [plate, letters]


# ---------- Placing ----------

def corners_of(items):
    points = [item.matrix_basis @ vertex.co for item in items for vertex in item.data.vertices]
    low = Vector([min(point[axis] for point in points) for axis in range(3)])
    high = Vector([max(point[axis] for point in points) for axis in range(3)])
    return low, high


def drop_to_plate(item):
    low, _ = corners_of([item])
    item.data.transform(Matrix.Translation((0, 0, -low.z)))


def center_on_plate(item):
    low, high = corners_of([item])
    middle = (low + high) / 2
    item.data.transform(Matrix.Translation((-middle.x, -middle.y, -low.z)))


MODELS = {
    "vaso": build_vaso, "luna": build_luna, "sottovaso": build_sottovaso, "ciotola": build_ciotola,
    "scatola": build_scatola, "supporto": build_supporto, "ingranaggio": build_ingranaggio, "puzzle": build_puzzle,
    "organizer": build_organizer, "portapenne": build_portapenne, "gancio": build_gancio, "fermacavi": build_fermacavi,
    "cubo": build_cubo, "fermaporta": build_fermaporta, "staffa": build_staffa, "portachiavi": build_portachiavi,
}


def build(key):
    """Builds a model again in its own collection."""
    collection = bpy.data.collections.get(key)
    if collection is None:
        collection = bpy.data.collections.new(key)
        bpy.context.scene.collection.children.link(collection)
    for old in list(collection.objects):
        mesh = old.data
        bpy.data.objects.remove(old, do_unlink=True)
        if mesh.users == 0:
            bpy.data.meshes.remove(mesh)
    items = MODELS[key]()
    for item in items:
        for other in list(item.users_collection):
            other.objects.unlink(item)
        collection.objects.link(item)
    return items


def build_all():
    for key in MODELS:
        build(key)


# ---------- Checks ----------

def thinnest_wall(bm, tree, ignored=0.01):
    """
    From the middle of every face through the solid, up to a face that looks the other way: in millimetres. The thinnest
    hundredth of the surface does not count: it is where two sides meet in a point.
    """
    walls = []
    for face in bm.faces:
        _, normal, _, distance = tree.ray_cast(face.calc_center_median() - face.normal * 1e-3, -face.normal)
        if distance is not None and normal.dot(face.normal) < -0.7:
            walls.append((distance, face.calc_area()))
    left = sum(area for _, area in walls) * ignored
    for distance, area in sorted(walls):
        left -= area
        if left <= 0:
            return round(distance, 2)
    return math.inf


def check(item):
    """What a slicer needs: a closed solid, faces that agree about the outside, no parts one inside the other."""
    bm = bmesh.new()
    bm.from_mesh(item.data)
    bm.transform(item.matrix_basis)
    bm.faces.ensure_lookup_table()
    open_edges = sum(1 for edge in bm.edges if not edge.is_manifold)
    flipped_edges = sum(1 for edge in bm.edges if edge.is_manifold and not edge.is_contiguous)
    flat_faces = sum(1 for face in bm.faces if face.calc_area() < 1e-7)
    tree = BVHTree.FromBMesh(bm, epsilon=0.0)
    crossings = 0
    for first, second in tree.overlap(tree):
        if first < second:
            one, other = bm.faces[first], bm.faces[second]
            if not set(one.verts) & set(other.verts):
                crossings += 1
    result = {
        "faces": len(bm.faces), "open_edges": open_edges, "flipped_edges": flipped_edges, "flat_faces": flat_faces,
        "crossings": crossings, "volume": bm.calc_volume(signed=True), "area": sum(face.calc_area() for face in bm.faces),
        "wall": thinnest_wall(bm, tree),
    }
    bm.free()
    return result


def check_all(keys=None):
    results = {}
    for key in keys or MODELS:
        items = list(bpy.data.collections[key].objects)
        low, high = corners_of(items)
        parts = {item.name: check(item) for item in items}
        results[key] = {
            "size": [round(value, 2) for value in high - low],
            "lowest": round(low.z, 4),
            "volume": sum(part["volume"] for part in parts.values()),
            "area": sum(part["area"] for part in parts.values()),
            "problems": {
                name: {test: part[test] for test in ("open_edges", "flipped_edges", "flat_faces", "crossings") if part[test]}
                for name, part in parts.items()
                if part["volume"] <= 0 or any(part[test] for test in ("open_edges", "flipped_edges", "flat_faces", "crossings"))
            },
            "wall": min(part["wall"] for part in parts.values()),
            "faces": sum(part["faces"] for part in parts.values()),
            "parts": len(parts),
        }
    return results


# ---------- Pictures ----------

# Colors of the filaments, as the slicer knows them
COLORS = {
    "vaso": ["#14B8A6"], "luna": ["#F1F5F9"], "sottovaso": ["#C2683C"], "ciotola": ["#F97316"], "scatola": ["#2563EB"],
    "supporto": ["#EC4899"], "ingranaggio": ["#22C55E"], "puzzle": ["#FACC15", "#6D4AA5"], "organizer": ["#475569"],
    "portapenne": ["#EC4899"], "gancio": ["#475569"], "fermacavi": ["#22C55E"], "cubo": ["#F1F5F9"],
    "fermaporta": ["#0EA5E9"], "staffa": ["#DC2626"], "portachiavi": ["#1E293B", "#14B8A6"],
}
# The pictures to take: a model with its colors, or with those of another print of it
PICTURES = {key: (key, colors) for key, colors in COLORS.items()}
PICTURES["vaso_bozza"] = ("vaso", ["#F97316"])
PICTURES["supporto_petg"] = ("supporto", ["#475569"])


def linear(code):
    """A color as Blender wants it: linear, from 0 to 1."""
    values = [int(code[i:i + 2], 16) / 255 for i in (1, 3, 5)]
    return [value / 12.92 if value <= 0.04045 else ((value + 0.055) / 1.055) ** 2.4 for value in values]


def filament_material(code):
    name = f"Filament {code}"
    material = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    material.use_nodes = True
    surface = next(node for node in material.node_tree.nodes if node.type == "BSDF_PRINCIPLED")
    surface.inputs["Base Color"].default_value = (*linear(code), 1)
    surface.inputs["Roughness"].default_value = 0.42
    material.diffuse_color = (*linear(code), 1)
    return material


def paint(key, colors):
    for item in bpy.data.collections[key].objects:
        item.data.materials.clear()
        item.data.materials.append(filament_material(colors[item.get("color", 0)]))


def shade(key):
    """The curved parts look smooth, the edges stay sharp."""
    for item in bpy.data.collections[key].objects:
        mesh = item.data
        if key == "ciotola":  # Its facets are what it is about
            mesh.shade_flat()
            continue
        mesh.shade_smooth()
        mesh.set_sharp_from_angle(angle=math.radians(32))


def studio():
    """Lights and camera of the thumbnails, always the same."""
    scene = bpy.context.scene
    collection = bpy.data.collections.get("studio")
    if collection is None:
        collection = bpy.data.collections.new("studio")
        scene.collection.children.link(collection)
        for name, energy, direction, angle in (
            ("Key", 2.3, (-0.75, -0.75, 1.1), 12), ("Fill", 0.45, (1.3, -0.5, 0.5), 60), ("Rim", 0.8, (0.6, 1.2, 0.7), 40),
        ):
            lamp = bpy.data.lights.new(name, "SUN")
            lamp.energy = energy
            lamp.angle = math.radians(angle)
            holder = bpy.data.objects.new(name, lamp)
            holder.rotation_euler = Vector(direction).to_track_quat("Z", "Y").to_euler()
            collection.objects.link(holder)
        camera = bpy.data.objects.new("Thumbnail camera", bpy.data.cameras.new("Thumbnail camera"))
        camera.data.type = "ORTHO"
        camera.data.clip_end = 5000
        collection.objects.link(camera)
    world = scene.world or bpy.data.worlds.new("World")
    scene.world = world
    world.use_nodes = True
    background = next(node for node in world.node_tree.nodes if node.type == "BACKGROUND")
    background.inputs["Color"].default_value = (0.8, 0.88, 1.0, 1)
    background.inputs["Strength"].default_value = 0.42
    scene.view_settings.view_transform = "Standard"
    scene.render.engine = "BLENDER_EEVEE"
    scene.render.film_transparent = True
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGBA"
    return bpy.data.objects["Thumbnail camera"]


# Where to look at a model from, when the usual point does not tell what it is: turn and height in degrees
VIEWS = {
    "vaso": (-35, 18), "luna": (-35, 8), "organizer": (-32, 42), "puzzle": (-28, 48), "portachiavi": (-20, 52),
    "gancio": (55, 32), "supporto": (-125, 20), "staffa": (52, 26), "cubo": (32, 26), "sottovaso": (-35, 34), "scatola": (-38, 34), "ingranaggio": (-30, 40),
}


def aim(camera, items, turn, height, margin=1.06):
    """An orthographic view that holds the objects, whatever their size."""
    turn, height = math.radians(turn), math.radians(height)
    direction = Vector((math.sin(turn) * math.cos(height), -math.cos(turn) * math.cos(height), math.sin(height)))
    camera.rotation_euler = direction.to_track_quat("Z", "Y").to_euler()
    bpy.context.view_layer.update()
    axes = camera.rotation_euler.to_matrix()
    right, up = axes.col[0], axes.col[1]
    points = [item.matrix_world @ vertex.co for item in items for vertex in item.data.vertices]
    across = [point.dot(right) for point in points]
    upwards = [point.dot(up) for point in points]
    middle = right * (max(across) + min(across)) / 2 + up * (max(upwards) + min(upwards)) / 2
    camera.location = middle + direction * 1500
    camera.data.ortho_scale = max(max(across) - min(across), max(upwards) - min(upwards)) * margin


def write_png(path, pixels):
    """A small file for an array of rows, columns and RGBA bytes: every row is written as what changes from its neighbours."""
    height, width, channels = pixels.shape
    raw = pixels.reshape(height, -1).astype(np.int16)
    left, up, corner = np.zeros_like(raw), np.zeros_like(raw), np.zeros_like(raw)
    left[:, channels:] = raw[:, :-channels]
    up[1:] = raw[:-1]
    corner[1:, channels:] = raw[:-1, :-channels]
    guess = left + up - corner
    nearest = np.abs(np.stack([guess - left, guess - up, guess - corner])).argmin(axis=0)
    filters = [raw, raw - left, raw - up, raw - (left + up) // 2, raw - np.choose(nearest, [left, up, corner])]
    rows = []
    for y in range(height):
        options = [(option[y] & 255).astype(np.uint8) for option in filters]
        weights = [np.abs(option.astype(np.int8).astype(int)).sum() for option in options]
        best = weights.index(min(weights))
        rows.append(bytes([best]) + options[best].tobytes())

    def chunk(kind, content):
        return struct.pack(">I", len(content)) + kind + content + struct.pack(">I", zlib.crc32(kind + content))

    header = struct.pack(">IIBBBBB", width, height, 8, 6, 0, 0, 0)
    content = chunk(b"IHDR", header) + chunk(b"IDAT", zlib.compress(b"".join(rows), 9)) + chunk(b"IEND", b"")
    Path(path).write_bytes(b"\x89PNG\r\n\x1a\n" + content)


def shrink_png(path, step=4):
    """Rounds the shades that the eye does not tell apart: the file gets to a third. Slicers make small thumbnails too."""
    picture = bpy.data.images.load(str(path))
    width, height = picture.size
    pixels = np.array(picture.pixels[:]).reshape(height, width, 4)[::-1]
    bpy.data.images.remove(picture)
    values = np.rint(pixels * 255).astype(int)
    values[..., :3] = np.minimum(255, (values[..., :3] + step // 2) // step * step)
    values[values[..., 3] == 0] = 0
    write_png(path, values.astype(np.uint8))


def render_thumbnail(name, path, size=300):
    key, colors = PICTURES[name]
    scene = bpy.context.scene
    camera = studio()
    for collection in scene.collection.children:
        collection.hide_render = collection.name not in (key, "studio")
        collection.hide_viewport = collection.hide_render
    paint(key, colors)
    shade(key)
    bpy.context.view_layer.update()
    turn, height = VIEWS.get(key, (-35, 28))
    aim(camera, list(bpy.data.collections[key].objects), turn, height)
    scene.camera = camera
    scene.render.resolution_x = scene.render.resolution_y = size
    scene.render.resolution_percentage = 100
    scene.render.filepath = str(path)
    bpy.ops.render.render(write_still=True)
    shrink_png(path)


# ---------- Files ----------

def export_stl(folder):
    """One file for every model, with all of its parts in their place."""
    for key in MODELS:
        for item in bpy.context.selected_objects:
            item.select_set(False)
        for collection in bpy.context.scene.collection.children:
            collection.hide_viewport = collection.name != key
        bpy.context.view_layer.update()
        for item in bpy.data.collections[key].objects:
            item.select_set(True)
        bpy.ops.wm.stl_export(filepath=f"{folder}/{key}.stl", export_selected_objects=True, apply_modifiers=True)
    for collection in bpy.context.scene.collection.children:
        collection.hide_viewport = False


def show_on_a_table(columns=6, step=260):
    """In the saved file the models are next to each other instead of all in the same place."""
    for number, key in enumerate(MODELS):
        x, y = number % columns * step, -(number // columns) * step
        collection = bpy.data.collections[key]
        for item in collection.objects:
            home = item.get("home")
            if home is None:
                item["home"] = home = list(item.location)
            item.location = (home[0] + x, home[1] + y, home[2])


def tidy_file():
    """How the saved file opens: in millimetres, with every model painted and on the table, and nothing left over."""
    scene = bpy.context.scene
    scene.unit_settings.system = "METRIC"
    scene.unit_settings.scale_length = 0.001
    scene.unit_settings.length_unit = "MILLIMETERS"
    for collection in scene.collection.children:
        collection.hide_render = collection.hide_viewport = collection.name == "camera"
    for key in MODELS:
        paint(key, COLORS[key])
        shade(key)
    show_on_a_table()
    for screen in bpy.data.screens:
        for area in screen.areas:
            for space in area.spaces:
                if space.type == "VIEW_3D":
                    space.clip_start, space.clip_end = 1, 20000
    bpy.ops.outliner.orphans_purge(do_recursive=True)
