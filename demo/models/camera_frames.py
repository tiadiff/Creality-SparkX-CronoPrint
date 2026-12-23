"""What the camera of the simulated printer sees: every model on the plate, printed up to some heights.

Run it inside Blender after build_models.py, in the same namespace:
    exec(compile(open(path, encoding="utf-8").read(), path, "exec"))
    render_camera_frames(folder)

The unfinished prints are the real solids cut at a height and closed again. The printer is only a stage: it has the
measures of no real machine.
"""

# How much of the height is printed in every picture. The last one is the finished print, with the head parked
FRAMES = [0.08, 0.25, 0.42, 0.58, 0.75, 0.92, 1.0]

PLATE = 260.0
HEAD = (46.0, 40.0, 62.0)
NOZZLE_LENGTH = 13.0
MOVING = ("Plate", "Line", "Printed")  # The head goes left, right and up: the plate goes back and forth


def stage_material(name, code, roughness=0.5, metallic=0.0, emission=0.0):
    material = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    material.use_nodes = True
    surface = next(node for node in material.node_tree.nodes if node.type == "BSDF_PRINCIPLED")
    surface.inputs["Base Color"].default_value = (*linear(code), 1)
    surface.inputs["Roughness"].default_value = roughness
    surface.inputs["Metallic"].default_value = metallic
    surface.inputs["Emission Color"].default_value = (*linear(code), 1)
    surface.inputs["Emission Strength"].default_value = emission
    return material


def stage_block(name, size, center, radius, material):
    """A box with rounded sides, that stands on nothing: its centre is where it is asked to be."""
    solid = Solid()
    solid.prism(rounded_rectangle(size[0], size[1], radius), 0, size[2])
    item = solid.finish(name)
    item.data.transform(Matrix.Translation((0, 0, -size[2] / 2)))
    item.location = center
    item.data.materials.append(material)
    item.data.shade_smooth()
    item.data.set_sharp_from_angle(angle=math.radians(32))
    return item


def stage():
    """The plate, the rails and the head of a printer, with the lights and the camera."""
    scene = bpy.context.scene
    collection = bpy.data.collections.get("camera")
    if collection is not None:
        return collection
    collection = bpy.data.collections.new("camera")
    scene.collection.children.link(collection)

    dark = stage_material("Stage dark", "#262B34", 0.5)
    light = stage_material("Stage light", "#3D4552", 0.45)
    plate = stage_material("Stage plate", "#5A4C36", 0.8)
    grid = stage_material("Stage grid", "#8A7857", 0.9)
    metal = stage_material("Stage metal", "#8C96A5", 0.32, 0.9)
    brass = stage_material("Stage brass", "#D09A48", 0.3, 0.6)
    lamp = stage_material("Stage lamp", "#34D399", 0.4, 0.0, 1.0)
    room = stage_material("Stage room", "#000000", 1.0)  # It only shines, a little: no line between floor and wall
    glow = next(node for node in room.node_tree.nodes if node.type == "BSDF_PRINCIPLED").inputs
    glow["Emission Color"].default_value = (*linear("#1A1F28"), 1)
    glow["Emission Strength"].default_value = 1.0
    glow["Specular IOR Level"].default_value = 0.0

    parts = [
        stage_block("Plate", (PLATE, PLATE, 4), (0, 0, -2), 6, plate),
        stage_block("Base", (PLATE + 60, PLATE + 110, 30), (0, 10, -34), 14, dark),
        stage_block("Table", (12000, 12000, 4), (0, 0, -52), 1, room),
        stage_block("Room", (12000, 4, 6000), (0, 900, 2900), 1, room),
        stage_block("Post left", (24, 34, 420), (-PLATE / 2 - 40, 62, 160), 4, dark),
        stage_block("Post right", (24, 34, 420), (PLATE / 2 + 40, 62, 160), 4, dark),
        stage_block("Rail", (PLATE + 90, 16, 22), (0, 40, 0), 3, metal),
        stage_block("Head", HEAD, (0, 0, 0), 7, dark),
        stage_block("Head foot", (22, 24, 10), (0, 0, 0), 4, light),
        stage_block("Head lamp", (24, 1.6, 3), (0, 0, 0), 0.7, lamp),
    ]
    for name, radius, material in (("Head fan", 15.0, light), ("Head fan hub", 5.5, dark)):
        fan = Solid()
        fan.prism(circle(radius, 48), 0, 1.6)
        fan = fan.finish(name, Matrix.Rotation(math.radians(90), 4, "X"))
        fan.data.transform(Matrix.Translation((0, 0, -radius)))
        fan.data.materials.append(material)
        parts.append(fan)
    for number in range(1, 5):  # A line every five centimetres
        offset = -PLATE / 2 + number * PLATE / 5
        parts.append(stage_block(f"Line X{number}", (PLATE - 20, 0.8, 0.1), (0, offset, 0.02), 0.3, grid))
        parts.append(stage_block(f"Line Y{number}", (0.8, PLATE - 20, 0.1), (offset, 0, 0.02), 0.3, grid))
    nozzle = Solid()
    rings = [nozzle.ring(circle(radius, 32), z) for radius, z in ((0.6, 0), (4.2, 4.5), (4.2, NOZZLE_LENGTH))]
    for low, high in pairwise(rings):
        nozzle.wall(low, high)
    nozzle.cap(rings[0])
    nozzle.cap(rings[-1])
    nozzle = nozzle.finish("Nozzle")
    nozzle.data.materials.append(brass)
    parts.append(nozzle)
    for part in parts:
        collection.objects.link(part)

    for name, energy, direction, angle in (
        ("Camera key", 2.6, (-0.5, -0.65, 1.0), 14), ("Camera fill", 0.7, (0.9, -0.8, 0.5), 60), ("Camera rim", 1.2, (0.5, 1.0, 0.9), 30),
    ):
        light = bpy.data.lights.new(name, "SUN")
        light.energy = energy
        light.angle = math.radians(angle)
        holder = bpy.data.objects.new(name, light)
        holder.rotation_euler = Vector(direction).to_track_quat("Z", "Y").to_euler()
        collection.objects.link(holder)

    camera = bpy.data.objects.new("Printer camera", bpy.data.cameras.new("Printer camera"))
    camera.data.clip_end = 8000
    camera.data.lens = 29
    camera.location = (-215, -330, 215)
    camera.rotation_euler = (Vector((6, 0, 52)) - camera.location).to_track_quat("-Z", "Y").to_euler()
    collection.objects.link(camera)
    return collection


def printed_part(item, height, middle):
    """A copy of a solid cut at a height, closed where it was cut, and the points of the cut."""
    bm = bmesh.new()
    bm.from_mesh(item.data)
    bm.transform(Matrix.Translation((-middle.x, -middle.y, 0)) @ item.matrix_basis)
    result = bmesh.ops.bisect_plane(
        bm, geom=bm.verts[:] + bm.edges[:] + bm.faces[:], plane_co=(0, 0, height), plane_no=(0, 0, 1), clear_outer=True)
    cut = [edge for edge in result["geom_cut"] if isinstance(edge, bmesh.types.BMEdge)]
    points = [vertex.co.copy() for edge in cut for vertex in edge.verts]
    if cut:
        bmesh.ops.triangle_fill(bm, use_beauty=True, edges=cut)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    mesh = bpy.data.meshes.new("Printed")
    bm.to_mesh(mesh)
    bm.free()
    mesh.materials.append(item.data.materials[0])
    if item.data.polygons[0].use_smooth:
        mesh.shade_smooth()
        mesh.set_sharp_from_angle(angle=math.radians(32))
    return bpy.data.objects.new("Printed", mesh), points


def place_head(z, x, y):
    """The nozzle on a point of the print: the head above it, the rail behind, and the plate moved to bring it there."""
    objects = bpy.data.objects
    objects["Nozzle"].location = (x, 0, z)
    middle = z + NOZZLE_LENGTH + HEAD[2] / 2
    front = -HEAD[1] / 2
    objects["Head"].location = (x, 0, middle)
    objects["Head foot"].location = (x, 0, z + NOZZLE_LENGTH - 3)
    objects["Head fan"].location = (x, front, middle + 8)
    objects["Head fan hub"].location = (x, front - 0.8, middle + 8)
    objects["Head lamp"].location = (x, front, middle - 21)
    objects["Rail"].location = (0, 32, middle + 4)
    for item in bpy.data.collections["camera"].objects:
        if item.name.startswith(MOVING):
            home = item.get("home_y")
            if home is None:
                item["home_y"] = home = item.location.y
            item.location.y = home - y


def clear_plate(collection):
    for old in [item for item in collection.objects if item.name.startswith("Printed")]:
        mesh = old.data
        bpy.data.objects.remove(old, do_unlink=True)
        bpy.data.meshes.remove(mesh)


def print_up_to(name, frame, collection):
    """Puts the unfinished model on the plate, and the nozzle on the line that it is printing."""
    key, colors = PICTURES[name]
    paint(key, colors)
    shade(key)
    items = list(bpy.data.collections[key].objects)
    low, high = corners_of(items)
    middle = (low + high) / 2
    share = FRAMES[frame]
    top = max(0.6, share * high.z)
    points = []
    for item in items:
        part, cut = printed_part(item, top if share < 1 else high.z + 1, middle)
        if len(part.data.vertices) == 0:  # The letters of the key ring start higher than this
            mesh = part.data
            bpy.data.objects.remove(part)
            bpy.data.meshes.remove(mesh)
            continue
        collection.objects.link(part)
        points += cut
    if share < 1 and points:
        around = sorted(points, key=lambda point: math.atan2(point.y, point.x))
        point = around[int(len(around) * ((frame * 0.37 + 0.62) % 1))]  # Somewhere else in every picture
        place_head(top, point.x, point.y)
    else:
        place_head(min(high.z + 45, 215), -PLATE / 2 + 32, 30)


def render_camera_frame(name, frame, path, width=640, height=360):
    """A picture of the model printed up to a part of its height. Without a model, of the empty plate."""
    scene = bpy.context.scene
    collection = stage()
    studio()
    for other in scene.collection.children:
        other.hide_render = other.name != "camera"
    clear_plate(collection)
    if name is None:
        place_head(70, -PLATE / 2 + 32, 30)
    else:
        print_up_to(name, frame, collection)

    scene.camera = bpy.data.objects["Printer camera"]
    scene.render.film_transparent = False
    scene.render.resolution_x, scene.render.resolution_y = width, height
    scene.render.resolution_percentage = 100
    settings = scene.render.image_settings
    settings.file_format = "WEBP"
    settings.color_mode = "RGB"
    settings.quality = 82
    scene.render.filepath = str(path)
    bpy.ops.render.render(write_still=True)


def render_camera_frames(folder):
    render_camera_frame(None, None, f"{folder}/empty.webp")
    for name in PICTURES:
        for frame in range(len(FRAMES)):
            render_camera_frame(name, frame, f"{folder}/{name}_{frame}.webp")
    clear_plate(stage())
