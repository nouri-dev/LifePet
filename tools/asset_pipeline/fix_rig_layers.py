#!/usr/bin/env python3
"""Rebuild every character rig layer from its idle frame (v0.3.1).

Root cause of the v0.3.0 "extra hands" bug, reported by the user on
all four characters: the body layer kept the *silhouette* of the
arms/legs/tail/hover-ring (only its texture was inpainted), so when
the separate arm layer swung up, the original hand stayed down on
the body. Lux's body fill additionally used a shifted copy of the
whole sprite, which pasted flat robe polygons (and sleeve edges)
into the arm areas. Bolt had the hover ring on three layers at
once (body, feet, tail) and arm fragments under both arms.

This script re-cuts the layers from each idle.png with one rule:
every moving part exists on exactly one layer. The body alpha is
cut away under arms/tail/head/accessory/lanterns (keeping only a
shoulder/neck overlap disc under each pivot so rotation never
opens a gap), and the revealed body texture is inpainted from the
nearest known body colour, then softened. Arm/tail layers gain a
disc around their pivot so the joint stays covered while swinging.

Usage: python3 fix_rig_layers.py   (Pillow + numpy + scipy)
Writes both assets/characters/<id>/rig and the Godot copy.
"""
import sys
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFilter
from scipy import ndimage

sys.path.insert(0, str(Path(__file__).parent))
from extract_character_sheets import RIGS, LAYER_ORDER  # noqa: E402
import extract_lux_rig as lux_spec  # noqa: E402

CANVAS = 512


def poly_mask(points, feather=2.5):
    m = Image.new("L", (CANVAS, CANVAS), 0)
    ImageDraw.Draw(m).polygon(points, fill=255)
    return np.asarray(
        m.filter(ImageFilter.GaussianBlur(feather))).astype(np.float32) / 255


def ellipse_mask(cx, cy, rx, ry, feather=2.5):
    m = Image.new("L", (CANVAS, CANVAS), 0)
    ImageDraw.Draw(m).ellipse([cx - rx, cy - ry, cx + rx, cy + ry], fill=255)
    return np.asarray(
        m.filter(ImageFilter.GaussianBlur(feather))).astype(np.float32) / 255


def dilate(mask, px):
    return ndimage.binary_dilation(mask > 0.35,
                                   np.ones((px * 2 + 1, px * 2 + 1)))


def inpaint(rgba, fill_area, known):
    """Fill fill_area with nearest known colour, softened so the
    revealed body reads as cloth/fur/metal, not a flat polygon."""
    out = rgba.copy()
    if not fill_area.any() or not known.any():
        return out
    _, idx = ndimage.distance_transform_edt(~known, return_indices=True)
    nearest = rgba[idx[0], idx[1], :3].astype(np.float32)
    soft = np.asarray(Image.fromarray(
        nearest.astype(np.uint8)).filter(
        ImageFilter.GaussianBlur(6))).astype(np.float32)
    # Keep some original shading: blend soft fill toward nearest.
    fill = 0.55 * soft + 0.45 * nearest
    out[:, :, :3] = np.where(fill_area[:, :, None],
                             np.clip(fill, 0, 255).astype(np.uint8),
                             out[:, :, :3])
    return out


def layer(rgba, mask):
    out = rgba.copy()
    out[:, :, 3] = (rgba[:, :, 3].astype(np.float32)
                    * np.clip(mask, 0, 1)).astype(np.uint8)
    out[out[:, :, 3] < 8, :3] = 0
    return Image.fromarray(out, "RGBA")


def save(repo, character, layers):
    for base in (repo / f"assets/characters/{character}",
                 repo / f"apps/game-godot/assets/characters/{character}"):
        (base / "rig").mkdir(parents=True, exist_ok=True)
        for name, img in layers.items():
            img.save(base / "rig" / f"{name}.png", optimize=True)
    print(character, "rig rebuilt:", ", ".join(layers))


def fix_sprite_character(repo, character):
    idle = Image.open(
        repo / f"assets/characters/{character}/idle.png").convert("RGBA")
    rgba = np.asarray(idle).copy()
    alpha = rgba[:, :, 3].astype(np.float32) / 255
    spec = RIGS[character]
    masks = {k: poly_mask(v[0]) for k, v in spec.items()}
    pivots = {k: v[1] for k, v in spec.items()}

    # Moving-part regions that must NOT remain on the body.
    cut = np.zeros_like(alpha, dtype=bool)
    for name in ("arm-left", "arm-right"):
        px, py = pivots[name]
        cut |= dilate(masks[name], 3) & ~ellipse_mask(px, py, 32, 32).astype(bool)
    if character == "bolt":
        # Hover ring lives only on the tail layer.
        cut |= dilate(masks["tail"], 4)
        cut |= dilate(masks["feet"], 3)
    else:
        px, py = pivots["tail"]
        cut |= dilate(masks["tail"], 3) & ~ellipse_mask(px, py, 58, 58).astype(bool)
    hx, hy = pivots["head"]
    cut |= dilate(masks["head"], 3) & ~ellipse_mask(hx, hy, 98, 58).astype(bool)
    # Accessory stays painted over an inpainted body (scarf/sprout/
    # antenna): texture is filled below, alpha is not cut, or the
    # chest would open a hole when the accessory lags.

    body_mask = np.minimum(alpha, masks["body"])
    if character == "bolt":
        # Only the hover ring protrudes below the chest polygon.
        body_mask = np.where(dilate(masks["tail"], 3)
                             | dilate(masks["feet"], 3),
                             0.0, body_mask)
    hidden = (cut | dilate(masks["accessory"], 2)) & (alpha > 0.35)
    known = (alpha > 0.4) & ~hidden & (masks["body"] > 0.2) & ~cut
    body = inpaint(rgba, hidden & (masks["body"] > 0.2), known)

    layers = {}
    for name in LAYER_ORDER:
        if name == "body":
            layers[name] = layer(body, body_mask)
        elif name in ("arm-left", "arm-right", "tail"):
            px, py = pivots[name]
            mask = np.maximum(masks[name], ellipse_mask(px, py, 38, 38))
            if character == "bolt" and name == "tail":
                mask = masks[name]
            layers[name] = layer(rgba, mask)
        elif name == "head":
            # Accessory (sprout/antenna) must not duplicate here.
            # Ember's scarf sits at the neck: end the head above it
            # instead of cutting the scarf shape out of the muzzle.
            if character == "ember":
                mask = dilate(masks[name], 7) * poly_mask(
                    [(40, 30), (470, 30), (470, 306), (40, 306)],
                    feather=5)
            else:
                mask = masks[name] * (1 - dilate(masks["accessory"], 2))
            layers[name] = layer(rgba, mask)
        elif name == "feet":
            if character == "bolt":
                # Lower chassis only: no ring, no arm fragments.
                mask = poly_mask([(168, 398), (344, 398), (356, 448),
                                  (156, 448)])
                mask = mask * (1 - dilate(masks["arm-left"], 3)) \
                    * (1 - dilate(masks["arm-right"], 3)) \
                    * (1 - dilate(masks["tail"], 3))
            else:
                # Hind paws strip only; front paws belong to arms.
                mask = poly_mask([(104, 452), (392, 452), (396, 494),
                                  (100, 494)])
                mask = mask * (1 - dilate(masks["arm-left"], 3)) \
                    * (1 - dilate(masks["arm-right"], 3))
            layers[name] = layer(rgba, mask)
        else:  # accessory
            layers[name] = layer(rgba, masks[name])
    save(repo, character, layers)


def fix_lux(repo):
    idle = Image.open(repo / "assets/characters/lux/idle.png").convert("RGBA")
    rgba = np.asarray(idle).copy()
    alpha = rgba[:, :, 3].astype(np.float32) / 255
    masks = {k: poly_mask(v) for k, v in lux_spec.MASKS.items()}
    pivots = lux_spec.PIVOTS
    # Tight lantern shapes: the old rectangle masks carried hat/robe
    # fragments that travelled with the lantern swing.
    lantern_l = np.maximum(ellipse_mask(140, 210, 44, 64),
                           poly_mask([(128, 268), (152, 268), (146, 300),
                                      (134, 300)]))
    lantern_r = np.maximum(ellipse_mask(368, 244, 44, 64),
                           poly_mask([(356, 302), (380, 302), (374, 334),
                                      (362, 334)]))
    head_mask = np.maximum(ellipse_mask(256, 168, 84, 80),
                           poly_mask([(224, 205), (290, 205), (290, 250),
                                      (224, 250)]))
    # Head ends at the neck: the old layer carried the robe collar,
    # which tore against the chest when the head tilted.
    head_mask = head_mask * poly_mask([(150, 40), (365, 40), (365, 252),
                                       (150, 252)], feather=6)

    # Robe silhouette stays whole under the sleeves; only the
    # hand/sleeve texture is inpainted away (below), so no dark
    # wedge opens and no second hand remains.
    cut = np.zeros_like(alpha, dtype=bool)
    cut |= dilate(masks["hat"], 4)
    cut |= dilate(head_mask, 4) & ~ellipse_mask(256, 262, 80, 44).astype(bool)
    cut |= dilate(lantern_l, 4) | dilate(lantern_r, 4)
    # Hem band belongs to feet-hem only (no double robe edge).
    hem_band = poly_mask([(120, 452), (392, 452), (396, 496), (116, 496)],
                         feather=5)
    cut |= hem_band > 0.5

    body_mask = np.where(cut, 0.0, alpha)
    arm_area = dilate(masks["arm-left"], 3) | dilate(masks["arm-right"], 3)
    hidden = (cut | arm_area) & (alpha > 0.35)
    known = (alpha > 0.4) & ~hidden & ~cut
    body = inpaint(rgba, hidden, known)

    head = rgba.copy()
    hat_area = (masks["hat"] > 0.4) & (head_mask > 0.4)
    lum = rgba[:, :, :3].mean(axis=2, keepdims=True)
    bone = np.clip(225 + (lum - 110) * 0.35, 190, 250)
    head[:, :, :3] = np.where(
        hat_area[:, :, None],
        np.dstack([bone, bone * 0.97, bone * 0.90]), head[:, :, :3])
    head_alpha = np.where(head_mask > 0.02,
                          np.maximum(rgba[:, :, 3],
                                     (head_mask * 255).astype(np.uint8)), 0)
    head[:, :, 3] = head_alpha

    layers = {"body": layer(body, body_mask),
              "head": Image.fromarray(head, "RGBA"),
              "hat": layer(rgba, masks["hat"]),
              "lantern-left": layer(rgba, lantern_l),
              "lantern-right": layer(rgba, lantern_r),
              "feet-hem": layer(rgba, masks["feet-hem"])}
    for name, lantern in (("arm-left", lantern_l), ("arm-right", lantern_r)):
        px, py = pivots[name]
        mask = np.maximum(masks[name], ellipse_mask(px, py, 36, 36))
        mask = mask * (1 - dilate(lantern, 2))
        layers[name] = layer(rgba, mask)
    # Sparkles unchanged: keep the existing layer file.
    spark = Image.open(
        repo / "assets/characters/lux/rig/sparkles.png").convert("RGBA")
    layers["sparkles"] = spark
    save(repo, "lux", layers)


def main():
    repo = Path(__file__).resolve().parents[2]
    for character in ("pixel", "bolt", "ember"):
        fix_sprite_character(repo, character)
    fix_lux(repo)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
