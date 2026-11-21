using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering.Universal;
using NV3 = System.Numerics.Vector3;
using Object = UnityEngine.Object;

namespace FIHSoccer;

/// The home screen's world: the arena in its own sky (menu.glb: sky dome, clouds, far islands), a demo match played
/// by the team gems (they chase the ball and kick it at the goals: fire shots, goals with confetti and the LED boards),
/// filmed by our own camera, which orbits the pitch and renders into a texture that the home screen shows behind its
/// menu. It lives far above the game's menu stage, so the game's camera never sees it.
internal static class MenuScene
{
    internal static readonly NV3 Center = new(0f, 2600f, 0f);
    static GameObject root, camGo, sunGo;
    static Arena arena;
    static Ball ball;
    static Camera cam;
    static RenderTexture rt;
    static Light sun, oldSun;
    static readonly List<Bot> bots = new();
    static readonly System.Random rnd = new();
    static float started, angle, goalUntil = -1f, kickoffUntil = -1f, fireUntil = -1f;
    static bool visible = true;
    internal static int ScoreR, ScoreB, LastScorer = -1;
    internal static float LastGoalAt = -99f;
    internal static bool Running => root != null;
    internal static Camera Cam => root != null && visible && cam != null ? cam : null;
    internal static RenderTexture Texture => rt;

    sealed class Bot { public GameObject Go; public int Team; public NV3 Pos, Vel, Home; public float NextKick, Phase; }

    static float R(float a, float b) => a + (float)rnd.NextDouble() * (b - a);

    internal static void Enter()
    {
        if (root != null) { SetVisible(true); return; }
        try
        {
            started = Time.unscaledTime;
            angle = MathF.PI * 235f / 180f;
            ScoreR = ScoreB = 0;
            LastScorer = -1;
            root = new GameObject("FIHSoccer Home World");
            Object.DontDestroyOnLoad(root);
            root.transform.position = Fx.V(Center);
            arena = new Arena(Center);
            try { Models.Spawn("menu", root.transform); }
            catch (Exception e) { Plugin.Logger.LogWarning("home sky: " + e.Message); }
            ball = new Ball(arena.BallStart, 0.75f) { GroundY = Center.Y, ArenaCenter = Center };
            arena.BallRef = ball;
            MakeBots();
            MakeCamera();
            MakeSun();
            kickoffUntil = Time.unscaledTime + 2f;
            visible = true;
            Plugin.Logger.LogInfo("home world ready");
        }
        catch (Exception e)
        {
            Plugin.Logger.LogError("home world: " + e);
            Destroy();
        }
    }

    internal static void Destroy()
    {
        try
        {
            // only while the menu's scene still points at ours: after a load the new scene has its own sun
            if (sun != null && RenderSettings.sun == sun) RenderSettings.sun = oldSun;
        }
        catch { /* the scene with the old sun may be gone */ }
        HomeHero.Clear();
        arena?.Destroy();
        ball?.Destroy();
        if (root != null) Object.Destroy(root);
        if (camGo != null) Object.Destroy(camGo);
        if (sunGo != null) Object.Destroy(sunGo);
        if (rt != null) { rt.Release(); Object.Destroy(rt); }
        arena = null; ball = null; root = null; camGo = null; sunGo = null; cam = null; sun = null; rt = null; oldSun = null;
        bots.Clear();
        Effects.Clear();
    }

    /// Off while the game's own stage must show (customization) or in the classic menu: no camera, no sun.
    internal static void SetVisible(bool on)
    {
        if (root == null || visible == on) return;
        visible = on;
        if (cam != null) cam.enabled = on;
        if (sun != null) sun.enabled = on;
        try
        {
            if (on && RenderSettings.sun == oldSun) RenderSettings.sun = sun;
            else if (!on && RenderSettings.sun == sun) RenderSettings.sun = oldSun;
        }
        catch { }
    }

    static void MakeBots()
    {
        var mesh = Models.MeshOf(Models.Get("marker")[0]);
        for (int team = 0; team < 2; team++)
        {
            var mat = Fx.Lit(team == 0 ? Arena.Red : Arena.Blue, null, 0.8f);
            float side = team == 0 ? -1f : 1f;
            for (int k = 0; k < 3; k++)
            {
                var go = new GameObject("FIHSoccer demo gem");
                go.transform.SetParent(root.transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                go.AddComponent<MeshRenderer>().sharedMaterial = mat;
                go.transform.localScale = new Vector3 { x = 1.3f, y = 1.3f, z = 1.3f };
                var home = Center + new NV3(side * (5f + k * 7f), 1.7f, -2f - k * 4.5f);
                bots.Add(new Bot { Go = go, Team = team, Pos = home, Home = home, Phase = k + team * 3 });
            }
        }
    }

    static void MakeCamera()
    {
        camGo = new GameObject("FIHSoccer Home Camera");
        Object.DontDestroyOnLoad(camGo);
        camGo.hideFlags = HideFlags.HideAndDontSave;
        cam = camGo.AddComponent<Camera>();
        HomeHero.SetupCamera(cam); // HDR, bloom, colour, depth of field: its own volume
        cam.fieldOfView = 50f;
        cam.nearClipPlane = 0.3f;
        cam.farClipPlane = 1600f;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = Fx.C(0.33f, 0.55f, 0.96f);
        cam.cullingMask = ~(1 << 5); // not the UI layer
        cam.depth = -50f;
        Target();
    }

    /// The texture the home screen shows, the size of the screen (made again when the window changes size).
    static void Target()
    {
        int w = Math.Max(640, Screen.width), h = Math.Max(360, Screen.height);
        if (rt != null && rt.width == w && rt.height == h) return;
        if (rt != null) { cam.targetTexture = null; rt.Release(); Object.Destroy(rt); }
        rt = new RenderTexture(w, h, 24, RenderTextureFormat.DefaultHDR) { name = "FIHSoccer Home", hideFlags = HideFlags.HideAndDontSave, antiAliasing = 1 };
        rt.Create();
        cam.targetTexture = rt;
    }

    static void MakeSun()
    {
        sunGo = new GameObject("FIHSoccer Home Sun");
        Object.DontDestroyOnLoad(sunGo);
        sunGo.hideFlags = HideFlags.HideAndDontSave;
        sun = sunGo.AddComponent<Light>();
        sun.type = LightType.Directional;
        sun.intensity = 1.25f;
        sun.color = Fx.C(1f, 0.97f, 0.92f);
        sun.shadows = LightShadows.Soft;
        sun.shadowStrength = 0.8f;
        sunGo.transform.rotation = Quaternion.Euler(Plugin.Stadium.Value ? 56f : 46f, -38f, 0f); // higher with the stadium: its bowl and roof shade less of the pitch
        try { oldSun = RenderSettings.sun; RenderSettings.sun = sun; } catch { }
    }

    // ---------------------------------------------------------------- every frame

    internal static void Tick(float dt)
    {
        if (root == null || !visible) return;
        float now = Time.unscaledTime;
        Target();
        HomeHero.Tick(root.transform);
        Camera_(dt, now);
        Demo(dt, now);
        ball.Tick(dt, now, cam);
        arena.Tick(now);
    }

    internal static void FixedTick()
    {
        if (root == null || !visible) return;
        ball.Walls(arena.Center);
        arena.NetTouch(ball, Time.unscaledTime);
        ball.Fly(Time.unscaledTime);
    }

    /// Where the home camera ends up: low on the pitch, looking across it, your Flippy on the right third.
    internal static NV3 HeroCameraPos => HomeHero.Spot + new NV3(2.3f, 1.5f, 6.6f);

    static NV3 Yaw(NV3 v, float a) => new(v.X * MathF.Cos(a) - v.Z * MathF.Sin(a), v.Y, v.X * MathF.Sin(a) + v.Z * MathF.Cos(a));

    /// The home camera: a swoop down from over the stadium (it drops late, so it stays above the roof) into a low shot
    /// across the pitch with your Flippy on the right, like the game's own main menu; then a slow sway, and a little
    /// parallax with the mouse.
    static void Camera_(float dt, float now)
    {
        float t = now - started;
        float k = Mathf.Clamp01(t / 4.0f);
        float kx = 1f - (1f - k) * (1f - k) * (1f - k);
        float ky = k * k * (3f - 2f * k);
        ky = ky * ky;
        var spot = HomeHero.Spot;
        float sway = 6f * Mathf.Deg2Rad * MathF.Sin(t * 0.16f);
        var endPos = spot + Yaw(new NV3(2.3f, 1.5f, 6.6f), sway);
        var endLook = spot + new NV3(0f, 1.05f, 0f) + Yaw(new NV3(2.7f, 0f, -6.5f), sway);
        var startPos = Center + new NV3(38f, 44f, 62f);
        var pos = new NV3(startPos.X + (endPos.X - startPos.X) * kx, startPos.Y + (endPos.Y - startPos.Y) * ky, startPos.Z + (endPos.Z - startPos.Z) * kx);
        var look = NV3.Lerp(Center, endLook, kx);
        float mx = 0f, my = 0f;
        var mouse = Mouse.current;
        if (mouse != null && Screen.width > 0)
        {
            var m = mouse.position.ReadValue();
            mx = Mathf.Clamp(m.x / Screen.width * 2f - 1f, -1f, 1f);
            my = Mathf.Clamp(m.y / Screen.height * 2f - 1f, -1f, 1f);
        }
        var f = NV3.Normalize(look - pos);
        var right = NV3.Normalize(NV3.Cross(NV3.UnitY, f));
        pos += (right * (mx * 0.35f) + new NV3(0f, my * 0.18f, 0f)) * kx;
        cam.fieldOfView = 50f - 8f * kx;
        camGo.transform.position = Fx.V(pos);
        camGo.transform.rotation = Quaternion.LookRotation(Fx.V(look - pos), Vector3.up);
    }

    /// The gems' match: the nearest gem of each team chases the ball and kicks it at the other goal (sometimes a fire
    /// shot), the others keep their places, shifted with the ball. Goals: confetti, GOAL! on the boards, kickoff again.
    static void Demo(float dt, float now)
    {
        var b = ball.Pos;
        float r = ball.Radius;
        Bot[] chaser = new Bot[2];
        float[] best = { float.MaxValue, float.MaxValue };
        foreach (var bot in bots)
        {
            var d = b - bot.Pos;
            d.Y = 0f;
            float l = d.LengthSquared();
            if (l < best[bot.Team]) { best[bot.Team] = l; chaser[bot.Team] = bot; }
        }
        bool play = goalUntil < 0f && now > kickoffUntil;
        foreach (var bot in bots)
        {
            float side = bot.Team == 0 ? 1f : -1f; // red attacks +X
            var goal = Center + new NV3(side * Arena.L / 2f, 0f, 0f);
            bool chasing = bot == chaser[bot.Team] && play;
            NV3 target;
            if (chasing)
            {
                var toGoal = goal - b;
                toGoal.Y = 0f;
                toGoal = toGoal.LengthSquared() > 0.01f ? NV3.Normalize(toGoal) : new NV3(side, 0f, 0f);
                target = b - toGoal * (r + 1.0f);
            }
            else target = bot.Home + new NV3((b.X - Center.X) * 0.45f, 0f, (b.Z - bot.Home.Z) * 0.3f);
            var want = target - bot.Pos;
            want.Y = 0f;
            float dist = want.Length();
            var desired = dist > 0.01f ? want / dist * MathF.Min(chasing ? 8f : 5.5f, dist * 2.5f) : NV3.Zero;
            bot.Vel += (desired - bot.Vel) * MathF.Min(1f, dt * 4f);
            bot.Pos += bot.Vel * dt;
            bot.Pos.X = Math.Clamp(bot.Pos.X, Center.X - Arena.L / 2f + 1f, Center.X + Arena.L / 2f - 1f);
            bot.Pos.Z = Math.Clamp(bot.Pos.Z, Center.Z - Arena.W / 2f + 1f, Center.Z + 1.5f); // the far half: clear of your Flippy and the camera
            bot.Pos.Y = Center.Y + 1.7f + 0.12f * MathF.Sin(now * 3f + bot.Phase);
            bot.Go.transform.position = Fx.V(bot.Pos);
            bot.Go.transform.rotation = Quaternion.Euler(0f, (now * 120f + bot.Phase * 50f) % 360f, 0f);
            if (chasing && now > bot.NextKick)
            {
                var flat = b - bot.Pos;
                flat.Y = 0f;
                if (flat.Length() < r + 1.4f && b.Y - Center.Y < 3.5f) Kick(bot, goal, now);
            }
        }

        if (goalUntil < 0f)
        {
            int s = arena.Scored(b, r);
            if (s >= 0)
            {
                if (s == 0) ScoreR++; else ScoreB++;
                LastScorer = s;
                LastGoalAt = now;
                float side = s == 0 ? 1f : -1f;
                Effects.Goal(s, Center + new NV3(side * Arena.L / 2f, 0f, 0f), side);
                if (arena.Crowd == null) Sfx.Play("cheer", 0.3f);
                Sfx.Play("horn", 0.18f);
                arena.Crowd?.Goal(s, 0.32f);
                goalUntil = now + 3.2f;
            }
            else if (arena.Lost(b)) Reset(now);
        }
        else if (now >= goalUntil) { goalUntil = -1f; Reset(now); }

        // the boards: GOAL! flashing in the scorer's colour, KICKOFF, FIRE SHOT, or the ticker
        int row = 0;
        var tint = Color.white;
        if (goalUntil > now)
        {
            row = 1;
            var c = LastScorer == 0 ? Arena.Red : Arena.Blue;
            tint = ((int)(now * 5f) & 1) == 0 ? c : Color.Lerp(c, Color.white, 0.55f);
        }
        else if (kickoffUntil > now) row = 3;
        else if (fireUntil > now) row = 2;
        arena.LedOverride = row;
        arena.LedTint = tint;
    }

    static void Kick(Bot bot, NV3 goal, float now)
    {
        var b = ball.Pos;
        bool fire = rnd.NextDouble() < 0.22;
        var aim = goal + new NV3(0f, R(0.6f, 3.4f), R(-6.5f, 6.5f)); // the goal is 8 wide: some go wide, some hit the post
        var dir = NV3.Normalize(aim - b);
        float speed = fire ? R(30f, 36f) : R(12f, 22f);
        var v = dir * speed + new NV3(0f, fire ? 2f : R(2f, 5f), 0f);
        ball.Launch(v, b - dir * ball.Radius);
        bot.NextKick = now + R(0.7f, 1.3f);
        if (fire) fireUntil = now + 2.2f;
    }

    static void Reset(float now)
    {
        ball.SetState(arena.BallStart, NV3.Zero, NV3.Zero);
        foreach (var bot in bots) { bot.Pos = bot.Home; bot.Vel = NV3.Zero; }
        kickoffUntil = now + 1.6f;
    }
}
