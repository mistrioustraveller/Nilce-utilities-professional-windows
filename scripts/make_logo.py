"""Generates the original NILCE lotus logo (PNG + multi-size ICO). Run: python3 scripts/make_logo.py"""
import math
from PIL import Image, ImageDraw

S = 1024
NAVY, COBALT, LOTUS, VIOLET = (24, 40, 62), (49, 92, 231), (146, 168, 255), (118, 84, 206)

def petal(d, cx, cy, length, width, angle_deg, fill):
    pts = []
    for i in range(41):
        t = i / 40
        r = length * math.sin(math.pi * t) ** 0.9
        x = width * math.sin(math.pi * t) * (1 - t) ** 0.1
        pts.append((x, t * length))
    outline = [(x, y) for x, y in pts] + [(-x, y) for x, y in reversed(pts)]
    a = math.radians(angle_deg)
    out = []
    for x, y in outline:
        # petal points up from base: y grows toward tip
        px, py = x, -y
        out.append((cx + px * math.cos(a) - py * math.sin(a), cy + px * math.sin(a) + py * math.cos(a)))
    d.polygon(out, fill=fill)

def logo(size=S):
    img = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    d.rounded_rectangle((32, 32, S - 32, S - 32), radius=230, fill=NAVY)
    cx, cy = S / 2, S * 0.74
    for ang, col, ln, w in [(-62, VIOLET, 400, 105), (62, VIOLET, 400, 105), (-32, COBALT, 480, 120), (32, COBALT, 480, 120), (0, LOTUS, 540, 130)]:
        petal(d, cx, cy, ln, w, ang, col)
    d.ellipse((cx - 70, cy + 30, cx + 70, cy + 100), fill=LOTUS)
    return img.resize((size, size), Image.LANCZOS) if size != S else img

if __name__ == "__main__":
    import os
    out = "src/Nilce.App/Assets"
    os.makedirs(out, exist_ok=True)
    big = logo()
    big.resize((512, 512), Image.LANCZOS).save(f"{out}/nilce-logo.png")
    big.save(f"{out}/nilce.ico", sizes=[(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)])
    print("ok")
