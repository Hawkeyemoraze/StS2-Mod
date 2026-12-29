"""Draws the mod's rest-site option icons (256x169, like the game's option_*.png) into assets/images/rest_site/."""
import math, os, random, sys
from PIL import Image, ImageDraw, ImageFilter

S = 4                      # supersampling
W, H = 256 * S, 169 * S
INK = (28, 22, 30, 255)
OUT = sys.argv[1] if len(sys.argv) > 1 else os.path.join(os.path.dirname(__file__), "..", "..", "assets", "images", "rest_site")

def lerp(a, b, t): return tuple(int(a[i] + (b[i] - a[i]) * t) for i in range(len(a)))

def panel(c_in, c_out, border, seed):
    rnd = random.Random(seed)
    img = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    # radial gradient
    grad = Image.new("RGBA", (W, H))
    gp = grad.load()
    cx, cy = W / 2, H / 2
    md = math.hypot(cx, cy)
    for y in range(0, H, 2):
        for x in range(0, W, 2):
            c = lerp(c_in, c_out, min(1, math.hypot(x - cx, (y - cy) * 1.3) / md))
            gp[x, y] = c; gp[min(W-1,x+1), y] = c; gp[x, min(H-1,y+1)] = c; gp[min(W-1,x+1), min(H-1,y+1)] = c
    # rough edge mask
    pts = []
    m = 10 * S
    for i in range(48):
        t = i / 48
        if t < .25: x, y = m + (W - 2*m) * t * 4, m
        elif t < .5: x, y = W - m, m + (H - 2*m) * (t - .25) * 4
        elif t < .75: x, y = W - m - (W - 2*m) * (t - .5) * 4, H - m
        else: x, y = m, H - m - (H - 2*m) * (t - .75) * 4
        pts.append((x + rnd.uniform(-1.5, 1.5) * S, y + rnd.uniform(-1.5, 1.5) * S))
    mask = Image.new("L", (W, H), 0)
    ImageDraw.Draw(mask).polygon(pts, fill=255)
    img.paste(grad, (0, 0), mask)
    PANEL.update(mask=mask, pts=pts, border=border)
    return img, ImageDraw.Draw(img)

def rays(d, cx, cy, color, n, seed, r0=18, r1=150, w=7):
    rnd = random.Random(seed)
    for i in range(n):
        a = 2 * math.pi * i / n + rnd.uniform(-.12, .12)
        l = rnd.uniform(.6, 1.0) * r1
        p = [(cx + math.cos(a) * r0 * S, cy + math.sin(a) * r0 * S),
             (cx + math.cos(a + w / 100) * l * S, cy + math.sin(a + w / 100) * l * S),
             (cx + math.cos(a - w / 100) * l * S, cy + math.sin(a - w / 100) * l * S)]
        d.polygon(p, fill=color)

def rrect(d, box, r, fill, ow=5):
    x0, y0, x1, y1 = [v * S for v in box]
    d.rounded_rectangle((x0 - ow * S, y0 - ow * S, x1 + ow * S, y1 + ow * S), radius=(r + ow) * S, fill=INK)
    d.rounded_rectangle((x0, y0, x1, y1), radius=r * S, fill=fill)

def rotated(layer_fn, size, angle, center):
    lay = Image.new("RGBA", (size[0] * S, size[1] * S), (0, 0, 0, 0))
    layer_fn(ImageDraw.Draw(lay))
    lay = lay.rotate(angle, resample=Image.BICUBIC, expand=True)
    return lay, (int(center[0] * S - lay.width / 2), int(center[1] * S - lay.height / 2))

def die(face, pips, pip_color=INK):
    def f(d):
        d.rounded_rectangle((0, 0, 60 * S, 60 * S), radius=12 * S, fill=INK)
        d.rounded_rectangle((5 * S, 5 * S, 55 * S, 55 * S), radius=9 * S, fill=face)
        d.rounded_rectangle((5 * S, 42 * S, 55 * S, 55 * S), radius=9 * S, fill=lerp(face, (120, 100, 110, 255), .35))
        d.rectangle((5 * S, 42 * S, 55 * S, 47 * S), fill=lerp(face, (120, 100, 110, 255), .35))
        for (px, py) in pips:
            d.ellipse(((px - 5.5) * S, (py - 5.5) * S, (px + 5.5) * S, (py + 5.5) * S), fill=pip_color)
    return f

PANEL = {}

def finish(img, name):
    # Clip everything to the panel, then draw its rough rim on top (a dark edge with a lighter inner line, like the game's).
    clipped = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    clipped.paste(img, (0, 0), PANEL["mask"])
    img = clipped
    d = ImageDraw.Draw(img)
    pts = PANEL["pts"]
    d.line(pts + [pts[0]], fill=PANEL["border"], width=9 * S, joint="curve")
    d.line(pts + [pts[0]], fill=lerp(PANEL["border"], (255, 255, 255, 255), .25), width=3 * S, joint="curve")
    img = img.resize((256, 169), Image.LANCZOS)
    os.makedirs(OUT, exist_ok=True)
    img.save(os.path.join(OUT, name))
    print("wrote", os.path.join(OUT, name))

def gamble():
    img, d = panel((214, 70, 120, 255), (86, 30, 80, 255), (70, 24, 58, 255), 1)
    rays(d, 128 * S, 80 * S, (255, 196, 70, 200), 14, 2)
    # card
    def card(dd):
        dd.rounded_rectangle((0, 0, 84 * S, 116 * S), radius=10 * S, fill=INK)
        dd.rounded_rectangle((5 * S, 5 * S, 79 * S, 111 * S), radius=7 * S, fill=(232, 150, 52, 255))
        dd.rounded_rectangle((12 * S, 12 * S, 72 * S, 62 * S), radius=4 * S, fill=(255, 234, 186, 255))
        dd.polygon([(42 * S, 20 * S), (60 * S, 48 * S), (24 * S, 48 * S)], fill=(214, 70, 120, 255), outline=INK, width=3 * S)
        dd.rectangle((14 * S, 70 * S, 70 * S, 104 * S), fill=(255, 226, 170, 255))
        for i in range(3): dd.line((20 * S, (78 + i * 9) * S, 64 * S, (78 + i * 9) * S), fill=(150, 90, 60, 255), width=3 * S)
    lay, pos = rotated(card, (84, 116), 12, (104, 78)); img.alpha_composite(lay, pos)
    # plus sparkle
    d = ImageDraw.Draw(img)
    for (x, y, r) in [(62, 40, 13), (170, 30, 9)]:
        d.polygon([(x * S, (y - r) * S), ((x + r * .28) * S, (y - r * .28) * S), ((x + r) * S, y * S), ((x + r * .28) * S, (y + r * .28) * S),
                   (x * S, (y + r) * S), ((x - r * .28) * S, (y + r * .28) * S), ((x - r) * S, y * S), ((x - r * .28) * S, (y - r * .28) * S)],
                  fill=(255, 245, 200, 255), outline=INK, width=2 * S)
    lay, pos = rotated(die((250, 244, 232, 255), [(17, 17), (30, 30), (43, 43)]), (60, 60), -18, (160, 104)); img.alpha_composite(lay, pos)
    lay, pos = rotated(die((235, 60, 70, 255), [(17, 17), (43, 17), (17, 43), (43, 43), (30, 30)], (255, 245, 230, 255)), (60, 60), 14, (198, 74)); img.alpha_composite(lay, pos)
    finish(img, "option_gamble.png")

def slots():
    img, d = panel((50, 170, 150, 255), (18, 70, 76, 255), (16, 56, 58, 255), 3)
    rays(d, 120 * S, 84 * S, (255, 214, 90, 190), 16, 4)
    # lever
    d.line((196 * S, 90 * S, 214 * S, 90 * S), fill=INK, width=12 * S)
    d.line((212 * S, 92 * S, 212 * S, 38 * S), fill=INK, width=12 * S)
    d.line((212 * S, 90 * S, 212 * S, 40 * S), fill=(190, 190, 200, 255), width=5 * S)
    d.ellipse((199 * S, 22 * S, 225 * S, 48 * S), fill=INK)
    d.ellipse((203 * S, 26 * S, 221 * S, 44 * S), fill=(230, 50, 60, 255))
    d.ellipse((207 * S, 29 * S, 213 * S, 35 * S), fill=(255, 190, 190, 255))
    # body
    rrect(d, (52, 26, 192, 150), 16, (196, 48, 56, 255))
    d.rounded_rectangle((60 * S, 34 * S, 184 * S, 52 * S), radius=8 * S, fill=(255, 200, 70, 255), outline=INK, width=3 * S)
    for i, x in enumerate((90, 106, 122, 138, 154)):
        d.ellipse(((x - 3) * S, 40 * S, (x + 3) * S, 46 * S), fill=(255, 250, 220, 255) if i % 2 == 0 else (200, 80, 40, 255))
    d.rounded_rectangle((60 * S, 58 * S, 184 * S, 112 * S), radius=6 * S, fill=INK)
    for k, x0 in enumerate((64, 105, 146)):
        d.rounded_rectangle((x0 * S, 62 * S, (x0 + 34) * S, 108 * S), radius=4 * S, fill=(252, 244, 222, 255))
        cx, cy = (x0 + 17) * S, 85 * S
        if k == 1:   # gold coin
            d.ellipse((cx - 13 * S, cy - 13 * S, cx + 13 * S, cy + 13 * S), fill=INK)
            d.ellipse((cx - 10 * S, cy - 10 * S, cx + 10 * S, cy + 10 * S), fill=(255, 196, 40, 255))
            d.ellipse((cx - 5 * S, cy - 5 * S, cx + 5 * S, cy + 5 * S), outline=(190, 120, 20, 255), width=2 * S)
        else:        # red gem
            gem = [(cx, cy - 14 * S), (cx + 12 * S, cy - 3 * S), (cx, cy + 14 * S), (cx - 12 * S, cy - 3 * S)]
            d.polygon(gem, fill=(220, 40, 90, 255), outline=INK, width=3 * S)
            d.line((cx - 12 * S, cy - 3 * S, cx + 12 * S, cy - 3 * S), fill=INK, width=2 * S)
            d.polygon([(cx - 4 * S, cy - 10 * S), (cx + 2 * S, cy - 6 * S), (cx - 6 * S, cy - 5 * S)], fill=(255, 190, 210, 255))
    d.line((62 * S, 85 * S, 182 * S, 85 * S), fill=(255, 90, 60, 160), width=2 * S)
    d.rounded_rectangle((70 * S, 120 * S, 174 * S, 140 * S), radius=6 * S, fill=(120, 24, 34, 255), outline=INK, width=3 * S)
    d.rectangle((98 * S, 127 * S, 146 * S, 133 * S), fill=INK)
    # coins spilling
    for (x, y) in [(46, 140), (62, 148), (190, 146), (206, 138)]:
        d.ellipse(((x - 10) * S, (y - 7) * S, (x + 10) * S, (y + 7) * S), fill=INK)
        d.ellipse(((x - 7) * S, (y - 4.5) * S, (x + 7) * S, (y + 4.5) * S), fill=(255, 200, 50, 255))
    finish(img, "option_slots.png")

def forge():
    img, d = panel((70, 110, 210, 255), (28, 36, 92, 255), (24, 30, 74, 255), 5)
    rays(d, 128 * S, 62 * S, (140, 220, 255, 190), 16, 6, r0=24, r1=140)
    # anvil
    anvil = [(48, 98), (196, 98), (206, 90), (214, 92), (206, 112), (168, 116), (156, 132), (176, 144), (68, 144), (88, 132), (76, 116), (56, 112)]
    d.polygon([(x * S, y * S) for x, y in anvil], fill=(70, 74, 86, 255), outline=INK, width=6 * S)
    d.polygon([(54 * S, 100 * S), (198 * S, 100 * S), (194 * S, 106 * S), (58 * S, 106 * S)], fill=(130, 136, 150, 255))
    # relic: golden amulet with a gem
    cx, cy = 128 * S, 58 * S
    d.ellipse((cx - 30 * S, cy - 30 * S, cx + 30 * S, cy + 30 * S), fill=INK)
    d.ellipse((cx - 25 * S, cy - 25 * S, cx + 25 * S, cy + 25 * S), fill=(255, 196, 50, 255))
    d.ellipse((cx - 18 * S, cy - 18 * S, cx + 18 * S, cy + 18 * S), fill=(220, 140, 30, 255))
    gem = [(cx, cy - 15 * S), (cx + 13 * S, cy), (cx, cy + 15 * S), (cx - 13 * S, cy)]
    d.polygon(gem, fill=(80, 230, 200, 255), outline=INK, width=3 * S)
    d.polygon([(cx - 5 * S, cy - 9 * S), (cx + 1 * S, cy - 5 * S), (cx - 7 * S, cy - 2 * S)], fill=(220, 255, 245, 255))
    d.line((cx - 10 * S, cy - 26 * S, cx - 4 * S, cy - 40 * S), fill=INK, width=6 * S)
    d.line((cx + 10 * S, cy - 26 * S, cx + 4 * S, cy - 40 * S), fill=INK, width=6 * S)
    # hammer
    def hammer(dd):
        dd.rectangle((26 * S, 22 * S, 34 * S, 90 * S), fill=INK)
        dd.rectangle((28 * S, 24 * S, 32 * S, 88 * S), fill=(150, 96, 52, 255))
        dd.rounded_rectangle((6 * S, 4 * S, 54 * S, 28 * S), radius=4 * S, fill=INK)
        dd.rounded_rectangle((10 * S, 8 * S, 50 * S, 24 * S), radius=3 * S, fill=(150, 156, 170, 255))
    lay, pos = rotated(hammer, (60, 94), -38, (196, 52)); img.alpha_composite(lay, pos)
    d = ImageDraw.Draw(img)
    rnd = random.Random(7)
    for _ in range(14):
        a = rnd.uniform(-math.pi, 0); r = rnd.uniform(36, 70)
        x, y = 128 * S + math.cos(a) * r * S, 92 * S + math.sin(a) * r * .7 * S
        d.ellipse((x - 2.5 * S, y - 2.5 * S, x + 2.5 * S, y + 2.5 * S), fill=(255, 200, 90, 255))
    finish(img, "option_forge.png")

gamble(); slots(); forge()
