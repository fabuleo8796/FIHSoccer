"""The team kit: Fabuleo's own jersey design, drawn on Flippy's cover UV layout (no game art in it).

Run with Blender's Python (it has numpy):
  blender -b --factory-startup --python tools/gen_kit.py -- [--preview <cover.png>]

Writes src/Resources/team_kit.png (1024 x 1024), an encoded layer the mod recolours per team:
  R = how much team colour, G = how much white, B = how much gold (R+G+B = brightness),
  A = 255 the kit, 0 the player's own skin, 128 the keypad (the skin's dark key holes stay, the rest is the kit).
With --preview, also writes _private/kit/kit_red.png and kit_blue.png: the kit over that cover, as the game will show it.
"""
import os, sys
import numpy as np

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
N = 1024
RED = np.array([1.0, 0.16, 0.2])
BLUE = np.array([0.15, 0.45, 1.0])
WHITE = np.array([1.0, 1.0, 1.0])
GOLD = np.array([1.0, 0.78, 0.25])

# pixel centres in UV fractions, image space (x right, y down from the top of the texture)
ys, xs = (np.mgrid[0:N, 0:N] + 0.5) / N
PX = 1.0 / N


def cover(d):
    """Signed distance (negative inside) to a 0..1 coverage with a one-pixel soft edge."""
    return np.clip(0.5 - d / PX, 0.0, 1.0)


def rrect(x0, y0, x1, y1, r=0.0):
    cx, cy, hx, hy = (x0 + x1) / 2, (y0 + y1) / 2, (x1 - x0) / 2 - r, (y1 - y0) / 2 - r
    qx, qy = np.abs(xs - cx) - hx, np.abs(ys - cy) - hy
    out = np.hypot(np.maximum(qx, 0), np.maximum(qy, 0))
    return out + np.minimum(np.maximum(qx, qy), 0) - r


def seg(ax, ay, bx, by, w):
    px, py, vx, vy = xs - ax, ys - ay, bx - ax, by - ay
    t = np.clip((px * vx + py * vy) / (vx * vx + vy * vy), 0, 1)
    return np.hypot(px - vx * t, py - vy * t) - w / 2


def star(cx, cy, r):
    a = np.arctan2(ys - cy, xs - cx) + np.pi / 2
    k = np.cos(np.pi / 5) / np.cos((a % (2 * np.pi / 5)) - np.pi / 5)
    rad = r * (0.5 + 0.5 * (np.cos(5 * a) * 0 + 1)) * (0.45 + 0.55 * np.abs(np.cos(2.5 * a)) ** 2.2)
    return np.hypot(xs - cx, ys - cy) - rad


def digit(ch, x0, y0, h):
    """A blocky sports number, h tall, stroke = h / 5."""
    w, s = h * 0.62, h * 0.2
    r = s * 0.35
    parts = []
    if ch == "1":
        parts = [rrect(x0 + w * 0.42, y0, x0 + w * 0.42 + s, y0 + h, r),
                 seg(x0 + w * 0.42 + s * 0.5, y0 + s * 0.5, x0 + w * 0.12, y0 + s * 1.6, s * 0.95)]
    elif ch == "0":
        outer = rrect(x0, y0, x0 + w, y0 + h, s * 1.1)
        inner = rrect(x0 + s, y0 + s, x0 + w - s, y0 + h - s, s * 0.25)
        parts = [np.maximum(outer, -inner)]
    d = parts[0]
    for p in parts[1:]:
        d = np.minimum(d, p)
    return d


def build():
    team = np.zeros((N, N))   # team colour amount (also its shade)
    white = np.zeros((N, N))
    gold = np.zeros((N, N))
    alpha = np.zeros((N, N))

    def paint(cov, t=0.0, wh=0.0, go=0.0):
        nonlocal team, white, gold
        k = cov
        team = team * (1 - k) + t * k
        white = white * (1 - k) + wh * k
        gold = gold * (1 - k) + go * k

    # ---- neutral parts (on a patterned skin they'd keep its pattern): plain light keys, grey trim, a dark camera strip.
    # Encoded as team 0 + white (light grey = white * 0.9) or a little white (dark grey).
    keys = cover(rrect(0.0, 0.655, 0.245, 1.0))
    alpha = np.maximum(alpha, keys)
    paint(keys, 0.0, 0.9)
    trim = cover(rrect(0.245, 0.6, 0.452, 1.0))
    alpha = np.maximum(alpha, trim)
    paint(trim, 0.0, 0.62)
    cam = cover(rrect(0.735, 0.0, 1.0, 0.362))
    alpha = np.maximum(alpha, cam)
    paint(cam, 0.0, 0.17)

    # ---- the sides and edges (long strips on the left, the middle column, the top strips): team colour, a white stripe
    for x0, y0, x1, y1, shade in [(0.0, 0.0, 0.258, 0.662, 0.92), (0.262, 0.0, 0.448, 0.6, 0.82), (0.39, 0.0, 0.735, 0.272, 0.82)]:
        c = cover(rrect(x0, y0, x1, y1))
        alpha = np.maximum(alpha, c)
        paint(c, shade * (0.93 + 0.07 * (1 - ys)))
    for x in (0.036, 0.137, 0.229):
        c = cover(rrect(x - 0.009, 0.0, x + 0.009, 0.662)) * (ys < 0.662)
        paint(c, 0.0, 1.0)
        for e in (-0.014, 0.014):
            paint(cover(rrect(x + e - 0.0025, 0.0, x + e + 0.0025, 0.662)) * (ys < 0.662), 0.0, 0.0, 1.0)

    # ---- the raised plate on the back (a thin strip between the back and the front): team colour
    c = cover(rrect(0.716, 0.272, 0.742, 0.997))
    alpha = np.maximum(alpha, c)
    paint(c, 0.9)

    # ---- the back: the jersey's back, tone-on-tone diagonal pinstripes, a gold star and a big 10
    back = rrect(0.448, 0.272, 0.724, 0.997, 0.045)
    c = cover(back)
    alpha = np.maximum(alpha, c)
    bevel = np.clip(-back / 0.02, 0, 1) ** 0.6           # darker towards the rim
    stripes = 0.955 + 0.045 * (np.sin((xs + ys) * 2 * np.pi / 0.03) > 0)
    paint(c, (0.72 + 0.28 * bevel) * stripes * (1.0 - 0.12 * (ys - 0.272)))
    paint(cover(np.abs(back + 0.012) - 0.0035) * c, 0.0, 1.0)     # a white piping round the back
    paint(cover(star(0.586, 0.395, 0.03)), 0.0, 0.0, 1.0)
    h = 0.145
    num_y = 0.65
    dig = np.minimum(digit("1", 0.586 - h * 0.62 - 0.012, num_y, h), digit("0", 0.586 + 0.012, num_y, h))
    paint(cover(dig - 0.007), 0.35)                                  # the dark outline
    paint(cover(dig), 0.0, 1.0)

    # ---- the front: team colour, a white V collar over the screen; the screen stays, the keypad keeps its holes
    front = rrect(0.737, 0.364, 0.995, 0.997, 0.04)
    c = cover(front)
    alpha = np.maximum(alpha, c)
    bevel = np.clip(-front / 0.02, 0, 1) ** 0.6
    paint(c, 0.78 + 0.22 * bevel)
    collar = np.minimum(seg(0.748, 0.378, 0.866, 0.447, 0.014), seg(0.984, 0.378, 0.866, 0.447, 0.014))
    collar = np.minimum(collar, rrect(0.742, 0.368, 0.99, 0.381))
    paint(cover(collar) * c, 0.0, 1.0)
    paint(cover(np.minimum(seg(0.758, 0.392, 0.866, 0.457, 0.004), seg(0.974, 0.392, 0.866, 0.457, 0.004))) * c, 0.0, 0.0, 1.0)
    # under the screen glass and the keys (separate meshes on top): a dark frame
    paint(cover(rrect(0.762, 0.449, 0.978, 0.648, 0.016)) * c, 0.0, 0.1)
    return team, white, gold, alpha


def save_png(path, rgba):
    """rgba: image space float 0..1 (rows top-down); Blender's images go bottom-up."""
    import bpy
    h, w = rgba.shape[:2]
    img = bpy.data.images.new(os.path.basename(path), w, h, alpha=True)
    img.pixels.foreach_set(np.ascontiguousarray(rgba[::-1]).astype(np.float32).ravel())
    img.filepath_raw = path
    img.file_format = "PNG"
    img.save()
    bpy.data.images.remove(img)


def load_png(path):
    import bpy
    img = bpy.data.images.load(path)
    a = np.empty(img.size[0] * img.size[1] * 4, dtype=np.float32)
    img.pixels.foreach_get(a)
    out = a.reshape(img.size[1], img.size[0], 4)[::-1]
    bpy.data.images.remove(img)
    return out


def compose(base, layer, colour):
    """What the mod does: the kit over the player's cover (base, any size: sampled at the layer's resolution)."""
    n = base.shape[0]
    idx = (np.arange(n) * N // n)
    L = layer[idx][:, idx]
    col = L[..., 0:1] * colour + L[..., 1:2] * WHITE + L[..., 2:3] * GOLD
    a = L[..., 3:4]
    lum = base[..., :3] @ np.array([0.3, 0.59, 0.11])
    keep_dark = (np.abs(a - 128 / 255) < 0.01)[..., 0] & (lum < 0.16)
    k = np.where(np.abs(a - 128 / 255) < 0.01, 1.0, a)
    k[keep_dark] = 0
    out = base.copy()
    out[..., :3] = base[..., :3] * (1 - k) + col * k
    return out


def main():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    team, white, gold, alpha = build()
    layer = np.stack([team, white, gold, alpha], -1)
    q = np.round(layer * 255) / 255
    out = os.path.join(ROOT, "src", "Resources", "team_kit.png")
    save_png(out, q)
    print("kit:", out, os.path.getsize(out), "bytes")
    if "--preview" in argv:
        base = load_png(argv[argv.index("--preview") + 1])
        d = os.path.join(ROOT, "_private", "kit")
        os.makedirs(d, exist_ok=True)
        for name, c in (("red", RED), ("blue", BLUE)):
            p = os.path.join(d, f"kit_{name}.png")
            save_png(p, compose(base, q, c))
            print("preview:", p)


main()
