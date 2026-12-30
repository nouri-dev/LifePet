#!/usr/bin/env python3
"""Extract painted Lux sprite frames from the approved concept sheets.

The sheets live outside the repo (generated concept art); this script
crops each pose, removes the cream background by border flood-fill
(so pale skull/lantern interiors enclosed by outlines survive),
feathers + despills edges, trims, and normalizes every frame onto a
512x512 canvas anchored at the feet baseline (y=492).

Usage:
    python3 extract_lux_sprites.py [sheet_dir]

sheet_dir defaults to ~/workspace/your_files and must contain the four
approved sheet files named below. Outputs PNG frames to
assets/characters/lux/ and copies them to the Godot project.
Requires Pillow + numpy + scipy.
"""
import shutil
import sys
from pathlib import Path

import numpy as np
from PIL import Image, ImageFilter
from scipy import ndimage

SHEETS = {
    "poses": "media-generation-original-full-body-2d-game-cha-0-a17f19d5-131b-43b4-8bf6-1f6fdbc3e0d1.webp",
    "behavior": "media-generation-behavior-states-infographic-sh-0-bd88ed11-b6a5-41de-885f-2f60e4fd991f.webp",
    "mood": "media-generation-mood-and-condition-states-info-0-2f6ea662-b1dc-423b-a3cc-29f5c9d9cb67.webp",
    "action": "media-generation-action-and-magic-poses-infogra-0-d19071e6-d150-46a0-b585-1b987957492b.webp",
    "angles": "media-generation-extended-full-body-camera-angl-0-5d0c0672-492d-48a1-a8b0-816f6652f792.webp",
}

# frame name -> (sheet, crop box l,t,r,b). Boxes are generous; neighbor
# fragments touching the crop edge away from the subject are dropped.
FRAMES = {
    "idle":         ("poses",    (0, 170, 475, 965)),
    "walk1":        ("poses",    (425, 170, 925, 965)),
    "work":         ("poses",    (855, 300, 1375, 965)),
    "sleep":        ("poses",    (1320, 420, 1860, 965)),
    "happy":        ("poses",    (1745, 150, 2288, 930)),
    "walk2":        ("behavior", (575, 35, 1165, 625)),
    "mischief":     ("behavior", (35, 600, 605, 1065)),
    "lock":         ("behavior", (1155, 600, 1745, 1065)),
    "whistle-run":  ("behavior", (1735, 575, 2320, 1065)),
    "hungry":       ("mood",     (545, 35, 1015, 560)),
    "sick":         ("mood",     (1420, 35, 1900, 545)),
    "critical":     ("mood",     (35, 575, 625, 1065)),
    "dead":         ("mood",     (1735, 575, 2320, 1065)),
    "back":         ("angles",   (1360, 40, 1785, 535)),
}

CANVAS = 512
BASELINE = 492
MAX_W = 488
MAX_H = 476


def remove_background(crop: Image.Image, ghost: bool = False) -> Image.Image:
    """Border flood-fill background removal with feathered alpha."""
    rgb = np.asarray(crop.convert("RGB")).astype(np.float32)
    h, w, _ = rgb.shape
    border = np.concatenate([
        rgb[:12].reshape(-1, 3), rgb[-12:].reshape(-1, 3),
        rgb[:, :12].reshape(-1, 3), rgb[:, -12:].reshape(-1, 3)])
    bg = np.median(border, axis=0)
    dist = np.sqrt(((rgb - bg) ** 2).sum(axis=2))
    saturation = rgb.max(axis=2) - rgb.min(axis=2)
    # Background-like: close to cream, or pale low-saturation ground
    # shadow. Flood from the border so enclosed pale areas (skull,
    # lantern glass) are preserved.
    bg_like = (dist < 34) | ((dist < 78) & (saturation < 42))
    labels, _ = ndimage.label(bg_like)
    border_labels = set(np.unique(np.concatenate([
        labels[0], labels[-1], labels[:, 0], labels[:, -1]]))) - {0}
    bg_mask = np.isin(labels, list(border_labels))
    # Soft alpha near the background boundary.
    alpha = np.where(bg_mask, 0.0, 255.0)
    # Feather: pixels close to bg color but not flooded get partial alpha.
    near = (~bg_mask) & (dist < 60) & ndimage.binary_dilation(bg_mask, np.ones((5, 5)))
    alpha[near] = np.clip((dist[near] - 18) / 42.0, 0.15, 1.0) * 255
    if ghost:
        # Memorial form is intentionally pale/translucent with faint
        # outlines the flood would leak through; derive alpha from
        # distance to cream instead and skip despill darkening.
        score = dist + np.maximum(0, rgb[:, :, 2] - rgb[:, :, 0]) * 2.0
        alpha = np.clip((score - 10) / 26.0, 0, 1) ** 0.7 * 238
        filled = ndimage.binary_fill_holes(alpha > 24)
        alpha[filled] = np.maximum(alpha[filled], 215)
    alpha_img = Image.fromarray(alpha.astype(np.uint8), "L")
    alpha_img = alpha_img.filter(ImageFilter.GaussianBlur(1.1))
    alpha = np.asarray(alpha_img).astype(np.float32)
    # Despill: pull semi-transparent edge colors away from cream.
    a = (alpha / 255.0)[..., None]
    with np.errstate(invalid="ignore", divide="ignore"):
        despilled = np.where(a > 0.03, (rgb - bg * (1 - a)) / np.maximum(a, 0.03), rgb)
    edge = (a[..., 0] > 0.03) & (a[..., 0] < 0.97) & (not ghost)
    out_rgb = np.where(edge[..., None], np.clip(despilled, 0, 255), rgb)
    rgba = np.dstack([out_rgb, alpha]).astype(np.uint8)
    return Image.fromarray(rgba, "RGBA")


def drop_neighbor_fragments(img: Image.Image) -> Image.Image:
    """Remove components touching left/right crop edges whose centroid
    is in the outer 12% (fragments of neighboring poses), keeping the
    subject and its lanterns/sparkles."""
    alpha = np.asarray(img)[:, :, 3] > 24
    labels, count = ndimage.label(alpha)
    if count == 0:
        return img
    h, w = alpha.shape
    sizes = ndimage.sum(alpha, labels, range(1, count + 1))
    main = int(np.argmax(sizes)) + 1
    keep = np.zeros_like(alpha)
    for i in range(1, count + 1):
        comp = labels == i
        ys, xs = np.nonzero(comp)
        cx = xs.mean() / w
        touches_edge = xs.min() <= 2 or xs.max() >= w - 3 or ys.min() <= 2 or ys.max() >= h - 3
        if i == main or not touches_edge or (0.18 < cx < 0.82 and sizes[i - 1] < 0.02 * sizes[main - 1]):
            keep |= comp
    arr = np.asarray(img).copy()
    arr[~keep, 3] = 0
    return Image.fromarray(arr, "RGBA")


def normalize(img: Image.Image) -> Image.Image:
    bbox = img.getchannel("A").getbbox()
    if bbox is None:
        raise ValueError("empty frame after background removal")
    img = img.crop(bbox)
    scale = min(MAX_W / img.width, MAX_H / img.height)
    size = (max(1, round(img.width * scale)), max(1, round(img.height * scale)))
    img = img.resize(size, Image.LANCZOS)
    canvas = Image.new("RGBA", (CANVAS, CANVAS), (0, 0, 0, 0))
    canvas.alpha_composite(img, ((CANVAS - size[0]) // 2, BASELINE - size[1]))
    return canvas


def main() -> int:
    repo = Path(__file__).resolve().parents[2]
    sheet_dir = Path(sys.argv[1]) if len(sys.argv) > 1 else Path.home() / "workspace/your_files"
    out_dirs = [repo / "assets/characters/lux",
                repo / "apps/game-godot/assets/characters/lux"]
    for d in out_dirs:
        d.mkdir(parents=True, exist_ok=True)
    sheets = {name: Image.open(sheet_dir / fname).convert("RGB")
              for name, fname in SHEETS.items()}
    for frame, (sheet, box) in FRAMES.items():
        crop = sheets[sheet].crop(box)
        cut = remove_background(crop, ghost=(frame == "dead"))
        if frame == "back":
            # The back-view lantern glass is pale cyan with a broken
            # outline; the border flood leaks in and despill darkens
            # it. Restore original sheet colors inside the lantern
            # ellipse and raise alpha where the pixel is not cream.
            rgb = np.asarray(crop).astype(np.float32)
            arr = np.asarray(cut).copy().astype(np.float32)
            h, w = rgb.shape[:2]
            yy, xx = np.mgrid[0:h, 0:w]
            ellipse = np.clip(1 - (((xx - 104) / 42.0) ** 2
                                   + ((yy - 252) / 60.0) ** 2), 0, 1)
            mask = np.clip(ellipse * 2.2, 0, 1)
            bg = np.median(np.concatenate(
                [rgb[:12].reshape(-1, 3), rgb[-12:].reshape(-1, 3)]), axis=0)
            dist = np.sqrt(((rgb - bg) ** 2).sum(axis=2))
            arr[:, :, :3] = rgb * mask[:, :, None] + arr[:, :, :3] * (1 - mask[:, :, None])
            arr[:, :, 3] = np.maximum(
                arr[:, :, 3], mask * np.clip((dist - 5) / 13.0, 0, 1) * 255)
            cut = Image.fromarray(np.clip(arr, 0, 255).astype(np.uint8), "RGBA")
        sprite = normalize(drop_neighbor_fragments(cut))
        arr = np.asarray(sprite).copy()
        arr[arr[:, :, 3] < 8, :3] = 0
        sprite = Image.fromarray(arr, "RGBA")
        for d in out_dirs:
            sprite.save(d / f"{frame}.png", optimize=True)
        print(f"{frame}: {box} -> {sprite.size}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
