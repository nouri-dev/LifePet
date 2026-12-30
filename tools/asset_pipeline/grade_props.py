#!/usr/bin/env python3
"""Trim + color-grade Blender prop renders into the game assets.

Eevee renders arrive as 448x448 transparent frames with the prop
small in the middle. This step trims to the alpha bounding box (so
Godot placement rectangles mean the prop itself), then applies one
consistent painterly grade — saturation, contrast, slight warm
lift and sharpening — so the 3D renders sit inside the painted
homes instead of looking pasted over them.

Usage:
    python3 grade_props.py <render_dir>
Outputs to assets/props/ and apps/game-godot/assets/props/.
"""
import sys
from pathlib import Path

from PIL import Image, ImageEnhance, ImageFilter


def grade(img: Image.Image) -> Image.Image:
    img = img.convert("RGBA")
    bbox = img.getchannel("A").getbbox()
    if bbox:
        pad = 6
        bbox = (max(0, bbox[0] - pad), max(0, bbox[1] - pad),
                min(img.width, bbox[2] + pad),
                min(img.height, bbox[3] + pad))
        img = img.crop(bbox)
    rgb = ImageEnhance.Color(img.convert("RGB")).enhance(1.22)
    rgb = ImageEnhance.Contrast(rgb).enhance(1.07)
    rgb = ImageEnhance.Brightness(rgb).enhance(1.04)
    # Gentle warm lift toward the painted palettes.
    r, g, b = rgb.split()
    r = r.point(lambda v: min(255, int(v * 1.04)))
    b = b.point(lambda v: int(v * 0.96))
    rgb = Image.merge("RGB", (r, g, b))
    out = rgb.convert("RGBA")
    out.putalpha(img.getchannel("A"))
    return out.filter(ImageFilter.UnsharpMask(radius=2, percent=68,
                                               threshold=2))


def main() -> int:
    repo = Path(__file__).resolve().parents[2]
    render_dir = Path(sys.argv[1])
    outs = [repo / "assets/props",
            repo / "apps/game-godot/assets/props"]
    for out in outs:
        out.mkdir(parents=True, exist_ok=True)
    for path in sorted(render_dir.glob("*.png")):
        if path.name == "montage.png":
            continue
        img = grade(Image.open(path))
        for out in outs:
            img.save(out / path.name, optimize=True)
        print(path.name, img.size)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
