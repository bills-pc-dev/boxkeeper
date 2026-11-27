"""Draws the vault's app icon (PNG + macOS .icns) with Pillow."""
import sys
from PIL import Image, ImageDraw

def icon(size):
    s = size * 4                      # draw big, scale down for smooth edges
    im = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    d = ImageDraw.Draw(im)
    m = s // 10
    d.rounded_rectangle([m, m, s - m, s - m], radius=s // 5, fill="#1A2042", outline="#2A3366", width=s // 64)
    c, r = s // 2, s * 0.30
    d.pieslice([c - r, c - r, c + r, c + r], 180, 360, fill="#F25F5C")       # top half red
    d.pieslice([c - r, c - r, c + r, c + r], 0, 180, fill="#E8ECF8")         # bottom half white
    band = s // 28
    d.rectangle([c - r, c - band, c + r, c + band], fill="#11152A")
    d.ellipse([c - r * 0.36, c - r * 0.36, c + r * 0.36, c + r * 0.36], fill="#11152A")
    d.ellipse([c - r * 0.22, c - r * 0.22, c + r * 0.22, c + r * 0.22], fill="#E8ECF8")
    # vault door bolts
    for dx, dy in ((-1, -1), (1, -1), (-1, 1), (1, 1)):
        x, y = c + dx * s * 0.31, c + dy * s * 0.31
        d.ellipse([x - s * 0.025, y - s * 0.025, x + s * 0.025, y + s * 0.025], fill="#7B6CF6")
    return im.resize((size, size), Image.LANCZOS)

out = sys.argv[1]
big = icon(1024)
big.save(out + ".png")
big.save(out + ".icns", sizes=[(16, 16), (32, 32), (64, 64), (128, 128), (256, 256), (512, 512), (1024, 1024)])
