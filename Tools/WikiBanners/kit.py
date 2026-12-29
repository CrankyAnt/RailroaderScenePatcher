# SPDX-FileCopyrightText: 2026 CrankyAnt
# SPDX-License-Identifier: MIT
"""Drawing kit for the Wiki pictures: palette, lettering and railroad objects as SVG strings.
Every object is drawn with its base at (0, 0), y up is negative. No font is used: LETTERS are strokes drawn for this Wiki."""
import math

PAGE = "#0d1117"
C = {"ridge1": "#22334b", "ridge2": "#1b293b", "ridge3": "#152130", "forest": "#0e191b", "grass": "#141d1b", "ballast": "#33322f", "ballast2": "#46443f",
         "enamel": "#efeadd", "shade": "#b5afa1", "ink": "#16181c", "wood": "#5b483a", "wood2": "#7a624f", "wood3": "#3d3029",
         "steel": "#93a0b0", "steel2": "#5d6877", "iron": "#343c48", "iron2": "#48525f", "iron3": "#262c35",
         "gold": "#ffc72c", "lamp": "#ffdf9a", "red": "#cf4b38", "green": "#6fb56a", "blue": "#5aa9e6", "road": "#262a30", "road2": "#30353c",
         "depot": "#2f5a4c", "depot2": "#23463b", "roof": "#3b2f2c", "roof2": "#4d3e39", "water": "#22405a", "orange": "#d2682c"}

LETTERS = {
    "A": (62, "M5 100L29 9H33L57 100M15 69H47"), "B": (62, "M10 49H32A21.5 21.5 0 0 1 32 92H10V8H30A20.5 20.5 0 0 1 30 49"),
    "C": (63, "M54 34V30A22 22 0 0 0 10 30V70A22 22 0 0 0 54 70V66"), "D": (64, "M10 8H28A26 26 0 0 1 54 34V66A26 26 0 0 1 28 92H10Z"),
    "E": (56, "M53 8H10V92H53M10 49H46"), "G": (64, "M54 32V30A22 22 0 0 0 10 30V70A22 22 0 0 0 54 70V54H34"),
    "H": (64, "M10 0V100M54 0V100M10 49H54"), "I": (20, "M10 0V100"), "L": (52, "M10 0V92H50"),
    "N": (66, "M10 100V0M56 0V100M12 2L54 98"), "O": (64, "M10 30A22 22 0 0 1 54 30V70A22 22 0 0 1 10 70Z"),
    "P": (60, "M10 100V8H32A21.5 21.5 0 0 1 32 51H10"), "R": (62, "M10 100V8H32A21.5 21.5 0 0 1 32 51H10M32 51L55 100"),
    "S": (63, "M53 33V30A21.5 22 0 0 0 10 30C10 58 54 42 54 70A22 22 0 0 1 10 70V67"), "T": (56, "M0 8H56M28 8V100"),
    "W": (84, "M5 0L23 90L42 14L61 90L79 0"), " ": (34, ""),
    "0": (64, "M10 30A22 22 0 0 1 54 30V70A22 22 0 0 1 10 70Z"), "1": (44, "M8 26L28 10V100"),
    "2": (64, "M10 34V30A21.5 22 0 0 1 53 30C53 52 10 68 10 92H56"), "3": (64, "M11 24A20.5 20 0 1 1 32 48A22 22 0 1 1 10 74"),
    "4": (64, "M44 100V10L9 72H60"), "5": (64, "M52 8H16L13 48C22 36 54 36 54 66A22 26 0 0 1 10 74"),
    "6": (64, "M52 27A21 21 0 0 0 10 32V68M10 68A22 24 0 1 0 54 68A22 24 0 1 0 10 68"), "7": (58, "M4 8H52L24 100"),
    "8": (64, "M12 28A20 20 0 1 0 52 28A20 20 0 1 0 12 28M10 70A22 22 0 1 0 54 70A22 22 0 1 0 10 70"),
}


def text_width(s, h, track=9):
    return sum(LETTERS[c][0] + track for c in s) * h / 100 - track * h / 100


def text(s, x, y, h, color=C["ink"], weight=15, anchor="middle", track=9):
    """Lettering with cap height h; (x, y) is the middle of the baseline."""
    k = h / 100
    x -= text_width(s, h, track) / 2 if anchor == "middle" else 0
    out, cx = [], 0
    for c in s:
        w, d = LETTERS[c]
        out.append(f'<path transform="translate({cx} 0)" d="{d}"/>')
        cx += w + track
    return f'<g transform="translate({x:.2f} {y - h:.2f}) scale({k:.4f})" fill="none" stroke="{color}" stroke-width="{weight}" stroke-miterlimit="3">{"".join(out)}</g>'


def at(x, y, body, scale=1, extra=""):
    return f'<g transform="translate({x} {y}) scale({scale})" {extra}>{body}</g>' if isinstance(scale, (int, float)) else f'<g transform="translate({x} {y}) scale({scale[0]} {scale[1]})" {extra}>{body}</g>'


def rect(x, y, w, h, f, r=0, extra=""):
    return f'<rect x="{x}" y="{y}" width="{w}" height="{h}" rx="{r}" fill="{f}" {extra}/>'


def poly(pts, f, extra=""):
    return f'<polygon points="{" ".join(f"{a},{b}" for a, b in pts)}" fill="{f}" {extra}/>'


def path(d, stroke, w=1, fill="none", extra=""):
    return f'<path d="{d}" stroke="{stroke}" stroke-width="{w}" fill="{fill}" {extra}/>'


def circ(x, y, r, f, extra=""):
    return f'<circle cx="{x}" cy="{y}" r="{r}" fill="{f}" {extra}/>'


def frame(x0, y0, x1, y1, marker=None, c=10, w=1.6):
    """The gold selection frame of Scene Patcher with its plus marker."""
    d = f"M{x0 + c} {y0}H{x1 - c}L{x1} {y0 + c * .6}V{y1 - c * .6}L{x1 - c} {y1}H{x0 + c}L{x0} {y1 - c * .6}V{y0 + c * .6}Z"
    mx, my = marker or ((x0 + x1) / 2, (y0 + y1) / 2)
    s = 7
    return path(d, C["gold"], w) + rect(mx - s, my - s, 2 * s, 2 * s, "#14130f", 0, f'stroke="{C["gold"]}" stroke-width="1.6"') + \
        path(f"M{mx - 3.5} {my}H{mx + 3.5}M{mx} {my - 3.5}V{my + 3.5}", C["gold"], 1.5)


def ghost(body):
    """Where the object stood before: outline only."""
    return f'<g class="ghost">{body}</g>'


def arrow(x0, x1, y, lift=0):
    s = 1 if x1 > x0 else -1
    m = (x0 + x1) / 2
    if lift:
        return path(f"M{x0} {y}Q{m} {y - lift} {x1} {y}", C["gold"], 1.6, extra='stroke-dasharray="5 4"') + \
            poly([(x1 + 2 * s, y + 4), (x1 - 8 * s, y - 1), (x1 - 1 * s, y - 8)], C["gold"])
    return path(f"M{x0} {y}H{x1 - 8 * s}", C["gold"], 1.6, extra='stroke-dasharray="5 4"') + poly([(x1, y), (x1 - 10 * s, y - 5), (x1 - 10 * s, y + 5)], C["gold"])


def town_sign(label, h=17, post=74, pad=14, w=None):
    w = w or text_width(label, h) + 2 * pad
    b = h * 1.85
    p = h * .5
    return rect(-p / 2, -post - b * .42, p, post + b * .42, C["enamel"], 0) + rect(p / 2 - p * .34, -post - b * .42, p * .34, post + b * .42, C["shade"]) + \
        rect(-p / 2 - 1, -post - b * .42 - 2, p + 2, 2.5, C["shade"]) + \
        rect(-w / 2, -post, w, b, C["enamel"], 1.5) + rect(-w / 2, -post + b - 2, w, 2, C["shade"]) + \
        path(f"M{-w / 2 + 3} {-post + 3}H{w / 2 - 3}V{-post + b - 5}H{-w / 2 + 3}Z", C["shade"], .8) + \
        text(label, 0, -post + b / 2 + h / 2 - 1, h)


def crossbuck(h=62, r=25, words=False):
    blade = rect(-r, -4.2, 2 * r, 8.4, C["enamel"], .5) + (text("RAILROAD", 0, 2.5, 5, weight=17) if words else "")
    blade2 = rect(-r - 1, -5.4, 2 * r + 2, 10.8, C["ink"], .5) + rect(-r, -4.2, 2 * r, 8.4, C["enamel"], .5) + (text("CROSSING", 0, 2.5, 5, weight=17) if words else "")
    return rect(-2.2, -h - 6, 4.4, h + 6, C["enamel"]) + rect(.8, -h - 6, 1.4, h + 6, C["shade"]) + rect(-2.2, -9, 4.4, 9, C["ink"]) + \
        f'<g transform="translate(0 {-h + 6}) rotate(-32)">{blade}</g><g transform="translate(0 {-h + 6}) rotate(32)">{blade2}</g>'


def gate_mast(h=78, gate=True, side=1, lit=True, arm_len=62):
    """Crossing signal: mast, crossbuck, two lights and a raised gate."""
    lamp = lambda x, on: circ(x, -h + 27, 6, C["iron3"], f'stroke="{C["steel2"]}" stroke-width="1"') + circ(x, -h + 27, 3.4, C["red"] if on else "#5b2620") + (circ(x, -h + 27, 11, C["red"], 'opacity=".22"') if on else "")
    arm = ""
    if gate:
        n = 7
        arm = "".join(rect(round(i * arm_len / n, 2), -1.9, round(arm_len / n, 2), 3.8, C["enamel"] if i % 2 else C["red"]) for i in range(n))
        arm = f'<g transform="translate({5 * side} -16) rotate({-52 if side > 0 else -128})">{rect(-14, -3, 15, 6, C["iron2"])}{arm}{circ(arm_len, 0, 2.2, C["red"])}</g>'
    return arm + rect(-1.9, -h - 4, 3.8, h + 4, C["steel"]) + rect(.6, -h - 4, 1.3, h + 4, C["steel2"]) + rect(-6, -22, 12, 14, C["iron2"], 1) + rect(-8, -4, 16, 4, C["steel2"]) + \
        f'<g transform="translate(0 {-h + 6}) rotate(-32)">{rect(-19, -3.4, 38, 6.8, C["enamel"], .5)}</g><g transform="translate(0 {-h + 6}) rotate(32)">{rect(-20, -4.4, 40, 8.8, C["ink"], .5)}{rect(-19, -3.4, 38, 6.8, C["enamel"], .5)}</g>' + \
        rect(-13, -h + 26, 26, 2, C["steel2"]) + lamp(-11, lit) + lamp(11, False)


def milepost(label="", h=46, w=15):
    """Pointed concrete-white post."""
    return poly([(-w / 2, 0), (-w / 2, -h + 5), (0, -h), (w / 2, -h + 5), (w / 2, 0)], C["enamel"]) + \
        poly([(w / 2 - 3, 0), (w / 2 - 3, -h + 3), (w / 2, -h + 5), (w / 2, 0)], C["shade"]) + \
        "".join(text(c, -1, -h + 19 + i * 12.5, 9.5, weight=17) for i, c in enumerate(label))


def whistle_post(h=44):
    return rect(-2, -h, 4, h, C["enamel"]) + rect(-8, -h - 6, 16, 18, C["enamel"], 1) + text("W", 0, -h + 7, 10, weight=17)


def lit(x, y, w, h, mull=True, on=True):
    f = C["lamp"] if on else "#2a3a44"
    return rect(x - 1.5, y - 1.5, w + 3, h + 3, C["enamel"]) + rect(x, y, w, h, f) + (path(f"M{x + w / 2} {y}V{y + h}M{x} {y + h / 2}H{x + w}", C["enamel"], 1.1) if mull else "")


def depot(on=True):
    """Two-storey tower depot, 250 wide."""
    boards = lambda x, y, w, h: "".join(path(f"M{i} {y}V{y + h}", C["depot2"], .8) for i in range(int(x) + 6, int(x + w), 6))
    b = rect(-125, -4, 250, 4, C["ballast2"])
    b += rect(-108, -48, 216, 44, C["depot"]) + boards(-108, -48, 216, 44) + rect(-108, -20, 216, 2.5, C["enamel"])
    b += "".join(rect(x, -48, 2.5, 44, C["enamel"]) for x in (-108, -44, 41.5, 105.5))
    b += poly([(-124, -47), (-104, -66), (104, -66), (124, -47)], C["roof"]) + rect(-125, -48, 250, 2.6, C["roof2"])
    b += "".join(path(f"M{x} -47L{x + 5} -53", C["enamel"], 1.6) for x in (-108, 103))
    b += rect(-34, -88, 68, 26, C["depot"]) + boards(-34, -88, 68, 26) + rect(-34, -64, 68, 2, C["enamel"])
    b += poly([(-44, -87), (-24, -104), (24, -104), (44, -87)], C["roof"]) + rect(-45, -88, 90, 2.6, C["roof2"]) + rect(12, -112, 8, 12, C["red"], 0, 'opacity=".75"')
    b += "".join(lit(x, -83, 12, 14, True, on) for x in (-27, -6, 15))
    b += "".join(lit(x, -40, 14, 17, True, on and x in (-92, 78)) for x in (-92, -68, 54, 78))
    b += lit(-30, -40, 14, 17, True, on) + lit(16, -40, 14, 17, True, on) + rect(-8, -41, 16, 37, C["enamel"]) + rect(-6, -39, 12, 35, C["depot2"]) + rect(-4, -36, 8, 12, C["lamp"] if on else "#2a3a44")
    return b


def clock(x, y, r=7):
    return circ(x, y, r, C["iron3"]) + circ(x, y, r - 1.5, C["enamel"]) + path(f"M{x} {y}V{y - r + 3}M{x} {y}L{x + 3} {y + 1.5}", C["ink"], 1.1)


def tower():
    """Interlocking tower with a lit window band."""
    b = rect(-36, -52, 72, 52, C["wood3"]) + "".join(path(f"M-36 {y}H36", C["wood"], .8) for y in range(-48, 0, 5))
    b += rect(-42, -92, 84, 41, C["wood"]) + rect(-42, -92, 84, 3, C["enamel"]) + rect(-42, -54, 84, 3, C["enamel"])
    b += "".join(lit(x, -85, 13, 23) for x in (-37, -21.5, -6, 9.5, 25))
    b += "".join(path(f"M{x} -62V-72", C["ink"], 1.5) + circ(x, -72, 1.1, C["ink"]) for x in range(-16, 6, 4))
    b += circ(15, -76, 3.2, C["ink"]) + poly([(10, -62), (11, -72), (19, -72), (20, -62)], C["ink"])
    b += poly([(-54, -91), (-30, -110), (30, -110), (54, -91)], C["roof"]) + rect(-55, -93, 110, 3, C["roof2"]) + rect(-3, -122, 7, 14, C["roof2"])
    b += path("M42 -51L68 0M48 -51L74 0" + "".join(f"M{42 + i * 4.3 + 1} {-51 + i * 8.5 + 2}h6" for i in range(6)), C["steel2"], 1.5)
    b += lit(-28, -36, 13, 16, True, False) + rect(8, -34, 16, 34, C["enamel"]) + rect(10, -32, 12, 32, C["wood"])
    return b


def water_tower():
    b = "".join(path(f"M{x} 0L{x * .8} -46", C["wood2"], 4) for x in (-27, -9, 9, 27)) + path("M-26 -4L21 -42M26 -4L-21 -42", C["wood3"], 2) + rect(-30, -48, 60, 4, C["wood2"])
    b += rect(-27, -90, 54, 43, C["wood"]) + "".join(path(f"M{x} -90V-47", C["wood3"], .9) for x in range(-22, 27, 6)) + rect(14, -90, 13, 43, C["wood3"], 0, 'opacity=".45"')
    b += "".join(rect(-28, y, 56, 1.8, C["steel2"]) for y in (-84, -74, -63, -52)) + poly([(-32, -89), (0, -109), (32, -89)], C["roof2"]) + rect(-1.5, -113, 3, 5, C["steel2"])
    b += path("M27 -56L46 -36", C["steel"], 4) + path("M46 -36V-28", C["steel"], 3) + path("M20 -92L44 -39", C["steel2"], .8)
    return b


def phone_box():
    b = rect(-17, -58, 34, 58, C["wood"]) + "".join(path(f"M{x} -58V0", C["wood3"], .8) for x in range(-12, 17, 5)) + poly([(-22, -57), (-17, -66), (17, -66), (22, -57)], C["roof2"])
    b += rect(-9, -50, 18, 50, C["ink"]) + rect(-9, -50, 18, 50, C["lamp"], 0, 'opacity=".5"') + rect(-3, -39, 9, 13, C["ink"]) + circ(1.5, -35, 2, C["steel"]) + path("M-3 -35h-3v9q0 5 4 5", C["ink"], 1.2)
    return b + circ(0, -62, 3, C["lamp"])


def coal_trestle(n=8, step=26, h=34):
    """Coal dock: bents with a track on top."""
    w = (n - 1) * step
    b = "".join(path(f"M{i * step - 9} 0L{i * step - 5} {-h}M{i * step + 9} 0L{i * step + 5} {-h}M{i * step - 8} {-h * .42:.1f}H{i * step + 8}", C["wood2"], 2.8) for i in range(n))
    b += rect(-14, -h - 5, w + 28, 6, C["wood"]) + "".join(rect(x, -h - 8, 7, 3, C["wood3"]) for x in range(-12, w + 8, 11)) + rect(-14, -h - 10.5, w + 28, 2, C["steel"])
    return b


def coal_heap(w=60, h=20):
    return path(f"M{-w / 2} 0Q{-w * .22} {-h * .8} {-w * .05} {-h}Q{w * .15} {-h * 1.02} {w / 2} 0Z", "none", 0, "#1b1d22") + path(f"M{-w * .3} -4L{-w * .1} {-h + 3}M{w * .05} -5L{w * .12} {-h + 5}", "#343842", 1.4)


def wheel(x, r, spokes=True, f=None):
    s = "".join(path(f"M{x} {-r}L{x + (r - 2) * math.cos(a):.1f} {-r + (r - 2) * math.sin(a):.1f}", C["steel2"], 1) for a in [k * math.pi / 4 + .3 for k in range(8)]) if spokes else ""
    return circ(x, -r, r, f or C["iron3"], f'stroke="{C["steel"]}" stroke-width="1.4"') + s + circ(x, -r, 1.8, C["steel"])


def truck(x):
    return rect(x - 15, -10, 30, 4, C["iron2"], 1) + wheel(x - 9, 5.5, False) + wheel(x + 9, 5.5, False)


def loco():
    """Consolidation facing left, 176 long, with its tender 300."""
    b = poly([(-4, -2), (12, -16), (22, -16), (22, -2)], C["iron2"]) + "".join(path(f"M{0 + i * 4} -3L{13 + i * 2} -15", C["iron3"], 1.2) for i in range(5))
    b += rect(18, -22, 134, 6, C["iron3"])
    b += rect(26, -58, 98, 30, C["iron2"], 4) + rect(26, -57, 98, 5, C["steel2"], 2, 'opacity=".7"') + rect(26, -36, 98, 8, C["iron3"], 2, 'opacity=".7"')
    b += rect(24, -60, 24, 34, C["iron"], 3) + rect(24, -59, 24, 4, C["steel2"], 2, 'opacity=".6"') + "".join(rect(x, -58, 1.2, 30, C["iron3"]) for x in (66, 88, 110))
    b += path("M30 -60L32 -78H42L44 -60Z", "none", 0, C["iron"]) + rect(30, -80, 14, 3.5, C["iron2"], 1)
    b += path("M58 -57V-65Q64 -73 70 -65V-57Z", "none", 0, C["iron"]) + path("M80 -57V-67Q88 -76 96 -67V-57Z", "none", 0, C["iron"]) + path("M102 -58v-6h5v6", C["lamp"], 1.6)
    b += rect(17, -70, 11, 11, C["iron2"], 2) + circ(17, -64.5, 4.6, C["lamp"]) + path("M24 -26H130", C["steel2"], 2.4)
    b += path("M120 -28V-64H158V-24H126Z", "none", 0, C["iron"]) + rect(115, -68, 48, 4.5, C["iron2"], 2) + rect(129, -59, 20, 14, C["lamp"]) + path("M139 -59V-45", C["iron"], 2)
    b += rect(26, -22, 22, 13, C["iron"], 2) + rect(26, -22, 22, 3, C["steel2"], 1)
    b += wheel(26, 6, False) + "".join(wheel(x, 11.5) for x in (60, 84, 108, 132)) + path("M46 -14H84", C["steel"], 2.4) + path("M60 -8H132", C["steel"], 3)
    t = rect(168, -16, 102, 4, C["iron3"]) + rect(168, -46, 102, 31, C["iron"], 2) + path("M172 -46Q176 -58 196 -57Q222 -60 230 -46Z", "none", 0, "#1b1d22") + rect(168, -46, 102, 3, C["steel2"], 1) + \
        "".join(circ(x, -20, .8, C["steel2"]) for x in range(174, 268, 8)) + truck(190) + truck(248)
    return b + t


def boxcar(w=150, door=False, f="#6b3a2c"):
    b = rect(0, -60, w, 48, f, 1) + "".join(path(f"M{x} -59V-13", "#53291f", 1) for x in range(6, w, 6)) + rect(-2, -63, w + 4, 4, C["iron2"]) + rect(0, -15, w, 4, C["iron3"])
    d = w / 2 - 19
    b += (rect(d, -57, 38, 43, C["ink"]) + rect(d, -57, 38, 43, C["lamp"], 0, 'opacity=".28"') + rect(d + 40, -57, 36, 43, "#7c4534") + path(f"M{d + 40} -57h36v43h-36zM{d + 40} -57l36 43", "#53291f", 1.4)) if door else \
        rect(d, -57, 38, 43, "#7c4534") + path(f"M{d} -57h38v43h-38z", "#53291f", 1.4)
    return b + path("M6 -56V-14M12 -56V-14" + "".join(f"M6 {y}h6" for y in range(-52, -14, 7)), C["steel2"], 1.1) + truck(26) + truck(w - 26)


def coach(w=196):
    b = rect(0, -54, w, 39, C["depot"]) + rect(0, -20, w, 5, C["depot2"]) + path(f"M-3 -54Q0 -66 12 -66H{w - 12}Q{w} -66 {w + 3} -54Z", "none", 0, C["iron2"]) + rect(12, -70, w - 24, 5, C["iron"], 2)
    b += rect(0, -30, w, 1.4, C["gold"], 0, 'opacity=".55"') + "".join(rect(x, -48, 10, 14, C["lamp"]) + rect(x - 1, -50, 12, 2, C["shade"]) for x in range(24, w - 26, 16))
    b += rect(5, -49, 10, 34, C["depot2"]) + rect(w - 15, -49, 10, 34, C["depot2"]) + rect(0, -15, w, 3, C["iron3"]) + rect(w / 2 - 20, -12, 40, 6, C["iron"], 1)
    return b + truck(30) + truck(w - 30)


def handcar():
    """Pump handcar for two."""
    man = lambda x, s: circ(x, -47, 4, C["shade"]) + path(f"M{x - 5} -49.5h10l-2 -4h-6z", "none", 0, C["iron2"]) + path(f"M{x} -42L{x - 2 * s} -27L{x - 5 * s} -14M{x - 2 * s} -27L{x + 3 * s} -14", C["steel2"], 4.2, extra='stroke-linecap="round" stroke-linejoin="round"') + path(f"M{x} -40L{x + 13 * s} -35", C["steel2"], 3, extra='stroke-linecap="round"')
    b = rect(-36, -15, 72, 4.5, C["wood2"], 1) + wheel(-22, 7.5) + wheel(22, 7.5) + path("M-6 -15L0 -34L6 -15", C["iron2"], 3) + path("M-14 -37L14 -31", C["steel"], 3, extra='stroke-linecap="round"')
    return man(-27, 1) + man(27, -1) + b + rect(33, -22, 5, 8, C["red"], 1) + circ(38, -18, 2.6, C["lamp"])


def derrick():
    """Steam wreck crane."""
    b = rect(-60, -17, 120, 6, C["iron2"], 1) + truck(-38) + truck(38) + rect(-44, -24, 60, 8, C["iron3"], 1)
    b += path("M-50 -24V-54H-8V-24Z", "none", 0, "#7a3f2f") + rect(-54, -57, 50, 4, C["roof2"], 1) + lit(-42, -48, 11, 11, False) + lit(-24, -48, 11, 11, False) + rect(-49, -70, 7, 14, C["iron"])
    b += path("M8 -20L112 -98M0 -26L108 -103", C["steel"], 3) + "".join(path(f"M{4 + i * 14.6:.1f} {-23 - i * 11}L{15 + i * 14.6:.1f} {-37 - i * 10.6:.1f}M{15 + i * 14.6:.1f} {-37 - i * 10.6:.1f}L{18 + i * 14.6:.1f} {-31 - i * 10.8:.1f}", C["steel2"], 1.3) for i in range(7))
    b += path("M-10 -56L108 -102", C["steel2"], 1.1) + circ(110, -100, 4, C["iron2"], f'stroke="{C["steel"]}"') + path("M113 -98V-52", C["steel"], 1.2) + path("M113 -52v5q5 1 5 5t-5 5t-5 -5", C["steel"], 2.4)
    return b


def switch_stand(h=34):
    return rect(-9, -5, 18, 5, C["wood3"]) + path("M-5 -4L0 -14L5 -4Z", "none", 0, C["iron2"]) + rect(-1.2, -h, 2.4, h - 4, C["steel"]) + circ(0, -h, 7, C["red"]) + circ(0, -h, 7, "none", f'stroke="{C["enamel"]}" stroke-width="1.2"') + rect(-3, -h - 13, 6, 7, C["iron2"], 1) + circ(0, -h - 9.5, 2, C["green"])


def bumper():
    return path("M-6 0L8 -26M14 0L8 -26M-10 -20H10", C["red"], 3.4) + rect(-13, -25, 5, 10, C["wood2"])


def crate(w=40, h=30):
    """Crate with the wrench of the mod's icon."""
    b = rect(-w / 2, -h, w, h, C["wood2"]) + path(f"M{-w / 2 + 2} {-h + 2}h{w - 4}v{h - 4}h{4 - w}z", C["wood3"], 2) + "".join(path(f"M{-w / 2 + 3} {-h + y}h{w - 6}", C["wood3"], .8) for y in (10, 16, 22))
    return b + f'<g transform="translate(0 {-h / 2}) rotate(42)">{path("M0 11V-3", C["enamel"], 4.6, extra='stroke-linecap="round"')}{path("M-4.4 -9.5A5.4 5.4 0 1 0 4.4 -9.5", C["enamel"], 3.6)}</g>'


def baggage_cart():
    return rect(-40, -17, 80, 4, C["wood2"], 1) + path("M-40 -17V-40M40 -17V-40M-40 -28h3M40 -28h-3", C["steel2"], 2) + "".join(wheel(x, 8.5) for x in (-24, 24)) + path("M40 -14L58 -26", C["steel2"], 2)


def person(h=1.0):
    b = circ(0, -36, 4, C["shade"]) + path("M-6 -38h12l-2.4 -5h-7.2z", "none", 0, C["iron2"]) + path("M-5 -31H5L6 -14H-6Z", "none", 0, "#3f5f86", ) + path("M-3 -14V0M3 -14V0", "#2c3f5a", 4.2) + path("M-6 -29L-8 -16M6 -29L8 -16", "#3f5f86", 3, extra='stroke-linecap="round"')
    return at(0, 0, b, h)


def order_signal():
    """Train order signal with a semaphore blade and a hoop."""
    b = rect(-2.5, -104, 5, 104, C["steel"]) + rect(1, -104, 1.6, 104, C["steel2"]) + rect(-9, -4, 18, 4, C["steel2"]) + circ(0, -106, 3.5, C["steel"])
    b += "".join(path(f"M-2.5 {y}h5", C["steel2"], 1) for y in range(-90, -6, 9))
    b += f'<g transform="translate(0 -92) rotate(-38)">{rect(4, -5, 40, 10, C["gold"], 0)}{poly([(44, -5), (38, 0), (44, 5), (46, 5), (46, -5)], C["ink"])}{rect(32, -5, 3.4, 10, C["ink"])}</g>' + circ(-7, -90, 4.4, C["iron3"], f'stroke="{C["steel2"]}"') + circ(-7, -90, 2.4, C["green"])
    return b


def transit():
    """Surveyor's transit on a tripod."""
    b = path("M0 -44L-17 0M0 -44L17 0M0 -44L3 0", C["wood2"], 3.2) + rect(-7, -48, 14, 4, C["steel"], 1) + rect(-2.5, -54, 5, 7, C["gold"], 0, 'opacity=".85"') + circ(0, -59, 6.2, "none", f'stroke="{C["steel"]}" stroke-width="1.8"')
    return b + rect(-15, -62, 30, 6, C["steel"], 1.5) + rect(13, -63, 5, 8, C["iron2"], 1)


def rod(h=74):
    return rect(-3.5, -h, 7, h, C["enamel"]) + "".join(rect(-3.5 if i % 2 else 0, -h + 2 + i * 5, 3.5, 2.4, C["red"] if i % 5 == 0 else C["ink"]) for i in range(int(h / 5) - 1))


def truss(w=300, h=62, panels=6):
    """Through truss bridge, base line at deck level."""
    s = w / panels
    top = f"M0 0L{s} {-h}H{w - s}L{w} 0"
    web = "".join(f"M{i * s} 0V{-h}" for i in range(1, panels)) + "".join(f"M{i * s} {-h}L{(i + 1) * s} 0" if i < panels / 2 else f"M{(i + 1) * s} {-h}L{i * s} 0" for i in range(1, panels - 1))
    return path(web, C["steel2"], 2.6) + path(top, C["steel"], 4.6, extra='stroke-linejoin="round"') + rect(-6, -2, w + 12, 7, C["steel2"]) + rect(-6, -2, w + 12, 2, C["steel"])


def pier(h=60, w=20):
    return poly([(-w / 2, 0), (w / 2, 0), (w / 2 + 5, h), (-w / 2 - 5, h)], "#4a4d52") + rect(-w / 2 - 3, 0, w + 6, 5, "#62666c") + "".join(path(f"M{-w / 2 - y * .07:.1f} {y}h{w + y * .14:.1f}", "#3a3d42", 1) for y in range(14, h, 10))
