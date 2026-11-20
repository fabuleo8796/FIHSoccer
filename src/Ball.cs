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
/// screen (their own game hits it). A fast ball catches fire; a fire shot flies harder and drops slower.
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
    NV3 prevPos;
    internal bool Frozen;       // kickoff and goal pauses

    static Particles fire, sparks, smoke;
    readonly Trail trail;
    float prevVy;
    internal float GroundY = float.NaN; // the pitch's height (grass bits and dust when the ball slams down)
    internal NV3 ArenaCenter;           // for the post and crossbar sounds
    NV3 lastVel;
    float quietUntil;
    internal float FireUntil;   // a fire shot is flying (harder, flatter)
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

    /// Every physics step: a fire shot carries (little air drag, gravity partly cancelled) until it slows down.
    internal void Fly(float now)
    {
        bool flying = !Frozen && now < FireUntil && Speed > Plugin.FireSpeed.Value;
        rb.linearDamping = flying ? 0.02f : 0.12f;
        if (!flying) return;
        var v = rb.linearVelocity;
        v.y += 9.81f * 0.42f * Time.fixedDeltaTime;
        rb.linearVelocity = v;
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
    internal void Launch(NV3 velocity, NV3 contact)
    {
        if (Frozen) return;
        rb.linearVelocity = Fx.V(velocity);
        rb.angularVelocity = Fx.V(new NV3(velocity.Z, 0f, -velocity.X) * (0.6f / MathF.Max(0.3f, Radius)));
        LastHitSpeed = velocity.Length();
        HitFx(contact, LastHitSpeed);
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
            Plugin.Logger.LogInfo($"ball solid for your Flippy: {(solid ? "yes" : "no (the game's layers don't collide; kept out with speed instead)")} (layers {c.gameObject.layer}/{Go.layer})");
        }
    }

    /// Our Flippy against the ball, every physics step. Returns true when we hit it (we now own it).
    internal bool TryKick(EHS.PlayerRef me, float now)
    {
        if (Frozen || me == null) return false;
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
        if (d > reach) return false;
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
        if (Plugin.Fire.Value && s > Plugin.FireSpeed.Value * 1.35f)
        {
            // a fire shot: harder, and allowed to go faster
            float boost = Math.Clamp(Plugin.FirePower.Value, 1f, 2.5f);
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
        HitFx(bc - n * Radius, LastHitSpeed);
        return true;
    }

    /// Sparks where it was hit; a hard hit gets a ring of fire.
    internal void HitFx(NV3 at, float speed)
    {
        if (fire == null) return;
        int n = (int)Math.Clamp(speed * 0.8f, 4f, 40f);
        var rnd = new System.Random();
        for (int i = 0; i < n; i++)
        {
            var dir = NV3.Normalize(new NV3((float)rnd.NextDouble() - 0.5f, (float)rnd.NextDouble() - 0.3f, (float)rnd.NextDouble() - 0.5f));
            sparks.Spawn(at, dir * (3f + speed * 0.25f) * (0.5f + (float)rnd.NextDouble()), 0.35f + 0.25f * (float)rnd.NextDouble(),
                0.12f + 0.1f * (float)rnd.NextDouble(), Fx.C(1f, 1f, 0.85f), Fx.C(1f, 0.5f, 0.1f, 0f), Fx.Spark, 6f);
        }
        bool fireShot = Plugin.Fire.Value && speed > Plugin.FireSpeed.Value * 1.35f;
        LastHitTime = Time.unscaledTime;
        Sfx.At(fireShot ? "kickhard" : "kick", at, Math.Clamp(0.35f + speed / 30f, 0.35f, 1f), Sfx.Vary());
        if (fireShot) Sfx.At("flame", at, 0.8f);
        if (speed > 12f) Effects.Shockwave(at, Vel, speed, fireShot);
        if (fireShot)
        {
            Match.FireShotAt = Time.unscaledTime;
            FireUntil = Time.unscaledTime + 2.6f;
            // a burst of fire: a ring along the ground, a ball of flame, a double shock ring
            for (int i = 0; i < 40; i++)
            {
                float a = MathF.PI * 2f * i / 40f;
                var dir = new NV3(MathF.Cos(a), 0.15f, MathF.Sin(a));
                fire.Spawn(at, dir * 13f, 0.55f, 0.85f, Fx.C(1f, 0.85f, 0.3f), Fx.C(1f, 0.2f, 0.02f, 0f), Fx.Flame, 0f, 1f);
            }
            for (int i = 0; i < 24; i++)
            {
                var dir = NV3.Normalize(new NV3((float)rnd.NextDouble() - 0.5f, (float)rnd.NextDouble() * 0.8f, (float)rnd.NextDouble() - 0.5f));
                fire.Spawn(at, dir * (4f + 5f * (float)rnd.NextDouble()), 0.5f + 0.3f * (float)rnd.NextDouble(), Radius * 2.2f, Fx.C(1f, 0.95f, 0.6f), Fx.C(1f, 0.25f, 0.03f, 0f), Fx.Flame, (float)rnd.NextDouble() * 4f - 2f, 1f);
            }
            sparks.Spawn(at, NV3.Zero, 0.35f, Radius * 6.5f, Fx.C(1f, 0.7f, 0.2f, 0.95f), Fx.C(1f, 0.3f, 0f, 0f), Fx.Ring, 0f);
            sparks.Spawn(at, NV3.Zero, 0.6f, Radius * 11f, Fx.C(1f, 0.85f, 0.4f, 0.6f), Fx.C(1f, 0.2f, 0f, 0f), Fx.Ring, 0f);
            Crowd.Ooh();
        }
    }

    /// Fire on a fast ball (more and bigger the faster), a trail of embers and smoke behind it.
    internal void Tick(float dt, float now, Camera cam)
    {
        var p = Pos;
        float speed = Speed;
        if (Plugin.Fire.Value && speed > Plugin.FireSpeed.Value && !Frozen)
        {
            float heat = Mathf.Clamp01((speed - Plugin.FireSpeed.Value) / 18f);
            var back = speed > 0.01f ? -Vel / speed : NV3.Zero;
            var rnd = new System.Random((int)(now * 1000));
            if (now < FireUntil) heat = MathF.Max(heat, 0.6f); // a fire shot burns big all the way
            int count = 3 + (int)(heat * 9f);
            for (int i = 0; i < count; i++)
            {
                float t = (float)rnd.NextDouble();
                var at = prevPos + (p - prevPos) * t; // fill the gap between frames: a solid trail
                var jitter = new NV3((float)rnd.NextDouble() - 0.5f, (float)rnd.NextDouble() - 0.5f, (float)rnd.NextDouble() - 0.5f) * Radius;
                fire.Spawn(at + jitter, back * (2f + 4f * heat) + new NV3(0, 1.5f, 0), 0.3f + 0.35f * heat, Radius * (1.3f + 1.6f * heat), Fx.C(1f, 0.92f, 0.5f), Fx.C(0.95f, 0.15f, 0.02f, 0f), Fx.Flame, (float)rnd.NextDouble() * 4f - 2f, 1f);
            }
            if (now - lastEmit > 0.03f)
            {
                lastEmit = now;
                sparks.Spawn(p, back * 3f + new NV3((float)rnd.NextDouble() - 0.5f, 1.5f, (float)rnd.NextDouble() - 0.5f) * 2f, 0.6f, 0.1f, Fx.C(1f, 0.8f, 0.3f), Fx.C(1f, 0.3f, 0f, 0f), Fx.Spark, 5f);
                smoke.Spawn(p, back + new NV3(0, 1.2f, 0), 1.1f, Radius * (1.2f + heat), Fx.C(0.2f, 0.18f, 0.18f, 0.45f * heat), Fx.C(0.1f, 0.1f, 0.1f, 0f), Fx.Puff, 1f, 1f);
            }
        }
        prevPos = p;
        bool burning = Plugin.Fire.Value && speed > Plugin.FireSpeed.Value && !Frozen;
        float shellHeat = !burning ? 0f : MathF.Max(Mathf.Clamp01((speed - Plugin.FireSpeed.Value) / 18f), now < FireUntil ? 0.75f : 0f);
        shell?.Update(p, Vel, Radius, shellHeat, now);
        trail.Update(p, Radius, Frozen ? 0f : speed, burning, now, cam);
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
