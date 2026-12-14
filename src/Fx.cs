using System;
using System.Collections.Generic;
using System.IO;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;
using NV3 = System.Numerics.Vector3;
using Object = UnityEngine.Object;

namespace FIHSoccer;

/// Shared drawing bits: vector helpers (maths in System.Numerics, Unity types only at the edges, as in Flippy Auras),
/// materials on the game's own shaders, meshes built in code (no CreatePrimitive), textures drawn in code, and our own
/// particles (the game build strips ParticleSystem's modules).
internal static class Fx
{
    internal static Vector3 V(NV3 v) => new Vector3 { x = v.X, y = v.Y, z = v.Z };
    internal static Vector3 V(float x, float y, float z) => new Vector3 { x = x, y = y, z = z };
    internal static NV3 N(Vector3 v) => new NV3(v.x, v.y, v.z);
    internal static Color C(float r, float g, float b, float a = 1f) => new Color { r = r, g = g, b = b, a = a };

    // ---------------------------------------------------------------- shaders and materials

    static Shader lit, unlit, glow;
    static readonly Dictionary<string, Shader> found = new();
    static AssetBundleCreateRequest bundleLoad;
    static AssetBundle glowBundle;

    /// The mod is being switched off: let go of our glow bundle so it can load again (its shader stays alive, since
    /// Flippy Auras may be drawing with the same one).
    internal static void UnloadGlow()
    {
        if (glowBundle != null) glowBundle.Unload(false);
        glowBundle = null;
    }
    static AssetBundleRequest shaderLoad;
    static int glowStep; // 0 not started, 1 bundle loading, 2 shader loading, 3 done

    static Shader FindShader(params string[] names)
    {
        foreach (var n in names)
        {
            if (found.TryGetValue(n, out var cached) && cached != null) return cached;
            Shader s = null;
            try { s = Shader.Find(n); } catch { }
            if (s == null)
            {
                try
                {
                    foreach (var any in Resources.FindObjectsOfTypeAll<Shader>())
                        if (any != null && any.name == n) { s = any; break; }
                }
                catch { }
            }
            if (s != null) { found[n] = s; return s; }
        }
        return null;
    }

    /// The glow shader (Flippy Auras' or our own copy) is loaded: additive effects look right.
    internal static bool GlowReady => glow != null;

    internal static Shader LitShader => lit ??= FindShader("Universal Render Pipeline/Lit", "Universal Render Pipeline/Simple Lit", "Universal Render Pipeline/Unlit", "Sprites/Default");
    internal static Shader UnlitShader => unlit ??= FindShader("Sprites/Default", "Universal Render Pipeline/Unlit");

    /// Flippy Auras' glow shader: already loaded when Auras runs, otherwise from our own copy of its bundle (loaded
    /// with LoadFromFileAsync, a step per frame: kit trap 19).
    internal static void TickGlow()
    {
        if (glowStep == 3) return;
        try
        {
            switch (glowStep)
            {
                case 0:
                    glowStep = 3;
                    glow = FindShader("FlippyAuras/Glow");
                    if (glow != null) { Plugin.Logger.LogInfo("glow shader: Flippy Auras' one is loaded, using it"); UpgradeGlow(); return; }
                    var path = Path.Combine(Plugin.Folder, "fihsoccer_glow");
                    if (!File.Exists(path)) throw new Exception("missing " + path);
                    bundleLoad = AssetBundle.LoadFromFileAsync(path);
                    glowStep = 1;
                    break;
                case 1:
                    if (!bundleLoad.isDone) return;
                    glowStep = 3;
                    var bundle = glowBundle = bundleLoad.assetBundle;
                    bundleLoad = null;
                    if (bundle == null) { glow = FindShader("FlippyAuras/Glow"); throw new Exception("bundle didn't load (another copy may be loaded)"); }
                    shaderLoad = bundle.LoadAllAssetsAsync(Il2CppType.Of<Shader>());
                    glowStep = 2;
                    break;
                case 2:
                    if (!shaderLoad.isDone) return;
                    glowStep = 3;
                    var assets = shaderLoad.allAssets;
                    shaderLoad = null;
                    glow = assets != null && assets.Length > 0 ? assets[0].TryCast<Shader>() : null;
                    if (glow != null) { glow.hideFlags = HideFlags.HideAndDontSave; Plugin.Logger.LogInfo("glow shader loaded: " + glow.name); UpgradeGlow(); }
                    break;
            }
        }
        catch (Exception e)
        {
            glowStep = 3;
            Plugin.Logger.LogWarning("glow shader: " + e.Message + (glow != null ? " (found it anyway)" : " (fire falls back to Sprites/Default)"));
        }
    }

    internal static Material Lit(Color color, Texture2D texture = null, float smooth = 0.25f)
    {
        var m = new Material(LitShader) { hideFlags = HideFlags.HideAndDontSave };
        Paint(m, color);
        if (texture != null) { m.mainTexture = texture; if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", texture); }
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smooth);
        if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0f);
        return m;
    }

    internal static Material Unlit(Color color, Texture2D texture = null)
    {
        var m = new Material(UnlitShader) { hideFlags = HideFlags.HideAndDontSave };
        Paint(m, color);
        if (texture != null) m.mainTexture = texture;
        m.renderQueue = 3000;
        return m;
    }

    /// Opaque, unlit, textured (the LED screens): URP's Unlit, which draws in the normal opaque pass.
    internal static Material UnlitOpaque(Color color, Texture2D texture)
    {
        var shader = FindShader("Universal Render Pipeline/Unlit", "Unlit/Texture", "Sprites/Default");
        var m = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        Paint(m, color);
        if (texture != null) { m.mainTexture = texture; if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", texture); }
        return m;
    }

    static readonly List<(Material m, bool additive)> waitingForGlow = new();

    /// The glow material; made before the glow shader is ready (the home screen comes first), it starts on the sprite
    /// shader and moves to the glow shader once that loads.
    internal static Material Glow(Texture2D texture, bool additive)
    {
        var shader = glow != null ? glow : UnlitShader;
        var m = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        if (glow == null) waitingForGlow.Add((m, additive));
        GlowSettings(m, texture, additive);
        return m;
    }

    static void GlowSettings(Material m, Texture2D texture, bool additive)
    {
        m.mainTexture = texture;
        if (m.HasProperty("_Intensity")) m.SetFloat("_Intensity", additive ? 1.6f : 1f);
        if (m.HasProperty("_Additive")) m.SetFloat("_Additive", additive ? 1f : 0f);
        if (m.HasProperty("_Billboard")) m.SetFloat("_Billboard", 0f); // we turn the quads ourselves
        m.renderQueue = 3100;
    }

    static void UpgradeGlow()
    {
        if (glow == null) return;
        foreach (var (m, additive) in waitingForGlow)
        {
            if (m == null) continue;
            var tex = m.mainTexture != null ? m.mainTexture.TryCast<Texture2D>() : null;
            m.shader = glow;
            GlowSettings(m, tex, additive);
        }
        if (waitingForGlow.Count > 0) Plugin.Logger.LogInfo($"moved {waitingForGlow.Count} effect materials to the glow shader");
        waitingForGlow.Clear();
    }

    internal static void Paint(Material m, Color c)
    {
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
        if (m.HasProperty("_Color")) m.SetColor("_Color", c);
    }

    // ---------------------------------------------------------------- textures

    internal static Texture2D Texture(int w, int h, Func<int, int, Color32> pixel, bool clamp = false)
    {
        var px = new Color32[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                px[y * w + x] = pixel(x, y);
        var t = new Texture2D(w, h, TextureFormat.RGBA32, true) { hideFlags = HideFlags.HideAndDontSave };
        t.wrapMode = clamp ? TextureWrapMode.Clamp : TextureWrapMode.Repeat;
        t.filterMode = FilterMode.Trilinear;
        t.anisoLevel = 4;
        t.SetPixels32(px);
        t.Apply(true, false);
        return t;
    }

    internal static Color32 C32(float r, float g, float b, float a = 1f) =>
        new Color32((byte)(Mathf.Clamp01(r) * 255), (byte)(Mathf.Clamp01(g) * 255), (byte)(Mathf.Clamp01(b) * 255), (byte)(Mathf.Clamp01(a) * 255));

    /// A PNG/JPEG (from Blender) as a texture with mipmaps.
    internal static Texture2D TextureFromFile(byte[] file, string name, int aniso, bool clamp = false)
    {
        var rgba = Picture.Decode(file, out int w, out int h);
        var px = new Color32[w * h];
        for (int i = 0, k = 0; i < px.Length; i++, k += 4) px[i] = new Color32 { r = rgba[k], g = rgba[k + 1], b = rgba[k + 2], a = rgba[k + 3] };
        var t = new Texture2D(w, h, TextureFormat.RGBA32, true) { name = name, hideFlags = HideFlags.HideAndDontSave };
        t.wrapMode = clamp ? TextureWrapMode.Clamp : TextureWrapMode.Repeat;
        t.filterMode = FilterMode.Trilinear;
        t.anisoLevel = aniso;
        t.SetPixels32(px);
        t.Apply(true, true);
        return t;
    }

    /// The LED boards' picture from led_mask.png (one pixel per LED, made by blender/textures.py): every LED an 8 px
    /// dot with a hot core, the dark ones dim, a soft glow round the lit ones, two dark rows between the messages. The
    /// same maths Blender uses for led.png, which is 120 KB as a file and so isn't put in the DLL.
    internal static Texture2D LedFromMask(byte[] rgba, int mw, int mh, string name)
    {
        const int P = 8, R = 6;
        int W = mw * P, H = mh * P, bandH = 16 * P;
        float[] bg = { 0.012f, 0.016f, 0.03f }, dim = { 0.055f, 0.06f, 0.08f };
        var lit = new float[W * H * 3];
        var on = new bool[mw * mh];
        for (int m = 0; m < mw * mh; m++) on[m] = Math.Max(rgba[m * 4], Math.Max(rgba[m * 4 + 1], rgba[m * 4 + 2])) > 3;
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                int m = (y / P) * mw + x / P, k = (y * W + x) * 3;
                if (!on[m]) continue;
                lit[k] = rgba[m * 4] / 255f; lit[k + 1] = rgba[m * 4 + 1] / 255f; lit[k + 2] = rgba[m * 4 + 2] / 255f;
            }
        // the glow: a 13 x 13 box blur of the lit colours, wrapping along the width and round each message's band
        var row = new float[W * H * 3];
        for (int y = 0; y < H; y++)
            for (int c = 0; c < 3; c++)
            {
                float sum = 0f;
                for (int s = -R; s <= R; s++) sum += lit[(y * W + ((s % W) + W) % W) * 3 + c];
                for (int x = 0; x < W; x++)
                {
                    row[(y * W + x) * 3 + c] = sum / (2 * R + 1);
                    sum += lit[(y * W + (x + R + 1) % W) * 3 + c] - lit[(y * W + ((x - R) % W + W) % W) * 3 + c];
                }
            }
        var glow = new float[W * H * 3];
        for (int b0 = 0; b0 < H; b0 += bandH)
            for (int x = 0; x < W; x++)
                for (int c = 0; c < 3; c++)
                {
                    float sum = 0f;
                    for (int s = -R; s <= R; s++) sum += row[((b0 + ((s % bandH) + bandH) % bandH) * W + x) * 3 + c];
                    for (int y = 0; y < bandH; y++)
                    {
                        glow[((b0 + y) * W + x) * 3 + c] = sum / (2 * R + 1);
                        sum += row[((b0 + (y + R + 1) % bandH) * W + x) * 3 + c] - row[((b0 + ((y - R) % bandH + bandH) % bandH) * W + x) * 3 + c];
                    }
                }
        var px = new Color32[W * H];
        for (int y = 0; y < H; y++)
        {
            int inBand = y % bandH;
            bool edge = inBand < 2 || inBand >= bandH - 2;
            float dy = (y % P) - (P - 1) / 2f;
            for (int x = 0; x < W; x++)
            {
                float dx = (x % P) - (P - 1) / 2f, d = MathF.Sqrt(dx * dx + dy * dy);
                float dotOn = Math.Clamp(3.4f - d, 0f, 1f), dotOff = Math.Clamp(2.7f - d, 0f, 1f), hot = Math.Clamp(1.6f - d, 0f, 1f);
                bool l = on[(y / P) * mw + x / P];
                int k = (y * W + x) * 3;
                byte Ch(int c)
                {
                    float v = edge ? bg[c] : (l ? dotOn * lit[k + c] + hot * 0.45f : dotOff * dim[c]) + glow[k + c] * 0.28f;
                    return (byte)(Math.Clamp(Math.Max(bg[c], v), 0f, 1f) * 255f + 0.5f);
                }
                px[y * W + x] = new Color32 { r = Ch(0), g = Ch(1), b = Ch(2), a = 255 };
            }
        }
        var t = new Texture2D(W, H, TextureFormat.RGBA32, true) { name = name, hideFlags = HideFlags.HideAndDontSave };
        t.wrapMode = TextureWrapMode.Repeat;
        t.filterMode = FilterMode.Trilinear;
        t.anisoLevel = 4;
        t.SetPixels32(px);
        t.Apply(true, true);
        return t;
    }

    internal static Texture2D EmbeddedTexture(string resource, bool clamp)
    {
        try
        {
            using var s = typeof(Fx).Assembly.GetManifestResourceStream(resource);
            if (s == null) return null;
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            return TextureFromFile(ms.ToArray(), "FIHSoccer " + resource, 1, clamp);
        }
        catch (Exception e)
        {
            Plugin.Logger.LogWarning($"{resource}: {e.Message}");
            return null;
        }
    }

    static Texture2D atlas, trail;
    internal const int Dot = 0, Flame = 1, Spark = 2, Puff = 3, Ring = 4, Confetti = 5, Ember = 6, Streak = 7, Blade = 8;

    /// The effect sprites made in Blender (fx_atlas.png, 4 x 4 cells), or the old code-drawn ones if that fails.
    internal static Texture2D Atlas => atlas ??= EmbeddedTexture("fx_atlas.png", true) ?? CodeAtlas();

    /// The ball's trail strip (fx_trail.png): fire on the top half, air on the bottom half.
    internal static Texture2D TrailTexture => trail ??= EmbeddedTexture("fx_trail.png", false) ?? Atlas;

    /// 4x4 cells of 64 px: a soft dot, a flame tongue, a spark star, a smoke puff, a ring.
    static Texture2D CodeAtlas() => Texture(256, 256, (x, y) =>
    {
        int cell = x / 64 + (y / 64) * 4;
        float u = (x % 64 + 0.5f) / 64f * 2f - 1f, v = (y % 64 + 0.5f) / 64f * 2f - 1f;
        float r = MathF.Sqrt(u * u + v * v), a = 0f;
        switch (cell)
        {
            case Dot: a = MathF.Pow(Mathf.Clamp01(1f - r), 2f); break;
            case Flame:
            {
                float w = 0.62f * MathF.Pow(Mathf.Clamp01((1f - v) * 0.5f), 0.7f) * (1f + 0.15f * MathF.Sin(v * 9f));
                float d = MathF.Abs(u) / MathF.Max(0.02f, w);
                a = Mathf.Clamp01(1f - d) * Mathf.Clamp01((1f - v) * 2.2f) * Mathf.Clamp01((v + 1f) * 3f);
                a = MathF.Pow(a, 0.8f);
                break;
            }
            case Spark:
            {
                float ang = MathF.Atan2(v, u);
                float star = 0.18f + 0.82f * MathF.Pow(MathF.Abs(MathF.Cos(ang * 2f)), 12f);
                a = MathF.Pow(Mathf.Clamp01(1f - r / star), 1.6f) + 0.5f * MathF.Pow(Mathf.Clamp01(1f - r * 3f), 2f);
                break;
            }
            case Puff: a = Mathf.Clamp01(1f - r) * (0.75f + 0.25f * MathF.Sin(u * 7f + v * 5f)); a *= a; break;
            case Ring: a = Mathf.Clamp01(1f - MathF.Abs(r - 0.78f) * 9f); break;
        }
        return new Color32(255, 255, 255, (byte)(Mathf.Clamp01(a) * 255));
    }, true);

    // ---------------------------------------------------------------- meshes

    internal static Mesh MeshFrom(string name, List<NV3> verts, List<NV3> normals, List<System.Numerics.Vector2> uvs, List<int> tris)
    {
        var v = new Il2CppStructArray<Vector3>(verts.Count);
        var n = new Il2CppStructArray<Vector3>(verts.Count);
        var u = new Il2CppStructArray<Vector2>(verts.Count);
        for (int i = 0; i < verts.Count; i++)
        {
            v[i] = V(verts[i]);
            n[i] = V(normals[i]);
            u[i] = new Vector2 { x = uvs[i].X, y = uvs[i].Y };
        }
        var t = new Il2CppStructArray<int>(tris.Count);
        for (int i = 0; i < tris.Count; i++) t[i] = tris[i];
        var mesh = new Mesh { name = "FIHSoccer " + name, hideFlags = HideFlags.HideAndDontSave };
        if (verts.Count > 65000) mesh.indexFormat = IndexFormat.UInt32;
        mesh.vertices = v;
        mesh.normals = n;
        mesh.uv = u;
        mesh.triangles = t;
        mesh.RecalculateBounds();
        return mesh;
    }

    /// A box centred on the origin, uv 0..1 per face (scaled by uvScale per metre when > 0).
    internal static Mesh Box(float sx, float sy, float sz, float uvScale = 0f)
    {
        var vs = new List<NV3>(); var ns = new List<NV3>(); var us = new List<System.Numerics.Vector2>(); var ts = new List<int>();
        var h = new NV3(sx, sy, sz) * 0.5f;
        void Face(NV3 n, NV3 a, NV3 b, float wa, float wb)
        {
            int i = vs.Count;
            var c = n * new NV3(h.X, h.Y, h.Z);
            vs.Add(c - a - b); vs.Add(c + a - b); vs.Add(c + a + b); vs.Add(c - a + b);
            for (int k = 0; k < 4; k++) ns.Add(n);
            float su = uvScale > 0 ? wa * uvScale : 1f, sv = uvScale > 0 ? wb * uvScale : 1f;
            us.Add(new(0, 0)); us.Add(new(su, 0)); us.Add(new(su, sv)); us.Add(new(0, sv));
            ts.Add(i); ts.Add(i + 2); ts.Add(i + 1); ts.Add(i); ts.Add(i + 3); ts.Add(i + 2);
        }
        Face(new NV3(1, 0, 0), new NV3(0, 0, h.Z), new NV3(0, h.Y, 0), sz, sy);
        Face(new NV3(-1, 0, 0), new NV3(0, 0, -h.Z), new NV3(0, h.Y, 0), sz, sy);
        Face(new NV3(0, 1, 0), new NV3(h.X, 0, 0), new NV3(0, 0, h.Z), sx, sz);
        Face(new NV3(0, -1, 0), new NV3(h.X, 0, 0), new NV3(0, 0, -h.Z), sx, sz);
        Face(new NV3(0, 0, 1), new NV3(-h.X, 0, 0), new NV3(0, h.Y, 0), sx, sy);
        Face(new NV3(0, 0, -1), new NV3(h.X, 0, 0), new NV3(0, h.Y, 0), sx, sy);
        return MeshFrom("Box", vs, ns, us, ts);
    }

    /// A cylinder along Y, centred, capped.
    internal static Mesh Cylinder(float r, float height, int seg = 20)
    {
        var vs = new List<NV3>(); var ns = new List<NV3>(); var us = new List<System.Numerics.Vector2>(); var ts = new List<int>();
        float hh = height * 0.5f;
        for (int i = 0; i <= seg; i++)
        {
            float a = MathF.PI * 2f * i / seg;
            var d = new NV3(MathF.Cos(a), 0, MathF.Sin(a));
            vs.Add(d * r + new NV3(0, -hh, 0)); ns.Add(d); us.Add(new((float)i / seg, 0));
            vs.Add(d * r + new NV3(0, hh, 0)); ns.Add(d); us.Add(new((float)i / seg, 1));
        }
        for (int i = 0; i < seg; i++)
        {
            int a = i * 2;
            ts.Add(a); ts.Add(a + 1); ts.Add(a + 3); ts.Add(a); ts.Add(a + 3); ts.Add(a + 2);
        }
        foreach (float side in new[] { -1f, 1f })
        {
            int c = vs.Count;
            vs.Add(new NV3(0, side * hh, 0)); ns.Add(new NV3(0, side, 0)); us.Add(new(0.5f, 0.5f));
            for (int i = 0; i <= seg; i++)
            {
                float a = MathF.PI * 2f * i / seg;
                vs.Add(new NV3(MathF.Cos(a) * r, side * hh, MathF.Sin(a) * r)); ns.Add(new NV3(0, side, 0)); us.Add(new(0.5f, 0.5f));
            }
            for (int i = 0; i < seg; i++)
            {
                if (side > 0) { ts.Add(c); ts.Add(c + i + 2); ts.Add(c + i + 1); }
                else { ts.Add(c); ts.Add(c + i + 1); ts.Add(c + i + 2); }
            }
        }
        return MeshFrom("Cylinder", vs, ns, us, ts);
    }

    /// A UV sphere of radius 1 (u around, v from the bottom pole to the top).
    internal static Mesh Sphere(int seg = 40, int rings = 24)
    {
        var vs = new List<NV3>(); var ns = new List<NV3>(); var us = new List<System.Numerics.Vector2>(); var ts = new List<int>();
        for (int j = 0; j <= rings; j++)
        {
            float v = (float)j / rings, lat = MathF.PI * (v - 0.5f);
            for (int i = 0; i <= seg; i++)
            {
                float u = (float)i / seg, lon = MathF.PI * 2f * u;
                var d = new NV3(MathF.Cos(lat) * MathF.Cos(lon), MathF.Sin(lat), MathF.Cos(lat) * MathF.Sin(lon));
                vs.Add(d); ns.Add(d); us.Add(new(u, v));
            }
        }
        int w = seg + 1;
        for (int j = 0; j < rings; j++)
            for (int i = 0; i < seg; i++)
            {
                int a = j * w + i, b = a + w;
                ts.Add(a); ts.Add(b); ts.Add(b + 1); ts.Add(a); ts.Add(b + 1); ts.Add(a + 1);
            }
        return MeshFrom("Sphere", vs, ns, us, ts);
    }

    /// A flat quad on XZ (facing up), centred, uv 0..1.
    internal static Mesh Plane(float sx, float sz)
    {
        var vs = new List<NV3> { new(-sx / 2, 0, -sz / 2), new(sx / 2, 0, -sz / 2), new(sx / 2, 0, sz / 2), new(-sx / 2, 0, sz / 2) };
        var ns = new List<NV3> { NV3.UnitY, NV3.UnitY, NV3.UnitY, NV3.UnitY };
        var us = new List<System.Numerics.Vector2> { new(0, 0), new(1, 0), new(1, 1), new(0, 1) };
        return MeshFrom("Plane", vs, ns, us, new List<int> { 0, 2, 1, 0, 3, 2 });
    }

    internal static GameObject Thing(string name, Transform parent, Mesh mesh, Material mat, NV3 pos, bool shadows = true)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.position = V(pos);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        mr.shadowCastingMode = shadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
        return go;
    }
}

/// Our own particles: a pool drawn as one mesh of quads turned toward the camera on the CPU (works with the glow
/// shader or the plain sprite shader). Buffers are reused and the mesh is dynamic (kit trap 17).
internal sealed class Particles
{
    readonly Mesh mesh;
    readonly Il2CppStructArray<Vector3> pos;
    readonly Il2CppStructArray<Vector2> uv;
    readonly Il2CppStructArray<Color32> col;
    readonly NV3[] p, v, face;
    readonly float[] age, life, size, spin, grow;
    readonly Color[] c0, c1;
    readonly int[] cell;
    readonly bool[] alive;
    readonly int cap;
    int next;
    internal readonly GameObject Go;
    internal int Alive;

    public Particles(string name, int capacity, Material material)
    {
        cap = capacity;
        pos = new Il2CppStructArray<Vector3>(cap * 4);
        uv = new Il2CppStructArray<Vector2>(cap * 4);
        col = new Il2CppStructArray<Color32>(cap * 4);
        var tri = new Il2CppStructArray<int>(cap * 6);
        p = new NV3[cap]; v = new NV3[cap]; face = new NV3[cap];
        age = new float[cap]; life = new float[cap]; size = new float[cap]; spin = new float[cap]; grow = new float[cap];
        c0 = new Color[cap]; c1 = new Color[cap]; cell = new int[cap]; alive = new bool[cap];
        for (int i = 0; i < cap; i++)
        {
            int k = i * 4, t = i * 6;
            tri[t] = k; tri[t + 1] = k + 1; tri[t + 2] = k + 2; tri[t + 3] = k; tri[t + 4] = k + 2; tri[t + 5] = k + 3;
        }
        mesh = new Mesh { name = "FIHSoccer " + name, hideFlags = HideFlags.HideAndDontSave };
        mesh.MarkDynamic();
        mesh.vertices = pos;
        mesh.uv = uv;
        mesh.colors32 = col;
        mesh.triangles = tri;
        Go = new GameObject("FIHSoccer " + name);
        Own.Keep(Go);
        Go.hideFlags = HideFlags.HideAndDontSave;
        Go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var mr = Go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = material;
        mr.shadowCastingMode = ShadowCastingMode.Off;
        mr.receiveShadows = false;
    }

    internal const float Shrink = 0f, Swell = 1f, Expand = 2f, Flutter = 3f;

    /// grow: Shrink away, Swell then shrink (flames), Expand (rings), Flutter (confetti flipping). facing: zero faces the
    /// camera, otherwise the quad lies flat across that direction (rings on the grass, shockwaves).
    public void Spawn(NV3 position, NV3 velocity, float lifetime, float sz, Color from, Color to, int atlasCell, float spinSpeed = 0f, float growShrink = 0f, NV3 facing = default)
    {
        face[next] = facing.LengthSquared() > 1e-6f ? NV3.Normalize(facing) : NV3.Zero;
        int i = next;
        next = (next + 1) % cap;
        if (!alive[i]) Alive++;
        alive[i] = true;
        p[i] = position; v[i] = velocity; age[i] = 0f; life[i] = MathF.Max(0.05f, lifetime); size[i] = sz;
        c0[i] = from; c1[i] = to; cell[i] = atlasCell; spin[i] = spinSpeed; grow[i] = growShrink;
    }

    public void Clear()
    {
        for (int i = 0; i < cap; i++) alive[i] = false;
        Alive = 0;
    }

    public void Step(float dt, NV3 accel, float drag, Camera cam)
    {
        if (Alive == 0 && !Go.activeSelf) return; // nothing to move or hide
        var right = cam != null ? Fx.N(cam.transform.right) : NV3.UnitX;
        var up = cam != null ? Fx.N(cam.transform.up) : NV3.UnitY;
        float keep = MathF.Max(0f, 1f - drag * dt);
        var min = new NV3(float.MaxValue); var max = new NV3(float.MinValue);
        for (int i = 0; i < cap; i++)
        {
            int k = i * 4;
            if (alive[i])
            {
                age[i] += dt;
                if (age[i] >= life[i]) { alive[i] = false; Alive--; }
            }
            if (!alive[i])
            {
                var z = pos[k];
                pos[k + 1] = z; pos[k + 2] = z; pos[k + 3] = z;
                continue;
            }
            v[i] = (v[i] + accel * dt) * keep;
            p[i] += v[i] * dt;
            float t = age[i] / life[i];
            float mode = grow[i];
            float s = mode > 2.5f ? size[i]
                : mode > 1.5f ? size[i] * (0.12f + 0.88f * (1f - (1f - t) * (1f - t) * (1f - t)))
                : mode > 0.5f ? size[i] * MathF.Pow(MathF.Sin(MathF.PI * MathF.Min(1f, t * 1.1f)), 0.6f)
                : size[i] * (1f - t * t);
            float a = mode > 1.5f && mode < 2.5f ? (1f - t) * (1f - t) : MathF.Min(1f, t * 10f) * (1f - t * t * t);
            Color f = c0[i], g = c1[i];
            var c32 = Fx.C32(f.r + (g.r - f.r) * t, f.g + (g.g - f.g) * t, f.b + (g.b - f.b) * t, (f.a + (g.a - f.a) * t) * a);
            float ang = spin[i] * age[i], cs = MathF.Cos(ang) * s, sn = MathF.Sin(ang) * s;
            NV3 e1 = right, e2 = up;
            if (face[i] != NV3.Zero)
            {
                var fn = face[i];
                e1 = NV3.Normalize(NV3.Cross(fn, MathF.Abs(fn.Y) < 0.9f ? NV3.UnitY : NV3.UnitX));
                e2 = NV3.Cross(fn, e1);
            }
            var ax = e1 * cs + e2 * sn;
            var ay = e2 * cs - e1 * sn;
            if (mode > 2.5f) ax *= MathF.Cos(age[i] * (3f + MathF.Abs(spin[i])) + i); // confetti flipping over
            pos[k] = Fx.V(p[i] - ax - ay);
            pos[k + 1] = Fx.V(p[i] + ax - ay);
            pos[k + 2] = Fx.V(p[i] + ax + ay);
            pos[k + 3] = Fx.V(p[i] - ax + ay);
            col[k] = c32; col[k + 1] = c32; col[k + 2] = c32; col[k + 3] = c32;
            float x0 = cell[i] % 4 * 0.25f, y0 = cell[i] / 4 * 0.25f;
            uv[k] = new Vector2 { x = x0, y = y0 };
            uv[k + 1] = new Vector2 { x = x0 + 0.25f, y = y0 };
            uv[k + 2] = new Vector2 { x = x0 + 0.25f, y = y0 + 0.25f };
            uv[k + 3] = new Vector2 { x = x0, y = y0 + 0.25f };
            min = NV3.Min(min, p[i]); max = NV3.Max(max, p[i]);
        }
        mesh.vertices = pos;
        mesh.uv = uv;
        mesh.colors32 = col;
        if (Alive > 0)
        {
            var c = (min + max) * 0.5f;
            var e = (max - min) + new NV3(4f);
            mesh.bounds = new Bounds(Fx.V(c), Fx.V(e));
        }
        Go.SetActive(Alive > 0);
    }
}
