# Make the Less Retarded Powershell taskbar icon.
#
# Design (drawn in code, the living spec — the .ico is built from
# this, never hand-edited): an intense fuchsia tile with a bright
# yellow ">_" prompt mark, ghostly white hairline outline (the house
# look, recoloured). Penny Dec 13 2026: black -> fuchsia, foreground
# -> bright yellow, so it screams on the taskbar. Bold shapes only,
# so at 16 px it still reads as a yellow prompt mark on fuchsia,
# recognizably a terminal.
#
# The .ico is NOT committed (the GitHub push path rejects binary
# content). This script writes it next to itself
# (LessRetardedPowershell.ico, gitignored) AND the base64 text the
# repo does carry (LessRetardedPowershell.ico.b64, wrapped at 76
# columns). The build decodes the .b64 back to the .ico before
# publishing.
#
# Usage: python3 src/LessRetardedPowershell/assets/make-icon.py
# Requires: Pillow (pip install pillow).
# ASCII only.
import base64
import os
from PIL import Image, ImageDraw

HERE = os.path.dirname(os.path.abspath(__file__))
ICO_PATH = os.path.join(HERE, "LessRetardedPowershell.ico")
B64_PATH = os.path.join(HERE, "LessRetardedPowershell.ico.b64")
PREVIEW_PATH = "/tmp/lrp-icon-preview-256.png"
PREVIEW_SMALL_PATH = "/tmp/lrp-icon-preview-48.png"

SIZES = [16, 24, 32, 48, 64, 128, 256]

TILE_FILL = (255, 0, 255, 255)         # intense fuchsia (Penny, Dec 13 2026)
TILE_OUTLINE = (255, 255, 255, 150)    # ghostly white hairline
MARK = (255, 255, 0, 255)             # bright yellow prompt mark (Penny, Dec 13 2026)


def sc(v, size):
    """Scale a 256-space coordinate down to `size` px, min 1."""
    return max(1, int(round(v * size / 256.0)))


def draw_mark(size):
    """Draw the mark at `size` px on a transparent canvas."""
    img = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    u = size / 256.0

    # Tile: rounded rect, near-black wash, ghost hairline outline.
    d.rounded_rectangle(
        [sc(8, size), sc(8, size), sc(248, size), sc(248, size)],
        radius=sc(40, size),
        fill=TILE_FILL,
        outline=TILE_OUTLINE,
        width=max(1, int(round(3 * u))),
    )

    # Chevron ">" — two thick strokes meeting at the vertex, with
    # round caps (a filled circle at each stroke end) so the mark
    # stays smooth at every size.
    w = max(2, int(round(30 * u)))
    r = w // 2
    vx, vy = sc(130, size), sc(128, size)
    x0, y0 = sc(66, size), sc(72, size)
    x1, y1 = sc(66, size), sc(184, size)
    d.line([(x0, y0), (vx, vy), (x1, y1)], fill=MARK, width=w,
           joint="curve")
    for cx, cy in ((x0, y0), (vx, vy), (x1, y1)):
        d.ellipse([cx - r, cy - r, cx + r, cy + r], fill=MARK)

    # Underscore "_" — a rounded bar at the prompt baseline, right
    # of the chevron.
    d.rounded_rectangle(
        [sc(146, size), sc(157, size), sc(190, size), sc(187, size)],
        radius=max(1, int(round(15 * u))),
        fill=MARK,
    )
    return img


def main():
    images = {size: draw_mark(size) for size in SIZES}
    big = images[256]
    big.save(ICO_PATH, format="ICO", sizes=[(s, s) for s in SIZES])
    with open(ICO_PATH, "rb") as f:
        raw = f.read()
    b64 = base64.b64encode(raw).decode("ascii")
    wrapped = "\n".join(b64[i:i + 76] for i in range(0, len(b64), 76))
    with open(B64_PATH, "w", encoding="ascii", newline="\n") as f:
        f.write(wrapped + "\n")
    big.save(PREVIEW_PATH, format="PNG")
    images[48].save(PREVIEW_SMALL_PATH, format="PNG")
    print("wrote %s (%d bytes)" % (ICO_PATH, len(raw)))
    print("wrote %s (%d chars)" % (B64_PATH, len(b64)))
    print("preview %s and %s" % (PREVIEW_PATH, PREVIEW_SMALL_PATH))


if __name__ == "__main__":
    main()
