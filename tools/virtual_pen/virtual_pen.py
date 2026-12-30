"""Virtual pen for Blender: programmed pen strokes, no mouse needed.

Lux (the agent) has no hand or pen tablet, so this module is the
virtual pen: a stroke is data — a path of points, each with pressure
and width — and three brush engines execute it inside Blender:

1. Grease Pencil strokes  -> `grease_pencil_stroke`
   Curved GP strokes whose point radius follows pen pressure
   (tapered ends, swelling middle), like a real ink brush.
2. Sculpt strokes         -> `sculpt_stroke`
   A brush dragged along a path over a mesh: vertices inside the
   brush radius are pushed along a direction with a smooth falloff
   scaled by pressure (indent eye sockets, carve cracks, raise
   ridges). Works on any mesh with enough subdivision.
3. Texture paint strokes  -> `texture_paint_stroke`
   Brush dabs stamped along a path into a Blender image's pixels
   with pressure-scaled alpha and radius (bone blotches, glow,
   grime), saved as the mesh material's texture.

Run inside Blender:
    blender --background --python your_script.py
where your_script imports this module (add this folder to sys.path).

See docs/virtual-pen-fa.md and make_lux_skull.py for a full example
that builds and renders a prop for Lux's home.
"""

import math

import bpy
from mathutils import Vector


class PenPoint:
    """One sampled pen position: where, how hard, how wide."""

    def __init__(self, co, pressure=1.0, width=1.0):
        self.co = Vector(co)
        self.pressure = max(0.0, min(1.0, pressure))
        self.width = width


def stroke_path(points, pressures=None, width=1.0):
    """Build a stroke from raw coordinates with a pressure profile.

    Without explicit pressures, pressure eases in and out like a
    hand lifting the pen at both ends of the stroke.
    """
    n = len(points)
    result = []
    for i, co in enumerate(points):
        if pressures is not None:
            pressure = pressures[i]
        elif n == 1:
            pressure = 1.0
        else:
            t = i / (n - 1)
            pressure = math.sin(math.pi * min(max(t, 0.02), 0.98)) ** 0.6
        result.append(PenPoint(co, pressure, width))
    return result


def arc_points(center, radius, start_deg, end_deg, steps=24, z=0.0):
    """Points along a circular arc (XY plane) — crescents, smiles."""
    cx, cy = center
    return [
        (cx + radius * math.cos(math.radians(
            start_deg + (end_deg - start_deg) * i / steps)),
         cy + radius * math.sin(math.radians(
             start_deg + (end_deg - start_deg) * i / steps)), z)
        for i in range(steps + 1)
    ]


def bezier_points(p0, p1, p2, steps=24):
    """Quadratic Bezier stroke path through a control point."""
    a, b, c = Vector(p0), Vector(p1), Vector(p2)
    return [tuple((1 - t) ** 2 * a + 2 * (1 - t) * t * b + t ** 2 * c)
            for t in (i / steps for i in range(steps + 1))]


# ------------------------------------------------------- Grease Pencil

def grease_pencil_stroke(name, stroke, color=(1, 1, 1, 1),
                         base_radius=0.02, layer_name="VirtualPen"):
    """Draw one GP stroke; point radius = base_radius * pressure *
    width, so the line tapers like ink from a real brush."""
    gp_data = bpy.data.grease_pencils.new(name)
    gp_obj = bpy.data.objects.new(name, gp_data)
    bpy.context.collection.objects.link(gp_obj)
    layer = gp_data.layers.new(layer_name)
    frame = layer.frames.new(0)
    gp_stroke = frame.strokes.new()
    gp_stroke.display_mode = '3DSPACE'
    gp_stroke.points.add(len(stroke))
    for point, pen in zip(gp_stroke.points, stroke):
        point.co = pen.co
        point.pressure = max(pen.pressure, 0.02)
        point.strength = 1.0
    material = bpy.data.materials.new(name + "Mat")
    bpy.data.materials.create_gpencil_data(material)
    material.grease_pencil.color = color
    material.grease_pencil.show_stroke = True
    gp_data.materials.append(material)
    gp_stroke.material_index = 0
    gp_stroke.line_width = max(1, int(base_radius * 1000))
    return gp_obj


# -------------------------------------------------------------- Sculpt

def sculpt_stroke(obj, stroke, direction=(0, 0, -1), radius=0.3,
                  strength=0.1):
    """Drag a sculpt brush along the stroke over `obj`'s mesh.

    Every vertex within `radius` of a pen point moves along
    `direction` by strength * pressure * smooth falloff. Negative
    strength (or inward direction) carves; positive raises.
    The mesh needs subdivision for smooth results.
    """
    mesh = obj.data
    world = obj.matrix_world
    inverse = world.inverted()
    dir_world = Vector(direction).normalized()
    dir_local = (inverse.to_3x3() @ dir_world).normalized()
    local_points = [(inverse @ pen.co, pen.pressure, pen.width)
                    for pen in stroke]
    for vertex in mesh.vertices:
        total = 0.0
        for center, pressure, width in local_points:
            dist = (vertex.co - center).length
            reach = radius * width
            if dist < reach:
                falloff = 0.5 + 0.5 * math.cos(math.pi * dist / reach)
                total += pressure * falloff
        if total > 0:
            vertex.co += dir_local * strength * min(total, 1.5)
    mesh.update()


def smooth_mesh(obj, iterations=2, factor=0.5):
    """Laplacian smoothing pass (the pen's 'smooth brush')."""
    mesh = obj.data
    neighbors = {i: set() for i in range(len(mesh.vertices))}
    for edge in mesh.edges:
        a, b = edge.vertices
        neighbors[a].add(b)
        neighbors[b].add(a)
    for _ in range(iterations):
        moved = []
        for i, vertex in enumerate(mesh.vertices):
            if not neighbors[i]:
                moved.append(vertex.co.copy())
                continue
            avg = sum((mesh.vertices[j].co for j in neighbors[i]),
                      Vector()) / len(neighbors[i])
            moved.append(vertex.co.lerp(avg, factor))
        for vertex, co in zip(mesh.vertices, moved):
            vertex.co = co
    mesh.update()


# -------------------------------------------------------- Texture paint

def texture_paint_stroke(image, stroke, color=(1, 1, 1),
                         radius_px=24, alpha=0.5):
    """Stamp brush dabs along the stroke into `image` pixels.

    Stroke coordinates are UV space (0..1). Dab radius and alpha
    follow pen pressure, with a soft round falloff — like an
    airbrush / soft round brush in texture paint mode.
    """
    width, height = image.size
    pixels = list(image.pixels)
    for pen in stroke:
        cx, cy = pen.co.x * width, pen.co.y * height
        reach = max(2.0, radius_px * pen.width * (0.35 + 0.65 * pen.pressure))
        x0, x1 = int(cx - reach), int(cx + reach) + 1
        y0, y1 = int(cy - reach), int(cy + reach) + 1
        for y in range(max(y0, 0), min(y1, height)):
            for x in range(max(x0, 0), min(x1, width)):
                dist = math.hypot(x - cx, y - cy) / reach
                if dist >= 1.0:
                    continue
                falloff = 0.5 + 0.5 * math.cos(math.pi * dist)
                blend = alpha * pen.pressure * falloff
                idx = (y * width + x) * 4
                for channel in range(3):
                    pixels[idx + channel] += (
                        color[channel] - pixels[idx + channel]) * blend
                pixels[idx + 3] = 1.0
    image.pixels = pixels
    image.update()
    return image


def make_painted_texture(name, size, base_color, strokes):
    """Create an image, fill it, paint every (stroke, color, radius,
    alpha) in `strokes`, and return it ready for a material."""
    image = bpy.data.images.new(name, size, size, alpha=True)
    pixels = []
    for _ in range(size * size):
        pixels.extend([base_color[0], base_color[1], base_color[2], 1.0])
    image.pixels = pixels
    for stroke, color, radius_px, alpha in strokes:
        texture_paint_stroke(image, stroke, color, radius_px, alpha)
    return image
