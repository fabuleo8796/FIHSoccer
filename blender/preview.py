"""FIH Soccer preview pictures (EEVEE, headless), into _private/pics/. The effects are built from the same textures
the mod uses (fx_atlas.png, fx_trail.png, led.png) with the same sizes and colours as the code, frozen at one moment.
"""
import math
import os
import random

import bpy
import numpy as np
from mathutils import Matrix, Vector

import textures

L, W, GW, GH, GD = 52.0, 34.0, 8.0, 3.6, 2.8
HX, HY, BACK = L / 2, W / 2, L / 2 + GD
RED, BLUE = (1.0, 0.16, 0.2), (0.15, 0.45, 1.0)


def lin(c):
    return tuple(x / 12.92 if x <= 0.04045 else ((x + 0.055) / 1.055) ** 2.4 for x in c)


class Pics:
    def __init__(self, scene, out, tex, models):
        self.scene, self.out, self.tex = scene, out, tex
        self.M = models["M"]
        self.ball, self.marker, self.net = models["ball"], models["marker"], models["net"]
        os.makedirs(out, exist_ok=True)
        s = scene
        s.render.engine = 'BLENDER_EEVEE'
        s.eevee.taa_render_samples = 64
        s.eevee.use_gtao = True
        s.eevee.use_soft_shadows = True
        s.eevee.shadow_cascade_size = '4096'
        s.eevee.use_bloom = True
        s.eevee.bloom_threshold = 0.95
        s.eevee.bloom_intensity = 0.06
        s.render.resolution_x, s.render.resolution_y = 1600, 900
        try:
            s.view_settings.view_transform = 'AgX'
            s.view_settings.look = 'AgX - Punchy'
        except Exception:
            pass
        world = bpy.data.worlds.new("Sky")
        world.use_nodes = True
        nt = world.node_tree
        nt.nodes["Background"].inputs["Color"].default_value = (0.36, 0.58, 0.95, 1)
        nt.nodes["Background"].inputs["Strength"].default_value = 1.1
        s.world = world
        sun = bpy.data.lights.new("Sun", 'SUN')
        sun.energy = 4.2
        sun.angle = math.radians(2.0)
        self.sun = bpy.data.objects.new("Sun", sun)
        self.sun.rotation_euler = (math.radians(46), math.radians(8), math.radians(-38))
        s.collection.objects.link(self.sun)
        cam_data = bpy.data.cameras.new("Cam")
        cam_data.clip_end = 600
        self.cam = bpy.data.objects.new("Cam", cam_data)
        s.collection.objects.link(self.cam)
        s.camera = self.cam
        self.temp = None
        self.atlas = bpy.data.images.load(tex["fx_atlas"], check_existing=True)
        self.trail = bpy.data.images.load(tex["fx_trail"], check_existing=True)
        self.fxmats = {}
        self.led_state(0, (1, 1, 1))

    # ------------------------------------------------------------ shots

    def look(self, at, target, lens):
        self.cam.location = at
        self.cam.rotation_euler = (Vector(target) - Vector(at)).to_track_quat('-Z', 'Y').to_euler()
        self.cam.data.lens = lens
        bpy.context.view_layer.update()
        mw = self.cam.matrix_world.to_3x3()
        self.right, self.up = (mw @ Vector((1, 0, 0))).normalized(), (mw @ Vector((0, 1, 0))).normalized()

    def begin(self):
        self.temp = bpy.data.collections.new("fx")
        self.scene.collection.children.link(self.temp)

    def shoot(self, name):
        self.scene.render.filepath = os.path.join(self.out, name + ".png")
        bpy.ops.render.render(write_still=True)
        print("[pics]", name)
        if self.temp:
            for o in list(self.temp.objects):
                bpy.data.objects.remove(o)
            bpy.data.collections.remove(self.temp)
            self.temp = None

    def place(self, src, matrix, materials=None):
        ob = src.copy()
        ob.data = src.data.copy()
        if materials:
            for i, m in enumerate(ob.data.materials):
                if m and m.name in materials:
                    ob.data.materials[i] = materials[m.name]
        ob.matrix_world = matrix
        ob.hide_render = False
        self.temp.objects.link(ob)
        return ob

    # ------------------------------------------------------------ LED boards (what the mod's row switch does)

    def led_state(self, row, tint, scroll=0.0):
        m = self.M["LedScreen"]
        nt = m.node_tree
        tex = nt.nodes["Tex"]
        mp = nt.nodes.get("Map")
        if mp is None:
            uv = nt.nodes.new("ShaderNodeTexCoord")
            mp = nt.nodes.new("ShaderNodeMapping")
            mp.name = "Map"
            nt.links.new(uv.outputs["UV"], mp.inputs["Vector"])
            nt.links.new(mp.outputs["Vector"], tex.inputs["Vector"])
            mix = nt.nodes.new("ShaderNodeMixRGB")
            mix.name = "Tint"
            mix.blend_type = 'MULTIPLY'
            mix.inputs["Fac"].default_value = 1.0
            nt.links.new(tex.outputs["Color"], mix.inputs["Color1"])
            b = nt.nodes["Principled BSDF"]
            nt.links.new(mix.outputs["Color"], b.inputs["Emission Color"])
            nt.links.new(mix.outputs["Color"], b.inputs["Base Color"])
            b.inputs["Emission Strength"].default_value = 1.6
        mp.inputs["Location"].default_value = (scroll, -0.25 * row, 0)
        nt.nodes["Tint"].inputs["Color2"].default_value = (*lin(tint), 1)

    # ------------------------------------------------------------ effect geometry

    def fx_mat(self, key, image, mode, strength=2.0):
        """mode: add (glow, like the mod's additive glow shader), blend (alpha), lit (alpha, lit: confetti)."""
        k = (key, mode)
        if k in self.fxmats:
            return self.fxmats[k]
        m = bpy.data.materials.new("fx " + key)
        m.use_nodes = True
        nt = m.node_tree
        nt.nodes.clear()
        out = nt.nodes.new("ShaderNodeOutputMaterial")
        t = nt.nodes.new("ShaderNodeTexImage")
        t.image = image
        vc = nt.nodes.new("ShaderNodeVertexColor")
        vc.layer_name = "Col"
        mix = nt.nodes.new("ShaderNodeMixRGB")
        mix.blend_type = 'MULTIPLY'
        mix.inputs["Fac"].default_value = 1.0
        nt.links.new(t.outputs["Color"], mix.inputs["Color1"])
        nt.links.new(vc.outputs["Color"], mix.inputs["Color2"])
        a = nt.nodes.new("ShaderNodeMath")
        a.operation = 'MULTIPLY'
        nt.links.new(t.outputs["Alpha"], a.inputs[0])
        nt.links.new(vc.outputs["Alpha"], a.inputs[1])
        tr = nt.nodes.new("ShaderNodeBsdfTransparent")
        if mode == "add":
            em = nt.nodes.new("ShaderNodeEmission")
            nt.links.new(mix.outputs["Color"], em.inputs["Color"])
            st = nt.nodes.new("ShaderNodeMath")
            st.operation = 'MULTIPLY'
            st.inputs[1].default_value = strength
            nt.links.new(a.outputs[0], st.inputs[0])
            nt.links.new(st.outputs[0], em.inputs["Strength"])
            add = nt.nodes.new("ShaderNodeAddShader")
            nt.links.new(tr.outputs[0], add.inputs[0])
            nt.links.new(em.outputs[0], add.inputs[1])
            nt.links.new(add.outputs[0], out.inputs["Surface"])
        else:
            if mode == "lit":
                sh = nt.nodes.new("ShaderNodeBsdfPrincipled")
                nt.links.new(mix.outputs["Color"], sh.inputs["Base Color"])
                sh.inputs["Roughness"].default_value = 0.5
            else:
                sh = nt.nodes.new("ShaderNodeEmission")
                nt.links.new(mix.outputs["Color"], sh.inputs["Color"])
                sh.inputs["Strength"].default_value = 1.0
            ms = nt.nodes.new("ShaderNodeMixShader")
            nt.links.new(a.outputs[0], ms.inputs["Fac"])
            nt.links.new(tr.outputs[0], ms.inputs[1])
            nt.links.new(sh.outputs[0], ms.inputs[2])
            nt.links.new(ms.outputs[0], out.inputs["Surface"])
        m.blend_method = 'BLEND'
        m.shadow_method = 'NONE'
        m.use_backface_culling = False
        self.fxmats[k] = m
        return m

    def quads(self, name, items, mat):
        """items: (centre, axis_x, axis_y, (u0, v0, u1, v1), rgba) -> one mesh of quads with a colour attribute."""
        verts, faces, uvs, cols = [], [], [], []
        for c, ax, ay, (u0, v0, u1, v1), col in items:
            c, ax, ay = Vector(c), Vector(ax), Vector(ay)
            n = len(verts)
            verts += [c - ax - ay, c + ax - ay, c + ax + ay, c - ax + ay]
            faces.append((n, n + 1, n + 2, n + 3))
            uvs += [(u0, v0), (u1, v0), (u1, v1), (u0, v1)]
            cols += [col] * 4
        self._mesh(name, verts, faces, uvs, cols, mat)

    def _mesh(self, name, verts, faces, uvs, cols, mat):
        me = bpy.data.meshes.new(name)
        me.from_pydata([tuple(v) for v in verts], [], faces)
        me.color_attributes.new("Col", 'FLOAT_COLOR', 'CORNER')
        me.uv_layers.new(name="UVMap")
        uvl, ca = me.uv_layers["UVMap"], me.color_attributes["Col"]  # fetched after both exist (adding one moves the other)
        for poly in me.polygons:
            for li in poly.loop_indices:
                vi = me.loops[li].vertex_index
                uvl.data[li].uv = uvs[vi]
                ca.data[li].color = cols[vi]
        me.materials.append(mat)
        ob = bpy.data.objects.new(name, me)
        self.temp.objects.link(ob)
        return ob

    @staticmethod
    def cell(k):
        x0, y0 = (k % 4) * 0.25, (k // 4) * 0.25
        return (x0, y0, x0 + 0.25, y0 + 0.25)

    def sprites(self, name, parts, mode, strength=2.0):
        """parts: (pos, size, cell, rgba, angle[, flip]) facing the camera, like the mod's particles."""
        items = []
        for p in parts:
            pos, size, cell, col, ang = p[:5]
            flip = p[5] if len(p) > 5 else 1.0
            cs, sn = math.cos(ang) * size, math.sin(ang) * size
            ax = (self.right * cs + self.up * sn) * flip
            ay = self.up * cs - self.right * sn
            items.append((pos, ax, ay, self.cell(cell), (*lin(col[:3]), col[3])))
        self.quads(name, items, self.fx_mat("atlas", self.atlas, mode, strength))

    def ring(self, name, pos, normal, size, rgba, strength=2.0):
        n = Vector(normal).normalized()
        e1 = n.cross(Vector((0, 0, 1)) if abs(n.z) < 0.9 else Vector((1, 0, 0))).normalized()
        e2 = n.cross(e1)
        self.quads(name, [(pos, e1 * size, e2 * size, self.cell(4), (*lin(rgba[:3]), rgba[3]))], self.fx_mat("atlas", self.atlas, "add", strength))

    def ribbon(self, name, pts, widths, alphas, fire, tile):
        """The ball's trail: a strip facing the camera, u along it, fire on the top half of fx_trail.png."""
        verts, uvs, cols, faces = [], [], [], []
        dist = 0.0
        camp = self.cam.matrix_world.translation
        for i, p in enumerate(pts):
            p = Vector(p)
            t = (Vector(pts[min(i + 1, len(pts) - 1)]) - Vector(pts[max(i - 1, 0)])).normalized()
            side = t.cross(camp - p).normalized() * widths[i]
            if i:
                dist += (p - Vector(pts[i - 1])).length
            u = dist / tile
            v0, v1 = (0.5, 1.0) if fire else (0.0, 0.5)
            verts += [p - side, p + side]
            uvs += [(u, v0), (u, v1)]
            cols += [(1, 1, 1, alphas[i])] * 2
            if i:
                k = len(verts) - 4
                faces.append((k, k + 2, k + 3, k + 1))
        self._mesh(name, verts, faces, uvs, cols, self.fx_mat("trail", self.trail, "add", 2.2))


def render_all(scene, out, tex, models):
    P = Pics(scene, out, tex, models)
    rnd = random.Random(5)
    ball, marker, net = P.ball, P.marker, P.net
    M = P.M
    blue_mats = {"Team": M["Team"]}
    red_mats = {"Team": M["PrevRed"]}

    def ball_at(pos, r, rot=(0.0, 0.0, 0.0)):
        return P.place(ball, Matrix.Translation(pos) @ Matrix.Rotation(rot[2], 4, 'Z') @ Matrix.Rotation(rot[0], 4, 'X') @ Matrix.Scale(r, 4))

    # 1. the whole arena
    P.begin()
    ball_at((0, 0, 0.75), 0.75)
    P.look((-46, -50, 24), (2, 2, -4), 30)
    P.shoot("01_arena")

    # 2. under the island (a soft light from below, so the rock reads)
    P.begin()
    fill = bpy.data.lights.new("Fill", 'SUN')
    fill.energy = 1.4
    fob = bpy.data.objects.new("Fill", fill)
    fob.rotation_euler = (math.radians(180 - 35), 0, math.radians(30))
    P.temp.objects.link(fob)
    P.look((-30, -44, -30), (0, 0, -6), 30)
    P.shoot("02_island")

    # 3. goal close-up
    P.begin()
    ball_at((23.6, 1.6, 1.15), 1.15, (0.6, 0, 0.4))
    P.look((15.5, -8.5, 3.2), (26.5, 0.6, 1.5), 26)
    P.shoot("03_goal")

    # 4. the ball (logo panel to the camera)
    P.begin()
    ball_at((0, 0, 0.75), 0.75)
    P.look((-1.6, -2.15, 1.35), (0, 0, 0.72), 50)
    P.shoot("04_ball")

    # 5. LED board close-up: the normal ticker
    P.begin()
    P.led_state(0, (1, 1, 1), 0.31)
    P.look((-6, 9.5, 1.6), (-2.5, 17, 0.8), 32)
    P.shoot("05_led_board")

    # 6. kickoff: KICKOFF on the boards, the ball on the spot, the team gems over the spawn points
    P.begin()
    P.led_state(3, (1, 1, 1), 0.12)
    ball_at((0, 0, 0.75), 0.75)
    for team, sx in ((0, -1), (1, 1)):
        for k in range(3):
            pos = Vector((sx * L * 0.28, (k - 1) * 5.0, 2.1 + 0.08 * math.sin(k * 2.1)))
            P.place(marker, Matrix.Translation(pos) @ Matrix.Rotation(k * 0.7, 4, 'Z') @ Matrix.Scale(1.0, 4), red_mats if team == 0 else blue_mats)
    P.look((-23.5, -8.0, 3.6), (-11.5, 1.5, 1.5), 30)
    P.shoot("06_kickoff")

    # 7. fire shot: a ball at ~34 m/s, fire trail, flames, sparks, smoke, the shockwave where it was hit, FIRE SHOT boards
    P.begin()
    P.look((-2.0, -9.5, 2.3), (8, 3.5, 2.2), 26)
    P.led_state(2, (1, 1, 1), 0.2)
    r = 0.75
    head = Vector((6.0, 3.0, 2.6))
    vel = Vector((26.0, 6.0, 4.0))
    pts, widths, alphas = [], [], []
    n = 26
    for i in range(n):
        t = i / (n - 1) * 0.28  # seconds back in time
        p = head - vel * t - Vector((0, 0, 0.5 * 9.81 * t * t))
        pts.append(p)
        k = i / (n - 1)
        widths.append(r * 1.5 * (1 - k) ** 0.8)
        alphas.append((1 - k) ** 1.5)
    ball_at(head, r, (1.1, 0, 0.3))
    P.ribbon("trail", pts, widths, alphas, True, r * 6)
    P.ribbon("trail glow", pts, [w * 1.8 for w in widths], [a * 0.35 for a in alphas], True, r * 9)
    back = -vel.normalized()
    parts = []
    for i in range(26):
        t = rnd.random() ** 1.4
        p = head + back * (t * 3.2) + Vector((rnd.uniform(-1, 1), rnd.uniform(-1, 1), rnd.uniform(-0.4, 1.0))) * r * 0.7 + Vector((0, 0, t * 0.8))
        col = (1.0, 0.78 - 0.5 * t, 0.32 - 0.28 * t, 0.8 * (1 - t) ** 0.8)
        parts.append((p, r * 1.5 * (0.55 + 0.5 * (1 - t)), 1, col, rnd.uniform(-0.4, 0.4)))
    P.sprites("flames", parts, "add", 1.3)
    sparks = []
    for i in range(70):
        t = rnd.random()
        p = head + back * (t * 7.0) + Vector((rnd.uniform(-1.5, 1.5), rnd.uniform(-1.5, 1.5), rnd.uniform(-0.5, 2.2)))
        sparks.append((p, 0.06 + 0.08 * rnd.random(), 6 if i % 2 else 2, (1.0, 0.8, 0.35, 0.9 * (1 - t)), rnd.uniform(0, 3)))
    P.sprites("sparks", sparks, "add", 3.0)
    smoke = []
    for i in range(16):
        t = 0.25 + 0.75 * rnd.random()
        p = head + back * (2 + t * 8) + Vector((rnd.uniform(-0.6, 0.6), rnd.uniform(-0.6, 0.6), 0.6 + t * 1.4))
        smoke.append((p, r * (1.4 + t), 3, (0.2, 0.18, 0.18, 0.35 * (1 - t * 0.6)), rnd.uniform(0, 6)))
    P.sprites("smoke", smoke, "blend")
    hit = head - vel * 0.1
    P.ring("shockwave", hit, vel, 2.6, (1.0, 0.7, 0.3, 0.75), 2.6)
    P.shoot("07_fire_shot")

    # 8. goal! the net bulges, confetti and fireworks in blue, GOAL! on the boards
    P.begin()
    P.look((9.5, -12.5, 3.6), (25, 1.5, 4.0), 26)
    P.led_state(1, BLUE, 0.05)
    net.hide_render = True
    bulged = P.place(net, net.matrix_world.copy())
    me = bulged.data
    hitp = Vector((BACK, 0.9, 1.4))
    amp = 0.6
    for v in me.vertices:
        x, y, z = v.co
        a = max(0.0, min(x - HX, BACK - x))
        b = max(0.0, min(z, GH - z))
        c = max(0.0, min(y + GW / 2, GW / 2 - y))
        mid = sorted((a, b, c))[1]
        pin = min(1.0, mid / 0.7)
        d2 = (v.co - hitp).length_squared
        k = amp * pin * math.exp(-d2 / (2 * (1 + amp) ** 2))
        v.co.x += k * 0.92
        v.co.z += k * 0.1
    ball_at((BACK - 0.75 + 0.45, 0.9, 1.3), 0.75, (0.4, 0.2, 1.0))
    conf = []
    cols = [BLUE, tuple(b + (1 - b) * 0.45 for b in BLUE), (1, 1, 1), (1.0, 0.85, 0.3)]
    for i in range(260):
        p = Vector((rnd.uniform(16, 30), rnd.uniform(-9, 9), rnd.uniform(0.6, 10.5)))
        col = cols[i % 4]
        conf.append((p, 0.11 + 0.05 * rnd.random(), 5, (*col, 1.0), rnd.uniform(0, 6.28), math.cos(rnd.uniform(0, 6.28))))
    P.sprites("confetti", conf, "lit")
    fw = []
    for cx, cy, cz, rad in ((21.0, -4.5, 8.6, 2.8), (24.0, 4.0, 9.4, 3.2), (17.5, 3.0, 7.0, 2.4)):
        for i in range(90):
            d = Vector((rnd.gauss(0, 1), rnd.gauss(0, 1), rnd.gauss(0, 1))).normalized()
            for k in range(3):  # a short streak per spark
                p = Vector((cx, cy, cz)) + d * rad * (1 - k * 0.07) + Vector((0, 0, -0.25 * k))
                c = BLUE if i % 3 else (1, 1, 1)
                fw.append((p, 0.16 - 0.04 * k, 6, (*c, 0.9 - 0.25 * k), 0.0))
        fw.append((Vector((cx, cy, cz)), rad * 1.15, 4, (*BLUE, 0.35), 0.0))
    P.sprites("fireworks", fw, "add", 3.0)
    P.shoot("08_goal")
    net.hide_render = False

    # 9. a hard bounce (and the double jump's ring): grass bits, dust, a ring on the grass
    P.begin()
    P.look((-13.0, -8.5, 2.2), (-7.6, -1.6, 0.7), 34)
    P.led_state(0, (1, 1, 1), 0.55)
    pos = Vector((-8.0, -2.0, 0.75))
    ball_at(pos + Vector((0.3, 0.1, 0.25)), 0.75, (0.3, 0.5, 0))
    P.ring("ground ring", pos + Vector((0, 0, 0.03)), (0, 0, 1), 2.1, (1, 1, 1, 0.5), 1.6)
    blades = []
    for i in range(30):
        a = rnd.uniform(0, 6.28)
        d = rnd.uniform(0.3, 1.6)
        p = pos + Vector((math.cos(a) * d, math.sin(a) * d, rnd.uniform(0.05, 1.4)))
        g = rnd.uniform(0.75, 1.0)
        blades.append((p, 0.1 + 0.06 * rnd.random(), 8, (0.22 * g, 0.62 * g, 0.2 * g, 1.0), rnd.uniform(0, 6.28)))
    P.sprites("blades", blades, "lit")
    dust = []
    for i in range(9):
        a = rnd.uniform(0, 6.28)
        p = pos + Vector((math.cos(a) * 0.9, math.sin(a) * 0.9, 0.25 + rnd.uniform(0, 0.4)))
        dust.append((p, 0.7 + 0.4 * rnd.random(), 3, (0.78, 0.74, 0.62, 0.32), rnd.uniform(0, 6)))
    P.sprites("dust", dust, "blend")
    P.shoot("09_bounce")
    return P


def menu_camera(theta, radius=50.0, height=14.0, shift=10.0):
    """The home screen's camera (the same maths as the mod's MenuScene): orbiting the pitch, aimed a little left of
    the centre so the pitch sits on the right of the screen, clear of the menu."""
    pos = Vector((radius * math.cos(theta), radius * math.sin(theta), height))
    f = (Vector((0, 0, 0)) - pos).normalized()
    right = f.cross(Vector((0, 0, 1))).normalized()
    return pos, Vector((0, 0, 2.0)) - right * shift


def render_menu(P, out, menu_coll):
    """The home screen's world: wide establishing shot, then the exact menu framing (clean, and at a goal)."""
    P.out = out
    os.makedirs(out, exist_ok=True)
    menu_coll.hide_render = False
    # the mod's home-screen camera has no post-processing: no tonemapping, no bloom
    P.scene.view_settings.view_transform = 'Standard'
    P.scene.view_settings.look = 'None'
    P.scene.eevee.use_bloom = False
    P.sun.data.shadow_cascade_max_distance = 120
    P.cam.data.clip_end = 1500
    rnd = random.Random(9)
    M = P.M
    red_mats, blue_mats = {"Team": M["PrevRed"]}, {"Team": M["Team"]}

    def ball_at(pos, r=0.75):
        return P.place(P.ball, Matrix.Translation(pos) @ Matrix.Rotation(0.7, 4, 'Z') @ Matrix.Scale(r, 4))

    def gems(ball_pos):
        for team, mats, base in ((0, red_mats, Vector((-6, 0, 0))), (1, blue_mats, Vector((6, 0, 0)))):
            for k, off in enumerate(((-3.0, -4.0), (-1.0, 3.5), (2.5, -1.0))):
                p = ball_pos + base * (0.6 + 0.25 * k) + Vector((off[0] * (1 if team else -1), off[1], 1.6 + 0.15 * k))
                P.place(P.marker, Matrix.Translation(p) @ Matrix.Rotation(k * 0.9 + team, 4, 'Z') @ Matrix.Scale(2.0, 4), mats)

    # establishing shot: the island in its sky, clouds, far islands
    P.begin()
    P.led_state(0, (1, 1, 1), 0.2)
    ball_at((0, 0, 0.75))
    P.look((-95, -120, 38), (0, 0, -6), 30)
    P.shoot("03_menu_world")

    # the menu framing, clean
    P.begin()
    pos, target = menu_camera(math.radians(235))
    P.look(tuple(pos), tuple(target), 24)
    bp = Vector((-3.0, 2.0, 0.75))
    ball_at(bp)
    gems(bp)
    P.shoot("04_menu_background")

    # the menu framing at a demo goal: GOAL! on the boards, confetti, fireworks
    P.begin()
    pos, target = menu_camera(math.radians(205))
    P.look(tuple(pos), tuple(target), 24)
    P.led_state(1, (0.15, 0.45, 1.0), 0.05)
    ball_at((27.6, 0.6, 1.2))
    conf = []
    cols = [(0.15, 0.45, 1.0), (0.53, 0.70, 1.0), (1, 1, 1), (1.0, 0.85, 0.3)]
    for i in range(320):
        p = Vector((rnd.uniform(14, 30), rnd.uniform(-10, 10), rnd.uniform(0.6, 12)))
        conf.append((p, 0.16 + 0.06 * rnd.random(), 5, (*cols[i % 4], 1.0), rnd.uniform(0, 6.28), math.cos(rnd.uniform(0, 6.28))))
    P.sprites("confetti", conf, "lit")
    fw = []
    for cx, cy, cz, rad in ((20.0, -5.0, 11.0, 3.4), (24.0, 4.0, 13.0, 3.8)):
        for i in range(110):
            d = Vector((rnd.gauss(0, 1), rnd.gauss(0, 1), rnd.gauss(0, 1))).normalized()
            for k in range(3):
                c = (0.15, 0.45, 1.0) if i % 3 else (1, 1, 1)
                fw.append((Vector((cx, cy, cz)) + d * rad * (1 - k * 0.07) + Vector((0, 0, -0.25 * k)), 0.2 - 0.05 * k, 6, (*c, 0.9 - 0.25 * k), 0.0))
        fw.append((Vector((cx, cy, cz)), rad * 1.15, 4, (0.15, 0.45, 1.0, 0.35), 0.0))
    P.sprites("fireworks", fw, "add", 3.0)
    P.shoot("05_menu_background_goal")
    P.led_state(0, (1, 1, 1), 0.2)


def texture_sheet(tex, out):
    """Every texture side by side on a dark card (the alpha ones over a checker)."""
    def load(path):
        img = bpy.data.images.load(path, check_existing=False)  # a copy: removing a shared one blanks the materials
        w, h = img.size
        px = np.array(img.pixels[:], dtype=np.float32).reshape(h, w, 4)
        bpy.data.images.remove(img)
        return px

    def fit(px, size):
        h, w = px.shape[:2]
        s = min(size[0] / w, size[1] / h)
        nw, nh = max(1, int(w * s)), max(1, int(h * s))
        ys = (np.arange(nh) / s).astype(int).clip(0, h - 1)
        xs = (np.arange(nw) / s).astype(int).clip(0, w - 1)
        return px[ys][:, xs]

    W, H = 1600, 1000
    sheet = np.zeros((H, W, 4), np.float32)
    sheet[..., :3] = (0.07, 0.08, 0.1)
    sheet[..., 3] = 1
    cells = [("grass", 20, 520, 500, 250), ("rock", 540, 520, 460, 460), ("soil", 1020, 760, 220, 220),
             ("ball_logo", 1260, 760, 220, 220), ("led", 20, 20, 980, 490), ("fx_atlas", 1020, 280, 460, 460),
             ("fx_trail", 1020, 20, 560, 250)]
    for key, x, y, w, h in cells:
        px = fit(load(tex[key]), (w, h))
        ph, pw = px.shape[:2]
        if key.startswith("fx"):
            yy, xx = np.mgrid[0:ph, 0:pw]
            chk = (((yy // 16) + (xx // 16)) % 2)[..., None] * 0.08 + 0.12
            px = px.copy()
            px[..., :3] = px[..., :3] * px[..., 3:4] + chk * (1 - px[..., 3:4])
            px[..., 3] = 1
        sheet[y:y + ph, x:x + pw] = px
    textures.save(sheet[..., :3], os.path.join(out, "10_textures.png"), 'PNG')
