"""Tailor Dead Drop's Veil Warden on Quaternius's CC0 humanoid rig.

Blender: --background --factory-startup --python veil_warden.py -- source.glb output.fbx
Source: https://poly.pizza/m/Btfn3G5Xv4 (SWAT). Only the rig and locomotion are reused.
"""
import math
import sys

import bpy
from mathutils import Vector


source, target = sys.argv[sys.argv.index("--") + 1:]
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.gltf(filepath=source, import_pack_images=False)
armature = next(obj for obj in bpy.data.objects if obj.type == "ARMATURE")
for obj in list(bpy.data.objects):
    if obj.type == "MESH":
        bpy.data.objects.remove(obj, do_unlink=True)
    elif obj.animation_data:
        obj.animation_data.action = None
        for track in list(obj.animation_data.nla_tracks):
            obj.animation_data.nla_tracks.remove(track)

keep = {"Idle_Neutral", "Walk", "Run", "Run_Back", "Run_Left", "Run_Right"}
for action in list(bpy.data.actions):
    name = action.name.split("|")[-1].split(".")[0]
    if name in keep:
        action.name = name
        action.use_fake_user = True
    else:
        bpy.data.actions.remove(action)

COLORS = {
    "Midnight Twill": (0.034, 0.047, 0.115, 1),
    "Indigo Silk": (0.075, 0.135, 0.26, 1),
    "Aster Gold": (0.56, 0.37, 0.14, 1),
    "Black Leather": (0.028, 0.022, 0.039, 1),
    "Ward Light": (0.14, 0.72, 0.78, 1),
}
materials = {}
for name, color in COLORS.items():
    material = bpy.data.materials.new(name)
    material.diffuse_color = color
    materials[name] = material


class Tailoring:
    def __init__(self):
        self.vertices = []
        self.faces = []
        self.weights = []
        self.fabrics = []

    def surface(self, rows, weight_rows, fabric, closed=False):
        start = len(self.vertices)
        columns = len(rows[0])
        for row, weights in zip(rows, weight_rows):
            self.vertices.extend(row)
            self.weights.extend([weights] * columns)
        for y in range(len(rows) - 1):
            for x in range(columns if closed else columns - 1):
                a = start + y * columns + x
                b = start + y * columns + (x + 1) % columns
                self.faces.append((a, b, b + columns, a + columns))
                self.fabrics.append(fabric)

    def panel(self, vertices, bone, fabric):
        start = len(self.vertices)
        self.vertices.extend(vertices)
        self.weights.extend([{bone: 1}] * len(vertices))
        self.faces.append(tuple(range(start, start + len(vertices))))
        self.fabrics.append(fabric)

    def tube(self, points, radii, weights, fabric, segments=10):
        rows = []
        for i, point in enumerate(map(Vector, points)):
            axis = Vector(points[min(i + 1, len(points) - 1)]) - Vector(points[max(i - 1, 0)])
            axis.normalize()
            axis_x = axis.cross(Vector((0, 0, 1)))
            if axis_x.length < .01:
                axis_x = axis.cross(Vector((1, 0, 0)))
            axis_x.normalize()
            axis_y = axis.cross(axis_x)
            rows.append([
                point + radii[i] * (axis_x * math.cos(j * math.tau / segments) +
                                    axis_y * math.sin(j * math.tau / segments))
                for j in range(segments)
            ])
        self.surface(rows, weights, fabric, closed=True)

    def finish(self):
        mesh = bpy.data.meshes.new("Veil Warden cloth and metal")
        mesh.from_pydata(self.vertices, [], self.faces)
        mesh.update()
        obj = bpy.data.objects.new("Veil Warden", mesh)
        bpy.context.collection.objects.link(obj)
        for name in COLORS:
            mesh.materials.append(materials[name])
        groups = {}
        for i, weights in enumerate(self.weights):
            for name, strength in weights.items():
                if name not in groups:
                    groups[name] = obj.vertex_groups.new(name=name)
                groups[name].add([i], strength, "REPLACE")
        for polygon, fabric in zip(mesh.polygons, self.fabrics):
            polygon.material_index = list(COLORS).index(fabric)
            polygon.use_smooth = fabric in {"Midnight Twill", "Indigo Silk", "Black Leather"}
        bpy.context.view_layer.objects.active = obj
        bpy.ops.object.select_all(action="DESELECT")
        obj.select_set(True)
        bpy.ops.object.mode_set(mode="EDIT")
        bpy.ops.mesh.select_all(action="SELECT")
        bpy.ops.mesh.normals_make_consistent(inside=False)
        bpy.ops.object.mode_set(mode="OBJECT")
        # Keep the object under the skeleton so the FBX importer retains one character hierarchy.
        obj.parent = armature
        obj.matrix_parent_inverse = armature.matrix_world.inverted()
        modifier = obj.modifiers.new("Veil Warden skeleton", "ARMATURE")
        modifier.object = armature


robe = Tailoring()
cloth, silk, gold, leather, glow = COLORS
hips, torso, chest, head = ({part: 1} for part in ("Hips", "Torso", "Chest", "Head"))


def ellipse(z, x_radius, y_radius, center_y=-.04, samples=24):
    return [(x_radius * math.cos(j * math.tau / samples),
             center_y + y_radius * math.sin(j * math.tau / samples), z)
            for j in range(samples)]


robe.surface([
    ellipse(1.52, .092, .08), ellipse(1.43, .251, .137),
    ellipse(1.25, .238, .16), ellipse(1.08, .167, .123),
    ellipse(.93, .211, .131),
], [chest, chest, chest, torso, hips], cloth, closed=True)
robe.surface([ellipse(1.075, .171, .128), ellipse(1.03, .173, .127)],
             [torso, torso], leather, closed=True)
robe.surface([ellipse(1.078, .174, .131), ellipse(1.068, .175, .132)],
             [torso, torso], gold, closed=True)

# Two overlapping coat skirts follow their respective legs through the gait.
for side, suffix in ((-1, "R"), (1, "L")):
    def skirt_row(z, width, depth, pleat):
        return [(side * width * math.sin(radians), -.04 + depth * math.cos(radians),
                 z + pleat * math.sin(5 * radians))
                for radians in [math.pi * i / 14 for i in range(15)]]

    skirt_weights = [hips, {"Hips": .65, f"UpperLeg.{suffix}": .35},
                     {"Hips": .28, f"UpperLeg.{suffix}": .72},
                     {f"UpperLeg.{suffix}": .65, f"LowerLeg.{suffix}": .35}]
    robe.surface([skirt_row(.96, .20, .139, 0), skirt_row(.76, .262, .17, .015),
                  skirt_row(.46, .294, .199, .028), skirt_row(.24, .336, .228, .039)],
                 skirt_weights, cloth)
    robe.surface([skirt_row(.27, .329, .226, .034), skirt_row(.252, .337, .232, .037)],
                 [skirt_weights[-1]] * 2, gold)

    names = [f"{name}.{suffix}" for name in ("UpperArm", "LowerArm", "Wrist")]
    positions = [armature.matrix_world @ armature.data.bones[name].head_local for name in names]
    start, elbow, wrist = positions
    sleeve = [start, start.lerp(elbow, .42), elbow, elbow.lerp(wrist, .72), wrist]
    sleeve_weights = [{names[0]: 1}, {names[0]: 1}, {names[0]: .42, names[1]: .58},
                      {names[1]: 1}, {names[1]: .72, names[2]: .28}]
    robe.tube(sleeve, [.112, .094, .079, .072, .11], sleeve_weights, cloth)
    down = (wrist - elbow).normalized()
    robe.tube([wrist - down * .027, wrist + down * .005], [.107, .106],
              [sleeve_weights[-1]] * 2, gold)
    robe.tube([wrist, wrist + down * .068, wrist + down * .147], [.046, .057, .025],
              [{names[2]: 1}] * 3, leather)

    robe.tube([(side * .121, -.05, .92), (side * .124, -.052, .56),
               (side * .124, -.066, .31), (side * .124, -.068, .13)],
              [.09, .075, .063, .071], [{f"UpperLeg.{suffix}": 1},
              {f"UpperLeg.{suffix}": .33, f"LowerLeg.{suffix}": .67},
              {f"LowerLeg.{suffix}": 1}, {f"LowerLeg.{suffix}": 1}], leather)
    robe.tube([(side * .122, .027, .092), (side * .122, -.10, .087),
               (side * .122, -.206, .061)], [.067, .084, .042],
              [{f"Foot.{suffix}": 1}] * 3, leather)

    # Angular lapels read across the arena and stay attached to the chest.
    robe.panel([(side * .053, -.119, 1.52), (side * .178, -.151, 1.43),
                (side * .094, -.211, 1.27), (side * .019, -.206, 1.105),
                (side * .036, -.198, 1.319)], "Chest", silk)
    robe.panel([(side * .053, -.124, 1.52), (side * .178, -.156, 1.43),
                (side * .099, -.215, 1.275), (side * .158, -.164, 1.428)],
               "Chest", gold)

# High hood with a recessed face and curved gold edge.
def hood_ring(y, center, rx, rz, point):
    return [(rx * math.sin(j * math.tau / 24), y,
             center + rz * math.cos(j * math.tau / 24) +
             point * max(0, math.cos(j * math.tau / 24)) ** 7)
            for j in range(24)]


rim = hood_ring(-.206, 1.652, .145, .177, .065)
robe.surface([rim, hood_ring(-.108, 1.666, .176, .203, .082),
              hood_ring(.052, 1.674, .172, .206, .067),
              hood_ring(.155, 1.69, .117, .159, .018),
              hood_ring(.195, 1.74, .006, .007, 0)],
             [head] * 5, cloth, closed=True)
robe.surface([rim, hood_ring(-.215, 1.652, .134, .161, .062),
              hood_ring(-.13, 1.644, .117, .15, .04)],
             [head] * 3, silk, closed=True)
robe.surface([hood_ring(-.209, 1.652, .145, .177, .065),
              hood_ring(-.216, 1.652, .14, .169, .063)],
             [head] * 2, gold, closed=True)
robe.surface([hood_ring(-.153, 1.648, .12, .151, .027),
              hood_ring(-.177, 1.645, .075, .108, .01),
              hood_ring(-.18, 1.64, .006, .007, 0)],
             [head] * 3, leather, closed=True)
for side in (-1, 1):
    x = side * .043
    robe.panel([(x - .023, -.184, 1.679), (x + .023, -.184, 1.683),
                (x + .012, -.188, 1.667), (x - .016, -.188, 1.669)], "Head", glow)

# Folded shoulder mantle and the original four-point Aster crest.
def mantle(z, width, depth):
    return [(width * math.sin(-1.55 + i * 3.1 / 16),
             -.027 + depth * math.cos(-1.55 + i * 3.1 / 16),
             z - .115 * abs(math.sin(-1.55 + i * 3.1 / 16))) for i in range(17)]


robe.surface([mantle(1.505, .123, .105), mantle(1.444, .263, .155),
              mantle(1.342, .301, .172)], [chest] * 3, silk)
robe.surface([mantle(1.351, .301, .175), mantle(1.332, .305, .175)],
             [chest] * 2, gold)

for front in (-1, 1):
    y = -.04 + front * (.182 if front < 0 else .189)
    z = 1.34
    for angle in (0, math.pi / 2, math.pi, 3 * math.pi / 2):
        x, dz = math.sin(angle), math.cos(angle)
        robe.panel([(0, y, z), (.022 * dz, y, z - .022 * x),
                    (.061 * x, y, z + .061 * dz), (-.022 * dz, y, z + .022 * x)],
                   "Chest", gold)
    robe.panel([(0, y + front * .005, z + .022), (.019, y + front * .005, z),
                (0, y + front * .005, z - .022), (-.019, y + front * .005, z)], "Chest", glow)

wand = Vector((-.63, -.117, 1.436))
tip = wand + Vector((-.35, -.10, .13))
robe.tube([wand, wand.lerp(tip, .21), wand.lerp(tip, .78), tip],
          [.028, .027, .013, .004], [{"Wrist.R": 1}] * 4, leather, segments=8)
robe.tube([wand.lerp(tip, .19), wand.lerp(tip, .27)], [.031, .03],
          [{"Wrist.R": 1}] * 2, gold, segments=8)
robe.tube([wand.lerp(tip, .76), wand.lerp(tip, .89), tip],
          [.009, .024, .001], [{"Wrist.R": 1}] * 3, glow, segments=6)

robe.finish()
bpy.ops.export_scene.fbx(filepath=target, add_leaf_bones=False,
    bake_anim=True, bake_anim_use_all_actions=True, bake_anim_use_nla_strips=False,
    bake_anim_force_startend_keying=True, bake_anim_simplify_factor=1.0, apply_unit_scale=True)
