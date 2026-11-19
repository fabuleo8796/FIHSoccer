using System;
using System.Collections.Generic;
using UnityEngine;
using NV3 = System.Numerics.Vector3;
using Object = UnityEngine.Object;

namespace FIHSoccer;

/// The ball: a real rigidbody that bounces off the pitch, boards, posts and nets. Players never collide with it
/// physically: each game checks its OWN Flippy against the ball every physics step and hits it (the hit uses the
/// speed of the exact point of Flippy that touches it, so a fast flip smacks it). The player who touched it last
/// "owns" it: their game is the reference and sends its state; the others simulate too and get corrected.
/// A fast ball catches fire.
internal sealed class Ball
{
    internal readonly GameObject Go;
    readonly Rigidbody rb;
    readonly SphereCollider col;
    readonly HashSet<int> ignored = new();
    internal float Radius;
    internal ulong Owner;       // whose game is the reference
    internal int KickSeq;       // goes up with every touch; the highest wins
    float lastKick, lastSend, lastEmit;
    internal float LastHitSpeed, LastHitTime;
    NV3 prevPos;
    internal bool Frozen;       // kickoff and goal pauses

    static Material mat;
    static Particles fire, sparks, smoke;

    public Ball(NV3 at, float radius)
    {
        Radius = radius;
        Go = Fx.Thing("FIHSoccer Ball", null, Fx.Sphere(), mat ??= Fx.Lit(Color.white, BallTexture(), 0.55f), at);
        Object.DontDestroyOnLoad(Go);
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
    }

    internal NV3 Pos => Fx.N(rb.position);
    internal NV3 Vel => Fx.N(rb.linearVelocity);
    internal NV3 Spin => Fx.N(rb.angularVelocity);
    internal float Speed => Vel.Length();

    internal void Destroy()
    {
        if (Go != null) Object.Destroy(Go);
        fire?.Clear(); sparks?.Clear(); smoke?.Clear();
    }

    internal void SetState(NV3 pos, NV3 vel, NV3 spin)
    {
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

    internal void Freeze(bool on)
    {
        Frozen = on;
        rb.isKinematic = on;
        if (!on) rb.WakeUp();
    }

    internal void Resize(float radius)
    {
        Radius = radius;
        Go.transform.localScale = Fx.V(radius, radius, radius);
    }

    /// Players pass through the ball physically (hits are ours): ignore every player collider once.
    internal void IgnorePlayers()
    {
        try
        {
            var list = EHS.PlayerRef.GetConnectedPlayersClientSnapshot();
            if (list != null)
                foreach (var p in list) Ignore(p);
            Ignore(EHS.PlayerRef.LocalPlayer);
        }
        catch { /* players not ready */ }
    }

    void Ignore(EHS.PlayerRef p)
    {
        if (p == null) return;
        var c = p.playerCollider;
        if (c == null || ignored.Contains(c.GetInstanceID())) return;
        Physics.IgnoreCollision(col, c, true);
        foreach (var other in p.GetComponentsInChildren<Collider>(true))
            if (other != null && !other.isTrigger) Physics.IgnoreCollision(col, other, true);
        ignored.Add(c.GetInstanceID());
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
        if (d > Radius + 0.06f) return false;
        NV3 n = d > 1e-4f ? delta / d : NV3.Normalize(bc - Fx.N(prb.worldCenterOfMass) + new NV3(0, 0.01f, 0));
        var vPoint = Fx.N(prb.GetPointVelocity(Fx.V(closest)));
        var vBall = Vel;
        float vn = NV3.Dot(vPoint - vBall, n);
        // keep the ball out of Flippy (dribbling, resting on him)
        float push = Radius + 0.02f - d;
        if (push > 0f) rb.position = Fx.V(bc + n * push);
        if (vn < 0.4f || now - lastKick < 0.07f) return false;

        float power = Plugin.KickPower.Value;
        var newVel = vBall + n * vn * (1f + 0.55f) * power + vPoint * 0.18f;
        newVel += new NV3(0, MathF.Min(6f, vn * 0.22f), 0); // a little lift, so hits fly
        float s = newVel.Length();
        if (s > 48f) newVel *= 48f / s;
        var tangent = (vPoint - vBall) - n * vn;
        var newSpin = Spin + NV3.Cross(n, tangent) * (1.2f / MathF.Max(0.3f, Radius));
        rb.linearVelocity = Fx.V(newVel);
        rb.angularVelocity = Fx.V(newSpin);
        lastKick = now;
        LastHitSpeed = newVel.Length();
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
        if (Plugin.Fire.Value && speed > Plugin.FireSpeed.Value * 1.35f)
        {
            for (int i = 0; i < 26; i++)
            {
                float a = MathF.PI * 2f * i / 26f;
                var dir = new NV3(MathF.Cos(a), 0.15f, MathF.Sin(a));
                fire.Spawn(at, dir * 9f, 0.45f, 0.55f, Fx.C(1f, 0.85f, 0.3f), Fx.C(1f, 0.2f, 0.02f, 0f), Fx.Flame, 0f, 1f);
            }
            sparks.Spawn(at, NV3.Zero, 0.3f, Radius * 4f, Fx.C(1f, 0.7f, 0.2f, 0.9f), Fx.C(1f, 0.3f, 0f, 0f), Fx.Ring, 0f);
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
            int count = 2 + (int)(heat * 6f);
            for (int i = 0; i < count; i++)
            {
                float t = (float)rnd.NextDouble();
                var at = prevPos + (p - prevPos) * t; // fill the gap between frames: a solid trail
                var jitter = new NV3((float)rnd.NextDouble() - 0.5f, (float)rnd.NextDouble() - 0.5f, (float)rnd.NextDouble() - 0.5f) * Radius;
                fire.Spawn(at + jitter, back * (2f + 4f * heat) + new NV3(0, 1.5f, 0), 0.25f + 0.25f * heat, Radius * (1.1f + heat), Fx.C(1f, 0.92f, 0.5f), Fx.C(0.95f, 0.15f, 0.02f, 0f), Fx.Flame, (float)rnd.NextDouble() * 4f - 2f, 1f);
            }
            if (now - lastEmit > 0.03f)
            {
                lastEmit = now;
                sparks.Spawn(p, back * 3f + new NV3((float)rnd.NextDouble() - 0.5f, 1.5f, (float)rnd.NextDouble() - 0.5f) * 2f, 0.6f, 0.1f, Fx.C(1f, 0.8f, 0.3f), Fx.C(1f, 0.3f, 0f, 0f), Fx.Spark, 5f);
                smoke.Spawn(p, back + new NV3(0, 1.2f, 0), 1.1f, Radius * (1.2f + heat), Fx.C(0.2f, 0.18f, 0.18f, 0.45f * heat), Fx.C(0.1f, 0.1f, 0.1f, 0f), Fx.Puff, 1f, 1f);
            }
        }
        prevPos = p;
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

    /// A classic black-and-white ball: black patches round the 12 corners of an icosahedron, white seams between.
    static Texture2D BallTexture()
    {
        var dirs = new List<NV3>();
        float g = (1f + MathF.Sqrt(5f)) / 2f;
        foreach (var (a, b) in new[] { (1f, g), (-1f, g), (1f, -g), (-1f, -g) })
        {
            dirs.Add(NV3.Normalize(new NV3(0, a, b)));
            dirs.Add(NV3.Normalize(new NV3(a, b, 0)));
            dirs.Add(NV3.Normalize(new NV3(b, 0, a)));
        }
        return Fx.Texture(512, 256, (x, y) =>
        {
            float u = (x + 0.5f) / 512f, v = (y + 0.5f) / 256f;
            float lat = MathF.PI * (v - 0.5f), lon = MathF.PI * 2f * u;
            var d = new NV3(MathF.Cos(lat) * MathF.Cos(lon), MathF.Sin(lat), MathF.Cos(lat) * MathF.Sin(lon));
            float best = -1f, second = -1f;
            foreach (var c in dirs)
            {
                float dot = NV3.Dot(d, c);
                if (dot > best) { second = best; best = dot; }
                else if (dot > second) second = dot;
            }
            float ang = MathF.Acos(Math.Clamp(best, -1f, 1f));
            float patch = Mathf.Clamp01((0.37f - ang) * 60f);
            float seam = Mathf.Clamp01(1f - MathF.Abs(best - second) * 90f) * (1f - patch);
            float w = 0.97f - seam * 0.35f;
            float c2 = w * (1f - patch) + 0.06f * patch;
            return Fx.C32(c2, c2, c2 + 0.01f);
        });
    }
}
