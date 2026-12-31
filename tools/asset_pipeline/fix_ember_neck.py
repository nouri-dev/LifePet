#!/usr/bin/env python3
"""Ember neck junction, v0.3.2 second fix: hide it under the scarf.

The first fix painted a flat cream chin tuft and stretched fur rows
across the neck; at walk extremes that read as a horizontal smeared
band under the chin (parent review of lifepet-ember-neck-v032fix).

New approach, no painted fill at the junction at all:
- The leaf scarf is extracted whole from idle (band, knot and the
  hanging leaves, which previously sat partly on the arm layer) and
  enlarged ~1.25x/1.45x about the knot into a collar that overlaps
  the chin above and the chest below.
- The head is re-cut from idle with a curved lower boundary that
  ends *under* the enlarged scarf; any strip revealed by the (now
  gentler) head tilt is original chin fur, never stretched texture.
- The body top is cut along a curve *under* the scarf's lower edge,
  removing the inpainted smear band from the body layer entirely.
- Green scarf pixels are removed from both arm layers (the scarf
  lives only on the accessory layer).
Both shells attach the scarf to the body motion (Godot parents it to
the body node; WPF gives it the body's sway), so the collar can
never lag away from the junction it covers.

Usage: python3 fix_ember_neck.py   (Pillow + numpy + scipy)
Writes head/body/accessory/arm-left/arm-right to both asset paths.
"""
from pathlib import Path

import numpy as np
from PIL import Image, ImageFilter
from scipy import ndimage

CANVAS = 512
# Enlarged-scarf geometry (idle scarf: x113-317, y290-385, knot
# near (205, 345)). Scaling about the knot lifts the band's top edge
# over the chin and drops the hanging leaves over the chest cut.
KNOT = (205.0, 345.0)
SCALE_X, SCALE_Y, SHIFT_Y = 1.25, 1.45, -6.0
# Curved cut boundaries, (x, y) control points, cosine-interpolated.
# Head ends this far *below* the enlarged scarf's top edge.
HEAD_CUT = [(40, 286), (90, 300), (130, 316), (175, 330),
            (220, 324), (265, 304), (310, 292), (355, 290), (400, 286)]
# Body starts this far *above* the enlarged scarf's lower edge.
BODY_CUT = [(80, 330), (115, 344), (155, 360), (200, 372),
            (245, 360), (290, 342), (325, 328), (360, 334), (400, 340)]


def green_mask(rgb, hue_min=52):
    """Hue-based green (scarf) detection; orange/cream fur hue is
    below ~45 degrees, scarf green above ~70 (olive shadow ~55)."""
    f = rgb.astype(np.float32) / 255
    mx = f.max(axis=2)
    mn = f.min(axis=2)
    d = mx - mn
    hue = np.zeros_like(mx)
    nz = d > 0.08
    mr = nz & (mx == f[:, :, 0])
    hue[mr] = (60 * ((f[:, :, 1] - f[:, :, 2])[mr] / d[mr])) % 360
    mg = nz & (mx == f[:, :, 1])
    hue[mg] = 60 * ((f[:, :, 2] - f[:, :, 0])[mg] / d[mg]) + 120
    mb = nz & (mx == f[:, :, 2])
    hue[mb] = 60 * ((f[:, :, 0] - f[:, :, 1])[mb] / d[mb]) + 240
    return (hue > hue_min) & (hue < 175) & (d > 0.10)


def curve_y(points):
    """Smooth y(x) for every canvas column from control points."""
    xs = np.arange(CANVAS, dtype=np.float32)
    px = np.array([p[0] for p in points], dtype=np.float32)
    py = np.array([p[1] for p in points], dtype=np.float32)
    y = np.interp(xs, px, py)
    # Cosine-smooth the piecewise-linear curve.
    kernel = np.hanning(61)
    kernel /= kernel.sum()
    return np.convolve(np.pad(y, 30, mode="edge"), kernel, mode="valid")


def band_alpha(cut_points, keep_above, feather=5.0):
    """Alpha multiplier keeping pixels above (or below) the curve."""
    ys = np.arange(CANVAS, dtype=np.float32)[:, None]
    cut = curve_y(cut_points)[None, :]
    dist = (cut - ys) if keep_above else (ys - cut)
    return np.clip(0.5 + dist / feather, 0, 1)


def build_scarf(idle):
    """Whole scarf from idle, enlarged into a neck collar."""
    rgba = np.asarray(idle).copy()
    green = green_mask(rgba[:, :, :3]) & (rgba[:, :, 3] > 40)
    green[:255] = False
    green[420:] = False
    green[:, :85] = False
    green[:, 385:] = False
    # Keep the painted dark outline fringe around the leaves.
    keep = ndimage.binary_dilation(green, np.ones((7, 7))) \
        & (rgba[:, :, 3] > 40)
    # Only the scarf's connected mass, no stray green specks.
    lab, count = ndimage.label(keep)
    if count > 1:
        sizes = ndimage.sum(keep, lab, range(1, count + 1))
        keep = lab == int(np.argmax(sizes)) + 1
    rgba[:, :, 3] = np.where(keep, rgba[:, :, 3], 0)
    scarf = Image.fromarray(rgba, "RGBA")
    # Affine enlarge about the knot: PIL transform maps output ->
    # input, so invert the scale/offset.
    kx, ky = KNOT
    a, e = 1.0 / SCALE_X, 1.0 / SCALE_Y
    c = kx - a * kx
    f = ky - e * (ky + SHIFT_Y)
    big = scarf.transform((CANVAS, CANVAS), Image.AFFINE,
                          (a, 0, c, 0, e, f), resample=Image.BICUBIC)
    arr = np.asarray(big).copy()
    # Feather the silhouette a touch so the scaled outline is not
    # harder than the painted head/body edges beside it.
    alpha = Image.fromarray(arr[:, :, 3]).filter(
        ImageFilter.GaussianBlur(1.1))
    arr[:, :, 3] = np.asarray(alpha)
    return Image.fromarray(arr, "RGBA")


def build_head(idle):
    """Head re-cut from idle, curved lower edge under the scarf."""
    rgba = np.asarray(idle).copy()
    alpha = rgba[:, :, 3].astype(np.float32) / 255
    # Head silhouette: everything above the cut, minus the tail tip
    # beside the right cheek (tail layer shows there instead).
    ys, xs = np.mgrid[0:CANVAS, 0:CANVAS]
    tail_tip = (xs > 352) & (ys > 110)
    mask = band_alpha(HEAD_CUT, keep_above=True) * ~tail_tip
    # No green on the head: scarf pixels under the chin would peek
    # out as a green strip when the head tilts.
    green = green_mask(rgba[:, :, :3], hue_min=45) & (rgba[:, :, 3] > 40)
    green[:270] = False
    mask = mask * ~ndimage.binary_dilation(green, np.ones((3, 3)))
    rgba[:, :, 3] = (255 * np.minimum(alpha, mask)).astype(np.uint8)
    return Image.fromarray(rgba, "RGBA")


def build_body(body_img, idle):
    """Body with the smeared top band cut away under the scarf.

    The cut alone left dark notches beside the knot and under the
    scarf's right leaf, where the old body alpha had already been
    carved by the tail/arm cuts. Fill those side notches with the
    idle frame's own fur (never the cream chin centre), tucked
    under the scarf edges."""
    arr = np.asarray(body_img).copy()
    mask = band_alpha(BODY_CUT, keep_above=False)
    arr[:, :, 3] = (arr[:, :, 3].astype(np.float32) * mask).astype(np.uint8)
    src = np.asarray(idle).copy()
    ys, xs = np.mgrid[0:CANVAS, 0:CANVAS]
    cut = curve_y(BODY_CUT)[None, :]
    side = (xs < 172) | (xs > 238)
    band = (ys > cut - 34) & (ys < cut + 34) & side \
        & (xs > 92) & (xs < 372) & (ys > 292)
    green = green_mask(src[:, :, :3], hue_min=45)
    paint = band & (src[:, :, 3] > 40) & ~green & (arr[:, :, 3] < 40)
    # Feather the patch's top edge under the scarf.
    fade = np.clip((ys - (cut - 34)) / 16.0, 0, 1)
    arr[paint, :3] = src[paint, :3]
    arr[paint, 3] = np.maximum(
        arr[paint, 3], (255 * fade[paint]).astype(np.uint8))
    # Chest notch right of the knot: in idle that spot is covered
    # by the scarf's hanging leaf, so no fur exists there to copy.
    # Fill it with the chest fur from just below the leaves.
    dist = ((xs - 242) / 36.0) ** 2 + ((ys - 360) / 27.0) ** 2
    chest = (dist < 1.0) & (arr[:, :, 3] < 40)
    sample_y = np.clip(ys + 52, 0, CANVAS - 1)
    ok = chest & (src[sample_y, xs, 3] > 40) \
        & ~green[sample_y, xs]
    arr[ok, :3] = src[sample_y[ok], xs[ok], :3]
    arr[ok, 3] = np.maximum(
        arr[ok, 3],
        (255 * np.clip(1.15 - dist[ok], 0, 1)).astype(np.uint8))
    # No body sliver outside the left silhouette beside the scarf.
    arr[325:405, :112, 3] = 0
    return Image.fromarray(arr, "RGBA")


def clean_arm(arm_img):
    """Scarf green lives only on the accessory layer."""
    arr = np.asarray(arm_img).copy()
    green = green_mask(arr[:, :, :3], hue_min=45) & (arr[:, :, 3] > 40)
    green[:290] = False
    arr[ndimage.binary_dilation(green, np.ones((3, 3))), 3] = 0
    return Image.fromarray(arr, "RGBA")


def rebuild(repo, layers):
    """Replace head/body/accessory/arms in a layers dict."""
    idle = Image.open(
        repo / "assets/characters/ember/idle.png").convert("RGBA")
    layers["accessory"] = build_scarf(idle)
    layers["head"] = build_head(idle)
    layers["body"] = build_body(layers["body"], idle)
    layers["arm-left"] = clean_arm(layers["arm-left"])
    layers["arm-right"] = clean_arm(layers["arm-right"])
    return layers


def main():
    repo = Path(__file__).resolve().parents[2]
    layers = {}
    for name in ("body", "arm-left", "arm-right"):
        layers[name] = Image.open(
            repo / f"assets/characters/ember/rig/{name}.png"
        ).convert("RGBA")
    layers = rebuild(repo, layers)
    for base in (repo / "assets/characters/ember",
                 repo / "apps/game-godot/assets/characters/ember"):
        for name, img in layers.items():
            img.save(base / "rig" / f"{name}.png", optimize=True)
    print("ember neck rebuilt:", ", ".join(layers))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
