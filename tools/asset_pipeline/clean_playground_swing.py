#!/usr/bin/env python3
"""Remove the painted left swing from the playground background
(v0.3.1) so Godot can draw a real animated swing (chains + seat)
that moves with the pet. The painted swing stayed still while the
pet swung over it. The vacated area is filled with mirrored
foliage from beside the swing frame, feather-blended; the frame
legs and top bar are kept. The right painted swing stays as
scenery. Run once; output overwrites both environment copies.
"""
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFilter

# Left swing assembly in the 1280x720 painting: chains x~235/290,
# top bar y~238, seat y~482.
BOX = (202, 244, 342, 504)


def main():
    repo = Path(__file__).resolve().parents[2]
    src = repo / "assets/environments/playground.png"
    img = Image.open(src).convert("RGB")
    # Inpaint only the thin swing assembly (two chains + seat);
    # a rectangular donor patch read as a visible rectangle.
    import cv2
    mask = Image.new("L", img.size, 0)
    draw = ImageDraw.Draw(mask)
    for chain_x in (227, 287):
        draw.line([(chain_x, 240), (chain_x, 484)], fill=255, width=13)
    # Seat area: grass donor from just below, feather-blended
    # (inpainting alone smears the blue seat into a blob).
    donor = img.crop((202, 510, 318, 556)).transpose(
        Image.FLIP_TOP_BOTTOM).filter(ImageFilter.GaussianBlur(1.5))
    seat_mask = Image.new("L", (116, 46), 0)
    ImageDraw.Draw(seat_mask).polygon(
        [(2, 2), (114, 2), (106, 44), (10, 44)], fill=255)
    seat_mask = seat_mask.filter(ImageFilter.GaussianBlur(4))
    img.paste(donor, (202, 462), seat_mask)
    bgr = cv2.cvtColor(np.asarray(img), cv2.COLOR_RGB2BGR)
    cleaned = cv2.inpaint(bgr, np.asarray(mask), 9, cv2.INPAINT_TELEA)
    base = cv2.cvtColor(cleaned, cv2.COLOR_BGR2RGB).astype(np.float32)
    out = Image.fromarray(np.clip(base, 0, 255).astype(np.uint8))
    for path in (repo / "assets/environments/playground.png",
                 repo / "apps/game-godot/assets/environments/playground.png"):
        out.save(path, optimize=True)
        print("cleaned", path)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
