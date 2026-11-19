using System;
using UnityEngine;
using NV3 = System.Numerics.Vector3;
using Object = UnityEngine.Object;

namespace FIHSoccer;

/// The pitch, built in code high above the level: striped grass with white lines drawn into one texture, boards
/// around it (red end, blue end), two goals with posts, a crossbar and a net, invisible walls and a ceiling so
/// nothing flies off. Red defends the -X goal, blue the +X goal.
internal sealed class Arena
{
    internal const float L = 52f, W = 34f, GoalW = 8f, GoalH = 3.6f, GoalD = 2.8f, Board = 1.4f, WallH = 18f;
    internal static readonly Color Red = Fx.C(1f, 0.16f, 0.2f), Blue = Fx.C(0.15f, 0.45f, 1f);
    const int GroundLayer = 3;

    internal readonly NV3 Center;
    readonly GameObject root;

    public Arena(NV3 center)
    {
        Center = center;
        root = new GameObject("FIHSoccer Arena");
        Object.DontDestroyOnLoad(root);
        root.transform.position = Fx.V(center);
        try { Build(); }
        catch (Exception e) { Plugin.Logger.LogError("arena: " + e); }
        Plugin.Logger.LogInfo($"arena built at {center}");
    }

    internal void Destroy()
    {
        if (root != null) Object.Destroy(root);
    }

    void Build()
    {
        var t = root.transform;
        // the grass: a thick box (its collider is what Flippy stands on), the lines in the top texture
        var grass = Fx.Lit(Color.white, GrassTexture(), 0.1f);
        var dirt = Fx.Lit(Fx.C(0.16f, 0.2f, 0.16f));
        var floor = Fx.Thing("Pitch", t, Fx.Plane(L + 6f, W + 6f), grass, Center + new NV3(0, 0.01f, 0), false);
        floor.GetComponent<MeshRenderer>().receiveShadows = true;
        var slab = Fx.Thing("Slab", t, Fx.Box(L + 8f, 1.2f, W + 8f), dirt, Center + new NV3(0, -0.6f, 0));
        Solid(slab, new NV3(L + 8f, 1.2f, W + 8f));

        // boards: long sides white-blue glass, the ends in team colours, with a glowing rail on top
        var boardMat = Fx.Lit(Fx.C(0.92f, 0.94f, 0.98f), null, 0.6f);
        var redMat = Fx.Lit(Red, null, 0.5f);
        var blueMat = Fx.Lit(Blue, null, 0.5f);
        var rail = Fx.Unlit(Fx.C(0.24f, 1f, 0.48f));
        float hx = L / 2f + 0.25f, hz = W / 2f + 0.25f;
        WallPiece("Side N", new NV3(0, 0, hz), new NV3(L + 1f, Board, 0.5f), boardMat, rail);
        WallPiece("Side S", new NV3(0, 0, -hz), new NV3(L + 1f, Board, 0.5f), boardMat, rail);
        float endLen = (W - GoalW) / 2f;
        foreach (var (sx, mat) in new[] { (-1f, redMat), (1f, blueMat) })
            foreach (float sz in new[] { -1f, 1f })
                WallPiece("End", new NV3(sx * hx, 0, sz * (GoalW / 2f + endLen / 2f)), new NV3(0.5f, Board, endLen), mat, rail);

        // invisible walls and ceiling (so the ball and Flippy stay in), the ends open only at the goal mouths
        Invisible(new NV3(0, WallH / 2f, hz + 0.5f), new NV3(L + 12f, WallH, 1f));
        Invisible(new NV3(0, WallH / 2f, -hz - 0.5f), new NV3(L + 12f, WallH, 1f));
        foreach (float sx in new[] { -1f, 1f })
        {
            foreach (float sz in new[] { -1f, 1f })
                Invisible(new NV3(sx * (hx + 0.5f), WallH / 2f, sz * (GoalW / 2f + endLen / 2f)), new NV3(1f, WallH, endLen));
            Invisible(new NV3(sx * (hx + 0.5f), GoalH + (WallH - GoalH) / 2f, 0), new NV3(1f, WallH - GoalH, GoalW + 1f));
            Invisible(new NV3(sx * (hx + GoalD + 1f), WallH / 2f, 0), new NV3(1f, WallH, GoalW + 2f)); // behind the goals
        }
        Invisible(new NV3(0, WallH, 0), new NV3(L + 12f, 1f, W + 12f));

        // goals
        Goal(-1f, Red);
        Goal(1f, Blue);
    }

    void WallPiece(string name, NV3 at, NV3 size, Material mat, Material rail)
    {
        var go = Fx.Thing(name, root.transform, Fx.Box(size.X, size.Y, size.Z), mat, Center + at + new NV3(0, size.Y / 2f, 0));
        Solid(go, size);
        Fx.Thing(name + " rail", root.transform, Fx.Box(size.X + 0.02f, 0.08f, size.Z + 0.02f), rail, Center + at + new NV3(0, size.Y + 0.04f, 0), false);
    }

    void Invisible(NV3 at, NV3 size)
    {
        var go = new GameObject("Wall");
        go.transform.SetParent(root.transform, false);
        go.transform.position = Fx.V(Center + at);
        go.layer = GroundLayer;
        var box = go.AddComponent<BoxCollider>();
        box.size = Fx.V(size);
    }

    static void Solid(GameObject go, NV3 size)
    {
        go.layer = GroundLayer;
        var box = go.AddComponent<BoxCollider>();
        box.size = Fx.V(size);
    }

    /// Posts, crossbar, a frame going back and a see-through net (whose colliders catch the ball).
    void Goal(float side, Color team)
    {
        var post = Fx.Lit(Color.white, null, 0.7f);
        var tint = Fx.Lit(team, null, 0.5f);
        float x = side * L / 2f, back = x + side * GoalD;
        float r = 0.14f;
        var t = root.transform;
        foreach (float z in new[] { -GoalW / 2f, GoalW / 2f })
        {
            var p = Fx.Thing("Post", t, Fx.Cylinder(r, GoalH), post, Center + new NV3(x, GoalH / 2f, z));
            var cap = p.AddComponent<CapsuleCollider>(); cap.radius = r; cap.height = GoalH; cap.direction = 1;
            Fx.Thing("Back post", t, Fx.Cylinder(r * 0.6f, GoalH), tint, Center + new NV3(back, GoalH / 2f, z));
            var bar = Fx.Thing("Side bar", t, Fx.Cylinder(r * 0.6f, GoalD), tint, Center + new NV3((x + back) / 2f, GoalH, z));
            bar.transform.rotation = Quaternion.Euler(0, 0, 90f);
        }
        var cross = Fx.Thing("Crossbar", t, Fx.Cylinder(r, GoalW + r * 2f), post, Center + new NV3(x, GoalH, 0));
        cross.transform.rotation = Quaternion.Euler(90f, 0, 0);
        var cc = cross.AddComponent<CapsuleCollider>(); cc.radius = r; cc.height = GoalW + r * 2f; cc.direction = 1;
        var backBar = Fx.Thing("Back bar", t, Fx.Cylinder(r * 0.6f, GoalW), tint, Center + new NV3(back, GoalH, 0));
        backBar.transform.rotation = Quaternion.Euler(90f, 0, 0);

        // the net: back, top and sides, see-through grid
        var net = Fx.Unlit(Fx.C(1f, 1f, 1f, 0.75f), NetTexture());
        Net(new NV3(back, GoalH / 2f, 0), new NV3(0.04f, GoalH, GoalW), net);
        Net(new NV3((x + back) / 2f, GoalH, 0), new NV3(GoalD, 0.04f, GoalW), net);
        Net(new NV3((x + back) / 2f, GoalH / 2f, -GoalW / 2f), new NV3(GoalD, GoalH, 0.04f), net);
        Net(new NV3((x + back) / 2f, GoalH / 2f, GoalW / 2f), new NV3(GoalD, GoalH, 0.04f), net);
        // a coloured floor inside the goal
        Fx.Thing("Goal floor", t, Fx.Plane(GoalD, GoalW), Fx.Lit(Color.Lerp(team, Color.white, 0.35f), null, 0.2f), Center + new NV3((x + back) / 2f, 0.015f, 0), false);
    }

    void Net(NV3 at, NV3 size, Material mat)
    {
        var go = Fx.Thing("Net", root.transform, Fx.Box(size.X, size.Y, size.Z, 1.2f), mat, Center + at, false);
        var box = go.AddComponent<BoxCollider>();
        box.size = Fx.V(size + new NV3(0.1f, 0.1f, 0.1f));
    }

    // ---------------------------------------------------------------- where things are

    internal NV3 Spawn(int team, int index)
    {
        float x = (team == 0 ? -1f : 1f) * L * 0.28f;
        float z = ((index % 3) - 1) * 5f;
        return Center + new NV3(x, 1.4f, z);
    }

    internal NV3 BallStart => Center + new NV3(0, 2.5f, 0);

    /// The team that scored, or -1. The whole ball must be over the line, under the bar, between the posts.
    internal int Scored(NV3 ball, float r)
    {
        var p = ball - Center;
        if (MathF.Abs(p.Z) > GoalW / 2f || p.Y > GoalH + r || p.Y < -2f) return -1;
        if (p.X > L / 2f + r) return 0;  // into blue's goal: red scores
        if (p.X < -L / 2f - r) return 1; // into red's goal: blue scores
        return -1;
    }

    internal bool OnPitch(NV3 pos)
    {
        var p = pos - Center;
        return MathF.Abs(p.X) < L / 2f + GoalD + 2f && MathF.Abs(p.Z) < W / 2f + 2f && p.Y > -3f && p.Y < WallH + 2f;
    }

    internal bool Lost(NV3 pos) => (pos - Center).Y < -15f || (pos - Center).Length() > 120f;

    // ---------------------------------------------------------------- textures

    /// Mowed stripes and the pitch's white lines (outer line, halfway line, centre circle, boxes, spots, corners).
    static Texture2D GrassTexture()
    {
        const int w = 1600, h = 1046; // (L + 6) x (W + 6) metres
        float mw = L + 6f, mh = W + 6f, ppm = w / mw, lineW = 0.09f;
        return Fx.Texture(w, h, (x, y) =>
        {
            float fx = (x + 0.5f) / w * mw - mw / 2f, fz = (y + 0.5f) / h * mh - mh / 2f;
            bool stripe = ((int)MathF.Floor((fx + 100f) / 4f) & 1) == 0;
            float n = 0.04f * MathF.Sin(fx * 3.1f + fz * 1.7f) * MathF.Sin(fz * 2.3f - fx * 0.9f);
            float g = stripe ? 0.62f : 0.52f;
            var grass = new NV3(0.16f + n, g + n, 0.17f + n * 0.5f);
            float d = 9f, hx = L / 2f, hz = W / 2f;
            // outer line
            d = MathF.Min(d, Seg(fx, fz, -hx, -hz, hx, -hz)); d = MathF.Min(d, Seg(fx, fz, -hx, hz, hx, hz));
            d = MathF.Min(d, Seg(fx, fz, -hx, -hz, -hx, hz)); d = MathF.Min(d, Seg(fx, fz, hx, -hz, hx, hz));
            // halfway line, centre circle and spot
            d = MathF.Min(d, Seg(fx, fz, 0, -hz, 0, hz));
            d = MathF.Min(d, MathF.Abs(MathF.Sqrt(fx * fx + fz * fz) - 4.6f));
            d = MathF.Min(d, MathF.Max(0f, MathF.Sqrt(fx * fx + fz * fz) - 0.18f));
            foreach (float s in new[] { -1f, 1f })
            {
                float ex = s * hx;
                // penalty box 7.5 deep x 18 wide, goal box 3 deep x 11 wide
                d = MathF.Min(d, Box(fx, fz, ex, s * 7.5f, 9f)); d = MathF.Min(d, Box(fx, fz, ex, s * 3f, 5.5f));
                float px = ex - s * 6f;
                d = MathF.Min(d, MathF.Max(0f, MathF.Sqrt((fx - px) * (fx - px) + fz * fz) - 0.15f));
                // the arc outside the penalty box
                float ax = fx - px, ar = MathF.Sqrt(ax * ax + fz * fz);
                if (s * (ex - fx) > 7.5f) d = MathF.Min(d, MathF.Abs(ar - 4.6f));
                foreach (float t in new[] { -1f, 1f })
                {
                    float cx = fx - ex, cz = fz - t * hz;
                    if (s * cx <= 0 && t * cz <= 0) d = MathF.Min(d, MathF.Abs(MathF.Sqrt(cx * cx + cz * cz) - 1f));
                }
            }
            float a = Mathf.Clamp01((lineW - d) * ppm + 0.5f);
            var c = grass + (new NV3(0.96f, 0.97f, 0.95f) - grass) * a;
            return Fx.C32(c.X, c.Y, c.Z);
        }, true);
    }

    static float Seg(float px, float pz, float ax, float az, float bx, float bz)
    {
        float vx = bx - ax, vz = bz - az, wx = px - ax, wz = pz - az;
        float t = Mathf.Clamp01((wx * vx + wz * vz) / (vx * vx + vz * vz + 1e-6f));
        float dx = px - (ax + vx * t), dz = pz - (az + vz * t);
        return MathF.Sqrt(dx * dx + dz * dz);
    }

    /// A box drawn from the goal line ex, depth dx (signed, into the pitch), half width hw.
    static float Box(float px, float pz, float ex, float dx, float hw)
    {
        float ix = ex - dx;
        return MathF.Min(MathF.Min(Seg(px, pz, ex, -hw, ix, -hw), Seg(px, pz, ex, hw, ix, hw)), Seg(px, pz, ix, -hw, ix, hw));
    }

    static Texture2D NetTexture() => Fx.Texture(128, 128, (x, y) =>
    {
        float u = (x % 32) / 32f, v = (y % 32) / 32f;
        float d = MathF.Min(MathF.Min(u, 1f - u), MathF.Min(v, 1f - v));
        float a = Mathf.Clamp01((0.07f - d) * 40f);
        return new Color32(255, 255, 255, (byte)(a * 255));
    });
}
