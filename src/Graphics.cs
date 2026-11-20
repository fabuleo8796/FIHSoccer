using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using NV3 = System.Numerics.Vector3;
using Object = UnityEngine.Object;

namespace FIHSoccer;

/// "Ultra realistic" (Graphics / Ultra, client side: only your own game): while you're at the soccer pitch or on the
/// soccer home screen,
/// - shine: glossy materials (the ball, the goal frames, the boards, paint, steel, glass, the fans' phones), real
///   bumps on the grass, rock and soil (normal maps made from their textures);
/// - reflections: a reflection probe over the pitch, re-rendered a face at a time every few seconds, so the shiny
///   things reflect the stadium and the sky;
/// - light: bloom (bright things glow), a touch more contrast and colour, a soft vignette, in our own volume
///   (FIH Ultra's way: layer 11, a global volume, priority 9), at the pitch only (on the home screen's camera it
///   washed everything out: its texture isn't HDR);
/// - glowing halos on the floodlights, and the crowd casting shadows.
/// Everything is put back when it's switched off or you leave. Each part runs on its own (try/catch): one failing
/// just leaves that part out.
internal static class UltraLook
{
    static GameObject volumeGo, probeGo;
    static Volume volume;
    static ReflectionProbe probe;
    static bool shining, menuPost;
    static int shineCount = -1;
    static float nextProbe;
    static readonly Dictionary<IntPtr, (float smooth, float metal)> saved = new();
    static readonly Dictionary<string, Texture2D> normals = new();
    static readonly HashSet<string> failed = new();
    static Halos halos;

    // per material: (smoothness, metallic) when shiny
    static readonly Dictionary<string, (float s, float m)> shine = new()
    {
        ["BallWhite"] = (0.82f, 0f), ["BallBlack"] = (0.82f, 0f), ["BallLogo"] = (0.82f, 0f), ["BallSeam"] = (0.5f, 0f),
        ["GoalWhite"] = (0.8f, 0.25f), ["BoardFrame"] = (0.65f, 0.45f), ["Team"] = (0.72f, 0.05f), ["TeamLight"] = (0.6f, 0f),
        ["TeamRed"] = (0.72f, 0.05f), ["TeamBlue"] = (0.72f, 0.05f), ["Steel"] = (0.75f, 0.85f), ["Glass"] = (0.95f, 0.1f),
        ["RoofTop"] = (0.62f, 0.1f), ["RoofUnder"] = (0.35f, 0f), ["Facade"] = (0.55f, 0f), ["Wall"] = (0.45f, 0.1f),
        ["Concrete"] = (0.22f, 0f), ["Riser"] = (0.22f, 0f), ["Grass"] = (0.2f, 0f), ["Rock"] = (0.15f, 0f), ["Soil"] = (0.1f, 0f),
        ["FanCase"] = (0.6f, 0f), ["FanSeat"] = (0.55f, 0f),
    };
    static readonly string[] bumpy = { "Grass", "Rock", "Soil" };

    static bool Here => (Match.Exists && Match.Arena != null && Hud.Visible) || MenuScene.Cam != null;
    static NV3? Spot => Match.Exists && Match.Arena != null && Hud.Visible ? Match.Center : MenuScene.Cam != null ? MenuScene.Center : null;

    internal static void Tick(float now)
    {
        bool on = Plugin.Ultra.Value && Here;
        Part("volume", () => Volume(on));
        Part("menu camera", () => MenuCamera(false)); // never on: the home screen's texture isn't HDR, so bloom washed it all out
        Part("shine", () => Shine(on));
        Part("reflections", () => Reflections(on, now));
        Part("floodlights", () => { halos ??= new Halos(); halos.Tick(on && Plugin.Stadium.Value ? Spot : null); });
        Part("crowd shadows", () => Crowd.Shadows(on));
    }

    static void Part(string name, Action a)
    {
        if (failed.Contains(name)) return;
        try { a(); }
        catch (Exception e) { failed.Add(name); Plugin.Logger.LogWarning($"ultra realistic, {name}: {e.Message} (left out)"); }
    }

    // ---------------------------------------------------------------- bloom, colour, vignette

    static void Volume(bool on)
    {
        if (volume == null)
        {
            if (!on) return;
            volumeGo = new GameObject("FIHSoccer Ultra Volume");
            Object.DontDestroyOnLoad(volumeGo);
            volumeGo.hideFlags = HideFlags.HideAndDontSave;
            volumeGo.layer = 11; // VolumeLayer: what the game camera's volume mask sees (FIH Ultra found it)
            volume = volumeGo.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 9f; // under FIH Ultra's own (10) if that's on too
            var profile = ScriptableObject.CreateInstance(Il2CppType.Of<VolumeProfile>()).Cast<VolumeProfile>();
            profile.name = "FIH Soccer Ultra";
            profile.hideFlags = HideFlags.HideAndDontSave;
            var bloom = profile.Add(Il2CppType.Of<Bloom>(), false).Cast<Bloom>();
            bloom.intensity.Override(0.85f);
            bloom.threshold.Override(0.95f);
            bloom.scatter.Override(0.72f);
            var color = profile.Add(Il2CppType.Of<ColorAdjustments>(), false).Cast<ColorAdjustments>();
            color.postExposure.Override(0.08f);
            color.contrast.Override(12f);
            color.saturation.Override(10f);
            var vig = profile.Add(Il2CppType.Of<Vignette>(), false).Cast<Vignette>();
            vig.intensity.Override(0.22f);
            vig.smoothness.Override(0.45f);
            volume.sharedProfile = profile;
        }
        if (volume.enabled != on) volume.enabled = on;
    }

    /// The home screen renders through our own camera into a texture: post-processing on it, seeing our volume.
    static void MenuCamera(bool on)
    {
        var cam = MenuScene.Cam;
        if (cam == null) { menuPost = false; return; }
        if (menuPost == on) return;
        var data = cam.GetComponent<UniversalAdditionalCameraData>() ?? cam.gameObject.AddComponent<UniversalAdditionalCameraData>();
        data.renderPostProcessing = on;
        if (on) data.volumeLayerMask = data.volumeLayerMask | (1 << 11);
        menuPost = on;
    }

    // ---------------------------------------------------------------- shine and bumps

    static void Shine(bool on)
    {
        int count = Models.MaterialCount + Crowd.MaterialCount + Bots.MaterialCount;
        if (on == shining && (!on || count == shineCount)) return;
        foreach (var (name, m) in Models.AllMaterials()) ShineOne(name, m, on);
        foreach (var m in Crowd.Materials()) ShineOne("FanCase", m, on);
        foreach (var m in Bots.Materials()) ShineOne("FanCase", m, on);
        shining = on;
        shineCount = count;
    }

    static void ShineOne(string name, Material m, bool on)
    {
        if (m == null) return;
        string key = name.Split(' ')[0];
        if (!shine.TryGetValue(key, out var look)) return;
        var id = m.Pointer;
        if (on)
        {
            if (!saved.ContainsKey(id))
                saved[id] = (m.HasProperty("_Smoothness") ? m.GetFloat("_Smoothness") : 0.25f, m.HasProperty("_Metallic") ? m.GetFloat("_Metallic") : 0f);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", look.s);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", look.m);
            if (Array.IndexOf(bumpy, key) >= 0 && m.HasProperty("_BumpMap"))
            {
                var nm = NormalMap(key);
                if (nm != null) { m.SetTexture("_BumpMap", nm); if (m.HasProperty("_BumpScale")) m.SetFloat("_BumpScale", 1f); m.EnableKeyword("_NORMALMAP"); }
            }
        }
        else if (saved.TryGetValue(id, out var was))
        {
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", was.smooth);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", was.metal);
            m.DisableKeyword("_NORMALMAP");
        }
    }

    /// A normal map from a texture's brightness (the grass blades, the rock's cracks), made once.
    static Texture2D NormalMap(string name)
    {
        if (normals.TryGetValue(name, out var t)) return t;
        normals[name] = null;
        var part = Models.PartWithMaterial(name);
        if (part?.Image == null) return null;
        var rgba = Picture.Decode(part.Image, out int w, out int h);
        var hgt = new float[w * h];
        for (int i = 0; i < w * h; i++) hgt[i] = (rgba[i * 4] * 0.3f + rgba[i * 4 + 1] * 0.59f + rgba[i * 4 + 2] * 0.11f) / 255f;
        float strength = name == "Grass" ? 2.5f : 4f;
        var px = new Color32[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float l = hgt[y * w + (x + w - 1) % w], r = hgt[y * w + (x + 1) % w];
                float d = hgt[((y + h - 1) % h) * w + x], u = hgt[((y + 1) % h) * w + x];
                var n = NV3.Normalize(new NV3((l - r) * strength, (d - u) * strength, 1f));
                px[y * w + x] = new Color32 { r = (byte)((n.X * 0.5f + 0.5f) * 255f), g = (byte)((n.Y * 0.5f + 0.5f) * 255f), b = (byte)((n.Z * 0.5f + 0.5f) * 255f), a = 255 };
            }
        t = new Texture2D(w, h, TextureFormat.RGBA32, true, true) { name = "FIHSoccer " + name + " normals", hideFlags = HideFlags.HideAndDontSave };
        t.wrapMode = TextureWrapMode.Repeat;
        t.filterMode = FilterMode.Trilinear;
        t.anisoLevel = 8;
        t.SetPixels32(px);
        t.Apply(true, true);
        normals[name] = t;
        return t;
    }

    // ---------------------------------------------------------------- reflections

    static void Reflections(bool on, float now)
    {
        var spot = Spot;
        if (!on || spot == null)
        {
            if (probeGo != null && probeGo.activeSelf) probeGo.SetActive(false);
            return;
        }
        if (probe == null)
        {
            probeGo = new GameObject("FIHSoccer Reflections");
            Object.DontDestroyOnLoad(probeGo);
            probeGo.hideFlags = HideFlags.HideAndDontSave;
            probe = probeGo.AddComponent<ReflectionProbe>();
            probe.mode = ReflectionProbeMode.Realtime;
            probe.refreshMode = ReflectionProbeRefreshMode.ViaScripting;
            probe.timeSlicingMode = ReflectionProbeTimeSlicingMode.IndividualFaces; // a face a frame: no hitch
            probe.resolution = 128;
            probe.size = Fx.V(140f, 70f, 120f);
            probe.farClipPlane = 170f; // the stadium, not the level 1 km away
            probe.importance = 100;
            probe.intensity = 1f;
            nextProbe = 0f;
        }
        if (!probeGo.activeSelf) { probeGo.SetActive(true); nextProbe = 0f; }
        probeGo.transform.position = Fx.V(spot.Value + new NV3(0f, 5f, 0f));
        if (now >= nextProbe) { nextProbe = now + 6f; probe.RenderProbe(); }
    }

    // ---------------------------------------------------------------- floodlight halos

    /// A soft glow over each floodlight's lamps, turned to face the camera.
    sealed class Halos
    {
        readonly GameObject go;
        readonly Mesh mesh;
        readonly UnityEngine.Rendering.ShadowCastingMode off = UnityEngine.Rendering.ShadowCastingMode.Off;
        readonly NV3[] heads = new NV3[4];
        readonly Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3> pos = new(16);

        public Halos()
        {
            go = new GameObject("FIHSoccer Floodlight halos");
            Object.DontDestroyOnLoad(go);
            go.hideFlags = HideFlags.HideAndDontSave;
            mesh = new Mesh { name = "FIHSoccer halos", hideFlags = HideFlags.HideAndDontSave };
            mesh.MarkDynamic();
            var uv = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector2>(16);
            var col = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Color32>(16);
            var tri = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<int>(24);
            for (int i = 0; i < 4; i++)
            {
                int k = i * 4;
                uv[k] = new Vector2 { x = 0f, y = 0f }; uv[k + 1] = new Vector2 { x = 0.25f, y = 0f };
                uv[k + 2] = new Vector2 { x = 0.25f, y = 0.25f }; uv[k + 3] = new Vector2 { x = 0f, y = 0.25f }; // the atlas' soft dot
                for (int j = 0; j < 4; j++) col[k + j] = new Color32(255, 248, 225, 150);
                int t = i * 6;
                tri[t] = k; tri[t + 1] = k + 2; tri[t + 2] = k + 1; tri[t + 3] = k; tri[t + 4] = k + 3; tri[t + 5] = k + 2;
            }
            mesh.vertices = pos;
            mesh.uv = uv;
            mesh.colors32 = col;
            mesh.triangles = tri;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = Fx.Glow(Fx.Atlas, true);
            mr.shadowCastingMode = off;
            mr.receiveShadows = false;
            go.SetActive(false);
            // the lamp heads (blender/stadium.py: the towers on the roof's corners, the head 2.2 m over a 40 m mast)
            int n = 0;
            foreach (int k in new[] { 1, 3, 5, 7 })
            {
                Stadium.Spine(k, 0.5f, 22f, out float x, out float z, out _, out _);
                heads[n++] = new NV3(x, 42.2f, z);
            }
        }

        public void Tick(NV3? spot)
        {
            var cam = MenuScene.Cam != null ? MenuScene.Cam : Camera.main;
            bool show = spot != null && cam != null;
            if (go.activeSelf != show) go.SetActive(show);
            if (!show) return;
            var cp = Fx.N(cam.transform.position);
            var right = Fx.N(cam.transform.right);
            var up = Fx.N(cam.transform.up);
            for (int i = 0; i < 4; i++)
            {
                var c = spot.Value + heads[i];
                float s = 7f + 0.012f * (c - cp).Length(); // bigger far away, so it reads as a glow
                pos[i * 4] = Fx.V(c - right * s - up * s);
                pos[i * 4 + 1] = Fx.V(c + right * s - up * s);
                pos[i * 4 + 2] = Fx.V(c + right * s + up * s);
                pos[i * 4 + 3] = Fx.V(c - right * s + up * s);
            }
            mesh.vertices = pos;
            mesh.RecalculateBounds();
        }
    }
}
