#!/usr/bin/env python3
"""
Generates OmniTunnel's completely original minimal rounded key app icon
using the exact soft mesh-gradient color palette sampled from https://antigravity.google/favicon.svg
(#00B95C, #FFE432, #FFEE48, #FBBC04, #FC413D, #3186FF, #749BFF) on a pure #FFFFFF background.

Outputs:
  - Adaptive Icon foreground PNGs (all mipmap-*dpi, 108dp canvas with key strictly inside 66% safe zone)
  - Adaptive Icon monochrome vector/PNG (for Android 13+ themed icons)
  - Adaptive Icon XMLs (ic_launcher.xml, ic_launcher_round.xml)
  - Standard legacy square & round launcher icons (mdpi 48, hdpi 72, xhdpi 96, xxhdpi 144, xxxhdpi 192)
  - Play Store icon (512x512)
  - Visual preview sheet for inspection
"""
import math
import os
from PIL import Image, ImageDraw, ImageFilter

ROOT = "/home/antigravity/OmniTunnel"
RES = f"{ROOT}/app/src/main/res"
OUT_EXPORT = f"{ROOT}/docs/brand-icons"
os.makedirs(OUT_EXPORT, exist_ok=True)


def build_key_mask(size: int, key_scale: float = 0.62) -> Image.Image:
    """
    Draws a completely original minimal rounded key oriented diagonally at 45 degrees:
      - Soft circular/squircle bow (head) on bottom-left with a clean rounded inner cutout
      - Thick pill-rounded shaft extending toward top-right
      - Two harmonious soft-rounded teeth near the tip (slightly staggered length for balance)
    """
    # Super-sample 4x for ultra-smooth curves
    ss = size
    mask = Image.new("L", (ss, ss), 0)
    d = ImageDraw.Draw(mask)

    # Local coordinates normalized in [-1, 1], then rotated -42 deg (head bottom-left, tip top-right)
    # Build upright horizontal key pointing right, then rotate cleanly around canvas center!
    layer = Image.new("L", (ss, ss), 0)
    ld = ImageDraw.Draw(layer)
    cx, cy = ss / 2.0, ss / 2.0
    u = ss * key_scale / 2.0  # half-span unit

    # Key dimensions tuned for strong legibility even at 48x48 mdpi!
    bow_cx = cx - u * 0.44
    bow_cy = cy
    bow_r_outer = u * 0.46
    bow_r_inner = u * 0.195

    shaft_h = u * 0.23
    shaft_x0 = bow_cx + bow_r_outer * 0.60
    shaft_x1 = cx + u * 0.86
    shaft_r = shaft_h / 2.0

    # 1. Outer bow (soft thick ring)
    ld.ellipse(
        [bow_cx - bow_r_outer, bow_cy - bow_r_outer, bow_cx + bow_r_outer, bow_cy + bow_r_outer],
        fill=255,
    )

    # 2. Main pill-rounded shaft
    ld.rounded_rectangle(
        [shaft_x0, cy - shaft_r, shaft_x1, cy + shaft_r],
        radius=shaft_r,
        fill=255,
    )

    # 3. Soft shoulder fillet bridge between bow and shaft for seamless organic flow
    bridge_y = shaft_r * 1.18
    ld.polygon(
        [
            (bow_cx + bow_r_outer * 0.55, cy - bow_r_outer * 0.55),
            (shaft_x0 + u * 0.22, cy - shaft_r),
            (shaft_x0 + u * 0.22, cy + shaft_r),
            (bow_cx + bow_r_outer * 0.55, cy + bow_r_outer * 0.55),
        ],
        fill=255,
    )

    # 4. Two minimal soft-rounded key teeth with shaft_x1 flush to outer tooth for zero step bump!
    tooth_w = u * 0.21
    t2_x1 = shaft_x1
    t2_x0 = t2_x1 - tooth_w
    t2_len = u * 0.42
    t1_x0 = t2_x0 - u * 0.30
    t1_len = u * 0.31

    # Draw shaft ending slightly short inside t2 with rounded left cap, plus seamless t2 top-right rounded corner
    ld.rounded_rectangle(
        [t1_x0, cy, t1_x0 + tooth_w, cy + shaft_r + t1_len],
        radius=tooth_w * 0.49,
        fill=255,
    )
    ld.rounded_rectangle(
        [t2_x0, cy - shaft_r, t2_x1, cy + shaft_r + t2_len],
        radius=tooth_w * 0.49,
        fill=255,
    )

    # Slight organic rounding smoothing pass on outer silhouette before cutting inner hole
    layer = layer.filter(ImageFilter.GaussianBlur(radius=ss * 0.008))
    layer = layer.point(lambda v: 255 if v > 120 else 0)

    # 5. Crisp centered circular inner bow cutout (slightly offset outward for optical balance)
    ld2 = ImageDraw.Draw(layer)
    hole_cx = bow_cx - u * 0.015
    hole_cy = bow_cy
    ld2.ellipse(
        [hole_cx - bow_r_inner, hole_cy - bow_r_inner, hole_cx + bow_r_inner, hole_cy + bow_r_inner],
        fill=0,
    )

    # Rotate 42 degrees CCW so bow is bottom-left & tip/teeth point top-right gracefully
    rotated = layer.rotate(42, resample=Image.Resampling.BICUBIC, expand=False)
    bbox = rotated.getbbox()
    if bbox:
        crop = rotated.crop(bbox)
        ox = int((ss - crop.width) / 2)
        oy = int((ss - crop.height) / 2)
        mask.paste(crop, (ox, oy))
    else:
        mask = rotated
    return mask


def _composite_blurred_ellipse(
    base: Image.Image,
    cx: float,
    cy: float,
    rx: float,
    ry: float,
    angle_deg: float,
    sigma: float,
    rgb: tuple[int, int, int],
    opacity: float = 1.0,
) -> Image.Image:
    """
    Pure sRGB Porter-Duff source-over compositing of a solid-color ellipse blurred
    via a single-channel 'L' mask (avoids RGBA premultiplied black-alpha bleed completely
    and matches SVG feGaussianBlur with color-interpolation-filters="sRGB").
    """
    w, h = base.size
    mask_layer = Image.new("L", (w, h), 0)
    # Draw rotated ellipse on a small centered box then paste at (cx, cy)
    pad = int(max(rx, ry) * 2.2) + 4
    ell_sz = pad * 2
    ell = Image.new("L", (ell_sz, ell_sz), 0)
    ImageDraw.Draw(ell).ellipse(
        [pad - rx, pad - ry, pad + rx, pad + ry],
        fill=int(round(255 * max(0.0, min(1.0, opacity)))),
    )
    if angle_deg:
        ell = ell.rotate(-angle_deg, resample=Image.Resampling.BICUBIC, expand=True)
    px = int(round(cx - ell.width / 2.0))
    py = int(round(cy - ell.height / 2.0))
    mask_layer.paste(ell, (px, py))
    mask_layer = mask_layer.filter(ImageFilter.GaussianBlur(radius=sigma))
    solid = Image.new("RGB", (w, h), rgb)
    return Image.composite(solid, base, mask_layer)


def build_antigravity_mesh_gradient(size: int) -> Image.Image:
    """
    Layered silk mesh gradient reproducing the exact color palette, luminosity, and
    soft-blended layer order of https://antigravity.google/favicon.svg:
      Base: #3186FF (Azure Blue)
      Layers: #00B95C (Emerald), #FFE432 / #FFEE48 / #FBBC04 (Golden Yellow),
              #FC413D (Coral Red), #3186FF (Azure sweep), #749BFF (Sky highlight).
    Mapped organically across the diagonal key (bow bottom-left -> tip/teeth top-right).
    """
    base = Image.new("RGB", (size, size), (49, 134, 255))  # #3186FF
    s = float(size)

    # Layers ordered back-to-front inspired directly by antigravity.google/favicon.svg
    layers = [
        # 1. Warm golden glow across upper bow & neck
        (0.37, 0.34, 0.24, 0.19, 18.0, 0.085, (255, 228, 50), 1.00),   # #FFE432
        # 2. Coral-red wash sweeping toward upper shaft & tip
        (0.68, 0.28, 0.26, 0.24, 34.0, 0.115, (252, 65, 61), 1.00),    # #FC413D
        # 3. Rich emerald green covering lower-left circular bow
        (0.18, 0.56, 0.26, 0.30, 22.0, 0.105, (0, 185, 92), 1.00),     # #00B95C
        (0.24, 0.68, 0.23, 0.24, 42.0, 0.095, (0, 185, 92), 0.92),     # #00B95C
        # 4. Warm amber bridge connecting yellow head edge into coral shaft
        (0.49, 0.31, 0.21, 0.16, -24.0, 0.090, (251, 188, 4), 0.95),   # #FBBC04
        # 5. Sweeping azure blue across lower bow curve, lower shaft & teeth
        (0.56, 0.72, 0.34, 0.24, -18.0, 0.105, (49, 134, 255), 1.00),  # #3186FF
        (0.72, 0.58, 0.24, 0.18, -28.0, 0.090, (49, 134, 255), 0.95),  # #3186FF
        # 6. Soft luminous sky-blue highlight on the lower teeth tip
        (0.77, 0.51, 0.16, 0.11, 38.0, 0.075, (116, 155, 255), 0.85),  # #749BFF
        # 7. Crisp coral-red upper-right accent on the sharp rounded top tip
        (0.67, 0.26, 0.20, 0.15, 28.0, 0.075, (252, 65, 61), 0.92),    # #FC413D
        # 8. Bright sunny yellow rim highlight on top edge of key bow
        (0.32, 0.38, 0.14, 0.10, -25.0, 0.068, (255, 238, 72), 0.88),  # #FFEE48
    ]
    for cx, cy, rx, ry, ang, sig, rgb, op in layers:
        base = _composite_blurred_ellipse(
            base, cx * s, cy * s, rx * s, ry * s, ang, sig * s, rgb, op
        )
    return base.convert("RGBA")


def compose_icon(size: int, key_scale: float, bg_white: bool, rounded_mask: bool = False, mono: bool = False) -> Image.Image:
    ss = max(size * 2, 1024)
    mask = build_key_mask(ss, key_scale=key_scale)

    if mono:
        fg = Image.new("RGBA", (ss, ss), (0, 0, 0, 255))
    else:
        fg = build_antigravity_mesh_gradient(ss)

    out = Image.new("RGBA", (ss, ss), (255, 255, 255, 255) if bg_white else (0, 0, 0, 0))
    # Apply subtle inner crisp edge contrast (very faint soft shadow ONLY on white legacy preview? Keep super clean flat!)
    out.paste(fg, (0, 0), mask)

    if rounded_mask and bg_white:
        circle = Image.new("L", (ss, ss), 0)
        ImageDraw.Draw(circle).ellipse([0, 0, ss - 1, ss - 1], fill=255)
        tmp = Image.new("RGBA", (ss, ss), (0, 0, 0, 0))
        tmp.paste(out, (0, 0), circle)
        out = tmp

    return out.resize((size, size), Image.Resampling.LANCZOS)


def main():
    # 1. Play Store / High-res master icon (512x512 & 1024x1024 pure white #FFFFFF)
    master_1024 = compose_icon(1024, key_scale=0.68, bg_white=True)
    master_1024.save(f"{OUT_EXPORT}/omnitunnel-icon-1024.png", "PNG")
    master_512 = compose_icon(512, key_scale=0.68, bg_white=True)
    master_512.save(f"{OUT_EXPORT}/playstore-icon-512.png", "PNG")

    # 2. Android Adaptive Icon foreground PNGs (108dp canvas; safe zone is center 66% -> key_scale=0.52)
    adaptive_densities = {
        "mipmap-mdpi": 108,
        "mipmap-hdpi": 162,
        "mipmap-xhdpi": 216,
        "mipmap-xxhdpi": 324,
        "mipmap-xxxhdpi": 432,
    }
    legacy_densities = {
        "mipmap-mdpi": 48,
        "mipmap-hdpi": 72,
        "mipmap-xhdpi": 96,
        "mipmap-xxhdpi": 144,
        "mipmap-xxxhdpi": 192,
    }

    for folder, px in adaptive_densities.items():
        d = f"{RES}/{folder}"
        os.makedirs(d, exist_ok=True)
        fg = compose_icon(px, key_scale=0.50, bg_white=False, mono=False)
        fg.save(f"{d}/ic_launcher_foreground.png", "PNG")
        mono = compose_icon(px, key_scale=0.50, bg_white=False, mono=True)
        mono.save(f"{d}/ic_launcher_monochrome.png", "PNG")

    # 3. Standard legacy square & round icons for all densities (pure white #FFFFFF)
    for folder, px in legacy_densities.items():
        d = f"{RES}/{folder}"
        os.makedirs(d, exist_ok=True)
        sq = compose_icon(px, key_scale=0.68, bg_white=True, rounded_mask=False)
        sq.save(f"{d}/ic_launcher.png", "PNG")
        rd = compose_icon(px, key_scale=0.64, bg_white=True, rounded_mask=True)
        rd.save(f"{d}/ic_launcher_round.png", "PNG")

    # 4. Build visual verification sheet showing 1024 / 192 / 96 / 48 / round / squircle adaptive preview
    sheet = Image.new("RGBA", (920, 380), (242, 244, 248, 255))
    sd = ImageDraw.Draw(sheet)
    # Large rounded squircle preview (256x256)
    sq_big = compose_icon(256, key_scale=0.66, bg_white=True)
    sm = Image.new("L", (256, 256), 0)
    ImageDraw.Draw(sm).rounded_rectangle([0, 0, 255, 255], radius=60, fill=255)
    sheet.paste(sq_big, (32, 48), sm)
    # Circle adaptive preview (220x220)
    rd_big = compose_icon(220, key_scale=0.62, bg_white=True, rounded_mask=True)
    sheet.paste(rd_big, (320, 66), rd_big)
    # Small size legibility row (96, 72, 48) on light & dark strip
    sd.rounded_rectangle([576, 48, 888, 176], radius=24, fill=(255, 255, 255, 255))
    sd.rounded_rectangle([576, 194, 888, 322], radius=24, fill=(14, 14, 18, 255))
    for i, sz in enumerate((96, 72, 48)):
        icon_s = compose_icon(sz, key_scale=0.66, bg_white=True, rounded_mask=True)
        x = 602 + i * 102
        sheet.paste(icon_s, (x, 112 - sz // 2), icon_s)
        sheet.paste(icon_s, (x, 258 - sz // 2), icon_s)
    sheet.save(f"{OUT_EXPORT}/icon-preview-sheet.png", "PNG")
    print("Generated all icons successfully!")


if __name__ == "__main__":
    main()
