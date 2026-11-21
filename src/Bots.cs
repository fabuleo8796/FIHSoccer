using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
using NV3 = System.Numerics.Vector3;
using Object = UnityEngine.Object;

namespace FIHSoccer;

/// CPU players. They fill each team up to the team size (1v1, 2v2, 3v3) round whoever plays, and look like the crowd's
/// phones (fan.glb), Flippy-sized, in their team's colours with a gem over their heads. The host's game runs them (a
/// chaser that lines up behind the ball and shoots or dribbles, a keeper when the team has two or more, the others in
/// support; headers, clearances, keeper dives) and sends where they are to everyone else ten times a second. Their
/// kicks are the host's kicks (it takes the ball). Levels: Easy, Normal, Hard, Pro: speed, reactions, aim, power,
/// fire shots, headers and saves.
internal static class Bots
{
    internal static readonly string[] Levels = { "Easy", "Normal", "Hard", "Pro" };
    internal static readonly string[] Sizes = { "Off", "1v1", "2v2", "3v3" };
    static readonly float[] Speed = { 5.5f, 7.2f, 8.8f, 10.5f };
    static readonly float[] Accel = { 9f, 14f, 20f, 28f };
    static readonly float[] Think = { 0.45f, 0.28f, 0.16f, 0.08f };   // seconds between decisions (reactions)
    static readonly float[] AimErr = { 3.4f, 2.1f, 1.2f, 0.5f };       // metres off at the goal
    static readonly float[] PowerMin = { 12f, 14.5f, 16.5f, 18f }, PowerMax = { 16f, 19f, 21f, 21.4f };
    static readonly float[] FireChance = { 0f, 0.05f, 0.15f, 0.3f };
    static readonly float[] JumpSkill = { 0.15f, 0.45f, 0.75f, 0.95f }; // goes up for a header
    static readonly float[] KeeperSkill = { 0.4f, 0.65f, 0.85f, 0.95f };// reacts to a shot in time
    static readonly float[] ShootRange = { 17f, 23f, 28f, 32f };
    internal const float Scale = 1.9f; // the fan's phone, Flippy-sized (about 1.4 m)

    internal static readonly List<CpuBot> All = new();
    static readonly List<(NV3 pos, int team)> humans = new();
    static readonly System.Random rnd = new();
    static GameObject root;
    internal static Mesh[] Body = new Mesh[2];
    internal static Mesh[,] Arms = new Mesh[2, 3]; // down, up, wave
    internal static Material Calm, Cheer;
    internal static Mesh GemMesh;
    internal static Material[] GemMat = new Material[2];
    static bool ready, failed;
    static float nextCompose, nextRoles, liveSince;
    static Phase lastPhase = Phase.Over;

    /// After a kickoff the side that conceded (the people's side at the start) plays the ball first: the other side's
    /// CPUs wait outside the centre circle until the ball has moved, or for 4 seconds.
    static bool Waiting(int team)
    {
        if (Match.Phase != Phase.Live || Match.Now - liveSince > 4f) return false;
        int kicks = Match.LastScorer >= 0 ? 1 - Match.LastScorer : Match.MyTeam;
        if (team == kicks) return false;
        var b = Match.Ball;
        return b != null && b.Speed < 1f && Flat(b.Pos - Match.Center).Length() < 1.5f;
    }

    internal static int Level => Math.Clamp(Plugin.CpuLevel.Value, 0, 3);

    internal static int MaterialCount => Calm != null ? 2 : 0;

    internal static IEnumerable<Material> Materials()
    {
        if (Calm != null) yield return Calm;
        if (Cheer != null) yield return Cheer;
    }

    static float flippyHeight = -1f;

    /// How tall your Flippy is (its body's collider), so the CPU players match it; 1.4 m if it can't be measured.
    internal static float FlippyHeight
    {
        get
        {
            if (flippyHeight > 0f) return flippyHeight;
            float h = 1.4f;
            try
            {
                var me = EHS.PlayerRef.LocalPlayer;
                var c = me != null ? me.playerCollider : null;
                if (c != null)
                {
                    var size = c.bounds.size;
                    float m = MathF.Max(size.x, MathF.Max(size.y, size.z));
                    if (m > 0.5f && m < 4f) { h = m; flippyHeight = m; }
                }
            }
            catch { }
            return h;
        }
    }
    static float R() => (float)rnd.NextDouble();
    static NV3 Flat(NV3 v) => new(v.X, 0f, v.Z);
    internal static int Count(int team) { int n = 0; foreach (var b in All) if (b.Team == team) n++; return n; }

    static bool Ready()
    {
        if (ready) return true;
        if (failed) return false;
        try
        {
            var parts = Models.Get("fan");
            Part P(string n) => parts.Find(p => p.Node == n) ?? parts.Find(p => p.Node == "ArmsDown");
            string[] poses = { "ArmsDown", "ArmsUp", "ArmsWave" };
            for (int t = 0; t < 2; t++)
            {
                float shift = 0.125f * (t == 0 ? 0 : 2);
                var b = new Crowd.Batch();
                b.Add(P("Body"), NV3.Zero, NV3.UnitZ, Scale, shift);
                b.Add(P("Screen"), NV3.Zero, NV3.UnitZ, Scale, shift);
                Body[t] = b.Build("cpu body " + t);
                for (int k = 0; k < 3; k++)
                {
                    var a = new Crowd.Batch();
                    a.Add(P(poses[k]), NV3.Zero, NV3.UnitZ, Scale, shift);
                    Arms[t, k] = a.Build("cpu arms " + t + k);
                }
            }
            Calm = Models.MaterialOf(P("Body"), null);
            Cheer = new Material(Calm) { hideFlags = HideFlags.HideAndDontSave };
            var half = new Vector2 { x = 0.5f, y = 0f };
            Cheer.mainTextureOffset = half;
            if (Cheer.HasProperty("_BaseMap")) Cheer.SetTextureOffset("_BaseMap", half);
            GemMesh = Models.MeshOf(Models.Get("marker")[0]);
            GemMat[0] = Fx.Lit(Arena.Red, null, 0.8f);
            GemMat[1] = Fx.Lit(Arena.Blue, null, 0.8f);
            ready = true;
        }
        catch (Exception e) { failed = true; Plugin.Logger.LogError("bots: " + e); }
        return ready;
    }

    static Transform Root()
    {
        if (root == null)
        {
            root = new GameObject("FIHSoccer Bots");
            Object.DontDestroyOnLoad(root);
        }
        return root.transform;
    }

    internal static void Clear()
    {
        foreach (var b in All) b.Destroy();
        All.Clear();
    }

    /// Where a bot starts: on its own half, spread out (people start at L x 0.28 in the lines z = -5, 0, 5).
    internal static NV3 Spawn(int team, int k)
    {
        float side = team == 0 ? -1f : 1f;
        return Match.Center + new NV3(side * (8f + 6f * k), 0f, (k % 2 == 0 ? -2.5f : 7.5f) * -side);
    }

    internal static void ToSpawn()
    {
        foreach (var b in All) { b.SetPos(Spawn(b.Team, b.Index)); b.Happy = false; b.ArmsUp = false; }
    }

    // ---------------------------------------------------------------- the host: who plays, and the brains

    /// Bots fill each team up to the team size round the people who joined (none while nobody plays, or training).
    static void Compose()
    {
        int size = Math.Clamp(Plugin.TeamSize.Value, 0, 3);
        if (Training.Active || Match.Phase == Phase.Warmup) size = 0; // the lobby: people only
        var people = new int[2];
        if (Match.Joined) people[Match.MyTeam == 0 ? 0 : 1]++;
        foreach (var p in Match.Peers.Values) if (p.Joined) people[p.Team == 0 ? 0 : 1]++;
        if (people[0] + people[1] == 0) size = 0;
        bool changed = false;
        for (int t = 0; t < 2; t++)
        {
            int want = Math.Max(0, size - people[t]);
            var mine = All.FindAll(b => b.Team == t);
            while (mine.Count < want)
            {
                if (!Ready()) return;
                var b = new CpuBot(t, mine.Count, Root());
                b.SetPos(Spawn(t, mine.Count));
                All.Add(b);
                mine.Add(b);
                changed = true;
            }
            while (mine.Count > want)
            {
                var b = mine[mine.Count - 1];
                mine.RemoveAt(mine.Count - 1);
                All.Remove(b);
                b.Destroy();
                changed = true;
            }
        }
        if (changed)
        {
            Plugin.Logger.LogInfo($"bots: {Count(0)} red, {Count(1)} blue ({Levels[Level]})");
            Match.Touch();
        }
    }

    static void FindHumans()
    {
        humans.Clear();
        try
        {
            var local = EHS.PlayerRef.LocalPlayer;
            if (Match.Joined && local != null) humans.Add((Fx.N(local.transform.position), Match.MyTeam));
            var list = EHS.PlayerRef.GetConnectedPlayersClientSnapshot();
            if (list == null) return;
            foreach (var p in list)
            {
                if (p == null || (local != null && p.Pointer == local.Pointer)) continue;
                foreach (var peer in Match.Peers.Values)
                    if (peer.Joined && peer.OwnerId == p.OwnerId) { humans.Add((Fx.N(p.transform.position), peer.Team)); break; }
            }
        }
        catch { }
    }

    /// Chaser: the bot nearest the ball (unless a human teammate is clearly nearer: better bots leave it to you). Keeper:
    /// with two or more on the team, the other bot nearest its own goal. The rest support.
    static void Roles(int team)
    {
        var mates = All.FindAll(b => b.Team == team);
        if (mates.Count == 0) return;
        var bp = Match.Ball.Pos;
        float ownX = Match.Center.X + (team == 0 ? -1f : 1f) * Arena.L / 2f;
        CpuBot chaser = null;
        float best = float.MaxValue, human = float.MaxValue;
        int people = 0;
        foreach (var b in mates) { float d = Flat(bp - b.Pos).Length(); if (d < best) { best = d; chaser = b; } }
        foreach (var (pos, t) in humans) if (t == team) { people++; human = MathF.Min(human, Flat(bp - pos).Length()); }
        if (human < best - (Level >= 2 ? 1f : 3f)) chaser = null;
        CpuBot keeper = null;
        if (mates.Count + people >= 2)
        {
            float bk = float.MaxValue;
            foreach (var b in mates)
            {
                if (b == chaser) continue;
                float d = MathF.Abs(b.Pos.X - ownX);
                if (d < bk) { bk = d; keeper = b; }
            }
        }
        foreach (var b in mates) b.Role = b == chaser ? 0 : b == keeper ? 2 : 1;
    }

    internal static void FixedTick()
    {
        if (!Match.Exists || Match.Arena == null || Match.Ball == null) { if (All.Count > 0) Clear(); return; }
        float now = Match.Now, dt = Time.fixedDeltaTime;
        if (Match.Phase != lastPhase) { if (Match.Phase == Phase.Live) liveSince = now; lastPhase = Match.Phase; }
        if (Match.IsHost)
        {
            if (now >= nextCompose) { nextCompose = now + 1f; Compose(); }
            if (All.Count == 0) return;
            if (now >= nextRoles) { nextRoles = now + 0.25f; FindHumans(); Roles(0); Roles(1); }
            foreach (var b in All) Brain(b, now, dt);
            Separate();
        }
        else foreach (var b in All) b.Follow(dt, now);
        foreach (var b in All) b.Apply();
    }

    /// Test command: -1 off, 0 red, 1 blue, 2 both on the centre spot standing still.
    internal static int Posed = -1;

    internal static void Tick(float dt)
    {
        if (All.Count == 0) return;
        float now = Match.Now;
        foreach (var b in All) b.Animate(dt, now);
    }

    static void Brain(CpuBot b, float now, float dt)
    {
        var C = Match.Center;
        var ball = Match.Ball;
        float att = b.Team == 0 ? 1f : -1f; // red attacks +X
        var oppGoal = C + new NV3(att * Arena.L / 2f, 0f, 0f);
        var ownGoal = C - new NV3(att * Arena.L / 2f, 0f, 0f);
        var bp = ball.Pos;
        if (Posed >= 0)
        {
            // test command (trailer): one team's first CPU stands on the centre spot facing -Z, the rest far away
            b.Vel = NV3.Zero; b.Y = 0f; b.Vy = 0f; b.Happy = false; b.ArmsUp = false;
            bool shown = b.Index == 0 && (Posed == 2 || b.Team == Posed);
            b.Pos = shown ? C + new NV3(Posed == 2 ? (b.Team == 0 ? -1.4f : 1.4f) : 0f, 0f, 0f) : C + new NV3(b.Team == 0 ? -20f : 20f, 0f, 14f + b.Index * 2f);
            b.Face(b.Pos + new NV3(0f, 0f, -10f));
            return;
        }
        switch (Match.Phase)
        {
            case Phase.Kickoff:
                b.Vel = NV3.Zero; b.Y = 0f; b.Vy = 0f; b.Happy = false; b.ArmsUp = false;
                b.Face(bp);
                return;
            case Phase.Goal:
                Celebrate(b, Match.LastScorer == b.Team, dt);
                return;
            case Phase.Over:
                Celebrate(b, (Match.ScoreR > Match.ScoreB ? 0 : Match.ScoreB > Match.ScoreR ? 1 : -1) == b.Team, dt);
                return;
        }
        b.Happy = false; b.ArmsUp = false;
        int lv = Level;
        bool waiting = Waiting(b.Team);
        if (waiting)
        {
            // outside the centre circle, on its own half
            b.Target = C + new NV3(-att * 6.5f, 0f, (b.Index % 2 == 0 ? -1f : 1f) * (2f + 3f * b.Index));
        }
        else if (now >= b.NextThink)
        {
            b.NextThink = now + Think[lv] * (0.8f + 0.4f * R());
            Plan(b, now, att, ownGoal, oppGoal);
        }
        // move: steer towards the target, quick to turn on the better levels
        var to = Flat(b.Target - b.Pos);
        float dist = to.Length();
        float max = Speed[lv] * (b.Role == 2 ? 1.05f : 1f) * (b.Y > 0.05f ? 0.6f : 1f);
        var desired = dist > 0.05f ? to / dist * MathF.Min(max, dist * 3f) : NV3.Zero;
        var dv = desired - b.Vel;
        float maxDv = Accel[lv] * dt;
        if (dv.Length() > maxDv) dv = NV3.Normalize(dv) * maxDv;
        b.Vel += dv;
        b.Pos += b.Vel * dt;
        b.Pos.X = Math.Clamp(b.Pos.X, C.X - Arena.L / 2f + 0.5f, C.X + Arena.L / 2f - 0.5f);
        b.Pos.Z = Math.Clamp(b.Pos.Z, C.Z - Arena.W / 2f + 0.5f, C.Z + Arena.W / 2f - 0.5f);
        b.Pos.Y = C.Y;
        if (Flat(b.Vel).Length() > 1.5f) b.Yaw = MathF.Atan2(b.Vel.X, b.Vel.Z) * 180f / MathF.PI;
        else b.Face(bp);
        // a jump (headers, keeper saves)
        if (b.WantJump && b.Y <= 0f) { b.Vy = 7.6f; b.WantJump = false; }
        b.Vy -= 20f * dt;
        b.Y += b.Vy * dt;
        if (b.Y <= 0f) { b.Y = 0f; b.Vy = 0f; }
        // stuck next to a slow ball (it happens: boards, other players, an odd angle): straight at it, and a poke
        bool slowBall = ball.Speed < 2.5f && !ball.Frozen;
        if (!waiting && b.Role == 0 && slowBall && Flat(b.Vel).Length() < 0.6f && Flat(bp - b.Pos).Length() < 6f)
        {
            if (b.StillSince < 0f) b.StillSince = now;
            else if (now - b.StillSince > 0.9f) { b.Stuck = true; b.Target = bp; }
        }
        else { b.StillSince = -1f; if (!slowBall || b.Role != 0) b.Stuck = false; }
        if (!waiting) TryKick(b, now, att, ownGoal, oppGoal);
    }

    internal static string Describe()
    {
        if (All.Count == 0) return "no bots";
        var sb = new System.Text.StringBuilder();
        foreach (var b in All) sb.Append($"{(b.Team == 0 ? "red" : "blue")} {b.Index} role {b.Role} at {b.Pos - Match.Center} dressed {b.Dressed} npc {b.IsNpc}; ");
        return sb.ToString();
    }

    static void Celebrate(CpuBot b, bool won, float dt)
    {
        b.Vel *= MathF.Max(0f, 1f - dt * 4f);
        b.Pos += b.Vel * dt;
        b.Happy = won;
        b.ArmsUp = won;
        if (won && b.Y <= 0f && R() < 0.05f) b.Vy = 5f;
        b.Vy -= 20f * dt;
        b.Y += b.Vy * dt;
        if (b.Y <= 0f) { b.Y = 0f; b.Vy = 0f; }
    }

    static void Plan(CpuBot b, float now, float att, NV3 ownGoal, NV3 oppGoal)
    {
        var C = Match.Center;
        var ball = Match.Ball;
        var bp = ball.Pos;
        var bv = ball.Vel;
        int lv = Level;
        float r = ball.Radius;
        float ballH = bp.Y - C.Y;
        switch (b.Role)
        {
            case 2: // keeper
            {
                var home = new NV3(ownGoal.X + att * 1.8f, C.Y, C.Z + Math.Clamp((bp.Z - C.Z) * 0.45f, -Arena.GoalW / 2f + 0.7f, Arena.GoalW / 2f - 0.7f));
                float toward = -att * bv.X; // speed towards our goal
                bool shot = toward > 5f && MathF.Abs(bp.X - ownGoal.X) < 24f;
                if (shot && now - b.ShotSeen > 1.5f) { b.ShotSeen = now; b.KeeperReact = R() < KeeperSkill[lv]; }
                if (shot && b.KeeperReact && MathF.Abs(bv.X) > 0.5f)
                {
                    float t = (home.X - bp.X) / bv.X;
                    if (t > 0f && t < 2.5f)
                    {
                        float zc = Math.Clamp(bp.Z + bv.Z * t, C.Z - Arena.GoalW / 2f - 0.6f, C.Z + Arena.GoalW / 2f + 0.6f);
                        float yc = ballH + bv.Y * t - 4.9f * t * t;
                        b.Target = new NV3(home.X, C.Y, zc);
                        if (yc > 1.7f && t < 0.6f) b.WantJump = true;
                        return;
                    }
                }
                bool inBox = MathF.Abs(bp.X - ownGoal.X) < 9f && MathF.Abs(bp.Z - C.Z) < 9f && Flat(bv).Length() < 9f;
                if (inBox)
                {
                    b.Target = Behind(b, bp, bv, r, ownGoal + new NV3(att * 30f, 0f, 0f), 0.3f, out bool through);
                    if (!through) b.Target = AroundBall(b.Pos, b.Target, bp, r);
                }
                else b.Target = AroundBall(b.Pos, home, bp, r);
                return;
            }
            case 0: // chaser
            {
                if (b.Stuck) { b.Target = bp; return; } // stuck by a slow ball: straight at it
                float lead = Math.Clamp(Flat(bp - b.Pos).Length() / Speed[lv], 0f, 0.8f) * (lv >= 2 ? 1f : 0.5f);
                var aim = oppGoal + new NV3(0f, 0f, b.AimZ);
                b.Target = Behind(b, bp, bv, r, aim, lead, out bool through);
                if (!through) b.Target = AroundBall(b.Pos, b.Target, bp, r);
                // a header: the ball dropping near, up high
                if (ballH > 1.9f && ballH < 4.5f && Flat(bp - b.Pos).Length() < 2.6f && bv.Y < 2f && b.Y <= 0f && R() < JumpSkill[lv])
                    b.WantJump = true;
                return;
            }
            default: // support: ahead of the ball for a pass when attacking, between the ball and our goal when not
            {
                bool attacking = (bp.X - C.X) * att > -5f;
                float lateral = (bp.Z - C.Z > 0f ? -1f : 1f) * (b.Index % 2 == 0 ? 7f : 4f);
                var t = attacking ? new NV3(bp.X + att * 8f, C.Y, C.Z + lateral) : ownGoal + Flat(bp - ownGoal) * 0.45f + new NV3(0f, 0f, lateral * 0.5f);
                t.X = Math.Clamp(t.X, C.X - Arena.L / 2f + 2f, C.X + Arena.L / 2f - 2f);
                t.Z = Math.Clamp(t.Z, C.Z - Arena.W / 2f + 1.5f, C.Z + Arena.W / 2f - 1.5f);
                b.Target = AroundBall(b.Pos, t, bp, r);
                return;
            }
        }
    }

    /// Where to stand to hit the ball towards aim: right behind it, or round it on the near side if the bot is in front.
    /// through: the bot is lined up and runs at the ball. Next to a board the aim turns away from it, so the bot can
    /// always get behind the ball (it used to get stuck against the board).
    static NV3 Behind(CpuBot b, NV3 bp, NV3 bv, float r, NV3 aim, float lead, out bool through)
    {
        var C = Match.Center;
        through = false;
        var pred = bp + Flat(bv) * lead;
        pred.X = Math.Clamp(pred.X, C.X - Arena.L / 2f + 0.5f, C.X + Arena.L / 2f - 0.5f);
        pred.Z = Math.Clamp(pred.Z, C.Z - Arena.W / 2f + 0.5f, C.Z + Arena.W / 2f - 0.5f);
        var toAim = Flat(aim - pred);
        toAim = toAim.LengthSquared() > 0.01f ? NV3.Normalize(toAim) : NV3.UnitX;
        float room = r + 1.3f;
        float dz = pred.Z - C.Z, dx = pred.X - C.X;
        if (MathF.Abs(dz) > Arena.W / 2f - room) toAim = NV3.Normalize(toAim + new NV3(0f, 0f, -MathF.Sign(dz) * 0.9f));
        if (MathF.Abs(dx) > Arena.L / 2f - room && MathF.Abs(dz) > Arena.GoalW / 2f) toAim = NV3.Normalize(toAim + new NV3(-MathF.Sign(dx) * 0.9f, 0f, 0f));
        var fromBall = Flat(b.Pos - pred);
        float d = fromBall.Length();
        float align = d > 0.01f ? NV3.Dot(-fromBall / d, toAim) : 1f;
        var behind = pred - toAim * (r + 0.75f);
        if (align > 0.8f && Flat(b.Pos - behind).Length() < 1.6f) { through = true; return pred + toAim * 1.5f; }
        if (align > 0.35f) return behind;
        // in front of the ball or beside it: to its side first, then behind (AroundBall keeps the path off the ball)
        var perp = new NV3(-toAim.Z, 0f, toAim.X);
        if (NV3.Dot(perp, fromBall) < 0f) perp = -perp;
        return pred + perp * (r + 1.3f) - toAim * (r + (align < -0.3f ? 0.4f : 1.0f));
    }

    /// A path to target that doesn't run into the ball: if the straight line passes too close to it, a point beside
    /// the ball (on the bot's side) instead.
    static NV3 AroundBall(NV3 from, NV3 target, NV3 ball, float r)
    {
        float clear = r + 0.38f + 0.35f; // the ball, the bot's body, a gap
        var f = Flat(from);
        var c = Flat(ball);
        var seg = Flat(target) - f;
        float len2 = seg.LengthSquared();
        if (len2 < 0.04f) return target;
        float t = Math.Clamp(NV3.Dot(c - f, seg) / len2, 0f, 1f);
        if (t <= 0.02f || t >= 0.98f) return target;
        if ((f + seg * t - c).Length() >= clear) return target;
        // walk round the ball on the bot's side: 55 degrees further round from where it is now, towards the target
        var fromC = f - c;
        if (fromC.LengthSquared() < 1e-4f) fromC = new NV3(1f, 0f, 0f);
        float a0 = MathF.Atan2(fromC.Z, fromC.X), a1 = MathF.Atan2(Flat(target).Z - c.Z, Flat(target).X - c.X);
        float da = a1 - a0;
        while (da > MathF.PI) da -= 2f * MathF.PI;
        while (da < -MathF.PI) da += 2f * MathF.PI;
        float a = a0 + Math.Clamp(da, -0.96f, 0.96f);
        var w = ball + new NV3(MathF.Cos(a), 0f, MathF.Sin(a)) * (clear * 1.3f);
        var C = Match.Center;
        w.X = Math.Clamp(w.X, C.X - Arena.L / 2f + 0.5f, C.X + Arena.L / 2f - 0.5f);
        w.Z = Math.Clamp(w.Z, C.Z - Arena.W / 2f + 0.5f, C.Z + Arena.W / 2f - 0.5f);
        w.Y = target.Y;
        return w;
    }

    static void TryKick(CpuBot b, float now, float att, NV3 ownGoal, NV3 oppGoal)
    {
        var ball = Match.Ball;
        if (now < b.NextKick || ball.Frozen) return;
        var C = Match.Center;
        var bp = ball.Pos;
        float r = ball.Radius;
        var feet = b.Pos + new NV3(0f, b.Y, 0f);
        var d = bp - feet;
        var flatD = Flat(d);
        float flat = flatD.Length(), h = d.Y;
        if (flat > r + 0.75f || h < -0.3f || h > 1.6f + r) return;
        int lv = Level;
        var toward = flat > 0.01f ? flatD / flat : new NV3(att, 0f, 0f);
        var aim = oppGoal + new NV3(0f, 0f, Math.Clamp(b.AimZ + AimErr[lv] * (R() * 2f - 1f), -Arena.GoalW, Arena.GoalW));
        var toAim = Flat(aim - bp);
        float distGoal = toAim.Length();
        toAim = distGoal > 0.01f ? toAim / distGoal : new NV3(att, 0f, 0f);
        bool facing = NV3.Dot(toward, toAim) > 0.2f;
        bool header = b.Y > 0.3f;
        bool slow = Flat(ball.Vel).Length() < 6f;
        NV3 vel;
        int kind = 0;
        float cooldown = 0.35f;
        if (facing && distGoal < ShootRange[lv])
        {
            // a shot: arced so it gets there at the height picked (fire / purple shots fly flatter: less arc)
            float power = PowerMin[lv] + (PowerMax[lv] - PowerMin[lv]) * R();
            float lift = 0.6f;
            if (R() < FireChance[lv])
            {
                kind = header ? Ball.Purple : Ball.FireShot;
                power = Plugin.FireSpeed.Value * 1.4f * Math.Clamp(kind == Ball.Purple ? Plugin.PurplePower.Value : Plugin.FirePower.Value, 1f, 3f);
                lift = kind == Ball.Purple ? 0.45f : 0.58f;
            }
            else kind = Ball.KindFor(power, false);
            if (kind == Ball.Blue) lift = 0.8f;
            float yAim = 0.6f + R() * (lv >= 2 ? 2.2f : 1.4f) + (R() * 2f - 1f) * AimErr[lv] * 0.25f;
            float t = MathF.Max(0.15f, distGoal / power);
            float dy = C.Y + yAim - bp.Y;
            float g = 9.81f * lift;
            vel = toAim * power + new NV3(0f, (dy + 0.5f * g * t * t) / t, 0f);
            b.AimZ = (R() * 2f - 1f) * (Arena.GoalW / 2f - 0.8f); // somewhere else next time
        }
        else if ((bp.X - ownGoal.X) * att < Arena.L * 0.4f)
        {
            // our end: clear it away from our goal, roughly where it's going
            var dir = Flat(toward * 0.6f + new NV3(att * 0.7f, 0f, 0f));
            dir = dir.LengthSquared() > 0.01f ? NV3.Normalize(dir) : new NV3(att, 0f, 0f);
            float power = (PowerMin[lv] + (PowerMax[lv] - PowerMin[lv]) * R()) * 0.9f;
            vel = dir * power + new NV3(0f, 4.5f, 0f);
        }
        else
        {
            // a dribble (only lined up: no pushing it back the wrong way), calmer and not every moment; a stuck bot
            // pokes it anyway, roughly forwards
            if (!facing && !b.Stuck) return;
            var dir = facing ? NV3.Normalize(toward + toAim) : NV3.Normalize(toward * 1.4f + toAim * 0.6f);
            vel = dir * (slow ? 7f + 1.5f * lv : 6f + 1.2f * lv) + new NV3(0f, 1.2f, 0f);
            cooldown = 0.7f;
        }
        // never through the bot itself: the ball has to go away from it
        if (NV3.Dot(Flat(vel), toward) < 0.25f * Flat(vel).Length()) return;
        if (header && kind == 0) vel += new NV3(0f, -2f, 0f); // headers go down
        MatchStats.Hit(MatchStats.CpuId(b.Team), b.Team, true, kind, bp, ball.Vel);
        Match.BotKick(vel, bp - toward * r, kind);
        b.Stuck = false;
        b.StillSince = -1f;
        b.NextKick = now + cooldown;
        b.KickAt = now;
    }

    static void Separate()
    {
        for (int i = 0; i < All.Count; i++)
        {
            var a = All[i];
            for (int j = i + 1; j < All.Count; j++)
            {
                var c = All[j];
                var d = Flat(a.Pos - c.Pos);
                float l = d.Length();
                if (l < 1.0f && l > 1e-4f) { var push = d / l * ((1.0f - l) * 0.5f); a.Pos += push; c.Pos -= push; }
            }
            foreach (var (pos, _) in humans)
            {
                var d = Flat(a.Pos - pos);
                float l = d.Length();
                if (l < 1.1f && l > 1e-4f) a.Pos += d / l * ((1.1f - l) * 0.5f);
            }
        }
    }

    // ---------------------------------------------------------------- the network (the host sends, the others show)

    internal static void Write(BinaryWriter w)
    {
        w.Write((byte)All.Count);
        float now = Match.Now;
        foreach (var b in All)
        {
            byte flags = (byte)((b.ArmsUp ? 1 : 0) | (b.Happy ? 2 : 0) | (now - b.KickAt < 0.3f ? 4 : 0));
            w.Write((byte)b.Team); w.Write((byte)b.Index); w.Write(flags);
            w.Write(b.Pos.X); w.Write(b.Pos.Y); w.Write(b.Pos.Z); w.Write(b.Y); w.Write(b.Yaw);
        }
    }

    internal static void Read(BinaryReader r)
    {
        int n = r.ReadByte();
        float now = Match.Now;
        for (int i = 0; i < n; i++)
        {
            int team = r.ReadByte(), index = r.ReadByte();
            byte flags = r.ReadByte();
            var pos = new NV3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            float y = r.ReadSingle(), yaw = r.ReadSingle();
            if (i >= All.Count || All[i].Team != team || All[i].Index != index)
            {
                if (!Ready()) return;
                while (All.Count > i) { All[All.Count - 1].Destroy(); All.RemoveAt(All.Count - 1); }
                var nb = new CpuBot(team, index, Root());
                nb.SetPos(pos);
                All.Add(nb);
            }
            var b = All[i];
            b.Receive(pos, y, yaw, flags, now);
        }
        while (All.Count > n) { All[All.Count - 1].Destroy(); All.RemoveAt(All.Count - 1); }
    }
}

/// One CPU player: a kinematic body (so the ball and Flippy bump into it) and its phone model, animated.
internal sealed class CpuBot
{
    readonly GameObject go;
    readonly Rigidbody rb;
    readonly Transform model, gem;
    MeshRenderer bodyR, armsR;
    MeshFilter armsF;
    bool dressed;          // wearing Muddy (the game's own look) instead of the phone
    bool npc;              // that look is the Muddy NPC itself (not only its skin)
    internal bool Dressed => dressed;
    internal bool IsNpc => npc;
    float nextDress, gemY = 2.05f;
    readonly List<GameObject> skin = new();
    internal readonly int Team, Index;
    internal NV3 Pos, Vel, Target;
    internal float Y, Vy, Yaw, NextThink, NextKick, KickAt = -9f, AimZ, ShotSeen = -9f;
    internal int Role;
    internal bool ArmsUp, Happy, KeeperReact, WantJump, Stuck;
    internal float StillSince = -1f;
    float hop;
    int pose = -1;
    bool happyShown;
    // someone else's game: the host's updates
    NV3 netPos, netVel;
    float netY, netYaw, netAt = -1f;
    bool kickSeen;

    public CpuBot(int team, int index, Transform parent)
    {
        Team = team;
        Index = index;
        go = new GameObject($"FIHSoccer CPU {(team == 0 ? "red" : "blue")} {index + 1}");
        go.transform.SetParent(parent, false);
        go.layer = Ball.Layer;
        rb = go.AddComponent<Rigidbody>();
        rb.isKinematic = true;
        rb.useGravity = false;
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        var cap = go.AddComponent<CapsuleCollider>();
        cap.radius = 0.38f;
        cap.height = 1.4f;
        cap.center = Fx.V(0f, 0.7f, 0f);
        var m = new GameObject("Model");
        m.transform.SetParent(go.transform, false);
        model = m.transform;
        if (!Dress())
        {
            bodyR = Part("Body", model, Bots.Body[team], out _);
            armsR = Part("Arms", model, Bots.Arms[team, 0], out armsF);
        }
        var g = new GameObject("Gem");
        g.transform.SetParent(go.transform, false);
        g.AddComponent<MeshFilter>().sharedMesh = Bots.GemMesh;
        var gr = g.AddComponent<MeshRenderer>();
        gr.sharedMaterial = Bots.GemMat[team];
        gr.shadowCastingMode = ShadowCastingMode.Off;
        gem = g.transform;
        gem.localScale = Fx.V(0.9f, 0.9f, 0.9f);
        AimZ = (float)new System.Random().NextDouble() * 4f - 2f;
    }

    /// Muddy's look from the game (GameSkins), Flippy's size; the phone parts go away. False while it isn't there.
    bool Dress()
    {
        if (npc || !GameSkins.Wanted) return dressed;
        float h = Bots.FlippyHeight;
        if (NpcModel.Ready)
        {
            // the NPC itself: it replaces the skin if the bot was wearing that
            foreach (var g in skin) if (g != null) Object.Destroy(g);
            skin.Clear();
            if (!NpcModel.Dress(model, h, skin)) return dressed;
            npc = true;
            foreach (var g in skin) TeamLook.Apply(g, Team); // a red Muddy or a blue Muddy
        }
        else if (dressed || !GameSkins.Dress(model, h, skin)) return dressed;
        dressed = true;
        gemY = h + 0.55f;
        if (bodyR != null) { Object.Destroy(bodyR.gameObject); bodyR = null; }
        if (armsR != null) { Object.Destroy(armsR.gameObject); armsR = null; armsF = null; }
        return true;
    }

    static MeshRenderer Part(string name, Transform parent, Mesh mesh, out MeshFilter filter)
    {
        var o = new GameObject(name);
        o.transform.SetParent(parent, false);
        filter = o.AddComponent<MeshFilter>();
        filter.sharedMesh = mesh;
        var r = o.AddComponent<MeshRenderer>();
        r.sharedMaterial = Bots.Calm;
        return r;
    }

    internal void Destroy()
    {
        if (go != null) Object.Destroy(go);
    }

    internal void SetPos(NV3 p)
    {
        Pos = new NV3(p.X, Match.Center.Y, p.Z);
        Vel = NV3.Zero;
        Y = 0f; Vy = 0f;
        Target = Pos;
        var w = Fx.V(Pos);
        rb.position = w;
        go.transform.position = w;
        Face(Match.Center);
    }

    internal void Face(NV3 at)
    {
        var d = at - Pos;
        if (d.X * d.X + d.Z * d.Z > 0.01f) Yaw = MathF.Atan2(d.X, d.Z) * 180f / MathF.PI;
    }

    internal void Apply() => rb.MovePosition(Fx.V(Pos + new NV3(0f, Y, 0f)));

    internal void Receive(NV3 pos, float y, float yaw, byte flags, float now)
    {
        if (netAt > 0f && now - netAt > 0.01f) netVel = (pos - netPos) / MathF.Min(0.5f, now - netAt);
        netPos = pos; netY = y; netYaw = yaw; netAt = now;
        ArmsUp = (flags & 1) != 0;
        Happy = (flags & 2) != 0;
        bool kicking = (flags & 4) != 0;
        if (kicking && !kickSeen) KickAt = now;
        kickSeen = kicking;
    }

    /// Someone else's game: glide to where the host says (a little ahead, by its speed).
    internal void Follow(float dt, float now)
    {
        if (netAt < 0f) return;
        var target = netPos + netVel * MathF.Min(0.15f, now - netAt);
        float k = MathF.Min(1f, dt * 12f);
        if ((target - Pos).Length() > 6f) Pos = target;
        else Pos = NV3.Lerp(Pos, target, k);
        Vel = netVel;
        Y += (netY - Y) * k;
        float dy = ((netYaw - Yaw + 540f) % 360f) - 180f;
        Yaw += dy * k;
    }

    /// The phone hops as it runs, leans into its run and into a kick, waves its arms when it celebrates.
    internal void Animate(float dt, float now)
    {
        float speed = MathF.Sqrt(Vel.X * Vel.X + Vel.Z * Vel.Z);
        hop += dt * (4f + speed * 1.3f);
        float h = speed > 0.6f ? MathF.Abs(MathF.Sin(hop)) * MathF.Min(0.2f, 0.035f * speed) : 0f;
        float lean = MathF.Min(1f, speed / 9f) * 16f;
        float k = now - KickAt;
        if (k < 0.3f) lean += MathF.Sin(k / 0.3f * MathF.PI) * 38f;
        model.localPosition = Fx.V(0f, h, 0f);
        model.localRotation = Quaternion.Euler(lean, Yaw, 0f);
        gem.localPosition = Fx.V(0f, gemY + 0.08f * MathF.Sin(now * 3f + Index), 0f);
        gem.localRotation = Quaternion.Euler(0f, now * 120f % 360f, 0f);
        if (!npc && now > nextDress) { nextDress = now + 1f; Dress(); } // Muddy (or the NPC itself) turned up after this bot was made
        if (dressed)
        {
            // Muddy has no arms: celebrating is a happy spin while it jumps
            if (Happy) model.localRotation = Quaternion.Euler(lean, Yaw + (now * 360f) % 360f, 0f);
            return;
        }
        int p = ArmsUp ? (((int)(now * 4f + Index)) & 1) == 0 ? 1 : 2 : 0;
        if (p != pose && armsF != null) { armsF.sharedMesh = Bots.Arms[Team, p]; pose = p; }
        if (Happy != happyShown && bodyR != null)
        {
            bodyR.sharedMaterial = Happy ? Bots.Cheer : Bots.Calm;
            if (armsR != null) armsR.sharedMaterial = bodyR.sharedMaterial;
            happyShown = Happy;
        }
    }
}
