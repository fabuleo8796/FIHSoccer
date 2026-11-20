"""FIH Soccer: every model of the mod, built in Blender (headless) and exported as glTF into src/Resources (gzipped,
embedded in the DLL).

    blender -b --factory-startup --python blender/model.py [-- --no-render]

Models: arena (textured striped pitch, lines, LED boards with glowing rails, the floating island under the pitch), goal (frame, back frame, a real strand net, the tinted goal floor; the mod places it twice and turns the red one
round), ball (a truncated icosahedron with grooved seams), marker (the gem over each player).
Axes: Blender X = the pitch's length (red goal at -X, blue at +X), Blender Y = its width, Z = up; the mod reads
Unity = (bx, bz, by). Sizes match Arena.cs (L 52, W 34, goal 8 x 3.6 x 2.8, boards 1.4 high, 0.5 thick).
Material names are what the mod keys on: "Team" and "TeamLight" take the goal's team colour, emissive ones are drawn
unlit, everything else lit with its base colour and roughness.
"""
import bpy, bmesh, math, os, sys, gzip, random, ctypes
from mathutils import Vector, Matrix

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import textures  # noqa: E402
import quantize  # noqa: E402

try:  # below normal priority: he plays while this runs
    k32 = ctypes.windll.kernel32
    k32.SetPriorityClass(k32.GetCurrentProcess(), 0x00004000)
except Exception:
    pass

ARGS = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
RES = os.path.join(ROOT, "src", "Resources")
MODELS = os.path.join(ROOT, "models")
PRIV = os.path.join(ROOT, "_private")
FONT = os.path.join(RES, "Geist-SemiBold.ttf")
os.makedirs(MODELS, exist_ok=True)
os.makedirs(PRIV, exist_ok=True)

L, W, GW, GH, GD, BOARD = 52.0, 34.0, 8.0, 3.6, 2.8, 1.4
HX, HY = L / 2, W / 2
BACK = HX + GD
UP = Vector((0, 0, 1))

for o in list(bpy.data.objects):
    bpy.data.objects.remove(o)
scene = bpy.context.scene


def collection(name):
    c = bpy.data.collections.new(name)
    scene.collection.children.link(c)
    return c


C_ARENA, C_GOAL, C_BALL, C_MARK, C_PREV = (collection(n) for n in ("arena", "goal", "ball", "marker", "preview"))
GEIST = bpy.data.fonts.load(FONT) if os.path.exists(FONT) else None
TEX = textures.make_all(GEIST, MODELS, RES)

# ---------------------------------------------------------------- materials


def lin(c):
    return c / 12.92 if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4


M = {}


def mat(name, rgb, rough=0.6, emit=False):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    b = m.node_tree.nodes["Principled BSDF"]
    c = (*[lin(x) for x in rgb], 1.0)
    b.inputs["Base Color"].default_value = c
    b.inputs["Roughness"].default_value = rough
    b.inputs["Metallic"].default_value = 0.0
    if emit:
        b.inputs["Emission Color"].default_value = c
        b.inputs["Emission Strength"].default_value = 1.0
    m.diffuse_color = c
    M[name] = m
    return m


def tex_mat(name, tex, rough=0.8, emit=False):
    """A material whose colour is one of the textures (white base, so the glTF factor stays 1)."""
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    nt = m.node_tree
    b = nt.nodes["Principled BSDF"]
    t = nt.nodes.new("ShaderNodeTexImage")
    t.name = "Tex"
    t.image = bpy.data.images.load(TEX[tex], check_existing=True)
    nt.links.new(t.outputs["Color"], b.inputs["Base Color"])
    b.inputs["Roughness"].default_value = rough
    b.inputs["Metallic"].default_value = 0.0
    if emit:
        nt.links.new(t.outputs["Color"], b.inputs["Emission Color"])
        b.inputs["Emission Strength"].default_value = 1.0
    M[name] = m
    return m


def set_uvs(ob, fn):
    """UVs per face corner from fn(local position, face normal, material index)."""
    me = ob.data
    layer = me.uv_layers.new(name="UVMap") if not me.uv_layers else me.uv_layers[0]
    for poly in me.polygons:
        for li in poly.loop_indices:
            layer.data[li].uv = fn(me.vertices[me.loops[li].vertex_index].co, poly.normal, poly.material_index)


def box_uv(co, n, scale):
    a = (abs(n.x), abs(n.y), abs(n.z))
    if a[2] >= a[0] and a[2] >= a[1]:
        return (co.x / scale, co.y / scale)
    if a[0] >= a[1]:
        return (co.y / scale, co.z / scale)
    return (co.x / scale, co.z / scale)


def pitch_uv(co):
    return ((co.x + 28.0) / 8.0, co.y / 4.0)  # grass.jpg is 8 x 4 m: light stripe on [-28, -24), dark on [-24, -20) ...


RED, BLUE = (1.0, 0.16, 0.2), (0.15, 0.45, 1.0)
tex_mat("Grass", "grass", 0.92)
mat("Line", (0.96, 0.97, 0.95), 0.8)
tex_mat("Soil", "soil", 0.95)
tex_mat("Rock", "rock", 0.9)
tex_mat("LedScreen", "led", 0.3, emit=True)
mat("BoardFrame", (0.17, 0.18, 0.21), 0.55)
mat("Rail", (0.24, 1.0, 0.48), 0.5, emit=True)
mat("TeamRed", RED, 0.45)
mat("TeamBlue", BLUE, 0.45)
mat("GoalWhite", (0.96, 0.96, 0.97), 0.3)
mat("Team", BLUE, 0.45)
mat("TeamLight", tuple(b + (1 - b) * 0.35 for b in BLUE), 0.8)
mat("Net", (0.93, 0.94, 0.96), 0.8)
mat("BallWhite", (0.96, 0.96, 0.97), 0.4)
mat("BallBlack", (0.07, 0.07, 0.08), 0.4)
mat("BallSeam", (0.30, 0.30, 0.32), 0.7)
tex_mat("BallLogo", "ball_logo", 0.4)
# preview only (the red goal's copy)
mat("PrevRed", RED, 0.45)
mat("PrevRedLight", tuple(r + (1 - r) * 0.35 for r in RED), 0.8)

# ---------------------------------------------------------------- building helpers


class Builder:
    """Faces with a material index and smooth flag each; one Blender object at the end."""

    def __init__(self):
        self.v, self.f, self.m, self.s = [], [], [], []

    def face(self, pts, mi=0, up=None, away=None, smooth=False):
        pts = [Vector(p) for p in pts]
        n = (pts[1] - pts[0]).cross(pts[2] - pts[0])
        if (up is not None and n.dot(up) < 0) or (away is not None and n.dot(pts[0] - away) < 0):
            pts = pts[::-1]
        base = len(self.v)
        self.v += [tuple(p) for p in pts]
        self.f.append(tuple(range(base, base + len(pts))))
        self.m.append(mi)
        self.s.append(smooth)

    def box(self, x0, x1, y0, y1, z0, z1, mi=0):
        c = Vector(((x0 + x1) / 2, (y0 + y1) / 2, (z0 + z1) / 2))
        P = lambda i, j, k: ((x0, x1)[i], (y0, y1)[j], (z0, z1)[k])
        for quad in (((0, 0, 0), (0, 0, 1), (0, 1, 1), (0, 1, 0)), ((1, 0, 0), (1, 1, 0), (1, 1, 1), (1, 0, 1)),
                     ((0, 0, 0), (1, 0, 0), (1, 0, 1), (0, 0, 1)), ((0, 1, 0), (0, 1, 1), (1, 1, 1), (1, 1, 0)),
                     ((0, 0, 0), (0, 1, 0), (1, 1, 0), (1, 0, 0)), ((0, 0, 1), (1, 0, 1), (1, 1, 1), (0, 1, 1))):
            self.face([P(*q) for q in quad], mi, away=c)

    def prism(self, a, b, c, x0, x1, mi=0):
        """A triangle (a, b, c in y, z) pushed along x from x0 to x1."""
        pts0 = [Vector((x0, *p)) for p in (a, b, c)]
        pts1 = [Vector((x1, *p)) for p in (a, b, c)]
        ctr = sum(pts0 + pts1, Vector()) / 6
        self.face(pts0, mi, away=ctr)
        self.face(pts1, mi, away=ctr)
        for i in range(3):
            j = (i + 1) % 3
            self.face([pts0[i], pts0[j], pts1[j], pts1[i]], mi, away=ctr)

    def tube(self, pts, r, sides, mi=0, caps=False):
        """A round tube along a polyline (smooth shaded)."""
        pts = [Vector(p) for p in pts]
        rings = []
        for i, p in enumerate(pts):
            t = (pts[min(i + 1, len(pts) - 1)] - pts[max(i - 1, 0)]).normalized()
            ref = Vector((0, 0, 1)) if abs(t.z) < 0.9 else Vector((1, 0, 0))
            n = t.cross(ref).normalized()
            bn = t.cross(n)
            rings.append([p + (n * math.cos(2 * math.pi * k / sides) + bn * math.sin(2 * math.pi * k / sides)) * r for k in range(sides)])
        base = len(self.v)
        for ring in rings:
            self.v += [tuple(q) for q in ring]
        for i in range(len(rings) - 1):
            for k in range(sides):
                k2 = (k + 1) % sides
                a, a2 = base + i * sides + k, base + i * sides + k2
                c, c2 = base + (i + 1) * sides + k, base + (i + 1) * sides + k2
                self.f.append((a, a2, c2, c))
                self.m.append(mi)
                self.s.append(True)
        if caps:
            for ring, out in ((rings[0], pts[0] - pts[1]), (rings[-1], pts[-1] - pts[-2])):
                self.face(ring, mi, up=out)

    def sphere(self, c, r, mi=0, seg=16, rings=8):
        c = Vector(c)
        pt = lambda j, i: c + r * Vector((math.cos(math.pi * (j / rings - 0.5)) * math.cos(2 * math.pi * i / seg),
                                          math.cos(math.pi * (j / rings - 0.5)) * math.sin(2 * math.pi * i / seg),
                                          math.sin(math.pi * (j / rings - 0.5))))
        for j in range(rings):
            for i in range(seg):
                if j == 0:
                    q = [pt(0, 0), pt(1, i + 1), pt(1, i)]
                elif j == rings - 1:
                    q = [pt(j, i), pt(j, i + 1), pt(rings, 0)]
                else:
                    q = [pt(j, i), pt(j, i + 1), pt(j + 1, i + 1), pt(j + 1, i)]
                ctr = c
                n = (q[1] - q[0]).cross(q[2] - q[0])
                if n.dot(q[0] - ctr) < 0:
                    q = q[::-1]
                base = len(self.v)
                self.v += [tuple(p) for p in q]
                self.f.append(tuple(range(base, base + len(q))))
                self.m.append(mi)
                self.s.append(True)

    def obj(self, name, mats, coll, merge=True):
        me = bpy.data.meshes.new(name)
        me.from_pydata(self.v, [], self.f)
        for m in mats:
            me.materials.append(m)
        for p, mi, sm in zip(me.polygons, self.m, self.s):
            p.material_index = mi
            p.use_smooth = sm
        if merge:
            bm = bmesh.new()
            bm.from_mesh(me)
            bmesh.ops.remove_doubles(bm, verts=bm.verts[:], dist=1e-4)
            bm.to_mesh(me)
            bm.free()
        me.update()
        ob = bpy.data.objects.new(name, me)
        coll.objects.link(ob)
        return ob


# ---------------------------------------------------------------- arena: pitch, lines, island, boards


def pitch():
    b = Builder()
    xs = [-29.0] + [float(x) for x in range(-28, 29, 4)] + [29.0]
    for x0, x1 in zip(xs, xs[1:]):
        for y0 in range(-20, 20, 4):
            b.face([(x0, y0, 0), (x1, y0, 0), (x1, y0 + 4, 0), (x0, y0 + 4, 0)], 0, up=UP)
    ob = b.obj("Pitch", [M["Grass"]], C_ARENA)
    set_uvs(ob, lambda co, n, mi: pitch_uv(co))
    return ob


LW, LZ = 0.16, 0.012


def lines():
    b = Builder()
    P = lambda x, y: Vector((x, y, LZ))

    def seg(a, c):
        a, c = P(*a), P(*c)
        d = (c - a).normalized()
        n = Vector((-d.y, d.x, 0)) * (LW / 2)
        a, c = a - d * (LW / 2), c + d * (LW / 2)
        b.face([a - n, c - n, c + n, a + n], up=UP)

    def arc(cx, cy, r, t0, t1):
        n = max(8, int(abs(t1 - t0) * r * 5))
        for i in range(n):
            u0, u1 = t0 + (t1 - t0) * i / n, t0 + (t1 - t0) * (i + 1) / n
            b.face([P(cx + rr * math.cos(u), cy + rr * math.sin(u)) for rr, u in
                    ((r - LW / 2, u0), (r + LW / 2, u0), (r + LW / 2, u1), (r - LW / 2, u1))], up=UP)

    def disc(cx, cy, r, n=24):
        for i in range(n):
            u0, u1 = 2 * math.pi * i / n, 2 * math.pi * (i + 1) / n
            b.face([P(cx, cy), P(cx + r * math.cos(u0), cy + r * math.sin(u0)), P(cx + r * math.cos(u1), cy + r * math.sin(u1))], up=UP)

    seg((-HX, -HY), (HX, -HY)); seg((-HX, HY), (HX, HY))
    seg((-HX, -HY), (-HX, HY)); seg((HX, -HY), (HX, HY))
    seg((0, -HY), (0, HY))
    arc(0, 0, 4.6, 0, 2 * math.pi)
    disc(0, 0, 0.18)
    for s in (-1, 1):
        ex = s * HX
        for depth, hw in ((7.5, 9.0), (3.0, 5.5)):
            ix = ex - s * depth
            seg((ex, -hw), (ix, -hw)); seg((ex, hw), (ix, hw)); seg((ix, -hw), (ix, hw))
        px = ex - s * 6.0
        disc(px, 0, 0.15)
        half = math.acos(1.5 / 4.6)  # the part of the circle outside the penalty box
        base = math.pi if s > 0 else 0.0
        arc(px, 0, 4.6, base - half, base + half)
        for t in (-1, 1):
            a0 = math.atan2(0, -s)
            a1 = math.atan2(-t, 0)
            if a1 - a0 > math.pi: a1 -= 2 * math.pi
            if a0 - a1 > math.pi: a1 += 2 * math.pi
            arc(ex, t * HY, 1.0, a0, a1)
    return b.obj("Lines", [M["Line"]], C_ARENA)


def slab():
    bm = bmesh.new()
    bmesh.ops.create_cube(bm, size=1.0)
    for v in bm.verts:
        v.co = Vector((v.co.x * 60.0, v.co.y * 42.0, v.co.z * 1.2 - 0.6 - 0.004))
    top = [e for e in bm.edges if all(v.co.z > -0.1 for v in e.verts)]
    bmesh.ops.bevel(bm, geom=top, offset=0.35, offset_type='OFFSET', segments=3, profile=0.5, affect='EDGES')
    me = bpy.data.meshes.new("Slab")
    bm.to_mesh(me)
    bm.free()
    me.materials.append(M["Grass"])
    me.materials.append(M["Soil"])
    for p in me.polygons:
        p.material_index = 0 if p.normal.z > 0.6 else 1
    ob = bpy.data.objects.new("Slab", me)
    C_ARENA.objects.link(ob)
    set_uvs(ob, lambda co, n, mi: pitch_uv(co) if mi == 0 else box_uv(co, n, 3.0))
    return ob


def island():
    """The floating rock under the pitch: rings shrinking down to a point, jittered, flat shaded (low poly)."""
    random.seed(11)
    N = 44
    levels = [(-1.2, 1.0), (-2.7, 0.97), (-4.9, 0.86), (-7.7, 0.68), (-10.9, 0.47), (-14.1, 0.28), (-16.9, 0.12)]
    rings = []
    for li, (z, s) in enumerate(levels):
        ring = []
        for i in range(N):
            a = 2 * math.pi * i / N
            c, sn = math.cos(a), math.sin(a)
            x = 29.6 * math.copysign(abs(c) ** (1 / 3), c)
            y = 20.6 * math.copysign(abs(sn) ** (1 / 3), sn)
            j = 1.0 if li == 0 else 1.0 + random.uniform(-0.08, 0.08)
            zz = z if li == 0 else z + random.uniform(-0.6, 0.6)
            ring.append(Vector((x * s * j, y * s * j, zz)))
        rings.append(ring)
    b = Builder()
    for li in range(len(rings) - 1):
        A, B = rings[li], rings[li + 1]
        for i in range(N):
            i2 = (i + 1) % N
            mi = 0 if li == 0 else 1
            ctr = Vector((0, 0, (A[i].z + B[i].z) / 2))
            b.face([A[i], B[i], B[i2]], mi, away=ctr)
            b.face([A[i], B[i2], A[i2]], mi, away=ctr)
    tip = Vector((random.uniform(-1, 1), random.uniform(-1, 1), -19.5))
    for i in range(N):
        b.face([rings[-1][i], tip, rings[-1][(i + 1) % N]], 1, away=Vector((0, 0, -12)))
    ob = b.obj("Island", [M["Soil"], M["Rock"]], C_ARENA, merge=False)
    set_uvs(ob, lambda co, n, mi: box_uv(co, n, 3.0 if mi == 0 else 6.0))
    return ob


def board_segment(name, length, face_mat, origin, rot_z):
    """One board, built along local +X from 0 to length: the screen faces local -Y (the pitch) at y = 0, struts
    behind it to y = 0.5 (the collider's depth), a glowing rail tube on top."""
    b = Builder()
    b.box(0, length, 0.003, 0.14, 0.06, 1.33, 1)          # the panel's body
    b.face([(0, 0, 0.06), (length, 0, 0.06), (length, 0, 1.33), (0, 0, 1.33)], 0, up=Vector((0, -1, 0)))  # its screen
    b.box(0, length, 0, 0.16, 0.0, 0.06, 1)               # skirt
    b.box(0, length, 0, 0.16, 1.33, 1.36, 1)              # top cap
    n = max(2, int(math.ceil(length / 4.0)) + 1)
    for i in range(n):
        x = min(max(i * length / (n - 1), 0.05), length - 0.13)
        b.prism((0.14, 0.06), (0.5, 0.0), (0.14, 1.2), x, x + 0.08, 1)
    b.tube([(0, 0.08, 1.42), (length, 0.08, 1.42)], 0.065, 10, 2, caps=True)
    ob = b.obj(name, [face_mat, M["BoardFrame"], M["Rail"]], C_ARENA)
    # the LED screen: one message row (the top quarter of led.png) repeating every 10.6 m; the mod scrolls it and
    # switches rows (GOAL!, FIRE SHOT, KICKOFF)
    set_uvs(ob, lambda co, n, mi: (co.x / 10.6, 0.75 + 0.25 * min(1.0, max(0.0, (co.z - 0.06) / 1.27))) if mi == 0 else (0.0, 0.0))
    ob.matrix_world = Matrix.Translation(origin) @ Matrix.Rotation(rot_z, 4, 'Z')
    return ob


def boards():
    side = L + 1.0
    board_segment("Board side N", side, M["LedScreen"], Vector((-HX - 0.5, HY, 0)), 0.0)
    board_segment("Board side S", side, M["LedScreen"], Vector((HX + 0.5, -HY, 0)), math.pi)
    end = HY - GW / 2
    board_segment("Board blue L", end, M["TeamBlue"], Vector((HX, HY, 0)), -math.pi / 2)
    board_segment("Board blue R", end, M["TeamBlue"], Vector((HX, -GW / 2, 0)), -math.pi / 2)
    board_segment("Board red L", end, M["TeamRed"], Vector((-HX, GW / 2, 0)), math.pi / 2)
    board_segment("Board red R", end, M["TeamRed"], Vector((-HX, -HY, 0)), math.pi / 2)


# ---------------------------------------------------------------- goal (the blue one, at +X)

NET_R, NET_STEP, NET_SAMPLE = 0.014, 0.3, 0.4


def goal():
    # the white frame: posts, crossbar, round joints
    b = Builder()
    r = 0.14
    for y in (-GW / 2, GW / 2):
        b.tube([(HX, y, 0), (HX, y, GH)], r, 18, 0)
        b.sphere((HX, y, GH), r, 0, 18, 9)
    b.tube([(HX, -GW / 2, GH), (HX, GW / 2, GH)], r, 18, 0)
    b.obj("Goal frame", [M["GoalWhite"]], C_GOAL, merge=False)

    # the team-coloured back frame: back posts, top bars, back bar, ground bars that hold the net down
    b = Builder()
    rb, rg = 0.075, 0.045
    for y in (-GW / 2, GW / 2):
        b.tube([(BACK, y, 0), (BACK, y, GH)], rb, 12, 0)
        b.tube([(HX, y, GH), (BACK, y, GH)], rb, 12, 0)
        b.sphere((BACK, y, GH), rb, 0, 12, 6)
        b.tube([(HX + 0.1, y, rg), (BACK, y, rg)], rg, 8, 0, caps=True)
    b.tube([(BACK, -GW / 2, GH), (BACK, GW / 2, GH)], rb, 12, 0)
    b.tube([(BACK, -GW / 2, rg), (BACK, GW / 2, rg)], rg, 8, 0)
    b.box(HX + 0.08, BACK, -GW / 2, GW / 2, 0.0, 0.007, 1)  # the tinted floor inside the goal
    b.obj("Goal back", [M["Team"], M["TeamLight"]], C_GOAL, merge=False)

    # the net: strands along both directions of every side (the mod ripples it when the ball hits)
    b = Builder()

    def surface(P, ulen, vlen):
        nu, nv = max(1, round(ulen / NET_STEP)), max(1, round(vlen / NET_STEP))
        su, sv = max(1, round(ulen / NET_SAMPLE)), max(1, round(vlen / NET_SAMPLE))
        for j in range(nv + 1):
            b.tube([P(i / su, j / nv) for i in range(su + 1)], NET_R, 3)
        for i in range(nu + 1):
            b.tube([P(i / nu, k / sv) for k in range(sv + 1)], NET_R, 3)

    surface(lambda u, v: (BACK, -GW / 2 + GW * u, GH * v), GW, GH)                                         # back
    surface(lambda u, v: (HX + GD * v, -GW / 2 + GW * u, GH - 0.05 * math.sin(math.pi * u) * math.sin(math.pi * v)), GW, GD)  # roof, a little sag
    for s in (-1, 1):
        surface(lambda u, v, s=s: (HX + GD * u, s * GW / 2, GH * v), GD, GH)                               # sides
    b.obj("Net", [M["Net"]], C_GOAL, merge=False)


# ---------------------------------------------------------------- ball and marker


def ball():
    """A truncated icosahedron (12 black pentagons, 20 white hexagons), each panel inset so the seams are grooves;
    the normals are set to point straight out, so it shades as a perfect sphere."""
    bm = bmesh.new()
    bmesh.ops.create_icosphere(bm, subdivisions=1, radius=1.0)
    bmesh.ops.bevel(bm, geom=bm.verts[:], offset=100.0 / 3.0, offset_type='PERCENT', segments=1, affect='VERTICES')
    pid = bm.faces.layers.int.new("panel")  # before taking face references (a new layer invalidates them)
    panels = list(bm.faces)
    centres = {}
    for i, f in enumerate(panels):
        f[pid] = i
        centres[i] = (f.calc_center_median().normalized(), len(f.verts))
    hexes = [i for i, (c, n) in centres.items() if n == 6]
    front = max(hexes, key=lambda i: centres[i][0].dot(Vector((-0.6, -0.8, 0.25)).normalized()))
    back = min(hexes, key=lambda i: centres[i][0].dot(centres[front][0]))
    logo = {front, back}
    counts = {}
    for f in panels:
        counts[len(f.verts)] = counts.get(len(f.verts), 0) + 1
    print("[model] ball panels:", counts)
    res = bmesh.ops.inset_individual(bm, faces=panels, thickness=0.03, depth=0.0, use_even_offset=True)
    rims = set(res["faces"])
    for f in bm.faces:
        f.material_index = 2 if f in rims else (1 if len(f.verts) == 5 else 0)
    long_edges = [e for e in bm.edges if e.calc_length() > 0.12]
    bmesh.ops.subdivide_edges(bm, edges=long_edges, cuts=3, use_grid_fill=False)
    bmesh.ops.poke(bm, faces=[f for f in bm.faces if f.material_index != 2])
    # split every panel triangle in four (its edges, the shared panel/seam edges too) so the outline stays round
    panel_edges = list({e for f in bm.faces if f.material_index != 2 for e in f.edges})
    bmesh.ops.subdivide_edges(bm, edges=panel_edges, cuts=1, use_grid_fill=True)
    bmesh.ops.triangulate(bm, faces=[f for f in bm.faces if len(f.verts) > 3])
    for v in bm.verts:
        seam_only = all(f.material_index == 2 for f in v.link_faces)
        v.co = v.co.normalized() * (0.984 if seam_only else 1.0)
    uvl = bm.loops.layers.uv.new("UVMap")
    for i in logo:
        c = centres[i][0]
        up = Vector((0, 0, 1)) if abs(c.z) < 0.9 else Vector((1, 0, 0))
        right = (-c).cross(up).normalized()
        upv = right.cross(-c).normalized()
        faces = [f for f in bm.faces if f[pid] == i and f.material_index == 0]
        rad = max((v.co - c * v.co.dot(c)).length for f in faces for v in f.verts)
        for f in faces:
            f.material_index = 3
            for loop in f.loops:
                q = loop.vert.co - c * loop.vert.co.dot(c)
                loop[uvl].uv = (0.5 + q.dot(right) / (2 * rad), 0.5 + q.dot(upv) / (2 * rad))
    me = bpy.data.meshes.new("Ball")
    bm.to_mesh(me)
    bm.free()
    for m in ("BallWhite", "BallBlack", "BallSeam", "BallLogo"):
        me.materials.append(M[m])
    for p in me.polygons:
        p.use_smooth = True
    me.use_auto_smooth = True
    me.normals_split_custom_set_from_vertices([v.co.normalized() for v in me.vertices])
    ob = bpy.data.objects.new("Ball", me)
    C_BALL.objects.link(ob)
    return ob


def marker():
    """A cut gem pointing down: flat table on top, crown, long pavilion to the tip. Flat shaded."""
    b = Builder()
    n = 8
    top = [Vector((0.15 * math.cos(2 * math.pi * (i + 0.5) / n), 0.15 * math.sin(2 * math.pi * (i + 0.5) / n), 0.20)) for i in range(n)]
    gird = [Vector((0.28 * math.cos(2 * math.pi * i / n), 0.28 * math.sin(2 * math.pi * i / n), 0.09)) for i in range(n)]
    tip = Vector((0, 0, -0.38))
    ctr = Vector((0, 0, 0))
    b.face(top, up=UP)
    for i in range(n):
        j = (i + 1) % n
        b.face([gird[i], gird[j], top[i]], away=ctr)
        b.face([top[i], gird[j], top[j]], away=ctr)
        b.face([gird[i], tip, gird[j]], away=ctr)
    return b.obj("Marker", [M["Team"]], C_MARK, merge=False)


# ---------------------------------------------------------------- build, export

pitch(); lines(); slab(); island(); boards()
goal()
ball()
marker()


def export(coll, name):
    """The collection as a .glb (models/), then shrunk (quantize.py) and gzipped into src/Resources. The LED screens
    carry the small LED mask, not the full led.png (the mod draws that from the mask)."""
    led_node = M["LedScreen"].node_tree.nodes["Tex"]
    full_led = led_node.image
    led_node.image = bpy.data.images.load(TEX["led_mask"], check_existing=True)
    try:
        _export(coll, name)
    finally:
        led_node.image = full_led


def _export(coll, name):
    bpy.ops.object.select_all(action='DESELECT')
    objs = list(coll.objects)
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]
    path = os.path.join(MODELS, name + ".glb")
    kw = dict(filepath=path, export_format='GLB', use_selection=True, export_apply=True, export_texcoords=True,
              export_image_format='AUTO',
              export_normals=True, export_materials='EXPORT', export_cameras=False, export_lights=False,
              export_animations=False, export_yup=True)
    bpy.ops.export_scene.gltf(**kw)
    data = quantize.run(open(path, "rb").read())
    gz = os.path.join(RES, name + ".glb.gz")
    with gzip.open(gz, "wb", compresslevel=9) as f:
        f.write(data)
    tris = sum(len(p.vertices) - 2 for o in objs if o.type == 'MESH' for p in o.data.polygons)
    print(f"[model] {name}: {len(objs)} objects, ~{tris} triangles, glb {len(data) // 1024} KB, gz {os.path.getsize(gz) // 1024} KB")


import stadium  # noqa: E402
TEX["fan"] = os.path.join(MODELS, "tex", "fan.png")
TEX["flame"] = os.path.join(MODELS, "tex", "flame.jpg")
stadium.fan_texture(TEX["fan"])
stadium.flame_texture(TEX["flame"])
C_STAD = stadium.build(globals())
C_FAN = stadium.fan(globals())
C_FIRE = stadium.fire_shell(globals())
export(C_STAD, "stadium")
export(C_FAN, "fan")
export(C_FIRE, "fireshot")
C_FAN.hide_render = True   # they sit at the origin; the pictures place copies
C_FIRE.hide_render = True
print(f"[model] stadium seats: {len(stadium.seats())}")

import menu  # noqa: E402
C_MENU = menu.build(globals())
export(C_MENU, "menu")
C_MENU.hide_render = True  # only in the home screen pictures
export(C_ARENA, "arena")
export(C_GOAL, "goal")
export(C_BALL, "ball")
export(C_MARK, "marker")

# ---------------------------------------------------------------- preview renders (not exported)


def copy_into(src, coll, matrix, swap=None):
    ob = src.copy()
    ob.data = src.data.copy()
    if swap:
        for i, m in enumerate(ob.data.materials):
            if m and m.name in swap:
                ob.data.materials[i] = M[swap[m.name]]
    ob.matrix_world = matrix @ src.matrix_world
    ob.hide_render = False
    coll.objects.link(ob)
    return ob


for o in list(C_GOAL.objects):
    copy_into(o, C_PREV, Matrix.Rotation(math.pi, 4, 'Z'), {"Team": "PrevRed", "TeamLight": "PrevRedLight"})
ball_src = C_BALL.objects[0]
mark_src = C_MARK.objects[0]
ball_src.hide_render = True
mark_src.hide_render = True

menu.title(globals(), os.path.join(RES, "title.png"), GEIST)
bpy.ops.wm.save_as_mainfile(filepath=os.path.join(ROOT, "blender", "fihsoccer_models.blend"))

if "--stadium-pics" in ARGS:
    import preview  # noqa: E402
    P = preview.Pics(scene, os.path.join(PRIV, "pics"), TEX, {"M": M, "ball": ball_src, "marker": mark_src, "net": None})
    stadium.render_pics(globals(), P, C_FAN, C_FIRE, os.path.join(PRIV, "process"))
    stadium.render_bots(globals(), P, C_FAN)

if "--no-render" not in ARGS and "--stadium-pics" not in ARGS:
    import preview  # noqa: E402
    net_ob = next(o for o in C_GOAL.objects if o.name.startswith("Net"))
    pics = os.path.join(PRIV, "pics")
    PICS = preview.render_all(scene, pics, TEX, {"M": M, "ball": ball_src, "marker": mark_src, "net": net_ob})
    preview.texture_sheet(TEX, pics)
    preview.render_menu(PICS, os.path.join(PRIV, "process"), C_MENU)
print("[model] DONE")
