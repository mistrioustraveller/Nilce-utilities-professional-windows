"""Generates original NILCE logo options (AI / circuit / neural-network style) and applies one.
Run: python3 scripts/make_logo.py [A|B|C]   (default A). Options are always written to docs/brand/."""
import math, os, sys
from PIL import Image, ImageDraw, ImageFilter

S = 2048  # draw large, downsample for anti-aliasing
BLACK, TILE = (10, 10, 10), (14, 14, 14)
GREEN, LIGHT, DIM = (102, 209, 0), (155, 230, 74), (52, 120, 0)

def canvas():
    img = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    d.rounded_rectangle((60, 60, S - 60, S - 60), radius=120, fill=TILE, outline=(44, 44, 44), width=10)  # sharp, angular tile
    return img

def glow(layer, radius=26, strength=1.0):
    g = layer.filter(ImageFilter.GaussianBlur(radius))
    a = g.split()[3].point(lambda v: int(min(255, v * strength)))
    g.putalpha(a)
    return g

def node(d, x, y, r=34, col=LIGHT):
    d.ellipse((x - r, y - r, x + r, y + r), fill=BLACK, outline=col, width=14)
    d.ellipse((x - r * .38, y - r * .38, x + r * .38, y + r * .38), fill=col)

def line(d, pts, w=20, col=GREEN):
    d.line(pts, fill=col, width=w, joint="curve")

def petal_outline(cx, cy, length, width, ang):
    pts = []
    for i in range(0, 41):
        t = i / 40
        pts.append((width * math.sin(math.pi * t) ** 1.0 * (1 - 0.25 * t), -t * length))
    pts += [(-x, y) for x, y in reversed(pts)]
    a = math.radians(ang)
    return [(cx + x * math.cos(a) - y * math.sin(a), cy + x * math.sin(a) + y * math.cos(a)) for x, y in pts]

def option_a():  # Circuit lotus: line-art petals, traces and nodes
    base = Image.new("RGBA", (S, S), (0, 0, 0, 0)); d = ImageDraw.Draw(base)
    cx, cy = S / 2, S * 0.76
    specs = [(-64, 560, 150, DIM), (64, 560, 150, DIM), (-34, 760, 175, GREEN), (34, 760, 175, GREEN), (0, 900, 195, LIGHT)]
    tips = []
    for ang, ln, w, col in specs:
        pts = petal_outline(cx, cy, ln, w, ang)
        d.line(pts + [pts[0]], fill=col, width=22, joint="curve")
        a = math.radians(ang)
        tip = (cx + ln * math.sin(a), cy - ln * math.cos(a))
        mid = (cx + ln * 0.5 * math.sin(a), cy - ln * 0.5 * math.cos(a))
        line(d, [(cx, cy), mid, tip], 14, col)
        tips.append((tip, col))
    # circuit branches off the centre vein
    for dy, dx in [(-300, 190), (-480, -210), (-620, 150)]:
        y = cy + dy
        line(d, [(cx, y), (cx + dx * .5, y), (cx + dx, y - 70)], 12, DIM)
        node(d, cx + dx, y - 70, 24, LIGHT)
    for (tx, ty), col in tips: node(d, tx, ty, 38, LIGHT)
    node(d, cx, cy, 46, GREEN)
    return base

def option_b():  # Neural N inside a hexagon
    base = Image.new("RGBA", (S, S), (0, 0, 0, 0)); d = ImageDraw.Draw(base)
    cx, cy, R = S / 2, S / 2, 780
    hexp = [(cx + R * math.cos(math.radians(60 * i - 90)), cy + R * math.sin(math.radians(60 * i - 90))) for i in range(6)]
    d.line(hexp + [hexp[0]], fill=DIM, width=20)
    L, Rr, T, B = cx - 330, cx + 330, cy - 390, cy + 390
    line(d, [(L, B), (L, T), (Rr, B), (Rr, T)], 70, GREEN)
    line(d, [(L, B), (L, T), (Rr, B), (Rr, T)], 14, LIGHT)
    for p in [(L, B), (L, T), (Rr, B), (Rr, T)]: node(d, p[0], p[1], 52, LIGHT)
    # circuit traces leaving the hexagon corners
    for (x, y), ex in zip(hexp, [0, 1, 1, 0, -1, -1]):
        node(d, x, y, 26, GREEN)
    line(d, [hexp[1], (hexp[1][0] + 140, hexp[1][1])], 12, DIM); node(d, hexp[1][0] + 140, hexp[1][1], 20, LIGHT)
    line(d, [hexp[4], (hexp[4][0] - 140, hexp[4][1])], 12, DIM); node(d, hexp[4][0] - 140, hexp[4][1], 20, LIGHT)
    return base

def option_c():  # AI core: chip ring with N and radiating traces
    base = Image.new("RGBA", (S, S), (0, 0, 0, 0)); d = ImageDraw.Draw(base)
    cx, cy = S / 2, S / 2
    d.rectangle((cx - 420, cy - 420, cx + 420, cy + 420), outline=GREEN, width=26)
    d.rectangle((cx - 330, cy - 330, cx + 330, cy + 330), outline=DIM, width=10)
    for i in range(-3, 4):  # chip pins on each side
        o = i * 120
        for sx, sy, ex, ey in [(cx + o, cy - 420, cx + o, cy - 560), (cx + o, cy + 420, cx + o, cy + 560), (cx - 420, cy + o, cx - 560, cy + o), (cx + 420, cy + o, cx + 560, cy + o)]:
            line(d, [(sx, sy), (ex, ey)], 14, DIM); d.ellipse((ex - 16, ey - 16, ex + 16, ey + 16), fill=LIGHT)
    L, Rr, T, B = cx - 190, cx + 190, cy - 230, cy + 230
    line(d, [(L, B), (L, T), (Rr, B), (Rr, T)], 56, GREEN)
    for p in [(L, T), (Rr, B)]: node(d, p[0], p[1], 40, LIGHT)
    return base

def compose(draw_layer):
    img = canvas()
    layer = draw_layer()
    img.alpha_composite(glow(layer, 30, 1.2))
    img.alpha_composite(layer)
    return img

OPTIONS = {"A": option_a, "B": option_b, "C": option_c}

if __name__ == "__main__":
    choice = (sys.argv[1] if len(sys.argv) > 1 else "A").upper()
    os.makedirs("docs/brand", exist_ok=True)
    for k, fn in OPTIONS.items():
        compose(fn).resize((512, 512), Image.LANCZOS).save(f"docs/brand/logo-option-{k}.png")
    big = compose(OPTIONS[choice])
    out = "src/Nilce.App/Assets"
    big.resize((512, 512), Image.LANCZOS).save(f"{out}/nilce-logo.png")
    big.resize((256, 256), Image.LANCZOS).save(f"{out}/nilce.ico", sizes=[(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)])
    big.resize((256, 256), Image.LANCZOS).save("installer/nilce.ico", sizes=[(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)])
    print("applied option", choice)
