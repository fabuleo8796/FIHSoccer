using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using NV3 = System.Numerics.Vector3;
using Object = UnityEngine.Object;

namespace FIHSoccer;

/// The pitch high above the level. Everything you see is modeled in Blender (blender/model.py): the floating island,
/// the striped pitch and its lines, the boards with their glowing rails and "FIH SOCCER", and the goal (placed twice,
/// the red one turned round) with a real strand net that ripples when the ball hits it. The physics shapes are
/// simple invisible colliders built here: the slab, the boards, invisible walls and a ceiling, posts, crossbars and
/// nets. Red defends the -X goal, blue the +X goal.
internal sealed class Arena
{
    internal const float L = 52f, W = 34f, GoalW = 8f, GoalH = 3.6f, GoalD = 2.8f, Board = 1.4f, WallH = 18f; // Board: its height
    internal static readonly Color Red = Fx.C(1f, 0.16f, 0.2f), Blue = Fx.C(0.15f, 0.45f, 1f);
    const int GroundLayer = 3;

    internal readonly NV3 Center;
    internal Crowd Crowd;
    internal Ball BallRef; // this pitch's ball (the match's or the home screen's), for the crowd
    readonly GameObject root;
    readonly Net[] nets = new Net[2]; // 0 red (-X), 1 blue (+X)
    readonly ClothNet[] cloths = new ClothNet[2]; // the same, as real cloth (Graphics / ClothNets)
    readonly bool cloth = Plugin.ClothNets.Value;

    public Arena(NV3 center)
    {
        Center = center;
        root = new GameObject("FIHSoccer Arena");
        Object.DontDestroyOnLoad(root);
        root.transform.position = Fx.V(center);
        try { Models(); }
        catch (Exception e) { Plugin.Logger.LogError("arena models: " + e); }
        if (Plugin.Stadium.Value)
        {
            // the stadium and its crowd round the pitch (blender/stadium.py): looks only, no colliders (nothing can
            // get there: the walls and the ceiling keep the ball and Flippy on the pitch)
            try { FIHSoccer.Models.Spawn("stadium", root.transform); }
            catch (Exception e) { Plugin.Logger.LogError("stadium: " + e); }
            try { Crowd = new Crowd(root.transform, center); }
            catch (Exception e) { Plugin.Logger.LogError("crowd: " + e); Crowd = null; }
        }
        try { Colliders(); }
        catch (Exception e) { Plugin.Logger.LogError("arena colliders: " + e); }
        Plugin.Logger.LogInfo($"arena built at {center}");
    }

    internal void Destroy()
    {
        Crowd?.Destroy();
        Crowd = null;
        if (root != null) Object.Destroy(root);
    }

    void Models()
    {
        FIHSoccer.Models.Spawn("arena", root.transform);
        foreach (var (team, color) in new[] { (1, Blue), (0, Red) })
        {
            var g = new GameObject(team == 1 ? "Goal blue" : "Goal red");
            g.transform.SetParent(root.transform, false);
            if (team == 0) g.transform.localRotation = Quaternion.Euler(0f, 180f, 0f); // the model is the +X goal
            foreach (var (part, filter) in FIHSoccer.Models.Spawn("goal", g.transform, color, p => p.Material == "Net"))
                if (part.Material == "Net")
                {
                    if (cloth) cloths[team] = new ClothNet(part, filter.sharedMesh);
                    else nets[team] = new Net(part, filter.sharedMesh);
                }
        }
    }

    // ---------------------------------------------------------------- physics shapes (invisible)

    void Colliders()
    {
        Box("Slab", new NV3(0, -0.6f, 0), new NV3(L + 8f, 1.2f, W + 8f), GroundLayer);

        // the boards (their pitch side is where the modeled screens are)
        float hx = L / 2f + 0.25f, hz = W / 2f + 0.25f, endLen = (W - GoalW) / 2f;
        Box("Board N", new NV3(0, Board / 2f, hz), new NV3(L + 1f, Board, 0.5f), GroundLayer);
        Box("Board S", new NV3(0, Board / 2f, -hz), new NV3(L + 1f, Board, 0.5f), GroundLayer);
        foreach (float sx in new[] { -1f, 1f })
            foreach (float sz in new[] { -1f, 1f })
                Box("Board end", new NV3(sx * hx, Board / 2f, sz * (GoalW / 2f + endLen / 2f)), new NV3(0.5f, Board, endLen), GroundLayer);

        // invisible walls and ceiling (so the ball and Flippy stay in), the ends open only at the goal mouths
        Box("Wall", new NV3(0, WallH / 2f, hz + 0.5f), new NV3(L + 12f, WallH, 1f), GroundLayer);
        Box("Wall", new NV3(0, WallH / 2f, -hz - 0.5f), new NV3(L + 12f, WallH, 1f), GroundLayer);
        foreach (float sx in new[] { -1f, 1f })
        {
            foreach (float sz in new[] { -1f, 1f })
                Box("Wall", new NV3(sx * (hx + 0.5f), WallH / 2f, sz * (GoalW / 2f + endLen / 2f)), new NV3(1f, WallH, endLen), GroundLayer);
            Box("Wall", new NV3(sx * (hx + 0.5f), GoalH + (WallH - GoalH) / 2f, 0), new NV3(1f, WallH - GoalH, GoalW + 1f), GroundLayer);
            Box("Wall", new NV3(sx * (hx + GoalD + 1f), WallH / 2f, 0), new NV3(1f, WallH, GoalW + 2f), GroundLayer); // behind the goals
        }
        Box("Ceiling", new NV3(0, WallH, 0), new NV3(L + 12f, 1f, W + 12f), GroundLayer);

        // goals: round posts and crossbar, the net's back, roof and sides
        const float r = 0.14f;
        foreach (float side in new[] { -1f, 1f })
        {
            float x = side * L / 2f, back = x + side * GoalD;
            float give = cloth ? ClothNet.Give : 0f; // cloth nets bulge: their hard stop sits a little behind them
            foreach (float z in new[] { -GoalW / 2f, GoalW / 2f })
                Capsule("Post", new NV3(x, GoalH / 2f, z), r, GoalH, 1);
            Capsule("Crossbar", new NV3(x, GoalH, 0), r, GoalW + r * 2f, 2);
            Box("Net", new NV3(back + side * give, GoalH / 2f, 0), new NV3(0.14f, GoalH + 0.1f, GoalW + 0.1f + 2f * give), 0);
            Box("Net", new NV3((x + back) / 2f, GoalH + give, 0), new NV3(GoalD + 0.1f, 0.14f, GoalW + 0.1f + 2f * give), 0);
            Box("Net", new NV3((x + back) / 2f, GoalH / 2f, -GoalW / 2f - give), new NV3(GoalD + 0.1f, GoalH + 0.1f, 0.14f), 0);
            Box("Net", new NV3((x + back) / 2f, GoalH / 2f, GoalW / 2f + give), new NV3(GoalD + 0.1f, GoalH + 0.1f, 0.14f), 0);
        }
    }

    /// Posts, crossbars and nets were on the default layer; if the ball's layer doesn't touch it, they move to the ball's.
    static int FrameLayer => Physics.GetIgnoreLayerCollision(Ball.Layer, 0) ? Ball.Layer : 0;

    void Box(string name, NV3 at, NV3 size, int layer)
    {
        var go = new GameObject(name);
        go.transform.SetParent(root.transform, false);
        go.transform.position = Fx.V(Center + at);
        go.layer = layer == 0 ? FrameLayer : layer;
        go.AddComponent<BoxCollider>().size = Fx.V(size);
    }

    void Capsule(string name, NV3 at, float radius, float height, int axis)
    {
        var go = new GameObject(name);
        go.transform.SetParent(root.transform, false);
        go.transform.position = Fx.V(Center + at);
        go.layer = FrameLayer;
        var c = go.AddComponent<CapsuleCollider>();
        c.radius = radius;
        c.height = height;
        c.direction = axis;
    }

    // ---------------------------------------------------------------- the nets: catch the ball softly and ripple

    float[] lastTouch = { -9f, -9f };

    /// Every physics step: a ball flying into a net from inside the goal gets slowed (nets don't bounce) and the net
    /// bulges where it hit, then wobbles back.
    internal void NetTouch(Ball ball, float now)
    {
        if (ball == null || ball.Frozen) return;
        if (cloth)
        {
            // both cloth nets, each in its own frame (the red goal is the model turned round)
            var bp = ball.Pos - Center;
            var bv = ball.Vel;
            for (int g = 0; g < 2; g++)
            {
                var c = cloths[g];
                if (c == null) continue;
                float f = g == 1 ? 1f : -1f;
                var lb = new NV3(bp.X * f, bp.Y, bp.Z * f);
                var gv = new NV3(bv.X * f, bv.Y, bv.Z * f);
                var nv = c.Step(lb, ball.Radius, gv, Time.fixedDeltaTime, out bool touched);
                if (nv != gv) ball.SetVel(new NV3(nv.X * f, nv.Y, nv.Z * f));
                if (touched && now - lastTouch[g] > 0.3f)
                {
                    lastTouch[g] = now;
                    Sfx.At("net", ball.Pos, Math.Clamp(gv.Length() / 20f, 0.3f, 1f), Sfx.Vary());
                }
            }
            return;
        }
        var p = ball.Pos - Center;
        var v = ball.Vel;
        float r = ball.Radius;
        int team = p.X > 0f ? 1 : 0;
        float flip = team == 1 ? 1f : -1f;
        var lp = new NV3(p.X * flip, p.Y, p.Z * flip); // in the +X goal's frame (the model's)
        var lv = new NV3(v.X * flip, v.Y, v.Z * flip);
        if (lp.X < L / 2f || MathF.Abs(lp.Z) > GoalW / 2f + 0.3f || lp.Y > GoalH + 0.3f || now - lastTouch[team] < 0.25f) return;
        float back = L / 2f + GoalD, reach = r + 0.2f;
        NV3 n, at;
        float vn;
        if (lp.X > back - reach && lv.X > 2f) { n = NV3.UnitX; vn = lv.X; at = new NV3(back, lp.Y, lp.Z); }
        else if (lp.Y > GoalH - reach && lv.Y > 2f) { n = NV3.UnitY; vn = lv.Y; at = new NV3(lp.X, GoalH, lp.Z); }
        else if (MathF.Abs(lp.Z) > GoalW / 2f - reach && MathF.Sign(lp.Z) * lv.Z > 2f)
        {
            float s = MathF.Sign(lp.Z);
            n = new NV3(0, 0, s); vn = MathF.Abs(lv.Z); at = new NV3(lp.X, lp.Y, s * GoalW / 2f);
        }
        else return;
        lastTouch[team] = now;
        var dir = NV3.Normalize(n * 0.75f + NV3.Normalize(lv) * 0.25f);
        nets[team]?.Hit(at, dir, Math.Clamp(vn * 0.035f, 0.1f, 0.65f), now);
        Sfx.At("net", Center + new NV3(at.X * flip, at.Y, at.Z * flip), Math.Clamp(vn / 20f, 0.3f, 1f), Sfx.Vary());
        ball.Soften(new NV3(n.X * flip, n.Y, n.Z * flip), 0.2f, 0.65f);
    }

    internal void Tick(float now)
    {
        nets[0]?.Tick(now);
        nets[1]?.Tick(now);
        Led(now);
        if (Crowd != null)
        {
            // the home screen's demo drives the boards itself (KICKOFF row = its kickoff); a match has its phases
            bool demo = LedOverride >= 0 || !Match.Exists || Match.Arena != this;
            bool kickoff = demo ? LedOverride == 3 : Match.Phase == Phase.Kickoff;
            bool live = demo || Match.Phase == Phase.Live;
            int winner = demo || Match.Phase != Phase.Over ? -2 : Match.ScoreR > Match.ScoreB ? 0 : Match.ScoreB > Match.ScoreR ? 1 : -1;
            NV3? ball = BallRef != null ? BallRef.Pos : null;
            try { Crowd.Tick(kickoff, live, ball, winner); }
            catch (Exception e) { Plugin.Logger.LogError("crowd: " + e); Crowd.Destroy(); Crowd = null; }
        }
    }

    // ---------------------------------------------------------------- the LED boards

    float scroll;
    int ledRow = -1;
    internal int LedOverride = -1;          // the home screen's demo match drives the boards itself
    internal Color LedTint = Color.white;

    /// led.png holds four messages, one per quarter: FIH SOCCER (normal), GOAL! (white, tinted the scorer's colour,
    /// flashing), FIRE SHOT (after a fire shot), KICKOFF (during the countdown). The text scrolls along the boards.
    void Led(float now)
    {
        var led = FIHSoccer.Models.Find("LedScreen");
        if (led == null) return;
        int row = 0;
        var tint = Color.white;
        if (LedOverride >= 0) { row = LedOverride; tint = LedTint; }
        else if (Match.Phase == Phase.Goal && Match.LastScorer >= 0)
        {
            row = 1;
            var c = Match.LastScorer == 0 ? Red : Blue;
            tint = ((int)(now * 5f) & 1) == 0 ? c : Color.Lerp(c, Color.white, 0.55f);
        }
        else if (Match.Phase == Phase.Kickoff) row = 3;
        else if (now - Match.FireShotAt < 2.5f) { row = 2; if (Match.FireShotKind == Ball.Purple) tint = Fx.C(0.85f, 0.45f, 1f); }
        scroll = (scroll + Time.deltaTime * (row == 0 ? 0.07f : 0.15f)) % 1f;
        led.mainTextureOffset = new Vector2 { x = scroll, y = -0.25f * row };
        if (row != ledRow || row == 1 || row == 2) Fx.Paint(led, tint);
        ledRow = row;
    }

    /// One goal's net mesh, moved on the CPU while it ripples (a few thousand vertices for a second or two).
    sealed class Net
    {
        readonly Mesh mesh;
        readonly float[] rest;
        readonly float[] pin;     // 0 at the frame (the net is tied there), 1 a little way in
        readonly Il2CppStructArray<Vector3> moved;
        NV3 hit, dir;
        float amp, start = -99f;
        bool moving;

        public Net(Part part, Mesh mesh)
        {
            this.mesh = mesh;
            rest = part.Positions;
            int n = part.VertexCount;
            moved = new Il2CppStructArray<Vector3>(n);
            pin = new float[n];
            float x0 = L / 2f, x1 = L / 2f + GoalD;
            for (int i = 0; i < n; i++)
            {
                float x = rest[i * 3], y = rest[i * 3 + 1], z = rest[i * 3 + 2];
                float a = MathF.Max(0f, MathF.Min(x - x0, x1 - x)), b = MathF.Max(0f, MathF.Min(y, GoalH - y)), c = MathF.Max(0f, MathF.Min(z + GoalW / 2f, GoalW / 2f - z));
                // on a side of the box one distance is ~0; the middle one is how far the edge (the frame) is
                float lo = MathF.Min(a, MathF.Min(b, c)), hi = MathF.Max(a, MathF.Max(b, c));
                float mid = a + b + c - lo - hi;
                pin[i] = Mathf.Clamp01(mid / 0.7f);
            }
        }

        public void Hit(NV3 at, NV3 direction, float amplitude, float now)
        {
            hit = at; dir = direction; amp = amplitude; start = now; moving = true;
        }

        public void Tick(float now)
        {
            if (!moving) return;
            float t = now - start;
            bool done = t > 2.4f;
            // a quick bulge (peak ~0.13 s), then it swings back and settles
            float env = done ? 0f : MathF.Exp(-3.1f * t) * MathF.Sin(11f * t) / 0.67f;
            float sigma2 = 2f * (1f + amp) * (1f + amp);
            for (int i = 0; i < pin.Length; i++)
            {
                float x = rest[i * 3], y = rest[i * 3 + 1], z = rest[i * 3 + 2];
                float k = 0f;
                if (!done && pin[i] > 0f)
                {
                    float dx = x - hit.X, dy = y - hit.Y, dz = z - hit.Z;
                    k = amp * env * pin[i] * MathF.Exp(-(dx * dx + dy * dy + dz * dz) / sigma2);
                }
                moved[i] = new Vector3 { x = x + dir.X * k, y = y + dir.Y * k, z = z + dir.Z * k };
            }
            mesh.vertices = moved;
            if (done) moving = false;
        }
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
        float over = MathF.Min(r, GoalD - r - 0.3f); // a big ball counts once it's deep enough in
        if (p.X > L / 2f + over) return 0;  // into blue's goal: red scores
        if (p.X < -L / 2f - over) return 1; // into red's goal: blue scores
        return -1;
    }

    internal bool OnPitch(NV3 pos)
    {
        var p = pos - Center;
        return MathF.Abs(p.X) < L / 2f + GoalD + 2f && MathF.Abs(p.Z) < W / 2f + 2f && p.Y > -3f && p.Y < WallH + 2f;
    }

    /// Out past the walls (it can't get there through them: something pushed it).
    internal bool Outside(NV3 pos)
    {
        var p = pos - Center;
        return MathF.Abs(p.X) > L / 2f + GoalD + 2f || MathF.Abs(p.Z) > W / 2f + 2f || p.Y > WallH + 3f;
    }

    /// Somewhere the ball can't be (through a board or wall, under the grass, over the roof): where to put it back
    /// (just inside, at the same spot along the board) and which way was out.
    internal bool Stuck(NV3 pos, float r, out NV3 back, out NV3 outward)
    {
        var p = pos - Center;
        var q = p;
        outward = NV3.Zero;
        bool inGoal = MathF.Abs(p.Z) < GoalW / 2f + 0.3f && MathF.Abs(p.X) < L / 2f + GoalD + 0.4f && p.Y < GoalH + 0.4f;
        float inX = L / 2f - r - 0.15f, inZ = W / 2f - r - 0.15f;
        if (!inGoal && MathF.Abs(p.X) > L / 2f + 0.35f) { q.X = MathF.Sign(p.X) * inX; outward.X = MathF.Sign(p.X); }
        if (MathF.Abs(p.Z) > W / 2f + 0.35f) { q.Z = MathF.Sign(p.Z) * inZ; outward.Z = MathF.Sign(p.Z); }
        if (p.Y < -0.1f) { q.Y = r + 0.05f; outward.Y = -1f; }
        if (p.Y > WallH + 0.5f) { q.Y = WallH - r - 0.6f; outward.Y = 1f; }
        back = Center + q;
        if (outward == NV3.Zero) return false;
        outward = NV3.Normalize(outward);
        return true;
    }

    internal bool Lost(NV3 pos) => (pos - Center).Y < -15f || (pos - Center).Length() > 120f;
}
