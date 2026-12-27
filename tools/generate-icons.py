#!/usr/bin/env python3
"""Generates the SafeSave ribbon PNG icons (16px and 32px) with Pillow.

Run:  python3 tools/generate-icons.py
Icons are drawn at 4x and downscaled so the 16px versions stay legible.
Colours come from the UI/UX design system (primary #1D5FD1).
"""
import math
import os

from PIL import Image, ImageDraw

ROOT = os.path.join(os.path.dirname(__file__), "..", "src", "SafeSave", "Resources", "Icons")
PRIMARY = (29, 95, 209, 255)
PRIMARY_DARK = (20, 70, 160, 255)
WHITE = (255, 255, 255, 255)
INK = (27, 31, 36, 255)
SS = 4  # supersampling factor


def canvas(size):
    return Image.new("RGBA", (size * SS, size * SS), (0, 0, 0, 0))


def save(img, name, size):
    out = img.resize((size, size), Image.LANCZOS)
    path = os.path.join(ROOT, "%s%d.png" % (name, size))
    out.save(path)
    print("wrote", path)


def shield(draw, s, fill=PRIMARY, check=True, outline_width=0):
    # Shield outline points in unit space, scaled to canvas.
    pts = [(0.50, 0.06), (0.82, 0.16), (0.82, 0.48), (0.50, 0.94), (0.18, 0.48), (0.18, 0.16)]
    poly = [(x * s, y * s) for x, y in pts]
    draw.polygon(poly, fill=fill)
    if check:
        w = max(2, int(s * 0.09))
        draw.line([(0.36 * s, 0.47 * s), (0.47 * s, 0.60 * s), (0.66 * s, 0.34 * s)],
                  fill=WHITE, width=w, joint="curve")


def icon_shield(size):
    img = canvas(size)
    d = ImageDraw.Draw(img)
    s = size * SS
    shield(d, s)
    return img


def icon_save(size):
    img = canvas(size)
    d = ImageDraw.Draw(img)
    s = size * SS
    m = 0.12 * s
    d.rounded_rectangle([m, m, s - m, s - m], radius=0.10 * s, fill=PRIMARY)
    # shutter
    d.rectangle([0.30 * s, 0.20 * s, 0.70 * s, 0.46 * s], fill=WHITE)
    d.rectangle([0.38 * s, 0.24 * s, 0.62 * s, 0.38 * s], fill=PRIMARY_DARK)
    # label
    d.rectangle([0.30 * s, 0.58 * s, 0.70 * s, 0.86 * s], fill=WHITE)
    return img


def icon_restore(size):
    img = canvas(size)
    d = ImageDraw.Draw(img)
    s = size * SS
    w = max(2, int(s * 0.10))
    box = [0.18 * s, 0.18 * s, 0.82 * s, 0.82 * s]
    d.arc(box, start=40, end=320, fill=PRIMARY, width=w)
    # arrow head at the arc end (top right area)
    ax, ay = 0.82 * s, 0.34 * s
    d.polygon([(ax, ay - 0.16 * s), (ax - 0.20 * s, ay + 0.02 * s), (ax + 0.04 * s, ay + 0.10 * s)],
              fill=PRIMARY)
    # clock hands
    cx, cy = 0.50 * s, 0.50 * s
    d.line([(cx, cy), (cx, cy - 0.18 * s)], fill=INK, width=max(2, int(s * 0.07)))
    d.line([(cx, cy), (cx + 0.13 * s, cy + 0.05 * s)], fill=INK, width=max(2, int(s * 0.07)))
    d.ellipse([cx - 0.05 * s, cy - 0.05 * s, cx + 0.05 * s, cy + 0.05 * s], fill=INK)
    return img


def icon_cleanup(size):
    img = canvas(size)
    d = ImageDraw.Draw(img)
    s = size * SS
    grey = (85, 96, 110, 255)
    # lid
    d.rectangle([0.22 * s, 0.20 * s, 0.78 * s, 0.30 * s], fill=PRIMARY)
    d.rectangle([0.42 * s, 0.12 * s, 0.58 * s, 0.20 * s], fill=PRIMARY)
    # bin body (trapezoid)
    d.polygon([(0.28 * s, 0.34 * s), (0.72 * s, 0.34 * s),
               (0.66 * s, 0.88 * s), (0.34 * s, 0.88 * s)], fill=grey)
    # slots
    for fx in (0.42, 0.50, 0.58):
        d.line([(fx * s, 0.44 * s), (fx * s, 0.78 * s)], fill=WHITE, width=max(2, int(s * 0.05)))
    return img


def icon_settings(size):
    img = canvas(size)
    s = size * SS
    # teeth as a separate layer rotated in 45-degree steps
    teeth = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    td = ImageDraw.Draw(teeth)
    cx = cy = s / 2.0
    tw = 0.16 * s
    for i in range(8):
        ang = math.radians(i * 45)
        x1 = cx + math.cos(ang) * 0.30 * s
        y1 = cy + math.sin(ang) * 0.30 * s
        x2 = cx + math.cos(ang) * 0.44 * s
        y2 = cy + math.sin(ang) * 0.44 * s
        td.line([(x1, y1), (x2, y2)], fill=PRIMARY, width=int(tw))
    img.alpha_composite(teeth)
    d = ImageDraw.Draw(img)
    r = 0.30 * s
    d.ellipse([cx - r, cy - r, cx + r, cy + r], fill=PRIMARY)
    hr = 0.13 * s
    d.ellipse([cx - hr, cy - hr, cx + hr, cy + hr], fill=WHITE)
    return img


ICONS = {
    "toggle": icon_shield,
    "save": icon_save,
    "restore": icon_restore,
    "cleanup": icon_cleanup,
    "settings": icon_settings,
    "status": icon_shield,
}


def main():
    os.makedirs(ROOT, exist_ok=True)
    for name, fn in ICONS.items():
        master = fn(32)
        save(master, name, 32)
        save(master, name, 16)


if __name__ == "__main__":
    main()
