#!/usr/bin/env python3
"""Generates the bundled cursor themes (SVG) in Resources/Cursors.bundle/sets.

Everything is drawn here from code, so the output is reproducible:

    python3 tools/generate_cursor_assets.py

File naming: sets/<theme>/<kind>-<variant>__<hotspotX>-<hotspotY>.svg, with the hotspot in percent of the
100x100 view box. The click sounds in sounds/ are recordings, cut by
tools/prepare_click_sounds.py.

The same files are drawn by CoreSVG on macOS and Direct2D on Windows, so sprites stick to what both support: one shared
drop shadow (Direct2D ignores SVG filters and adds this exact shadow itself), and outlines drawn as a separate layer
under the fill rather than with paint-order.
"""

import math
import shutil
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent / "macos" / "NativeScreen" / "Resources" / "Cursors.bundle"

# ---------------------------------------------------------------------------------------------------------------------
# Cursors
# ---------------------------------------------------------------------------------------------------------------------

BLACK, DARK, LIGHT, SOFT_DARK = "#000000", "#111114", "#ffffff", "#2a2a30"
PURPLE, BLUE, CORAL, GREEN = "#6f57fa", "#2f7cf6", "#f4574b", "#1fae6b"
OUTLINE = 8.0
SHADOW_BLUR, SHADOW_DY, SHADOW_OPACITY = 3.0, 2.4, 0.5  # windows/.../OverlayRasterizer.cs repeats these values

SHADOW = f"""<filter id="s" x="-30%" y="-30%" width="160%" height="160%">
<feGaussianBlur in="SourceAlpha" stdDeviation="{SHADOW_BLUR}"/><feOffset dx="0" dy="{SHADOW_DY}" result="blurred"/>
<feColorMatrix in="blurred" type="matrix" values="0 0 0 0 0  0 0 0 0 0  0 0 0 0 0  0 0 0 {SHADOW_OPACITY} 0" result="shadow"/>
<feBlend in="SourceGraphic" in2="shadow" mode="normal"/></filter>"""


def svg(body, defs="", shadow=True):
    """A sprite. Without shadow it is a spinner layer: the renderer turns it and adds the same shadow itself."""
    if not shadow:
        return (
            '<svg xmlns="http://www.w3.org/2000/svg" width="100" height="100" viewBox="0 0 100 100">'
            f'{f"<defs>{defs}</defs>" if defs else ""}{body}</svg>\n'
        )
    return (
        '<svg xmlns="http://www.w3.org/2000/svg" width="100" height="100" viewBox="0 0 100 100">'
        f'<defs>{SHADOW}{defs}</defs><g filter="url(#s)">{body}</g></svg>\n'
    )


def rounded_corners(pts, radii):
    """Closed polygon with each corner rounded by its own radius, using quadratic curves."""
    n = len(pts)
    out = []
    for i in range(n):
        prev, cur, nxt = pts[i - 1], pts[i], pts[(i + 1) % n]

        def toward(a, b, d):
            length = math.hypot(b[0] - a[0], b[1] - a[1]) or 1
            d = min(d, length / 2.1)
            return (a[0] + (b[0] - a[0]) * d / length, a[1] + (b[1] - a[1]) * d / length)

        start = toward(cur, prev, radii[i])
        end = toward(cur, nxt, radii[i])
        out.append(f"{'M' if i == 0 else 'L'}{start[0]:.2f},{start[1]:.2f} Q{cur[0]:.2f},{cur[1]:.2f} {end[0]:.2f},{end[1]:.2f}")
    return " ".join(out) + " Z"


def rounded_path(pts, radius, tip_factor=0.35):
    """Same radius everywhere, except the first point (the tip), which stays sharper."""
    return rounded_corners(pts, [radius * tip_factor, *[radius] * (len(pts) - 1)])


def solid(d, fill, stroke, width=OUTLINE, details=""):
    """A filled shape with an outline around it, drawn as two layers."""
    return (
        f'<path d="{d}" fill="{stroke}" stroke="{stroke}" stroke-width="{width}" stroke-linejoin="round"/>'
        f'<path d="{d}" fill="{fill}"/>{details}'
    )


def hollow(d, line, halo, details=""):
    """Only the contour: a line with a contrasting halo so it reads on any background."""
    return (
        f'<path d="{d}" fill="none" stroke="{halo}" stroke-width="9.5" stroke-linejoin="round"/>'
        f'<path d="{d}" fill="none" stroke="{line}" stroke-width="4.8" stroke-linejoin="round"/>{details}'
    )


# Arrow: a symmetric head around an axis 25 degrees off vertical, with a long slim tail set into a swept-back base.
def arrow_points(tip=(16, 8), head=58.0, tail=29.0, tail_width=9.5, sweep=9.0, half_angle=25.0):
    a = math.radians(half_angle)
    axis, normal = (math.sin(a), math.cos(a)), (math.cos(a), -math.sin(a))

    def along(distance, offset):
        return (tip[0] + axis[0] * distance + normal[0] * offset, tip[1] + axis[1] * distance + normal[1] * offset)

    base = head * math.cos(a) - sweep
    return [
        tip,
        (tip[0], tip[1] + head),
        along(base, -tail_width / 2),
        along(base + tail, -tail_width / 2),
        along(base + tail, tail_width / 2),
        along(base, tail_width / 2),
        (tip[0] + head * math.sin(2 * a), tip[1] + head * math.cos(2 * a)),
    ]


ARROW_HOTSPOT = (16, 8)


def arrow_corners(tip, wing, notch, tail_end):
    """Corner radii in arrow_points order: tip, left wing, notch, tail end, tail end, notch, right wing."""
    return [tip, wing, notch, tail_end, tail_end, notch, wing]


CLASSIC_ARROW = rounded_corners(arrow_points(), arrow_corners(1.2, 8.5, 1.0, 4.6))
ROUNDED_ARROW = rounded_corners(arrow_points(tail_width=12.0), arrow_corners(3.0, 11.0, 2.5, 5.8))
OUTLINE_ARROW = rounded_corners(arrow_points(tail_width=14.0), arrow_corners(2.5, 8.5, 2.0, 6.5))

# Dart: a tailless paper-plane pointer.
DART_HOTSPOT = (14, 6)
DART = rounded_path([(14, 6), (31, 86), (45, 58), (77, 45)], 7.0)

# Hand, one contour: index finger up, three knuckles, thumb on the left. Above y = 30 (outline included) there must be
# nothing but the index finger: the app folds that part on a click (CursorSpriteProvider.handFingerSeam01).
HAND_HOTSPOT = (43, 8)
HAND = (
    "M37,14 a6,6 0 0 1 12,0 V42 a5.5,5.5 0 0 1 11,0 V45 a5.5,5.5 0 0 1 11,1 V48 a5,5 0 0 1 10,1 V66 "
    "C81,80 72,90 59,90 H51 C43,90 38,86 33,79 L19,60 a6,6 0 0 1 9,-8 L37,62 Z"
)
HAND_LINES = "M49,58 V70 M60,58 V70 M71,59 V70"
FIST_HOTSPOT = (50, 50)
FIST = (
    "M27,46 a5.5,5.5 0 0 1 11,-1 a5.5,5.5 0 0 1 11,-2 a5.5,5.5 0 0 1 11,1 a5.5,5.5 0 0 1 11,2 a5,5 0 0 1 8,4 V64 "
    "C79,76 71,84 59,84 H49 C39,84 33,79 29,71 L21,57 a5.5,5.5 0 0 1 8,-7 Z"
)
FIST_LINES = "M38,46 V58 M49,44 V58 M60,45 V58"

IBEAM = (
    "M38,18 C44,18 48,19 50,22 C52,19 56,18 62,18 V24 C56,24 53,25 53,29 V71 C53,75 56,76 62,76 V82 "
    "C56,82 52,81 50,78 C48,81 44,82 38,82 V76 C44,76 47,75 47,71 V29 C47,25 44,24 38,24 Z"
)
CROSS = "M47,24 H53 V47 H76 V53 H53 V76 H47 V53 H24 V47 H47 Z"


def lines(d, color):
    return f'<path d="{d}" fill="none" stroke="{color}" stroke-width="2.6" stroke-linecap="round"/>'


def companions(fill, stroke, variant, width=OUTLINE):
    """The non-arrow sprites of a theme, matching one pointer variant."""
    return [
        ("pointinghand", variant, HAND_HOTSPOT, svg(solid(HAND, fill, stroke, width, lines(HAND_LINES, stroke)))),
        ("closedhand", variant, FIST_HOTSPOT, svg(solid(FIST, fill, stroke, width, lines(FIST_LINES, stroke)))),
        ("ibeamstroke", variant, (50, 50), svg(solid(IBEAM, fill, stroke, 4.0))),
        ("cross", variant, (50, 50), svg(solid(CROSS, fill, stroke, 4.0))),
    ]


def outline_companions(line, halo, variant):
    def draw(d, _fill, _stroke, details=""):
        return hollow(d, line, halo, details)

    return [
        ("pointinghand", variant, HAND_HOTSPOT, svg(draw(HAND, None, None, details=lines(HAND_LINES, line)))),
        ("closedhand", variant, FIST_HOTSPOT, svg(draw(FIST, None, None, details=lines(FIST_LINES, line)))),
        ("ibeamstroke", variant, (50, 50), svg(solid(IBEAM, line, halo, 4.0))),
        ("cross", variant, (50, 50), svg(solid(CROSS, line, halo, 4.0))),
    ]


def gradient(stops):
    first, second = stops
    return (
        f'<linearGradient id="g" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="{first}"/>'
        f'<stop offset="1" stop-color="{second}"/></linearGradient>'
    )


def gradient_sprite(d, stops, stroke=LIGHT, details=""):
    return svg(solid(d, "url(#g)", stroke, details=details), defs=gradient(stops))


def ring(color, halo):
    return svg(
        f'<circle cx="50" cy="50" r="23" fill="none" stroke="{halo}" stroke-width="9.5"/>'
        f'<circle cx="50" cy="50" r="23" fill="none" stroke="{color}" stroke-width="5"/>'
        f'<circle cx="50" cy="50" r="5" fill="{halo}"/><circle cx="50" cy="50" r="3.2" fill="{color}"/>'
    )


def touch(fill, fill_opacity, ring_color, ring_opacity):
    return svg(
        f'<circle cx="50" cy="50" r="22" fill="{fill}" fill-opacity="{fill_opacity}" '
        f'stroke="{ring_color}" stroke-opacity="{ring_opacity}" stroke-width="3"/>'
    )


# Pixel theme: bitmaps with X = outline, . = fill, on a 5-unit grid.
PIXEL_ARROW = [
    "X         ",
    "XX        ",
    "X.X       ",
    "X..X      ",
    "X...X     ",
    "X....X    ",
    "X.....X   ",
    "X......X  ",
    "X.......X ",
    "X....XXXXX",
    "X.X..X    ",
    "XX X..X   ",
    "X  X..X   ",
    "    X..X  ",
    "    XXXX  ",
]
PIXEL_ARROW_ORIGIN, PIXEL_ARROW_HOTSPOT = (14, 6), (15, 7)
PIXEL_HAND = [
    "   XX       ",
    "  X..X      ",
    "  X..X      ",
    "  X..X      ",
    "  X..XXX    ",
    "  X..X..XX  ",
    "XXX..X..X.X ",
    "X.X.......X ",
    "X.........X ",
    " X........X ",
    "  X.......X ",
    "  X......X  ",
    "   X.....X  ",
    "   XXXXXXX  ",
]
PIXEL_FIST = [
    "  XX XX XX  ",
    " X..X..X..X ",
    "XX........X ",
    "X.........X ",
    "X.........X ",
    " X........X ",
    "  X.......X ",
    "  XXXXXXXXX ",
]
PIXEL_IBEAM = ["XX XX", "X.X.X", "XX.XX", *[" X.X "] * 10, "XX.XX", "X.X.X", "XX XX"]
PIXEL_CROSS = [
    *["    XXX    "], *["    X.X    "] * 3, "XXXXX.XXXXX", "X.........X", "XXXXX.XXXXX", *["    X.X    "] * 3, "    XXX    ",
]


def pixels(bitmap, origin, fill, stroke, cell=5.0, overlap=0.25, shadow=True):
    """Rows of same-colored runs. The overlap keeps antialiasing from showing seams between cells."""
    out = []
    for y, row in enumerate(bitmap):
        x = 0
        while x < len(row):
            ch = row[x]
            end = x
            while end < len(row) and row[end] == ch:
                end += 1
            if ch in "X.":
                color = stroke if ch == "X" else fill
                out.append(
                    f'<rect x="{origin[0] + x * cell:g}" y="{origin[1] + y * cell:g}" '
                    f'width="{(end - x) * cell + overlap:g}" height="{cell + overlap:g}" fill="{color}"/>'
                )
            x = end
    return svg("".join(out), shadow=shadow)


def pixel_set(fill, stroke, variant):
    return [
        ("pointer", variant, PIXEL_ARROW_HOTSPOT, pixels(PIXEL_ARROW, PIXEL_ARROW_ORIGIN, fill, stroke)),
        ("pointinghand", variant, (37, 11), pixels(PIXEL_HAND, (20, 10), fill, stroke)),
        ("closedhand", variant, (50, 50), pixels(PIXEL_FIST, (20, 30), fill, stroke)),
        ("ibeamstroke", variant, (50, 50), pixels(PIXEL_IBEAM, (38, 10), fill, stroke)),
        ("cross", variant, (50, 50), pixels(PIXEL_CROSS, (22, 22), fill, stroke)),
    ]


# ---------------------------------------------------------------------------------------------------------------------
# More cursor kinds (spec/06 ADR-115): resize, move, not allowed, wait, progress, help, copy, link, context menu, zoom
# and the open hand. Each shape is a union of simple parts, so the same description gives the vector sprite (outlines
# drawn under fills, which merges the parts) and the Pixel theme bitmap.
# ---------------------------------------------------------------------------------------------------------------------

def _poly_contains(pts, x, y):
    inside = False
    for i in range(len(pts)):
        (x1, y1), (x2, y2) = pts[i - 1], pts[i]
        if (y1 > y) != (y2 > y) and x < x1 + (y - y1) * (x2 - x1) / (y2 - y1):
            inside = not inside
    return inside


def _segment_distance(x, y, a, b):
    dx, dy = b[0] - a[0], b[1] - a[1]
    t = max(0.0, min(1.0, ((x - a[0]) * dx + (y - a[1]) * dy) / ((dx * dx + dy * dy) or 1)))
    return math.hypot(x - a[0] - t * dx, y - a[1] - t * dy)


def _polyline_distance(x, y, pts):
    return min(_segment_distance(x, y, pts[i], pts[i + 1]) for i in range(len(pts) - 1))


def poly(pts, radius=1.5):
    return {"d": rounded_corners(pts, [radius] * len(pts)), "inside": lambda x, y: _poly_contains(pts, x, y)}


def circle(cx, cy, r):
    return {
        "d": f"M{cx - r:g},{cy:g} a{r:g},{r:g} 0 1 0 {2 * r:g},0 a{r:g},{r:g} 0 1 0 {-2 * r:g},0 Z",
        "inside": lambda x, y: math.hypot(x - cx, y - cy) <= r,
    }


def ring_part(cx, cy, outer, inner):
    def arc(r, sweep):
        return f"M{cx - r:g},{cy:g} a{r:g},{r:g} 0 1 {sweep} {2 * r:g},0 a{r:g},{r:g} 0 1 {sweep} {-2 * r:g},0 Z"

    return {"d": arc(outer, 0) + " " + arc(inner, 1), "evenodd": True,
            "inside": lambda x, y: inner <= math.hypot(x - cx, y - cy) <= outer}


def capsule(a, b, width):
    """A thick line with round ends, from a to b."""
    r = width / 2
    length = math.hypot(b[0] - a[0], b[1] - a[1]) or 1
    nx, ny = -(b[1] - a[1]) / length * r, (b[0] - a[0]) / length * r
    d = (f"M{a[0] + nx:.2f},{a[1] + ny:.2f} L{b[0] + nx:.2f},{b[1] + ny:.2f} "
         f"A{r:g},{r:g} 0 0 0 {b[0] - nx:.2f},{b[1] - ny:.2f} L{a[0] - nx:.2f},{a[1] - ny:.2f} "
         f"A{r:g},{r:g} 0 0 0 {a[0] + nx:.2f},{a[1] + ny:.2f} Z")
    return {"d": d, "inside": lambda x, y: _segment_distance(x, y, a, b) <= r}


def rotated(pts, degrees, center=(50, 50)):
    a = math.radians(degrees)
    c, s_ = math.cos(a), math.sin(a)
    return [(center[0] + (x - center[0]) * c - (y - center[1]) * s_, center[1] + (x - center[0]) * s_ + (y - center[1]) * c)
            for x, y in pts]


def arc_points(cx, cy, r, start, end, steps=10):
    return [(cx + r * math.cos(math.radians(start + (end - start) * i / steps)),
             cy + r * math.sin(math.radians(start + (end - start) * i / steps))) for i in range(steps + 1)]


# Two-headed arrow along x, centered: bar half-height 4, heads 14 wide either side of the axis and 15 long.
DOUBLE_ARROW = [(14, 50), (29, 36), (29, 46), (71, 46), (71, 36), (86, 50), (71, 64), (71, 54), (29, 54), (29, 64)]
# One-headed arrow pointing east, centered like DOUBLE_ARROW; turned for the other seven directions.
SINGLE_ARROW = [(83, 50), (68, 36), (68, 46), (21, 46), (21, 54), (68, 54), (68, 64)]
ONE_WAY = [("e", 0), ("se", 45), ("s", 90), ("sw", 135), ("w", 180), ("nw", -135), ("n", -90), ("ne", -45)]
MOVE_ARROW = [
    (50, 14), (61, 26), (54, 26), (54, 46), (74, 46), (74, 39), (86, 50), (74, 61), (74, 54), (54, 54), (54, 74), (61, 74),
    (50, 86), (39, 74), (46, 74), (46, 54), (26, 54), (26, 61), (14, 50), (26, 39), (26, 46), (46, 46), (46, 26), (39, 26),
]

# Wait and progress (spec/06 ADR-117): a ring with a gap that turns. Each is drawn twice: the whole cursor with the ring at
# rest (wait, progress), and the ring alone without its shadow (waitspinner, progressspinner), whose hotspot is the
# point it turns around. The renderer draws the cursor without the ring (nothing for wait, the pointer for progress),
# then the ring turned for the time in the video, then adds the shadow, so the shadow does not turn with it.
WAIT_RING = (50, 50, 19, 8)  # center, radius of the band's middle, band width
PROGRESS_RING = (73, 73, 9.5, 5)
RING_HALO = 3.0  # outline on each side
RING_SWEEP = 270


def spinner_body(ring, fill, stroke):
    cx, cy, r, band = ring
    x0, y0 = cx, cy - r  # starts at the top and runs clockwise, so the gap is at the upper left
    end = math.radians(-90 + RING_SWEEP)
    d = f"M{x0:g},{y0:g} A{r:g},{r:g} 0 1 1 {cx + r * math.cos(end):.2f},{cy + r * math.sin(end):.2f}"
    return (f'<path d="{d}" fill="none" stroke="{stroke}" stroke-width="{band + 2 * RING_HALO:g}" stroke-linecap="round"/>'
            f'<path d="{d}" fill="none" stroke="{fill}" stroke-width="{band:g}" stroke-linecap="round"/>')


def spinner_sprites(fill, stroke, variant, arrow_body=None, hotspot=ARROW_HOTSPOT, defs=""):
    cx, cy = WAIT_RING[:2]
    out = [("wait", variant, (cx, cy), svg(spinner_body(WAIT_RING, fill, stroke), defs=defs)),
           ("waitspinner", variant, (cx, cy), svg(spinner_body(WAIT_RING, fill, stroke), defs=defs, shadow=False))]
    if arrow_body is not None:
        px, py = PROGRESS_RING[:2]
        out += [("progress", variant, hotspot, svg(arrow_body + spinner_body(PROGRESS_RING, fill, stroke), defs=defs)),
                ("progressspinner", variant, (px, py), svg(spinner_body(PROGRESS_RING, fill, stroke), defs=defs, shadow=False))]
    return out


# Pixel spinners do not turn: cells cannot leave their grid. Eight dots stay put and the dark one steps clockwise, one
# frame per step (waitstep0..7, progressstep0..7, drawn without shadow); the renderer shows the frame for the time in the
# video. wait is eight 2 x 2 dots on a circle, progress the Pixel arrow with a ring of eight single
# cells at its lower right.
PIXEL_STEPS = 8
PIXEL_WAIT_DOTS = [(50, 25), (70, 30), (75, 50), (70, 70), (50, 75), (30, 70), (25, 50), (30, 30)]  # cell corners
PIXEL_PROGRESS_CELLS = [(1, 0), (2, 0), (3, 1), (3, 2), (2, 3), (1, 3), (0, 2), (0, 1)]  # a ring around a 2 x 2 hole
PIXEL_PROGRESS_CORNER = (10, 11)  # top left of that 4 x 4 block, in cells of the Pixel arrow's grid
PIXEL_TRAIL = [0.0, 0.3, 0.5]  # how far each dot behind the dark one fades toward the outline color; the rest 0.65


def mix(a, b, t):
    ca, cb = [int(a[i:i + 2], 16) for i in (1, 3, 5)], [int(b[i:i + 2], 16) for i in (1, 3, 5)]
    return "#" + "".join(f"{round(x + (y - x) * t):02x}" for x, y in zip(ca, cb))


def pixel_dots(cells, origin, fill, stroke, step, cell=5.0, overlap=0.25):
    """cells: (dot index, column, row). Empty cells touching a dot cell on a side are outline. Returns SVG rects."""
    filled = {(c, r): dot for dot, c, r in cells}
    edge = {(c + dc, r + dr) for c, r in filled for dc, dr in ((1, 0), (-1, 0), (0, 1), (0, -1))} - set(filled)

    def rect(c, r, color):
        return (f'<rect x="{origin[0] + c * cell:g}" y="{origin[1] + r * cell:g}" width="{cell + overlap:g}" '
                f'height="{cell + overlap:g}" fill="{color}"/>')

    out = [rect(c, r, stroke) for c, r in sorted(edge)]
    for (c, r), dot in sorted(filled.items()):
        behind = (step - dot) % PIXEL_STEPS
        out.append(rect(c, r, mix(fill, stroke, PIXEL_TRAIL[behind] if behind < len(PIXEL_TRAIL) else 0.65)))
    return "".join(out)


def pixel_wait_body(fill, stroke, step):
    cells = [(i, x // 5 + dc, y // 5 + dr) for i, (x, y) in enumerate(PIXEL_WAIT_DOTS) for dc in (-1, 0) for dr in (-1, 0)]
    return pixel_dots(cells, (0, 0), fill, stroke, step)


def pixel_progress_ring_body(fill, stroke, step):
    cx, cy = PIXEL_PROGRESS_CORNER
    cells = [(i, cx + dc, cy + dr) for i, (dc, dr) in enumerate(PIXEL_PROGRESS_CELLS)]
    return pixel_dots(cells, PIXEL_ARROW_ORIGIN, fill, stroke, step)


def pixel_spinner_sprites(fill, stroke, variant):
    arrow = pixels(PIXEL_ARROW, PIXEL_ARROW_ORIGIN, fill, stroke)
    arrow_body = arrow[arrow.index('<g filter="url(#s)">') + len('<g filter="url(#s)">'):arrow.rindex("</g>")]
    out = [("wait", variant, (50, 50), svg(pixel_wait_body(fill, stroke, 0))),
           ("progress", variant, PIXEL_ARROW_HOTSPOT, svg(arrow_body + pixel_progress_ring_body(fill, stroke, 0)))]
    for step in range(PIXEL_STEPS):
        out += [(f"waitstep{step}", variant, (50, 50), svg(pixel_wait_body(fill, stroke, step), shadow=False)),
                (f"progressstep{step}", variant, PIXEL_ARROW_HOTSPOT,
                 svg(pixel_progress_ring_body(fill, stroke, step), shadow=False))]
    return out


# Badges sit at the arrow's lower right, clear of its tip.
BADGE = (73, 73, 15)


def badge_shapes(kind):
    """Parts and glyph lines of the badge of an arrow-with-badge kind. Glyphs are drawn in the outline color."""
    cx, cy, r = BADGE
    if kind == "contextmenu":
        return [poly([(cx - 12, cy - 13), (cx + 12, cy - 13), (cx + 12, cy + 13), (cx - 12, cy + 13)], 3.0)], [
            [(cx - 6, cy - 6), (cx + 6, cy - 6)], [(cx - 6, cy), (cx + 6, cy)], [(cx - 6, cy + 6), (cx + 6, cy + 6)]]
    glyphs = {
        "copy": [[(cx - 7, cy), (cx + 7, cy)], [(cx, cy - 7), (cx, cy + 7)]],
        "help": [arc_points(cx, cy - 3.5, 5, 180, 405, 12) + [(cx, cy + 2.5)], [(cx, cy + 7.5), (cx, cy + 7.6)]],
        "link": [[(cx - 6, cy + 7), (cx - 6, cy + 2)] + arc_points(cx - 1, cy + 2, 5, 180, 270, 6) + [(cx + 6, cy - 3)],
                 [(cx + 2, cy - 7), (cx + 6.5, cy - 3), (cx + 2, cy + 1)]],
    }[kind]
    return [circle(cx, cy, r)], glyphs


def zoom_shapes(plus):
    lens = (43, 43, 23)
    glyphs = [[(36, 43), (50, 43)]] + ([[(43, 36), (43, 50)]] if plus else [])
    return [capsule((58, 58), (80, 80), 11), circle(*lens)], glyphs


NOT_ALLOWED = [ring_part(50, 50, 27, 18), capsule((37.3, 37.3), (62.7, 62.7), 9)]

# Open hand: one contour like HAND, four fingers up and the thumb out on the left. The pinky's outer edge runs straight
# down into the palm, and the thumb joins the palm the way HAND's does. The 2-unit notches between fingers fill with the
# outline color, which separates them.
OPEN_HAND_PATH = (
    "M33,28 a5,5 0 0 1 10,0 V46 a1,1 0 0 0 2,0 V22 a5,5 0 0 1 10,0 V46 a1,1 0 0 0 2,0 V26 a5,5 0 0 1 10,0 V47 "
    "a1,1 0 0 0 2,0 V34 a4.5,4.5 0 0 1 9,0 V66 C78,80 70,90 58,90 H50 C42,90 37,86 33,79 L19,62 a6,6 0 0 1 9,-8 L33,60 Z"
)
OPEN_HAND = [{"d": OPEN_HAND_PATH}]
PIXEL_OPEN_HAND = [
    "      XX       ",
    "     X..XXX    ",
    "   XXX..X..X   ",
    "  X..X..X..XXX ",
    "  X..X..X..X..X",
    "  X..X..X..X..X",
    "  X..X..X..X..X",
    "XXX..X..X..X..X",
    "X.X..X..X..X..X",
    "X.............X",
    "X.............X",
    " X............X",
    "  X..........X ",
    "   X.........X ",
    "    XXXXXXXXXX ",
]


def shape_sprites():
    """(kind, hotspot, parts, glyphs) for every symmetric shape; arrows with badges are built per theme."""
    return [
        ("resizeew", (50, 50), [poly(DOUBLE_ARROW)], []),
        ("resizens", (50, 50), [poly(rotated(DOUBLE_ARROW, 90))], []),
        ("resizenwse", (50, 50), [poly(rotated(DOUBLE_ARROW, 45))], []),
        ("resizenesw", (50, 50), [poly(rotated(DOUBLE_ARROW, -45))], []),
        *[(f"resize{name}", (50, 50), [poly(rotated(SINGLE_ARROW, angle))], []) for name, angle in ONE_WAY],
        ("move", (50, 50), [poly(MOVE_ARROW, 1.0)], []),
        ("notallowed", (50, 50), NOT_ALLOWED, []),
        ("zoomin", (43, 43), *zoom_shapes(True)),
        ("zoomout", (43, 43), *zoom_shapes(False)),
    ]


BADGE_KINDS = ["help", "copy", "link", "contextmenu"]


def parts_svg(parts, fill, stroke, width, glyphs=(), glyph_color=None):
    """Outlines of every part first, then the fills, so overlapping parts read as one shape."""
    def rule(part):
        return ' fill-rule="evenodd"' if part.get("evenodd") else ""

    outlines = "".join(f'<path d="{p["d"]}"{rule(p)} fill="{stroke}" stroke="{stroke}" stroke-width="{width}" '
                       f'stroke-linejoin="round"/>' for p in parts)
    fills = "".join(f'<path d="{p["d"]}"{rule(p)} fill="{fill}"/>' for p in parts)
    lines_ = "".join(
        f'<path d="M{" L".join(f"{x:.2f},{y:.2f}" for x, y in g)}" fill="none" stroke="{glyph_color or stroke}" '
        f'stroke-width="3" stroke-linecap="round" stroke-linejoin="round"/>' for g in glyphs)
    return outlines + fills + lines_


def light_zoom(plus, outline, lens, halo):
    """A light lens with a dark handle and glyph, as the system draws it: a halo around the handle so it reads on dark
    backgrounds, the handle and the lens outline in the dark color, the lens fill over the handle's end, then the glyph."""
    handle, glass = zoom_shapes(plus)[0]
    glyphs = zoom_shapes(plus)[1]
    return svg(
        f'<path d="{handle["d"]}" fill="{halo}" stroke="{halo}" stroke-width="9" stroke-linejoin="round"/>'
        + "".join(f'<path d="{p["d"]}" fill="{outline}" stroke="{outline}" stroke-width="4" stroke-linejoin="round"/>'
                  for p in (handle, glass))
        + f'<path d="{glass["d"]}" fill="{lens}"/>'
        + parts_svg([], lens, outline, 4.0, glyphs)
    )


def more_kinds(fill, stroke, variant, arrow_body, width=OUTLINE, hotspot=ARROW_HOTSPOT, defs="", hand=None, open_hand=True,
               zoom=None):
    """The added kinds for one theme variant. arrow_body is the theme's pointer (SVG), drawn under each badge; hand is
    the (fill, stroke, width) of the open hand when it differs from the rest, as in Classic. Without open_hand the
    theme falls back to its closed hand."""
    out = [(kind, variant, hs, svg(parts_svg(parts, fill, stroke, 4.0, glyphs))) for kind, hs, parts, glyphs in shape_sprites()]
    if zoom is not None:
        # zoom = (outline, lens, halo): the Classic magnifier, light whatever the theme's other shapes are.
        out = [sprite for sprite in out if sprite[0] not in ("zoomin", "zoomout")]
        out += [("zoomin", variant, (43, 43), light_zoom(True, *zoom)), ("zoomout", variant, (43, 43), light_zoom(False, *zoom))]
    if open_hand:
        hand_fill, hand_stroke, hand_width = hand or (fill, stroke, width)
        out.append(("openhand", variant, (50, 50), svg(parts_svg(OPEN_HAND, hand_fill, hand_stroke, hand_width), defs=defs)))
    out += spinner_sprites(fill, stroke, variant, arrow_body, hotspot, defs)
    if arrow_body is not None:
        for kind in BADGE_KINDS:
            parts, glyphs = badge_shapes(kind)
            out.append((kind, variant, hotspot, svg(arrow_body + parts_svg(parts, fill, stroke, 4.0, glyphs), defs=defs)))
    return out


def pixel_shape(parts, glyphs, fill, stroke, cell=5.0, shadow=True):
    """The Pixel theme version of a shape: cells whose center is inside are fill (or outline color on a glyph line),
    and empty cells touching them on a side are outline."""
    n = int(100 / cell)
    centers = [[((i + 0.5) * cell, (j + 0.5) * cell) for i in range(n)] for j in range(n)]
    inside = [[any(p["inside"](x, y) for p in parts) for x, y in row] for row in centers]
    rows = []
    for j in range(n):
        row = ""
        for i in range(n):
            x, y = centers[j][i]
            if inside[j][i]:
                on_glyph = any(_polyline_distance(x, y, g) <= cell * 0.55 for g in glyphs if len(g) > 1)
                row += "X" if on_glyph else "."
            elif any(0 <= j + dj < n and 0 <= i + di < n and inside[j + dj][i + di]
                     for dj, di in ((1, 0), (-1, 0), (0, 1), (0, -1))):
                row += "X"
            else:
                row += " "
        rows.append(row)
    return pixels(rows, (0, 0), fill, stroke, cell, shadow=shadow)


def pixel_more_kinds(fill, stroke, variant):
    out = [(kind, variant, hs, pixel_shape(parts, glyphs, fill, stroke)) for kind, hs, parts, glyphs in shape_sprites()]
    out.append(("openhand", variant, (50, 50), pixels(PIXEL_OPEN_HAND, (13, 13), fill, stroke)))
    return out + pixel_spinner_sprites(fill, stroke, variant)


def write_theme(theme, sprites):
    folder = ROOT / "sets" / theme
    folder.mkdir(parents=True, exist_ok=True)
    for kind, variant, hotspot, content in sprites:
        (folder / f"{kind}-{variant}__{hotspot[0]}-{hotspot[1]}.svg").write_text(content)


def generate_cursors():
    # Classic: a dark arrow, I-beam and cross, with light hands so a link hover reads as a change of state.
    dark, light = companions(BLACK, LIGHT, 1), companions(LIGHT, BLACK, 1, 5.0)
    write_theme("classic", [
        ("pointer", 1, ARROW_HOTSPOT, svg(solid(CLASSIC_ARROW, BLACK, LIGHT, 9.5))),
        *[sprite for sprite in light if sprite[0] in ("pointinghand", "closedhand")],
        *[sprite for sprite in dark if sprite[0] in ("ibeamstroke", "cross")],
        *more_kinds(BLACK, LIGHT, 1, solid(CLASSIC_ARROW, BLACK, LIGHT, 9.5), hand=(LIGHT, BLACK, 5.0),
                    zoom=(BLACK, LIGHT, LIGHT)),
    ])
    write_theme("classic-dark", [
        ("pointer", 1, ARROW_HOTSPOT, svg(solid(CLASSIC_ARROW, BLACK, LIGHT, 9.5))),
        *companions(BLACK, LIGHT, 1),
        *more_kinds(BLACK, LIGHT, 1, solid(CLASSIC_ARROW, BLACK, LIGHT, 9.5)),
    ])
    write_theme("classic-light", [
        ("pointer", 1, ARROW_HOTSPOT, svg(solid(CLASSIC_ARROW, LIGHT, BLACK, 3.4))),
        *companions(LIGHT, BLACK, 1, 5.0),
        *more_kinds(LIGHT, BLACK, 1, solid(CLASSIC_ARROW, LIGHT, BLACK, 3.4), width=5.0, zoom=(BLACK, LIGHT, LIGHT)),
    ])

    # Every pointer variant gets hands and bars in its own colors.
    rounded = [(1, DARK, LIGHT), (2, LIGHT, SOFT_DARK), (3, PURPLE, LIGHT), (4, BLUE, LIGHT)]
    write_theme("rounded", [
        sprite
        for variant, fill, stroke in rounded
        for sprite in [("pointer", variant, ARROW_HOTSPOT, svg(solid(ROUNDED_ARROW, fill, stroke))), *companions(fill, stroke, variant),
                       *more_kinds(fill, stroke, variant, solid(ROUNDED_ARROW, fill, stroke))]
    ])

    darts = [(1, DARK, LIGHT), (2, LIGHT, SOFT_DARK)]
    write_theme("dart", [
        sprite
        for variant, fill, stroke in darts
        for sprite in [("pointer", variant, DART_HOTSPOT, svg(solid(DART, fill, stroke))), *companions(fill, stroke, variant),
                       *more_kinds(fill, stroke, variant, solid(DART, fill, stroke), hotspot=DART_HOTSPOT)]
    ])

    def color_dart(variant, stops):
        return [
            ("pointer", variant, DART_HOTSPOT, gradient_sprite(DART, stops)),
            ("pointinghand", variant, HAND_HOTSPOT, gradient_sprite(HAND, stops, details=lines(HAND_LINES, LIGHT))),
            ("closedhand", variant, FIST_HOTSPOT, gradient_sprite(FIST, stops, details=lines(FIST_LINES, LIGHT))),
            ("ibeamstroke", variant, (50, 50), svg(solid(IBEAM, stops[1], LIGHT, 4.0))),
            ("cross", variant, (50, 50), svg(solid(CROSS, stops[1], LIGHT, 4.0))),
            *more_kinds(stops[1], LIGHT, variant, solid(DART, "url(#g)", LIGHT), hotspot=DART_HOTSPOT, defs=gradient(stops),
                        hand=("url(#g)", LIGHT, OUTLINE)),
        ]

    write_theme("dart-color", [
        *color_dart(1, ("#8b7bff", "#4f5ff5")),
        *color_dart(2, ("#45a6ff", "#1f66e8")),
        *color_dart(3, ("#ff8a5c", "#ee3f6d")),
        *color_dart(4, ("#3fd08f", "#0f9a78")),
    ])

    write_theme("outline", [
        ("pointer", 1, ARROW_HOTSPOT, svg(hollow(OUTLINE_ARROW, DARK, LIGHT))),
        *outline_companions(DARK, LIGHT, 1),
        *more_kinds(DARK, LIGHT, 1, hollow(OUTLINE_ARROW, DARK, LIGHT), open_hand=False),
        ("pointer", 2, ARROW_HOTSPOT, svg(hollow(OUTLINE_ARROW, LIGHT, DARK))),
        *outline_companions(LIGHT, DARK, 2),
        *more_kinds(LIGHT, DARK, 2, hollow(OUTLINE_ARROW, LIGHT, DARK), open_hand=False),
    ])

    # Ring and Touch stand in for every cursor shape, so they have pointer sprites only.
    write_theme("ring", [
        ("pointer", 1, (50, 50), ring(PURPLE, LIGHT)),
        ("pointer", 2, (50, 50), ring(BLUE, LIGHT)),
        ("pointer", 3, (50, 50), ring(CORAL, LIGHT)),
        ("pointer", 4, (50, 50), ring(GREEN, LIGHT)),
    ])

    # Pixel has no badges: an arrow with a badge falls back to its plain arrow. Progress has its own (pixel_spinner_sprites).
    write_theme("pixel", [*pixel_set(DARK, LIGHT, 1), *pixel_more_kinds(DARK, LIGHT, 1),
                          *pixel_set(LIGHT, DARK, 2), *pixel_more_kinds(LIGHT, DARK, 2)])

    write_theme("touch", [
        ("pointer", 1, (50, 50), touch("#28282e", 0.55, LIGHT, 0.9)),
        ("pointer", 2, (50, 50), touch(LIGHT, 0.65, "#141418", 0.55)),
    ])


if __name__ == "__main__":
    # Only the themes are generated. The click sounds are recordings (tools/prepare_click_sounds.py) and stay.
    if (ROOT / "sets").exists():
        shutil.rmtree(ROOT / "sets")
    generate_cursors()
    print(f"Wrote {sum(1 for _ in (ROOT / 'sets').rglob('*.*'))} files to {ROOT / 'sets'}")
