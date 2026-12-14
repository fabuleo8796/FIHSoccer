using System;
using System.Collections.Generic;
using System.Text;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace FIHSoccer;

/// The stadium's own daylight (Graphics / StadiumDaylight). The pitch floats beside the level, but the game colours
/// everything by the area you were last in (FIH modding kit, FIH Ultra findings 3 and 5): each area's post-processing
/// volume (layer 11, priority 20), and the sun, sky, fog and ambient colours its triggers tween to and keep. From a
/// late area that turned the whole stadium red. While the camera is near the pitch:
/// - a global volume above the areas' (priority 50) puts the colour grading back to neutral (every colour override at
///   its default); the Ultra realistic grade, when it's on, is set in it too;
/// - the sun, only for each camera render and put back right after (the game rewrites it every frame, so it never
///   sees ours, FIH Ultra's way): white, at least 40 degrees up;
/// - the sky's colours turned blue (same brightness), the fog light and pushed far out, the ambient light neutral,
///   all put back when you leave the pitch.
/// The first time, the log says what the area's colours were (for the next look if anything is still off).
internal static class StadiumSky
{
    static bool hooked, active, logged, failedOnce;
    static GameObject volumeGo;
    static Volume volume;
    static Bloom bloom;
    static ColorAdjustments grade;
    static Vignette vignette;
    static int gradeUltra = -1;

    // the sun, for one camera render
    static Light changedSun, cachedSun;
    static Color sunColor;
    static float sunIntensity, nextSunSearch;
    static Quaternion sunRotation;

    // the environment, while near the pitch
    static bool envSaved;
    static int envScene;
    static Color fogColor, ambSky, ambEquator, ambGround;
    static float fogStart, fogEnd, fogDensity, nextAssert;
    static Material skyMat;
    static readonly List<(int id, string name, Color was)> skyColors = new();

    static readonly Color SkyTop = new(0.42f, 0.62f, 1f), SkyLow = new(0.74f, 0.84f, 1f), SunWhite = new(1f, 0.96f, 0.9f);

    internal static void Tick(float now)
    {
        var cam = Camera.main;
        bool on = Plugin.StadiumDaylight.Value && Match.Exists && Match.Arena != null && cam != null && MenuScene.Cam == null
                  && Vector3.Distance(cam.transform.position, Fx.V(Match.Center)) < 320f;
        Hook();
        Part("grade", () => Volume(on));
        if (on != active)
        {
            active = on;
            if (on) Part("environment", Enter);
            else Part("environment", Leave);
        }
        else if (on && now >= nextAssert)
        {
            nextAssert = now + 1f;
            Part("environment", Assert); // the game may tween them again (an area trigger): ours stay while here
        }
    }

    static void Part(string name, Action a)
    {
        try { a(); }
        catch (Exception e) { if (!failedOnce) { failedOnce = true; Plugin.Logger.LogWarning($"stadium daylight, {name}: {e.Message}"); } }
    }

    // ---------------------------------------------------------------- the colour grade

    static void Volume(bool on)
    {
        if (volume == null)
        {
            if (!on) return;
            volumeGo = new GameObject("FIHSoccer Stadium Grade");
            Own.Keep(volumeGo);
            volumeGo.hideFlags = HideFlags.HideAndDontSave;
            volumeGo.layer = 11; // VolumeLayer: the only layer the game camera's volume mask sees
            volume = volumeGo.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 50f; // over the areas' volumes (20), under Cinemachine's fall effect (998)
            var profile = ScriptableObject.CreateInstance(Il2CppType.Of<VolumeProfile>()).Cast<VolumeProfile>();
            profile.name = "FIH Soccer stadium";
            profile.hideFlags = HideFlags.HideAndDontSave;
            // every parameter overridden at its default: neutral, whatever the area had set
            grade = Neutral<ColorAdjustments>(profile);
            bloom = Neutral<Bloom>(profile);
            vignette = Neutral<Vignette>(profile);
            Neutral<WhiteBalance>(profile);
            Neutral<SplitToning>(profile);
            Neutral<ChannelMixer>(profile);
            Neutral<LiftGammaGain>(profile);
            Neutral<ShadowsMidtonesHighlights>(profile);
            Neutral<ColorCurves>(profile);
            Neutral<ColorLookup>(profile);
            Neutral<Tonemapping>(profile);
            Neutral<LensDistortion>(profile);
            Neutral<FilmGrain>(profile);
            Neutral<DepthOfField>(profile);
            volume.sharedProfile = profile;
        }
        int ultra = Plugin.Ultra.Value ? 1 : 0;
        if (ultra != gradeUltra)
        {
            gradeUltra = ultra;
            // with Ultra realistic: its bloom, contrast and vignette (they'd be hidden under this volume otherwise)
            if (bloom != null) { bloom.intensity.Override(ultra == 1 ? 0.85f : 0.35f); bloom.threshold.Override(ultra == 1 ? 0.95f : 1f); bloom.scatter.Override(0.72f); }
            if (grade != null) { grade.postExposure.Override(ultra == 1 ? 0.08f : 0f); grade.contrast.Override(ultra == 1 ? 12f : 4f); grade.saturation.Override(ultra == 1 ? 10f : 4f); }
            if (vignette != null) { vignette.intensity.Override(ultra == 1 ? 0.22f : 0.15f); vignette.smoothness.Override(0.45f); }
        }
        if (volume.enabled != on) volume.enabled = on;
    }

    static T Neutral<T>(VolumeProfile profile) where T : VolumeComponent
    {
        try { return profile.Add(Il2CppType.Of<T>(), true).Cast<T>(); }
        catch (Exception e) { Plugin.Logger.LogWarning($"stadium daylight: no {typeof(T).Name} ({e.Message})"); return null; }
    }

    // ---------------------------------------------------------------- sky, fog, ambient

    static void Enter()
    {
        Report();
        envScene = SceneManager.GetActiveScene().handle;
        fogColor = RenderSettings.fogColor; fogStart = RenderSettings.fogStartDistance; fogEnd = RenderSettings.fogEndDistance; fogDensity = RenderSettings.fogDensity;
        ambSky = RenderSettings.ambientSkyColor; ambEquator = RenderSettings.ambientEquatorColor; ambGround = RenderSettings.ambientGroundColor;
        envSaved = true;
        skyColors.Clear();
        skyMat = RenderSettings.skybox;
        if (skyMat != null && skyMat.shader != null)
        {
            var sh = skyMat.shader;
            int n = sh.GetPropertyCount();
            for (int i = 0; i < n; i++)
            {
                if (sh.GetPropertyType(i) != ShaderPropertyType.Color) continue;
                int id = sh.GetPropertyNameId(i);
                skyColors.Add((id, sh.GetPropertyName(i).ToLowerInvariant(), skyMat.GetColor(id)));
            }
        }
        Assert();
        Plugin.Logger.LogInfo("stadium daylight on: neutral colours, blue sky, white sun");
    }

    static void Assert()
    {
        if (!envSaved) return;
        RenderSettings.fogColor = Tint(fogColor, SkyLow, 0.55f);
        RenderSettings.fogStartDistance = Mathf.Max(fogStart, 300f);
        RenderSettings.fogEndDistance = Mathf.Max(fogEnd, 2400f);
        RenderSettings.fogDensity = Mathf.Min(fogDensity, 0.0004f);
        RenderSettings.ambientSkyColor = Tint(ambSky, new Color(0.86f, 0.92f, 1f), 0.6f);
        RenderSettings.ambientEquatorColor = Tint(ambEquator, Color.white, 0.5f);
        RenderSettings.ambientGroundColor = Tint(ambGround, new Color(1f, 0.95f, 0.88f), 0.35f);
        if (skyMat != null)
            foreach (var (id, name, was) in skyColors)
            {
                Color to;
                if (name.Contains("sun") || name.Contains("moon")) to = Tint(was, SunWhite, 0.6f);
                else if (name.Contains("cloud")) to = Tint(was, Color.white, 0.6f);
                else if (name.Contains("horizon") || name.Contains("bottom") || name.Contains("low") || name.Contains("ground") || name.Contains("mid") || name.Contains("fog"))
                    to = Tint(was, SkyLow, 0.5f);
                else to = Tint(was, SkyTop, 0.35f);
                skyMat.SetColor(id, to);
            }
    }

    static void Leave()
    {
        if (skyMat != null) { try { foreach (var (id, _, was) in skyColors) skyMat.SetColor(id, was); } catch { } }
        skyMat = null;
        skyColors.Clear();
        // the level's own values, unless the scene changed meanwhile (back to the menu: it has its own)
        if (envSaved && SceneManager.GetActiveScene().handle == envScene)
        {
            RenderSettings.fogColor = fogColor; RenderSettings.fogStartDistance = fogStart; RenderSettings.fogEndDistance = fogEnd; RenderSettings.fogDensity = fogDensity;
            RenderSettings.ambientSkyColor = ambSky; RenderSettings.ambientEquatorColor = ambEquator; RenderSettings.ambientGroundColor = ambGround;
        }
        envSaved = false;
        Plugin.Logger.LogInfo("stadium daylight off: the level's own colours are back");
    }

    /// The target colour at the original's brightness (at least `min`), keeping its alpha.
    static Color Tint(Color c, Color target, float min)
    {
        float l = Mathf.Max(Lum(c), min);
        float tl = Mathf.Max(Lum(target), 0.001f);
        var o = target * (l / tl);
        o.a = c.a;
        return o;
    }

    static float Lum(Color c) => 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;

    // ---------------------------------------------------------------- the sun, per camera render

    static Il2CppSystem.Action<ScriptableRenderContext, Camera> onBegin, onEnd;

    /// The mod is being switched off (after a last Tick put the area's look back): stop watching renders.
    internal static void Unhook()
    {
        if (onBegin != null) RenderPipelineManager.remove_beginCameraRendering(onBegin);
        if (onEnd != null) RenderPipelineManager.remove_endCameraRendering(onEnd);
        onBegin = onEnd = null;
        hooked = true; // nothing hooks again in this generation
    }

    static void Hook()
    {
        if (hooked) return;
        hooked = true;
        try
        {
            onBegin = (Il2CppSystem.Action<ScriptableRenderContext, Camera>)new Action<ScriptableRenderContext, Camera>(Begin);
            onEnd = (Il2CppSystem.Action<ScriptableRenderContext, Camera>)new Action<ScriptableRenderContext, Camera>(End);
            RenderPipelineManager.add_beginCameraRendering(onBegin);
            RenderPipelineManager.add_endCameraRendering(onEnd);
        }
        catch (Exception e) { Plugin.Logger.LogWarning("stadium daylight: no camera callbacks, the sun keeps the area's colour: " + e.Message); }
    }

    static void Begin(ScriptableRenderContext context, Camera camera)
    {
        if (!active || camera == null || camera.cameraType != CameraType.Game) return;
        try
        {
            if (MenuScene.Cam != null && camera.Pointer == MenuScene.Cam.Pointer) return; // the home screen has its own sun
            var sun = Sun();
            if (sun == null || changedSun != null) return;
            changedSun = sun;
            sunColor = sun.color;
            sunIntensity = sun.intensity;
            var t = sun.transform;
            sunRotation = t.rotation;
            sun.color = SunWhite;
            sun.intensity = Mathf.Clamp(sunIntensity, 1.05f, 1.6f);
            // keep its compass direction, at least 40 degrees up: midday over the stadium
            Vector3 toSun = -t.forward;
            float height = Mathf.Asin(Mathf.Clamp(toSun.y, -1f, 1f)) * Mathf.Rad2Deg;
            if (height < 40f)
            {
                var flat = new Vector3(toSun.x, 0f, toSun.z);
                if (flat.sqrMagnitude < 1e-6f) flat = Vector3.forward;
                flat.Normalize();
                float r = 48f * Mathf.Deg2Rad;
                t.rotation = Quaternion.LookRotation(-(flat * Mathf.Cos(r) + Vector3.up * Mathf.Sin(r)), Vector3.up);
            }
        }
        catch (Exception e) { if (!failedOnce) { failedOnce = true; Plugin.Logger.LogWarning("stadium daylight, sun: " + e.Message); } }
    }

    static void End(ScriptableRenderContext context, Camera camera)
    {
        if (changedSun == null) return;
        try
        {
            changedSun.color = sunColor;
            changedSun.intensity = sunIntensity;
            changedSun.transform.rotation = sunRotation;
        }
        catch { }
        changedSun = null;
    }

    /// The light that really is the sun: RenderSettings.sun when it's on, else the brightest directional light.
    static Light Sun()
    {
        var sun = RenderSettings.sun;
        if (sun != null && sun.isActiveAndEnabled) return sun;
        if (cachedSun != null && cachedSun.isActiveAndEnabled && Time.unscaledTime < nextSunSearch) return cachedSun;
        nextSunSearch = Time.unscaledTime + 2f;
        cachedSun = null;
        foreach (var o in Object.FindObjectsOfType(Il2CppType.Of<Light>()))
        {
            var l = o.TryCast<Light>();
            if (l == null || l.type != LightType.Directional || !l.isActiveAndEnabled) continue;
            if (cachedSun == null || l.intensity > cachedSun.intensity) cachedSun = l;
        }
        return cachedSun;
    }

    // ---------------------------------------------------------------- the report

    /// Once: the area's colours we're covering, and any of the game's local volumes the pitch sits in.
    static void Report()
    {
        if (logged) return;
        logged = true;
        try
        {
            var sb = new StringBuilder("stadium daylight: the area's look was ");
            var sun = Sun();
            if (sun != null) sb.Append($"sun {Hex(sun.color)} x{sun.intensity:0.00} ({-sun.transform.forward.y * 90f:0} deg-ish up), ");
            sb.Append($"fog {(RenderSettings.fog ? "on" : "off")} {Hex(RenderSettings.fogColor)} {RenderSettings.fogStartDistance:0}-{RenderSettings.fogEndDistance:0} m, ");
            sb.Append($"ambient {Hex(RenderSettings.ambientSkyColor)}/{Hex(RenderSettings.ambientEquatorColor)}/{Hex(RenderSettings.ambientGroundColor)}, ");
            var sky = RenderSettings.skybox;
            sb.Append($"sky {(sky != null ? sky.name : "-")}");
            if (sky != null && sky.shader != null)
            {
                var sh = sky.shader;
                for (int i = 0; i < sh.GetPropertyCount(); i++)
                    if (sh.GetPropertyType(i) == ShaderPropertyType.Color) sb.Append($" {sh.GetPropertyName(i)} {Hex(sky.GetColor(sh.GetPropertyNameId(i)))}");
            }
            int inside = 0;
            var names = new List<string>();
            var c = Fx.V(Match.Center);
            foreach (var o in Object.FindObjectsOfType(Il2CppType.Of<Volume>()))
            {
                var v = o.TryCast<Volume>();
                if (v == null || v.isGlobal || !v.isActiveAndEnabled) continue;
                var col = v.GetComponent<Collider>();
                if (col != null && col.enabled && col.bounds.Contains(c)) { inside++; if (names.Count < 4) names.Add($"{v.gameObject.name} (priority {v.priority:0})"); }
            }
            sb.Append(inside > 0 ? $"; the pitch is inside {inside} of the game's local volumes: {string.Join(", ", names)}" : "; the pitch is in none of the game's local volumes");
            Plugin.Logger.LogInfo(sb.ToString());
        }
        catch (Exception e) { Plugin.Logger.LogWarning("stadium daylight report: " + e.Message); }
    }

    static string Hex(Color c) => "#" + ColorUtility.ToHtmlStringRGB(c);
}
