#!/usr/bin/env python3
"""Cut the painted idle Lux sprite into a layered animation rig.

Layers (512x512 canvas, same anchor as pose frames): hat, head,
body (robe, arm areas texture-filled so swinging arms reveal cloth,
not holes), arm-left, arm-right, lantern-left, lantern-right,
feet-hem, sparkles. Pivots are written to rig.json next to the PNGs.
Run extract_lux_sprites.py first.
"""
import json
import shutil
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFilter

PIVOTS = {
    "hat": (256, 142), "head": (256, 228), "body": (256, 492),
    "arm-left": (208, 272), "arm-right": (318, 272),
    "lantern-left": (142, 148), "lantern-right": (366, 182),
    "feet-hem": (256, 468), "sparkles": (256, 256),
}

# Polygon masks in 512-canvas coordinates (see idle-grid reference).
MASKS = {
    "hat": [(118, 158), (138, 92), (196, 34), (262, 16), (338, 30),
            (388, 78), (398, 150), (352, 188), (326, 146), (300, 118),
            (205, 112), (168, 140), (146, 186)],
    "arm-left": [(150, 252), (205, 238), (238, 272), (232, 340),
                 (205, 398), (162, 402), (140, 330)],
    "arm-right": [(292, 252), (338, 244), (366, 292), (360, 392),
                  (322, 414), (292, 360), (286, 296)],
    "lantern-left": [(100, 132), (172, 132), (178, 292), (104, 292)],
    "lantern-right": [(326, 168), (404, 168), (404, 330), (330, 330)],
    "feet-hem": [(146, 428), (370, 428), (378, 492), (140, 492)],
}


def poly_mask(points, feather=3):
    m = Image.new("L", (512, 512), 0)
    ImageDraw.Draw(m).polygon(points, fill=255)
    return np.asarray(m.filter(ImageFilter.GaussianBlur(feather))).astype(np.float32) / 255


def ellipse_mask(cx, cy, rx, ry, feather=3):
    m = Image.new("L", (512, 512), 0)
    ImageDraw.Draw(m).ellipse([cx - rx, cy - ry, cx + rx, cy + ry], fill=255)
    return np.asarray(m.filter(ImageFilter.GaussianBlur(feather))).astype(np.float32) / 255


def apply_mask(rgba, mask):
    out = rgba.copy()
    out[:, :, 3] = (rgba[:, :, 3].astype(np.float32) * mask).astype(np.uint8)
    return Image.fromarray(out, "RGBA")


def main():
    repo = Path(__file__).resolve().parents[2]
    src = Image.open(repo / "assets/characters/lux/idle.png").convert("RGBA")
    rgba = np.asarray(src).copy()
    alpha = rgba[:, :, 3].astype(np.float32) / 255
    masks = {k: poly_mask(v) for k, v in MASKS.items()}
    # Head: skull ellipse + neck; top of skull (hidden by hat in the
    # source) is bone-filled so hat tilt reveals skull, not a hole.
    head_mask = np.maximum(ellipse_mask(256, 168, 84, 80),
                           poly_mask([(224, 210), (290, 210), (290, 258), (224, 258)]))
    head = rgba.copy()
    hat_area = (masks["hat"] > 0.4) & (head_mask > 0.4)
    lum = rgba[:, :, :3].mean(axis=2, keepdims=True)
    bone = np.clip(225 + (lum - 110) * 0.35, 190, 250)
    head[:, :, :3] = np.where(hat_area[:, :, None],
                               np.dstack([bone, bone * 0.97, bone * 0.90]), head[:, :, :3])
    head[:, :, 3] = np.where(head_mask > 0.02,
                              np.maximum(rgba[:, :, 3], (head_mask * 255).astype(np.uint8)),
                              0)
    # Body: everything except hat/head/lanterns; arm areas filled with
    # shifted robe texture so arm swing reveals cloth.
    body = rgba.copy()
    shifted = np.roll(rgba, 58, axis=1)
    shifted_r = np.roll(rgba, -58, axis=1)
    for name, tex in (("arm-left", shifted), ("arm-right", shifted_r)):
        m = (masks[name] > 0.35) & (alpha > 0.4)
        fill = np.where((tex[:, :, 3] > 200)[:, :, None], tex[:, :, :3],
                        np.array([74, 36, 144], dtype=np.uint8))
        body[:, :, :3] = np.where(m[:, :, None], fill, body[:, :, :3])
    body_mask = alpha.copy()
    for name in ("hat", "lantern-left", "lantern-right"):
        body_mask = np.minimum(body_mask, 1 - masks[name])
    body_mask = np.minimum(body_mask, 1 - np.maximum(head_mask - 0.25, 0))
    # Keep collar overlap under the head.
    collar = poly_mask([(190, 218), (322, 218), (340, 300), (172, 300)])
    body_mask = np.maximum(body_mask, np.minimum(alpha, collar))
    layers = {
        "hat": apply_mask(rgba, masks["hat"]),
        "head": Image.fromarray(head, "RGBA"),
        "body": apply_mask(body, np.clip(body_mask, 0, 1)),
        "arm-left": apply_mask(rgba, masks["arm-left"]),
        "arm-right": apply_mask(rgba, masks["arm-right"]),
        "lantern-left": apply_mask(rgba, masks["lantern-left"]),
        "lantern-right": apply_mask(rgba, masks["lantern-right"]),
        "feet-hem": apply_mask(rgba, masks["feet-hem"]),
    }
    # Sparkle effect layer: gold four-point stars + cyan motes.
    spark = Image.new("RGBA", (512, 512), (0, 0, 0, 0))
    d = ImageDraw.Draw(spark)
    for cx, cy, r in [(70, 90, 20), (448, 70, 24), (44, 300, 15),
                      (470, 330, 17), (110, 440, 13), (410, 452, 14),
                      (256, 30, 16), (150, 52, 11), (370, 44, 12)]:
        d.polygon([(cx, cy - r), (cx + r * .18, cy - r * .18), (cx + r, cy),
                   (cx + r * .18, cy + r * .18), (cx, cy + r),
                   (cx - r * .18, cy + r * .18), (cx - r, cy),
                   (cx - r * .18, cy - r * .18)], fill=(245, 197, 66, 235))
        d.ellipse([cx - 4, cy - 4, cx + 4, cy + 4], fill=(255, 243, 196, 255))
    layers["sparkles"] = spark
    rig = {"canvas": 512, "baseline": 492,
           "layers": [{"name": k, "file": f"rig/{k}.png", "pivot": list(PIVOTS[k])}
                      for k in ["lantern-left", "lantern-right", "body", "feet-hem",
                                "arm-left", "arm-right", "head", "hat", "sparkles"]]}
    for base in (repo / "assets/characters/lux",
                 repo / "apps/game-godot/assets/characters/lux"):
        out = base / "rig"
        out.mkdir(parents=True, exist_ok=True)
        for name, img in layers.items():
            arr = np.asarray(img).copy()
            arr[arr[:, :, 3] < 8, :3] = 0
            Image.fromarray(arr, "RGBA").save(out / f"{name}.png", optimize=True)
        (base / "rig.json").write_text(json.dumps(rig, indent=2) + "\n")
    print("rig layers:", ", ".join(layers))


if __name__ == "__main__":
    main()
