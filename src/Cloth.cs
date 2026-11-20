using System;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using NV3 = System.Numerics.Vector3;

namespace FIHSoccer;

/// A goal's net as real cloth (Graphics / ClothNets): four panels (back, roof, two sides), each a grid of points tied
/// to the frame along its edges, with Verlet physics in between (inertia, a little gravity, links that keep their
/// length, a soft pull back to the tied shape). The ball pushes the points out of its way, and the net slows the ball
/// down as it bulges (the hard colliders sit a little behind, see Arena). The modeled strand net (thousands of
/// vertices) follows the points, each vertex blended from the four around it. It sleeps when nothing moves, never
/// throws (any error or NaN puts it back to rest), and costs a few hundred points per goal.
internal sealed class ClothNet
{
    const float X0 = Arena.L / 2f, X1 = Arena.L / 2f + Arena.GoalD, HZ = Arena.GoalW / 2f, H = Arena.GoalH;
    internal const float Give = 0.55f; // how far the net can bulge before the hard collider behind it

    sealed class Panel
    {
        public int Nu, Nv;
        public NV3 Origin, U, V, N; // N: outwards
        public NV3[] P, Prev, Rest;
        public bool[] Pin;
    }

    readonly Mesh mesh;
    readonly float[] rest;
    readonly Il2CppStructArray<Vector3> moved;
    readonly Panel[] panels;
    readonly int[] vPanel, vCell;
    readonly float[] vFu, vFv;
    bool awake, broken;
    float quietSince;

    public ClothNet(Part part, Mesh mesh)
    {
        this.mesh = mesh;
        rest = part.Positions;
        int n = part.VertexCount;
        moved = new Il2CppStructArray<Vector3>(n);
        panels = new[]
        {
            Make(new NV3(X1, 0f, -HZ), new NV3(0f, 0f, 2f * HZ), new NV3(0f, H, 0f), 17, 9, NV3.UnitX),  // back
            Make(new NV3(X0, H, -HZ), new NV3(Arena.GoalD, 0f, 0f), new NV3(0f, 0f, 2f * HZ), 7, 17, NV3.UnitY), // roof
            Make(new NV3(X0, 0f, -HZ), new NV3(Arena.GoalD, 0f, 0f), new NV3(0f, H, 0f), 7, 9, -NV3.UnitZ), // side -z
            Make(new NV3(X0, 0f, HZ), new NV3(Arena.GoalD, 0f, 0f), new NV3(0f, H, 0f), 7, 9, NV3.UnitZ),   // side +z
        };
        // every vertex of the strand net follows the panel it lies on
        vPanel = new int[n]; vCell = new int[n]; vFu = new float[n]; vFv = new float[n];
        for (int i = 0; i < n; i++)
        {
            var p = new NV3(rest[i * 3], rest[i * 3 + 1], rest[i * 3 + 2]);
            float[] d = { MathF.Abs(p.X - X1), MathF.Abs(p.Y - H), MathF.Abs(p.Z + HZ), MathF.Abs(p.Z - HZ) };
            int k = 0;
            for (int j = 1; j < 4; j++) if (d[j] < d[k]) k = j;
            var pl = panels[k];
            float u = Math.Clamp(NV3.Dot(p - pl.Origin, pl.U) / pl.U.LengthSquared(), 0f, 1f) * (pl.Nu - 1);
            float v = Math.Clamp(NV3.Dot(p - pl.Origin, pl.V) / pl.V.LengthSquared(), 0f, 1f) * (pl.Nv - 1);
            int iu = Math.Min((int)u, pl.Nu - 2), iv = Math.Min((int)v, pl.Nv - 2);
            vPanel[i] = k; vCell[i] = iv * pl.Nu + iu; vFu[i] = u - iu; vFv[i] = v - iv;
        }
    }

    static Panel Make(NV3 origin, NV3 u, NV3 v, int nu, int nv, NV3 normal)
    {
        var pl = new Panel { Nu = nu, Nv = nv, Origin = origin, U = u, V = v, N = normal };
        int c = nu * nv;
        pl.P = new NV3[c]; pl.Prev = new NV3[c]; pl.Rest = new NV3[c]; pl.Pin = new bool[c];
        for (int j = 0; j < nv; j++)
            for (int i = 0; i < nu; i++)
            {
                int k = j * nu + i;
                var p = origin + u * (i / (float)(nu - 1)) + v * (j / (float)(nv - 1));
                pl.P[k] = pl.Prev[k] = pl.Rest[k] = p;
                pl.Pin[k] = i == 0 || j == 0 || i == nu - 1 || j == nv - 1; // tied to the frame (and the ground)
            }
        return pl;
    }

    /// One physics step, in the goal's own frame (the +X goal). vel: the ball's speed, slowed here if it's pushing
    /// into the net. touched: it hit the net just now (for the sound).
    internal NV3 Step(NV3 ball, float r, NV3 vel, float dt, out bool touched)
    {
        touched = false;
        if (broken) return vel;
        try
        {
            bool near = ball.X > X0 - r - 0.5f && ball.X < X1 + Give + r && MathF.Abs(ball.Z) < HZ + Give + r && ball.Y < H + Give + r;
            if (!near && !awake) return vel;
            awake = true;
            float maxMove = 0f;
            foreach (var pl in panels)
            {
                // the ball inside the goal pushing through this panel's plane: the net gives and slows it
                float depth = NV3.Dot(ball - pl.Origin, pl.N) + r;
                float u = NV3.Dot(ball - pl.Origin, pl.U) / pl.U.LengthSquared(), v = NV3.Dot(ball - pl.Origin, pl.V) / pl.V.LengthSquared();
                if (depth > 0f && u > -0.05f && u < 1.05f && v > -0.05f && v < 1.05f)
                {
                    float into = NV3.Dot(vel, pl.N);
                    if (into > 0f) { vel -= pl.N * into * Math.Clamp(depth * 4f, 0.05f, 0.6f); if (into > 2f) touched = true; }
                }
                int c = pl.P.Length;
                for (int k = 0; k < c; k++)
                {
                    if (pl.Pin[k]) continue;
                    var p = pl.P[k];
                    var step = (p - pl.Prev[k]) * 0.95f;
                    pl.Prev[k] = p;
                    p += step + new NV3(0f, -2.5f * dt * dt, 0f) + (pl.Rest[k] - p) * 0.05f;
                    pl.P[k] = p;
                }
                for (int it = 0; it < 3; it++)
                {
                    for (int j = 0; j < pl.Nv; j++)
                        for (int i = 0; i < pl.Nu; i++)
                        {
                            int k = j * pl.Nu + i;
                            if (i + 1 < pl.Nu) Link(pl, k, k + 1);
                            if (j + 1 < pl.Nv) Link(pl, k, k + pl.Nu);
                        }
                    // the ball: points inside it go to its surface
                    for (int k = 0; k < c; k++)
                    {
                        if (pl.Pin[k]) continue;
                        var d = pl.P[k] - ball;
                        float l = d.Length();
                        if (l < r + 0.05f && l > 1e-4f) pl.P[k] = ball + d / l * (r + 0.05f);
                    }
                }
                for (int k = 0; k < c; k++)
                {
                    var off = pl.P[k] - pl.Rest[k];
                    float l = off.Length();
                    if (float.IsNaN(l)) throw new ArithmeticException("cloth NaN");
                    if (l > 1.2f) pl.P[k] = pl.Rest[k] + off / l * 1.2f;
                    maxMove = MathF.Max(maxMove, (pl.P[k] - pl.Prev[k]).Length());
                }
            }
            float now = Time.unscaledTime;
            if (near || maxMove > 0.003f) quietSince = now;
            else if (now - quietSince > 1.5f) { Settle(); return vel; }
            Write();
        }
        catch (Exception e)
        {
            broken = true; // no more cloth for this net (the ball still stops on the colliders behind it)
            Plugin.Logger.LogWarning("cloth net off: " + e.Message);
            try { Settle(); } catch { }
        }
        return vel;
    }

    static void Link(Panel pl, int a, int b)
    {
        var d = pl.P[b] - pl.P[a];
        float l = d.Length();
        if (l < 1e-5f) return;
        float restLen = (pl.Rest[b] - pl.Rest[a]).Length();
        var fix = d * ((l - restLen) / l * 0.5f);
        bool pa = pl.Pin[a], pb = pl.Pin[b];
        if (!pa && !pb) { pl.P[a] += fix; pl.P[b] -= fix; }
        else if (!pa) pl.P[a] += fix * 2f;
        else if (!pb) pl.P[b] -= fix * 2f;
    }

    /// Back to the tied shape, asleep.
    void Settle()
    {
        awake = false;
        foreach (var pl in panels)
            for (int k = 0; k < pl.P.Length; k++) pl.P[k] = pl.Prev[k] = pl.Rest[k];
        Write();
    }

    void Write()
    {
        int n = vPanel.Length;
        for (int i = 0; i < n; i++)
        {
            var pl = panels[vPanel[i]];
            int c = vCell[i];
            float fu = vFu[i], fv = vFv[i];
            var d = (pl.P[c] - pl.Rest[c]) * ((1 - fu) * (1 - fv)) + (pl.P[c + 1] - pl.Rest[c + 1]) * (fu * (1 - fv))
                  + (pl.P[c + pl.Nu] - pl.Rest[c + pl.Nu]) * ((1 - fu) * fv) + (pl.P[c + pl.Nu + 1] - pl.Rest[c + pl.Nu + 1]) * (fu * fv);
            moved[i] = new Vector3 { x = rest[i * 3] + d.X, y = rest[i * 3 + 1] + d.Y, z = rest[i * 3 + 2] + d.Z };
        }
        mesh.vertices = moved;
    }
}
