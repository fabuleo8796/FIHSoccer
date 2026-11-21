using System;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;
using NV3 = System.Numerics.Vector3;
using Object = UnityEngine.Object;

namespace FIHSoccer;

/// A camera for filming trailers (a test command: "tcam ..."), drawn over the whole screen, so nothing else shows
/// (other mods' overlays, the cursor, toasts). Positions are metres from the pitch's centre (or the home world's).
///   tcam off
///   tcam fixed x y z  tx ty tz  [fov]
///   tcam dolly x y z tx ty tz  x y z tx ty tz  seconds  [fov0 fov1]
///   tcam orbit cx cy cz  radius height  startDeg degPerSec  [fov]
///   tcam ball dist height side [fov]      (behind the ball, the way it's going)
///   tcam bot index dist height side [fov] (a CPU player)
///   tcam me dist height side [fov]        (your Flippy)
///   tcam track x y z [fov] [bot index]   (stays put, turns to follow the ball or a CPU player)
///   tcam hud on|off                       (the scoreboard, banners and training card over the picture)
internal static class TrailerCam
{
    enum Kind { Fixed, Dolly, Orbit, Ball, Bot, Me, Track }

    static GameObject camGo, uiGo;
    static Camera cam;
    static RenderTexture rt;
    static RawImage img;
    static Kind kind;
    static NV3 p0, t0, p1, t1, focus;
    static float dur = 1f, fov0 = 50f, fov1 = 50f, radius, height, startDeg, degPerSec, dist, side, began;
    static int index;
    static bool hasPose;
    static Vector3 pos, look;
    internal static bool On => uiGo != null && uiGo.activeSelf;

    static NV3 C => Match.Exists ? Match.Center : MenuScene.Center;

    internal static string Command(string arg)
    {
        var n = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (n.Length == 0) return "tcam off|fixed|dolly|orbit|ball|bot|me|hud";
        float F(int i, float d = 0f) => i < n.Length ? float.Parse(n[i], System.Globalization.CultureInfo.InvariantCulture) : d;
        NV3 V(int i) => new NV3(F(i), F(i + 1), F(i + 2));
        switch (n[0])
        {
            case "off":
                if (uiGo != null) uiGo.SetActive(false);
                if (camGo != null) camGo.SetActive(false);
                Hud.OnTop(false);
                return "off";
            case "hud":
                Hud.OnTop(n.Length > 1 && n[1] == "on");
                return "hud " + (n.Length > 1 ? n[1] : "");
            case "fixed": kind = Kind.Fixed; p0 = V(1); t0 = V(4); fov0 = fov1 = F(7, 50f); break;
            case "dolly": kind = Kind.Dolly; p0 = V(1); t0 = V(4); p1 = V(7); t1 = V(10); dur = Math.Max(0.1f, F(13, 4f)); fov0 = F(14, 50f); fov1 = F(15, fov0); break;
            case "orbit": kind = Kind.Orbit; focus = V(1); radius = F(4, 30f); height = F(5, 10f); startDeg = F(6); degPerSec = F(7, 10f); fov0 = fov1 = F(8, 50f); break;
            case "ball": kind = Kind.Ball; dist = F(1, 6f); height = F(2, 2f); side = F(3); fov0 = fov1 = F(4, 55f); break;
            case "bot": kind = Kind.Bot; index = (int)F(1); dist = F(2, 4f); height = F(3, 1.5f); side = F(4); fov0 = fov1 = F(5, 50f); break;
            case "track": kind = Kind.Track; p0 = V(1); fov0 = fov1 = F(4, 45f); index = n.Length > 6 && n[5] == "bot" ? (int)F(6) : -1; break;
            case "me": kind = Kind.Me; dist = F(1, 5f); height = F(2, 2f); side = F(3); fov0 = fov1 = F(4, 55f); break;
            default: return "unknown tcam " + n[0];
        }
        Build();
        uiGo.SetActive(true);
        camGo.SetActive(true);
        began = Time.unscaledTime;
        hasPose = false;
        Tick();
        return $"{kind} at {pos}";
    }

    static void Build()
    {
        int w = Math.Max(640, Screen.width), h = Math.Max(360, Screen.height);
        if (rt == null || rt.width != w || rt.height != h)
        {
            if (rt != null) rt.Release();
            rt = new RenderTexture(w, h, 24, RenderTextureFormat.DefaultHDR) { name = "FIHSoccer trailer", antiAliasing = 1 };
            rt.Create();
        }
        if (camGo == null)
        {
            camGo = new GameObject("FIHSoccer trailer camera");
            Object.DontDestroyOnLoad(camGo);
            cam = camGo.AddComponent<Camera>();
            var data = camGo.AddComponent<UniversalAdditionalCameraData>();
            data.renderPostProcessing = true;
            data.volumeLayerMask = 1 << 11; // the game's volumes, the stadium's grade
            data.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            data.antialiasingQuality = AntialiasingQuality.High;
            data.renderShadows = true;
        }
        var main = Camera.main;
        if (main != null && main != cam)
        {
            cam.cullingMask = main.cullingMask;
            cam.clearFlags = main.clearFlags;
            cam.backgroundColor = main.backgroundColor;
        }
        cam.nearClipPlane = 0.1f;
        cam.farClipPlane = 2500f;
        cam.allowHDR = true;
        cam.targetTexture = rt;
        if (uiGo == null)
        {
            uiGo = new GameObject("FIHSoccer trailer screen");
            Object.DontDestroyOnLoad(uiGo);
            var canvas = uiGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 32720; // over the game, its HUD, other mods and our toasts
            var r = Ui.Node(uiGo.transform, "Picture");
            r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one; r.offsetMin = r.offsetMax = Vector2.zero;
            img = r.gameObject.AddComponent<RawImage>();
            img.raycastTarget = false;
        }
        img.texture = rt;
    }

    static float Smooth(float k) { k = Mathf.Clamp01(k); return k * k * (3f - 2f * k); }

    /// Every frame (after the match moved): where the camera is.
    internal static void Tick()
    {
        if (!On || cam == null) return;
        float t = Time.unscaledTime - began, dt = Time.unscaledDeltaTime;
        var c = C;
        Vector3 wantPos = pos, wantLook = look;
        float fov = fov0;
        bool follow = false;
        switch (kind)
        {
            case Kind.Fixed: wantPos = Fx.V(c + p0); wantLook = Fx.V(c + t0); break;
            case Kind.Dolly:
            {
                float k = Smooth(t / dur);
                wantPos = Fx.V(c + NV3.Lerp(p0, p1, k));
                wantLook = Fx.V(c + NV3.Lerp(t0, t1, k));
                fov = Mathf.Lerp(fov0, fov1, k);
                break;
            }
            case Kind.Orbit:
            {
                float a = (startDeg + degPerSec * t) * Mathf.Deg2Rad;
                var f = c + focus;
                wantPos = Fx.V(f + new NV3(MathF.Cos(a) * radius, height, MathF.Sin(a) * radius));
                wantLook = Fx.V(f);
                break;
            }
            case Kind.Track:
            {
                NV3 target = index >= 0 && index < Bots.All.Count ? Bots.All[index].Pos + new NV3(0f, 0.8f, 0f) : Match.Ball != null ? Match.Ball.Pos : c;
                wantPos = Fx.V(c + p0);
                wantLook = Fx.V(target);
                follow = true;
                break;
            }
            default:
            {
                NV3 target, vel = NV3.Zero;
                if (kind == Kind.Ball && Match.Ball != null) { target = Match.Ball.Pos; vel = Match.Ball.Vel; }
                else if (kind == Kind.Bot && index < Bots.All.Count) { target = Bots.All[index].Pos + new NV3(0f, 0.8f, 0f); vel = Bots.All[index].Vel; }
                else if (kind == Kind.Me && EHS.PlayerRef.LocalPlayer != null) { var me = EHS.PlayerRef.LocalPlayer; target = Fx.N(me.transform.position); vel = Fx.N(me.rb.linearVelocity); }
                else { target = c; }
                var flat = new NV3(vel.X, 0f, vel.Z);
                var dir = flat.Length() > 1.5f ? NV3.Normalize(flat) : (hasPose ? Fx.N(look - pos) * new NV3(1f, 0f, 1f) : new NV3(1f, 0f, 0f));
                if (dir.LengthSquared() < 0.01f) dir = new NV3(1f, 0f, 0f);
                dir = NV3.Normalize(dir);
                var right = new NV3(dir.Z, 0f, -dir.X);
                wantPos = Fx.V(target - dir * dist + new NV3(0f, height, 0f) + right * side);
                wantLook = Fx.V(target + dir * 2f);
                follow = true;
                break;
            }
        }
        if (!hasPose) { pos = wantPos; look = wantLook; hasPose = true; }
        else if (follow)
        {
            float kp = 1f - Mathf.Exp(-dt * 3.5f), kl = 1f - Mathf.Exp(-dt * 6f);
            pos = Vector3.Lerp(pos, wantPos, kp);
            look = Vector3.Lerp(look, wantLook, kl);
        }
        else { pos = wantPos; look = wantLook; }
        cam.fieldOfView = fov;
        camGo.transform.position = pos;
        var fwd = look - pos;
        if (fwd.sqrMagnitude > 1e-4f) camGo.transform.rotation = Quaternion.LookRotation(fwd, Vector3.up);
    }
}
