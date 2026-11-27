"""Draws Boxkeeper's logo with Pillow: the app icon (PNG + macOS .icns) and, with --art, the Ports-menu artwork.

The mark: a round vault door whose window is a 3x3 grid of storage-box slots, one of them lit.
    python3 tools/make_icon.py OUT              -> OUT.png, OUT.icns
    python3 tools/make_icon.py --art FONT OUTDIR -> OUTDIR/boxkeeper-logo.png, boxkeeper-marquee.png, boxkeeper-art.png
"""
import math
import os
import sys
from PIL import Image, ImageDraw, ImageFont

NAVY, NAVY2, LINE = "#141938", "#1F2652", "#2E3875"
RED, RED_DARK, CREAM, GOLD = "#EF5350", "#B83A37", "#EEF0FA", "#F2C14E"


def mark(size, tile=True):
    s = size * 4                                   # draw big, scale down for smooth edges
    im = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    d = ImageDraw.Draw(im)
    if tile:
        m = s // 12
        d.rounded_rectangle([m, m, s - m, s - m], radius=s // 5, fill=NAVY, outline=LINE, width=s // 70)
    c = s / 2
    R = s * (0.34 if tile else 0.43)
    # door ring with bolts
    d.ellipse([c - R, c - R, c + R, c + R], fill=RED, outline=RED_DARK, width=int(s * 0.012))
    for k in range(8):
        a = math.pi / 8 + k * math.pi / 4
        bx, by, br = c + math.cos(a) * R * 0.86, c + math.sin(a) * R * 0.86, R * 0.055
        d.ellipse([bx - br, by - br, bx + br, by + br], fill=CREAM)
    # window: 3x3 box slots
    r2 = R * 0.70
    d.ellipse([c - r2, c - r2, c + r2, c + r2], fill=NAVY2, outline=RED_DARK, width=int(s * 0.01))
    cell, gap = r2 * 0.40, r2 * 0.08
    start = c - (3 * cell + 2 * gap) / 2
    for i in range(3):
        for j in range(3):
            x, y = start + j * (cell + gap), start + i * (cell + gap)
            lit = (i, j) == (1, 1)
            d.rounded_rectangle([x, y, x + cell, y + cell], radius=cell * 0.22,
                                fill=GOLD if lit else CREAM if (i + j) % 2 == 0 else "#C9CEE6")
    # handle: a bar from the ring to the right
    hw = R * 0.10
    d.rounded_rectangle([c + R * 0.80, c - hw, c + R * 1.13, c + hw], radius=hw, fill=CREAM, outline=RED_DARK, width=int(s * 0.006))
    return im.resize((size, size), Image.LANCZOS)


def art(font, out):
    os.makedirs(out, exist_ok=True)
    mark(512).save(os.path.join(out, "boxkeeper-logo.png"))
    big = ImageFont.truetype(font, 92)
    # marquee: mark + wordmark on transparent
    mq = Image.new("RGBA", (760, 200), (0, 0, 0, 0))
    mq.alpha_composite(mark(180, tile=False), (10, 10))
    d = ImageDraw.Draw(mq)
    d.text((215, 46), "Boxkeeper", font=big, fill=CREAM)
    mq.save(os.path.join(out, "boxkeeper-marquee.png"))
    # 4:3 artwork for the Ports list
    a = Image.new("RGBA", (640, 480), NAVY)
    d = ImageDraw.Draw(a)
    for k in range(0, 640, 40):
        d.line([(k, 0), (k, 480)], fill="#171C40", width=2)
    for k in range(0, 480, 40):
        d.line([(0, k), (640, k)], fill="#171C40", width=2)
    a.alpha_composite(mark(250, tile=False), (195, 50))
    f = ImageFont.truetype(font, 64)
    w = d.textlength("Boxkeeper", font=f)
    d.text(((640 - w) / 2, 320), "Boxkeeper", font=f, fill=CREAM)
    sub = ImageFont.truetype(font.replace("Bold", "Regular"), 22)
    t = "your Pokémon, every game, one box"
    w = d.textlength(t, font=sub)
    d.text(((640 - w) / 2, 405), t, font=sub, fill="#9AA3C7")
    a.convert("RGB").save(os.path.join(out, "boxkeeper-art.png"))


if __name__ == "__main__":
    if sys.argv[1] == "--art":
        art(sys.argv[2], sys.argv[3])
    else:
        out = sys.argv[1]
        big = mark(1024)
        big.save(out + ".png")
        big.save(out + ".icns", sizes=[(16, 16), (32, 32), (64, 64), (128, 128), (256, 256), (512, 512), (1024, 1024)])
