"""Original hero artwork (neural / circuit motif, green on black) for the app intro and the installer wizard.
Run: python3 scripts/make_hero.py   (needs Pillow; writes src/Nilce.App/Assets/hero.jpg and installer/art/wizard-large.bmp)"""
import math, os, random, sys
sys.path.insert(0, os.path.dirname(__file__))
from PIL import Image, ImageDraw, ImageFilter, ImageFont
import make_logo

GREEN, LIGHT, DIM = (102, 209, 0), (155, 230, 74), (40, 96, 0)
FONT_B = "/usr/share/fonts/truetype/liberation/LiberationSans-Bold.ttf"

def background(w, h, glow_xy, glow_r):
    img = Image.new("RGB", (w, h), (5, 7, 5))
    px = img.load()
    gx, gy = glow_xy
    for y in range(h):
        for x in range(w):
            d = math.hypot(x - gx, y - gy) / glow_r
            k = max(0.0, 1 - d) ** 2
            px[x, y] = (int(5 + 20 * k), int(7 + 85 * k), int(5 + 6 * k))
    return img

def mesh(w, h, region, n, seed, link=210):
    """Neural-network mesh: nodes joined to nearby nodes. Returns (lines_layer, nodes_layer)."""
    rnd = random.Random(seed)
    x0, y0, x1, y1 = region
    pts = [(rnd.uniform(x0, x1), rnd.uniform(y0, y1), rnd.choice([3, 4, 5, 6, 9])) for _ in range(n)]
    lines = Image.new("RGBA", (w, h), (0, 0, 0, 0)); nodes = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    ld, nd = ImageDraw.Draw(lines), ImageDraw.Draw(nodes)
    for i, (ax, ay, _) in enumerate(pts):
        for bx, by, _ in pts[i + 1:]:
            dist = math.hypot(ax - bx, ay - by)
            if dist < link:
                a = int(150 * (1 - dist / link) ** 1.3)
                ld.line((ax, ay, bx, by), fill=GREEN + (a,), width=2)
    for x, y, r in pts:
        bright = r >= 9
        nd.ellipse((x - r, y - r, x + r, y + r), fill=(LIGHT if bright else GREEN) + (255,))
        if bright: nd.ellipse((x - r * 2, y - r * 2, x + r * 2, y + r * 2), outline=LIGHT + (140,), width=2)
    return lines, nodes

def glow(layer, radius, k=1.0):
    g = layer.filter(ImageFilter.GaussianBlur(radius))
    g.putalpha(g.split()[3].point(lambda v: int(min(255, v * k))))
    return g

def floor_grid(w, h, y0):
    layer = Image.new("RGBA", (w, h), (0, 0, 0, 0)); d = ImageDraw.Draw(layer)
    for i in range(-14, 15):
        d.line((w / 2 + i * 40, y0, w / 2 + i * 190, h), fill=GREEN + (55,), width=1)
    y, step = y0, 8
    while y < h:
        d.line((0, y, w, y), fill=GREEN + (int(70 * (y - y0) / (h - y0)) + 8,), width=1)
        y += step; step = step * 1.28
    return layer

def logo_mark(size):
    raw = make_logo.option_b()                       # transparent layer, 2048 px
    mark = raw.resize((size, size), Image.LANCZOS)
    return mark

def compose(layers, base):
    img = base.convert("RGBA")
    for l in layers: img.alpha_composite(l)
    return img.convert("RGB")

def hero(w=1920, h=1080):
    base = background(w, h, (int(w * 0.70), int(h * 0.48)), w * 0.55)
    lines, nodes = mesh(w, h, (int(w * 0.30), int(h * 0.05), int(w * 0.98), int(h * 0.95)), 95, 7)
    mark = Image.new("RGBA", (w, h), (0, 0, 0, 0)); m = logo_mark(900); mark.alpha_composite(m, (int(w * 0.70) - 450, int(h * 0.50) - 450))
    layers = [floor_grid(w, h, int(h * 0.74)), glow(lines, 6, 1.2), lines, glow(nodes, 14, 1.6), nodes, glow(mark, 36, 1.4), mark]
    img = compose(layers, base)
    # dark vignette on the left so text stays readable
    shade = Image.new("RGBA", (w, h), (0, 0, 0, 0)); sd = ImageDraw.Draw(shade)
    for x in range(int(w * 0.62)):
        a = int(235 * (1 - x / (w * 0.62)) ** 1.4)
        sd.line((x, 0, x, h), fill=(3, 4, 3, a))
    out = img.convert("RGBA"); out.alpha_composite(shade)
    return out.convert("RGB")

def wizard_large(w=328, h=628):
    s = 2
    W, H = w * s, h * s
    base = background(W, H, (int(W * 0.5), int(H * 0.30)), W * 0.9)
    lines, nodes = mesh(W, H, (0, int(H * 0.45), W, H), 38, 11, link=230)
    mark = Image.new("RGBA", (W, H), (0, 0, 0, 0)); m = logo_mark(520); mark.alpha_composite(m, (W // 2 - 260, int(H * 0.30) - 260))
    img = compose([glow(lines, 4, 1.2), lines, glow(nodes, 10, 1.6), nodes, glow(mark, 26, 1.4), mark], base).convert("RGBA")
    d = ImageDraw.Draw(img)
    tf = ImageFont.truetype(FONT_B, 76); sf = ImageFont.truetype(FONT_B, 30); bf = ImageFont.truetype(FONT_B, 34)
    def center(text, y, font, fill):
        tw = d.textlength(text, font=font); d.text(((W - tw) / 2, y), text, font=font, fill=fill)
    center("NILCE", int(H * 0.52), tf, (245, 245, 245))
    center("PROFESSIONAL", int(H * 0.52) + 92, sf, GREEN)
    center("RENEW.  PROTECT.  PERFORM.", int(H * 0.52) + 150, ImageFont.truetype(FONT_B, 26), (200, 200, 200))
    for i, t in enumerate(["DEEP SCAN", "OPTIMIZE PC", "AI ADVISOR"]):
        y = int(H * 0.52) + 260 + i * 62
        d.rectangle((60, y + 6, 74, y + 20), fill=GREEN)
        d.text((100, y - 4), t, font=bf, fill=(235, 235, 235))
    d.rectangle((0, H - 26, W, H), fill=GREEN)
    return img.convert("RGB").resize((w, h), Image.LANCZOS)

if __name__ == "__main__":
    os.makedirs("src/Nilce.App/Assets", exist_ok=True); os.makedirs("installer/art", exist_ok=True)
    hero().save("src/Nilce.App/Assets/hero.jpg", quality=90)
    wizard_large().save("installer/art/wizard-large.bmp")
    print("ok")
