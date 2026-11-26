"""Dress Dead Drop's Veil Scholar: a Veil Academy student in a midnight + silver uniform.

Body, face, eyes, brows and hair: Quaternius "Universal Base Characters" (CC0).
Animations: Quaternius "Universal Animation Library" (CC0), same 65-bone humanoid rig.
The uniform (shirt, sweater, tie, trousers, shoes, open robe with silver-lined hood, Veil Academy
moon crest, wand) is original and generated here. Garments are fitted from the body mesh itself
(offset along normals, same skin weights), so they follow every animation.

Blender 5.x:
  blender --background --factory-startup --python veil_scholar.py -- \
      UBC_DIR UAL.glb OUT.fbx [PREVIEW_DIR]
"""
import math
import sys
from pathlib import Path

import bmesh
import bpy
from mathutils import Vector

args = sys.argv[sys.argv.index("--") + 1:]
UBC = Path(args[0])
UAL = Path(args[1])
OUT = Path(args[2])
PREVIEW = Path(args[3]) if len(args) > 3 else None
BASE = UBC / "Base Characters/Godot - UE/Superhero_Male_FullBody.gltf"
HAIR = UBC / "Hairstyles/Rigged to Head Bone/glTF (Godot -Unreal)/Hair_SimpleParted.gltf"
SKIN_TEXTURE = UBC / "Base Characters/Textures/T_Superhero_Male_Ligh.png"

# Unity state name <- UAL clip. Strafes reuse the jog; the client turns the body toward movement.
CLIPS = {
    "Idle_Neutral": "Idle_Loop",
    "Walk": "Jog_Fwd_Loop",      # 4 m/s walk speed onchain reads as a jog
    "Run": "Sprint_Loop",        # 6 m/s sprint
    "Cast": "Spell_Simple_Shoot",
    "Cast_Idle": "Spell_Simple_Idle_Loop",
    "Hit": "Hit_Chest",
    "Death": "Death01",
    "Interact": "Interact",
}

bpy.ops.wm.read_factory_settings(use_empty=True)

# --- Animations from the library -------------------------------------------------------------
# Same 65 bone names as the base characters, but some rest orientations and all proportions differ,
# so each clip is retargeted by baking: the character's bones copy the library rig's world-space
# rotations (and the pelvis position, scaled to the character's height).
bpy.ops.import_scene.gltf(filepath=str(UAL))
anim_rig = next(o for o in bpy.data.objects if o.type == "ARMATURE")
for o in list(bpy.data.objects):
    if o.type == "MESH":
        bpy.data.objects.remove(o, do_unlink=True)
if anim_rig.animation_data:
    anim_rig.animation_data.action = None
wanted = {src: dst for dst, src in CLIPS.items()}
for action in list(bpy.data.actions):
    base = action.name.split("|")[-1].split(".")[0]
    if base in wanted:
        action.name = wanted[base]
        action.use_fake_user = True
    else:
        bpy.data.actions.remove(action)
missing = set(CLIPS) - {a.name for a in bpy.data.actions}
if missing:
    raise SystemExit(f"missing clips: {missing}")
# --- Body, eyes, brows, hair (their rig becomes the character rig) ---------------------------
before = set(bpy.data.objects)
bpy.ops.import_scene.gltf(filepath=str(BASE))
base_objects = [o for o in bpy.data.objects if o not in before]
rig = next(o for o in base_objects if o.type == "ARMATURE")
rig.name = "Veil Scholar"
before = set(bpy.data.objects)
bpy.ops.import_scene.gltf(filepath=str(HAIR))
hair_objects = [o for o in bpy.data.objects if o not in before]
meshes = {}
for o in base_objects + hair_objects:
    if o.type != "MESH":
        continue
    if o.name.startswith("Icosphere"):
        bpy.data.objects.remove(o, do_unlink=True)
        continue
    world = o.matrix_world.copy()
    o.parent = rig
    o.matrix_world = world
    for mod in o.modifiers:
        if mod.type == "ARMATURE":
            mod.object = rig
    if not any(m.type == "ARMATURE" for m in o.modifiers):
        o.modifiers.new("Armature", "ARMATURE").object = rig
    meshes[o.name] = o
for o in [o for o in bpy.data.objects if o.type == "ARMATURE" and o not in (rig, anim_rig)]:
    bpy.data.objects.remove(o, do_unlink=True)

body = meshes["SuperHero_Male"]
body.name = "Scholar Body"
hair = meshes["Hair_SimpleParted"]
if "Head" not in hair.vertex_groups:  # rigged-to-head hair: make sure it follows the head
    group = hair.vertex_groups.new(name="Head")
    group.add(range(len(hair.data.vertices)), 1.0, "REPLACE")


# --- Retarget: bake every library clip onto the character rig -------------------------------
scale = rig.data.bones["pelvis"].head_local.z / anim_rig.data.bones["pelvis"].head_local.z
anim_rig.scale = (scale, scale, scale)
bpy.context.view_layer.update()
for pb in rig.pose.bones:
    c = pb.constraints.new("COPY_ROTATION")
    c.target, c.subtarget = anim_rig, pb.name
    c.target_space = c.owner_space = "WORLD"
    if pb.name in ("pelvis", "root"):
        c = pb.constraints.new("COPY_LOCATION")
        c.target, c.subtarget = anim_rig, pb.name
        c.target_space = c.owner_space = "WORLD"
source_actions = list(bpy.data.actions)
anim_rig.animation_data_create()
bpy.context.view_layer.objects.active = rig
rig.select_set(True)
bpy.ops.object.mode_set(mode="POSE")
bpy.ops.pose.select_all(action="SELECT")
baked = []
for action in source_actions:
    anim_rig.animation_data.action = action
    if action.slots:
        anim_rig.animation_data.action_slot = action.slots[0]
    start, end = (int(round(x)) for x in action.frame_range)
    if rig.animation_data:
        rig.animation_data.action = None
    bpy.ops.nla.bake(frame_start=start, frame_end=end, only_selected=False, visual_keying=True,
                     clear_constraints=False, use_current_action=False, bake_types={"POSE"})
    out = rig.animation_data.action
    name = action.name
    action.name = name + "_src"
    out.name = name
    out.use_fake_user = True
    baked.append(out)
    rig.animation_data.action = None
bpy.ops.object.mode_set(mode="OBJECT")
for pb in rig.pose.bones:
    for c in list(pb.constraints):
        pb.constraints.remove(c)
for action in source_actions:
    bpy.data.actions.remove(action)
bpy.data.objects.remove(anim_rig, do_unlink=True)

# --- Materials (names are what Unity remaps to URP materials) --------------------------------
def material(name, color, roughness=.8, metallic=0.0, emission=None):
    m = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    m.use_nodes = True
    bsdf = m.node_tree.nodes.get("Principled BSDF")
    bsdf.inputs["Base Color"].default_value = color
    bsdf.inputs["Roughness"].default_value = roughness
    bsdf.inputs["Metallic"].default_value = metallic
    if emission:
        bsdf.inputs["Emission Color"].default_value = emission
        bsdf.inputs["Emission Strength"].default_value = 3.0
    m.diffuse_color = color
    return m


MAT = {
    "robe": material("Midnight Twill", (.012, .014, .028, 1), .86),
    "lining": material("Silver Lining", (.48, .32, .17, 1), .34, .75),
    "sweater": material("Charcoal Knit", (.05, .052, .06, 1), .95),
    "shirt": material("White Cotton", (.86, .87, .88, 1), .7),
    "trousers": material("Grey Flannel", (.035, .036, .042, 1), .9),
    "shoes": material("Black Leather", (.012, .011, .013, 1), .35),
    "tie_a": material("Tie Midnight", (.02, .035, .11, 1), .6),
    "tie_b": material("Tie Silver", (.6, .63, .7, 1), .4, .4),
    "glow": material("Ward Light", (.8, .88, 1, 1), .3, emission=(.75, .85, 1, 1)),
    "wood": material("Wand Wood", (.07, .04, .025, 1), .55),
}
# Rename the base pack's materials so Unity can find them.
for m in body.data.materials:
    if m:
        m.name = "Scholar Skin"
for m in meshes["Eyes"].data.materials:
    if m:
        m.name = "Scholar Eyes"
for m in meshes["Eyebrows"].data.materials:
    if m:
        m.name = "Scholar Brows"
for m in hair.data.materials:
    if m:
        m.name = "Scholar Hair"
# The pack's hair/brow textures are greyscale (meant to be tinted): dark-brown tint.
HAIR_TINT = (.075, .045, .028, 1)
for obj in (hair, meshes["Eyebrows"]):
    for m in obj.data.materials:
        if not m or not m.use_nodes:
            continue
        nodes, links = m.node_tree.nodes, m.node_tree.links
        bsdf = nodes.get("Principled BSDF")
        src = bsdf.inputs["Base Color"].links[0].from_socket if bsdf.inputs["Base Color"].links else None
        mix = nodes.new("ShaderNodeMix")
        mix.data_type, mix.blend_type = "RGBA", "MULTIPLY"
        mix.inputs["Factor"].default_value = 1.0
        mix.inputs[7].default_value = HAIR_TINT
        if src:
            links.new(src, mix.inputs[6])
        else:
            mix.inputs[6].default_value = (1, 1, 1, 1)
        links.new(mix.outputs[2], bsdf.inputs["Base Color"])
# Lighter skin texture from the pack (CC0), for the preview; Unity assigns its own copy.
if SKIN_TEXTURE.exists():
    for node in body.data.materials[0].node_tree.nodes:
        if node.type == "TEX_IMAGE" and node.image and "Male_Dark" in node.image.name:
            node.image = bpy.data.images.load(str(SKIN_TEXTURE))

# --- Garments fitted from the body -----------------------------------------------------------
group_names = [g.name for g in body.vertex_groups]


def weights(v):
    return {group_names[g.group]: g.weight for g in v.groups}


TORSO = {"spine_01", "spine_02", "spine_03", "clavicle_l", "clavicle_r"}
ARMS = {"upperarm_l", "upperarm_r", "lowerarm_l", "lowerarm_r"}
LEGS = {"pelvis", "thigh_l", "thigh_r", "calf_l", "calf_r"}
FEET = {"foot_l", "foot_r", "ball_l", "ball_r", "ball_leaf_l", "ball_leaf_r"}

body_mesh = body.data
normals = [v.normal.copy() for v in body_mesh.vertices]
coords = [v.co.copy() for v in body_mesh.vertices]
vweights = [weights(v) for v in body_mesh.vertices]


def share(i, bones):
    return sum(w for name, w in vweights[i].items() if name in bones)


def shell(name, keep, offset, mat, flare=None, smooth=0):
    """Copy of the body keeping vertices where keep(i) is true, pushed out along normals."""
    mesh = body_mesh.copy()
    mesh.name = name
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.collection.objects.link(obj)
    obj.parent = rig
    obj.matrix_world = body.matrix_world.copy()
    for g in body.vertex_groups:
        obj.vertex_groups.new(name=g.name)
    obj.modifiers.new("Armature", "ARMATURE").object = rig
    bm = bmesh.new()
    bm.from_mesh(mesh)
    bm.verts.ensure_lookup_table()
    doomed = [v for v in bm.verts if not keep(v.index)]
    for v in bm.verts:
        if keep(v.index):
            extra = flare(v.index) if flare else 0
            v.co = coords[v.index] + normals[v.index] * (offset + extra)
    bmesh.ops.delete(bm, geom=doomed, context="VERTS")
    if smooth:
        # Soften the body's muscle definition so cloth drapes instead of clinging. Weld the glTF's
        # UV-seam duplicates first, or smoothing tears the shell apart along the seams.
        bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=.0005)
        inner = [v for v in bm.verts if not v.is_boundary]
        for _ in range(smooth):
            bmesh.ops.smooth_vert(bm, verts=inner, factor=.5, use_axis_x=True, use_axis_y=True, use_axis_z=True)
    bm.to_mesh(mesh)
    bm.free()
    mesh.materials.clear()
    mesh.materials.append(mat)
    return obj


def ax(i):
    return abs(coords[i].x)


trousers = shell("Trousers", lambda i: share(i, LEGS) > .5 and coords[i].z < 1.05, .013, MAT["trousers"], smooth=4)
shoes = shell("Shoes", lambda i: share(i, FEET) > .4 or (share(i, {"calf_l", "calf_r"}) > .5 and coords[i].z < .12),
              .016, MAT["shoes"])
def v_neck(i):
    c = coords[i]
    return c.y < 0 and c.z > 1.36 and abs(c.x) < (c.z - 1.36) * .30


# Shirt only where it shows: collar, the V of the sweater, and the cuffs.
shirt = shell("Shirt", lambda i: (share(i, {"neck_01"}) > .3 and coords[i].z < 1.56)
              or (share(i, TORSO) > .3 and coords[i].y < 0 and coords[i].z > 1.34 and abs(coords[i].x) < (coords[i].z - 1.34) * .36)
              or (share(i, ARMS) > .4 and .56 < ax(i) < .69), .008, MAT["shirt"])
# Sweater over torso and arms (the robe sleeves cover most of the arms).
sweater = shell("Sweater", lambda i: share(i, TORSO | ARMS) > .3 and ax(i) < .60 and coords[i].z > .98
                and not v_neck(i), .026, MAT["sweater"], smooth=6)


def robe_keep(i):
    c = coords[i]
    if c.z < .99:
        return False
    torso = share(i, TORSO) > .3 and ax(i) < .27
    sleeve = share(i, ARMS | {"clavicle_l", "clavicle_r"}) > .3 and ax(i) < .60
    open_front = c.y < -.02 and abs(c.x) < .085 and c.z < 1.47
    return (torso or sleeve) and not open_front


robe = shell("Robe", robe_keep, .042, MAT["robe"],
             flare=lambda i: max(0.0, ax(i) - .40) * .34, smooth=12)  # sleeves widen toward the cuff

# Hide body skin that garments cover (stops poke-through and saves triangles).
covered = [i for i in range(len(coords)) if
           (share(i, TORSO) > .6 and coords[i].z > .98 and coords[i].z < 1.47 and not v_neck(i)) or
           (share(i, ARMS) > .6 and ax(i) < .62) or
           (share(i, LEGS) > .6 and coords[i].z < 1.0) or share(i, FEET) > .6]
bm = bmesh.new()
bm.from_mesh(body_mesh)
bm.verts.ensure_lookup_table()
bmesh.ops.delete(bm, geom=[bm.verts[i] for i in covered], context="VERTS")
bm.to_mesh(body_mesh)
bm.free()


# --- Procedural pieces -----------------------------------------------------------------------
class Builder:
    def __init__(self, name):
        self.name, self.verts, self.faces, self.wts, self.mats, self.palette = name, [], [], [], [], []

    def mat(self, m):
        if m not in self.palette:
            self.palette.append(m)
        return self.palette.index(m)

    def quad(self, a, b, c, d, w, m):
        base = len(self.verts)
        self.verts += [a, b, c, d]
        self.wts += [w] * 4
        self.faces.append((base, base + 1, base + 2, base + 3))
        self.mats.append(self.mat(m))

    def rings(self, rows, w_rows, m, closed=True, skip=None):
        start = len(self.verts)
        cols = len(rows[0])
        for row, w in zip(rows, w_rows):
            self.verts += row
            self.wts += [w] * cols
        for r in range(len(rows) - 1):
            for c in range(cols if closed else cols - 1):
                if skip and skip(c, cols):
                    continue
                a = start + r * cols + c
                b = start + r * cols + (c + 1) % cols
                self.faces.append((a, b, b + cols, a + cols))
                self.mats.append(self.mat(m))

    def tube(self, pts, radii, w, m, seg=8):
        rows = []
        for i, p in enumerate(pts):
            d = (pts[min(i + 1, len(pts) - 1)] - pts[max(i - 1, 0)]).normalized()
            u = d.orthogonal().normalized()
            v = d.cross(u)
            rows.append([p + (u * math.cos(k * math.tau / seg) + v * math.sin(k * math.tau / seg)) * radii[i]
                         for k in range(seg)])
        self.rings(rows, [w] * len(rows), m)

    def build(self):
        mesh = bpy.data.meshes.new(self.name)
        mesh.from_pydata(self.verts, [], self.faces)
        for m in self.palette:
            mesh.materials.append(m)
        for poly, mi in zip(mesh.polygons, self.mats):
            poly.material_index = mi
        obj = bpy.data.objects.new(self.name, mesh)
        bpy.context.collection.objects.link(obj)
        obj.parent = rig
        for b in rig.data.bones:
            obj.vertex_groups.new(name=b.name)
        for i, w in enumerate(self.wts):
            for bone, value in w.items():
                obj.vertex_groups[bone].add([i], value, "REPLACE")
        obj.modifiers.new("Armature", "ARMATURE").object = rig
        mesh.validate()
        for poly in mesh.polygons:
            poly.use_smooth = True
        return obj


def front_y(z, x=0.0):
    """Front-most body surface (−Y) near (x, z)."""
    best = None
    for c in coords:
        if abs(c.z - z) < .012 and abs(c.x - x) < .018:
            best = c.y if best is None else min(best, c.y)
    return best if best is not None else -.12


extra = Builder("Scholar Accessories")

# Long open robe skirt: hips to mid-calf, flared, open at the front, silver hem.
def skirt_ring(z, rx, ry, cy=.03):
    return [Vector((rx * math.sin(k * math.tau / 28), cy - ry * math.cos(k * math.tau / 28), z)) for k in range(28)]


def skirt_w(z):
    if z > .9:
        return {"pelvis": .6, "spine_01": .4}
    t = min(1, (.9 - z) / .5)
    return {"pelvis": 1 - .6 * t, "thigh_l": .3 * t, "thigh_r": .3 * t}


def open_gap(c, cols):  # leave the front (k near 0) open
    return c in (0, cols - 1, 1, cols - 2) if cols else False


levels = [(1.04, .205, .15), (.92, .225, .165), (.70, .26, .19), (.50, .29, .21), (.36, .305, .22)]
extra.rings([skirt_ring(z, rx, ry) for z, rx, ry in levels], [skirt_w(z) for z, _, _ in levels], MAT["robe"],
            skip=open_gap)
extra.rings([skirt_ring(.39, .301, .219), skirt_ring(.379, .304, .221)], [skirt_w(.38)] * 2, MAT["lining"],
            skip=open_gap)
extra.rings([skirt_ring(.37, .306, .223), skirt_ring(.355, .307, .224)], [skirt_w(.36)] * 2, MAT["lining"],
            skip=open_gap)

# The field uniform has a layered mantle and a leather belt over the open robes.
mantle = [
    skirt_ring(1.53, .105, .101, .016),
    skirt_ring(1.47, .220, .128, .022),
    skirt_ring(1.40, .247, .148, .027),
    skirt_ring(1.34, .257, .158, .029),
]
for row in mantle:
    for p in row:
        p.z += abs(p.x) * .055
mantle_weight = {"spine_03": 1}
extra.rings(mantle, [mantle_weight] * len(mantle), MAT["robe"], skip=open_gap)
extra.rings([mantle[-1], [p + Vector((0, 0, -.008)) for p in mantle[-1]]],
            [mantle_weight] * 2, MAT["lining"], skip=open_gap)
extra.rings([skirt_ring(1.043, .214, .157), skirt_ring(1.005, .216, .159)],
            [skirt_w(1.02)] * 2, MAT["shoes"])
for x, z, dx, dz in [(-.033, 1.006, .066, .006), (-.033, 1.045, .066, .006),
                     (-.033, 1.012, .006, .033), (.027, 1.012, .006, .033)]:
    extra.quad(Vector((x, -.136, z)), Vector((x + dx, -.136, z)),
               Vector((x + dx, -.136, z + dz)), Vector((x, -.136, z + dz)),
               skirt_w(1.02), MAT["lining"])

# Hood, down: a soft silver-lined cowl draped behind the neck and over the upper back.
neck_w = {"neck_01": .3, "spine_03": .7}
cowl = []
for j, (z, r, back) in enumerate([(1.56, .09, .05), (1.52, .135, .06), (1.46, .165, .085), (1.38, .15, .11)]):
    cowl.append([Vector((r * math.cos(a), .04 + back + .07 * math.sin(a) * (1 if j < 2 else .6), z))
                 for a in [math.pi * (k / 12) for k in range(13)]])
extra.rings(cowl, [neck_w] * len(cowl), MAT["robe"], closed=False)
extra.rings([[p + Vector((0, -.008, 0)) for p in row] for row in cowl], [neck_w] * len(cowl), MAT["lining"], closed=False)

# Silver lapel trims down the open front of the robe.
for side in (-1, 1):
    pts = [(z, front_y(z, side * .09)) for z in (1.46, 1.36, 1.24, 1.12, 1.02)]
    for (z0, y0), (z1, y1) in zip(pts, pts[1:]):
        x = side * .086
        extra.quad(Vector((x, y0 - .05, z0)), Vector((x + side * .013, y0 - .049, z0)),
                   Vector((x + side * .013, y1 - .049, z1)), Vector((x, y1 - .05, z1)),
                   {"spine_03": .6, "spine_02": .4}, MAT["lining"])

# Tie: knot at the collar, midnight/silver stripes down to the belt.
tie_w = {"spine_03": .7, "spine_02": .3}
zs = [1.475 - k * .022 for k in range(14)]
for k, (z0, z1) in enumerate(zip(zs, zs[1:])):
    w0 = .024 + (1.475 - z0) * .07
    w1 = .024 + (1.475 - z1) * .07
    y0, y1 = front_y(z0) - .032, front_y(z1) - .032
    extra.quad(Vector((-w0, y0, z0)), Vector((w0, y0, z0)), Vector((w1, y1, z1)), Vector((-w1, y1, z1)),
               tie_w, MAT["tie_b"] if k % 3 == 2 else MAT["tie_a"])
ky = front_y(1.49) - .034
extra.tube([Vector((0, ky + .006, 1.5)), Vector((0, ky, 1.478))], [.02, .017], tie_w, MAT["tie_a"], seg=6)

# Veil Academy crest on the robe's left breast: silver shield with a crescent moon (original).
cx, cz = .12, 1.36
cy = front_y(cz, cx) - .05
shield = [Vector((cx + x, cy, cz + z)) for x, z in [(-.024, .022), (.024, .022), (.022, -.007), (0, -.03), (-.022, -.007)]]
crest_w = {"spine_03": .5, "clavicle_l": .5}
extra.quad(shield[0], shield[1], shield[2], shield[4], crest_w, MAT["tie_a"])
extra.quad(shield[4], shield[2], shield[3], shield[3], crest_w, MAT["tie_a"])
for k in range(8):  # crescent
    a0, a1 = math.pi * (.25 + k / 8 * 1.5), math.pi * (.25 + (k + 1) / 8 * 1.5)
    o0 = Vector((cx + .013 * math.cos(a0), cy - .002, cz + .004 + .013 * math.sin(a0)))
    o1 = Vector((cx + .013 * math.cos(a1), cy - .002, cz + .004 + .013 * math.sin(a1)))
    i0 = Vector((cx + .004 + .009 * math.cos(a0), cy - .002, cz + .006 + .009 * math.sin(a0)))
    i1 = Vector((cx + .004 + .009 * math.cos(a1), cy - .002, cz + .006 + .009 * math.sin(a1)))
    extra.quad(o0, o1, i1, i0, crest_w, MAT["glow"])

# Wand in the left hand: the library's cast animation thrusts the left hand forward.
hand = rig.data.bones["hand_l"]
start = (hand.head_local + hand.tail_local) / 2 + Vector((.03, -.01, 0))
tip = start + Vector((.33, -.11, .03))
wand_w = {"hand_l": 1}
extra.tube([start, start.lerp(tip, .25), start.lerp(tip, .8), tip], [.013, .012, .007, .003], wand_w, MAT["wood"], seg=8)
extra.tube([start.lerp(tip, .22), start.lerp(tip, .3)], [.015, .015], wand_w, MAT["lining"], seg=8)
extra.tube([start.lerp(tip, .93), tip], [.005, .001], wand_w, MAT["glow"], seg=6)
accessories = extra.build()

# --- Preview renders (optional) --------------------------------------------------------------
if PREVIEW:
    PREVIEW.mkdir(parents=True, exist_ok=True)
    scene = bpy.context.scene
    scene.render.engine = "BLENDER_EEVEE"
    scene.render.resolution_x, scene.render.resolution_y = 720, 960
    world = bpy.data.worlds.new("Preview")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs[0].default_value = (.03, .035, .05, 1)
    world.node_tree.nodes["Background"].inputs[1].default_value = .6
    scene.world = world
    rig.animation_data_create()
    rig.animation_data.action = bpy.data.actions["Idle_Neutral"]
    if rig.animation_data.action_slot is None and rig.animation_data.action.slots:
        rig.animation_data.action_slot = rig.animation_data.action.slots[0]
    scene.frame_set(10)
    for name, loc, energy in [("Key", (-2.2, -3.0, 3.0), 500), ("Rim", (2.0, 2.5, 2.6), 600), ("Fill", (2.5, -2.5, 1.2), 120)]:
        ld = bpy.data.lights.new(name, "AREA")
        ld.energy, ld.size = energy, 2.5
        lo = bpy.data.objects.new(name, ld)
        lo.location = loc
        lo.rotation_euler = (Vector((0, 0, 1.2)) - Vector(loc)).to_track_quat("-Z", "Y").to_euler()
        bpy.context.collection.objects.link(lo)
    cam_data = bpy.data.cameras.new("Cam")
    cam_data.lens = 70
    cam = bpy.data.objects.new("Cam", cam_data)
    bpy.context.collection.objects.link(cam)
    scene.camera = cam
    for label, pos, target in [("front", (0, -5.2, 1.15), (0, 0, 1.0)), ("three_quarter", (-3.3, -4.0, 1.4), (0, 0, 1.0)),
                               ("face", (-.35, -1.35, 1.66), (0, 0, 1.6)), ("back", (.8, 4.8, 1.3), (0, 0, 1.0))]:
        cam.location = pos
        cam.rotation_euler = (Vector(target) - Vector(pos)).to_track_quat("-Z", "Y").to_euler()
        scene.render.filepath = str(PREVIEW / f"scholar_{label}.png")
        bpy.ops.render.render(write_still=True)
    for clip, frame in (("Run", 8), ("Cast", 12)):
        rig.animation_data.action = bpy.data.actions[clip]
        if rig.animation_data.action.slots:
            rig.animation_data.action_slot = rig.animation_data.action.slots[0]
        scene.frame_set(frame)
        cam.location = (-3.3, -4.0, 1.4)
        cam.rotation_euler = (Vector((0, 0, 1.0)) - Vector(cam.location)).to_track_quat("-Z", "Y").to_euler()
        scene.render.filepath = str(PREVIEW / f"scholar_{clip.lower()}.png")
        bpy.ops.render.render(write_still=True)
    rig.animation_data.action = None

tris = sum(len(p.vertices) - 2 for o in bpy.data.objects if o.type == "MESH" for p in o.data.polygons)
print(f"SCHOLAR_TRIS {tris}")
print("SCHOLAR_ACTIONS", sorted(a.name for a in bpy.data.actions))

# --- Export ----------------------------------------------------------------------------------
OUT.parent.mkdir(parents=True, exist_ok=True)
for o in bpy.data.objects:
    o.select_set(o.type in ("ARMATURE", "MESH"))
bpy.ops.export_scene.fbx(filepath=str(OUT), use_selection=True, add_leaf_bones=False,
                         bake_anim=True, bake_anim_use_all_actions=True, bake_anim_use_nla_strips=False,
                         bake_anim_force_startend_keying=True, bake_anim_simplify_factor=1.0,
                         apply_unit_scale=True, path_mode="STRIP")
print("SCHOLAR_EXPORTED", OUT)
