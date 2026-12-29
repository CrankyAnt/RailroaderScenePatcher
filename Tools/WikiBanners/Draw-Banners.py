# SPDX-FileCopyrightText: 2026 CrankyAnt
# SPDX-License-Identifier: MIT
"""Draws the banners of the Wiki pages: one railroad line, cut into a tile per page.
Needs Microsoft Edge or Google Chrome, and ImageMagick.

    python Tools/WikiBanners/Draw-Banners.py <folder> [banner ...]
"""
import argparse
import math
import pathlib
import random
import subprocess
import tempfile
from concurrent.futures import ThreadPoolExecutor

from kit import (
    PAGE,
    C,
    arrow,
    at,
    baggage_cart,
    boxcar,
    bumper,
    circ,
    clock,
    coach,
    coal_heap,
    coal_trestle,
    crate,
    crossbuck,
    depot,
    derrick,
    frame,
    gate_mast,
    handcar,
    loco,
    milepost,
    order_signal,
    path,
    person,
    phone_box,
    pier,
    poly,
    rect,
    rod,
    switch_stand,
    text,
    text_width,
    tower,
    town_sign,
    transit,
    truss,
    water_tower,
    whistle_post,
)

W, H, HOME_TOP = 896, 200, -44
Y1, Y2 = 152, 181
BACK, FRONT = 138, 192
BROWSERS = (
    r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
    r"C:\Program Files\Google\Chrome\Application\chrome.exe",
)


def ridge(X, a, b, base, seed):
    return base - a * (.5 + .5 * math.sin(X / 310 + seed)) - b * math.sin(X / 127 + seed * 2.1) - b * .5 * math.sin(X / 53 + seed * 3.7)


def land(i, top):
    X0 = i * W
    xs = range(-8, W + 9, 8)
    d = lambda f: "M" + "L".join(f"{x} {f(X0 + x):.1f}" for x in xs) + f"L{W + 8} 220L-8 220Z"
    out = f'<rect x="0" y="{top}" width="{W}" height="{H - top}" fill="{PAGE}"/><rect x="0" y="0" width="{W}" height="140" fill="url(#glow)"/>'
    out += path(d(lambda X: ridge(X, 62, 13, 96, .4)), "none", 0, C["ridge1"]) + path(d(lambda X: ridge(X, 46, 11, 112, 2.2)), "none", 0, C["ridge2"]) + path(d(lambda X: ridge(X, 28, 7, 124, 4.1)), "none", 0, C["ridge3"])
    t = []
    for k in range(int(X0 / 9) - 3, int((X0 + W) / 9) + 4):
        r = random.Random(k)
        x, h = k * 9 - X0 + r.uniform(-4, 4), r.uniform(9, 24) * (1 + .5 * math.sin(k / 9))
        y = 131
        t.append(f"M{x:.1f} {y - h:.1f}L{x + h * .24:.1f} {y}H{x - h * .24:.1f}Z" if r.random() < .6 else f"M{x - 8:.1f} {y}Q{x - 8:.1f} {y - h * .8:.1f} {x:.1f} {y - h * .8:.1f}T{x + 8:.1f} {y}Z")
    out += path("".join(t), "none", 0, C["forest"])
    out += rect(0, 129, W, 71, C["grass"])
    g = []
    for k in range(int(X0 / 23) - 1, int((X0 + W) / 23) + 2):
        r = random.Random(k * 7 + 1)
        g.append(f"M{k * 23 - X0 + r.uniform(0, 20):.1f} {r.choice([134, 136, 171, 176, 186, 193])}l-2 -4m3 4v-5m1 5l2.4 -4")
    return out + path("".join(g), "#26332c", 1)


def poles(i, skip=()):
    """Telegraph poles, six per tile, with two wires."""
    s, base, top = W / 6, 133, 62
    out = ""
    for k in range(-1, 7):
        x = (k + .5) * s
        for y in (top + 5, top + 12):
            out += path(f"M{x:.1f} {y}Q{x + s / 2:.1f} {y + 13} {x + s:.1f} {y}", "#3c4654", .9)
    for k in range(6):
        if k in skip:
            continue
        x = (k + .5) * s
        out += at(round(x, 1), base, rect(-1.6, top - base, 3.2, base - top, C["wood"]) + rect(-10, top - base + 6, 20, 2.4, C["wood"]) + rect(-8, top - base + 13, 16, 2.2, C["wood"]) + "".join(rect(q, top - base + 3, 2, 3, C["steel"]) for q in (-9, -4, 3, 8)))
    return out


def track(x0=-10, x1=W + 10, y=Y1, k=1.0, cut=None, color=None):
    """Track on ballast. y is a number or a function of x."""
    f = y if callable(y) else (lambda x: y)
    seg = []
    for a, b in ([(x0, x1)] if not cut else [(x0, cut[0]), (cut[1], x1)]):
        xs = [a + (b - a) * n / 60 for n in range(61)]
        line = lambda o: "L".join(f"{x:.1f} {f(x) + o * k:.1f}" for x in xs)
        back = lambda o: "L".join(f"{x:.1f} {f(x) + o * k:.1f}" for x in reversed(xs))
        s = path(f"M{line(-9)}L{back(11)}Z", "none", 0, C["ballast"]) + path(f"M{line(8)}L{back(11)}Z", "none", 0, "#282723")
        n = int((b - a) / 11)
        s += path("".join(f"M{a + 5 + q * 11 + 1.2:.1f} {f(a + 5 + q * 11) - 6.5 * k:.1f}l-2.6 {13.5 * k:.1f}" for q in range(n + 1) if a + 5 + q * 11 < b), C["wood"], 4)
        for o in (-4, 4.6):
            s += path("M" + line(o + 1.1), "#14161a", 2.4 * k) + path("M" + line(o), color or C["steel"], 1.7 * k)
        seg.append(s)
    return "".join(seg)


def ease(x, a, b, y0, y1):
    t = min(1, max(0, (x - a) / (b - a)))
    return y0 + (y1 - y0) * (t * t * (3 - 2 * t))


def road(cx, w0=11, w1=40, skew=0, faded=False, y0=128):
    f = C["road"] if not faded else "#232b2d"
    m = lambda y: cx + skew * (y - 152) / 48
    s = poly([(m(y0) - w0, y0), (m(y0) + w0, y0), (m(200) + w1, 200), (m(200) - w1, 200)], f)
    return s if faded else s + path(f"M{m(y0) - w0} {y0}L{m(200) - w1} 200M{m(y0) + w0} {y0}L{m(200) + w1} 200", C["road2"], 1.4)


def pad(cx, y=Y1, w=25, f=None):
    f = f or C["wood2"]
    return "".join(poly([(cx - w - .5 * o, y + o - 1.4), (cx + w + .5 * o, y + o - 1.4), (cx + w + .5 * o + .8, y + o + 1.2), (cx - w - .5 * o - .8, y + o + 1.2)], f) for o in (-7.5, -1.4, 1.8, 8))


def shadow(x, y, w):
    return f'<ellipse cx="{x}" cy="{y}" rx="{w}" ry="{max(2, w * .05):.1f}" fill="#000" opacity=".35"/>'


def home():
    s = poles(0, skip=(0, 1, 2)) + track()
    s += '<path d="M569 85L250 28V166L569 93Z" fill="url(#beam)"/>'
    steam = "".join(f'<ellipse cx="{x}" cy="{y}" rx="{a}" ry="{b}" fill="#8fa0b5" opacity="{o}"/>' for x, y, a, b, o in ((602, 62, 13, 9, .3), (622, 47, 21, 13, .26), (652, 33, 30, 16, .2), (694, 21, 40, 17, .14), (748, 12, 50, 16, .09), (812, 6, 56, 14, .05)))
    s += steam + at(553, Y1 + 5, loco(), 1.06) + at(842, Y1 + 5, boxcar(), 1.06)
    s += at(246, 192, shadow(0, 0, 40) + town_sign("SCENE PATCHER", h=33, post=128, pad=22))
    x = text_width("SCENE PATCHER", 33) / 2 + 22
    return s + frame(246 - x - 14, 38, 246 + x + 14, 197, marker=(246, 152), c=16, w=2.2)


def install():
    s = poles(1, skip=(0, 1)) + track()
    s += at(842 - W, Y1 + 5, boxcar(), 1.06) + at(112, Y1 + 5, boxcar(170, True), 1.06)
    s += at(690, BACK, depot(True), .92)
    s += rect(-10, 166, W + 20, 6, C["ballast2"]) + rect(-10, 172, W + 20, 30, "#24262a") + path("".join(f"M{x} 172v28" for x in range(20, W, 46)), "#1b1d21", 1.4)
    s += at(330, 192, shadow(0, 0, 46) + baggage_cart(), 1.05) + at(330, 175, crate(44, 32)) + at(404, 192, person())
    return s + frame(296, 134, 364, 181, marker=(330, 134), c=8)


def window():
    y = lambda x: ease(x, 90, 380, Y1, Y2)
    s = poles(2, skip=(2, 3)) + track() + track(90, W + 10, y)
    s += at(478, BACK + 2, tower(), 1.12) + at(120, FRONT + 2, switch_stand()) + at(735, BACK, order_mast())
    return s + frame(425, 35, 531, 82, marker=(478, 35), c=8)


def order_mast():
    b = rect(-2, -86, 4, 86, C["steel2"]) + rect(-8, -3, 16, 3, C["iron2"])
    for y, a in ((-80, -40), (-56, 0)):
        b += f'<g transform="translate(0 {y}) rotate({a})">{rect(3, -3.4, 28, 6.8, C["red"])}{rect(23, -3.4, 3, 6.8, C["enamel"])}</g>' + circ(-5, y, 3.6, C["iron3"]) + circ(-5, y, 2, C["green"] if a else C["red"])
    return b


def placement():
    s = poles(3) + track()
    s += ghost_sign(300, "WESSER") + at(520, FRONT, shadow(0, 0, 24) + town_sign("WESSER", h=17, post=74))
    a = lambda d, c, h: path(d, c, 2.6) + h
    gx, gy = 520, 186
    s += a(f"M{gx} {gy}H{gx + 66}", C["red"], poly([(gx + 78, gy), (gx + 64, gy - 6), (gx + 64, gy + 6)], C["red"]))
    s += a(f"M{gx} {gy}V{gy - 40}", C["green"], poly([(gx, gy - 54), (gx - 6, gy - 40), (gx + 6, gy - 40)], C["green"]))
    s += a(f"M{gx} {gy}L{gx - 40} {gy - 14}", C["blue"], poly([(gx - 52, gy - 18.5), (gx - 36, gy - 18.5), (gx - 40, gy - 7)], C["blue"]))
    return s + arrow(362, 446, 122) + frame(462, 88, 578, 197, marker=(520, 88))


def ghost_sign(x, label, base=FRONT):
    w = text_width(label, 17) + 28
    return at(x, base, path(f"M{-w / 2} -74h{w}v31.5h{-w}zM-4 -42.5V0M4 -42.5V0", C["shade"], 1.4, extra='stroke-dasharray="5 4" opacity=".75"') + text(label, 0, -50, 17, C["shade"], 9).replace("<g ", '<g opacity=".45" ', 1))


def groups():
    s = poles(4, skip=(2, 3)) + track()
    s += at(330, BACK, coal_trestle(8, 34, 52)) + at(395, BACK, coal_heap(56, 20)) + at(520, BACK, coal_heap(70, 24)) + at(280, BACK + 4, shadow(0, 0, 1))
    for n in range(8):
        x = 330 + n * 34
        s += path(f"M{x - 13} {BACK - 50}h26v52h-26z", C["gold"], 1, extra='stroke-dasharray="3 3" opacity=".7"') if n != 5 else path(f"M{x - 13} {BACK - 50}h26v52h-26z", C["gold"], 1.8, C["gold"], 'fill-opacity=".18"')
    return s + frame(300, 68, 584, 146, marker=(442, 68))


def connections():
    y = lambda x: ease(x, 180, 470, Y1, Y2)
    s = poles(5, skip=(3,)) + track() + track(180, W + 10, y) + at(214, FRONT, switch_stand())
    s += at(560, BACK, milepost("83", 54, 18)) + at(380, 143, whistle_post(), .95)
    px, py = 640, Y1 + 2
    s += path(f"M569 {BACK - 28}H{px}V{py - 7}", C["gold"], 1.8, extra='stroke-dasharray="5 4"') + poly([(px, py - 9), (px + 9, py), (px, py + 9), (px - 9, py)], C["gold"], 'stroke="#14130f" stroke-width="1.4"')
    return s + frame(540, 72, 580, 143, marker=(560, 72), c=7)


def duplicate():
    s = poles(6, skip=(1, 2, 3)) + track() + at(300, BACK, water_tower(), .98)
    return s + arrow(352, 438, 86) + at(490, BACK, water_tower(), .98) + frame(450, 22, 542, 143, marker=(490, 22))


def save():
    s = poles(7) + track() + at(438, Y1 + 5, handcar(), 1.12) + at(180, BACK, milepost("82")) + at(720, BACK, whistle_post())
    s += path(f"M482 {Y1 - 16}L640 {Y1 - 26}V{Y1 + 12}Z", "none", 0, "url(#beam2)")
    return s + frame(388, 90, 494, 163, marker=(438, 90))


def recover():
    s = poles(8, skip=(3, 4)) + track(cut=(566, 626)) + rect(566, 143, 60, 20, C["ballast"]) + path("".join(f"M{x} 146l-3 13" for x in (573, 587, 599, 615)), C["wood3"], 4)
    s += at(440, Y1 + 5, derrick(), 1.08) + at(596, 122, rect(-29, -2.4, 58, 2, C["steel"]) + rect(-29, 1.6, 58, 2, C["steel"]) + "".join(rect(x, -4.5, 3.4, 10, C["wood"]) for x in range(-26, 28, 9)) + path("M-20 -3L-34 -18M20 -3L-34 -18", "none", 0))
    s += path("M562 107L572 119M562 107L620 119", C["steel"], 1) + at(666, FRONT, person()) + at(330, FRONT, person(), 1)
    return s + frame(560, 110, 632, 132, marker=(632, 121), c=6)


def report():
    s = poles(9) + track() + at(410, BACK + 1, phone_box(), 1.08) + at(437, BACK + 3, person())
    s += path("M373 74Q386 90 400 70", "#5d6877", 1.2)
    return s + frame(384, 60, 456, 144, marker=(420, 60))


def add_track():
    s = poles(10, skip=(2, 3)) + road(448) + track() + track(y=Y2, color=C["gold"]) + pad(448) + pad(448, Y2, 34)
    s += at(382, BACK + 1, gate_mast(80)) + at(532, FRONT + 4, gate_mast(88, side=-1))
    return s + frame(406, 169, 490, 194, marker=(448, 181), c=6)


def move_sign():
    y = lambda x: ease(x, 60, 330, Y1, Y2)
    s = poles(11) + track() + track(60, W + 10, y)
    return s + ghost_sign(420, "EAST WHITTIER", 166) + at(420, 104, arrow(98, 176, 0)) + at(702, BACK - 1, town_sign("EAST WHITTIER", h=16, post=68)) + frame(610, 51, 794, 143, marker=(702, 118))


def move_crossing():
    s = poles(12, skip=(3,)) + road(270, faded=True) + road(560, skew=-26) + track() + pad(560)
    old = path("M-20 -62L20 -44M20 -62L-20 -44M0 -53V0", C["shade"], 1.6, extra='stroke-dasharray="5 4" opacity=".75"')
    s += at(222, BACK, old) + at(326, FRONT, old, 1.1) + arrow(368, 456, 118)
    s += at(520, BACK + 2, crossbuck(62)) + at(606, FRONT + 3, crossbuck(70, 28))
    return s + frame(488, 68, 640, 198, marker=(560, 152))


def clear_room():
    y = lambda x: ease(x, 120, 420, Y1, Y2)
    s = poles(13, skip=(3, 4, 5)) + track() + track(120, W + 10, y)
    b = "".join(f"M{i * 28 - 10} 0L{i * 28 - 5} -38M{i * 28 + 10} 0L{i * 28 + 5} -38" for i in range(7))
    s += at(420, FRONT, path(b + "M-16 -38H184V-46H-16Z", C["shade"], 1.4, extra='stroke-dasharray="5 4" opacity=".7"')) + path("M600 130Q640 100 672 100", C["gold"], 1.6, extra='stroke-dasharray="5 4"') + poly([(684, 100), (673, 95), (673, 105)], C["gold"])
    return s + at(712, BACK - 1, coal_trestle(5, 28, 42)) + at(744, BACK - 1, coal_heap(50, 17)) + at(794, BACK - 1, coal_heap(46, 15)) + frame(688, 74, 850, 143, marker=(769, 74)) + at(250, BACK, milepost("64", 40, 15))


def station():
    s = poles(14, skip=(0, 1, 2, 3, 4)) + rect(80, 134, 740, 5, C["ballast2"]) + track()
    g = "M-108 -4V-48M108 -4V-48M-124 -47L-104 -66H-44M44 -66H104L124 -47M-34 -66V-87M34 -66V-87M-44 -87L-24 -104H24L44 -87ZM-108 -4H108"
    s += at(236, BACK - 2, path(g, C["shade"], 1.4, extra='stroke-dasharray="5 4" opacity=".7"')) + arrow(372, 452, 96)
    s += at(610, BACK - 1, depot()) + clock(561, 104, 5.5) + clock(659, 104, 5.5)
    return s + frame(478, 18, 742, 143, marker=(610, 143))


def reconnect():
    y = lambda x: ease(x, 90, 330, Y1, Y2) if x < 560 else ease(x, 590, 830, Y2, Y1)
    s = poles(15, skip=(2,)) + track() + track(90, 830, y) + at(120, FRONT, switch_stand())
    s += at(450, BACK, milepost("83", 56, 19))
    px, py = 540, Y2
    s += path(f"M459 {BACK - 26}H{px}V{py - 8}", C["gold"], 1.8, extra='stroke-dasharray="5 4"') + poly([(px, py - 9), (px + 9, py), (px, py + 9), (px - 9, py)], C["gold"], 'stroke="#14130f" stroke-width="1.4"')
    s += path("M441 112H362V142", C["shade"], 1.4, extra='stroke-dasharray="5 4" opacity=".7"') + path("M355 145l14 14M369 145l-14 14", C["red"], 3)
    return s + frame(429, 72, 471, 143, marker=(450, 72), c=7)


def bridge():
    s = poles(16, skip=(1, 2, 3, 4))
    s += path("M440 128Q470 134 380 142Q290 150 262 200H680Q668 160 590 146Q520 136 530 128Z", "none", 0, C["water"]) + path("M356 172h60M440 184h80M560 168h44M390 192h30M440 158h40M470 141h26", "#35587a", 1.4)
    s += track(cut=(262, 676)) + at(312, 152, pier(48, 18)) + at(626, 152, pier(48, 18)) + rect(258, 146, 60, 9, C["steel2"]) + rect(618, 146, 62, 9, C["steel2"])
    s += at(314, 148, truss(310, 66)) + rect(256, 143.4, 426, 1.8, C["steel"]) + rect(256, 151, 426, 2, C["steel"])
    return s + frame(296, 72, 642, 164, marker=(469, 122), c=12)


def start():
    y = lambda x: ease(x, 60, 300, Y1, Y2)
    s = poles(17, skip=()) + track() + track(60, 640, y) + at(642, Y2 + 6, bumper(), .95)
    s += at(352, Y2 + 5, coach(210), 1.0)
    s += path("M352 192H562", C["gold"], 3.4) + circ(562, 192, 5, C["gold"])
    return s + at(716, FRONT, shadow(0, 0, 12) + person()) + frame(694, 138, 738, 197, marker=(716, 138), c=8) + at(210, BACK, water_tower(), .84)


def write():
    s = poles(18, skip=(3,)) + track() + at(448, BACK, order_signal(), 1.02) + at(560, FRONT, person())
    s += path("M568 176L590 160", C["wood2"], 2.4) + f'<ellipse cx="600" cy="152" rx="13" ry="9" fill="none" stroke="{C["wood2"]}" stroke-width="2.2" transform="rotate(-36 600 152)"/>' + at(592, 159, rect(-5, -7, 12, 15, C["enamel"], 1, 'transform="rotate(12)"') + path("M-3 -3l8 1.6M-3.6 .4l8 1.6M-4.4 4l5 1", C["ink"], 1))
    return s + frame(574, 134, 620, 176, marker=(620, 155), c=7)


def reference():
    s = poles(19) + track() + at(330, FRONT, transit(), 1.16) + at(300, FRONT, person(), 1.1) + at(590, BACK + 1, rod(76))
    s += path(f"M352 {FRONT - 69}L584 102", C["gold"], 1.6, extra='stroke-dasharray="5 4"') + "".join(at(x, 172, rect(-1.6, -13, 3.2, 13, C["wood2"]) + rect(-1.6, -13, 3.2, 4, C["red"])) for x in (420, 500, 660, 740))
    return s + frame(573, 54, 607, 143, marker=(590, 54), c=6)


def milestones():
    legs = "".join(path(f"M{x} 0L{x * .8} -46", C["wood2"], 4) for x in (-27, -9, 9, 27)) + path("M-26 -4L21 -42M26 -4L-21 -42", C["wood3"], 2) + rect(-30, -48, 60, 4, C["wood2"])
    dash = lambda d: path(d, C["shade"], 1.4, extra='stroke-dasharray="5 4" opacity=".75"')
    top = "M-27 -48V-89H27V-48M-32 -89L0 -109L32 -89Z"
    s = poles(6, skip=(1, 2, 3, 4)) + track()
    s += at(232, BACK, dash("M-27 0L-21 -48M27 0L21 -48M-9 0L-7 -48M9 0L7 -48M-30 -48H30" + top)) + arrow(284, 366, 92)
    s += at(418, BACK, legs + dash(top)) + arrow(470, 552, 92)
    return s + at(610, BACK, water_tower(), .98) + frame(570, 22, 662, 143, marker=(610, 22))


def as_built():
    s = poles(16, skip=(1, 2, 3, 4))
    s += path("M440 128Q470 134 380 142Q290 150 262 200H680Q668 160 590 146Q520 136 530 128Z", "none", 0, C["water"]) + path("M356 172h60M440 184h80M560 168h44M390 192h30M440 158h40M470 141h26", "#35587a", 1.4)
    s += track(cut=(262, 676)) + at(312, 152, pier(48, 18)) + at(626, 152, pier(48, 18)) + rect(258, 146, 60, 9, C["steel2"]) + rect(618, 146, 62, 9, C["steel2"])
    w, h, p = 310, 66, 310 / 6
    half = f'<clipPath id="half"><rect x="-10" y="-80" width="{3 * p + 12}" height="100"/></clipPath><g clip-path="url(#half)">{truss(w, h)}</g>'
    rest = "".join(f"M{i * p:.1f} 0V{-h}" for i in (4, 5)) + f"M{3 * p:.1f} {-h}H{5 * p:.1f}L{w} 0H{3 * p:.1f}" + f"M{4 * p:.1f} {-h}L{3 * p:.1f} 0M{5 * p:.1f} {-h}L{4 * p:.1f} 0"
    s += at(314, 148, half + path(rest, C["shade"], 1.4, extra='stroke-dasharray="5 4" opacity=".75"'))
    s += rect(256, 143.4, 218, 1.8, C["steel"]) + rect(256, 151, 218, 2, C["steel"])
    s += at(150, Y1 + 5, derrick(), 1.02)
    return s + frame(296, 72, 480, 164, marker=(388, 72), c=12)


BANNERS = {
    "home": (home, 0),
    "home-card": (home, 0),
    "install-scene-patcher": (install, 1),
    "use-the-window": (window, 2),
    "placement": (placement, 3),
    "groups-and-parts": (groups, 4),
    "connections": (connections, 5),
    "duplicate-an-object": (duplicate, 6),
    "milestones": (milestones, 6),
    "save-and-test-a-map-mod": (save, 7),
    "recover-a-scene-patch-file": (recover, 8),
    "report-a-problem": (report, 9),
    "add-a-track-to-a-crossing": (add_track, 10),
    "move-a-sign": (move_sign, 11),
    "move-a-crossing": (move_crossing, 12),
    "clear-room-for-track": (clear_room, 13),
    "move-a-station": (station, 14),
    "reconnect-objects-after-track-changes": (reconnect, 15),
    "change-track-at-a-bridge": (bridge, 16),
    "link-objects-to-a-milestone": (as_built, 17),
    "move-the-new-game-start": (start, 17),
    "write-a-scene-patch-file": (write, 18),
    "scene-patch-file-v1": (reference, 19),
}

DEFS = f"""<defs><linearGradient id="glow" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="{PAGE}"/><stop offset="1" stop-color="#1c2a3d"/></linearGradient>
<linearGradient id="beam" x1="1" x2="0" y1="0" y2="0"><stop offset="0" stop-color="{C['lamp']}" stop-opacity=".42"/><stop offset="1" stop-color="{C['lamp']}" stop-opacity="0"/></linearGradient>
<linearGradient id="beam2" x1="0" x2="1" y1="0" y2="0"><stop offset="0" stop-color="{C['lamp']}" stop-opacity=".35"/><stop offset="1" stop-color="{C['lamp']}" stop-opacity="0"/></linearGradient>
<linearGradient id="foot" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="{PAGE}" stop-opacity="0"/><stop offset="1" stop-color="{PAGE}"/></linearGradient></defs>"""


def draw(name, folder):
    scene, tile = BANNERS[name]
    top = HOME_TOP if name == "home" else 0
    height = H - top
    foot = f'<rect x="0" y="188" width="{W}" height="12" fill="url(#foot)"/>'
    svg = f'<svg xmlns="http://www.w3.org/2000/svg" width="{W}" height="{height}" viewBox="0 {top} {W} {height}">{DEFS}{land(tile, top)}{scene()}{foot}</svg>'
    browser = next(path for path in BROWSERS if pathlib.Path(path).exists())
    with tempfile.TemporaryDirectory(ignore_cleanup_errors=True) as work:
        page, shot = pathlib.Path(work, "banner.html"), pathlib.Path(work, "banner.png")
        page.write_text(f"<!doctype html><style>*{{margin:0}}svg{{display:block}}</style>{svg}", encoding="utf-8")
        subprocess.run(
            [browser, "--headless=new", "--disable-gpu", "--hide-scrollbars", f"--user-data-dir={work}/profile",
             "--force-device-scale-factor=2", f"--window-size={W},{height + 100}", f"--screenshot={shot}", page.as_uri()],
            capture_output=True, check=True, timeout=60,
        )
        subprocess.run(
            ["magick", shot, "-crop", f"{2 * W}x{2 * height}+0+0", "+repage", "-quality", "88",
             "-define", "webp:method=6", folder / f"{name}.webp"],
            check=True,
        )
    return name


def main():
    parser = argparse.ArgumentParser(description="Draws the banners of the Wiki pages.")
    parser.add_argument("folder", type=pathlib.Path, help="existing folder for the WebP files")
    parser.add_argument("banners", nargs="*", metavar="banner", help=f"all when none is given: {', '.join(BANNERS)}")
    arguments = parser.parse_args()
    unknown = [name for name in arguments.banners if name not in BANNERS]
    if unknown:
        parser.error(f"unknown banner: {', '.join(unknown)}")
    if not arguments.folder.is_dir():
        parser.error(f"no such folder: {arguments.folder}")
    with ThreadPoolExecutor(4) as pool:
        for name in pool.map(lambda name: draw(name, arguments.folder), arguments.banners or BANNERS):
            print(name)


if __name__ == "__main__":
    main()
