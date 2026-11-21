using System;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using NV3 = System.Numerics.Vector3;
using Object = UnityEngine.Object;

namespace FIHSoccer;

/// The home screen's star: your own Flippy, standing on the soccer pitch like on the game's real main menu. It's a
/// copy of the game's menu phone (EHS.Skins.EquippedPlayerSkins.visualsRoot: your equipped skins, charm, accessories,
/// whatever other mods put on it), made while the original stays where it is, stripped of its scripts. Copied again
/// when your look changes (back from customizing). It breathes, hops now and then, and the ball bounces off it.
/// Also: the home camera's own look (HDR, bloom, colour, a soft depth of field), on a volume layer of its own so the
/// game's menu volumes never touch it.
internal static class HomeHero
{
    const int LookLayer = 31;
    static GameObject holder, pivot, volumeGo;
    static string madeSig = "", lastSig = "";
    static float nextLook, bornAt, height = 2f;
    static bool failed;

    /// Where Flippy stands: by the near touchline, the pitch and the demo match behind it.
    internal static NV3 Spot => MenuScene.Center + new NV3(-3f, 0f, 10.5f);
    internal static float Height => height;
    internal static bool Has => pivot != null;

    internal static void Tick(Transform parent)
    {
        float now = Time.unscaledTime;
        if (!failed && now >= nextLook)
        {
            nextLook = now + 1.2f;
            try { Look(parent); }
            catch (Exception e) { failed = true; Plugin.Logger.LogWarning("home Flippy: " + e.Message); }
        }
        if (pivot != null) Idle(now);
    }

    internal static void Clear()
    {
        if (pivot != null) Object.Destroy(pivot);
        if (holder != null) Object.Destroy(holder);
        pivot = holder = null;
        madeSig = lastSig = "";
    }

    /// The menu phone, once its skins are on and stable for a moment (they load asynchronously).
    static void Look(Transform parent)
    {
        var found = Object.FindObjectsOfType(Il2CppType.Of<EHS.Skins.EquippedPlayerSkins>());
        EHS.Skins.EquippedPlayerSkins eps = null;
        if (found != null)
            foreach (var o in found)
            {
                var e = o.TryCast<EHS.Skins.EquippedPlayerSkins>();
                if (e != null && e.visualsRoot != null && e.visualsRoot.gameObject.activeInHierarchy) { eps = e; break; }
            }
        if (eps == null) return;
        var src = eps.visualsRoot;
        var rs = src.GetComponentsInChildren<Renderer>(false);
        var sb = new System.Text.StringBuilder();
        foreach (var r in rs)
        {
            if (r == null || !r.enabled) continue;
            sb.Append(r.name).Append(':');
            var m = r.sharedMaterial;
            sb.Append(m != null ? m.name : "-").Append(';');
        }
        string sig = sb.ToString();
        if (sig.Length == 0 || sig != lastSig) { lastSig = sig; return; } // wait until it stops changing
        if (sig == madeSig && pivot != null) return;
        Make(src, parent);
        madeSig = sig;
    }

    static readonly string[] keep = { "Transform", "MeshFilter", "MeshRenderer", "SkinnedMeshRenderer" };

    static void Make(Transform src, Transform parent)
    {
        // its size and its feet, from what's drawn now
        Bounds b = default;
        bool any = false;
        foreach (var r in src.GetComponentsInChildren<Renderer>(false))
        {
            if (r == null || !r.enabled || r.name.Contains("_LOD1") || r.name.Contains("_LOD2")) continue;
            if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
        }
        if (!any) return;
        // which way it faces: towards the game's menu camera
        var gameCam = Camera.main;
        var facing = gameCam != null ? gameCam.transform.position - src.position : src.forward;
        facing.y = 0f;
        if (facing.sqrMagnitude < 1e-4f) facing = Vector3.forward;

        if (pivot != null) Object.Destroy(pivot);
        if (holder != null) Object.Destroy(holder);
        holder = new GameObject("FIHSoccer home Flippy (making)");
        Object.DontDestroyOnLoad(holder);
        holder.SetActive(false); // the copy's scripts never start
        var clone = Object.Instantiate(src.gameObject, src.position, src.rotation, holder.transform);
        for (int pass = 0; pass < 3; pass++)
            foreach (var c in clone.GetComponentsInChildren<Component>(true))
            {
                if (c == null || Array.IndexOf(keep, c.GetIl2CppType().Name) >= 0) continue;
                try { Object.DestroyImmediate(c); } catch { }
            }
        foreach (var r in clone.GetComponentsInChildren<Renderer>(true))
        {
            if (r == null) continue;
            string n = r.name ?? "";
            if (!r.enabled || (n.Contains("_LOD") && !n.Contains("_LOD0"))) Object.DestroyImmediate(r.gameObject);
        }

        // on our pitch: feet on the grass at Spot, turned to face our camera
        var spot = Fx.V(Spot);
        var feet = new Vector3(b.center.x, b.min.y, b.center.z);
        var toCam = Fx.V(MenuScene.HeroCameraPos - Spot);
        toCam.y = 0f;
        float yaw = Vector3.SignedAngle(facing, toCam, Vector3.up) + 14f; // a little turned, not flat on
        var turn = Quaternion.Euler(0f, yaw, 0f);
        pivot = new GameObject("FIHSoccer home Flippy");
        pivot.transform.SetParent(parent, true);
        pivot.transform.position = spot;
        clone.transform.SetParent(pivot.transform, true);
        clone.transform.position = spot + turn * (src.position - feet);
        clone.transform.rotation = turn * src.rotation;
        height = Mathf.Max(0.5f, b.size.y);
        // the ball bounces off it
        var cap = pivot.AddComponent<CapsuleCollider>();
        cap.height = height;
        cap.radius = Mathf.Max(b.extents.x, b.extents.z) * 0.75f;
        cap.center = new Vector3(0f, height / 2f, 0f);
        Object.Destroy(holder);
        holder = null;
        bornAt = Time.unscaledTime;
        Plugin.Logger.LogInfo($"home Flippy: your menu phone copied onto the pitch ({clone.GetComponentsInChildren<Renderer>(true).Length} parts, {height:0.00} m)");
    }

    /// Breathing, a slow sway, a little hop every few seconds (with a squash on landing).
    static void Idle(float now)
    {
        float t = now - bornAt;
        float hopT = (t + 2f) % 7f;
        float hop = hopT < 0.55f ? MathF.Sin(hopT / 0.55f * MathF.PI) * 0.45f : 0f;
        float land = hopT >= 0.55f && hopT < 0.85f ? MathF.Sin((hopT - 0.55f) / 0.3f * MathF.PI) : 0f;
        float pop = Mathf.Clamp01(t / 0.35f);
        float breathe = 1f + 0.012f * MathF.Sin(t * 2.2f);
        pivot.transform.localScale = new Vector3((1f + 0.06f * land) * pop, (breathe - 0.08f * land + 0.05f * hop) * pop, (1f + 0.06f * land) * pop);
        pivot.transform.position = Fx.V(Spot) + new Vector3(0f, hop, 0f);
        pivot.transform.rotation = Quaternion.Euler(1.5f * MathF.Sin(t * 1.1f), 4f * MathF.Sin(t * 0.37f), 2f * MathF.Sin(t * 1.3f));
    }

    /// The home camera's look: its own volume on its own layer (HDR texture, so bloom is fine).
    internal static void SetupCamera(Camera cam)
    {
        try
        {
            var data = cam.GetComponent<UniversalAdditionalCameraData>() ?? cam.gameObject.AddComponent<UniversalAdditionalCameraData>();
            data.renderPostProcessing = true;
            data.volumeLayerMask = 1 << LookLayer;
            data.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            data.antialiasingQuality = AntialiasingQuality.High;
            data.renderShadows = true;
            cam.allowHDR = true;
            if (volumeGo == null)
            {
                volumeGo = new GameObject("FIHSoccer home look");
                Object.DontDestroyOnLoad(volumeGo);
                volumeGo.hideFlags = HideFlags.HideAndDontSave;
                volumeGo.layer = LookLayer;
                var v = volumeGo.AddComponent<Volume>();
                v.isGlobal = true;
                v.priority = 5f;
                var p = ScriptableObject.CreateInstance(Il2CppType.Of<VolumeProfile>()).Cast<VolumeProfile>();
                p.hideFlags = HideFlags.HideAndDontSave;
                var bloom = p.Add(Il2CppType.Of<Bloom>(), false).Cast<Bloom>();
                bloom.intensity.Override(0.7f); bloom.threshold.Override(0.95f); bloom.scatter.Override(0.7f);
                var ca = p.Add(Il2CppType.Of<ColorAdjustments>(), false).Cast<ColorAdjustments>();
                ca.contrast.Override(14f); ca.saturation.Override(14f); ca.postExposure.Override(0.05f);
                var tm = p.Add(Il2CppType.Of<Tonemapping>(), false).Cast<Tonemapping>();
                tm.mode.Override(TonemappingMode.Neutral);
                var vig = p.Add(Il2CppType.Of<Vignette>(), false).Cast<Vignette>();
                vig.intensity.Override(0.24f); vig.smoothness.Override(0.5f);
                var dof = p.Add(Il2CppType.Of<DepthOfField>(), false).Cast<DepthOfField>();
                dof.mode.Override(DepthOfFieldMode.Gaussian);
                dof.gaussianStart.Override(16f); dof.gaussianEnd.Override(90f); dof.gaussianMaxRadius.Override(0.9f);
                v.sharedProfile = p;
            }
        }
        catch (Exception e) { Plugin.Logger.LogWarning("home camera look: " + e.Message); }
    }
}
