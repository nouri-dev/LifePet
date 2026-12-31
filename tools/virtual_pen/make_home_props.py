"""Render integrated home props with Blender + the virtual pen.

v0.2.1: the v0.2.0 props looked pasted on because they were flat-lit
orthographic renders floating over a painted room. This script
re-renders every foreground prop so it belongs in the painting:

- perspective camera at the painted room's eye level,
- per-home lighting (warm key from the right like the paintings,
  coloured fill/rim matching each home's palette),
- Eevee at low samples (RAM-light) with a shadow-catcher floor and
  Godot contact shadows, so every prop sits on the painted floor,
- procedural material variation + virtual-pen sculpt dents and
  texture-paint strokes (bone stains, hammered iron, terracotta),
- no floating Grease Pencil ornaments.

Props: lux-skull, lux-cauldron, lux-candles, lux-book, moon-lamp,
plant-pot, star-rug, toy-ball, pixel-watering-can, pixel-sprout-pot,
bolt-dock, bolt-mini-robot, ember-lantern, ember-basket, ember-log,
plus shop icons apple, cake, star-candy, sprout-snack.

Run:
    blender --background --python tools/virtual_pen/make_home_props.py \
        -- <output-dir> [prop-name ...]
"""

import math
import os
import random
import sys

sys.path.append(os.path.dirname(os.path.abspath(__file__)))

import bpy
from mathutils import Vector

import virtual_pen as pen


# ---------------------------------------------------------------- scene
def clear_scene():
    bpy.ops.object.select_all(action='SELECT')
    bpy.ops.object.delete()
    for block in (bpy.data.meshes, bpy.data.materials,
                  bpy.data.grease_pencils, bpy.data.images,
                  bpy.data.lights, bpy.data.cameras):
        for item in list(block):
            block.remove(item)


def material(name, color, roughness=0.6, metallic=0.0, texture=None,
             emission=None, emission_strength=0.0, noise_scale=0.0,
             noise_amount=0.0):
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    nodes, links = mat.node_tree.nodes, mat.node_tree.links
    bsdf = nodes["Principled BSDF"]
    bsdf.inputs["Base Color"].default_value = (*color, 1.0)
    bsdf.inputs["Roughness"].default_value = roughness
    bsdf.inputs["Metallic"].default_value = metallic
    if texture is not None:
        node = nodes.new("ShaderNodeTexImage")
        node.image = texture
        links.new(node.outputs["Color"], bsdf.inputs["Base Color"])
    if noise_scale:
        tex = nodes.new("ShaderNodeTexCoord")
        noise = nodes.new("ShaderNodeTexNoise")
        noise.inputs["Scale"].default_value = noise_scale
        noise.inputs["Detail"].default_value = 4.0
        ramp = nodes.new("ShaderNodeValToRGB")
        dark = tuple(max(0.0, c * (1.0 - noise_amount)) for c in color)
        light = tuple(min(1.0, c * (1.0 + noise_amount)) for c in color)
        ramp.color_ramp.elements[0].color = (*dark, 1.0)
        ramp.color_ramp.elements[1].color = (*light, 1.0)
        bump = nodes.new("ShaderNodeBump")
        bump.inputs["Strength"].default_value = 0.25
        links.new(tex.outputs["Object"], noise.inputs["Vector"])
        links.new(noise.outputs["Fac"], ramp.inputs["Fac"])
        links.new(ramp.outputs["Color"], bsdf.inputs["Base Color"])
        links.new(noise.outputs["Fac"], bump.inputs["Height"])
        links.new(bump.outputs["Normal"], bsdf.inputs["Normal"])
    if emission is not None:
        bsdf.inputs["Emission Color"].default_value = (*emission, 1.0)
        bsdf.inputs["Emission Strength"].default_value = emission_strength
    return mat


def finish(obj, mat=None, smooth=True):
    if mat is not None:
        obj.data.materials.append(mat)
    if smooth:
        bpy.ops.object.shade_smooth()
    return obj


def sphere(name, loc, scale, mat=None, seg=48, rings=32):
    bpy.ops.mesh.primitive_uv_sphere_add(
        segments=seg, ring_count=rings, location=loc)
    obj = bpy.context.active_object
    obj.name = name
    obj.scale = scale
    bpy.ops.object.transform_apply(scale=True)
    return finish(obj, mat)


def box(name, loc, scale, mat=None, bevel=0.04, rot=(0, 0, 0)):
    bpy.ops.mesh.primitive_cube_add(location=loc, rotation=rot)
    obj = bpy.context.active_object
    obj.name = name
    obj.scale = scale
    bpy.ops.object.transform_apply(scale=True)
    if bevel:
        mod = obj.modifiers.new("Bevel", 'BEVEL')
        mod.width = bevel
        mod.segments = 3
        bpy.ops.object.modifier_apply(modifier=mod.name)
    return finish(obj, mat)


def cylinder(name, loc, radius, depth, mat=None, rot=(0, 0, 0),
             vertices=40, bevel=0.02):
    bpy.ops.mesh.primitive_cylinder_add(
        vertices=vertices, radius=radius, depth=depth,
        location=loc, rotation=rot)
    obj = bpy.context.active_object
    obj.name = name
    if bevel:
        mod = obj.modifiers.new("Bevel", 'BEVEL')
        mod.width = bevel
        mod.segments = 2
        bpy.ops.object.modifier_apply(modifier=mod.name)
    return finish(obj, mat)


def cone(name, loc, r1, r2, depth, mat=None, rot=(0, 0, 0)):
    bpy.ops.mesh.primitive_cone_add(
        vertices=40, radius1=r1, radius2=r2, depth=depth,
        location=loc, rotation=rot)
    obj = bpy.context.active_object
    obj.name = name
    return finish(obj, mat)


def torus(name, loc, major, minor, mat=None, rot=(0, 0, 0)):
    bpy.ops.mesh.primitive_torus_add(
        major_radius=major, minor_radius=minor,
        location=loc, rotation=rot)
    obj = bpy.context.active_object
    obj.name = name
    return finish(obj, mat)


def painted_texture(name, base, palette, seed, count=46, alpha=0.35):
    random.seed(seed)
    strokes = []
    for _ in range(count):
        cx, cy = random.random(), random.random()
        path = pen.bezier_points(
            (cx, cy, 0),
            (cx + random.uniform(-0.12, 0.12),
             cy + random.uniform(-0.12, 0.12), 0),
            (cx + random.uniform(-0.2, 0.2),
             cy + random.uniform(-0.2, 0.2), 0), steps=10)
        strokes.append((pen.stroke_path(path), random.choice(palette),
                        random.uniform(16, 44), alpha))
    return pen.make_painted_texture(name, 256, base, strokes)


# ---------------------------------------------------------------- props
def build_skull():
    bone = material("Bone", (0.88, 0.82, 0.68), 0.62,
                    texture=painted_texture(
                        "BonePaint", (0.90, 0.85, 0.72),
                        [(0.78, 0.70, 0.54), (0.86, 0.80, 0.64),
                         (0.70, 0.60, 0.44), (0.94, 0.90, 0.80)], 7),
                    noise_scale=6.0, noise_amount=0.10)
    dark = material("Socket", (0.05, 0.04, 0.10), 0.95)
    stone = material("Stone", (0.20, 0.20, 0.34), 0.85,
                     noise_scale=5.0, noise_amount=0.25)
    # Weathered stone slab the skull rests on (grounds it).
    slab = cylinder("Slab", (0, 0, 0.09), 0.95, 0.18, stone, vertices=28)
    slab.scale = (1.15, 0.9, 1.0)
    bpy.ops.object.transform_apply(scale=True)
    cranium = sphere("Cranium", (0, 0.05, 1.02), (0.82, 0.78, 0.88), bone)
    jaw = box("Jaw", (0, -0.05, 0.34), (0.50, 0.46, 0.30), bone, 0.14)
    for side in (-1, 1):
        sphere("Cheek", (side * 0.50, -0.40, 0.72),
               (0.24, 0.22, 0.26), bone)
        socket = [pen.PenPoint((p.co.x, -0.72, p.co.z), p.pressure)
                  for p in pen.stroke_path(pen.arc_points(
                      (side * 0.32, 0.0), 0.17, 0, 360, steps=20, z=1.0))]
        pen.sculpt_stroke(cranium, socket, direction=(0, 1, 0),
                          radius=0.22, strength=0.15)
        sphere("Eye", (side * 0.32, -0.62, 1.0), (0.16, 0.11, 0.20), dark)
        sphere("Pupil", (side * 0.32, -0.71, 1.0), (0.04, 0.03, 0.055),
               material("TealGlow", (0.2, 0.95, 0.9), 0.3,
                        emission=(0.2, 0.95, 0.9), emission_strength=1.6))
    pen.sculpt_stroke(cranium, pen.stroke_path(
        [(0, -0.76, 0.76), (0, -0.78, 0.62), (0, -0.74, 0.50)]),
        direction=(0, 1, 0), radius=0.14, strength=0.13)
    sphere("Nose", (0, -0.68, 0.62), (0.09, 0.07, 0.14), dark)
    crack = pen.stroke_path(pen.bezier_points(
        (-0.08, -0.62, 1.80), (0.05, -0.74, 1.60), (-0.03, -0.76, 1.42),
        steps=16))
    pen.sculpt_stroke(cranium, crack, direction=(0, 1, -0.3),
                      radius=0.06, strength=0.045)
    pen.smooth_mesh(cranium, iterations=1, factor=0.35)
    tooth_mat = material("Tooth", (0.94, 0.90, 0.80), 0.5)
    for i in range(7):
        x = -0.30 + i * 0.10
        box("Tooth", (x, -0.54, 0.44), (0.042, 0.05, 0.11), tooth_mat, 0.025)
        box("ToothLow", (x, -0.52, 0.26), (0.038, 0.045, 0.075),
            tooth_mat, 0.02)
    # A couple of loose bones beside the slab.
    for i, (x, z, rot) in enumerate([(-0.95, 0.10, 0.5), (0.95, 0.10, -0.4)]):
        cylinder("BoneShaft", (x, -0.35, z), 0.055, 0.55, bone,
                 rot=(math.radians(90), 0, rot))
        for end in (-0.26, 0.26):
            sphere("BoneKnob",
                   (x + math.sin(rot) * end, -0.35 - math.cos(rot) * end,
                    z + 0.02), (0.09, 0.09, 0.09), bone, 20, 14)


def build_cauldron():
    iron = material("Iron", (0.16, 0.14, 0.24), 0.42, metallic=0.55,
                    noise_scale=7.0, noise_amount=0.30)
    pot = sphere("Cauldron", (0, 0, 0.72), (0.92, 0.88, 0.76), iron)
    random.seed(11)
    for _ in range(10):
        angle = random.uniform(-1.1, 1.1)
        cx, cz = math.sin(angle) * 0.88, random.uniform(0.4, 1.0)
        pen.sculpt_stroke(pot, pen.stroke_path(
            [(cx, -0.82, cz), (cx + 0.08, -0.86, cz + 0.08)]),
            direction=(0, 1, 0), radius=0.20, strength=0.045)
    pen.smooth_mesh(pot, iterations=1, factor=0.3)
    torus("Rim", (0, 0, 1.32), 0.80, 0.085,
          material("RimMat", (0.26, 0.22, 0.38), 0.38, metallic=0.6))
    for angle in (0.5, 2.6, 4.7):
        box("Leg", (math.cos(angle) * 0.58, math.sin(angle) * 0.58, 0.11),
            (0.12, 0.12, 0.20), iron, 0.05)
    for side in (-1, 1):
        torus("Handle", (side * 0.95, 0, 1.05), 0.20, 0.04, iron,
              rot=(0, math.radians(90), 0))
    potion_tex = painted_texture(
        "PotionPaint", (0.20, 0.78, 0.36),
        [(0.55, 1.0, 0.60), (0.30, 0.90, 0.45), (0.80, 1.0, 0.75)], 3,
        count=30, alpha=0.7)
    potion = material("Potion", (0.3, 0.9, 0.45), 0.22, texture=potion_tex,
                      emission=(0.25, 0.9, 0.4), emission_strength=0.85)
    sphere("PotionSurface", (0, 0, 1.30), (0.76, 0.72, 0.15), potion)
    random.seed(5)
    for _ in range(8):
        r = random.uniform(0.05, 0.11)
        sphere("Bubble", (random.uniform(-0.5, 0.5),
                          random.uniform(-0.4, 0.4), 1.40),
               (r, r, r * 0.8), potion, 18, 12)
    # Wooden spoon resting in the brew.
    cylinder("SpoonHandle", (0.42, -0.15, 1.75), 0.045, 1.1,
             material("Wood", (0.45, 0.30, 0.16), 0.8,
                      noise_scale=9.0, noise_amount=0.2),
             rot=(math.radians(28), 0, math.radians(-18)))


def build_candles():
    wax = material("Wax", (0.94, 0.88, 0.76), 0.45,
                   noise_scale=8.0, noise_amount=0.08)
    brass = material("Brass", (0.62, 0.45, 0.20), 0.35, metallic=0.85)
    flame = material("Flame", (1.0, 0.72, 0.28), 0.4,
                     emission=(1.0, 0.62, 0.20), emission_strength=3.2)
    cylinder("Tray", (0, 0, 0.05), 0.72, 0.10, brass, vertices=36)
    for x, y, h, r in [(-0.34, 0.05, 0.95, 0.16), (0.05, -0.12, 1.35, 0.19),
                       (0.42, 0.10, 0.70, 0.14)]:
        cylinder("Candle", (x, y, 0.10 + h / 2), r, h, wax)
        # Melted wax drips sculpted down the side.
        candle = bpy.context.active_object
        for a in (0.4, 2.2, 4.0):
            dx, dy = math.cos(a) * r, math.sin(a) * r
            pen.sculpt_stroke(candle, pen.stroke_path(
                [(x + dx, y + dy, 0.10 + h - 0.05),
                 (x + dx * 1.02, y + dy * 1.02, 0.10 + h * 0.55)]),
                direction=(dx, dy, 0), radius=0.07, strength=0.03)
        sphere("Flame", (x, y, 0.22 + h + 0.14), (0.075, 0.075, 0.17),
               flame, 20, 14)
        sphere("FlameCore", (x, y, 0.22 + h + 0.08), (0.04, 0.04, 0.09),
               material("FlameCore", (1.0, 0.92, 0.70), 0.4,
                        emission=(1.0, 0.88, 0.55), emission_strength=4.0),
               16, 12)


def build_moon_lamp():
    wood = material("DarkWood", (0.30, 0.20, 0.12), 0.75,
                    noise_scale=8.0, noise_amount=0.2)
    cylinder("Base", (0, 0, 0.07), 0.42, 0.14, wood)
    cylinder("Pole", (0, 0, 0.85), 0.055, 1.5, wood)
    moon = material("MoonGlow", (1.0, 0.88, 0.55), 0.4,
                    emission=(1.0, 0.82, 0.45), emission_strength=1.5)
    # Crescent: big sphere minus offset sphere (boolean).
    crescent = sphere("Crescent", (0, 0, 1.95), (0.52, 0.20, 0.52), moon)
    cutter = sphere("Cutter", (0.26, 0, 2.08), (0.44, 0.30, 0.44))
    mod = crescent.modifiers.new("Cut", 'BOOLEAN')
    mod.operation = 'DIFFERENCE'
    mod.object = cutter
    bpy.context.view_layer.objects.active = crescent
    bpy.ops.object.modifier_apply(modifier=mod.name)
    bpy.data.objects.remove(cutter, do_unlink=True)
    sphere("Star", (0.42, 0, 1.62), (0.13, 0.07, 0.13),
           material("StarGlow", (1.0, 0.80, 0.35), 0.4,
                    emission=(1.0, 0.75, 0.30), emission_strength=1.8),
           20, 14)
    # v0.3.1 detail pass: brass cradle ring around the crescent,
    # carved base trim, hanging star charms and a warm glow core,
    # so the lamp reads as a crafted object, not a flat moon cutout.
    brass = material("LampBrass", (0.66, 0.48, 0.20), 0.32,
                     metallic=0.85, noise_scale=8.0, noise_amount=0.1)
    torus("Cradle", (0, 0, 1.95), 0.58, 0.035, brass,
          rot=(math.radians(90), 0, 0))
    torus("BaseTrim", (0, 0, 0.15), 0.42, 0.035, brass)
    torus("PoleCollar", (0, 0, 1.42), 0.09, 0.03, brass)
    sphere("GlowCore", (-0.20, -0.08, 1.95), (0.11, 0.07, 0.24),
           material("GlowCore", (1.0, 0.92, 0.66), 0.35,
                    emission=(1.0, 0.86, 0.50), emission_strength=2.6),
           24, 16)
    for i, (x, z) in enumerate([(-0.52, 1.78), (-0.46, 1.52),
                                (0.50, 1.30)]):
        cylinder("CharmChain", (x, 0, z + 0.14), 0.012, 0.26, brass,
                 vertices=8)
        sphere("CharmStar", (x, 0, z), (0.075, 0.04, 0.075),
               material("CharmGlow%d" % i, (0.55, 0.92, 0.95), 0.35,
                        emission=(0.40, 0.88, 0.92),
                        emission_strength=1.6), 16, 10)


def build_plant_pot():
    terra = material("Terracotta", (0.72, 0.38, 0.22), 0.8,
                     texture=painted_texture(
                         "TerraPaint", (0.74, 0.40, 0.24),
                         [(0.62, 0.32, 0.18), (0.82, 0.48, 0.30),
                          (0.68, 0.36, 0.22)], 9),
                     noise_scale=7.0, noise_amount=0.15)
    cone("Pot", (0, 0, 0.42), 0.52, 0.38, 0.84, terra)
    cylinder("PotRim", (0, 0, 0.88), 0.56, 0.14, terra)
    cylinder("Soil", (0, 0, 0.92), 0.48, 0.06,
             material("Soil", (0.25, 0.16, 0.10), 0.95,
                      noise_scale=10.0, noise_amount=0.3))
    leaf = material("Leaf", (0.24, 0.58, 0.26), 0.55,
                    noise_scale=6.0, noise_amount=0.25)
    leaf2 = material("LeafLight", (0.38, 0.72, 0.32), 0.55,
                     noise_scale=6.0, noise_amount=0.25)
    random.seed(4)
    for i in range(26):
        angle = random.uniform(0, math.tau)
        tilt = random.uniform(0.25, 0.95)
        length = random.uniform(0.55, 1.05)
        x = math.cos(angle) * math.sin(tilt) * length * 0.55
        y = math.sin(angle) * math.sin(tilt) * length * 0.55
        z = 0.95 + math.cos(tilt) * length
        obj = sphere("Leaf", (x, y, z), (0.16, 0.05, length * 0.5),
                     leaf if i % 2 else leaf2, 18, 12)
        obj.rotation_euler = (math.sin(angle) * tilt,
                              -math.cos(angle) * tilt, angle)


def build_star_rug():
    rug = material("Rug", (0.42, 0.30, 0.62), 0.92,
                   noise_scale=9.0, noise_amount=0.18)
    disc = cylinder("Rug", (0, 0, 0.035), 1.05, 0.07, rug, vertices=44)
    disc.scale = (1.25, 0.78, 1.0)
    bpy.ops.object.transform_apply(scale=True)
    gold = material("RugGold", (0.95, 0.78, 0.35), 0.6,
                    emission=(0.95, 0.72, 0.25), emission_strength=0.25)
    for x, y, s in [(0, 0, 0.34), (-0.62, 0.18, 0.20), (0.62, 0.18, 0.20),
                    (-0.40, -0.30, 0.16), (0.40, -0.30, 0.16)]:
        try:
            bpy.ops.mesh.primitive_star_add(
                points=5, outer_radius=s, innter_radius=s * 0.48,
                height=0.045, location=(x, y, 0.095))
            star = bpy.context.active_object
            star.name = "RugStar"
            finish(star, gold)
        except Exception:
            cylinder("RugStar", (x, y, 0.085), s, 0.03, gold, vertices=5)
    # v0.3.1 detail pass: woven border rings, edge fringe and a
    # crescent medallion; the old rug was one flat purple disc.
    border = material("RugBorder", (0.30, 0.20, 0.48), 0.95,
                      noise_scale=12.0, noise_amount=0.22)
    for radius, tube in ((1.02, 0.045), (0.86, 0.03)):
        ring = torus("RugBorder", (0, 0, 0.075), radius, tube, border)
        ring.scale = (1.25, 0.78, 0.55)
        bpy.ops.object.transform_apply(scale=True)
    fringe = material("RugFringe", (0.88, 0.76, 0.52), 0.9,
                      noise_scale=10.0, noise_amount=0.15)
    for i in range(36):
        a = i * math.tau / 36
        x, y = math.cos(a) * 1.34, math.sin(a) * 0.86
        cylinder("Fringe", (x, y, 0.035), 0.018, 0.16, fringe,
                 rot=(math.radians(90), 0, -a), vertices=6)
    crescent = cylinder("RugCrescent", (0, 0, 0.10), 0.20, 0.035, gold,
                        vertices=36)
    cutter = cylinder("RugCrescentCut", (0.09, 0, 0.10), 0.16, 0.06,
                      vertices=36)
    mod = crescent.modifiers.new("Cut", 'BOOLEAN')
    mod.operation = 'DIFFERENCE'
    mod.object = cutter
    bpy.context.view_layer.objects.active = crescent
    bpy.ops.object.modifier_apply(modifier=mod.name)
    bpy.data.objects.remove(cutter, do_unlink=True)


def build_toy_ball():
    red = material("BallRed", (0.85, 0.30, 0.28), 0.32,
                   noise_scale=6.0, noise_amount=0.08)
    ball = sphere("Ball", (0, 0, 0.62), (0.62, 0.62, 0.62), red)
    torus("Stripe", (0, 0, 0.62), 0.60, 0.10,
          material("BallCream", (0.96, 0.92, 0.84), 0.35),
          rot=(math.radians(90), 0, math.radians(24)))
    torus("Stripe2", (0, 0, 0.62), 0.60, 0.07,
          material("BallBlue", (0.25, 0.55, 0.85), 0.35),
          rot=(math.radians(90), 0, math.radians(-38)))
    sphere("BallStar", (0.18, -0.55, 0.88), (0.14, 0.07, 0.14),
           material("BallGold", (0.98, 0.80, 0.32), 0.35,
                    emission=(0.98, 0.75, 0.25), emission_strength=0.4),
           20, 14)
    return ball


def build_watering_can():
    metal = material("CanMetal", (0.45, 0.68, 0.52), 0.38, metallic=0.65,
                     noise_scale=7.0, noise_amount=0.15)
    body = cylinder("CanBody", (0, 0, 0.55), 0.62, 1.0, metal)
    cylinder("CanTop", (0, 0, 1.08), 0.40, 0.12, metal)
    cylinder("Spout", (-0.72, 0, 0.72), 0.11, 0.95, metal,
             rot=(0, math.radians(52), 0))
    cone("Rose", (-1.08, 0, 1.02), 0.24, 0.10, 0.30, metal,
         rot=(0, math.radians(52), 0))
    torus("Handle", (0.72, 0, 0.72), 0.42, 0.06, metal,
          rot=(0, math.radians(90), 0))
    torus("TopHandle", (0, 0, 1.28), 0.38, 0.05, metal,
          rot=(0, 0, 0))
    # Painted sprout emblem on the side.
    sphere("Emblem", (0, -0.60, 0.58), (0.20, 0.06, 0.24),
           material("EmblemCream", (0.96, 0.93, 0.82), 0.5), 24, 16)
    sphere("SproutLeaf", (-0.09, -0.65, 0.72), (0.11, 0.04, 0.07),
           material("Sprout", (0.30, 0.68, 0.30), 0.5), 16, 12)
    sphere("SproutLeaf2", (0.09, -0.65, 0.72), (0.11, 0.04, 0.07),
           material("Sprout2", (0.38, 0.76, 0.34), 0.5), 16, 12)
    return body


def build_bolt_dock():
    shell = material("DockShell", (0.82, 0.88, 0.94), 0.30, metallic=0.35,
                     noise_scale=8.0, noise_amount=0.06)
    dark = material("DockDark", (0.16, 0.24, 0.38), 0.4, metallic=0.5)
    base = cylinder("DockBase", (0, 0, 0.16), 0.85, 0.32, shell, vertices=40)
    cylinder("DockPad", (0, 0, 0.36), 0.62, 0.10, dark, vertices=40)
    torus("GlowRing", (0, 0, 0.42), 0.50, 0.045,
          material("DockGlow", (0.35, 0.90, 0.98), 0.3,
                   emission=(0.30, 0.88, 0.98), emission_strength=2.4))
    box("DockBack", (0, 0.62, 0.85), (0.55, 0.14, 0.62), shell, 0.08)
    box("DockScreen", (0, 0.46, 0.95), (0.42, 0.05, 0.42),
        material("DockScreen", (0.10, 0.35, 0.55), 0.25,
                 emission=(0.15, 0.55, 0.85), emission_strength=1.1), 0.03)
    for i, x in enumerate((-0.24, 0.0, 0.24)):
        sphere("DockLight", (x, -0.80, 0.20), (0.055, 0.04, 0.055),
               material("DockLight%d" % i, (0.4, 0.95, 0.9), 0.3,
                        emission=(0.35, 0.95, 0.88),
                        emission_strength=2.0), 14, 10)
    return base


def build_ember_lantern():
    iron = material("LanternIron", (0.20, 0.16, 0.14), 0.45, metallic=0.7,
                    noise_scale=7.0, noise_amount=0.2)
    cylinder("LanternBase", (0, 0, 0.07), 0.46, 0.14, iron, vertices=28)
    cylinder("LanternTop", (0, 0, 1.32), 0.42, 0.12, iron, vertices=28)
    cone("LanternCap", (0, 0, 1.52), 0.46, 0.10, 0.30, iron)
    torus("LanternHandle", (0, 0, 1.78), 0.26, 0.035, iron)
    glass = material("LanternGlass", (1.0, 0.78, 0.42), 0.25,
                     emission=(1.0, 0.66, 0.28), emission_strength=1.35)
    cylinder("LanternGlass", (0, 0, 0.72), 0.36, 1.05, glass, vertices=28)
    sphere("LanternFlame", (0, 0, 0.66), (0.13, 0.13, 0.24),
           material("LanternFlame", (1.0, 0.80, 0.40), 0.4,
                    emission=(1.0, 0.70, 0.30), emission_strength=3.4),
           20, 14)
    for i in range(4):
        a = i * math.pi / 2 + math.pi / 4
        cylinder("LanternBar",
                 (math.cos(a) * 0.42, math.sin(a) * 0.42, 0.72),
                 0.035, 1.18, iron, vertices=12)



def build_lux_book():
    cover = material("BookCover", (0.24, 0.10, 0.58), 0.62,
                     noise_scale=7.0, noise_amount=0.16)
    pages = material("BookPages", (0.94, 0.88, 0.72), 0.82,
                     noise_scale=11.0, noise_amount=0.08)
    gold = material("BookGold", (0.92, 0.72, 0.30), 0.35, metallic=0.75,
                    emission=(0.85, 0.62, 0.20), emission_strength=0.35)
    for side in (-1, 1):
        box("BookCover", (side * 0.52, 0.02, 0.16), (0.54, 0.72, 0.07),
            cover, 0.035, rot=(0, math.radians(side * -7), 0))
        page = box("BookPage", (side * 0.50, -0.015, 0.25),
                   (0.48, 0.64, 0.045), pages, 0.025,
                   rot=(0, math.radians(side * -7), 0))
        # Virtual-pen sculpt strokes curl the page edges upward.
        pen.sculpt_stroke(page, pen.stroke_path([
            (side * 0.92, -0.55, 0.30), (side * 0.96, 0.0, 0.34),
            (side * 0.92, 0.55, 0.30)]), direction=(0, 0, 1),
            radius=0.16, strength=0.035)
    ink = material("BookInk", (0.22, 0.18, 0.34), 0.8)
    for side in (-1, 1):
        for row in range(5):
            box("BookText", (side * 0.50, -0.42 + row * 0.20, 0.315),
                (0.34, 0.028, 0.012), ink, 0.006,
                rot=(0, math.radians(side * -7), 0))
    cylinder("BookSpine", (0, 0.03, 0.18), 0.09, 1.42, cover,
             rot=(math.radians(90), 0, 0))
    torus("BookCrescent", (-0.48, -0.10, 0.36), 0.17, 0.028, gold,
          rot=(math.radians(90), 0, math.radians(24)))
    sphere("BookStar", (0.48, -0.10, 0.37), (0.11, 0.035, 0.11), gold,
           20, 14)
    # One lit candle on a brass dish beside the book.
    brass = material("BookBrass", (0.62, 0.45, 0.20), 0.35, metallic=0.85)
    cylinder("CandleDish", (0.92, -0.42, 0.06), 0.28, 0.10, brass)
    cylinder("BookCandle", (0.92, -0.42, 0.48), 0.13, 0.74,
             material("BookWax", (0.94, 0.88, 0.76), 0.45,
                      noise_scale=8.0, noise_amount=0.08))
    # v0.3.1 detail pass: layered page stack, gold corner caps,
    # ribbon bookmark and an ink pot with quill beside the candle.
    for side in (-1, 1):
        for layer_i in range(3):
            box("PageStack", (side * 0.50, -0.015,
                              0.205 + layer_i * 0.018),
                (0.50, 0.66, 0.016), pages, 0.008,
                rot=(0, math.radians(side * -7), 0))
        for cy in (-0.62, 0.62):
            box("GoldCorner", (side * 0.98, cy, 0.20),
                (0.10, 0.10, 0.10), gold, 0.02,
                rot=(0, math.radians(side * -7), 0))
    box("Ribbon", (0.10, -0.78, 0.16), (0.07, 0.42, 0.015),
        material("Ribbon", (0.72, 0.16, 0.30), 0.6), 0.006,
        rot=(0, 0, math.radians(9)))
    cylinder("InkPot", (-0.95, -0.45, 0.16), 0.16, 0.32,
             material("InkPot", (0.16, 0.14, 0.30), 0.35,
                      metallic=0.4), vertices=24)
    cylinder("InkSurface", (-0.95, -0.45, 0.33), 0.12, 0.02,
             material("Ink", (0.10, 0.20, 0.55), 0.2,
                      emission=(0.10, 0.25, 0.70),
                      emission_strength=0.5), vertices=24)
    quill = sphere("Quill", (-0.88, -0.45, 0.50), (0.045, 0.02, 0.20),
                   material("Quill", (0.96, 0.94, 0.88), 0.7), 18, 12)
    quill.rotation_euler = (math.radians(18), math.radians(20), 0)
    sphere("BookFlame", (0.92, -0.42, 1.02), (0.07, 0.07, 0.16),
           material("BookFlame", (1.0, 0.72, 0.28), 0.4,
                    emission=(1.0, 0.62, 0.20), emission_strength=3.0),
           18, 12)


def build_sprout_pot():
    terra = material("SproutTerra", (0.74, 0.42, 0.26), 0.8,
                     noise_scale=7.0, noise_amount=0.16)
    cone("SproutPot", (0, 0, 0.36), 0.48, 0.34, 0.72, terra)
    cylinder("SproutRim", (0, 0, 0.76), 0.52, 0.13, terra)
    cylinder("SproutSoil", (0, 0, 0.81), 0.44, 0.06,
             material("SproutSoil", (0.27, 0.18, 0.11), 0.95,
                      noise_scale=10.0, noise_amount=0.3))
    stem = material("SproutStem", (0.28, 0.62, 0.28), 0.55)
    cylinder("SproutStem", (0, 0, 1.12), 0.045, 0.62, stem,
             rot=(0, math.radians(7), 0))
    leaf = material("SproutLeaf", (0.34, 0.74, 0.32), 0.5,
                    noise_scale=6.0, noise_amount=0.2)
    for side in (-1, 1):
        obj = sphere("SproutLeaf", (side * 0.30, 0, 1.52),
                     (0.34, 0.10, 0.18), leaf, 24, 16)
        obj.rotation_euler = (0, math.radians(side * -24),
                              math.radians(side * 18))
        # Pen sculpt stroke raises a center vein on each leaf.
        pen.sculpt_stroke(obj, pen.stroke_path([
            (side * 0.05, -0.10, 1.48), (side * 0.34, -0.11, 1.56),
            (side * 0.58, -0.08, 1.62)]), direction=(0, -1, 0),
            radius=0.07, strength=0.018)


def build_mini_robot():
    shell = material("MiniShell", (0.84, 0.90, 0.96), 0.28, metallic=0.35,
                     noise_scale=8.0, noise_amount=0.05)
    blue = material("MiniBlue", (0.22, 0.52, 0.82), 0.32, metallic=0.4)
    dark = material("MiniScreen", (0.05, 0.10, 0.20), 0.22,
                    emission=(0.05, 0.22, 0.38), emission_strength=0.7)
    glow = material("MiniGlow", (0.35, 0.95, 0.98), 0.3,
                    emission=(0.30, 0.90, 0.98), emission_strength=2.4)
    box("MiniHead", (0, 0, 1.28), (0.62, 0.48, 0.52), shell, 0.18)
    box("MiniFace", (0, -0.43, 1.30), (0.46, 0.08, 0.36), dark, 0.10)
    for side in (-1, 1):
        sphere("MiniEye", (side * 0.20, -0.52, 1.38),
               (0.075, 0.035, 0.10), glow, 16, 12)
        cylinder("MiniEar", (side * 0.66, 0, 1.28), 0.16, 0.12,
                 material("MiniEar", (0.98, 0.76, 0.25), 0.35,
                          metallic=0.55), rot=(0, math.radians(90), 0))
        cylinder("MiniArm", (side * 0.58, -0.05, 0.72), 0.11, 0.52,
                 blue, rot=(math.radians(18), 0, math.radians(side * 24)))
        sphere("MiniHand", (side * 0.72, -0.16, 0.48),
               (0.13, 0.13, 0.13), dark, 18, 12)
    sphere("MiniMouth", (0, -0.53, 1.18), (0.10, 0.03, 0.045), glow,
           16, 10)
    cylinder("MiniAntenna", (0, 0, 1.92), 0.035, 0.28, blue)
    sphere("MiniOrb", (0, 0, 2.12), (0.13, 0.13, 0.13),
           material("MiniOrb", (1.0, 0.82, 0.35), 0.3,
                    emission=(1.0, 0.75, 0.28), emission_strength=2.2),
           20, 14)
    sphere("MiniBody", (0, 0, 0.62), (0.48, 0.40, 0.42), shell)
    sphere("MiniCore", (0, -0.38, 0.66), (0.16, 0.07, 0.16),
           material("MiniCore", (0.35, 0.95, 0.45), 0.3,
                    emission=(0.30, 0.92, 0.42), emission_strength=2.0),
           20, 14)
    torus("MiniHover", (0, 0, 0.16), 0.48, 0.055, glow)


def build_ember_basket():
    weave = material("BasketWeave", (0.62, 0.42, 0.22), 0.85,
                     texture=painted_texture(
                         "BasketPaint", (0.64, 0.44, 0.24),
                         [(0.50, 0.32, 0.16), (0.76, 0.55, 0.30),
                          (0.58, 0.38, 0.20)], 21, count=70, alpha=0.5),
                     noise_scale=12.0, noise_amount=0.22)
    cone("Basket", (0, 0, 0.42), 0.72, 0.52, 0.84, weave)
    torus("BasketRim", (0, 0, 0.86), 0.70, 0.07, weave)
    torus("BasketHandle", (0, 0, 1.18), 0.58, 0.045, weave,
          rot=(math.radians(90), 0, 0))
    apple = material("BasketApple", (0.82, 0.24, 0.20), 0.32,
                     noise_scale=6.0, noise_amount=0.08)
    for x, y, z in [(-0.34, -0.12, 0.96), (0.02, 0.18, 1.02),
                    (0.36, -0.08, 0.96), (-0.08, -0.34, 0.94)]:
        sphere("BasketApple", (x, y, z), (0.21, 0.21, 0.20), apple, 24, 16)
        cylinder("AppleStem", (x, y, z + 0.22), 0.025, 0.16,
                 material("Stem", (0.36, 0.24, 0.12), 0.8),
                 rot=(0, math.radians(14), 0))
    bread = sphere("BasketBread", (0.28, 0.34, 1.00),
                   (0.34, 0.20, 0.18),
                   material("Bread", (0.84, 0.58, 0.30), 0.72,
                            noise_scale=8.0, noise_amount=0.16), 28, 18)
    bread.rotation_euler = (0, 0, math.radians(-18))


def build_ember_log():
    bark = material("LogBark", (0.42, 0.27, 0.15), 0.9,
                    noise_scale=13.0, noise_amount=0.34)
    log = cylinder("Log", (0, 0, 0.48), 0.46, 1.85, bark,
                   rot=(0, math.radians(90), 0), vertices=36)
    # Pen sculpt strokes groove the bark along the log.
    random.seed(17)
    for _ in range(10):
        z = random.uniform(0.22, 0.78)
        pen.sculpt_stroke(log, pen.stroke_path([
            (-0.82, -0.40, z), (0.0, -0.46, z + 0.04),
            (0.82, -0.40, z)]), direction=(0, 1, 0),
            radius=0.09, strength=0.028)
    end = material("LogEnd", (0.82, 0.64, 0.40), 0.8,
                   noise_scale=9.0, noise_amount=0.18)
    for side in (-1, 1):
        cylinder("LogEnd", (side * 0.94, 0, 0.48), 0.42, 0.05, end,
                 rot=(0, math.radians(90), 0), vertices=32)
        torus("LogRing", (side * 0.97, 0, 0.48), 0.24, 0.025,
              material("LogRing", (0.58, 0.40, 0.22), 0.85),
              rot=(0, math.radians(90), 0))
    moss = material("LogMoss", (0.34, 0.62, 0.30), 0.9,
                    noise_scale=10.0, noise_amount=0.3)
    for x, z, s in [(-0.55, 0.88, 0.24), (-0.08, 0.94, 0.30),
                    (0.42, 0.88, 0.22)]:
        sphere("LogMoss", (x, -0.10, z), (s, s * 0.55, s * 0.38), moss,
               20, 12)
    stem = material("MushroomStem", (0.92, 0.86, 0.74), 0.7)
    cap = material("MushroomCap", (0.82, 0.34, 0.24), 0.5,
                   noise_scale=7.0, noise_amount=0.12)
    for x, h, r in [(-0.72, 0.34, 0.20), (0.68, 0.46, 0.26),
                    (0.88, 0.28, 0.16)]:
        cylinder("MushroomStem", (x, -0.34, 0.18 + h / 2), 0.07, h, stem)
        sphere("MushroomCap", (x, -0.34, 0.23 + h), (r, r, r * 0.55),
               cap, 24, 14)


def build_apple_icon():
    red = material("IconApple", (0.72, 0.07, 0.05), 0.28,
                   noise_scale=6.0, noise_amount=0.07)
    apple = sphere("Apple", (0, 0, 0.78), (0.72, 0.68, 0.70), red)
    pen.sculpt_stroke(apple, pen.stroke_path([(0, -0.30, 1.42)]),
                      direction=(0, 0, -1), radius=0.30, strength=0.10)
    cylinder("AppleStem", (0.06, 0, 1.58), 0.045, 0.42,
             material("IconStem", (0.36, 0.24, 0.12), 0.8),
             rot=(0, math.radians(16), 0))
    leaf = sphere("AppleLeaf", (0.38, 0, 1.66), (0.34, 0.10, 0.16),
                  material("IconLeaf", (0.34, 0.72, 0.32), 0.5), 24, 14)
    leaf.rotation_euler = (0, math.radians(-18), math.radians(22))


def build_cake_icon():
    sponge = material("CakeSponge", (0.96, 0.72, 0.48), 0.68,
                      noise_scale=8.0, noise_amount=0.1)
    icing = material("CakeIcing", (0.98, 0.62, 0.72), 0.42,
                     noise_scale=7.0, noise_amount=0.08)
    cylinder("CakePlate", (0, 0, 0.10), 0.92, 0.10,
             material("CakePlate", (0.86, 0.90, 0.94), 0.3, metallic=0.35))
    cylinder("CakeBase", (0, 0, 0.48), 0.76, 0.66, sponge, vertices=40)
    cylinder("CakeTop", (0, 0, 0.86), 0.79, 0.16, icing, vertices=40)
    random.seed(8)
    for i in range(12):
        a = i * math.tau / 12
        sphere("IcingDrip", (math.cos(a) * 0.74, math.sin(a) * 0.74,
                             0.72 - (i % 3) * 0.05),
               (0.10, 0.10, 0.16), icing, 16, 10)
    cherry = material("Cherry", (0.78, 0.16, 0.24), 0.25)
    for x, y in [(-0.38, -0.20), (0.0, 0.28), (0.40, -0.16)]:
        sphere("Cherry", (x, y, 1.08), (0.17, 0.17, 0.17), cherry, 22, 14)
        cylinder("CherryStem", (x + 0.05, y, 1.30), 0.022, 0.24,
                 material("CherryStem", (0.34, 0.42, 0.18), 0.7),
                 rot=(0, math.radians(24), 0))


def build_star_candy_icon():
    gold = material("StarCandy", (0.98, 0.78, 0.28), 0.34,
                    emission=(0.95, 0.68, 0.20), emission_strength=0.55,
                    noise_scale=6.0, noise_amount=0.08)
    # Ready-made addon primitive (add_mesh_extra_objects) instead of
    # hand-building a star mesh; fall back to a prism if unavailable.
    try:
        bpy.ops.mesh.primitive_star_add(
            points=5, outer_radius=0.92, innter_radius=0.46, height=0.42,
            location=(0, 0, 0.98), rotation=(math.radians(90), 0, 0))
        star = bpy.context.active_object
        star.name = "StarCandy"
        finish(star, gold)
    except Exception:
        cylinder("StarCandy", (0, 0, 0.98), 0.82, 0.42, gold,
                 rot=(math.radians(90), 0, 0), vertices=5)
    sphere("CandyCore", (0, -0.24, 0.98), (0.20, 0.08, 0.20),
           material("CandyCore", (0.92, 0.42, 0.28), 0.35,
                    emission=(0.88, 0.36, 0.22), emission_strength=0.5),
           22, 14)


def build_sprout_snack_icon():
    bowl = material("SnackBowl", (0.62, 0.42, 0.24), 0.72,
                    noise_scale=9.0, noise_amount=0.18)
    cone("SnackBowl", (0, 0, 0.38), 0.78, 0.52, 0.72, bowl)
    torus("SnackRim", (0, 0, 0.76), 0.76, 0.06, bowl)
    greens = [material("SnackLeaf", (0.36, 0.74, 0.34), 0.55,
                       noise_scale=6.0, noise_amount=0.2),
              material("SnackLeaf2", (0.50, 0.82, 0.40), 0.55,
                       noise_scale=6.0, noise_amount=0.2)]
    random.seed(12)
    for i in range(14):
        a = random.uniform(0, math.tau)
        r = random.uniform(0.05, 0.48)
        obj = sphere("SnackLeaf",
                     (math.cos(a) * r, math.sin(a) * r,
                      0.88 + random.uniform(0, 0.28)),
                     (0.24, 0.09, 0.14), greens[i % 2], 18, 10)
        obj.rotation_euler = (random.uniform(-0.5, 0.5),
                              random.uniform(-0.5, 0.5), a)
    sphere("SnackBerry", (0.22, -0.30, 1.02), (0.14, 0.14, 0.14),
           material("SnackBerry", (0.86, 0.30, 0.34), 0.35), 20, 12)


PROPS = {
    "lux-skull": (build_skull, "lux", 2.6),
    "lux-cauldron": (build_cauldron, "lux", 2.9),
    "lux-candles": (build_candles, "lux", 2.9),
    "moon-lamp": (build_moon_lamp, "lux", 3.2),
    "plant-pot": (build_plant_pot, "pixel", 2.9),
    "star-rug": (build_star_rug, "lux", 3.4),
    "toy-ball": (build_toy_ball, "pixel", 2.2),
    "pixel-watering-can": (build_watering_can, "pixel", 3.1),
    "bolt-dock": (build_bolt_dock, "bolt", 3.0),
    "ember-lantern": (build_ember_lantern, "ember", 2.9),
    "lux-book": (build_lux_book, "lux", 3.0),
    "pixel-sprout-pot": (build_sprout_pot, "pixel", 2.9),
    "bolt-mini-robot": (build_mini_robot, "bolt", 3.1),
    "ember-basket": (build_ember_basket, "ember", 3.0),
    "ember-log": (build_ember_log, "ember", 2.6),
    "icon-apple": (build_apple_icon, "pixel", 2.7),
    "icon-cake": (build_cake_icon, "pixel", 2.7),
    "icon-star-candy": (build_star_candy_icon, "lux", 2.8),
    "icon-sprout-snack": (build_sprout_snack_icon, "pixel", 2.7),
    "icon-star-rug": (build_star_rug, "lux", 2.9),
}

# Lighting matched to each painted home: warm key from the right,
# palette fill from the left, coloured rim from behind.
LIGHTING = {
    "lux": dict(key=(1.0, 0.80, 0.55), key_energy=900,
                fill=(0.45, 0.85, 0.90), fill_energy=260,
                rim=(0.62, 0.45, 1.0), rim_energy=500,
                world=(0.16, 0.13, 0.30), world_strength=0.55),
    "pixel": dict(key=(1.0, 0.90, 0.72), key_energy=1000,
                  fill=(0.75, 0.90, 0.70), fill_energy=320,
                  rim=(1.0, 0.95, 0.75), rim_energy=350,
                  world=(0.55, 0.62, 0.45), world_strength=0.65),
    "bolt": dict(key=(0.85, 0.92, 1.0), key_energy=950,
                 fill=(0.40, 0.75, 0.98), fill_energy=340,
                 rim=(0.35, 0.85, 1.0), rim_energy=550,
                 world=(0.20, 0.30, 0.48), world_strength=0.60),
    "ember": dict(key=(1.0, 0.78, 0.50), key_energy=950,
                  fill=(0.95, 0.70, 0.45), fill_energy=280,
                  rim=(1.0, 0.72, 0.38), rim_energy=420,
                  world=(0.42, 0.28, 0.16), world_strength=0.60),
}


def setup_render(output_path, home, frame_height):
    scene = bpy.context.scene
    scene.render.engine = 'BLENDER_EEVEE'
    scene.eevee.taa_render_samples = 8
    scene.eevee.use_shadows = True
    scene.render.resolution_x = 448
    scene.render.resolution_y = 448
    scene.render.film_transparent = True
    scene.render.filepath = output_path
    scene.render.image_settings.file_format = 'PNG'
    scene.view_settings.view_transform = 'Standard'
    scene.view_settings.look = 'Medium Contrast'

    # No floor plane: Eevee's shadow catcher is not transparent and
    # painted a horizon across the prop. Godot draws the soft contact
    # shadow under every prop instead.

    # Perspective camera at the painted room's eye level, framed so
    # frame_height world units fill the square render.
    bpy.ops.object.camera_add(location=(0, -7.2, frame_height * 0.62))
    camera = bpy.context.active_object
    camera.rotation_euler = (math.radians(84), 0, 0)
    camera.data.lens = 55
    scene.camera = camera

    cfg = LIGHTING[home]

    def area_light(name, loc, color, energy, size=3.0):
        bpy.ops.object.light_add(type='AREA', location=loc)
        light = bpy.context.active_object
        light.name = name
        light.data.energy = energy
        light.data.color = color
        light.data.shape = 'DISK'
        light.data.size = size
        direction = Vector((0, 0, frame_height * 0.4)) - Vector(loc)
        light.rotation_euler = direction.to_track_quat('-Z', 'Y').to_euler()

    area_light("Key", (3.6, -3.4, 4.2), cfg["key"], cfg["key_energy"] * 0.30)
    area_light("Fill", (-3.8, -2.6, 2.2), cfg["fill"], cfg["fill_energy"] * 0.30)
    area_light("Rim", (0.6, 3.2, 3.6), cfg["rim"], cfg["rim_energy"] * 0.30)

    world = bpy.data.worlds.new("World")
    scene.world = world
    world.use_nodes = True
    bg = world.node_tree.nodes["Background"]
    bg.inputs[0].default_value = (*cfg["world"], 1.0)
    bg.inputs[1].default_value = cfg["world_strength"] * 0.80


def main():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    output_dir = argv[0] if argv else os.getcwd()
    wanted = argv[1:] or list(PROPS)
    os.makedirs(output_dir, exist_ok=True)
    for name in wanted:
        builder, home, frame_height = PROPS[name]
        clear_scene()
        builder()
        setup_render(os.path.join(output_dir, name + ".png"),
                     home, frame_height)
        bpy.ops.render.render(write_still=True)
        print("HOME_PROP_RENDERED", name)


if __name__ == "__main__":
    main()
