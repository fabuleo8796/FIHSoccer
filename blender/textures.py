"""FIH Soccer textures, made procedurally inside Blender (numpy noise; text rasterised from the Geist font's real glyph
geometry with a BVH). All arrays are sRGB values, bottom row first (Blender's and Unity's order).

    grass.jpg     512 x 256, tiles 8 x 4 m: a light and a dark mowed stripe, blades, clumps, specks
    rock.jpg      512 x 512, tiles 6 m: the island's rock, with cracks
    soil.jpg      256 x 256, tiles 3 m: layered soil with pebbles
    led.png       1024 x 512: four LED-board messages (FIH SOCCER, GOAL!, FIRE SHOT, KICKOFF), 128 x 16 LEDs each
    led_mask.png  128 x 64: the same, one pixel per LED (its colour, black when off). This is what goes into the
                  models; the mod draws led.png from it at load time (Fx.LedFromMask), the same dots and glow
    ball_logo.png 256 x 256: the FIH SOCCER print on two of the ball's hexagons
    fx_atlas.png  256 x 256 (4 x 4 cells of 64): dot, flame, spark, puff, ring, confetti, ember, streak, grass blade
    fx_trail.png  256 x 128: the ball's trail (top half fire, bottom half air), tiles along its length
"""
import math
import os

import bpy
import numpy as np
from mathutils import Vector
from mathutils.bvhtree import BVHTree

F = np.float32


def smooth(e0, e1, x):
    t = np.clip((x - e0) / (e1 - e0), 0, 1)
    return t * t * (3 - 2 * t)


def pnoise(w, h, cx, cy, seed):
    """Periodic value noise: cx x cy lattice cells across the w x h image (tiles seamlessly)."""
    g = np.random.default_rng(seed).random((cy, cx)).astype(F)

    def axis(n, c):
        x = np.arange(n, dtype=F) * c / n
        i0 = np.floor(x).astype(np.int64)
        f = x - i0
        return i0 % c, (i0 + 1) % c, f * f * (3 - 2 * f)

    x0, x1, fx = axis(w, cx)
    y0, y1, fy = axis(h, cy)
    a, b = g[np.ix_(y0, x0)], g[np.ix_(y0, x1)]
    c, d = g[np.ix_(y1, x0)], g[np.ix_(y1, x1)]
    fx, fy = fx[None, :], fy[:, None]
    return (a * (1 - fx) + b * fx) * (1 - fy) + (c * (1 - fx) + d * fx) * fy


def fbm(w, h, cx, cy, octaves, seed, gain=0.5):
    s = np.zeros((h, w), F)
    amp, tot = 1.0, 0.0
    for o in range(octaves):
        s += amp * pnoise(w, h, cx * 2 ** o, cy * 2 ** o, seed + o * 13)
        tot += amp
        amp *= gain
    return s / tot


def norm01(a):
    return (a - a.min()) / max(1e-6, a.max() - a.min())


def save(arr, path, fmt, quality=88):
    h, w = arr.shape[:2]
    rgba = np.ones((h, w, 4), F)
    rgba[..., :arr.shape[2]] = np.clip(arr, 0, 1)
    img = bpy.data.images.new(os.path.basename(path), w, h, alpha=arr.shape[2] == 4)
    img.pixels.foreach_set(rgba.ravel())
    img.filepath_raw = path
    img.file_format = fmt
    try:
        img.save(quality=quality)
    except TypeError:
        img.save()
    bpy.data.images.remove(img)
    print(f"[tex] {os.path.basename(path)} {w}x{h} {os.path.getsize(path) // 1024} KB")


# ---------------------------------------------------------------- surfaces


def grass():
    w, h = 512, 256  # 8 x 4 m: u 0..0.5 the light stripe, 0.5..1 the dark one
    patches = fbm(w, h, 8, 4, 4, 1)
    grain = pnoise(w, h, 192, 96, 2)
    along = pnoise(w, h, 256, 32, 3)          # blades lying along the stripe ...
    across = pnoise(w, h, 64, 128, 4)         # ... and across it
    u = (np.arange(w, dtype=F) + 0.5) / w
    light = (smooth(0.0, 0.006, u) * (1 - smooth(0.494, 0.506, u)) + smooth(0.994, 1.0, u))[None, :]
    blades = light * along + (1 - light) * across  # the mower lays the two stripes different ways
    v = norm01(0.45 * patches + 0.25 * grain + 0.30 * blades)
    lum = 0.8 + 0.34 * (v - 0.5)
    specks = smooth(0.88, 0.95, pnoise(w, h, 128, 64, 5)) * smooth(0.6, 0.8, grain)
    lum *= 1 - 0.22 * specks
    g_light, g_dark = np.array([0.20, 0.66, 0.20], F), np.array([0.15, 0.52, 0.16], F)
    base = light[..., None] * g_light + (1 - light[..., None]) * g_dark
    tint = (patches - 0.5)[..., None] * np.array([0.10, 0.02, -0.12], F)  # dry yellowish and lush patches
    return np.clip(base * lum[..., None] + tint * 0.5, 0, 1)


def rock():
    n = 512
    body = fbm(n, n, 4, 4, 6, 20)
    strata = 0.5 + 0.5 * np.sin(2 * math.pi * ((np.arange(n, dtype=F) / n)[:, None] * 5 + 0.7 * fbm(n, n, 3, 3, 3, 21)))
    ridge = 1 - np.abs(2 * fbm(n, n, 3, 3, 3, 30) - 1)
    cracks = smooth(0.94, 0.995, ridge)
    grain = pnoise(n, n, 160, 160, 31)
    lum = 0.7 + 0.32 * (body - 0.5) + 0.12 * (strata - 0.5) + 0.10 * (grain - 0.5)
    lum *= 1 - 0.25 * cracks
    moss = smooth(0.66, 0.78, fbm(n, n, 3, 3, 4, 40)) * 0.3
    col = np.stack([lum * 0.74, lum * 0.64, lum * 0.55], -1)  # warm sandstone
    col = col * (1 - moss[..., None]) + np.stack([lum * 0.36, lum * 0.50, lum * 0.25], -1) * moss[..., None]
    return np.clip(col, 0, 1)


def soil():
    n = 256
    warp = fbm(n, n, 3, 3, 4, 50)
    y = (np.arange(n, dtype=F) / n)[:, None]
    bands = 0.5 + 0.5 * np.sin(2 * math.pi * (y * 6 + 0.9 * warp))
    grain = pnoise(n, n, 96, 96, 51)
    lum = 0.62 + 0.22 * bands + 0.14 * (grain - 0.5)
    pebbles = smooth(0.80, 0.86, pnoise(n, n, 40, 40, 52))
    col = np.stack([lum * 0.50, lum * 0.34, lum * 0.22], -1)
    col = col * (1 - pebbles[..., None]) + np.array([0.62, 0.56, 0.5], F) * pebbles[..., None]
    return np.clip(col, 0, 1)


# ---------------------------------------------------------------- text from the font's geometry


def glyphs(font, body):
    """The text's filled outline as a BVH (in its own units, centred) and its bounds."""
    cu = bpy.data.curves.new("raster", 'FONT')
    cu.body = body
    if font:
        cu.font = font
    cu.align_x = 'CENTER'
    cu.align_y = 'CENTER'
    cu.resolution_u = 6
    ob = bpy.data.objects.new("raster", cu)
    bpy.context.scene.collection.objects.link(ob)
    dg = bpy.context.evaluated_depsgraph_get()
    me = bpy.data.meshes.new_from_object(ob.evaluated_get(dg))
    bpy.data.objects.remove(ob)
    bpy.data.curves.remove(cu)
    verts = [v.co.copy() for v in me.vertices]
    polys = [tuple(p.vertices) for p in me.polygons]
    bpy.data.meshes.remove(me)
    xs = [v.x for v in verts]
    ys = [v.y for v in verts]
    return BVHTree.FromPolygons(verts, polys), (min(xs), max(xs), min(ys), max(ys))


def inside(bvh, x, y):
    hit = bvh.ray_cast(Vector((x, y, 1.0)), Vector((0, 0, -1.0)), 2.0)
    return hit[0] is not None


def coverage(bvh, xs, ys, ss=2):
    """Fraction of each cell (centres xs, ys; cell size from their spacing) inside the glyphs."""
    dx = (xs[1] - xs[0]) if len(xs) > 1 else 1.0
    dy = (ys[1] - ys[0]) if len(ys) > 1 else 1.0
    out = np.zeros((len(ys), len(xs)), F)
    offs = [(i + 0.5) / ss - 0.5 for i in range(ss)]
    for j, y in enumerate(ys):
        for i, x in enumerate(xs):
            c = 0
            for oy in offs:
                for ox in offs:
                    c += inside(bvh, x + ox * dx, y + oy * dy)
            out[j, i] = c / (ss * ss)
    return out


# ---------------------------------------------------------------- LED boards


LED_COLS, LED_ROWS, LED_PX = 128, 16, 8


def led_row(font, body, cap_leds=11):
    bvh, (x0, x1, y0, y1) = glyphs(font, body)
    pitch = (y1 - y0) / cap_leds
    cx, cy = (x0 + x1) / 2, (y0 + y1) / 2
    xs = [cx + (i - (LED_COLS - 1) / 2) * pitch for i in range(LED_COLS)]
    ys = [cy + (j - (LED_ROWS - 1) / 2) * pitch for j in range(LED_ROWS)]
    return coverage(bvh, xs, ys) >= 0.5  # [row bottom-up, col]


def led(font):
    rows = []  # top of the image first: FIH SOCCER, GOAL!, FIRE SHOT, KICKOFF
    on = led_row(font, "FIH SOCCER")
    colour = np.zeros((LED_ROWS, LED_COLS, 3), F)
    used = np.where(on.any(0))[0]
    cols_on = on.any(0)
    split = used[0]
    for c in range(used[0], used[-1]):  # the gap between FIH and SOCCER: the first run of 3+ dark columns
        if not cols_on[c:c + 3].any():
            split = c
            break
    colour[:, :split] = (1.0, 0.2, 0.28)
    colour[:, split:] = (0.2, 1.0, 0.4)
    for j in range(LED_ROWS):  # a white diamond where the tiles meet
        for i in (-3, -2, -1, 0, 1, 2):
            if abs(i + 0.5) + abs(j - 7.5) <= 3.0:
                on[j, i % LED_COLS] = True
                colour[j, i % LED_COLS] = (1, 1, 1)
    rows.append((on, colour))
    on = led_row(font, "GOAL!", 12)
    rows.append((on, np.ones((LED_ROWS, LED_COLS, 3), F)))
    on = led_row(font, "FIRE SHOT")
    grad = np.linspace(0, 1, LED_ROWS, dtype=F)[:, None, None]  # bottom red-orange, top yellow
    rows.append((on, (1 - grad) * np.array([1.0, 0.25, 0.05], F) + grad * np.array([1.0, 0.92, 0.35], F) + np.zeros((1, LED_COLS, 1), F)))
    on = led_row(font, "KICKOFF")
    rows.append((on, np.zeros((LED_ROWS, LED_COLS, 3), F) + np.array([0.3, 1.0, 0.5], F)))

    global LED_MASK
    LED_MASK = np.zeros((LED_ROWS * 4, LED_COLS, 3), F)
    for k, (on, colour) in enumerate(rows):
        y0 = LED_ROWS * 4 - (k + 1) * LED_ROWS  # bottom-first, message 0 at the top (as in led.png)
        LED_MASK[y0:y0 + LED_ROWS] = on[..., None] * colour
    W, H = LED_COLS * LED_PX, LED_ROWS * LED_PX * 4
    img = np.zeros((H, W, 3), F) + np.array([0.012, 0.016, 0.03], F)
    X = np.arange(W)
    Y = np.arange(LED_ROWS * LED_PX)
    dx = (X % LED_PX) - (LED_PX - 1) / 2
    dy = (Y % LED_PX) - (LED_PX - 1) / 2
    d = np.sqrt(dx[None, :] ** 2 + dy[:, None] ** 2)
    dot_on = np.clip(3.4 - d, 0, 1)[..., None]
    dot_off = np.clip(2.7 - d, 0, 1)[..., None]
    hot = np.clip(1.6 - d, 0, 1)[..., None]
    for k, (on, colour) in enumerate(rows):
        lit = np.repeat(np.repeat(on, LED_PX, 0), LED_PX, 1)[..., None].astype(F)
        col = np.repeat(np.repeat(colour, LED_PX, 0), LED_PX, 1)
        band = dot_on * lit * col + hot * lit * 0.45 + dot_off * (1 - lit) * np.array([0.055, 0.06, 0.08], F)
        # the glow around lit LEDs: a box blur of the lit colours
        glow = lit * col
        for axis in (0, 1):
            acc = np.zeros_like(glow)
            for s in range(-6, 7):
                acc += np.roll(glow, s, axis=axis)
            glow = acc / 13
        band = band + glow * 0.28
        band[:2] = img[0, 0]
        band[-2:] = img[0, 0]  # dark rows between messages (no bleeding when the row switches)
        y0 = H - (k + 1) * LED_ROWS * LED_PX  # bottom-first: message 0 at the top
        img[y0:y0 + LED_ROWS * LED_PX] = np.maximum(img[y0:y0 + LED_ROWS * LED_PX], band)
    return img


def ball_logo(font):
    n = 256
    xs_unit = [(i + 0.5) / n for i in range(n)]
    img = np.zeros((n, n, 3), F) + np.array([0.96, 0.96, 0.97], F)
    for body, colour, height, cy in (("FIH", (1.0, 0.2, 0.28), 0.25, 0.56), ("SOCCER", (0.12, 0.75, 0.32), 0.075, 0.355)):
        bvh, (x0, x1, y0, y1) = glyphs(font, body)
        scale = (y1 - y0) / height  # glyph units per texture unit
        mx, my = (x0 + x1) / 2, (y0 + y1) / 2
        xs = [mx + (u - 0.5) * scale for u in xs_unit]
        ys = [my + (v - cy) * scale for v in xs_unit]
        cov = coverage(bvh, xs, ys)[..., None]
        img = img * (1 - cov) + np.array(colour, F) * cov
    # a thin ring in the logo's two colours, like a stamp
    u = (np.arange(n, dtype=F) + 0.5) / n - 0.5
    r = np.sqrt(u[None, :] ** 2 + u[:, None] ** 2)
    ring = np.clip(1 - np.abs(r - 0.33) * n / 2.2, 0, 1)[..., None]
    ang = np.arctan2(u[:, None], u[None, :])[..., None]
    rc = np.where(ang > 0, np.array([1.0, 0.2, 0.28], F), np.array([0.12, 0.75, 0.32], F))
    return img * (1 - ring) + rc * ring


# ---------------------------------------------------------------- effects


def fx_atlas():
    n, c = 256, 64
    out = np.zeros((n, n, 4), F)
    out[..., :3] = 1.0
    u = ((np.arange(c, dtype=F) + 0.5) / c) * 2 - 1
    U, V = np.meshgrid(u, u)  # V up (bottom-first rows)
    R = np.sqrt(U * U + V * V)
    turb = pnoise(c, c, 6, 6, 70) - 0.5
    turb2 = pnoise(c, c, 12, 12, 71) - 0.5
    cells = {}
    cells[0] = np.clip(1 - R, 0, 1) ** 2                                              # dot
    wid = 0.6 * np.clip((1 - V) * 0.5, 0, 1) ** 0.7 * (1 + 0.25 * turb2)
    cells[1] = (np.clip(1 - np.abs(U + 0.18 * turb * (1 - V)) / np.maximum(0.02, wid), 0, 1)
                * np.clip((1 - V) * 2.2, 0, 1) * np.clip((V + 1) * 3, 0, 1)) ** 0.8          # flame tongue
    ang = np.arctan2(V, U)
    star = 0.16 + 0.84 * np.abs(np.cos(ang * 2)) ** 14
    cells[2] = np.clip(1 - R / star, 0, 1) ** 1.6 + 0.6 * np.clip(1 - R * 3, 0, 1) ** 2  # spark
    cells[3] = (np.clip(1 - R * (1 + 0.5 * turb), 0, 1) * (0.7 + 0.6 * turb2)) ** 1.5   # puff
    streaks = 0.75 + 0.25 * np.cos(ang * 23 + 3 * turb)
    cells[4] = np.clip(1 - np.abs(R - 0.8) * 10, 0, 1) * streaks + 0.12 * smooth(0.82, 0.3, R) * smooth(0.2, 0.6, R)  # ring
    rect = np.maximum(np.abs(U) / 0.5, np.abs(V) / 0.28)
    cells[5] = np.clip((1 - rect) * 12, 0, 1)                                         # confetti
    cells[6] = np.clip(1 - R, 0, 1) ** 4 + np.clip(1 - R * 4, 0, 1)                   # ember
    cells[7] = np.clip(1 - np.abs(U) * 9, 0, 1) * np.clip(1 - np.abs(V), 0, 1) ** 0.6  # streak
    bend = U - 0.25 * (V + 1) ** 2 * 0.5
    blade_w = 0.16 * np.clip((1 - V) / 2, 0, 1)
    cells[8] = np.clip(1 - np.abs(bend) / np.maximum(0.01, blade_w), 0, 1) * (V < 0.95)  # grass blade
    for k, a in cells.items():
        x0, y0 = (k % 4) * c, (k // 4) * c
        out[y0:y0 + c, x0:x0 + c, 3] = np.clip(a, 0, 1)
    return out


def fx_trail():
    w, h = 256, 128
    out = np.zeros((h, w, 4), F)
    half = h // 2
    vv = (np.arange(half, dtype=F) + 0.5) / half
    prof = np.clip(1 - np.abs(2 * vv - 1) ** 1.4, 0, 1)[:, None]
    flames = fbm(w, half, 8, 2, 4, 80)
    licks = fbm(w, half, 16, 3, 3, 81)
    # fire (top half): white-yellow core, orange, red edges, tongues breaking up the outline
    edge = np.abs(2 * vv - 1)[:, None]
    shape = np.clip(prof * (0.55 + 0.9 * flames) - 0.25 * licks * edge, 0, 1)
    core = np.clip(1 - edge * 1.6, 0, 1)
    col = (core[..., None] * np.array([1.0, 0.96, 0.75], F)
           + (1 - core[..., None]) * (np.array([1.0, 0.42, 0.08], F) * (1 - edge[..., None] * 0.5)))
    out[half:, :, :3] = col
    out[half:, :, 3] = shape
    # air (bottom half): soft white wisps
    wisps = fbm(w, half, 6, 2, 4, 82)
    out[:half, :, :3] = 1.0
    out[:half, :, 3] = np.clip(prof ** 1.5 * (0.25 + 0.9 * smooth(0.35, 0.8, wisps)), 0, 1)
    return out


def sky():
    """The home screen's sky, by elevation: v 0 straight down, 0.5 the horizon, 1 straight up."""
    h = 256
    v = (np.arange(h, dtype=F) + 0.5) / h
    e = (v - 0.5) * 180.0  # degrees
    below, horizon = np.array([0.36, 0.52, 0.84], F), np.array([0.58, 0.78, 1.0], F)
    mid, zenith = np.array([0.30, 0.54, 0.98], F), np.array([0.09, 0.22, 0.72], F)
    a = smooth(-25, 0, e)[:, None]
    b = smooth(0, 22, e)[:, None]
    c = smooth(22, 85, e)[:, None]
    col = below * (1 - a) + horizon * a
    col = col * (1 - b) + mid * b
    col = col * (1 - c) + zenith * c
    return np.repeat(col[:, None, :], 8, axis=1)


def make_all(font, models_dir, res_dir):
    tex = os.path.join(models_dir, "tex")
    os.makedirs(tex, exist_ok=True)
    paths = {
        "grass": os.path.join(tex, "grass.jpg"),
        "rock": os.path.join(tex, "rock.jpg"),
        "soil": os.path.join(tex, "soil.jpg"),
        "led": os.path.join(tex, "led.png"),
        "led_mask": os.path.join(tex, "led_mask.png"),
        "ball_logo": os.path.join(tex, "ball_logo.png"),
        "fx_atlas": os.path.join(res_dir, "fx_atlas.png"),
        "fx_trail": os.path.join(res_dir, "fx_trail.png"),
        "sky": os.path.join(tex, "sky.png"),
    }
    save(grass(), paths["grass"], 'JPEG', 86)
    save(rock(), paths["rock"], 'JPEG', 84)
    save(soil(), paths["soil"], 'JPEG', 84)
    save(led(font), paths["led"], 'PNG')
    save(LED_MASK, paths["led_mask"], 'PNG')
    save(ball_logo(font), paths["ball_logo"], 'PNG')
    save(fx_atlas(), paths["fx_atlas"], 'PNG')
    save(fx_trail(), paths["fx_trail"], 'PNG')
    save(sky(), paths["sky"], 'PNG')
    return paths
