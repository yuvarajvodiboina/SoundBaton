"""Draws the Mac disk image background: installer/mac/dmg-background.tiff (1x and 2x in one file).

    python3 design/make-dmg-background.py      # needs Pillow, on a Mac (uses tiffutil)

The window is 640x400 points; installer/mac/dmg-settings.py puts SoundBaton.app at (170, 210) and
the Applications shortcut at (470, 210). Colours follow soundbaton.com (paper and ink).
"""
import subprocess
from pathlib import Path
from PIL import Image, ImageDraw, ImageFont

W, H = 640, 400
APP_X, APPS_X, ICON_Y = 170, 470, 210
PAPER_TOP, PAPER_BOTTOM = (246, 245, 241), (234, 232, 226)
INK = (4, 5, 6)
OUT = Path(__file__).resolve().parent.parent / "installer" / "mac"


def font(size, bold=False):
    for path, index in (("/System/Library/Fonts/SFNS.ttf", 0), ("/System/Library/Fonts/HelveticaNeue.ttc", 1 if bold else 0)):
        try:
            f = ImageFont.truetype(path, size, index=index)
            if path.endswith("SFNS.ttf"):
                try:
                    f.set_variation_by_name("Semibold" if bold else "Regular")
                except Exception:
                    pass
            return f
        except OSError:
            continue
    return ImageFont.load_default()


def draw(scale):
    img = Image.new("RGB", (W * scale, H * scale))
    px = img.load()
    for y in range(H * scale):          # soft top-to-bottom wash
        t = y / (H * scale - 1)
        c = tuple(round(a + (b - a) * t) for a, b in zip(PAPER_TOP, PAPER_BOTTOM))
        for x in range(W * scale):
            px[x, y] = c
    d = ImageDraw.Draw(img)
    s = scale

    title = "Drag SoundBaton into Applications"
    f = font(19 * s, bold=True)
    tw = d.textlength(title, font=f)
    d.text(((W * s - tw) / 2, 52 * s), title, font=f, fill=INK)
    sub = "Then open it from Applications. It lives in the menu bar."
    f2 = font(13 * s)
    sw = d.textlength(sub, font=f2)
    d.text(((W * s - sw) / 2, 84 * s), sub, font=f2, fill=(98, 97, 92))

    # Arrow between the two icons (icons are 128 pt wide, centred on APP_X and APPS_X).
    x0, x1, y = (APP_X + 84) * s, (APPS_X - 84) * s, ICON_Y * s
    arrow = (120, 118, 112)
    w = 3 * s
    d.line([(x0, y), (x1 - 2 * s, y)], fill=arrow, width=w)
    d.line([(x1 - 13 * s, y - 11 * s), (x1, y), (x1 - 13 * s, y + 11 * s)], fill=arrow, width=w, joint="curve")
    for cx, cy in ((x0, y), (x1 - 13 * s, y - 11 * s), (x1 - 13 * s, y + 11 * s)):   # round line ends
        d.ellipse([cx - w / 2, cy - w / 2, cx + w / 2, cy + w / 2], fill=arrow)

    foot = "soundbaton.com"
    f3 = font(12 * s)
    fw = d.textlength(foot, font=f3)
    d.text(((W * s - fw) / 2, (H - 34) * s), foot, font=f3, fill=(140, 138, 132))
    return img


OUT.mkdir(parents=True, exist_ok=True)
one, two = OUT / "dmg-background.png", OUT / "dmg-background@2x.png"
draw(1).save(one, optimize=True)
draw(2).save(two, optimize=True)
subprocess.run(["tiffutil", "-cathidpicheck", str(one), str(two), "-out", str(OUT / "dmg-background.tiff")],
               check=True, capture_output=True)
one.unlink(); two.unlink()
print("wrote", OUT / "dmg-background.tiff")
