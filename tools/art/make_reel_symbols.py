"""Draws the reel symbols (128x128, transparent) used by the slot-machine animation into assets/images/reels/."""
import math, os, sys
from PIL import Image, ImageDraw

S = 4
N = 128 * S
INK = (28, 22, 30, 255)
OUT = sys.argv[1] if len(sys.argv) > 1 else os.path.join(os.path.dirname(__file__), "..", "..", "assets", "images", "reels")

def new():
    img = Image.new("RGBA", (N, N), (0, 0, 0, 0))
    return img, ImageDraw.Draw(img)

def P(*xy): return [(x * S, y * S) for x, y in zip(xy[0::2], xy[1::2])]

def save(img, name):
    os.makedirs(OUT, exist_ok=True)
    img.resize((128, 128), Image.LANCZOS).save(os.path.join(OUT, name + ".png"))

def outlined_poly(d, pts, fill, w=6):
    d.polygon(pts, fill=fill, outline=INK, width=w * S)

def star():
    img, d = new()
    pts = []
    for i in range(10):
        r = 54 if i % 2 == 0 else 23
        a = -math.pi / 2 + i * math.pi / 5
        pts.append(((64 + math.cos(a) * r) * S, (68 + math.sin(a) * r) * S))
    outlined_poly(d, pts, (255, 206, 40, 255), 7)
    d.polygon([(64 * S, 30 * S), (72 * S, 56 * S), (56 * S, 56 * S)], fill=(255, 245, 190, 255))
    save(img, "star")

def coin():
    img, d = new()
    d.ellipse(P(14, 14, 114, 114), fill=INK)
    d.ellipse(P(21, 21, 107, 107), fill=(255, 196, 40, 255))
    d.ellipse(P(34, 34, 94, 94), outline=(196, 128, 20, 255), width=6 * S)
    d.rectangle(P(58, 46, 70, 82), fill=(196, 128, 20, 255))
    d.ellipse(P(30, 26, 50, 40), fill=(255, 240, 180, 255))
    save(img, "coin")

def relic():
    img, d = new()
    d.line(P(48, 18, 64, 40, 80, 18), fill=INK, width=7 * S)
    d.ellipse(P(22, 32, 106, 116), fill=INK)
    d.ellipse(P(29, 39, 99, 109), fill=(255, 196, 50, 255))
    d.ellipse(P(40, 50, 88, 98), fill=(214, 136, 28, 255))
    outlined_poly(d, P(64, 52, 82, 74, 64, 96, 46, 74), (80, 230, 200, 255), 4)
    d.polygon(P(58, 62, 64, 58, 56, 72), fill=(225, 255, 248, 255))
    save(img, "relic")

def potion():
    img, d = new()
    d.rounded_rectangle(P(50, 12, 78, 34), radius=4 * S, fill=INK)
    d.rounded_rectangle(P(54, 16, 74, 30), radius=3 * S, fill=(170, 110, 60, 255))
    d.ellipse(P(20, 34, 108, 118), fill=INK)
    d.rectangle(P(48, 28, 80, 50), fill=INK)
    d.ellipse(P(27, 41, 101, 111), fill=(220, 236, 255, 255))
    d.chord(P(27, 41, 101, 111), 0, 180, fill=(230, 60, 110, 255))
    d.rectangle(P(52, 32, 76, 50), fill=(220, 236, 255, 255))
    d.ellipse(P(40, 52, 54, 66), fill=(255, 255, 255, 255))
    save(img, "potion")

def card():
    img, d = new()
    d.rounded_rectangle(P(26, 10, 102, 118), radius=10 * S, fill=INK)
    d.rounded_rectangle(P(32, 16, 96, 112), radius=7 * S, fill=(150, 80, 220, 255))
    d.rounded_rectangle(P(39, 23, 89, 64), radius=4 * S, fill=(255, 234, 186, 255))
    outlined_poly(d, P(64, 30, 78, 56, 50, 56), (255, 196, 40, 255), 3)
    for i in range(3):
        d.line(P(42, 76 + i * 10, 86, 76 + i * 10), fill=(235, 215, 255, 255), width=4 * S)
    save(img, "card")

def arrow():
    img, d = new()
    outlined_poly(d, P(64, 10, 112, 62, 84, 62, 84, 116, 44, 116, 44, 62, 16, 62), (90, 220, 110, 255), 7)
    d.polygon(P(64, 24, 92, 54, 74, 54), fill=(200, 255, 205, 255))
    save(img, "arrow")

def heart(plus=False):
    img, d = new()
    def shape(dd, inset, fill):
        dd.ellipse(P(14 + inset, 22 + inset, 66, 74 - inset * 0), fill=fill)
        dd.ellipse(P(62, 22 + inset, 114 - inset, 74), fill=fill)
        dd.polygon(P(18 + inset, 58, 110 - inset, 58, 64, 114 - inset * 1.4), fill=fill)
    shape(d, 0, INK)
    shape(d, 7, (232, 48, 70, 255))
    d.ellipse(P(30, 34, 46, 48), fill=(255, 190, 200, 255))
    if plus:
        d.rectangle(P(56, 44, 72, 92), fill=INK); d.rectangle(P(40, 60, 88, 76), fill=INK)
        d.rectangle(P(60, 48, 68, 88), fill=(255, 255, 255, 255)); d.rectangle(P(44, 64, 84, 72), fill=(255, 255, 255, 255))
    save(img, "heart_plus" if plus else "heart")

def skull():
    img, d = new()
    d.ellipse(P(18, 10, 110, 96), fill=INK)
    d.rounded_rectangle(P(38, 74, 90, 118), radius=8 * S, fill=INK)
    d.ellipse(P(25, 17, 103, 89), fill=(240, 234, 220, 255))
    d.rounded_rectangle(P(44, 76, 84, 111), radius=6 * S, fill=(240, 234, 220, 255))
    d.ellipse(P(36, 42, 58, 66), fill=INK); d.ellipse(P(70, 42, 92, 66), fill=INK)
    d.polygon(P(64, 70, 70, 82, 58, 82), fill=INK)
    for x in (52, 64, 76): d.line(P(x, 92, x, 111), fill=INK, width=4 * S)
    save(img, "skull")

def curse():
    img, d = new()
    d.ellipse(P(8, 30, 120, 98), fill=INK)
    d.ellipse(P(15, 37, 113, 91), fill=(120, 50, 170, 255))
    d.ellipse(P(42, 40, 86, 88), fill=INK)
    d.ellipse(P(48, 46, 80, 82), fill=(230, 200, 40, 255))
    d.ellipse(P(58, 50, 70, 78), fill=INK)
    for (x0, y0, x1, y1) in [(20, 22, 30, 36), (44, 12, 50, 28), (78, 12, 84, 28), (98, 22, 108, 36)]:
        d.line(P(x0, y0, x1, y1), fill=INK, width=6 * S)
    save(img, "curse")

def cross():
    img, d = new()
    for a, b in [((24, 24), (104, 104)), ((104, 24), (24, 104))]:
        d.line(P(*a, *b), fill=INK, width=30 * S)
    for a, b in [((28, 28), (100, 100)), ((100, 28), (28, 100))]:
        d.line(P(*a, *b), fill=(230, 60, 60, 255), width=18 * S)
    save(img, "cross")

def broken():
    img, d = new()
    outlined_poly(d, P(24, 12, 62, 12, 54, 50, 66, 70, 52, 116, 24, 116), (150, 150, 165, 255), 6)
    outlined_poly(d, P(70, 12, 104, 12, 104, 116, 62, 116, 76, 70, 62, 50), (150, 150, 165, 255), 6)
    d.line(P(36, 30, 50, 30), fill=(210, 210, 225, 255), width=4 * S)
    save(img, "broken")

for f in (star, coin, relic, potion, card, arrow, heart, skull, curse, cross, broken):
    f()
heart(True)
print("ok")
