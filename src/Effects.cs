using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;
using NV3 = System.Numerics.Vector3;
using Object = UnityEngine.Object;

namespace FIHSoccer;

/// The match's big moments, drawn with the Blender-made sprites (fx_atlas.png): confetti and fireworks for a goal,
/// a shockwave ring on hard hits, grass bits, dust and a ring on the grass when the ball slams down, and a ring under
/// Flippy on a double jump. The ball's trail is its own class below.
internal static class Effects
{
    static Particles rings, fireworks, confetti, blades, dust;
    static readonly List<(float at, NV3 pos, Color color)> pending = new();
    static readonly System.Random rnd = new();

    static float R(float a, float b) => a + (float)rnd.NextDouble() * (b - a);

    static void Ensure()
    {
        if (rings != null) return;
        var add = Fx.Glow(Fx.Atlas, true);
        var blend = Fx.Glow(Fx.Atlas, false);
        rings = new Particles("Rings", 48, add);
        fireworks = new Particles("Fireworks", 640, add);
        confetti = new Particles("Confetti", 360, blend);
        blades = new Particles("Blades", 160, blend);
        dust = new Particles("Dust", 80, blend);
    }

    internal static void Tick(float dt, Camera cam)
    {
        if (rings == null) return;
        float now = Time.unscaledTime;
        for (int i = pending.Count - 1; i >= 0; i--)
            if (now >= pending[i].at) { Firework(pending[i].pos, pending[i].color); pending.RemoveAt(i); }
        rings.Step(dt, NV3.Zero, 0f, cam);
        fireworks.Step(dt, new NV3(0, -3.5f, 0), 1.4f, cam);
        confetti.Step(dt, new NV3(0, -3f, 0), 2.4f, cam);
        blades.Step(dt, new NV3(0, -9f, 0), 0.8f, cam);
        dust.Step(dt, new NV3(0, 0.5f, 0), 1.6f, cam);
    }

    internal static void Clear()
    {
        pending.Clear();
        rings?.Clear(); fireworks?.Clear(); confetti?.Clear(); blades?.Clear(); dust?.Clear();
    }

    /// A goal: a confetti cannon out of the goal mouth and three fireworks over it, in the scorer's colour.
    /// mouth: the middle of the goal line at grass level; side: +1 for the +X goal.
    internal static void Goal(int team, NV3 mouth, float side)
    {
        Ensure();
        var c = team == 0 ? Arena.Red : Arena.Blue;
        Color[] cols = { c, Color.Lerp(c, Color.white, 0.45f), Color.white, Fx.C(1f, 0.85f, 0.3f) };
        for (int i = 0; i < 220; i++)
        {
            var col = cols[i % 4];
            var pos = mouth + new NV3(side * R(0.2f, 2.4f), R(0.2f, Arena.GoalH), R(-Arena.GoalW / 2f, Arena.GoalW / 2f));
            var vel = new NV3(-side * R(2f, 10f), R(6f, 15f), R(-5f, 5f));
            confetti.Spawn(pos, vel, R(3.5f, 5f), R(0.11f, 0.16f), col, Fx.C(col.r, col.g, col.b, 0.85f), Fx.Confetti, R(-6f, 6f), Particles.Flutter);
        }
        float now = Time.unscaledTime;
        for (int k = 0; k < 3; k++)
            pending.Add((now + 0.15f + 0.4f * k, mouth + new NV3(-side * R(3f, 9f), R(6.5f, 9.5f), R(-6f, 6f)), c));
    }

    static void Firework(NV3 at, Color c)
    {
        for (int i = 0; i < 90; i++)
        {
            var d = NV3.Normalize(new NV3(R(-1f, 1f), R(-1f, 1f), R(-1f, 1f)) + new NV3(0, 0.0001f, 0));
            var col = i % 3 == 0 ? Color.white : c;
            fireworks.Spawn(at, d * R(4.5f, 6f), R(1.3f, 1.9f), R(0.1f, 0.15f), col, Fx.C(col.r, col.g, col.b, 0f), i % 2 == 0 ? Fx.Ember : Fx.Spark, R(-2f, 2f));
        }
        rings.Spawn(at, NV3.Zero, 0.5f, 3.4f, Fx.C(c.r, c.g, c.b, 0.55f), Fx.C(c.r, c.g, c.b, 0f), Fx.Ring, 0f, Particles.Expand);
        rings.Spawn(at, NV3.Zero, 0.25f, 1.6f, Fx.C(1f, 1f, 1f, 0.9f), Fx.C(1f, 1f, 1f, 0f), Fx.Dot, 0f, Particles.Expand);
    }

    /// A hard hit: a ring of air across the ball's new direction (orange on a fire shot).
    internal static void Shockwave(NV3 at, NV3 dir, float speed, int kind)
    {
        Ensure();
        if (dir.LengthSquared() < 1e-4f) return;
        var hot = Ball.Colors(kind).hot;
        var c = kind > 0 ? Fx.C(hot.r, hot.g, hot.b, 0.75f) : Fx.C(1f, 1f, 1f, 0.55f);
        rings.Spawn(at, NV3.Normalize(dir) * 3f, 0.35f, 1.4f + speed * 0.03f, c, Fx.C(c.r, c.g, c.b, 0f), Fx.Ring, 0f, Particles.Expand, dir);
    }

    /// The ball slamming into the grass: a ring on the ground, grass bits flying, a little dust.
    internal static void Impact(NV3 ground, float strength, float radius)
    {
        Ensure();
        rings.Spawn(ground + new NV3(0, 0.03f, 0), NV3.Zero, 0.45f, radius + 0.6f + strength * 0.09f, Fx.C(1f, 1f, 1f, 0.5f), Fx.C(1f, 1f, 1f, 0f), Fx.Ring, 0f, Particles.Expand, NV3.UnitY);
        int n = (int)Math.Clamp(strength * 2.5f, 6f, 26f);
        for (int i = 0; i < n; i++)
        {
            float a = R(0f, MathF.PI * 2f), d = R(0.2f, 1f) * radius;
            var pos = ground + new NV3(MathF.Cos(a) * d, 0.05f, MathF.Sin(a) * d);
            float g = R(0.75f, 1f);
            var col = Fx.C(0.22f * g, 0.62f * g, 0.2f * g);
            blades.Spawn(pos, new NV3(MathF.Cos(a) * R(0.5f, 2.5f), R(3f, 6f) * MathF.Min(1.4f, strength / 8f), MathF.Sin(a) * R(0.5f, 2.5f)), R(0.7f, 1.2f), R(0.08f, 0.13f), col, Fx.C(col.r, col.g, col.b, 0f), Fx.Blade, R(-9f, 9f));
        }
        for (int i = 0; i < 6; i++)
        {
            float a = R(0f, MathF.PI * 2f);
            var o = new NV3(MathF.Cos(a), 0f, MathF.Sin(a));
            dust.Spawn(ground + o * radius * 0.9f + new NV3(0, 0.25f, 0), o * 1.6f + new NV3(0, 0.5f, 0), 0.9f, R(0.55f, 0.9f), Fx.C(0.78f, 0.74f, 0.62f, 0.3f), Fx.C(0.78f, 0.74f, 0.62f, 0f), Fx.Puff, R(-1f, 1f), Particles.Swell);
        }
    }

    /// The double jump: a ring of air pushed down under Flippy and a few puffs.
    internal static void DoubleJump(NV3 feet)
    {
        Ensure();
        rings.Spawn(feet, new NV3(0, -1.5f, 0), 0.4f, 1.7f, Fx.C(0.8f, 0.95f, 1f, 0.7f), Fx.C(0.8f, 0.95f, 1f, 0f), Fx.Ring, 0f, Particles.Expand, NV3.UnitY);
        for (int i = 0; i < 6; i++)
        {
            float a = MathF.PI * 2f * i / 6f;
            var o = new NV3(MathF.Cos(a), 0f, MathF.Sin(a));
            dust.Spawn(feet + o * 0.4f, o * 2.2f + new NV3(0, -0.6f, 0), 0.6f, 0.45f, Fx.C(0.9f, 0.96f, 1f, 0.35f), Fx.C(0.9f, 0.96f, 1f, 0f), Fx.Puff, R(-1f, 1f), Particles.Swell);
        }
    }
}

/// The ball's trail: a strip through its last positions, turned to the camera, using fx_trail.png. White air when it
/// flies fast, fire on a fire ball; it tapers and fades toward the tail and scrolls so the flames lick backward.
internal sealed class Trail
{
    const int N = 28;
    readonly NV3[] pts = new NV3[N];
    readonly float[] times = new float[N];
    int count;
    readonly Mesh mesh;
    readonly GameObject go;
    readonly Il2CppStructArray<Vector3> pos = new(N * 2);
    readonly Il2CppStructArray<Vector2> uv = new(N * 2);
    readonly Il2CppStructArray<Color32> col = new(N * 2);

    public Trail()
    {
        var tri = new Il2CppStructArray<int>((N - 1) * 6);
        for (int i = 0; i < N - 1; i++)
        {
            int k = i * 2, t = i * 6;
            tri[t] = k; tri[t + 1] = k + 2; tri[t + 2] = k + 1; tri[t + 3] = k + 1; tri[t + 4] = k + 2; tri[t + 5] = k + 3;
        }
        mesh = new Mesh { name = "FIHSoccer Trail", hideFlags = HideFlags.HideAndDontSave };
        mesh.MarkDynamic();
        mesh.vertices = pos;
        mesh.uv = uv;
        mesh.colors32 = col;
        mesh.triangles = tri;
        go = new GameObject("FIHSoccer Trail");
        Object.DontDestroyOnLoad(go);
        go.hideFlags = HideFlags.HideAndDontSave;
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = Fx.Glow(Fx.TrailTexture, true);
        mr.shadowCastingMode = ShadowCastingMode.Off;
        mr.receiveShadows = false;
        go.SetActive(false);
    }

    public void Destroy()
    {
        if (go != null) Object.Destroy(go);
    }

    /// kind: a special shot (blue, purple) draws the airy half of the strip in its colour; fire draws the fire half.
    public void Update(NV3 ball, float radius, float speed, bool fire, float now, Camera cam, int kind = 0)
    {
        bool tinted = kind == Ball.Blue || kind == Ball.Purple;
        var tint = tinted ? Ball.Colors(kind).hot : Color.white;
        bool emit = speed > 10f;
        if (emit && (count == 0 || now - times[0] > 0.012f))
        {
            for (int i = N - 1; i > 0; i--) { pts[i] = pts[i - 1]; times[i] = times[i - 1]; }
            pts[0] = ball;
            times[0] = now;
            count = Math.Min(count + 1, N);
        }
        else if (emit && count > 0) pts[0] = ball;
        float maxAge = fire ? 0.3f : 0.2f;
        while (count > 0 && now - times[count - 1] > maxAge) count--;
        if (count < 2 || cam == null)
        {
            if (go.activeSelf) go.SetActive(false);
            return;
        }
        if (!go.activeSelf) go.SetActive(true);
        var camPos = Fx.N(cam.transform.position);
        float intensity = fire || tinted ? 1f : Mathf.Clamp01((speed - 10f) / 12f) * 0.55f;
        float v0 = fire && !tinted ? 0.5f : 0f, v1 = fire && !tinted ? 1f : 0.5f;
        byte tr = (byte)(tint.r * 255f), tg = (byte)(tint.g * 255f), tb = (byte)(tint.b * 255f);
        float dist = 0f;
        for (int i = 0; i < N; i++)
        {
            int k = i * 2;
            if (i >= count)
            {
                pos[k] = pos[k + 1] = Fx.V(pts[count - 1]);
                col[k] = col[k + 1] = new Color32(255, 255, 255, 0);
                continue;
            }
            var p = pts[i];
            var tan = i < count - 1 ? p - pts[i + 1] : pts[i - 1] - p;
            if (tan.LengthSquared() < 1e-8f) tan = NV3.UnitX;
            var side = NV3.Cross(tan, camPos - p);
            side = side.LengthSquared() > 1e-8f ? NV3.Normalize(side) : NV3.UnitY;
            float along = i / (float)(count - 1);
            float w = radius * (fire ? 1.5f : 0.9f) * MathF.Pow(1f - along, 0.8f);
            if (i > 0) dist += (p - pts[i - 1]).Length();
            float u = dist / (radius * 6f) - now * 1.5f;
            pos[k] = Fx.V(p - side * w);
            pos[k + 1] = Fx.V(p + side * w);
            uv[k] = new Vector2 { x = u, y = v0 };
            uv[k + 1] = new Vector2 { x = u, y = v1 };
            float a = MathF.Pow(1f - along, 1.5f) * (1f - (now - times[i]) / maxAge) * intensity;
            var c = new Color32(tr, tg, tb, (byte)(Mathf.Clamp01(a) * 255f));
            col[k] = c;
            col[k + 1] = c;
        }
        mesh.vertices = pos;
        mesh.uv = uv;
        mesh.colors32 = col;
        mesh.RecalculateBounds();
    }
}
