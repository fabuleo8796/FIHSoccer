"""FIH Soccer home screen assets (run from model.py, which passes its namespace):

    menu.glb   the world around the pitch on the home screen: a sky dome (sky.png gradient, drawn unlit), soft
               low-poly clouds, a few small floating islands far away
    title.png  the 3D title lockup: FIH (red) over SOCCER (green), extruded and bevelled in Geist, with the ball

Axes as in model.py (Blender Z up; the mod reads Unity = (bx, bz, by)).
"""
import math
import os
import random

import bmesh
import bpy
import numpy as np
from mathutils import Matrix, Vector

import textures


def build(ns):
    Builder, M, mat, tex_mat, set_uvs = ns["Builder"], ns["M"], ns["mat"], ns["tex_mat"], ns["set_uvs"]
    coll = bpy.data.collections.new("menu")
    bpy.context.scene.collection.children.link(coll)
    rnd = random.Random(21)

    # ---- sky dome: inward faces, v = elevation (0 straight down, 1 straight up)
    tex_mat("Sky", "sky", 1.0, emit=True)
    M["Sky"].shadow_method = 'NONE'  # a closed dome would shade the whole island
    b = Builder()
    R, seg, rings = 700.0, 48, 24
    pt = lambda j, i: Vector((R * math.cos(math.pi * (j / rings - 0.5)) * math.cos(2 * math.pi * i / seg),
                              R * math.cos(math.pi * (j / rings - 0.5)) * math.sin(2 * math.pi * i / seg),
                              R * math.sin(math.pi * (j / rings - 0.5))))
    for j in range(rings):
        for i in range(seg):
            q = [pt(j, i), pt(j, i + 1), pt(j + 1, i + 1), pt(j + 1, i)]
            b.face(q, 0, away=None, up=None)
            n = (q[2] - q[0]).cross(q[3] - q[1])  # the diagonals: fine for the pole quads too
            if n.dot(sum(q, Vector()) / 4) > 0:  # make it face inward
                b.f[-1] = tuple(reversed(b.f[-1]))
    sky = b.obj("SkyDome", [M["Sky"]], coll, merge=True)
    sky.data.materials[0].shadow_method = 'NONE'
    set_uvs(sky, lambda co, n, mi: (0.5, max(0.002, min(0.998, 0.5 + math.asin(max(-1.0, min(1.0, co.z / R))) / math.pi))))

    # ---- clouds: clusters of squashed icospheres, smooth, flat-ish bottoms
    mat("Cloud", (0.97, 0.98, 1.0), 1.0)
    bm = bmesh.new()
    spots = []
    for k in range(11):
        a = 2 * math.pi * k / 11 + rnd.uniform(-0.2, 0.2)
        d = rnd.uniform(140, 300)
        spots.append(Vector((math.cos(a) * d, math.sin(a) * d, rnd.uniform(-45, 55))))
    for c in spots:
        size = rnd.uniform(9, 20)
        for s in range(rnd.randint(5, 8)):
            off = Vector((rnd.uniform(-1.6, 1.6), rnd.uniform(-0.8, 0.8), rnd.uniform(0, 0.6))) * size
            r = size * rnd.uniform(0.45, 0.8) * (1 - 0.25 * abs(off.x) / (1.6 * size))
            res = bmesh.ops.create_icosphere(bm, subdivisions=1, radius=r, matrix=Matrix.Translation(c + off))
            for v in res["verts"]:
                if v.co.z < c.z + off.z - r * 0.25:  # flatten the bottom
                    v.co.z = c.z + off.z - r * 0.25 - (v.co.z - (c.z + off.z - r * 0.25)) * 0.15
                v.co.z = c.z + off.z + (v.co.z - c.z - off.z) * 0.72
    me = bpy.data.meshes.new("Clouds")
    bm.to_mesh(me)
    bm.free()
    me.materials.append(M["Cloud"])
    for p in me.polygons:
        p.use_smooth = True
    clouds = bpy.data.objects.new("Clouds", me)
    coll.objects.link(clouds)

    # ---- small floating islands far away (plain colours: too far for textures)
    mat("IslandGrass", (0.25, 0.62, 0.24), 0.95)
    mat("IslandRock", (0.62, 0.53, 0.45), 0.95)
    b = Builder()
    for k in range(5):
        a = 2 * math.pi * (k + 0.5) / 5 + rnd.uniform(-0.3, 0.3)
        d = rnd.uniform(170, 280)
        c = Vector((math.cos(a) * d, math.sin(a) * d, rnd.uniform(-70, -15)))
        rad = rnd.uniform(10, 20)
        n = 10
        top = [c + Vector((math.cos(2 * math.pi * i / n) * rad * rnd.uniform(0.85, 1.1), math.sin(2 * math.pi * i / n) * rad * rnd.uniform(0.85, 1.1), 0)) for i in range(n)]
        mid = [c + (p - c) * 0.65 + Vector((0, 0, -rad * 0.5 + rnd.uniform(-0.3, 0.3) * rad * 0.2)) for p in top]
        tip = c + Vector((rnd.uniform(-1, 1), rnd.uniform(-1, 1), -rad * 1.6))
        b.face(top, 0, up=Vector((0, 0, 1)))
        for i in range(n):
            j = (i + 1) % n
            b.face([top[i], mid[i], mid[j], top[j]], 1, away=c)
            b.face([mid[i], tip, mid[j]], 1, away=c + Vector((0, 0, -rad * 0.4)))
    b.obj("Far islands", [M["IslandGrass"], M["IslandRock"]], coll, merge=False)
    return coll


def title(ns, out_path, font):
    """Renders the title lockup on a transparent background (its own scene, so the main one is untouched)."""
    M = ns["M"]
    sc = bpy.data.scenes.new("Title")
    sc.render.engine = 'BLENDER_EEVEE'
    sc.eevee.taa_render_samples = 64
    sc.eevee.use_soft_shadows = True
    sc.eevee.use_gtao = True
    sc.eevee.gtao_distance = 0.4
    sc.render.film_transparent = True
    sc.render.resolution_x, sc.render.resolution_y = 1100, 460
    sc.view_settings.view_transform = 'Standard'
    w = bpy.data.worlds.new("TitleWorld")
    w.use_nodes = True
    w.node_tree.nodes["Background"].inputs[0].default_value = (0.6, 0.7, 0.9, 1)
    w.node_tree.nodes["Background"].inputs[1].default_value = 0.9
    sc.world = w

    def lin(c):
        return tuple(x / 12.92 if x <= 0.04045 else ((x + 0.055) / 1.055) ** 2.4 for x in c)

    def face_mat(name, rgb, side):
        m = bpy.data.materials.new(name)
        m.use_nodes = True
        nt = m.node_tree
        bsdf = nt.nodes["Principled BSDF"]
        # front faces bright, the extruded sides a darker shade (geometry normal facing the camera = front)
        geo = nt.nodes.new("ShaderNodeNewGeometry")
        sep = nt.nodes.new("ShaderNodeSeparateXYZ")
        nt.links.new(geo.outputs["Normal"], sep.inputs[0])
        ramp = nt.nodes.new("ShaderNodeValToRGB")
        ramp.color_ramp.elements[0].position = 0.55
        ramp.color_ramp.elements[0].color = (*lin(side), 1)
        ramp.color_ramp.elements[1].position = 0.75
        ramp.color_ramp.elements[1].color = (*lin(rgb), 1)
        neg = nt.nodes.new("ShaderNodeMath")
        neg.operation = 'MULTIPLY'
        neg.inputs[1].default_value = -1.0
        nt.links.new(sep.outputs["Y"], neg.inputs[0])
        nt.links.new(neg.outputs[0], ramp.inputs["Fac"])
        nt.links.new(ramp.outputs["Color"], bsdf.inputs["Base Color"])
        nt.links.new(ramp.outputs["Color"], bsdf.inputs["Emission Color"])
        bsdf.inputs["Emission Strength"].default_value = 0.35
        bsdf.inputs["Roughness"].default_value = 0.35
        return m

    red = face_mat("TitleRed", (1.0, 0.2, 0.28), (0.55, 0.04, 0.09))
    green = face_mat("TitleGreen", (0.2, 1.0, 0.4), (0.03, 0.42, 0.14))
    white = face_mat("TitleWhite", (1, 1, 1), (0.55, 0.6, 0.7))

    def text(body, size, m, at, extrude=0.16, spacing=1.0):
        cu = bpy.data.curves.new(body, 'FONT')
        cu.body = body
        if font:
            cu.font = font
        cu.size = size
        cu.extrude = extrude
        cu.bevel_depth = 0.028
        cu.bevel_resolution = 3
        cu.shear = 0.12
        cu.space_character = spacing
        cu.align_x = 'LEFT'
        cu.align_y = 'BOTTOM'
        cu.materials.append(m)
        ob = bpy.data.objects.new(body, cu)
        ob.rotation_euler = (math.pi / 2, 0, 0)  # stand up, facing -Y (the camera)
        ob.location = at
        sc.collection.objects.link(ob)
        sc.view_layers[0].update()
        return ob

    fih = text("FIH", 2.6, red, (0, 0, 0.62))
    soc = text("SOCCER", 1.08, green, (0.08, 0, 0.0), 0.12, 1.12)
    sc.view_layers[0].update()

    def bounds(ob):
        dg = sc.view_layers[0].depsgraph
        dg.update()
        me = bpy.data.meshes.new_from_object(ob.evaluated_get(dg))
        pts = [ob.matrix_world @ v.co for v in me.vertices]
        bpy.data.meshes.remove(me)
        return min(p.x for p in pts), max(p.x for p in pts), min(p.z for p in pts), max(p.z for p in pts)

    f0, f1, fz0, fz1 = bounds(fih)
    s0, s1, sz0, sz1 = bounds(soc)
    print("[menu] bounds FIH", (f0, f1, fz0, fz1), "SOCCER", (s0, s1, sz0, sz1))
    # the ball, flying in from the right of FIH
    ball = ns["C_BALL"].objects[0]
    bob = ball.copy()
    bob.data = ball.data.copy()
    bob.hide_render = False
    r = (fz1 - fz0) * 0.36
    bob.matrix_world = Matrix.Translation((f1 + r * 1.25, -0.2, fz0 + (fz1 - fz0) * 0.58)) @ Matrix.Rotation(0.5, 4, 'Z') @ Matrix.Rotation(-0.4, 4, 'X') @ Matrix.Scale(r, 4)
    sc.collection.objects.link(bob)
    # speed streaks behind the ball (white, tapered)
    for k, (dz, ln) in enumerate(((0.35, 1.5), (0.0, 2.1), (-0.35, 1.2))):
        bm = bmesh.new()
        bmesh.ops.create_cone(bm, cap_ends=True, segments=12, radius1=0.05, radius2=0.012, depth=ln)
        me = bpy.data.meshes.new("Streak")
        bm.to_mesh(me)
        bm.free()
        me.materials.append(white)
        st = bpy.data.objects.new("Streak", me)
        st.matrix_world = Matrix.Translation((f1 + r * 1.25 + r + 0.15 + ln / 2, 0.05, fz0 + (fz1 - fz0) * 0.58 + dz * r)) @ Matrix.Rotation(-math.pi / 2, 4, 'Y')
        sc.collection.objects.link(st)

    sun = bpy.data.lights.new("TitleSun", 'SUN')
    sun.energy = 3.2
    so = bpy.data.objects.new("TitleSun", sun)
    so.rotation_euler = (math.radians(55), math.radians(-10), math.radians(-25))
    sc.collection.objects.link(so)
    cam_d = bpy.data.cameras.new("TitleCam")
    cam_d.type = 'ORTHO'
    cam = bpy.data.objects.new("TitleCam", cam_d)
    sc.collection.objects.link(cam)
    x0 = min(f0, s0) - 0.25
    x1 = f1 + r * 2.6 + 2.4
    z0, z1 = min(sz0, fz0) - 0.25, max(fz1, sz1) + 0.35
    cam_d.ortho_scale = max(x1 - x0, (z1 - z0) * 1100 / 460)
    cam.location = ((x0 + x1) / 2, -20, (z0 + z1) / 2)
    cam.rotation_euler = (math.pi / 2, 0, 0)  # level: a tilt would shift the frame
    sc.camera = cam
    sc.render.filepath = out_path
    bpy.ops.render.render(write_still=True, scene=sc.name)
    # fewer distinct colours, so the PNG stays small in the DLL
    img = bpy.data.images.load(out_path)
    w_, h_ = img.size
    px = np.array(img.pixels[:], dtype=np.float32).reshape(h_, w_, 4)
    bpy.data.images.remove(img)
    px[..., :3] = np.round(px[..., :3] * 48) / 48
    px[..., 3] = np.round(px[..., 3] * 64) / 64
    textures.save(px, out_path, 'PNG')
    print("[menu] title", os.path.getsize(out_path) // 1024, "KB")
