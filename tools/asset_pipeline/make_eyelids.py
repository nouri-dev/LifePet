#!/usr/bin/env python3
"""Painted eyelid layers for Pixel and Ember (v0.3.2 fix).

Until now their blink was only a head squash and the eyes never
fully closed. This helper builds a real eyelid layer per character
from its own idle head art:

* eye ellipses were located by dark-blob detection on rig/head.png
  (pixel eyes x139-185/247-296, ember x104-144/203-251) and are
  expanded a few px to cover iris, highlight and lash outline;
* the fur inside each ellipse is reconstructed with OpenCV
  Telea inpainting (cv2.inpaint) from the surrounding painted fur,
  then softened and given short fur strokes sampled from the head,
  so the lid reads as the same painted fur, not a flat patch;
* a closed-eye lash curve is drawn in the character's own sleep
  pose style (dark arc low in the eye) with a faint lid crease.

The result is one full-canvas transparent layer rig/eyelids.png in
both asset trees. Shells scale it vertically from the eye-top pivot
recorded in rig.json (fast close, short hold, slower open), parented
to the head so it can never detach while tilting or jumping.

Usage: python3 make_eyelids.py   (Pillow + numpy + scipy + OpenCV)
"""
import json
import math
from pathlib import Path

import cv2
import numpy as np
from PIL import Image, ImageDraw, ImageFilter

CANVAS = 512

# (cx, cy, rx, ry) per eye, from dark-blob detection + margin.
EYES = {
    "pixel": [(162, 226, 33, 31), (271, 230, 34, 30)],
    "ember": [(124, 224, 30, 28), (227, 227, 34, 29)],
}
LASH = {"pixel": (23, 61, 36), "ember": (58, 36, 24)}
# Eye-top pivot the shells scale the lid layer from.
PIVOT = {"pixel": (216, 193), "ember": (176, 196)}


def ellipse_mask(eyes, grow=0, feather=3.0):
    m = Image.new("L", (CANVAS, CANVAS), 0)
    d = ImageDraw.Draw(m)
    for cx, cy, rx, ry in eyes:
        d.ellipse([cx - rx - grow, cy - ry - grow,
                   cx + rx + grow, cy + ry + grow], fill=255)
    return np.asarray(
        m.filter(ImageFilter.GaussianBlur(feather))).astype(np.float32) / 255


def fur_strokes(img, eyes, head_rgb, rng):
    """Short soft strokes inside the lids, colours sampled from the
    fur ring around each eye, so the inpaint keeps a painted grain."""
    overlay = Image.new("RGBA", (CANVAS, CANVAS), (0, 0, 0, 0))
    d = ImageDraw.Draw(overlay)
    for cx, cy, rx, ry in eyes:
        for _ in range(260):
            a = rng.uniform(0, 2 * math.pi)
            r = math.sqrt(rng.uniform(0, 1)) * 0.92
            x = cx + math.cos(a) * rx * r
            y = cy + math.sin(a) * ry * r
            # Sample the fur just outside the eye on the same ray.
            sx = int(np.clip(cx + math.cos(a) * (rx + 14), 0, CANVAS - 1))
            sy = int(np.clip(cy + math.sin(a) * (ry + 12), 0, CANVAS - 1))
            col = tuple(int(v) for v in head_rgb[sy, sx])
            shade = rng.uniform(0.86, 1.08)
            col = tuple(int(min(255, v * shade)) for v in col)
            length = rng.uniform(5, 11)
            ang = math.pi / 2 + rng.uniform(-0.5, 0.5)  # fur falls down
            d.line([x, y, x + math.cos(ang) * length,
                    y + math.sin(ang) * length],
                   fill=col + (46,), width=2)
    overlay = overlay.filter(ImageFilter.GaussianBlur(0.8))
    return Image.alpha_composite(img, overlay)


def make_eyelids(repo, character):
    head = Image.open(
        repo / f"assets/characters/{character}/rig/head.png").convert("RGBA")
    rgba = np.asarray(head).copy()
    eyes = EYES[character]
    mask = ellipse_mask(eyes, grow=5, feather=1.5)
    # OpenCV Telea inpainting reconstructs the fur over the eyes.
    bgr = cv2.cvtColor(rgba[:, :, :3], cv2.COLOR_RGB2BGR)
    inpaint_mask = (mask > 0.25).astype(np.uint8) * 255
    filled = cv2.cvtColor(
        cv2.inpaint(bgr, inpaint_mask, 14, cv2.INPAINT_TELEA),
        cv2.COLOR_BGR2RGB)
    soft = np.asarray(Image.fromarray(filled).filter(
        ImageFilter.GaussianBlur(2.2))).astype(np.float32)
    # Keep a hint of the original shading gradient across the lid.
    lid_rgb = (0.72 * filled.astype(np.float32) + 0.28 * soft)
    out = np.zeros((CANVAS, CANVAS, 4), dtype=np.uint8)
    alpha = ellipse_mask(eyes, grow=3, feather=3.0)
    out[:, :, :3] = np.clip(lid_rgb, 0, 255).astype(np.uint8)
    out[:, :, 3] = (alpha * 255).astype(np.uint8)
    img = Image.fromarray(out, "RGBA")
    rng = np.random.default_rng(7 if character == "pixel" else 11)
    img = fur_strokes(img, eyes, rgba[:, :, :3], rng)
    # Re-apply the feathered alpha so strokes never spill out.
    arr = np.asarray(img).copy()
    arr[:, :, 3] = np.minimum(arr[:, :, 3], (alpha * 255).astype(np.uint8))
    img = Image.fromarray(arr, "RGBA")

    # Closed-eye lash arc + faint crease, sleep-pose style.
    draw = ImageDraw.Draw(img)
    lash = LASH[character]
    for cx, cy, rx, ry in eyes:
        # Crease: soft arc above the lash line.
        for w, a in ((7, 42), (4, 66)):
            draw.arc([cx - rx * 0.78, cy - ry * 0.42,
                      cx + rx * 0.78, cy + ry * 0.98],
                     start=18, end=162, fill=lash + (a,), width=w)
        # Lash line: tapered dark arc low in the eye.
        pts = []
        for i in range(41):
            t = i / 40.0
            ang = math.radians(18 + t * 144)
            pts.append((cx + math.cos(ang) * rx * 0.80,
                        cy + math.sin(ang) * ry * 0.72 + ry * 0.10))
        for i in range(len(pts) - 1):
            taper = math.sin(math.pi * (i + 0.5) / len(pts))
            draw.line([pts[i], pts[i + 1]],
                      fill=lash + (235,), width=max(2, int(2 + 4.5 * taper)))
    img = img.filter(ImageFilter.GaussianBlur(0.6))
    arr = np.asarray(img).copy()
    arr[:, :, 3] = np.minimum(arr[:, :, 3], (alpha * 255).astype(np.uint8))
    img = Image.fromarray(arr, "RGBA")

    for base in (repo / f"assets/characters/{character}",
                 repo / f"apps/game-godot/assets/characters/{character}"):
        (base / "rig").mkdir(parents=True, exist_ok=True)
        img.save(base / "rig" / "eyelids.png", optimize=True)
        # Record the layer + eye-top pivot in rig.json (idempotent).
        rig_path = base / "rig.json"
        rig = json.loads(rig_path.read_text())
        layers = [l for l in rig["layers"] if l["name"] != "eyelids"]
        head_at = next(i for i, l in enumerate(layers)
                       if l["name"] == "head")
        layers.insert(head_at + 1, {
            "name": "eyelids", "file": "rig/eyelids.png",
            "pivot": list(PIVOT[character])})
        rig["layers"] = layers
        rig_path.write_text(json.dumps(rig, indent=2) + "\n")
    print(character, "eyelids painted, pivot", PIVOT[character])
    return img


def main():
    repo = Path(__file__).resolve().parents[2]
    for character in ("pixel", "ember"):
        make_eyelids(repo, character)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
