"""Build Lux's home props with the virtual pen and render them.

Props: a decorative skull (sculpt strokes carve the eye sockets,
nose and forehead crack; texture-paint strokes blotch the bone;
Grease Pencil strokes draw the crescent + star magic above it) and
a bubbling potion cauldron (sculpt strokes dent the iron, painted
glow texture, GP steam curls).

Run:
    blender --background --python tools/virtual_pen/make_lux_props.py \
        -- <output-dir>
Renders skull.png and cauldron.png with transparent background,
ready to layer into the Godot home scene.
"""

import math
import os
import random
import sys

sys.path.append(os.path.dirname(os.path.abspath(__file__)))

import bpy
from mathutils import Vector

import virtual_pen as pen


def clear_scene():
    bpy.ops.object.select_all(action='SELECT')
    bpy.ops.object.delete()
    for block in (bpy.data.meshes, bpy.data.materials,
                  bpy.data.grease_pencils, bpy.data.images):
        for item in list(block):
            block.remove(item)


def material(name, color, roughness=0.65, texture=None,
             emission=None, emission_strength=0.0):
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes["Principled BSDF"]
    bsdf.inputs["Base Color"].default_value = (*color, 1.0)
    bsdf.inputs["Roughness"].default_value = roughness
    if texture is not None:
        node = mat.node_tree.nodes.new("ShaderNodeTexImage")
        node.image = texture
        mat.node_tree.links.new(node.outputs["Color"],
                                bsdf.inputs["Base Color"])
    if emission is not None:
        bsdf.inputs["Emission Color"].default_value = (*emission, 1.0)
        bsdf.inputs["Emission Strength"].default_value = emission_strength
    return mat


def add_uv_sphere(name, location, scale, segments=48, rings=32):
    bpy.ops.mesh.primitive_uv_sphere_add(
        segments=segments, ring_count=rings, location=location)
    obj = bpy.context.active_object
    obj.name = name
    obj.scale = scale
    bpy.ops.object.transform_apply(scale=True)
    bpy.ops.object.shade_smooth()
    return obj


def add_rounded_box(name, location, scale, bevel=0.08):
    bpy.ops.mesh.primitive_cube_add(location=location)
    obj = bpy.context.active_object
    obj.name = name
    obj.scale = scale
    bpy.ops.object.transform_apply(scale=True)
    modifier = obj.modifiers.new("Bevel", 'BEVEL')
    modifier.width = bevel
    modifier.segments = 4
    bpy.ops.object.modifier_apply(modifier=modifier.name)
    bpy.ops.object.shade_smooth()
    return obj


def bone_texture():
    """Texture-paint strokes: warm blotches, stains, faint cracks."""
    random.seed(7)
    strokes = []
    for i in range(46):
        cx, cy = random.random(), random.random()
        path = pen.bezier_points(
            (cx, cy, 0), (cx + random.uniform(-0.12, 0.12),
                          cy + random.uniform(-0.12, 0.12), 0),
            (cx + random.uniform(-0.2, 0.2),
             cy + random.uniform(-0.2, 0.2), 0), steps=10)
        color = random.choice([
            (0.82, 0.74, 0.58), (0.90, 0.84, 0.68),
            (0.74, 0.64, 0.48), (0.96, 0.92, 0.82)])
        strokes.append((pen.stroke_path(path), color,
                        random.uniform(18, 46), 0.35))
    return pen.make_painted_texture(
        "BonePaint", 512, (0.92, 0.88, 0.78), strokes)


def build_skull():
    bone = material("Bone", (0.92, 0.88, 0.78), 0.6,
                    texture=bone_texture())
    dark = material("SocketDark", (0.08, 0.05, 0.14), 0.9,
                    emission=(0.05, 0.30, 0.32), emission_strength=0.35)

    cranium = add_uv_sphere("Cranium", (0, 0, 1.15), (0.95, 0.88, 1.02))
    cranium.data.materials.append(bone)
    jaw = add_rounded_box("Jaw", (0, -0.08, 0.34), (0.58, 0.52, 0.34), 0.16)
    jaw.data.materials.append(bone)
    cheek_l = add_uv_sphere("CheekL", (-0.58, -0.48, 0.82), (0.28, 0.26, 0.30))
    cheek_r = add_uv_sphere("CheekR", (0.58, -0.48, 0.82), (0.28, 0.26, 0.30))
    for cheek in (cheek_l, cheek_r):
        cheek.data.materials.append(bone)

    # Sculpt strokes: carve eye sockets, nose cavity, forehead crack.
    for side in (-1, 1):
        socket = pen.stroke_path(pen.arc_points(
            (side * 0.36, 0.0), 0.20, 0, 360, steps=20, z=1.12))
        # Move the arc onto the front face (y toward camera).
        socket = [pen.PenPoint((p.co.x, -0.82, p.co.z), p.pressure)
                  for p in socket]
        pen.sculpt_stroke(cranium, socket, direction=(0, 1, 0),
                          radius=0.24, strength=0.16)
    nose = pen.stroke_path([(0, -0.88, 0.86), (0, -0.90, 0.70),
                            (0, -0.86, 0.56)])
    pen.sculpt_stroke(cranium, nose, direction=(0, 1, 0),
                      radius=0.16, strength=0.14)
    crack = pen.stroke_path(pen.bezier_points(
        (-0.10, -0.72, 2.02), (0.06, -0.84, 1.80), (-0.04, -0.86, 1.58),
        steps=16))
    pen.sculpt_stroke(cranium, crack, direction=(0, 1, -0.3),
                      radius=0.07, strength=0.05)
    pen.smooth_mesh(cranium, iterations=1, factor=0.35)

    # Dark glowing eye orbs set into the carved sockets.
    for side in (-1, 1):
        eye = add_uv_sphere("Eye", (side * 0.36, -0.72, 1.12),
                            (0.19, 0.13, 0.23), 24, 16)
        eye.data.materials.append(dark)
        pupil = add_uv_sphere("Pupil", (side * 0.36, -0.83, 1.12),
                              (0.045, 0.035, 0.06), 16, 12)
        pupil.data.materials.append(material(
            "TealGlow", (0.2, 0.95, 0.9), 0.3,
            emission=(0.2, 0.95, 0.9), emission_strength=2.2))
    nose_hole = add_uv_sphere("Nose", (0, -0.80, 0.70), (0.10, 0.08, 0.16),
                              20, 14)
    nose_hole.data.materials.append(dark)

    # Teeth: a row of small rounded boxes along the jaw front.
    for i in range(7):
        x = -0.36 + i * 0.12
        tooth = add_rounded_box("Tooth", (x, -0.64, 0.52),
                                (0.05, 0.06, 0.13), 0.03)
        tooth.data.materials.append(material(
            "ToothMat", (0.97, 0.94, 0.86), 0.45))
        lower = add_rounded_box("ToothLow", (x, -0.62, 0.30),
                                (0.045, 0.055, 0.09), 0.025)
        lower.data.materials.append(tooth.data.materials[0])

    # Grease Pencil magic: golden crescent + teal star above, drawn
    # with pressure-tapered pen strokes.
    crescent = pen.stroke_path([
        (0.55 + 0.42 * math.cos(math.radians(115 + 330 * i / 36)),
         -0.35,
         2.62 + 0.42 * math.sin(math.radians(115 + 330 * i / 36)))
        for i in range(37)])
    pen.grease_pencil_stroke("Crescent", crescent,
                             color=(1.0, 0.82, 0.35, 1.0),
                             base_radius=0.045)
    star_points = []
    for i in range(11):
        angle = math.radians(90 + i * 144)
        star_points.append((0.98 + 0.30 * math.cos(angle), -0.35,
                            2.86 + 0.30 * math.sin(angle)))
    pen.grease_pencil_stroke("Star", pen.stroke_path(star_points),
                             color=(0.35, 0.95, 0.90, 1.0),
                             base_radius=0.03)
    sparkle = pen.stroke_path(pen.bezier_points(
        (-0.95, -0.35, 2.30), (-0.75, -0.35, 2.55), (-0.55, -0.35, 2.38)))
    pen.grease_pencil_stroke("Sparkle", sparkle,
                             color=(0.85, 0.70, 1.0, 1.0),
                             base_radius=0.025)


def build_cauldron():
    iron = material("Iron", (0.13, 0.11, 0.20), 0.45)
    pot = add_uv_sphere("Cauldron", (0, 0, 0.78), (1.0, 0.95, 0.82))
    pot.data.materials.append(iron)
    # Sculpt strokes: hammered dents around the belly.
    random.seed(11)
    for i in range(9):
        angle = random.uniform(-1.1, 1.1)
        cx, cz = math.sin(angle) * 0.95, random.uniform(0.45, 1.05)
        dent = pen.stroke_path([(cx, -0.88, cz),
                                (cx + 0.08, -0.92, cz + 0.08)])
        pen.sculpt_stroke(pot, dent, direction=(0, 1, 0),
                          radius=0.22, strength=0.05)
    pen.smooth_mesh(pot, iterations=1, factor=0.3)
    # Rim, legs, handles.
    bpy.ops.mesh.primitive_torus_add(
        major_radius=0.86, minor_radius=0.09, location=(0, 0, 1.42))
    rim = bpy.context.active_object
    rim.name = "Rim"
    rim.data.materials.append(material("RimMat", (0.22, 0.18, 0.32), 0.4))
    for angle in (0.5, 2.6, 4.7):
        leg = add_rounded_box(
            "Leg", (math.cos(angle) * 0.62, math.sin(angle) * 0.62, 0.12),
            (0.13, 0.13, 0.22), 0.05)
        leg.data.materials.append(iron)
    # Glowing potion surface with painted bubbles.
    potion_strokes = []
    random.seed(3)
    for i in range(30):
        cx, cy = random.random(), random.random()
        potion_strokes.append((
            pen.stroke_path([(cx, cy, 0)]),
            random.choice([(0.55, 1.0, 0.60), (0.30, 0.90, 0.45),
                           (0.80, 1.0, 0.75)]),
            random.uniform(14, 40), 0.7))
    potion_tex = pen.make_painted_texture(
        "PotionPaint", 512, (0.22, 0.80, 0.38), potion_strokes)
    surface = add_uv_sphere("Potion", (0, 0, 1.40), (0.82, 0.78, 0.16),
                            40, 24)
    surface.data.materials.append(material(
        "PotionMat", (0.3, 0.9, 0.45), 0.25, texture=potion_tex,
        emission=(0.25, 0.9, 0.4), emission_strength=0.9))
    for i in range(7):
        bubble = add_uv_sphere(
            "Bubble",
            (random.uniform(-0.55, 0.55), random.uniform(-0.45, 0.45),
             1.52 + random.uniform(0, 0.10)),
            (0.09, 0.09, 0.09), 18, 12)
        bubble.data.materials.append(surface.data.materials[0])
    # Grease Pencil steam curls.
    for offset, color in [(-0.35, (0.55, 1.0, 0.65, 0.9)),
                          (0.05, (0.75, 1.0, 0.80, 0.9)),
                          (0.42, (0.45, 0.95, 0.60, 0.9))]:
        curl = pen.stroke_path(pen.bezier_points(
            (offset, -0.2, 1.62), (offset + 0.34, -0.2, 2.05),
            (offset - 0.10, -0.2, 2.48), steps=22))
        pen.grease_pencil_stroke("Steam", curl, color=color,
                                 base_radius=0.035)


def setup_render(output_path, ortho_scale=3.4, camera_z=1.35):
    scene = bpy.context.scene
    scene.render.engine = 'BLENDER_EEVEE_NEXT'
    scene.render.resolution_x = 640
    scene.render.resolution_y = 640
    scene.render.film_transparent = True
    scene.render.filepath = output_path
    scene.render.image_settings.file_format = 'PNG'
    bpy.ops.object.camera_add(location=(0, -8.5, camera_z))
    camera = bpy.context.active_object
    camera.rotation_euler = (math.radians(90), 0, 0)
    camera.data.type = 'ORTHO'
    camera.data.ortho_scale = ortho_scale
    scene.camera = camera
    bpy.ops.object.light_add(type='SUN', location=(3, -4, 6))
    sun = bpy.context.active_object
    sun.data.energy = 3.2
    sun.rotation_euler = (math.radians(55), 0, math.radians(30))
    bpy.ops.object.light_add(type='POINT', location=(-2.5, -3, 2.5))
    fill = bpy.context.active_object
    fill.data.energy = 60
    fill.data.color = (0.65, 0.85, 1.0)
    world = bpy.data.worlds.new("World")
    scene.world = world
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs[0].default_value = (
        0.35, 0.30, 0.55, 1.0)
    world.node_tree.nodes["Background"].inputs[1].default_value = 0.55


def main():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    output_dir = argv[0] if argv else os.getcwd()
    os.makedirs(output_dir, exist_ok=True)

    clear_scene()
    build_skull()
    setup_render(os.path.join(output_dir, "skull.png"),
                 ortho_scale=3.6, camera_z=1.45)
    bpy.ops.render.render(write_still=True)
    print("VIRTUAL_PEN_RENDERED skull.png")

    clear_scene()
    build_cauldron()
    setup_render(os.path.join(output_dir, "cauldron.png"),
                 ortho_scale=3.6, camera_z=1.30)
    bpy.ops.render.render(write_still=True)
    print("VIRTUAL_PEN_RENDERED cauldron.png")


if __name__ == "__main__":
    main()
