#!/usr/bin/env python3
"""Extract Pixel/Bolt/Ember painted sprite packs (v0.3.0).

Input sheets are original 4x3 pose sheets generated for LifePet and
kept outside the repo. Each sheet has the same pose order:
idle, walk, work, sleep, happy, hungry, sick, critical, dead,
mischief, lock, back. The script removes the pale-cream background
by border flood-fill (preserving enclosed pale areas), preserves the
relative pose scale from the idle pose, and normalizes every frame
onto a 512x512 canvas anchored at the feet/hover baseline (y=492),
exactly like the Lux pack. It also cuts a layered idle rig per
character (tail/back, body, head, accessory, arms, feet/hover) with
pivots in rig.json, and crops the painted shop/playground diptych
into the two environment backgrounds.

Usage:
    python3 extract_character_sheets.py <sheet_dir>

sheet_dir must contain pixel-sheet.webp, bolt-sheet.webp,
ember-sheet.webp and shop-playground.webp.
Requires Pillow + numpy + scipy.
"""
import json
import sys
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFilter
from scipy import ndimage

POSES = ["idle", "walk", "work", "sleep", "happy", "hungry", "sick",
         "critical", "dead", "mischief", "lock", "back"]
CANVAS = 512
BASELINE = 492
IDLE_TARGET_H = 442
MAX_W = 492


def remove_background(crop: Image.Image, ghost: bool = False) -> Image.Image:
    rgb = np.asarray(crop.convert("RGB")).astype(np.float32)
    border = np.concatenate([
        rgb[:12].reshape(-1, 3), rgb[-12:].reshape(-1, 3),
        rgb[:, :12].reshape(-1, 3), rgb[:, -12:].reshape(-1, 3)])
    bg = np.median(border, axis=0)
    dist = np.sqrt(((rgb - bg) ** 2).sum(axis=2))
    saturation = rgb.max(axis=2) - rgb.min(axis=2)
    bg_like = (dist < 34) | ((dist < 78) & (saturation < 42))
    labels, _ = ndimage.label(bg_like)
    border_labels = set(np.unique(np.concatenate([
        labels[0], labels[-1], labels[:, 0], labels[:, -1]]))) - {0}
    bg_mask = np.isin(labels, list(border_labels))
    alpha = np.where(bg_mask, 0.0, 255.0)
    near = (~bg_mask) & (dist < 60) & ndimage.binary_dilation(
        bg_mask, np.ones((5, 5)))
    alpha[near] = np.clip((dist[near] - 18) / 42.0, 0.15, 1.0) * 255
    if ghost:
        # Memorial ghosts are pale against cream: keep the flood-fill
        # silhouette (their outlines enclose them) at slightly
        # translucent alpha and skip despill, which would darken the
        # pale ghost body. Distance-derived alpha kept the painted
        # halo glow as a background blob, so it is not used.
        alpha = np.where(bg_mask, 0.0, 238.0)
        alpha[near] = np.clip((dist[near] - 12) / 36.0, 0.1, 0.93) * 255
        closed = ndimage.binary_closing(
            alpha > 24, structure=np.ones((3, 3)), iterations=1)
        filled = ndimage.binary_fill_holes(closed)
        alpha[filled] = np.maximum(alpha[filled], 220)
    alpha_img = Image.fromarray(alpha.astype(np.uint8), "L")
    alpha_img = alpha_img.filter(ImageFilter.GaussianBlur(1.0))
    alpha = np.asarray(alpha_img).astype(np.float32)
    a = (alpha / 255.0)[..., None]
    with np.errstate(invalid="ignore", divide="ignore"):
        despilled = np.where(a > 0.03,
                             (rgb - bg * (1 - a)) / np.maximum(a, 0.03), rgb)
    edge = (a[..., 0] > 0.03) & (a[..., 0] < 0.97) & (not ghost)
    out_rgb = np.where(edge[..., None], np.clip(despilled, 0, 255), rgb)
    return Image.fromarray(
        np.dstack([out_rgb, alpha]).astype(np.uint8), "RGBA")


def drop_fragments(img: Image.Image) -> Image.Image:
    """Drop tiny detached specks (sparkles far from the subject are
    kept only when reasonably large); neighbor-pose fragments cannot
    occur because cells are cropped with an inset."""
    alpha = np.asarray(img)[:, :, 3] > 24
    labels, count = ndimage.label(alpha)
    if count == 0:
        return img
    sizes = ndimage.sum(alpha, labels, range(1, count + 1))
    main = sizes.max()
    keep = np.zeros_like(alpha)
    for i in range(1, count + 1):
        if sizes[i - 1] >= max(90, main * 0.004):
            keep |= labels == i
    arr = np.asarray(img).copy()
    arr[~keep, 3] = 0
    return Image.fromarray(arr, "RGBA")


def normalize(img: Image.Image, scale: float) -> Image.Image:
    # Fill RGB under transparent pixels with the nearest opaque color
    # so Lanczos resizing cannot bleed black into pale ghost edges.
    arr = np.asarray(img).copy()
    opaque = arr[:, :, 3] > 200
    if opaque.any() and not opaque.all():
        _, idx = ndimage.distance_transform_edt(~opaque, return_indices=True)
        nearest = arr[idx[0], idx[1], :3]
        weak = arr[:, :, 3] <= 200
        arr[:, :, :3] = np.where(weak[:, :, None], nearest, arr[:, :, :3])
        img = Image.fromarray(arr, "RGBA")
    bbox = img.getchannel("A").getbbox()
    if bbox is None:
        raise ValueError("empty frame after background removal")
    img = img.crop(bbox)
    s = min(scale, MAX_W / img.width, 486 / img.height)
    size = (max(1, round(img.width * s)), max(1, round(img.height * s)))
    img = img.resize(size, Image.LANCZOS)
    canvas = Image.new("RGBA", (CANVAS, CANVAS), (0, 0, 0, 0))
    canvas.alpha_composite(img, ((CANVAS - size[0]) // 2, BASELINE - size[1]))
    arr = np.asarray(canvas).copy()
    arr[arr[:, :, 3] < 8, :3] = 0
    return Image.fromarray(arr, "RGBA")


# Layer masks in normalized 512-canvas coordinates, per character.
# Each layer: polygon mask + pivot. Body keeps everything not claimed
# by head/accessory so part motion never reveals a hole; arm areas in
# the body are texture-filled from a shifted copy.
RIGS = {
    "pixel": {
        "tail": ([(315, 300), (395, 315), (438, 360), (430, 445),
                  (365, 478), (322, 420)], (335, 445)),
        "body": ([(118, 282), (342, 282), (355, 492), (112, 492)],
                 (256, 492)),
        "head": ([(82, 112), (128, 102), (205, 118), (300, 112),
                  (352, 112), (355, 235), (310, 305), (150, 305),
                  (82, 238)], (225, 292)),
        "accessory": ([(140, 48), (225, 42), (322, 58), (318, 112),
                       (242, 132), (218, 132), (150, 104)], (230, 122)),
        "arm-left": ([(118, 308), (190, 300), (205, 365), (188, 438),
                      (128, 442), (108, 365)], (168, 318)),
        "arm-right": ([(282, 300), (350, 310), (358, 370), (340, 442),
                       (282, 438), (268, 360)], (312, 318)),
        "feet": ([(118, 428), (345, 428), (355, 492), (110, 492)],
                 (232, 458)),
    },
    "bolt": {
        "tail": ([(138, 438), (375, 438), (392, 478), (350, 494),
                  (160, 494), (122, 476)], (256, 458)),
        "body": ([(145, 305), (368, 305), (382, 462), (132, 462)],
                 (256, 492)),
        "head": ([(102, 150), (145, 104), (365, 104), (412, 152),
                  (405, 292), (350, 330), (162, 330), (106, 290)],
                 (256, 318)),
        "accessory": ([(212, 42), (302, 42), (306, 128), (208, 128)],
                      (256, 120)),
        "arm-left": ([(92, 330), (188, 318), (205, 382), (185, 458),
                      (112, 462), (82, 392)], (172, 335)),
        "arm-right": ([(326, 318), (424, 332), (432, 395), (402, 462),
                       (330, 458), (310, 382)], (342, 335)),
        "feet": ([(132, 420), (382, 420), (398, 478), (350, 494),
                  (162, 494), (118, 476)], (256, 452)),
    },
    "ember": {
        "tail": ([(322, 145), (408, 122), (455, 190), (452, 390),
                  (385, 442), (328, 350)], (350, 420)),
        "body": ([(112, 318), (378, 318), (388, 492), (108, 492)],
                 (256, 492)),
        "head": ([(62, 78), (112, 48), (205, 82), (315, 55),
                  (388, 82), (390, 235), (330, 322), (145, 322),
                  (66, 238)], (232, 305)),
        "accessory": ([(132, 302), (345, 302), (358, 348), (292, 388),
                       (238, 350), (196, 394), (126, 346)], (238, 318)),
        "arm-left": ([(112, 355), (205, 345), (222, 420), (205, 492),
                      (128, 492), (102, 420)], (178, 365)),
        "arm-right": ([(248, 345), (345, 355), (358, 425), (340, 492),
                       (258, 492), (238, 420)], (292, 365)),
        "feet": ([(108, 428), (388, 428), (392, 492), (104, 492)],
                 (248, 458)),
    },
}
LAYER_ORDER = ["tail", "body", "feet", "arm-left", "arm-right",
               "head", "accessory"]


def poly_mask(points, feather=3):
    m = Image.new("L", (CANVAS, CANVAS), 0)
    ImageDraw.Draw(m).polygon(points, fill=255)
    return np.asarray(
        m.filter(ImageFilter.GaussianBlur(feather))).astype(np.float32) / 255


def cut_rig(character: str, idle: Image.Image) -> dict:
    rgba = np.asarray(idle).copy()
    alpha = rgba[:, :, 3].astype(np.float32) / 255
    spec = RIGS[character]
    masks = {k: poly_mask(v[0]) for k, v in spec.items()}
    # Body: fill arm/head/accessory areas with shifted texture, then
    # keep everything except the accessory and the head top.
    body = rgba.copy()
    # Fill areas hidden under arms/head/accessory with the nearest
    # known body color (distance-transform inpainting), so swinging
    # parts reveal fur/metal, never gray holes.
    hidden = np.zeros_like(alpha, dtype=bool)
    for name in ("arm-left", "arm-right", "head", "accessory"):
        hidden |= masks[name] > 0.35
    known = (alpha > 0.4) & ~hidden & (masks["body"] > 0.2)
    _, indices = ndimage.distance_transform_edt(
        ~known, return_indices=True)
    nearest = rgba[indices[0], indices[1], :3]
    fill_area = hidden & (alpha > 0.4) & (masks["body"] > 0.2)
    body[:, :, :3] = np.where(fill_area[:, :, None], nearest,
                              body[:, :, :3])
    body_mask = np.minimum(alpha, masks["body"])
    body_mask = np.minimum(body_mask, 1 - masks["accessory"] * 0.85)
    layers = {}
    for name in LAYER_ORDER:
        if name == "body":
            out = body.copy()
            out[:, :, 3] = (np.clip(body_mask, 0, 1) * 255).astype(np.uint8)
        else:
            out = rgba.copy()
            out[:, :, 3] = (rgba[:, :, 3].astype(np.float32)
                            * masks[name]).astype(np.uint8)
        arr = out.copy()
        arr[arr[:, :, 3] < 8, :3] = 0
        layers[name] = Image.fromarray(arr, "RGBA")
    pivots = {k: v[1] for k, v in spec.items()}
    rig = {"canvas": CANVAS, "baseline": BASELINE,
           "layers": [{"name": k, "file": f"rig/{k}.png",
                       "pivot": list(pivots[k])} for k in LAYER_ORDER]}
    return {"layers": layers, "rig": rig}


def main() -> int:
    repo = Path(__file__).resolve().parents[2]
    sheet_dir = Path(sys.argv[1])
    for character in ("pixel", "bolt", "ember"):
        sheet = Image.open(sheet_dir / f"{character}-sheet.webp").convert("RGB")
        cell_w, cell_h = sheet.width // 4, sheet.height // 3
        cuts = {}
        for i, pose in enumerate(POSES):
            x, y = (i % 4) * cell_w, (i // 4) * cell_h
            crop = sheet.crop((x + 6, y + 6, x + cell_w - 6, y + cell_h - 6))
            cuts[pose] = drop_fragments(
                remove_background(crop, ghost=(pose == "dead")))
        idle_bbox = cuts["idle"].getchannel("A").getbbox()
        scale = IDLE_TARGET_H / (idle_bbox[3] - idle_bbox[1])
        frames = {pose: normalize(cuts[pose], scale) for pose in POSES}
        rig = cut_rig(character, frames["idle"])
        for base in (repo / f"assets/characters/{character}",
                     repo / f"apps/game-godot/assets/characters/{character}"):
            (base / "rig").mkdir(parents=True, exist_ok=True)
            for pose, img in frames.items():
                img.save(base / f"{pose}.png", optimize=True)
            for name, img in rig["layers"].items():
                img.save(base / "rig" / f"{name}.png", optimize=True)
            (base / "rig.json").write_text(
                json.dumps(rig["rig"], indent=2) + "\n")
        print(character, "frames", len(frames), "rig layers",
              len(rig["layers"]), "scale", round(scale, 3))
    # Painted shop/playground diptych -> two 1280x720 backgrounds.
    diptych = Image.open(sheet_dir / "shop-playground.webp").convert("RGB")
    half = diptych.width // 2
    for name, box in (("shop", (0, 0, half, diptych.height)),
                      ("playground", (half, 0, diptych.width, diptych.height))):
        bg = diptych.crop(box).resize((1280, 720), Image.LANCZOS)
        for base in (repo / "assets/environments",
                     repo / "apps/game-godot/assets/environments"):
            base.mkdir(parents=True, exist_ok=True)
            bg.save(base / f"{name}.png", optimize=True)
        print("environment", name, bg.size)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
