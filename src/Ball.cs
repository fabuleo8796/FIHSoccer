using System;
using System.Collections.Generic;
using UnityEngine;
using NV3 = System.Numerics.Vector3;
using Object = UnityEngine.Object;

namespace FIHSoccer;

/// The ball: a real rigidbody that bounces off the pitch, boards, posts and nets. It's solid for your own Flippy (you
/// can stand on it and pin it to a board, never walk into it); hits are ours: each game checks its OWN Flippy against
/// the ball every physics step and hits it just before they touch (the hit uses the speed of the exact point of Flippy
/// that touches it, so a fast flip smacks it). The player who touched it last "owns" it: their game is the reference
/// and sends its state; the others simulate too and get corrected. Other players' Flippys pass through it on your
/// screen (their own game hits it). A fast ball catches fire. Special shots, by how hard it was hit: a blue shot (blue
/// flames), a fire shot (harder, flatter), and a purple shot (a fire shot hit while Flippy is in the air: super fast).
internal sealed class Ball
{
    internal readonly GameObject Go;
    readonly Rigidbody rb;
    readonly SphereCollider col;
    readonly HashSet<int> ignored = new();
    internal float Radius;
    internal ulong Owner;       // whose game is the reference
    internal int KickSeq;       // goes up with every touch; the highest wins
    float lastKick, lastEmit;
    internal float LastHitSpeed, LastHitTime;
    internal float UnderTouchAt = -99f; // Flippy's underside touched the ball (a flip reset if he's in the air)
    NV3 prevPos;
    internal bool Frozen;       // kickoff and goal pauses

    static Particles fire, sparks, smoke;
    readonly Trail trail;
    float prevVy;
    internal float GroundY = float.NaN; // the pitch's height (grass bits and dust when the ball slams down)
    internal NV3 ArenaCenter;           // for the post and crossbar sounds
    NV3 lastVel;
    float quietUntil;
    internal int Shot;          // the last special shot: 0 none, 1 blue, 2 fire, 3 purple (a fire shot hit in the air)
    internal float ShotUntil;   // it flies special until then (blue a bit, fire and purple harder and flatter)
    FireShell shell;

    public Ball(NV3 at, float radius)
    {
        Radius = radius;
        Go = new GameObject("FIHSoccer Ball");
        Object.DontDestroyOnLoad(Go);
        Go.transform.position = Fx.V(at);
        try { Models.Spawn("ball", Go.transform); } // modeled in Blender: radius 1, scaled to the ball's size
        catch (Exception e) { Plugin.Logger.LogError("ball model: " + e); }
        Go.transform.localScale = Fx.V(radius, radius, radius);
        Go.layer = Layer;
        col = Go.AddComponent<SphereCollider>();
        col.radius = 1f;
        var pm = new PhysicsMaterial("FIHSoccer ball")
        {
            bounciness = 0.62f, dynamicFriction = 0.35f, staticFriction = 0.4f,
            bounceCombine = PhysicsMaterialCombine.Maximum, frictionCombine = PhysicsMaterialCombine.Average,
        };
        col.sharedMaterial = pm;
        rb = Go.AddComponent<Rigidbody>();
        rb.mass = 1f;
        rb.linearDamping = 0.12f;
        rb.angularDamping = 0.45f;
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        rb.maxAngularVelocity = 60f;
        prevPos = at;
        if (fire == null)
        {
            var glow = Fx.Glow(Fx.Atlas, true);
            fire = new Particles("Fire", 420, glow);
            sparks = new Particles("Sparks", 200, glow);
            smoke = new Particles("Smoke", 120, Fx.Glow(Fx.Atlas, false));
        }
        trail = new Trail();
        try { shell = new FireShell(); }
        catch (Exception e) { Plugin.Logger.LogWarning("fire shell: " + e.Message); shell = null; }
    }

    internal const int Blue = 1, FireShot = 2, Purple = 3;
    internal static float Now() => Time.unscaledTime;

    /// Which special shot a hit of this speed is (0 none).
    internal static int KindFor(float speed, bool airborne)
    {
        if (!Plugin.Fire.Value) return 0;
        if (speed > Plugin.FireSpeed.Value * 1.35f) return airborne ? Purple : FireShot;
        return speed > Plugin.FireSpeed.Value * 1.12f ? Blue : 0;
    }

    /// The flame colours of a kind: hot (where a flame starts) and cool (where it fades).
    internal static (Color hot, Color cool) Colors(int kind) => kind switch
    {
        Blue => (Fx.C(0.75f, 0.92f, 1f), Fx.C(0.1f, 0.35f, 1f, 0f)),
        Purple => (Fx.C(1f, 0.75f, 1f), Fx.C(0.55f, 0.1f, 1f, 0f)),
        _ => (Fx.C(1f, 0.92f, 0.5f), Fx.C(0.95f, 0.15f, 0.02f, 0f)),
    };

    /// The kind a kick message carries in its hit speed (speed + 1000 x kind).
    internal static float Pack(float speed, int kind) => speed + 1000f * kind;
    internal static (float speed, int kind) Unpack(float hit) { int k = Math.Clamp((int)(hit / 1000f), 0, 3); return (hit - 1000f * k, k); }

    static bool layersLogged;

    /// The default layer. 0.4.0 picked a layer that touches Flippy's, and got the game's "GroundSticky" (Flippy stuck
    /// to the ball). The game's special layers each do something to Flippy, so the ball stays where Flippy's body
    /// passes through it, and TryKick keeps them apart itself (soft, never sticky). The layer table goes to the log once.
    internal static int Layer
    {
        get
        {
            if (!layersLogged)
            {
                layersLogged = true;
                try
                {
                    var sb = new System.Text.StringBuilder("physics layers (name, touches Flippy 6, touches ground 3):");
                    for (int l = 0; l < 32; l++)
                    {
                        string name = LayerMask.LayerToName(l);
                        if (string.IsNullOrEmpty(name)) continue;
                        sb.Append($" {l} {name} {(!Physics.GetIgnoreLayerCollision(l, 6) ? "y" : "n")}{(!Physics.GetIgnoreLayerCollision(l, 3) ? "y" : "n")};");
                    }
                    Plugin.Logger.LogInfo(sb.ToString());
                }
                catch { }
            }
            return 0;
        }
    }

    internal NV3 Pos => Fx.N(rb.position);
    internal NV3 Vel => Fx.N(rb.linearVelocity);
    internal NV3 Spin => Fx.N(rb.angularVelocity);
    internal float Speed => Vel.Length();

    internal void Destroy()
    {
        if (Go != null) Object.Destroy(Go);
        trail?.Destroy();
        shell?.Destroy();
        fire?.Clear(); sparks?.Clear(); smoke?.Clear();
    }

    void Bump(NV3 p, float dv)
    {
        var q = p - ArenaCenter;
        float reach = Radius + 0.4f;
        bool post = false;
        foreach (float sx in new[] { -1f, 1f })
        {
            float px = sx * Arena.L / 2f;
            foreach (float sz in new[] { -Arena.GoalW / 2f, Arena.GoalW / 2f })
            {
                float dx = q.X - px, dz = q.Z - sz;
                if (q.Y < Arena.GoalH + Radius && dx * dx + dz * dz < reach * reach) post = true;
            }
            float cx = q.X - px, cy = q.Y - Arena.GoalH;
            if (MathF.Abs(q.Z) < Arena.GoalW / 2f + 0.2f && cx * cx + cy * cy < reach * reach) post = true;
        }
        Sfx.At(post ? "post" : "bounce", p, Math.Clamp(dv / 18f, 0.15f, 1f), Sfx.Vary());
    }

    internal void SetState(NV3 pos, NV3 vel, NV3 spin)
    {
        lastVel = vel;
        quietUntil = Time.unscaledTime + 0.2f;
        rb.position = Fx.V(pos);
        Go.transform.position = Fx.V(pos);
        rb.linearVelocity = Fx.V(vel);
        rb.angularVelocity = Fx.V(spin);
        prevPos = pos;
    }

    /// Someone else's game sent where the ball is: snap if far off, otherwise ease toward it (keeps it smooth).
    internal void Correct(NV3 pos, NV3 vel, NV3 spin, float age)
    {
        var predicted = pos + vel * age;
        var err = predicted - Pos;
        if (err.Length() > 2.5f) SetState(predicted, vel, spin);
        else
        {
            rb.position = Fx.V(Pos + err * 0.35f);
            rb.linearVelocity = Fx.V(vel);
            rb.angularVelocity = Fx.V(spin);
        }
    }

    /// Every physics step: a special shot carries (little air drag, gravity partly cancelled) until it slows down.
    internal void Fly(float now)
    {
        bool flying = !Frozen && now < ShotUntil && Speed > Plugin.FireSpeed.Value * 0.8f;
        rb.linearDamping = flying ? 0.02f : 0.12f;
        if (!flying) return;
        var v = rb.linearVelocity;
        v.y += 9.81f * (Shot == Purple ? 0.55f : Shot == FireShot ? 0.42f : 0.2f) * Time.fixedDeltaTime;
        rb.linearVelocity = v;
    }

    /// Every physics step, before the physics: a ball about to hit a board, a wall or the ceiling bounces off it (its
    /// speed across turned round, 75% kept). Done here, so it bounces whatever the game's physics settings are. The goal
    /// mouths are open (the nets catch it there).
    internal void Walls(NV3 center)
    {
        if (Frozen) return;
        var p = Pos - center;
        var v = Vel;
        float r = Radius, dt = Time.fixedDeltaTime;
        const float keep = 0.75f;
        bool hit = false;
        bool goalArea = MathF.Abs(p.Z) < Arena.GoalW / 2f + 0.3f && p.Y < Arena.GoalH + 0.3f;
        float zFace = (p.Y < Arena.Board ? Arena.W / 2f : Arena.W / 2f + 0.25f) - r;
        if (MathF.Abs(p.Z + v.Z * dt) > zFace && MathF.Sign(v.Z) == MathF.Sign(p.Z) && MathF.Abs(v.Z) > 0.4f)
        {
            v.Z = -v.Z * keep;
            hit = true;
        }
        float xFace = (p.Y < Arena.Board ? Arena.L / 2f : Arena.L / 2f + 0.25f) - r;
        if (!goalArea && MathF.Abs(p.X) < Arena.L / 2f + 0.2f && MathF.Abs(p.X + v.X * dt) > xFace && MathF.Sign(v.X) == MathF.Sign(p.X) && MathF.Abs(v.X) > 0.4f)
        {
            v.X = -v.X * keep;
            hit = true;
        }
        if (p.Y + v.Y * dt > Arena.WallH - 0.5f - r && v.Y > 0.4f)
        {
            v.Y = -v.Y * keep;
            hit = true;
        }
        if (hit) rb.linearVelocity = Fx.V(v);
    }

    /// Back inside the pitch from somewhere it can't be (squeezed through a board or the grass): the outward part of
    /// its speed turned round.
    internal void Unstick(NV3 at, NV3 outward)
    {
        var v = Vel;
        float o = NV3.Dot(v, outward);
        if (o > 0f) v -= outward * (o * 1.5f);
        SetState(at, v * 0.6f, Spin * 0.5f);
    }

    internal void SetVel(NV3 v) => rb.linearVelocity = Fx.V(v);

    internal void Freeze(bool on)
    {
        Frozen = on;
        rb.isKinematic = on;
        if (!on) rb.WakeUp();
    }

    /// A net caught it: keep only part of the speed into the net (n) and along it.
    internal void Soften(NV3 n, float keepInto, float keepAlong)
    {
        if (Frozen) return;
        var v = Vel;
        float into = NV3.Dot(v, n);
        if (into <= 0f) return;
        var along = v - n * into;
        quietUntil = Time.unscaledTime + 0.2f;
        rb.linearVelocity = Fx.V(n * (into * keepInto) + along * keepAlong);
        rb.angularVelocity = Fx.V(Spin * 0.5f);
    }

    /// A kick from the home screen's demo gems: the new velocity, sparks (and the shockwave, fire) where it was hit.
    internal void Launch(NV3 velocity, NV3 contact, int kind = -1)
    {
        if (Frozen) return;
        rb.linearVelocity = Fx.V(velocity);
        rb.angularVelocity = Fx.V(new NV3(velocity.Z, 0f, -velocity.X) * (0.6f / MathF.Max(0.3f, Radius)));
        LastHitSpeed = velocity.Length();
        HitFx(contact, LastHitSpeed, kind < 0 ? KindFor(LastHitSpeed, false) : kind);
    }

    internal void Resize(float radius)
    {
        Radius = radius;
        Go.transform.localScale = Fx.V(radius, radius, radius);
    }

    /// Your own Flippy's body collides with the ball (it's solid: no walking into it, nothing pushes it through the
    /// grass); everyone else's pass through it here (their own game hits it), and so do Flippy's other colliders.
    internal void IgnorePlayers()
    {
        try
        {
            var local = EHS.PlayerRef.LocalPlayer;
            var list = EHS.PlayerRef.GetConnectedPlayersClientSnapshot();
            if (list != null)
                foreach (var p in list) Ignore(p, local);
            Ignore(local, local);
        }
        catch { /* players not ready */ }
    }

    void Ignore(EHS.PlayerRef p, EHS.PlayerRef local)
    {
        if (p == null) return;
        var c = p.playerCollider;
        if (c == null) return;
        int id = c.GetInstanceID();
        if (ignored.Contains(id)) return;
        bool mine = local != null && p.Pointer == local.Pointer;
        foreach (var other in p.GetComponentsInChildren<Collider>(true))
            if (other != null && !other.isTrigger && other.GetInstanceID() != id) Physics.IgnoreCollision(col, other, true);
        Physics.IgnoreCollision(col, c, !mine);
        ignored.Add(id);
        if (mine)
        {
            bool solid = !c.isTrigger && !Physics.GetIgnoreLayerCollision(c.gameObject.layer, Go.layer);
            Plugin.Logger.LogInfo($"ball and Flippy: {(solid ? "physics contact" : "kept apart by the mod (soft)")} (layers {c.gameObject.layer}/{Go.layer})");
        }
    }

    /// Our Flippy against the ball, every physics step. Returns true when we hit it (we now own it).
    internal bool TryKick(EHS.PlayerRef me, float now)
    {
        if (me == null) return false;
        var pc = me.playerCollider;
        var prb = me.rb;
        if (pc == null || prb == null) return false;
        var bc = Pos;
        var closest = Fx.N(pc.ClosestPoint(Fx.V(bc)));
        var delta = bc - closest;
        float d = delta.Length();
        if (d > Radius + 3f) return false;
        NV3 n = d > 1e-4f ? delta / d : NV3.Normalize(bc - Fx.N(prb.worldCenterOfMass) + new NV3(0, 0.01f, 0));
        var vPoint = Fx.N(prb.GetPointVelocity(Fx.V(closest)));
        var vBall = Vel;
        float vn = NV3.Dot(vPoint - vBall, n);
        // hit it the step before they touch: a fast hit must not reach the ball's collider first (that would only bump
        // it, with Flippy bouncing back). Slow touches (dribbling, standing on it, pinning it to a board) are left to
        // the physics: the ball is solid for Flippy, and nothing moves it by hand into the grass or a board any more.
        float reach = Radius + 0.06f + MathF.Max(0f, vn) * Time.fixedDeltaTime * 1.5f;
        // the ball under him (landing on it, or a stomp that hits it first): a flip reset if he's in the air
        if (d < MathF.Max(Radius + 0.12f, reach) && n.Y < -0.45f) UnderTouchAt = now;
        // soft but solid: Flippy can't sink into the ball. Most of his slow speed into it is taken off (a fast one is a
        // hit, below), and a little push keeps them apart; on a hanging ball (training) he can land and stand
        if (d < Radius + 0.05f)
        {
            var vF = Fx.N(prb.linearVelocity);
            float into = NV3.Dot(vF - vBall, n);
            if (into > 0f && (Frozen || into < 3f)) vF -= n * into * (Frozen ? 0.9f : 0.7f);
            float sink = Radius + 0.02f - d;
            if (sink > 0f) vF -= n * MathF.Min(sink / Time.fixedDeltaTime * 0.25f, 2.5f);
            prb.linearVelocity = Fx.V(vF);
        }
        if (Frozen || d > reach) return false;
        // overlapping anyway (the physics didn't keep them apart): move it out with speed, never by moving it, so the
        // physics still stops it at the grass and the boards
        float pen = Radius - 0.01f - d;
        if (pen > 0f)
        {
            float out_ = NV3.Dot(vBall, n), want = MathF.Min(pen / Time.fixedDeltaTime * 0.5f, 6f);
            if (out_ < want) { vBall += n * (want - out_); rb.linearVelocity = Fx.V(vBall); vn = NV3.Dot(vPoint - vBall, n); }
        }
        if (vn < 0.4f || now - lastKick < 0.07f) return false;

        float power = Plugin.KickPower.Value;
        var newVel = vBall + n * vn * (1f + 0.55f) * power + vPoint * 0.18f;
        newVel += new NV3(0, MathF.Min(6f, vn * 0.22f), 0); // a little lift, so hits fly
        float s = newVel.Length(), cap = 48f;
        bool airborne = false;
        try { airborne = me.groundContact != null && !me.groundContact.IsTouching(); } catch { }
        int kind = KindFor(s, airborne);
        if (kind >= FireShot)
        {
            // a fire shot flies harder, a purple shot (hit in the air) much harder, and they may go faster
            float boost = Math.Clamp(kind == Purple ? Plugin.PurplePower.Value : Plugin.FirePower.Value, 1f, 3f);
            newVel *= boost;
            cap *= boost;
            s = newVel.Length();
        }
        if (s > cap) newVel *= cap / s;
        var tangent = (vPoint - vBall) - n * vn;
        var newSpin = Spin + NV3.Cross(n, tangent) * (1.2f / MathF.Max(0.3f, Radius));
        rb.linearVelocity = Fx.V(newVel);
        rb.angularVelocity = Fx.V(newSpin);
        lastKick = now;
        LastHitSpeed = newVel.Length();
        if (Plugin.DebugCommands.Value) Plugin.Logger.LogInfo($"[test] Flippy kicked the ball: contact speed {vn:0.0}, ball now {LastHitSpeed:0.0} m/s");
        LastHitTime = now;
        Owner = Net.Me != 0 ? Net.Me : 1;
        KickSeq++;
        HitFx(bc - n * Radius, LastHitSpeed, kind);
        return true;
    }

    /// Sparks where it was hit; a special shot gets a small burst of its flames.
    internal void HitFx(NV3 at, float speed, int kind = 0)
    {
        if (fire == null) return;
        var rnd = new System.Random();
        var (hot, cool) = Colors(kind);
        int n = (int)Math.Clamp(speed * 0.6f, 4f, 26f);
        for (int i = 0; i < n; i++)
        {
            var dir = NV3.Normalize(new NV3((float)rnd.NextDouble() - 0.5f, (float)rnd.NextDouble() - 0.3f, (float)rnd.NextDouble() - 0.5f));
            sparks.Spawn(at, dir * (3f + speed * 0.25f) * (0.5f + (float)rnd.NextDouble()), 0.35f + 0.25f * (float)rnd.NextDouble(),
                0.12f + 0.1f * (float)rnd.NextDouble(), kind > 0 ? hot : Fx.C(1f, 1f, 0.85f), kind > 0 ? cool : Fx.C(1f, 0.5f, 0.1f, 0f), Fx.Spark, 6f);
        }
        LastHitTime = Time.unscaledTime;
        Sfx.At(kind >= FireShot ? "kickhard" : "kick", at, Math.Clamp(0.35f + speed / 30f, 0.35f, 1f), Sfx.Vary());
        if (speed > 12f) Effects.Shockwave(at, Vel, speed, kind);
        if (kind <= 0) return;
        Shot = kind;
        ShotUntil = Time.unscaledTime + (kind == Blue ? 1.6f : 2.6f);
        Sfx.At("flame", at, kind == Blue ? 0.5f : 0.75f, kind == Blue ? 1.25f : kind == Purple ? 1.45f : 1f);
        if (kind == Purple) Sfx.At("whoosh", at, 0.8f, 0.7f);
        if (kind >= FireShot)
        {
            Match.FireShotAt = Time.unscaledTime;
            Match.FireShotKind = kind;
        }
        // a small burst: a ring of flames along the ground and one shock ring, in the shot's colours
        int ring = kind == Blue ? 10 : 16;
        for (int i = 0; i < ring; i++)
        {
            float a = MathF.PI * 2f * i / ring;
            fire.Spawn(at, new NV3(MathF.Cos(a), 0.15f, MathF.Sin(a)) * 9f, 0.4f, 0.55f, hot, cool, Fx.Flame, 0f, 1f);
        }
        sparks.Spawn(at, NV3.Zero, 0.3f, Radius * (kind == Purple ? 6f : 4.5f), Fx.C(hot.r, hot.g, hot.b, 0.85f), cool, Fx.Ring, 0f);
        Crowd.Ooh();
    }

    /// Fire on a fast ball (orange; a special shot in its own colours), a trail and a few embers behind it.
    internal void Tick(float dt, float now, Camera cam)
    {
        var p = Pos;
        float speed = Speed;
        int kind = now < ShotUntil && !Frozen ? Shot : 0;
        bool burning = Plugin.Fire.Value && !Frozen && (speed > Plugin.FireSpeed.Value || (kind > 0 && speed > 6f));
        if (burning)
        {
            float heat = Mathf.Clamp01((speed - Plugin.FireSpeed.Value) / 18f);
            if (kind > 0) heat = MathF.Max(heat, kind == Blue ? 0.35f : 0.5f);
            var (hot, cool) = Colors(kind);
            var back = speed > 0.01f ? -Vel / speed : NV3.Zero;
            var rnd = new System.Random((int)(now * 1000));
            int count = 1 + (int)(heat * 3f);
            for (int i = 0; i < count; i++)
            {
                float t = (float)rnd.NextDouble();
                var at = prevPos + (p - prevPos) * t; // fill the gap between frames: a solid trail
                var jitter = new NV3((float)rnd.NextDouble() - 0.5f, (float)rnd.NextDouble() - 0.5f, (float)rnd.NextDouble() - 0.5f) * Radius;
                fire.Spawn(at + jitter * 0.6f, back * (2f + 3f * heat) + new NV3(0, 1.2f, 0), 0.18f + 0.17f * heat, Radius * (0.7f + 0.45f * heat), hot, cool, Fx.Flame, (float)rnd.NextDouble() * 4f - 2f, 1f);
            }
            if (now - lastEmit > 0.05f)
            {
                lastEmit = now;
                sparks.Spawn(p, back * 3f + new NV3((float)rnd.NextDouble() - 0.5f, 1.5f, (float)rnd.NextDouble() - 0.5f) * 2f, 0.5f, 0.1f, hot, cool, Fx.Spark, 5f);
                if (kind != Purple && kind != Blue)
                    smoke.Spawn(p, back + new NV3(0, 1.2f, 0), 1.0f, Radius * (1.1f + heat), Fx.C(0.2f, 0.18f, 0.18f, 0.35f * heat), Fx.C(0.1f, 0.1f, 0.1f, 0f), Fx.Puff, 1f, 1f);
            }
        }
        prevPos = p;
        float shellHeat = kind == 0 ? 0f : kind == Blue ? 0.55f : kind == FireShot ? 0.75f : 1f;
        shell?.Update(p, Vel, Radius, shellHeat, now, kind);
        trail.Update(p, Radius, Frozen ? 0f : speed, burning, now, cam, kind);
        // slamming into the grass: grass bits, dust, a ring
        float vy = Vel.Y;
        if (!float.IsNaN(GroundY) && !Frozen && prevVy < -4.5f && vy > -1f && p.Y - GroundY < Radius + 0.4f)
            Effects.Impact(new NV3(p.X, GroundY, p.Z), -prevVy, Radius);
        prevVy = Frozen ? 0f : vy;
        // bumps: a sudden change of velocity that wasn't a kick: the boards, the grass, a post (a ping)
        var vel = Vel;
        float dv = (vel - lastVel).Length();
        if (!Frozen && !float.IsNaN(GroundY) && dv > 4f && now - LastHitTime > 0.15f && Time.unscaledTime > quietUntil) Bump(p, dv);
        lastVel = Frozen ? NV3.Zero : vel;
        fire.Step(dt, new NV3(0, 2.5f, 0), 1.5f, cam);
        sparks.Step(dt, new NV3(0, -6f, 0), 0.8f, cam);
        smoke.Step(dt, new NV3(0, 0.8f, 0), 0.6f, cam);
    }

    /// Bursts for goals (team coloured) and kickoffs.
    internal static void Burst(NV3 at, Color color, int count, float speed)
    {
        if (sparks == null) return;
        var rnd = new System.Random();
        for (int i = 0; i < count; i++)
        {
            var dir = NV3.Normalize(new NV3((float)rnd.NextDouble() - 0.5f, (float)rnd.NextDouble(), (float)rnd.NextDouble() - 0.5f));
            var c = Color.Lerp(color, Color.white, (float)rnd.NextDouble() * 0.4f);
            sparks.Spawn(at, dir * speed * (0.4f + (float)rnd.NextDouble()), 1.2f + (float)rnd.NextDouble(), 0.25f, c, Fx.C(c.r, c.g, c.b, 0f), i % 3 == 0 ? Fx.Spark : Fx.Dot, 3f);
        }
    }
}
