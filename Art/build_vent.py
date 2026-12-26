"""Builds the Air Vent and its fan, and exports them.

Usage: blender --background --factory-startup --python build_vent.py -- <Art folder> <preview folder>
The tools in block_tools.py model a 25 cm cube round the origin with its face towards -Y. The vent is modelled that way
too, ten times too small: the back half of that cube, a slab as wide and high as a large block and half as deep. The
fan fills its front, one of the two largest faces; the large conveyor port is in the middle of the other. It is then
turned half round (so the fan looks to the game's front and the port to its back), enlarged, and moved so that its
middle is where the game expects it for a block an even number of cells wide: (0.125, 0.125, 0.125).

Everything in the material EmissiveGreen is the indicator: the plugin shows it red, yellow, blue or green.
The fan is a model of its own, round its own middle, because the plugin turns it.
"""
import os
import sys

ART, PREVIEW = sys.argv[sys.argv.index("--") + 1:][:2]
exec(compile(open(os.path.join(ART, "block_tools.py"), encoding="utf-8").read(), "block_tools.py", "exec"), globals())

SCENE, NAME, FAN = "Air Vent", "AirVent250", "AirVentFan"
BLUE = "ScreenBlue"                 # the control panel's screen: a part of its own, which the plugin gives its blue
MATERIALS[BLUE] = ((0.03, 0.2, 1.0), 0.0, 0.5, 2.5, 5.0)
SIZE, MIDDLE = 10.0, Vector((0.125, -0.125, 0.125))
F = 0.0                             # the vent's front face: it is the back half of the cube
R = 0.084                           # the fan opening, in the middle of the front
PANEL_X, PANEL_Z0, PANEL_Z1 = 0.046, -0.1215, -0.0925   # the control panel under the fan: 92 cm by 29 cm, as on the stock blocks
DEEP, FAN_AT = F + 0.070, F + 0.030     # back of the opening; where the fan turns
PORT, PORT_R = 0.085, 0.075         # the large conveyor port in the middle of the back: half width of its frame, radius
SLOT0, SLOT1 = 0.103, 0.117         # the light bars beside the opening
LIGHT = 0.085                       # half their length


def shell(scene, detail):
    p = Part()
    p.box((-H, F, -H), (H, H, H), PAINT, bevel=0.004, segments=2 if detail else 1)
    body = scratch(scene, "shell", p.mesh("shell", True))
    cutters = [cutter_round(scene, R, F - 0.01, DEEP, 64 if detail else 24, (0, 0)),
               cutter_box(scene, (-PORT, H - 0.006, -PORT), (PORT, H + 0.01, PORT)),
               cutter_box(scene, (-0.090, F + 0.006, H - 0.003), (0.090, F + 0.018, H + 0.01))]   # light bar on top, behind the front edge
    for s in (-1, 1):
        a, b = sorted((s * SLOT0, s * SLOT1))
        cutters.append(cutter_box(scene, (a, F - 0.01, -LIGHT), (b, F + 0.004, LIGHT)))
    if detail:
        cutters.append(cutter_box(scene, (-0.095, F + 0.040, H - 0.006), (0.095, H - 0.020, H + 0.01)))   # cooling fins on top
        for s in (-1, 1):   # louvres in the sides
            inner, outer = sorted((s * (H - 0.007), s * (H + 0.01)))
            cutters.append(cutter_box(scene, (inner, F + 0.035, -0.095), (outer, H - 0.020, 0.095)))
    return cut(scene, body, cutters)


def fittings(detail):
    solid, flat = Part(), Part()   # flat pieces face the right way already; only the solids get their normals redone
    n = 64 if detail else 24
    # the rim of the opening and the protective grid in it
    for k in range(n):
        a, b = 2 * math.pi * k / n, 2 * math.pi * (k + 1) / n
        flat.flat([(r * math.cos(t), r * math.sin(t)) for r, t in ((R, a), (R + 0.006, a), (R + 0.006, b), (R, b))], F - 0.0003, METAL)
    step = 0.011 if detail else 0.023
    k = -int(R / step)
    while k * step < R:
        d = k * step
        w = math.sqrt(max(R * R - d * d, 0)) + 0.001
        if w > 0.015:
            solid.box((-w, F + 0.003, d - 0.0012), (w, F + 0.007, d + 0.0012), METAL)
        k += 1
    for x in ((-0.060, -0.030, 0, 0.030, 0.060) if detail else (-0.042, 0, 0.042)):
        w = math.sqrt(R * R - x * x) + 0.001
        solid.box((x - 0.0016, F + 0.0015, -w), (x + 0.0016, F + 0.0085, w), METAL)
    solid.lathe([(0.017, F + 0.0005), (0.017, F + 0.009), (0, F + 0.009)] if not detail else
                [(0.014, F + 0.0003), (0.017, F + 0.002), (0.017, F + 0.009), (0, F + 0.009)], METAL, 20, (0, 0), cap=False)
    flat.flat([(0.017 * math.cos(2 * math.pi * i / 20), 0.017 * math.sin(2 * math.pi * i / 20)) for i in range(20)], F + 0.0003 if detail else F + 0.0005, METAL)
    # the motor the fan sits on, with its three struts, at the back of the opening
    solid.lathe([(0.026, DEEP + 0.0005), (0.026, FAN_AT + 0.014), (0.020, FAN_AT + 0.010), (0, FAN_AT + 0.010)], DARK, 24, (0, 0))
    if detail:
        for i in range(3):
            t = math.pi / 2 + 2 * math.pi * i / 3
            b = bmesh.ops.create_cube(solid.bm, size=1)["verts"]
            turn = Matrix.Rotation(-t, 4, "Y")   # round the fan's axis
            for v in b:
                v.co = Vector((0, DEEP - 0.012, 0)) + turn @ Vector((0.055 + v.co.x * 0.064, v.co.y * 0.006, v.co.z * 0.006))
            solid._finish({f for v in b for f in v.link_faces}, METAL)
    # the indicator: a bar each side of the opening and one on top
    for s in (-1, 1):
        a, b = sorted((s * (SLOT0 + 0.0012), s * (SLOT1 - 0.0012)))
        solid.box((a, F + 0.0012, -LIGHT + 0.0012), (b, F + 0.0045, LIGHT - 0.0012), GREEN, bevel=0.0006 if detail else 0)
    solid.box((-0.0888, F + 0.0072, H - 0.0035), (0.0888, F + 0.0168, H - 0.0012), GREEN, bevel=0.0006 if detail else 0)
    # the conveyor port's frame: a large port, like the ones on the top and bottom of an oxygen tank
    solid.lathe([(PORT - 0.002, H - 0.0062), (PORT - 0.002, H - 0.0004), (PORT_R, H - 0.0004), (PORT_R, H - 0.0062)], METAL, 40 if detail else 16, (0, 0))
    if detail:
        for sx in (-1, 1):
            for sz in (-1, 1):
                solid.lathe([(0.0045, H - 0.0062), (0.0045, H - 0.0010), (0, H - 0.0006)], METAL, 6, (sx * 0.076, sz * 0.076))
        for k in range(8):   # cooling fins on top
            x = -0.084 + k * 0.024
            solid.box((x - 0.0035, F + 0.044, H - 0.0062), (x + 0.0035, H - 0.024, H - 0.0008), METAL)
        for s in (-1, 1):    # louvres in the sides
            a, b = sorted((s * (H - 0.0072), s * (H - 0.0012)))
            for k in range(11):
                z = -0.085 + k * 0.017
                solid.box((a, F + 0.038, z - 0.003), (b, H - 0.023, z + 0.003), METAL)
    return [solid.mesh("solids", True), flat.mesh("flats")]


def far_model():
    solid, flat = Part(), Part()
    solid.box((-H, F, -H), (H, H, H), PAINT, bevel=0.004)
    y = F - 0.0004
    flat.flat([(R * math.cos(math.pi * k / 6), R * math.sin(math.pi * k / 6)) for k in range(12)], y, DARK)
    for s in (-1, 1):
        a, b = sorted((s * SLOT0, s * SLOT1))
        flat.flat([(a, -LIGHT), (b, -LIGHT), (b, LIGHT), (a, LIGHT)], y, GREEN)
    return [solid.mesh("solids", True), flat.mesh("flats")]


def panel(detail):
    """The control panel under the fan: a frame that stands out a little, a blue screen with a few lit lines, and keys.
    An object of its own, because it alone is what the game lights up when the player aims at it. detail None: from afar."""
    solid, flat = Part(), Part()
    if detail is None:
        flat.flat([(-PANEL_X, PANEL_Z0), (PANEL_X, PANEL_Z0), (PANEL_X, PANEL_Z1), (-PANEL_X, PANEL_Z1)], F - 0.0006, BLUE)
        return [flat.mesh("flats")]
    solid.box((-PANEL_X, F - 0.0025, PANEL_Z0), (PANEL_X, F + 0.002, PANEL_Z1), METAL, bevel=0.0008 if detail else 0)
    y = F - 0.0027
    flat.flat([(-0.042, PANEL_Z0 + 0.003), (0.014, PANEL_Z0 + 0.003), (0.014, PANEL_Z1 - 0.003), (-0.042, PANEL_Z1 - 0.003)], y, BLUE)
    if detail:
        for i, w in enumerate((0.040, 0.028, 0.034)):
            z = PANEL_Z1 - 0.008 - i * 0.0065
            flat.flat([(-0.038, z - 0.0012), (-0.038 + w, z - 0.0012), (-0.038 + w, z + 0.0012), (-0.038, z + 0.0012)], y - 0.0002, WHITE)
        for i in range(3):
            for j in range(2):
                x, z = 0.021 + i * 0.008, PANEL_Z0 + 0.008 + j * 0.011
                solid.box((x - 0.003, F - 0.0036, z - 0.004), (x + 0.003, F - 0.0024, z + 0.004), DARK if (i + j) % 2 else WHITE)
    return [solid.mesh("solids", True), flat.mesh("flats")]


def scaffold():
    """The frame shown while the block is being built: the edges of the back half."""
    p = Part()
    a, w, front = 0.112, 0.006, F + 0.013
    for s in (-1, 1):
        for y in (front, a):
            p.box((s * a - w, y - w, -a - w), (s * a + w, y + w, a + w), METAL)          # uprights
            p.box((-a + w, y - w, s * a - w), (a - w, y + w, s * a + w), METAL)
        for t in (-1, 1):
            p.box((s * a - w, front + w, t * a - w), (s * a + w, a - w, t * a + w), METAL)
    return p.mesh("scaffold")


def fan_model():
    """Hub and blades round the origin, turning round Y, its nose towards -Y (the grid)."""
    p = Part()
    p.lathe([(0, -0.014), (0.010, -0.013), (0.019, -0.007), (0.021, 0.0), (0.021, 0.010), (0, 0.010)], METAL, 24)
    for i in range(7):
        b = bmesh.ops.create_cube(p.bm, size=1)["verts"]
        pitch = Matrix.Rotation(math.radians(34), 4, "X")
        turn = Matrix.Rotation(2 * math.pi * i / 7, 4, "Y")
        for v in b:
            wide = 0.022 + 0.022 * (v.co.x + 0.5)    # blades widen towards the tip
            c = pitch @ Vector((0, v.co.y * 0.002, v.co.z * wide))
            v.co = turn @ Vector((0.019 + (v.co.x + 0.5) * 0.062, c.y, c.z))
        p._finish({f for v in b for f in v.link_faces}, DARK)
    return p.mesh("fan", True)

small_join, small_deformed = join, deformed


def full(v):  # turned half round, then size and place
    return Vector((-v.x, -v.y, v.z)) * SIZE + MIDDLE


def turned(v):
    return Vector((-v.x, -v.y, v.z)) * SIZE


def grow(me, to=full):
    """To full size and position, with the texture mapping redone at the stock blocks' texture scale."""
    for v in me.vertices:
        v.co = to(v.co)
    me.update()
    uv = me.uv_layers[0].data
    for f in me.polygons:
        s = MATERIALS[me.materials[f.material_index].name][4]
        k = max(range(3), key=lambda i: abs(f.normal[i]))
        for l in f.loop_indices:
            c = me.vertices[me.loops[l].vertex_index].co
            uv[l].uv = (0.5 + s * (c.y if k == 0 else c.x), 0.5 + s * (c.y if k == 2 else c.z))
    return me


def join(name, meshes):
    return grow(small_join(name, [m for x in meshes for m in (x if isinstance(x, list) else [x])]))


def deformed(source, name):
    """The denting works on the small cube round the origin, so go there and back."""
    small = source.data.copy()
    for v in small.vertices:
        v.co = (v.co - MIDDLE) / SIZE
    holder = bpy.data.objects.new("small", small)
    me = small_deformed(holder, name)
    bpy.data.objects.remove(holder)
    bpy.data.meshes.remove(small)
    for v in me.vertices:
        v.co = Vector((v.co.x, min(v.co.y, 0.0005 - F), v.co.z)) * SIZE + MIDDLE   # turned half round here: the front is towards +Y
    me.update()
    return me


WHOLE_TAGS = {}     # the whole vent is not what lights up; only the panel is
print("TRIANGLES", build())
scene = bpy.data.scenes[SCENE]
for level, (suffix, detail) in enumerate((("", True), ("_LOD1", False), ("_LOD2", None))):
    name = NAME + suffix + "_Panel"
    place(scene, bpy.data.collections[NAME + suffix], name, join(name, panel(detail)), {"SECTION": "TerminalFront"})
    EXTRA[level] = [name]
aim = full(Vector((0, F, 0)))
for ob in scene.objects:
    if ob.type in ("CAMERA", "LIGHT"):
        ob.location = full(ob.location)
        ob.rotation_euler = (aim - ob.location).to_track_quat("-Z", "Y").to_euler()
        if ob.type == "LIGHT":
            ob.data.energy *= SIZE ** 2
            ob.data.size *= SIZE

# the fan, in its place for the pictures
fan = place(scene, scene.collection, FAN, grow(small_join(FAN, [fan_model()]), turned))
fan_at = full(Vector((0, FAN_AT, 0)))
fan.location = fan_at
bpy.context.view_layer.update()
print("FAN AT (game x, y, z)", round(fan_at.x, 4), round(fan_at.z, 4), round(-fan_at.y, 4))
for o in scene.objects:
    if o.type == "MESH":
        cs = [o.matrix_world @ v.co for v in o.data.vertices]
        print("BOUNDS", o.name, [round(min(c[i] for c in cs), 4) for i in range(3)], [round(max(c[i] for c in cs), 4) for i in range(3)])
print("FILES", len(export(os.path.join(ART, "fbx", NAME))))

# the fan's own file, round its own middle
fan.location = (0, 0, 0)
bpy.context.view_layer.update()
layer = scene.view_layers[0]
for o in layer.objects:
    o.select_set(o == fan)
layer.objects.active = fan
os.makedirs(os.path.join(ART, "fbx", FAN, "NonFractured"), exist_ok=True)
bpy.ops.export_scene.fbx(filepath=os.path.join(ART, "fbx", FAN, "NonFractured", FAN + ".fbx"), check_existing=False, use_selection=True, object_types={"MESH"}, use_custom_props=True,
                         apply_scale_options="FBX_SCALE_ALL", use_mesh_modifiers=True, mesh_smooth_type="OFF", add_leaf_bones=False, bake_anim=False)
fan.location = fan_at
bpy.context.view_layer.update()

icon(os.path.join(PREVIEW, NAME + "_icon.png"))
img = bpy.data.images.load(os.path.join(PREVIEW, NAME + "_icon.png"))
w, h = img.size
px = list(img.pixels)
rows = [px[y * w * 4:(y + 1) * w * 4] for y in range(h)][::-1]  # Blender counts rows from the bottom
open(os.path.join(PREVIEW, NAME + ".raw"), "wb").write(bytes(max(0, min(255, round(v * 255))) for r in rows for v in r))
icon(os.path.join(PREVIEW, NAME + "_preview.png"), 700)
bpy.data.images.remove(img)
# from behind, for checking the port
cam = scene.camera
front = cam.location.copy()
cam.location = Vector((2 * MIDDLE.x - front.x, 2 * MIDDLE.y - front.y, front.z))
cam.rotation_euler = (full(Vector((0, H / 2, 0))) - cam.location).to_track_quat("-Z", "Y").to_euler()
icon(os.path.join(PREVIEW, NAME + "_preview_back.png"), 700)
cam.location = front
cam.rotation_euler = (aim - cam.location).to_track_quat("-Z", "Y").to_euler()
bpy.ops.wm.save_as_mainfile(filepath=os.path.join(ART, NAME + ".blend"))
