"""FIH Soccer stadium (run from model.py, which passes its namespace).

    stadium.glb   the bowl round the pitch: a lower and an upper tier of real concrete steps (12 rows each), the
                  concourse between them with an LED ribbon, the back wall, a white facade with team-coloured ribs,
                  a roof ring on columns with a light strip along its inner edge and trusses under it, four floodlight
                  towers, two LED screens hanging from the roof behind the goals, the players' tunnel, two dugouts,
                  corner flags, the turf ring round the pitch, and a big floating rock under the whole thing
    fan.glb       one fan of the crowd: a phone (FIH style) with a screen face, four arm poses (down, up, waving with
                  one arm, clapping), and a stadium chair. The CPU players are the same phone, bigger. The mod places a few thousand of them on the steps (Stadium.cs: the
                  same seat layout as seats() below) and swaps poses and faces when they cheer
    fireshot.glb  the flame shell round a fire shot: an outer flame and a hot core, a teardrop with its tail along +Y
    fan.png       the crowd's texture: two faces (calm, cheering) and colour swatches (case, arms, trim, seat; 8 colour
                  rows), the right half a copy with the cheering face, so one texture offset swaps every face
    flame.jpg     the fire shell's flames in greys (the mod tints them): tongues of fire towards the tail

Axes as in model.py (Blender X = the pitch's length, Y = its width, Z up; the mod reads Unity = (bx, bz, by)).
The bowl is a rounded rectangle offset outwards: spine(k, f, d) gives the point at distance d out from the inner
ring on piece k (4 straights, 4 corner arcs) at fraction f. Stadium.cs has the same numbers.
"""
import math
import os
import random

import bmesh
import bpy
import numpy as np
from mathutils import Matrix, Vector

import textures

F = np.float32

# ---------------------------------------------------------------- the layout (Stadium.cs has the same numbers)

A0, B0, R0 = 31.0, 22.0, 7.0            # inner ring: half length, half width, corner radius
HXS, HYS = A0 - R0, B0 - R0             # the straights' half lengths: 24, 15
RD = 0.95                               # row depth
LOW_D, LOW_Z, LOW_N, LOW_H = 0.25, 1.2, 12, 0.48     # lower tier: first tread at d, its height, rows, rise
CON_Z = LOW_Z + LOW_N * LOW_H           # the concourse: 6.96
UP_D, UP_Z, UP_N, UP_H = 13.4, 9.0, 12, 0.62         # upper tier
BACK_D = UP_D + UP_N * RD               # 24.8
BACK_TOP = 18.6
FACADE_D = BACK_D + 0.6                 # 25.4
BOTTOM_Z = -4.0
SEAT_GAP = 0.9                          # seats along a row
AISLE = 0.6                             # half an aisle (at every piece's ends and in the middle of the straights)

PIECES = [
    ('s', (A0, -HYS), (A0, HYS), (1.0, 0.0)),        # 0 east (behind the blue goal)
    ('c', (HXS, HYS), 0.0),                          # 1
    ('s', (HXS, B0), (-HXS, B0), (0.0, 1.0)),        # 2 north
    ('c', (-HXS, HYS), 90.0),                        # 3
    ('s', (-A0, HYS), (-A0, -HYS), (-1.0, 0.0)),     # 4 west (behind the red goal)
    ('c', (-HXS, -HYS), 180.0),                      # 5
    ('s', (-HXS, -B0), (HXS, -B0), (0.0, -1.0)),     # 6 south (the tunnel and the dugouts)
    ('c', (HXS, -HYS), 270.0),                       # 7
]


def spine(k, f, d):
    p = PIECES[k]
    if p[0] == 's':
        (sx, sy), (ex, ey), (nx, ny) = p[1], p[2], p[3]
        return Vector((sx + (ex - sx) * f + nx * d, sy + (ey - sy) * f + ny * d)), Vector((nx, ny))
    (cx, cy), a0 = p[1], p[2]
    a = math.radians(a0 + 90.0 * f)
    n = Vector((math.cos(a), math.sin(a)))
    return Vector((cx, cy)) + n * (R0 + d), n


def piece_len(k, d):
    p = PIECES[k]
    if p[0] == 's':
        return (Vector(p[2]) - Vector(p[1])).length
    return math.pi / 2 * (R0 + d)


def ring_samples(corner_steps=8):
    """Round the ring once, from the middle of the east straight back to it (the last sample repeats the first)."""
    s = [(0, 0.5), (0, 1.0)]
    for k in (1, 3, 5, 7):
        s += [(k, i / corner_steps) for i in range(1, corner_steps + 1)]
        nxt = (k + 1) % 8
        s.append((nxt, 1.0) if nxt != 0 else (0, 0.5))
    return s


SAMPLES = ring_samples()


def rows():
    """Every row of seats: (tier, row, d of the seat, height of its tread)."""
    out = []
    for i in range(LOW_N):
        out.append((0, i, LOW_D + i * RD + 0.5, LOW_Z + i * LOW_H))
    for i in range(UP_N):
        out.append((1, i, UP_D + i * RD + 0.5, UP_Z + i * UP_H))
    return out


def seats():
    """Every seat: (x, y, z, inward x, inward y, tier, piece, fraction). Stadium.cs makes the same list."""
    out = []
    for tier, row, d, z in rows():
        for k in range(8):
            ln = piece_len(k, d)
            blocks = [(AISLE, ln / 2 - AISLE), (ln / 2 + AISLE, ln - AISLE)] if PIECES[k][0] == 's' else [(AISLE, ln - AISLE)]
            for a, b in blocks:
                n = int((b - a) // SEAT_GAP) + 1
                if b - a < 0.3:
                    continue
                start = a + ((b - a) - (n - 1) * SEAT_GAP) / 2
                for j in range(n):
                    f = (start + j * SEAT_GAP) / ln
                    p, nrm = spine(k, f, d)
                    out.append((p.x, p.y, z, -nrm.x, -nrm.y, tier, k, f))
    return out


# ---------------------------------------------------------------- textures


def fan_texture(path):
    """512 x 512, two halves (calm | cheering), 8 colour rows of 64 px (row 0 at the bottom; the mod picks a fan's row
    by shifting its UVs up). Each row: the screen with its face, tinted in the row's colour (64 px), then swatches of
    32 px: case, arms, trim, seat."""
    H, W = 512, 512
    img = np.zeros((H, W, 3), F) + np.array([0.07, 0.07, 0.09], F)
    cases = [(1.0, 0.16, 0.2), (0.62, 0.06, 0.1), (0.15, 0.45, 1.0), (0.06, 0.16, 0.48),
             (0.93, 0.93, 0.95), (0.1, 0.1, 0.12), (1.0, 0.82, 0.12), (0.2, 1.0, 0.4)]
    screens = [(1.0, 0.52, 0.55), (0.9, 0.42, 0.48), (0.5, 0.72, 1.0), (0.42, 0.55, 0.95),
               (0.86, 0.92, 1.0), (0.5, 0.55, 0.66), (1.0, 0.92, 0.55), (0.6, 1.0, 0.7)]
    arms = [(0.95, 0.95, 0.97), (0.95, 0.85, 0.85), (0.95, 0.95, 0.97), (0.85, 0.9, 1.0),
            (0.2, 0.2, 0.24), (0.9, 0.9, 0.92), (0.15, 0.15, 0.18), (0.12, 0.12, 0.14)]
    seats_c = [(0.8, 0.12, 0.16), (0.55, 0.06, 0.09), (0.12, 0.36, 0.85), (0.06, 0.14, 0.42),
               (0.86, 0.86, 0.88), (0.16, 0.17, 0.2), (0.95, 0.75, 0.1), (0.15, 0.75, 0.3)]
    # the face, drawn in the screen's real proportions (0.31 x 0.62 m): x, y in metres from the screen's centre
    yy, xx = np.mgrid[0:64, 0:64].astype(F)
    X = ((xx + 0.5) / 64 - 0.5) * 0.31
    Y = ((yy + 0.5) / 64 - 0.5) * 0.62
    ink_calm = np.zeros((64, 64), F)
    for ex in (-0.06, 0.06):
        ink_calm = np.maximum(ink_calm, np.clip((0.022 - np.hypot(X - ex, Y - 0.08)) * 400, 0, 1))
    rr = np.hypot(X, Y)
    ink_calm = np.maximum(ink_calm, np.clip((0.009 - np.abs(rr - 0.075)) * 400, 0, 1) * (Y < -0.02))
    ink_cheer = np.zeros((64, 64), F)
    for ex in (-0.06, 0.06):
        rr = np.hypot(X - ex, Y - 0.06)
        ink_cheer = np.maximum(ink_cheer, np.clip((0.009 - np.abs(rr - 0.03)) * 400, 0, 1) * (Y > 0.06))
    mouth = np.clip((0.06 - np.hypot(X, (Y + 0.06) * 0.8)) * 400, 0, 1) * (Y < -0.02)
    ink_cheer = np.maximum(ink_cheer, mouth)
    tongue = np.clip((0.028 - np.hypot(X, (Y + 0.1) * 1.2)) * 400, 0, 1) * mouth
    shade = (0.88 + 0.12 * (yy / 63))[..., None]
    for half in (0, 1):
        x0 = half * 256
        ink = ink_calm if half == 0 else ink_cheer
        for r in range(8):
            y = r * 64
            face = np.zeros((64, 64, 3), F) + np.array(screens[r], F)
            face = face * shade
            face = face * (1 - ink[..., None]) + np.array([0.06, 0.08, 0.14], F) * ink[..., None]
            if half == 1:
                face = face * (1 - tongue[..., None]) + np.array([1.0, 0.35, 0.4], F) * tongue[..., None]
            img[y:y + 64, x0:x0 + 64] = face
            img[y:y + 64, x0 + 64:x0 + 96] = cases[r]
            img[y:y + 64, x0 + 96:x0 + 128] = arms[r]
            img[y:y + 64, x0 + 128:x0 + 160] = (0.07, 0.07, 0.09)
            img[y:y + 64, x0 + 160:x0 + 192] = seats_c[r]
            img[y:y + 64, x0 + 192:x0 + 256] = cases[r]
    textures.save(img, path, 'PNG')


def flame_texture(path):
    """128 x 256 (u round the shell, v from its front to the tail tip): white hot at the front, then yellow, orange,
    red, with tongues of fire licking back; black is see-through (the shell is drawn additively)."""
    H, W = 256, 128
    n1 = textures.fbm(W, H, 8, 6, 4, 31)
    n2 = textures.fbm(W, H, 16, 10, 3, 32)
    tongue = textures.norm01(n1 * 0.7 + n2 * 0.3)
    v = (np.arange(H, dtype=F)[:, None] + 0.5) / H
    v = np.repeat(v, W, axis=1)
    base = np.clip(1.1 - v * 1.05, 0, 1) ** 0.9
    heat = np.clip(base - (1 - tongue) * (0.2 + 0.8 * v), 0, 1)
    # the front (round the ball) is see-through so the ball shows; the fire grows from the widest part (v ~ 0.2)
    heat = heat * np.clip((v - 0.06) / 0.16, 0, 1) ** 1.5 * 0.92
    heat = np.clip(heat, 0, 1)
    # white-hot greys: the mod tints them with the shot's colours (orange fire, blue, purple)
    img = np.repeat((heat ** 0.9)[..., None], 3, axis=2).astype(F)
    textures.save(img, path, 'JPEG', 88)


# ---------------------------------------------------------------- mesh helpers


class Rings:
    """Strips swept round the ring: each strip is two profile points (d, z), its own vertices (smooth along the
    ring, a hard edge to the next strip), its material, and the side its face looks to (nd out, nz up)."""

    def __init__(self, samples=SAMPLES):
        self.samples = samples
        self.v, self.f, self.m, self.uv = [], [], [], []

    def strip(self, p0, p1, mi, nd, nz, uvfn=None):
        base = len(self.v)
        cols = []
        for k, f in self.samples:
            for d, z in (p0, p1):
                xy, n = spine(k, f, d)
                self.v.append((xy.x, xy.y, z))
            cols.append(spine(k, f, (p0[0] + p1[0]) / 2))
        run = 0.0
        runs = [0.0]
        for i in range(1, len(cols)):
            run += (cols[i][0] - cols[i - 1][0]).length
            runs.append(run)
        for i in range(len(self.samples) - 1):
            a, b, c, e = base + 2 * i, base + 2 * i + 1, base + 2 * i + 3, base + 2 * i + 2
            quad = [a, e, c, b]
            pa, pe, pc = (Vector(self.v[q]) for q in (a, e, c))
            nrm = (pe - pa).cross(pc - pa)
            if nrm.length < 1e-9:
                nrm = (Vector(self.v[c]) - pa).cross(Vector(self.v[b]) - pa)
            n2 = cols[i][1]
            want = Vector((n2.x * nd, n2.y * nd, nz))
            if nrm.dot(want) < 0:
                quad = quad[::-1]
            self.f.append(quad)
            self.m.append(mi)
            if uvfn:
                self.uv.append([uvfn(runs[(q - base) // 2], (q - base) % 2 == 0) for q in quad])

    def obj(self, name, mats, coll, uv=False):
        me = bpy.data.meshes.new(name)
        me.from_pydata(self.v, [], self.f)
        for m in mats:
            me.materials.append(m)
        for p, mi in zip(me.polygons, self.m):
            p.material_index = mi
            p.use_smooth = True
        if uv:
            layer = me.uv_layers.new(name="UVMap")
            for p, uvs in zip(me.polygons, self.uv):
                for li, t in zip(p.loop_indices, uvs):
                    layer.data[li].uv = t
        me.update()
        ob = bpy.data.objects.new(name, me)
        coll.objects.link(ob)
        return ob


def ring_point(k, f, d, z):
    p, n = spine(k, f, d)
    return Vector((p.x, p.y, z)), Vector((n.x, n.y, 0.0))


def along(d, spacing, skip_ends=0.0):
    """Points spaced evenly round the ring at distance d: (piece, fraction)."""
    total = sum(piece_len(k, d) for k in range(8))
    n = max(4, int(round(total / spacing)))
    out = []
    for i in range(n):
        s = (i + 0.5) * total / n
        for k in range(8):
            ln = piece_len(k, d)
            if s <= ln:
                out.append((k, s / ln))
                break
            s -= ln
    return out


# ---------------------------------------------------------------- the stadium


def build(ns):
    Builder, M, mat, tex_mat, set_uvs, box_uv = ns["Builder"], ns["M"], ns["mat"], ns["tex_mat"], ns["set_uvs"], ns["box_uv"]
    coll = bpy.data.collections.new("stadium")
    bpy.context.scene.collection.children.link(coll)
    rnd = random.Random(5)

    mat("Concrete", (0.66, 0.66, 0.68), 0.92)
    mat("Riser", (0.45, 0.46, 0.49), 0.92)
    mat("Wall", (0.15, 0.16, 0.19), 0.7)
    mat("Facade", (0.9, 0.91, 0.93), 0.55)
    mat("Underside", (0.36, 0.37, 0.4), 0.95)
    mat("Turf", (0.12, 0.32, 0.14), 0.95)
    mat("RoofTop", (0.93, 0.94, 0.96), 0.35)
    mat("RoofUnder", (0.75, 0.77, 0.8), 0.6)
    mat("Steel", (0.5, 0.52, 0.56), 0.4)
    mat("Lamp", (1.0, 0.98, 0.9), 0.3, emit=True)
    mat("Flag", (1.0, 0.82, 0.1), 0.6)
    mat("Glass", (0.55, 0.75, 0.85), 0.15)
    for m in ("RoofTop", "Lamp", "Flag", "Turf"):
        M[m].shadow_method = 'NONE'

    # ---- the bowl: one strip per face of the cross-section, in order round it
    r = Rings()
    MI = {"Concrete": 0, "Riser": 1, "Wall": 2, "Facade": 3, "Underside": 4, "Turf": 5}
    mats = [M["Concrete"], M["Riser"], M["Wall"], M["Facade"], M["Underside"], M["Turf"]]
    r.strip((-2.2, -0.03), (0.0, -0.03), MI["Turf"], 0, 1)                    # turf ring round the slab
    r.strip((0.0, -1.2), (0.0, LOW_Z + 0.4), MI["Wall"], -1, 0)               # the front wall (faces the pitch)
    r.strip((0.0, LOW_Z + 0.4), (LOW_D, LOW_Z + 0.4), MI["Concrete"], 0, 1)   # its cap
    r.strip((LOW_D, LOW_Z + 0.4), (LOW_D, LOW_Z), MI["Wall"], 1, 0)           # its back, down to the first row
    for tier, (d0, z0, n, h) in enumerate(((LOW_D, LOW_Z, LOW_N, LOW_H), (UP_D, UP_Z, UP_N, UP_H))):
        for i in range(n):
            da, db, z = d0 + i * RD, d0 + (i + 1) * RD, z0 + i * h
            r.strip((da, z), (db, z), MI["Concrete"], 0, 1)                   # tread
            ztop = z + h if i < n - 1 else (CON_Z if tier == 0 else BACK_TOP)
            mi = MI["Riser"] if (i < n - 1 or tier == 0) else MI["Wall"]
            r.strip((db, z), (db, ztop), mi, -1, 0)                           # riser (the last: up to the concourse / back wall)
        if tier == 0:
            r.strip((d0 + n * RD, CON_Z), (UP_D, CON_Z), MI["Concrete"], 0, 1)    # concourse
            r.strip((UP_D, CON_Z), (UP_D, UP_Z), MI["Wall"], -1, 0)               # fascia (the LED ribbon goes on it)
    r.strip((BACK_D, BACK_TOP), (FACADE_D, BACK_TOP), MI["Concrete"], 0, 1)   # back wall cap
    r.strip((FACADE_D, BACK_TOP), (FACADE_D, BOTTOM_Z), MI["Facade"], 1, 0)   # the facade (faces out)
    r.strip((FACADE_D, BOTTOM_Z), (12.0, -3.0), MI["Underside"], 0.2, -1)     # underside
    r.strip((12.0, -3.0), (0.0, -1.2), MI["Underside"], 0.2, -1)
    r.obj("Bowl", mats, coll)

    # ---- LED ribbon on the concourse fascia (one message row, scrolled and switched by the mod like the boards)
    led = Rings()
    z0, z1 = CON_Z + 0.32, CON_Z + 0.32 + 1.4
    led.strip((UP_D - 0.03, z0), (UP_D - 0.03, z1), 0, -1, 0,
              uvfn=lambda run, low: (-run / 11.2, 0.75 if low else 1.0))  # the ring runs anticlockwise: right to left from the pitch
    led.obj("Led ribbon", [M["LedScreen"]], coll, uv=True)

    # ---- facade ribs, team coloured (red on the red goal's half, blue on the blue's)
    b = Builder()
    for k, f in along(FACADE_D, 8.5):
        p, n = ring_point(k, f, FACADE_D, 0)
        t = Vector((-n.y, n.x, 0))
        mi = 0 if p.x < 0 else 1
        c0 = p
        corners = [c0 - t * 0.45, c0 + t * 0.45, c0 + t * 0.45 + n * 0.7, c0 - t * 0.45 + n * 0.7]
        lo, hi = BOTTOM_Z + 0.5, BACK_TOP + 0.6
        ring_lo = [Vector((q.x, q.y, lo)) for q in corners]
        ring_hi = [Vector((q.x, q.y, hi)) for q in corners]
        ctr = (c0 + n * 0.35) + Vector((0, 0, (lo + hi) / 2))
        for i in range(4):
            j = (i + 1) % 4
            b.face([ring_lo[i], ring_lo[j], ring_hi[j], ring_hi[i]], mi, away=ctr)
        b.face(ring_hi, mi, up=Vector((0, 0, 1)))
    b.obj("Facade ribs", [M["TeamRed"], M["TeamBlue"]], coll)

    # ---- the roof: a ring on columns, a light strip along its inner edge, trusses under it
    roof = Rings()
    RI, RO = 9.0, 26.4                      # inner and outer edge (d)
    ZI0, ZI1, ZO0, ZO1 = 22.0, 22.75, 20.6, 21.3
    roof.strip((RO, ZO0), (RI, ZI0), 1, 0, -1)          # underside
    roof.strip((RI, ZI0), (RI, ZI1), 2, -1, 0)          # inner edge: the lights
    roof.strip((RI, ZI1), (RO, ZO1), 0, 0, 1)           # top
    roof.strip((RO, ZO1), (RO, ZO0), 1, 1, 0)           # outer edge
    roof.obj("Roof", [M["RoofTop"], M["RoofUnder"], M["Lamp"]], coll)

    b = Builder()
    for k, f in along(BACK_D + 0.3, 11.0):
        base, n = ring_point(k, f, BACK_D + 0.3, BACK_TOP)
        t = Vector((-n.y, n.x, 0))
        top_z = ZO0 + (ZI0 - ZO0) * (RO - (BACK_D + 0.3)) / (RO - RI)
        # a square column, its corners turned with the ring
        cs = [base + (t * sx + n * sy) * 0.28 for sx, sy in ((-1, -1), (1, -1), (1, 1), (-1, 1))]
        lo = [Vector((c.x, c.y, BACK_TOP)) for c in cs]
        hi = [Vector((c.x, c.y, top_z)) for c in cs]
        ctr = base + Vector((0, 0, (BACK_TOP + top_z) / 2 - BACK_TOP))
        for i in range(4):
            j = (i + 1) % 4
            b.face([lo[i], lo[j], hi[j], hi[i]], 0, away=ctr)
        # a truss under the roof from the column out to the inner edge: a bottom chord and diagonals
        inner, _ = ring_point(k, f, RI + 0.4, ZI0 - 0.05)
        top = Vector((base.x, base.y, top_z - 0.05))
        bottom_out = Vector((base.x, base.y, top_z - 1.4))
        bottom_in = inner + Vector((0, 0, -0.5))
        b.tube([top, inner], 0.12, 5, 0)
        b.tube([bottom_out, bottom_in], 0.1, 5, 0)
        for s in range(4):
            a0 = top.lerp(inner, s / 4)
            a1 = bottom_out.lerp(bottom_in, (s + 0.5) / 4)
            a2 = top.lerp(inner, (s + 1) / 4)
            b.tube([a0, a1, a2], 0.06, 4, 0)
    b.obj("Roof columns", [M["Steel"]], coll)

    # ---- the floodlight towers on the four corners
    b = Builder()
    lamps = Builder()
    for k in (1, 3, 5, 7):
        fd = 22.0  # on the roof's corners
        foot, n = ring_point(k, 0.5, fd, ZI1 + (ZO1 - ZI1) * (fd - RI) / (RO - RI) - 0.05)
        t = Vector((-n.y, n.x, 0))
        top_z = 40.0
        legs = []
        for sx, sy in ((-1, -1), (1, -1), (1, 1), (-1, 1)):
            lo = foot + (t * sx + n * sy) * 1.6
            hi = foot + (t * sx + n * sy) * 0.6 + Vector((0, 0, top_z - foot.z))
            legs.append((lo, hi))
            b.tube([lo, hi], 0.16, 6, 0)
        levels = 6
        for lv in range(levels):
            u0, u1 = lv / levels, (lv + 1) / levels
            for i in range(4):
                j = (i + 1) % 4
                p0 = legs[i][0].lerp(legs[i][1], u0)
                p1 = legs[j][0].lerp(legs[j][1], u1)
                b.tube([p0, p1], 0.07, 4, 0)
                q0 = legs[i][0].lerp(legs[i][1], u1)
                q1 = legs[j][0].lerp(legs[j][1], u1)
                b.tube([q0, q1], 0.07, 4, 0)
        # the lamp head: a frame tilted down at the centre spot, 5 x 3 lamps on its face
        head = foot + Vector((0, 0, top_z - foot.z + 2.2))
        aim = (Vector((0, 0, 0)) - head).normalized()
        right = aim.cross(Vector((0, 0, 1))).normalized()
        upv = right.cross(aim).normalized()
        hw, hh = 4.2, 2.6
        frame = [head + right * sx * hw + upv * sy * hh for sx, sy in ((-1, -1), (1, -1), (1, 1), (-1, 1))]
        back = [q - aim * 0.7 for q in frame]
        ctr = head - aim * 0.35
        for i in range(4):
            j = (i + 1) % 4
            b.face([frame[i], frame[j], back[j], back[i]], 1, away=ctr)
        b.face(back, 1, away=ctr)
        b.face(frame, 1, away=ctr)
        for gx in range(5):
            for gy in range(3):
                c = head + aim * 0.03 + right * (-hw + 0.85 + gx * (2 * hw - 1.7) / 4) + upv * (-hh + 0.8 + gy * (2 * hh - 1.6) / 2)
                q = [c + right * sx * 0.62 + upv * sy * 0.55 for sx, sy in ((-1, -1), (1, -1), (1, 1), (-1, 1))]
                lamps.face(q, 0, up=aim)
        b.tube([head - aim * 0.7 + Vector((0, 0, -hh)), Vector((foot.x, foot.y, top_z))], 0.2, 6, 0)
    b.obj("Floodlights", [M["Steel"], M["Wall"]], coll)
    lamps.obj("Floodlight lamps", [M["Lamp"]], coll)

    # ---- two LED screens hanging from the roof behind the goals
    b = Builder()
    for k in (0, 4):
        c, n = ring_point(k, 0.5, RI + 1.2, 19.4)
        t = Vector((-n.y, n.x, 0))
        hw, hh, dep = 8.0, 1.0, 0.5
        front = [c + t * sx * hw + Vector((0, 0, sy * hh)) for sx, sy in ((-1, -1), (1, -1), (1, 1), (-1, 1))]
        frame = [q + (q - c).normalized() * 0.0 for q in front]
        outer = [c + t * sx * (hw + 0.3) + Vector((0, 0, sy * (hh + 0.3))) for sx, sy in ((-1, -1), (1, -1), (1, 1), (-1, 1))]
        backs = [q + n * dep for q in outer]
        ctr = c + n * (dep / 2)
        for i in range(4):
            j = (i + 1) % 4
            b.face([outer[i], outer[j], backs[j], backs[i]], 1, away=ctr)
            b.face([outer[i], outer[j], frame[j], frame[i]], 1, away=ctr + n * 3)
        b.face(backs, 1, away=ctr)
        b.face([q - n * 0.02 for q in front], 0, up=-n)
        for sx in (-1, 1):  # hangers up to the roof
            top = c + t * sx * (hw - 1) + Vector((0, 0, ZI0 - 19.4 - 0.1))
            b.tube([c + t * sx * (hw - 1) + Vector((0, 0, hh + 0.3)), top], 0.06, 4, 2)
    ob = b.obj("Screens", [M["LedScreen"], M["Wall"], M["Steel"]], coll)

    def screen_uv(co, nrm, mi):
        if mi != 0:
            return (0.0, 0.0)
        # along the screen (x on the ends: use y) and up its height
        return ((co.y * (-1 if co.x > 0 else 1) + 8.0) / 16.0 * 0.96, 0.75 + 0.25 * (co.z - 18.4) / 2.0)  # reads left to right from the pitch
    set_uvs(ob, screen_uv)

    # ---- the players' tunnel (south side, at the halfway line): an inflatable tube in the team colours
    b = Builder()
    y0, y1, rad = -B0 + 0.1, -HYS - 3.0, 1.45
    segs = 7
    for s in range(segs):
        ya, yb = y0 + (y1 - y0) * s / segs, y0 + (y1 - y0) * (s + 1) / segs
        mi = s % 2
        for i in range(10):
            a0, a1 = math.pi * i / 10, math.pi * (i + 1) / 10
            pts = [Vector((math.cos(a) * rad, y, math.sin(a) * rad)) for a, y in ((a0, ya), (a1, ya), (a1, yb), (a0, yb))]
            b.face(pts, mi, away=Vector((0, (ya + yb) / 2, 0)))
    for i in range(10):  # the dark opening
        a0, a1 = math.pi * i / 10, math.pi * (i + 1) / 10
        b.face([Vector((0, y1 + 0.01, 0)), Vector((math.cos(a0) * rad * 0.9, y1 + 0.01, math.sin(a0) * rad * 0.9)),
                Vector((math.cos(a1) * rad * 0.9, y1 + 0.01, math.sin(a1) * rad * 0.9))], 2, up=Vector((0, 1, 0)))
    b.obj("Tunnel", [M["TeamRed"], M["TeamBlue"], M["Wall"]], coll)

    # ---- dugouts beside it: a bench under a glass roof, team coloured
    b = Builder()
    for side, mi in ((-1, 0), (1, 1)):
        cx = side * 9.0
        yb = -B0 + 0.15
        b.box(cx - 2.6, cx + 2.6, yb, yb + 0.12, 0, 1.9, 2)            # back panel
        b.box(cx - 2.6, cx + 2.6, yb + 0.15, yb + 0.6, 0.38, 0.5, mi)  # bench
        b.box(cx - 2.65, cx - 2.55, yb, yb + 1.5, 0, 1.9, 2)           # sides
        b.box(cx + 2.55, cx + 2.65, yb, yb + 1.5, 0, 1.9, 2)
        b.face([(cx - 2.7, yb, 2.0), (cx + 2.7, yb, 2.0), (cx + 2.7, yb + 1.7, 1.75), (cx - 2.7, yb + 1.7, 1.75)], 3, up=Vector((0, 0, 1)))
    b.obj("Dugouts", [M["TeamRed"], M["TeamBlue"], M["Wall"], M["Glass"]], coll)

    # ---- corner flags
    b = Builder()
    for sx in (-1, 1):
        for sy in (-1, 1):
            x, y = sx * 25.8, sy * 16.8
            b.tube([(x, y, 0), (x, y, 1.6)], 0.035, 6, 0, caps=True)
            pts = [Vector((x, y, 1.58)), Vector((x, y, 1.18)), Vector((x - sx * 0.55, y, 1.38))]
            b.face(pts, 1, up=Vector((0, -sy, 0)))
            b.face(pts, 1, up=Vector((0, sy, 0)))
    b.obj("Corner flags", [M["Steel"], M["Flag"]], coll)

    # ---- the rock under the stadium: rings shrinking down to a point, jittered, flat shaded (low poly)
    bm = bmesh.new()
    samples = ring_samples(3)[:-1]
    levels = [(BOTTOM_Z + 0.2, 1.0), (-7.5, 0.96), (-12.0, 0.84), (-17.5, 0.66), (-23.5, 0.46), (-29.0, 0.27), (-34.0, 0.11)]
    rings_v = []
    for li, (z, sc) in enumerate(levels):
        ring = []
        for k, f in samples:
            p, n = spine(k, f, FACADE_D - 0.3)
            jit = 0.0 if li == 0 else rnd.uniform(-2.2, 2.2) * (0.6 + li * 0.15)
            q = (p + n * jit) * sc
            ring.append(bm.verts.new((q.x, q.y, z + (0 if li == 0 else rnd.uniform(-1.0, 1.0)))))
        rings_v.append(ring)
    tip = bm.verts.new((rnd.uniform(-3, 3), rnd.uniform(-3, 3), -41.0))
    cnt = len(samples)
    def outward(vs):
        c = sum((v.co for v in vs), Vector()) / len(vs)
        nrm = (vs[1].co - vs[0].co).cross(vs[2].co - vs[0].co)
        return vs if nrm.dot(Vector((c.x, c.y, 0.0))) >= 0 else vs[::-1]
    for li in range(len(rings_v) - 1):
        for i in range(cnt):
            j = (i + 1) % cnt
            bm.faces.new(outward([rings_v[li][i], rings_v[li][j], rings_v[li + 1][j], rings_v[li + 1][i]]))
    for i in range(cnt):
        tri = [rings_v[-1][i], rings_v[-1][(i + 1) % cnt], tip]
        c = sum((v.co for v in tri), Vector()) / 3
        nrm = (tri[1].co - tri[0].co).cross(tri[2].co - tri[0].co)
        bm.faces.new(tri if nrm.z < 0 else tri[::-1])
    me = bpy.data.meshes.new("Stadium rock")
    bm.to_mesh(me)
    bm.free()
    me.materials.append(M["Rock"])
    rock = bpy.data.objects.new("Stadium rock", me)
    coll.objects.link(rock)
    set_uvs(rock, lambda co, nrm, mi: box_uv(co, nrm, 7.0))
    return coll


# ---------------------------------------------------------------- one fan, its chair


def fan(ns):
    Builder, M, mat, tex_mat = ns["Builder"], ns["M"], ns["mat"], ns["tex_mat"]
    coll = bpy.data.collections.new("fan")
    bpy.context.scene.collection.children.link(coll)
    for name in ("FanCase", "FanFace", "FanArms", "FanSeat"):
        tex_mat(name, "fan", 0.55)
    TW, TH = 512.0, 512.0
    sw = lambda col: ((64 + col * 32 + 16) / TW, 32 / TH)  # a swatch in colour row 0 (the mod shifts the row)

    W, H, T, RC = 0.40, 0.74, 0.085, 0.075
    # the outline of the phone (x, z), its corners rounded
    outline = []
    for cx, cz, a0 in ((W / 2 - RC, RC, -90), (W / 2 - RC, H - RC, 0), (-W / 2 + RC, H - RC, 90), (-W / 2 + RC, RC, 180)):
        for s in range(3):
            a = math.radians(a0 + 45 * s)
            outline.append((cx + math.cos(a) * RC, cz + math.sin(a) * RC))
    me_v, me_f, uvs = [], [], []

    def add_face(pts, uv):
        base = len(me_v)
        me_v.extend(pts)
        me_f.append(list(range(base, base + len(pts))))
        uvs.append(uv)

    front = [(x, T / 2, z) for x, z in outline]
    backf = [(x, -T / 2, z) for x, z in outline][::-1]
    add_face(front, [sw(0)] * len(front))
    add_face(backf, [sw(0)] * len(backf))
    for i in range(len(outline)):
        j = (i + 1) % len(outline)
        (xa, za), (xb, zb) = outline[i], outline[j]
        add_face([(xa, -T / 2, za), (xb, -T / 2, zb), (xb, T / 2, zb), (xa, T / 2, za)], [sw(0)] * 4)
    body = bpy.data.meshes.new("Body")
    body.from_pydata(me_v, [], me_f)
    body.materials.append(M["FanCase"])
    for i, p in enumerate(body.polygons):
        p.use_smooth = i >= 2  # the round sides smooth, the front and back flat
    body.update()
    # fix the windings: every face away from the body's centre
    bm = bmesh.new()
    bm.from_mesh(body)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    bm.to_mesh(body)
    bm.free()
    layer = body.uv_layers.new(name="UVMap")
    for p in body.polygons:
        for li in p.loop_indices:
            layer.data[li].uv = sw(0)
    ob = bpy.data.objects.new("Body", body)
    coll.objects.link(ob)

    # the screen: the face tile (top left of the texture)
    sx0, sx1, sz0, sz1 = -W / 2 + 0.045, W / 2 - 0.045, 0.07, H - 0.05
    scr = Builder()
    scr.face([(sx0, T / 2 + 0.004, sz0), (sx1, T / 2 + 0.004, sz0), (sx1, T / 2 + 0.004, sz1), (sx0, T / 2 + 0.004, sz1)], 0, up=Vector((0, 1, 0)))
    sob = scr.obj("Screen", [M["FanFace"]], coll, merge=False)
    lay = sob.data.uv_layers.new(name="UVMap")
    for p in sob.data.polygons:
        for li in p.loop_indices:
            co = sob.data.vertices[sob.data.loops[li].vertex_index].co
            u = (co.x - sx0) / (sx1 - sx0)
            v = (co.z - sz0) / (sz1 - sz0)
            lay.data[li].uv = (0.004 + u * (64 / TW - 0.008), 0.004 + v * (64 / TH - 0.008))

    # arms: down at the sides, and up in a V
    for name, pts in (("ArmsDown", [((-W / 2 + 0.01, 0, 0.48), (-W / 2 - 0.07, 0.02, 0.26), (-W / 2 - 0.05, 0.06, 0.12)),
                                    ((W / 2 - 0.01, 0, 0.48), (W / 2 + 0.07, 0.02, 0.26), (W / 2 + 0.05, 0.06, 0.12))]),
                      ("ArmsUp", [((-W / 2 + 0.01, 0, 0.52), (-W / 2 - 0.12, 0.0, 0.78), (-W / 2 - 0.16, 0.03, 1.02)),
                                  ((W / 2 - 0.01, 0, 0.52), (W / 2 + 0.12, 0.0, 0.78), (W / 2 + 0.16, 0.03, 1.02))]),
                      ("ArmsWave", [((-W / 2 + 0.01, 0, 0.48), (-W / 2 - 0.07, 0.02, 0.26), (-W / 2 - 0.05, 0.06, 0.12)),
                                    ((W / 2 - 0.01, 0, 0.52), (W / 2 + 0.16, 0.02, 0.8), (W / 2 + 0.1, 0.05, 1.06))]),
                      ("ArmsClap", [((-W / 2 + 0.01, 0, 0.5), (-W / 2 + 0.02, 0.2, 0.4), (-0.03, 0.27, 0.5)),
                                    ((W / 2 - 0.01, 0, 0.5), (W / 2 - 0.02, 0.2, 0.4), (0.03, 0.27, 0.5))])):
        ab = Builder()
        for arm in pts:
            ab.tube(list(arm), 0.036, 3, 0)
        aob = ab.obj(name, [M["FanArms"]], coll)
        lay = aob.data.uv_layers.new(name="UVMap")
        for p in aob.data.polygons:
            for li in p.loop_indices:
                lay.data[li].uv = sw(1)

    # the chair (empty seats show it): a seat and a back, in the stand's colour
    cb = Builder()
    cb.box(-0.22, 0.22, -0.22, 0.2, 0.0, 0.28, 0)       # seat block
    cb.box(-0.22, 0.22, -0.3, -0.22, 0.0, 0.72, 0)      # back
    cob = cb.obj("Chair", [M["FanSeat"]], coll)
    lay = cob.data.uv_layers.new(name="UVMap")
    for p in cob.data.polygons:
        for li in p.loop_indices:
            lay.data[li].uv = sw(3)
    return coll


# ---------------------------------------------------------------- the fire shot's flame shell


def fire_shell(ns):
    M, tex_mat = ns["M"], ns["tex_mat"]
    coll = bpy.data.collections.new("fireshot")
    bpy.context.scene.collection.children.link(coll)
    tex_mat("FireOuter", "flame", 1.0, emit=True)
    tex_mat("FireCore", "flame", 1.0, emit=True)
    for name, rad, length, seg in (("FireOuter", 1.35, 5.5, 14), ("FireCore", 1.08, 3.4, 12)):
        # profile along +Y: a round front (around the ball), then a tail to a point
        prof = []
        for i in range(5):
            a = math.pi / 2 * (1 - i / 4)
            prof.append((-math.sin(a) * rad, math.cos(a) * rad))       # (y, radius): front cap
        for i in range(1, 10):
            t = i / 9
            prof.append((t * length, rad * (1 - t) ** 1.25))
        total = sum(math.hypot(prof[i][0] - prof[i - 1][0], prof[i][1] - prof[i - 1][1]) for i in range(1, len(prof)))
        vs, fs, uv = [], [], []
        run = 0.0
        vcoord = [0.0]
        for i in range(1, len(prof)):
            run += math.hypot(prof[i][0] - prof[i - 1][0], prof[i][1] - prof[i - 1][1])
            vcoord.append(run / total)
        for i, (y, rr) in enumerate(prof):
            for s in range(seg + 1):
                a = 2 * math.pi * s / seg
                vs.append((math.cos(a) * rr, y, math.sin(a) * rr))
        for i in range(len(prof) - 1):
            for s in range(seg):
                a = i * (seg + 1) + s
                fs.append((a, a + seg + 1, a + seg + 2, a + 1))  # outward
        me = bpy.data.meshes.new(name)
        me.from_pydata(vs, [], fs)
        me.materials.append(M[name])
        for p in me.polygons:
            p.use_smooth = True
        lay = me.uv_layers.new(name="UVMap")
        for p in me.polygons:
            for li in p.loop_indices:
                vi = me.loops[li].vertex_index
                i, s = divmod(vi, seg + 1)
                lay.data[li].uv = (s / seg, vcoord[i])
        ob = bpy.data.objects.new(name, me)
        coll.objects.link(ob)
    return coll


# ---------------------------------------------------------------- the crowd for the pictures (as the mod builds it)


def crowd_for_pictures(ns, coll, fan_coll, cheer_x=None, cheer_all=False, only=None):
    """The fans and empty chairs merged into two meshes, the way Stadium.cs places them (same layout, same odds)."""
    M = ns["M"]
    parts = {o.name: o for o in fan_coll.objects}
    rnd = random.Random(7)

    def data(ob):
        me = ob.data
        vs = [v.co.copy() for v in me.vertices]
        polys = [list(p.vertices) for p in me.polygons]
        lay = me.uv_layers[0]
        puv = [[tuple(lay.data[li].uv) for li in p.loop_indices] for p in me.polygons]
        return vs, polys, puv

    shapes = {n: data(parts[n]) for n in ("Body", "Screen", "ArmsDown", "ArmsUp", "Chair")}
    verts, faces, fuv, fmat = [], [], [], []

    def put(shape, mat_i, origin, inward, scale, row_shift, u_shift=0.0):
        vs, polys, puv = shapes[shape]
        fwd = Vector((inward[0], inward[1], 0)).normalized()
        right = Vector((fwd.y, -fwd.x, 0))
        base = len(verts)
        for v in vs:
            verts.append(origin + (right * v.x + fwd * v.y + Vector((0, 0, v.z))) * scale)
        for poly, uvl in zip(polys, puv):
            faces.append([base + i for i in poly])
            fuv.append([(u + u_shift, v + row_shift) for u, v in uvl])
            fmat.append(mat_i)

    if only:  # a few fans facing +Y: (position, colour row, cheering or None for an empty chair)
        for pos, row, cheering in only:
            o = Vector(pos)
            put("Chair", 0, o, (0, 1), 1.0, 0.125 * row)
            if cheering is None:
                continue
            seat = o + Vector((0, 0, 0.28))
            put("Body", 0, seat, (0, 1), 1.0, 0.125 * row)
            put("Screen", 0, seat, (0, 1), 1.0, 0.125 * row, 0.5 if cheering else 0.0)
            put("ArmsUp" if cheering else "ArmsDown", 0, seat, (0, 1), 1.0, 0.125 * row)
    for x, y, z, ix, iy, tier, k, f in ([] if only else seats()):
        fill = 0.86 if tier == 0 else 0.76
        o = Vector((x, y, z))
        if rnd.random() > fill:
            put("Chair", 0, o, (ix, iy), 1.0, 0.125 * (0 if x < -6 else 2 if x > 6 else 4))
            continue
        team = 0 if x < -6 else 2 if x > 6 else rnd.choice((0, 2))
        roll = rnd.random()
        row = team + (1 if roll < 0.25 else 0) if roll < 0.78 else rnd.choice((4, 5, 6, 7))
        cheering = cheer_all or (cheer_x is not None and (x < 0) == (cheer_x < 0))
        sc = rnd.uniform(0.92, 1.08)
        seat = o + Vector((ix, iy, 0)) * -0.05 + Vector((0, 0, 0.28 + (0.22 if cheering else 0.0)))
        us = 0.5 if cheering else 0.0
        put("Body", 0, seat, (ix, iy), sc, 0.125 * row)
        put("Screen", 0, seat, (ix, iy), sc, 0.125 * row, us)
        put("ArmsUp" if cheering else "ArmsDown", 0, seat, (ix, iy), sc, 0.125 * row)
    me = bpy.data.meshes.new("Crowd")
    me.from_pydata([tuple(v) for v in verts], [], faces)
    me.materials.append(M["FanCase"])
    lay = me.uv_layers.new(name="UVMap")
    for p, uvl in zip(me.polygons, fuv):
        for li, t in zip(p.loop_indices, uvl):
            lay.data[li].uv = t
    me.update()
    ob = bpy.data.objects.new("Crowd", me)
    coll.objects.link(ob)
    return ob, len(seats())


# ---------------------------------------------------------------- pictures


def _fire_preview_material(M):
    """Blender stand-in for the mod's additive glow: the flame texture as emission over a see-through base."""
    m = bpy.data.materials.get("FirePrev")
    if m:
        return m
    m = bpy.data.materials.new("FirePrev")
    m.use_nodes = True
    m.blend_method = 'BLEND'
    m.shadow_method = 'NONE'
    m.use_backface_culling = False
    nt = m.node_tree
    for n in list(nt.nodes):
        nt.nodes.remove(n)
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    tex = nt.nodes.new("ShaderNodeTexImage")
    tex.image = M["FireOuter"].node_tree.nodes["Tex"].image
    em = nt.nodes.new("ShaderNodeEmission")
    em.inputs["Strength"].default_value = 3.0
    tr = nt.nodes.new("ShaderNodeBsdfTransparent")
    add = nt.nodes.new("ShaderNodeAddShader")
    nt.links.new(tex.outputs["Color"], em.inputs["Color"])
    nt.links.new(em.outputs[0], add.inputs[0])
    nt.links.new(tr.outputs[0], add.inputs[1])
    nt.links.new(add.outputs[0], out.inputs["Surface"])
    return m


def render_pics(ns, P, fan_coll, fire_coll, process_dir):
    """The stadium pictures: from above (the home screen's first view), the TV camera, the stands up close, the
    crowd cheering, a fire shot's flame shell, one fan with both poses."""
    M = ns["M"]
    os.makedirs(process_dir, exist_ok=True)
    parts = {o.name: o for o in fan_coll.objects}
    ball = P.ball
    s = P.scene

    def shot(name, at, target, lens, crowd=True, cheer_x=None, extra=None):
        P.begin()
        if crowd:
            crowd_for_pictures(ns, P.temp, fan_coll, cheer_x=cheer_x)
        if extra:
            extra()
        P.look(at, target, lens)
        P.shoot(name)

    def ball_at(p, r=0.55):
        P.place(ball, Matrix.Translation(p) @ Matrix.Scale(r, 4))

    shot("11_stadium", (96, -118, 74), (0, 0, -4), 30, extra=lambda: ball_at(Vector((0, 0, 0.55))))
    shot("12_stadium_tv", (0, -44.5, 19.5), (0, 2, 0), 24, extra=lambda: ball_at(Vector((4, 1, 0.55))))
    shot("13_stands_close", (6, -9, 2.2), (-14, -30, 7), 32)
    shot("14_crowd_goal", (16, 8, 3.0), (38, 22, 8), 30, cheer_x=1.0)

    def fire():
        p = Vector((3.0, -2.0, 1.6))
        ball_at(p)
        fm = _fire_preview_material(M)
        for o in fire_coll.objects:
            heat = 1.0
            r = 0.55
            mtx = Matrix.Translation(p) @ Matrix.Rotation(math.radians(90), 4, 'Z') @ Matrix.Diagonal((r * (1 + 0.3 * heat), r * (0.6 + 0.8 * heat), r * (1 + 0.3 * heat), 1.0))
            P.place(o, mtx, {o.data.materials[0].name: fm})
    shot("15_fire_shell", (9.0, -8.5, 2.4), (1.0, -1.6, 1.5), 40, crowd=True, extra=fire)

    def fans():
        # a red fan calm, a blue fan cheering, an empty chair: through crowd_for_pictures' own placing code
        crowd_for_pictures(ns, P.temp, fan_coll, only=[((-0.45, 0, 0), 0, False), ((0.45, 0, 0), 2, True), ((1.35, 0, 0), 0, None)])
    shot("16_fans", (0.45, 3.4, 1.2), (0.45, 0, 0.6), 50, crowd=False, extra=fans)


def render_bots(ns, P, fan_coll):
    """The CPU players: the fans' phone at Flippy size (x 1.9), red and blue, with their gems."""
    M = ns["M"]
    parts = {o.name: o for o in fan_coll.objects}
    P.begin()
    crowd_for_pictures(ns, P.temp, fan_coll)
    S = 1.9

    def bot(x, y, z, yaw, row, pose, cheer=False, lean=0.0):
        me_v, me_f, me_uv = [], [], []
        for name in ("Body", "Screen", pose):
            src = parts[name].data
            base = len(me_v)
            rot = Matrix.Translation((x, y, z)) @ Matrix.Rotation(math.radians(yaw), 4, 'Z') @ Matrix.Rotation(math.radians(lean), 4, 'X') @ Matrix.Scale(S, 4)
            me_v += [rot @ v.co for v in src.vertices]
            lay = src.uv_layers[0]
            for p in src.polygons:
                me_f.append([base + i for i in p.vertices])
                me_uv.append([(lay.data[li].uv[0] + (0.5 if cheer and name != pose or cheer and name == "Screen" else 0.0),
                               lay.data[li].uv[1] + 0.125 * row) for li in p.loop_indices])
        me = bpy.data.meshes.new("Bot")
        me.from_pydata([tuple(v) for v in me_v], [], me_f)
        me.materials.append(M["FanCase"])
        lay = me.uv_layers.new(name="UVMap")
        for p, uvl in zip(me.polygons, me_uv):
            for li, t in zip(p.loop_indices, uvl):
                lay.data[li].uv = t
        ob = bpy.data.objects.new("Bot", me)
        P.temp.objects.link(ob)
        gem = P.place(P.marker, Matrix.Translation((x, y, z + 2.05)) @ Matrix.Scale(0.9, 4), {"Team": M["PrevRed"] if row == 0 else M["Team"]})
        return ob

    bot(-3.2, -1.0, 0.0, -100, 0, "ArmsDown", lean=14)
    bot(-6.5, 3.5, 0.0, -80, 0, "ArmsDown")
    bot(1.6, 0.6, 1.1, 95, 2, "ArmsUp", cheer=True, lean=-8)
    bot(5.5, -3.0, 0.0, 110, 2, "ArmsWave", cheer=True)
    P.place(P.ball, Matrix.Translation((-1.2, -0.6, 0.75)) @ Matrix.Scale(0.75, 4))
    P.look((-9.5, -11.0, 3.4), (0.0, 0.5, 1.0), 34)
    P.shoot("17_cpu_players")
