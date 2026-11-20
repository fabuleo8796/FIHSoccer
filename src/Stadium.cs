using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;
using NV2 = System.Numerics.Vector2;
using NV3 = System.Numerics.Vector3;
using Object = UnityEngine.Object;

namespace FIHSoccer;

/// The stadium's seat layout: the same numbers and rules as blender/stadium.py (spine, rows, seats), so the crowd sits
/// exactly on the steps modeled there. The bowl is a rounded rectangle offset outwards from an inner ring round the
/// pitch: 4 straights and 4 corner arcs ("pieces"); Spine gives the point d metres out on piece k at fraction f.
/// x and z are the arena's (Blender x, y).
internal static class Stadium
{
    internal const float A0 = 31f, B0 = 22f, R0 = 7f, HXS = A0 - R0, HYS = B0 - R0, RD = 0.95f;
    internal const float LowD = 0.25f, LowZ = 1.2f, LowH = 0.48f, UpD = 13.4f, UpZ = 9f, UpH = 0.62f;
    internal const int LowN = 12, UpN = 12, Sectors = 24;
    const float SeatGap = 0.9f, Aisle = 0.6f;

    static readonly bool[] straight = { true, false, true, false, true, false, true, false };
    // straights: start x, z, end x, z, out x, z; corners: centre x, z, start angle (degrees)
    static readonly float[][] piece =
    {
        new[] { A0, -HYS, A0, HYS, 1f, 0f },
        new[] { HXS, HYS, 0f },
        new[] { HXS, B0, -HXS, B0, 0f, 1f },
        new[] { -HXS, HYS, 90f },
        new[] { -A0, HYS, -A0, -HYS, -1f, 0f },
        new[] { -HXS, -HYS, 180f },
        new[] { -HXS, -B0, HXS, -B0, 0f, -1f },
        new[] { HXS, -HYS, 270f },
    };
    static readonly int[] sectorStart = { 0, 4, 6, 10, 12, 16, 18, 22 }; // straights 4 sectors each, corners 2

    internal struct Seat
    {
        public NV3 Pos, In; // on the tread (arena frame), facing the pitch
        public int Tier, Sector;
    }

    internal static void Spine(int k, float f, float d, out float x, out float z, out float nx, out float nz)
    {
        var p = piece[k];
        if (straight[k])
        {
            nx = p[4]; nz = p[5];
            x = p[0] + (p[2] - p[0]) * f + nx * d;
            z = p[1] + (p[3] - p[1]) * f + nz * d;
            return;
        }
        float a = (p[2] + 90f * f) * MathF.PI / 180f;
        nx = MathF.Cos(a); nz = MathF.Sin(a);
        x = p[0] + nx * (R0 + d);
        z = p[1] + nz * (R0 + d);
    }

    static float Length(int k, float d) => straight[k] ? (k % 4 == 0 ? 2f * HYS : 2f * HXS) : MathF.PI / 2f * (R0 + d);

    /// Every seat, row by row, with an aisle at both ends of every piece and in the middle of the straights.
    internal static List<Seat> Seats()
    {
        var list = new List<Seat>(7400);
        for (int tier = 0; tier < 2; tier++)
        {
            int rows = tier == 0 ? LowN : UpN;
            for (int i = 0; i < rows; i++)
            {
                float d = (tier == 0 ? LowD : UpD) + i * RD + 0.5f;
                float y = tier == 0 ? LowZ + i * LowH : UpZ + i * UpH;
                for (int k = 0; k < 8; k++)
                {
                    float len = Length(k, d);
                    var blocks = straight[k] ? new[] { (Aisle, len / 2f - Aisle), (len / 2f + Aisle, len - Aisle) } : new[] { (Aisle, len - Aisle) };
                    int parts = straight[k] ? 4 : 2;
                    foreach (var (a, b) in blocks)
                    {
                        if (b - a < 0.3f) continue;
                        int count = (int)MathF.Floor((b - a) / SeatGap) + 1;
                        float start = a + ((b - a) - (count - 1) * SeatGap) / 2f;
                        for (int j = 0; j < count; j++)
                        {
                            float f = (start + j * SeatGap) / len;
                            Spine(k, f, d, out float x, out float z, out float nx, out float nz);
                            int sector = sectorStart[k] + Math.Min(parts - 1, (int)(f * parts));
                            list.Add(new Seat { Pos = new NV3(x, y, z), In = new NV3(-nx, 0f, -nz), Tier = tier, Sector = sector });
                        }
                    }
                }
            }
        }
        return list;
    }
}

/// The crowd: a fan on most seats (blender/stadium.py's phone with a screen face, fan.glb), the empty seats showing
/// their chair. Fans are merged into one mesh per sector of the ring and tier (48), with their arms down and their
/// arms up as two more meshes. A sector bobs and swaps arms and faces (one texture offset swaps every face) to cheer
/// its team's goals, gets up with an "ooh" at fire shots, claps through the kickoff countdown, and a Mexican wave goes
/// round the bowl now and then. The murmur of the crowd swells with it.
internal sealed class Crowd
{
    static readonly List<Crowd> all = new();
    static float wantVolume;

    readonly GameObject root;
    readonly NV3 center;
    readonly List<Mesh> meshes = new();
    readonly List<Chunk> chunks = new();
    readonly Material calm, cheer;
    readonly System.Random rnd = new(11);
    float goalAt = -99f, oohAt = -99f, waveAt = -99f, nextWave;
    int goalTeam = -1;

    sealed class Chunk
    {
        public Transform T;
        public MeshRenderer Fans, ArmsR;
        public MeshFilter Arms;
        public Mesh Down, Up;
        public int Sector, Side; // Side: 0 the red half, 1 the blue half, -1 the middle (cheers for both)
        public float Phase;
        public bool ArmsUp, Happy;
    }

    /// Merged copies of the fan's parts: turned to face the pitch, scaled, their colour row picked by shifting UVs.
    sealed class Batch
    {
        readonly List<NV3> v = new(), n = new();
        readonly List<NV2> uv = new();
        readonly List<int> t = new();
        internal int Count => v.Count;

        internal void Add(Part p, NV3 at, NV3 fwd, float scale, float vShift)
        {
            var right = new NV3(fwd.Z, 0f, -fwd.X);
            int b = v.Count, count = p.VertexCount;
            for (int i = 0; i < count; i++)
            {
                float x = p.Positions[i * 3], y = p.Positions[i * 3 + 1], z = p.Positions[i * 3 + 2];
                v.Add(at + (right * x + NV3.UnitY * y + fwd * z) * scale);
                if (p.Normals != null)
                {
                    float a = p.Normals[i * 3], c = p.Normals[i * 3 + 1], e = p.Normals[i * 3 + 2];
                    n.Add(right * a + NV3.UnitY * c + fwd * e);
                }
                else n.Add(NV3.UnitY);
                uv.Add(p.Uvs != null ? new NV2(p.Uvs[i * 2], p.Uvs[i * 2 + 1] + vShift) : NV2.Zero);
            }
            foreach (int k in p.Triangles) t.Add(b + k);
        }

        internal Mesh Build(string name) => Fx.MeshFrom(name, v, n, uv, t);
    }

    public Crowd(Transform parent, NV3 center)
    {
        this.center = center;
        root = new GameObject("FIHSoccer Crowd");
        root.transform.SetParent(parent, false);
        var parts = Models.Get("fan");
        Part P(string node) => parts.Find(p => p.Node == node) ?? throw new Exception("fan.glb has no " + node);
        Part body = P("Body"), screen = P("Screen"), down = P("ArmsDown"), up = P("ArmsUp"), chair = P("Chair");
        calm = Models.MaterialOf(body, null);
        cheer = new Material(calm) { hideFlags = HideFlags.HideAndDontSave };
        var half = new Vector2 { x = 0.5f, y = 0f };
        cheer.mainTextureOffset = half;
        if (cheer.HasProperty("_BaseMap")) cheer.SetTextureOffset("_BaseMap", half);

        int n = 2 * Stadium.Sectors;
        var fans = new Batch[n];
        var downs = new Batch[n];
        var ups = new Batch[n];
        var chairs = new[] { new Batch(), new Batch() };
        var sumX = new float[n];
        var count = new int[n];
        var seats = Stadium.Seats();
        var r = new System.Random(7);
        foreach (var s in seats)
        {
            float x = s.Pos.X;
            float fill = s.Tier == 0 ? 0.86f : 0.76f;
            if (r.NextDouble() > fill)
            {
                chairs[s.Tier].Add(chair, s.Pos, s.In, 1f, 0.125f * (x < -6f ? 0 : x > 6f ? 2 : 4));
                continue;
            }
            int c = s.Tier * Stadium.Sectors + s.Sector;
            int team = x < -6f ? 0 : x > 6f ? 2 : (r.Next(2) == 0 ? 0 : 2);
            double roll = r.NextDouble();
            int row = roll < 0.78 ? team + (roll < 0.25 ? 1 : 0) : 4 + r.Next(4);
            float sc = 0.92f + 0.16f * (float)r.NextDouble();
            var at = s.Pos - s.In * 0.05f + new NV3(0f, 0.28f, 0f);
            float shift = 0.125f * row;
            (fans[c] ??= new Batch()).Add(body, at, s.In, sc, shift);
            fans[c].Add(screen, at, s.In, sc, shift);
            (downs[c] ??= new Batch()).Add(down, at, s.In, sc, shift);
            (ups[c] ??= new Batch()).Add(up, at, s.In, sc, shift);
            sumX[c] += x;
            count[c]++;
        }

        int total = 0;
        for (int c = 0; c < n; c++)
        {
            if (fans[c] == null) continue;
            total += count[c];
            var go = new GameObject("Sector " + c);
            go.transform.SetParent(root.transform, false);
            var ch = new Chunk { T = go.transform, Sector = c % Stadium.Sectors, Phase = (float)r.NextDouble() * 6.28f };
            float avg = sumX[c] / Math.Max(1, count[c]);
            ch.Side = avg < -8f ? 0 : avg > 8f ? 1 : -1;
            var fm = Keep(fans[c].Build("fans " + c));
            ch.Down = Keep(downs[c].Build("arms down " + c));
            ch.Up = Keep(ups[c].Build("arms up " + c));
            ch.Fans = Renderer(go.transform, "Fans", fm, out _);
            ch.ArmsR = Renderer(go.transform, "Arms", ch.Down, out ch.Arms);
            chunks.Add(ch);
        }
        for (int t = 0; t < 2; t++)
            if (chairs[t].Count > 0) Renderer(root.transform, "Chairs " + t, Keep(chairs[t].Build("chairs " + t)), out _);
        all.Add(this);
        Plugin.Logger.LogInfo($"crowd: {total} fans on {seats.Count} seats, {chunks.Count} sectors");
    }

    Mesh Keep(Mesh m) { meshes.Add(m); return m; }

    MeshRenderer Renderer(Transform parent, string name, Mesh mesh, out MeshFilter filter)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        filter = go.AddComponent<MeshFilter>();
        filter.sharedMesh = mesh;
        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = calm;
        mr.shadowCastingMode = ShadowCastingMode.Off; // thousands of fans: no shadows from them (the stands still shade)
        return mr;
    }

    internal void Destroy()
    {
        all.Remove(this);
        foreach (var m in meshes) if (m != null) Object.Destroy(m);
        meshes.Clear();
        if (cheer != null) Object.Destroy(cheer);
        if (root != null) Object.Destroy(root);
    }

    /// Their team scored (0 red, 1 blue): that half of the stadium jumps with its arms up.
    internal void Goal(int team, float _ = 0f)
    {
        goalAt = Time.unscaledTime;
        goalTeam = team;
        if (Plugin.CrowdSounds.Value) Sfx.Play("roar", 0.75f);
    }

    /// A fire shot: everyone gets up for a moment.
    internal static void Ooh()
    {
        if (all.Count == 0) return;
        foreach (var c in all) c.oohAt = Time.unscaledTime;
        if (Plugin.CrowdSounds.Value) Sfx.Play("ooh", 0.6f, Sfx.Vary(0.05f), 0.6f);
    }

    internal void Tick(bool kickoff, bool live)
    {
        float now = Time.unscaledTime;
        float goalT = now - goalAt, oohT = now - oohAt, waveT = now - waveAt;
        if (nextWave <= 0f) nextWave = now + 20f + (float)rnd.NextDouble() * 20f;
        if (live && now > nextWave && goalT > 10f && waveT > 30f)
        {
            waveAt = now;
            waveT = 0f;
            nextWave = now + 45f + (float)rnd.NextDouble() * 40f;
        }
        foreach (var c in chunks)
        {
            float y;
            bool arms = false, happy = false;
            if (goalT < 7f && (c.Side < 0 || c.Side == goalTeam))
            {
                float fade = Mathf.Clamp01((7f - goalT) / 1.5f);
                y = 0.24f * MathF.Abs(MathF.Sin(goalT * 6.2f + c.Phase)) * fade;
                arms = goalT < 5.5f || ((int)(goalT * 4f + c.Phase) & 1) == 0;
                happy = true;
            }
            else if (oohT < 1.7f)
            {
                y = 0.15f * MathF.Sin(oohT / 1.7f * MathF.PI);
                arms = oohT < 1.2f && (c.Sector + (int)(c.Phase * 3f)) % 3 != 0;
                happy = oohT < 1.2f;
            }
            else if (waveT < 6f)
            {
                float front = waveT * 9f, bump = 0f; // sectors per second, two laps round the bowl
                for (int lap = 0; lap < 2; lap++)
                {
                    float dd = front - (c.Sector + Stadium.Sectors * lap);
                    if (dd > 0f && dd < 1.8f) bump = MathF.Max(bump, MathF.Sin(dd / 1.8f * MathF.PI));
                }
                y = 0.3f * bump;
                arms = bump > 0.35f;
                happy = arms;
            }
            else if (kickoff)
            {
                arms = ((int)((now + c.Phase) * 5f) & 1) == 0; // clapping
                y = 0.02f * MathF.Sin(now * 9f + c.Phase);
            }
            else y = 0.012f * MathF.Sin(now * 1.4f + c.Phase);
            c.T.localPosition = new Vector3 { x = 0f, y = y, z = 0f };
            if (arms != c.ArmsUp) { c.Arms.sharedMesh = arms ? c.Up : c.Down; c.ArmsUp = arms; }
            if (happy != c.Happy)
            {
                var m = happy ? cheer : calm;
                c.Fans.sharedMaterial = m;
                c.ArmsR.sharedMaterial = m;
                c.Happy = happy;
            }
        }
        // the murmur: louder after goals, oohs and during the wave; quieter the further the camera is
        float vol = 0.2f + 0.45f * Mathf.Clamp01(1f - goalT / 7f) + 0.2f * Mathf.Clamp01(1f - oohT / 2f)
                    + (kickoff ? 0.08f : 0f) + (waveT < 6f ? 0.15f : 0f);
        var cam = MenuScene.Cam != null ? MenuScene.Cam : Camera.main;
        float d = cam != null ? (Fx.N(cam.transform.position) - center).Length() : 0f;
        wantVolume = MathF.Max(wantVolume, vol * Mathf.Clamp01(1f - (d - 70f) / 160f));
    }

    /// Once a frame, after every crowd ticked: the loop at the loudest crowd's volume (off with no stadium about).
    internal static void Frame()
    {
        Sfx.Loop("crowd", Plugin.CrowdSounds.Value ? wantVolume : 0f);
        wantVolume = 0f;
    }
}

/// The flame shell round a fire shot (fireshot.glb, modeled in Blender): an outer flame and a hot core, drawn with
/// the glow shader (additive), turned to trail behind the ball, stretched with its heat, its flames swirling round it.
internal sealed class FireShell
{
    readonly GameObject go;
    readonly Layer[] layers;
    readonly List<Material> mats = new();
    bool shown;

    sealed class Layer
    {
        public Mesh Mesh;
        public float[] Uv;
        public Il2CppStructArray<Vector2> UvNow;
        public Il2CppStructArray<Color32> Col;
        public float Spin, Bright;
    }

    public FireShell()
    {
        var parts = Models.Get("fireshot");
        go = new GameObject("FIHSoccer Fire shell");
        Object.DontDestroyOnLoad(go);
        var list = new List<Layer>();
        foreach (var p in parts)
        {
            var child = new GameObject(p.Node);
            child.transform.SetParent(go.transform, false);
            var mesh = Models.MeshOf(p, true);
            child.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = child.AddComponent<MeshRenderer>();
            var mat = Fx.Glow(Models.TextureFor(p), true);
            mats.Add(mat);
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            int n = p.VertexCount;
            bool core = p.Material == "FireCore";
            list.Add(new Layer
            {
                Mesh = mesh, Uv = p.Uvs, UvNow = new Il2CppStructArray<Vector2>(n), Col = new Il2CppStructArray<Color32>(n),
                Spin = core ? -1.3f : 0.7f, Bright = core ? 1f : 0.8f,
            });
        }
        layers = list.ToArray();
        go.SetActive(false);
    }

    internal void Update(NV3 pos, NV3 vel, float radius, float heat, float now)
    {
        // only once the glow shader is there: on the fallback shader the black parts wouldn't be see-through
        bool show = heat > 0.02f && vel.LengthSquared() > 4f && Fx.GlowReady;
        if (show != shown) { go.SetActive(show); shown = show; }
        if (!show) return;
        var t = go.transform;
        t.position = Fx.V(pos);
        t.rotation = Quaternion.LookRotation(Fx.V(-NV3.Normalize(vel)), Vector3.up);
        float w = radius * (0.95f + 0.3f * heat) * (1f + 0.06f * MathF.Sin(now * 37f));
        float len = radius * (0.55f + 0.85f * heat) * (1f + 0.1f * MathF.Sin(now * 23f + 1f));
        t.localScale = Fx.V(w, w, len);
        float b = Math.Clamp(heat, 0f, 1f) * 255f;
        foreach (var l in layers)
        {
            if (l.Uv == null) continue;
            float off = now * l.Spin;
            int n = l.UvNow.Length;
            for (int i = 0; i < n; i++) l.UvNow[i] = new Vector2 { x = l.Uv[i * 2] + off, y = l.Uv[i * 2 + 1] };
            l.Mesh.uv = l.UvNow;
            byte v = (byte)(b * l.Bright);
            var c = new Color32 { r = v, g = v, b = v, a = v };
            for (int i = 0; i < n; i++) l.Col[i] = c;
            l.Mesh.colors32 = l.Col;
        }
    }

    internal void Destroy()
    {
        foreach (var m in mats) if (m != null) Object.Destroy(m);
        if (go != null) Object.Destroy(go);
    }
}
