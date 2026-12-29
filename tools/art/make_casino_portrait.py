"""Paints the Casino event portrait (assets/images/events/unlimited_casino.png).

Vanilla event portraits are 3440x1616 flat, faceted vector-style paintings: a dim scene seen through an irregular
cave-mouth opening on the left two thirds of the frame (the event text sits on the right), near-black surroundings,
cool blue ambient light and one warm or saturated focal light. This draws a back-room gambling den in the Spire in
that style: stone wall, wooden beams, a hanging lantern, a felt card table with gold, cards, dice and a candle, and
the slot machine as a modest prop against the wall. Everything is procedural (only the mod's own reel symbols are
reused, tiny, in the machine's window).

Usage: python make_casino_portrait.py [output.png]
"""
import math
import os
import random
import sys

import numpy as np
from PIL import Image, ImageDraw, ImageFilter

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.normpath(os.path.join(HERE, "..", ".."))
OUT = sys.argv[1] if len(sys.argv) > 1 else os.path.join(ROOT, "assets", "images", "events", "unlimited_casino.png")

FW, FH = 3440, 1616          # final size (vanilla portrait size)
DW, DH = 1720, 808           # design space
SS = 4                       # design -> supersampled canvas
CW, CH = DW * SS, DH * SS
rnd = random.Random(1337)


# In game the portrait is scaled to cover the screen around its centre: at 16:9 only design x ~240..1480 and
# y ~60..740 are visible, and the event text and options sit over x > ~840. The room is drawn in its own coordinates
# and placed by this transform so its contents sit left of the text, like the vanilla scenes.
SCENE_TF = (0.8, 560, 380, 520, 425)   # scale, scene anchor x/y, design anchor x/y


def tf_pt(x, y, tf):
    if tf is None:
        return x, y
    s, ax, ay, bx, by = tf
    return bx + (x - ax) * s, by + (y - ay) * s


def S(p, tf=None):
    return [tuple(v * SS for v in tf_pt(x, y, tf)) for x, y in p]


def shade(c, f):
    return tuple(max(0, min(255, int(v * f))) for v in c)


def jitter(c, a):
    return tuple(max(0, min(255, v + rnd.randint(-a, a))) for v in c)


class Painter:
    def __init__(self, mode="RGB", fill=(0, 0, 0), tf=None):
        self.img = Image.new(mode, (CW, CH), fill)
        self.d = ImageDraw.Draw(self.img)
        self.tf = tf
        self.k = tf[0] if tf else 1.0

    def poly(self, pts, fill, outline=None, width=0):
        self.d.polygon(S(pts, self.tf), fill=fill)
        if outline is not None and width:
            q = S(pts, self.tf)
            self.d.line(q + [q[0]], fill=outline, width=max(1, int(width * SS * self.k)), joint="curve")

    def rect(self, x0, y0, x1, y1, fill):
        self.poly([(x0, y0), (x1, y0), (x1, y1), (x0, y1)], fill)

    def ell(self, cx, cy, rx, ry, fill, outline=None, width=0):
        x, y = tf_pt(cx, cy, self.tf)
        rx, ry = rx * self.k, ry * self.k
        self.d.ellipse(((x - rx) * SS, (y - ry) * SS, (x + rx) * SS, (y + ry) * SS), fill=fill,
                       outline=outline, width=max(1, int(width * SS * self.k)) if outline else 0)

    def line(self, pts, fill, width):
        self.d.line(S(pts, self.tf), fill=fill, width=max(1, int(width * SS * self.k)), joint="curve")


def rough(pts, amt, seed):
    """Adds small irregular wobble between points (hand-cut vector look)."""
    r = random.Random(seed)
    out = []
    for i, (x, y) in enumerate(pts):
        nx, ny = pts[(i + 1) % len(pts)]
        out.append((x + r.uniform(-amt, amt), y + r.uniform(-amt, amt)))
        steps = int(math.hypot(nx - x, ny - y) // 40)
        for k in range(1, steps):
            t = k / steps
            out.append((x + (nx - x) * t + r.uniform(-amt, amt), y + (ny - y) * t + r.uniform(-amt, amt)))
    return out


def rot(cx, cy, w, h, ang):
    a = math.radians(ang)
    ca, sa = math.cos(a), math.sin(a)
    pts = [(-w / 2, -h / 2), (w / 2, -h / 2), (w / 2, h / 2), (-w / 2, h / 2)]
    return [(cx + x * ca - y * sa, cy + x * sa + y * ca) for x, y in pts]


# ---------------------------------------------------------------------------------------------------------------------
# Scene
# ---------------------------------------------------------------------------------------------------------------------
STONE = (46, 50, 72)
WOOD = (74, 50, 36)
WOOD_DK = (44, 30, 24)
FELT = (34, 78, 62)
GOLD = (214, 164, 58)
GOLD_LT = (246, 212, 112)
GOLD_DK = (132, 92, 34)
BRASS = (170, 128, 58)
CURTAIN = (58, 40, 96)


def paint_scene():
    p = Painter("RGB", (10, 11, 17), SCENE_TF)

    # back wall of stone blocks
    p.rect(-200, -320, 1400, 600, (26, 28, 42))
    y = -320
    row = 0
    while y < 600:
        h = rnd.randint(40, 62)
        x = -200 - rnd.randint(0, 80)
        while x < 1400:
            w = rnd.randint(56, 150)
            base = jitter(STONE, 5)
            j = lambda: rnd.uniform(-4, 4)
            tl, tr = (x + 3 + j(), y + 3 + j()), (x + w - 3 + j(), y + 3 + j())
            br, bl = (x + w - 3 + j(), y + h - 3 + j()), (x + 3 + j(), y + h - 3 + j())
            blk = rough([tl, tr, br, bl], 1.6, rnd.random())
            p.poly(blk, base)
            # lit top-left facet / shadowed bottom facet
            mid = (x + w * rnd.uniform(0.4, 0.65), y + h * rnd.uniform(0.35, 0.6))
            p.poly([tl, tr, mid, (bl[0], y + h * 0.5)], shade(base, 1.07))
            p.poly([bl, br, mid], shade(base, 0.86))
            if rnd.random() < 0.18:  # chip / crack
                cx, cy = x + rnd.uniform(15, w - 15), y + rnd.uniform(10, h - 10)
                p.line([(cx, cy), (cx + rnd.uniform(-14, 14), cy + rnd.uniform(6, 14)), (cx + rnd.uniform(-20, 20), cy + rnd.uniform(14, 22))],
                       shade(base, 0.6), 1.6)
            x += w
        y += h
        row += 1

    # floor: flagstones in perspective toward (560, 300)
    p.poly([(-200, 560), (1400, 560), (1600, 1100), (-400, 1100)], (24, 26, 37))
    vx, vy = 560, 300
    for i in range(-9, 11):
        x0 = 560 + i * 130
        t0 = (560 - vy) / (1100 - vy)
        xa = vx + (x0 - vx) * t0
        p.line([(xa, 560), (x0 + (x0 - vx) * 0.6, 1100)], (16, 17, 25), 2.2)
    for yy in (600, 650, 715, 790):
        p.line([(0, yy), (1300, yy)], (16, 17, 25), 2.2)
    for k in range(40):
        fx, fy = rnd.uniform(60, 1150), rnd.uniform(570, 800)
        p.poly([(fx, fy), (fx + rnd.uniform(20, 60), fy + rnd.uniform(-4, 4)), (fx + rnd.uniform(10, 40), fy + rnd.uniform(6, 16))],
               jitter((30, 33, 46), 4))

    # skirting shadow where wall meets floor
    p.poly([(40, 548), (1180, 548), (1180, 566), (40, 566)], (18, 19, 28))

    # wooden frame: posts, beam, braces
    for x0, lit_right in ((200, True), (972, False)):
        p.poly([(x0, -320), (x0 + 44, -320), (x0 + 46, 600), (x0 - 2, 602)], WOOD)
        if lit_right:
            p.poly([(x0 + 26, -320), (x0 + 44, -320), (x0 + 46, 600), (x0 + 28, 601)], shade(WOOD, 1.28))
        else:
            p.poly([(x0, -320), (x0 + 16, -320), (x0 + 15, 601), (x0 - 2, 602)], shade(WOOD, 1.28))
        for gy in (120, 260, 410, 520):
            p.line([(x0 + 8, gy), (x0 + 30, gy + 9)], WOOD_DK, 2)
    p.poly([(150, 84), (1070, 80), (1072, 124), (150, 130)], WOOD)
    p.poly([(150, 84), (1070, 80), (1071, 96), (150, 100)], shade(WOOD, 1.3))
    p.poly([(150, 118), (1072, 112), (1072, 124), (150, 130)], WOOD_DK)
    for x0, sgn in ((244, 1), (972, -1)):
        p.poly([(x0, 128), (x0 + sgn * 18, 128), (x0 + sgn * 96, 210), (x0 + sgn * 84, 222)], shade(WOOD, 0.92))
    for nx in (226, 314, 520, 600, 860, 994):
        p.ell(nx, 104, 3.2, 3.2, (30, 24, 22))

    # shelves at the back left: bottles, sacks, a strongbox
    for sy in (215, 315, 420):
        p.poly([(268, sy), (500, sy), (500, sy + 12), (268, sy + 14)], WOOD)
        p.poly([(268, sy), (500, sy), (500, sy + 4), (268, sy + 4)], shade(WOOD, 1.3))
        p.poly([(268, sy + 14), (500, sy + 12), (500, sy + 22), (268, sy + 24)], (20, 20, 30))
    bottle_cols = [(44, 76, 60), (98, 70, 38), (70, 46, 92), (36, 62, 82), (92, 36, 44), (118, 96, 52)]
    for sy in (215, 315):
        x = 280
        while x < 480:
            c = rnd.choice(bottle_cols)
            bw, bh = rnd.uniform(14, 22), rnd.uniform(40, 62)
            if rnd.random() < 0.3:   # squat jar
                bh *= 0.6
                p.poly([(x, sy), (x, sy - bh), (x + bw * 1.4, sy - bh), (x + bw * 1.4, sy)], c)
                p.poly([(x - 1, sy - bh - 5), (x + bw * 1.4 + 1, sy - bh - 5), (x + bw * 1.4 + 1, sy - bh), (x - 1, sy - bh)], shade(WOOD, 0.9))
                p.poly([(x + 3, sy - 4), (x + 3, sy - bh + 4), (x + 7, sy - bh + 4), (x + 7, sy - 4)], shade(c, 1.45))
                x += bw * 1.4 + rnd.uniform(4, 10)
                continue
            neck = bw * 0.36
            p.poly([(x, sy), (x, sy - bh * 0.62), (x + bw / 2 - neck / 2, sy - bh * 0.78), (x + bw / 2 - neck / 2, sy - bh),
                    (x + bw / 2 + neck / 2, sy - bh), (x + bw / 2 + neck / 2, sy - bh * 0.78), (x + bw, sy - bh * 0.62), (x + bw, sy)], c)
            p.poly([(x + 3, sy - 4), (x + 3, sy - bh * 0.58), (x + 6, sy - bh * 0.6), (x + 6, sy - 4)], shade(c, 1.5))
            p.poly([(x + bw / 2 - neck / 2, sy - bh - 4), (x + bw / 2 + neck / 2, sy - bh - 4), (x + bw / 2 + neck / 2, sy - bh), (x + bw / 2 - neck / 2, sy - bh)], (90, 66, 44))
            x += bw + rnd.uniform(3, 9)
    # sacks of coin on the lowest shelf + strongbox
    def sack(cx, base, w, h, col):
        p.ell(cx, base - h * 0.38, w / 2, h * 0.4, col)                                   # round belly
        p.poly([(cx - w * 0.5, base - h * 0.3), (cx + w * 0.5, base - h * 0.3), (cx + w * 0.46, base), (cx - w * 0.46, base)], col)
        p.ell(cx + w * 0.18, base - h * 0.3, w * 0.3, h * 0.32, shade(col, 0.8))           # shadow side
        p.poly([(cx - w * 0.16, base - h * 0.74), (cx + w * 0.16, base - h * 0.74), (cx + w * 0.24, base - h), (cx - w * 0.22, base - h)], shade(col, 1.08))  # gathered neck
        p.line([(cx - w * 0.2, base - h * 0.75), (cx + w * 0.2, base - h * 0.75)], (60, 42, 30), 2.4)
        p.ell(cx - w * 0.15, base - h * 0.48, w * 0.12, h * 0.12, shade(col, 1.18))         # highlight

    sack(312, 420, 46, 56, (104, 84, 58))
    sack(362, 420, 40, 46, (96, 78, 54))
    p.poly([(410, 420), (410, 380), (490, 380), (490, 420)], (78, 48, 34))
    p.poly([(406, 386), (414, 368), (486, 368), (494, 386)], shade((78, 48, 34), 1.25))
    p.poly([(410, 398), (490, 398), (490, 404), (410, 404)], BRASS)
    p.rect(445, 392, 455, 410, GOLD)

    # curtains (heavy drapes gathered at the corners)
    def curtain(x0, x1, hem_pts, seed, folds):
        pts = [(x0, -320), (x1, -320)] + hem_pts
        p.poly(rough(pts, 3, seed), CURTAIN)
        r = random.Random(seed)
        for k in range(folds):
            t = (k + 0.5) / folds
            fx = x0 + (x1 - x0) * t + r.uniform(-8, 8)
            hy = min(hy for hx, hy in hem_pts if abs(hx - fx) < 200) if any(abs(hx - fx) < 200 for hx, hy in hem_pts) else 300
            w = r.uniform(10, 22)
            col = shade(CURTAIN, 1.35) if k % 2 == 0 else shade(CURTAIN, 0.7)
            p.poly([(fx - w / 2, -320), (fx + w / 2, -320), (fx + w * 0.2 + r.uniform(-12, 12), hy - 14), (fx - w * 0.3, hy - 24)], col)

    curtain(70, 330, [(330, 20), (270, 120), (215, 250), (168, 380), (150, 470), (120, 500), (95, 455), (70, 470)], 7, 8)
    curtain(890, 1150, [(1150, 520), (1120, 470), (1090, 500), (1060, 420), (1010, 290), (948, 150), (890, 30)], 11, 8)
    # tie-backs
    p.poly([(140, 432), (182, 420), (186, 434), (144, 446)], GOLD_DK)
    p.poly([(1050, 406), (1092, 416), (1088, 430), (1046, 420)], GOLD_DK)

    # suit plaque above the slot machine
    p.poly([(742, 236), (888, 230), (892, 286), (746, 292)], shade(WOOD, 0.95))
    p.poly([(742, 236), (888, 230), (889, 242), (743, 248)], shade(WOOD, 1.3))
    p.line([(770, 232), (790, 170), (815, 150), (840, 170), (862, 230)], (50, 46, 52), 1.6)
    suit_y = 262
    red, blk = (168, 44, 52), (26, 24, 30)
    # heart
    p.ell(767, suit_y - 5, 7, 7, red); p.ell(779, suit_y - 5, 7, 7, red); p.poly([(760, suit_y - 3), (786, suit_y - 3), (773, suit_y + 13)], red)
    # spade
    p.poly([(806, suit_y - 14), (820, suit_y + 2), (792, suit_y + 2)], blk); p.ell(799, suit_y + 1, 7, 7, blk); p.ell(813, suit_y + 1, 7, 7, blk)
    p.poly([(803, suit_y + 14), (806, suit_y + 4), (809, suit_y + 14)], blk)
    # diamond
    p.poly([(838, suit_y - 14), (849, suit_y), (838, suit_y + 14), (827, suit_y)], red)
    # club
    p.ell(872, suit_y - 7, 6.5, 6.5, blk); p.ell(865, suit_y + 3, 6.5, 6.5, blk); p.ell(879, suit_y + 3, 6.5, 6.5, blk)
    p.poly([(869, suit_y + 14), (872, suit_y + 2), (875, suit_y + 14)], blk)

    # ---- slot machine (a modest prop on the right, against the wall)
    MX0, MX1, MY0, MY1 = 760, 882, 382, 566
    body = (112, 34, 40)
    p.poly([(MX0 - 6, MY1 + 6), (MX1 + 22, MY1 + 6), (MX1 + 30, MY1 + 16), (MX0 - 14, MY1 + 16)], (12, 12, 18))  # floor shadow
    p.poly([(MX0 - 16, MY0 + 12), (MX0, MY0), (MX0, MY1), (MX0 - 16, MY1 - 6)], shade(body, 0.55))          # side
    p.poly([(MX0, MY0), (MX1, MY0), (MX1, MY1), (MX0, MY1)], body)
    p.poly([(MX0, MY0), (MX0 + 22, MY0), (MX0 + 22, MY1), (MX0, MY1)], shade(body, 1.22))
    p.poly([(MX1 - 16, MY0), (MX1, MY0), (MX1, MY1), (MX1 - 16, MY1)], shade(body, 0.78))
    # crown
    crown = [(MX0 - 6, MY0 + 2), (MX0 - 2, MY0 - 30), (MX0 + 20, MY0 - 52), (MX0 + 61, MY0 - 62), (MX1 - 20, MY0 - 52), (MX1 + 2, MY0 - 30), (MX1 + 6, MY0 + 2)]
    p.poly(crown, BRASS)
    p.poly([(MX0 - 6, MY0 + 2), (MX0 - 2, MY0 - 30), (MX0 + 20, MY0 - 52), (MX0 + 61, MY0 - 62), (MX0 + 61, MY0 - 40), (MX0 + 24, MY0 - 32), (MX0 + 10, MY0 - 8)], shade(BRASS, 1.25))
    p.poly([(MX0 + 22, MY0 - 30), (MX1 - 22, MY0 - 30), (MX1 - 30, MY0 - 6), (MX0 + 30, MY0 - 6)], (60, 22, 30))
    p.ell(MX0 + 61, MY0 - 70, 9, 9, (236, 110, 60))      # lamp
    p.ell(MX0 + 59, MY0 - 72, 3.5, 3.5, (255, 220, 170))
    # brass trim bands
    for ty in (MY0 + 4, MY0 + 100, MY1 - 10):
        p.poly([(MX0 - 2, ty), (MX1 + 2, ty), (MX1 + 2, ty + 8), (MX0 - 2, ty + 8)], BRASS)
        p.poly([(MX0 - 2, ty), (MX1 + 2, ty), (MX1 + 2, ty + 3), (MX0 - 2, ty + 3)], shade(BRASS, 1.3))
    # reel window
    WX0, WY0, WX1, WY1 = MX0 + 14, MY0 + 24, MX1 - 14, MY0 + 84
    p.poly([(WX0 - 6, WY0 - 6), (WX1 + 6, WY0 - 6), (WX1 + 6, WY1 + 6), (WX0 - 6, WY1 + 6)], shade(BRASS, 0.85))
    p.poly([(WX0, WY0), (WX1, WY1 - (WY1 - WY0)), (WX1, WY1), (WX0, WY1)], (28, 24, 26))
    rw = (WX1 - WX0) / 3
    for i in range(3):
        rx0 = WX0 + i * rw
        p.poly([(rx0 + 3, WY0 + 3), (rx0 + rw - 3, WY0 + 3), (rx0 + rw - 3, WY1 - 3), (rx0 + 3, WY1 - 3)], (214, 204, 182))
        p.poly([(rx0 + 3, WY0 + 3), (rx0 + rw - 3, WY0 + 3), (rx0 + rw - 3, WY0 + 12), (rx0 + 3, WY0 + 12)], (150, 140, 124))
        p.poly([(rx0 + 3, WY1 - 12), (rx0 + rw - 3, WY1 - 12), (rx0 + rw - 3, WY1 - 3), (rx0 + 3, WY1 - 3)], (150, 140, 124))
    # coin tray + front panel diamond
    p.poly([(MX0 + 24, MY1 - 40), (MX1 - 24, MY1 - 40), (MX1 - 18, MY1 - 20), (MX0 + 18, MY1 - 20)], (30, 22, 24))
    p.poly([(MX0 + 61, MY0 + 122), (MX0 + 82, MY0 + 140), (MX0 + 61, MY0 + 158), (MX0 + 40, MY0 + 140)], BRASS)
    p.poly([(MX0 + 61, MY0 + 130), (MX0 + 73, MY0 + 140), (MX0 + 61, MY0 + 150), (MX0 + 49, MY0 + 140)], (180, 48, 56))
    for cx in (MX0 + 44, MX0 + 58, MX0 + 76):
        p.ell(cx, MY1 - 28, 8, 3.5, GOLD, GOLD_DK, 1)
    # lever
    p.poly([(MX1, MY0 + 70), (MX1 + 14, MY0 + 66), (MX1 + 14, MY0 + 92), (MX1, MY0 + 96)], shade(BRASS, 0.8))
    p.line([(MX1 + 10, MY0 + 78), (MX1 + 26, MY0 + 40), (MX1 + 30, MY0 + 4)], (150, 150, 160), 5)
    p.line([(MX1 + 9, MY0 + 78), (MX1 + 25, MY0 + 40), (MX1 + 29, MY0 + 4)], (200, 200, 210), 1.8)
    p.ell(MX1 + 30, MY0 - 2, 10, 10, (178, 38, 44))
    p.ell(MX1 + 27, MY0 - 5, 3.5, 3.5, (240, 140, 130))
    reel_box = (WX0, WY0, WX1, WY1, rw)

    # ---- barrel (left) and stool (right)
    bx0, bx1, by0, by1 = 120, 214, 470, 650
    p.poly([(bx0 + 8, by0), (bx1 - 8, by0), (bx1, (by0 + by1) / 2), (bx1 - 8, by1), (bx0 + 8, by1), (bx0, (by0 + by1) / 2)], (78, 52, 36))
    p.poly([(bx0 + 8, by0), (bx0 + 34, by0), (bx0 + 30, (by0 + by1) / 2), (bx0 + 34, by1), (bx0 + 8, by1), (bx0, (by0 + by1) / 2)], (96, 66, 44))
    p.poly([(bx1 - 30, by0), (bx1 - 8, by0), (bx1, (by0 + by1) / 2), (bx1 - 8, by1), (bx1 - 30, by1)], (54, 36, 28))
    for hy in (by0 + 22, by1 - 26):
        p.poly([(bx0 + 3, hy), (bx1 - 3, hy), (bx1 - 2, hy + 9), (bx0 + 2, hy + 9)], (62, 64, 74))
    p.ell((bx0 + bx1) / 2, by0, (bx1 - bx0) / 2 - 8, 9, (100, 70, 48))

    p.poly([(980, 600), (1060, 600), (1056, 612), (984, 612)], WOOD)
    for lx in (988, 1046):
        p.poly([(lx, 612), (lx + 8, 612), (lx + 12, 700), (lx + 3, 700)], WOOD_DK)

    # ---- card table
    TB = 476   # back edge y
    TF = 612   # front edge y
    top = [(300, TB), (830, TB), (902, TF), (230, TF)]
    p.poly([(214, TF + 46), (918, TF + 46), (930, TF + 76), (200, TF + 76)], (12, 12, 18))  # shadow
    for lx in (250, 860):
        p.poly([(lx, TF + 20), (lx + 22, TF + 20), (lx + 20, TF + 80), (lx + 2, TF + 80)], WOOD_DK)
    p.poly([(230, TF), (902, TF), (902, TF + 30), (230, TF + 30)], shade(WOOD, 0.78))
    p.poly([(230, TF + 22), (902, TF + 22), (902, TF + 30), (230, TF + 30)], shade(WOOD, 0.55))
    p.poly(top, WOOD)
    p.poly([(300, TB), (830, TB), (836, TB + 8), (295, TB + 8)], shade(WOOD, 1.32))
    p.poly([(230, TF - 6), (902, TF - 6), (902, TF), (230, TF)], shade(WOOD, 1.2))
    felt = [(326, TB + 16), (806, TB + 16), (864, TF - 18), (268, TF - 18)]
    p.poly(felt, FELT)
    p.poly([(326, TB + 16), (806, TB + 16), (810, TB + 22), (322, TB + 22)], shade(FELT, 0.62))
    # felt seat-lines (curved arc)
    arc = [(400 + 330 * t, TF - 44 - 34 * math.sin(math.pi * t)) for t in np.linspace(0, 1, 24)]
    p.line(arc, shade(FELT, 1.25), 2)

    # gold: stacks + scattered coins
    def coin(cx, cy, s=1.0):
        p.ell(cx, cy + 2.4 * s, 11 * s, 4.4 * s, GOLD_DK)
        p.ell(cx, cy, 11 * s, 4.4 * s, GOLD)
        p.ell(cx - 2 * s, cy - 0.8 * s, 6 * s, 2.2 * s, GOLD_LT)

    def stack(cx, cy, n, s=1.0):
        for k in range(n):
            yy = cy - k * 4.2 * s
            ox = rnd.uniform(-1.6, 1.6) * s
            p.poly([(cx + ox - 11 * s, yy), (cx + ox + 11 * s, yy), (cx + ox + 11 * s, yy + 4.2 * s), (cx + ox - 11 * s, yy + 4.2 * s)], GOLD_DK)
            p.ell(cx + ox, yy + 4.2 * s, 11 * s, 4.4 * s, GOLD_DK)
            p.ell(cx + ox, yy, 11 * s, 4.4 * s, GOLD)
        p.ell(cx - 2 * s, cy - (n - 1) * 4.2 * s - 0.8 * s, 6 * s, 2.2 * s, GOLD_LT)

    stack(470, 532, 6, 1.15); stack(498, 540, 9, 1.15); stack(482, 556, 4, 1.15)
    stack(700, 526, 5, 1.1); stack(726, 532, 7, 1.1)
    for k in range(22):
        cx, cy = rnd.uniform(380, 780), rnd.uniform(TB + 40, TF - 30)
        if 560 < cx < 660 and cy > 520:
            continue
        coin(cx, cy, rnd.uniform(0.85, 1.05))
    # coin pouch spilling at the back of the table
    sack(578, 514, 42, 50, (108, 66, 46))
    for k, (cx, cy) in enumerate([(612, 512), (628, 518), (618, 524), (640, 512), (650, 522)]):
        coin(cx, cy, 0.9)

    # cards fanned in front
    def card(cx, cy, ang, suit_col, kind):
        pts = rot(cx, cy, 36, 52, ang)
        p.poly([(x + 3, y + 3) for x, y in pts], (14, 26, 22))
        p.poly(pts, (230, 220, 196))
        inner = rot(cx, cy, 28, 44, ang)
        p.poly(inner, (238, 230, 210))
        if kind == "heart":
            p.ell(cx - 4, cy - 3, 4.5, 4.5, suit_col); p.ell(cx + 4, cy - 3, 4.5, 4.5, suit_col)
            p.poly([(cx - 8.5, cy - 2), (cx + 8.5, cy - 2), (cx, cy + 9)], suit_col)
        elif kind == "spade":
            p.poly([(cx, cy - 10), (cx + 9, cy + 1), (cx - 9, cy + 1)], suit_col)
            p.ell(cx - 4.5, cy + 1, 4.5, 4.5, suit_col); p.ell(cx + 4.5, cy + 1, 4.5, 4.5, suit_col)
            p.poly([(cx - 2.5, cy + 10), (cx, cy + 3), (cx + 2.5, cy + 10)], suit_col)
        else:
            p.poly([(cx, cy - 10), (cx + 7, cy), (cx, cy + 10), (cx - 7, cy)], suit_col)

    card(588, 566, -18, (168, 40, 50), "heart")
    card(612, 560, 2, (30, 28, 34), "spade")
    card(637, 566, 21, (168, 40, 50), "diamond")
    card(760, 574, 74, (30, 28, 34), "spade")  # a stray card lying flat-ish

    # dice
    def die(cx, cy, s, pips):
        top = [(cx, cy - s * 0.55), (cx + s, cy - s * 0.05), (cx, cy + s * 0.45), (cx - s, cy - s * 0.05)]
        left = [(cx - s, cy - s * 0.05), (cx, cy + s * 0.45), (cx, cy + s * 1.35), (cx - s, cy + s * 0.85)]
        right = [(cx + s, cy - s * 0.05), (cx, cy + s * 0.45), (cx, cy + s * 1.35), (cx + s, cy + s * 0.85)]
        p.poly([(x + 4, y + 4) for x, y in left + right], (14, 26, 22))
        p.poly(top, (236, 228, 212)); p.poly(left, (196, 186, 168)); p.poly(right, (150, 140, 128))
        for ox, oy in pips:
            p.ell(cx + ox * s, cy + oy * s, s * 0.12, s * 0.07, (40, 30, 32))
        p.ell(cx - s * 0.5, cy + s * 0.55, s * 0.11, s * 0.15, (40, 30, 32))
        p.ell(cx + s * 0.5, cy + s * 0.75, s * 0.11, s * 0.15, (40, 30, 32))

    die(420, 560, 15, [(0, -0.05), (-0.45, -0.07), (0.45, -0.03)])
    die(452, 586, 14, [(-0.4, -0.1), (0.4, 0.0), (0, -0.05), (-0.1, -0.3), (0.1, 0.2)])

    # candle (warm focal light on the table)
    p.ell(352, 502, 26, 8, (60, 58, 66))
    p.ell(352, 498, 22, 6.5, (110, 106, 116))
    p.poly([(342, 498), (342, 452), (362, 452), (362, 498)], (222, 206, 168))
    p.poly([(342, 498), (342, 452), (348, 452), (348, 498)], (246, 236, 206))
    p.poly([(358, 452), (362, 452), (362, 470), (359, 466)], (240, 228, 196))
    p.line([(352, 452), (352, 444)], (30, 24, 22), 1.6)
    p.poly([(352, 418), (358, 434), (356, 446), (348, 446), (346, 434)], (255, 176, 70))
    p.poly([(352, 426), (355, 436), (354, 444), (350, 444), (349, 436)], (255, 240, 190))

    # tankard at the right end
    tk = (92, 64, 44)
    p.poly([(770, 518), (770, 482), (800, 482), (800, 518)], tk)
    p.poly([(770, 518), (770, 482), (778, 482), (778, 518)], shade(tk, 1.3))
    for hy in (488, 510):
        p.poly([(769, hy), (801, hy), (801, hy + 4), (769, hy + 4)], (80, 82, 92))
    p.line([(800, 490), (812, 492), (812, 508), (800, 510)], tk, 4)
    p.ell(785, 482, 15, 5, (220, 210, 186))

    # hanging lantern (main warm light)
    LX, LY = 560, 182
    p.line([(LX, 124), (LX, LY - 34)], (40, 40, 46), 2.2)
    p.poly([(LX - 16, LY - 34), (LX + 16, LY - 34), (LX + 22, LY - 24), (LX - 22, LY - 24)], (52, 46, 44))
    p.poly([(LX - 20, LY - 24), (LX + 20, LY - 24), (LX + 18, LY + 22), (LX - 18, LY + 22)], (255, 196, 96))
    p.poly([(LX - 10, LY - 18), (LX + 10, LY - 18), (LX + 9, LY + 16), (LX - 9, LY + 16)], (255, 236, 176))
    for bx in (-20, -7, 7, 20):
        p.line([(LX + bx, LY - 24), (LX + bx * 0.9, LY + 22)], (48, 40, 38), 2.4)
    p.poly([(LX - 22, LY + 22), (LX + 22, LY + 22), (LX + 16, LY + 32), (LX - 16, LY + 32)], (52, 46, 44))
    p.ell(LX, LY - 40, 5, 6, None, (52, 46, 44), 1.6)

    return p.img, reel_box, {"lantern": (LX, LY), "candle": (352, 436), "slot_lamp": (821, 312), "reels": ((reel_box[0] + reel_box[2]) / 2, (reel_box[1] + reel_box[3]) / 2)}


def paste_reels(img, reel_box):
    """The mod's own reel symbols (coin, star, coin), tiny, in the machine's window."""
    WX0, WY0, WX1, WY1, rw = reel_box
    s = SCENE_TF[0]
    folder = os.path.join(ROOT, "assets", "images", "reels")
    for i, name in enumerate(("coin.png", "star.png", "coin.png")):
        path = os.path.join(folder, name)
        if not os.path.exists(path):
            continue
        sym = Image.open(path).convert("RGBA")
        size = int((rw - 10) * s * SS)
        sym = sym.resize((size, size), Image.LANCZOS)
        cx, cy = tf_pt(WX0 + i * rw + rw / 2, (WY0 + WY1) / 2, SCENE_TF)
        img.paste(sym, (int(cx * SS - size / 2), int(cy * SS - size / 2)), sym)


# ---------------------------------------------------------------------------------------------------------------------
# Frame: the irregular dark opening and foreground silhouettes, like the vanilla portraits (design coordinates)
# ---------------------------------------------------------------------------------------------------------------------
def frame_masks():
    opening = Painter("L", 0)
    hole = [(300, 150), (420, 118), (560, 135), (700, 112), (840, 128), (950, 160), (990, 260), (975, 380), (1000, 500),
            (985, 620), (940, 720), (820, 770), (640, 790), (460, 780), (330, 750), (285, 650), (300, 520), (275, 400), (295, 270)]
    opening.poly(rough(hole, 8, 5), 255)

    fg = Painter("L", 0)  # foreground silhouettes (pure dark)
    # rock mass bottom-left
    fg.poly(rough([(180, 590), (262, 610), (318, 684), (356, 752), (430, 796), (470, 830), (180, 830)], 6, 21), 255)
    # jagged overhang top-left
    fg.poly(rough([(180, 30), (540, 30), (480, 96), (410, 126), (345, 140), (305, 196), (276, 286), (180, 330)], 6, 22), 255)
    # hanging roots/stalactites
    for x0, ln, w, sd in ((470, 196, 22, 1), (650, 166, 16, 2), (905, 240, 26, 3)):
        fg.poly(rough([(x0 - w, 60), (x0 + w, 60), (x0 + w * 0.3, 60 + (ln - 60) * 0.6), (x0 + 3, ln), (x0 - w * 0.2, 60 + (ln - 60) * 0.5)], 2, sd), 255)
    # right-side pillar (behind the event text) and floor lump
    fg.poly(rough([(960, 30), (1060, 30), (1040, 250), (1062, 460), (1030, 640), (1060, 830), (940, 830), (975, 640), (992, 460), (975, 250)], 8, 23), 255)
    fg.poly(rough([(690, 830), (760, 778), (880, 760), (1000, 776), (1090, 830)], 5, 24), 255)
    # thin dangling root, curving
    root = [(770 + 12 * math.sin(t * 3), 60 + t * 120) for t in np.linspace(0, 1, 16)]
    fg.line(root, 255, 3.5)

    rocks = Painter("L", 0)  # faint rock shapes in the dark right side
    for k, pts in enumerate([
        [(1070, 40), (1300, 40), (1260, 200), (1320, 380), (1220, 560), (1270, 808), (1080, 808), (1110, 560), (1075, 300)],
        [(1340, 60), (1720, 30), (1720, 808), (1370, 808), (1410, 560), (1350, 380)],
    ]):
        rocks.poly(rough(pts, 12, 40 + k), 255)
    return opening.img, fg.img, rocks.img


def down(img):
    return img.resize((FW, FH), Image.LANCZOS)


def radial(cx, cy, r, X, Y):
    d2 = ((X - cx) ** 2 + (Y - cy) ** 2) / (r * r)
    return np.exp(-d2)


def main():
    scene, reel_box, lights = paint_scene()
    paste_reels(scene, reel_box)
    scene = down(scene)
    opening, fg, rocks = (down(m) for m in frame_masks())

    a = np.asarray(scene).astype(np.float32) / 255.0
    Y, X = np.mgrid[0:FH, 0:FW].astype(np.float32)
    k = FW / DW

    ks = k * SCENE_TF[0]   # scene lengths -> final pixels

    def L(name):
        x, y = tf_pt(*lights[name], SCENE_TF)
        return x * k, y * k

    lx, ly = L("lantern"); cx, cy = L("candle"); sx, sy = L("slot_lamp"); rx, ry = L("reels")
    warm = (radial(lx, ly + 60 * ks, 430 * ks, X, Y) * 1.05
            + radial(cx, cy + 40 * ks, 210 * ks, X, Y) * 0.85
            + radial(sx, sy + 30 * ks, 120 * ks, X, Y) * 0.45
            + radial(rx, ry, 70 * ks, X, Y) * 0.25)
    # ambient: cool, darker toward the edges and the floor
    amx, amy = tf_pt(560, 380, SCENE_TF)
    amb = 0.2 + 0.12 * radial(amx * k, amy * k, 640 * ks, X, Y)
    amb_col = np.array([0.58, 0.66, 1.0], np.float32)
    warm_col = np.array([1.0, 0.7, 0.42], np.float32)
    light = amb[..., None] * amb_col + warm[..., None] * warm_col * 0.72
    out = a * light

    # small additive glows at the flames
    glow = (radial(lx, ly, 46 * ks, X, Y) * 0.55 + radial(cx, cy - 6 * ks, 26 * ks, X, Y) * 0.6
            + radial(sx, sy, 16 * ks, X, Y) * 0.35)
    out += glow[..., None] * np.array([1.0, 0.66, 0.30], np.float32)
    # a faint haze of light around the lantern
    out += (radial(lx, ly, 260 * ks, X, Y) * 0.06)[..., None] * np.array([1.0, 0.7, 0.4], np.float32)

    # vignette inside the opening + lift the blacks to the vanilla navy
    vgx, vgy = tf_pt(560, 420, SCENE_TF)
    vig = 0.3 + 0.7 * radial(vgx * k, vgy * k, 640 * ks, X, Y)
    out *= vig[..., None]
    # muted, slightly desaturated grade with cool shadows (vanilla portraits are low-key)
    lum = (out * np.array([0.3, 0.59, 0.11], np.float32)).sum(-1, keepdims=True)
    out = lum + (out - lum) * 0.82
    out = out * np.array([0.96, 0.97, 1.04], np.float32)
    out = np.maximum(out, np.array([0.022, 0.026, 0.04], np.float32))

    # composite: dark surround (with faint rocks), the opening, foreground silhouettes
    surround = np.empty_like(out)
    surround[...] = np.array([0.018, 0.020, 0.028], np.float32)
    rk = (np.asarray(rocks).astype(np.float32) / 255.0)[..., None]
    rock_shade = 0.035 + 0.02 * radial(1450 * k, 300 * k, 500 * k, X, Y)[..., None]
    surround = surround * (1 - rk) + rk * np.array([0.6, 0.72, 1.0], np.float32) * rock_shade
    m = (np.asarray(opening.filter(ImageFilter.GaussianBlur(3))).astype(np.float32) / 255.0)[..., None]
    out = surround * (1 - m) + out * m
    f = (np.asarray(fg).astype(np.float32) / 255.0)[..., None]
    out = out * (1 - f) + np.array([0.012, 0.013, 0.018], np.float32) * f

    out = np.clip(out, 0, 1)
    rgba = np.dstack([(out * 255 + 0.5).astype(np.uint8), np.full((FH, FW), 255, np.uint8)])
    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    Image.fromarray(rgba, "RGBA").save(OUT, optimize=True)
    print(OUT, FW, FH)


if __name__ == "__main__":
    main()
