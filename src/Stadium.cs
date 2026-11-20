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
/// their chair. Fans are merged into small groups (3 per sector of the ring and tier: 144), each with its own timing,
/// and four arm poses as meshes (down, up, waving with one arm, clapping); the cheering face is one texture offset.
/// Moods, strongest first: a goal (that half jumps and waves, the other half sits), the full-time winners, an "ooh"
/// at special shots (everyone up), the Mexican wave, an attack near a goal (that team's fans get up and wave), the
/// kickoff (clapping), and the rest of the time a murmuring crowd where little pockets get hyped and wave. The murmur
/// swells with it.
internal sealed class Crowd
{
    static readonly List<Crowd> all = new();
    static float wantVolume;
    const int Down = 0, Up = 1, Wave = 2, Clap = 3;

    readonly GameObject root;
    readonly NV3 center;
    readonly List<Mesh> meshes = new();
    readonly List<Group> groups = new();
    readonly Material calm, cheer;
    readonly System.Random rnd = new(11);
    float goalAt = -99f, oohAt = -99f, waveAt = -99f, nextWave;
    int goalTeam = -1;

    sealed class Group
    {
        public Transform T;
        public MeshRenderer Fans, ArmsR;
        public MeshFilter Arms;
        public Mesh[] Poses;
        public int Sector, Side; // Side: 0 the red half, 1 the blue half, -1 the middle (cheers for both)
        public float Phase, HypeAt = -99f, HypeLen, NextHype;
        public int Pose = -1;
        public bool Happy;
    }

    /// Merged copies of the fan's parts: turned to face the pitch, scaled, their colour row picked by shifting UVs.
    internal sealed class Batch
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

    static readonly string[] poseNodes = { "ArmsDown", "ArmsUp", "ArmsWave", "ArmsClap" };

    public Crowd(Transform parent, NV3 center)
    {
        this.center = center;
        root = new GameObject("FIHSoccer Crowd");
        root.transform.SetParent(parent, false);
        var parts = Models.Get("fan");
        Part P(string node) => parts.Find(p => p.Node == node);
        Part body = P("Body"), screen = P("Screen"), chair = P("Chair");
        if (body == null || screen == null || chair == null) throw new Exception("fan.glb is missing parts");
        var arms = new Part[4];
        for (int i = 0; i < 4; i++) arms[i] = P(poseNodes[i]) ?? P("ArmsDown");
        calm = Models.MaterialOf(body, null);
        cheer = new Material(calm) { hideFlags = HideFlags.HideAndDontSave };
        var half = new Vector2 { x = 0.5f, y = 0f };
        cheer.mainTextureOffset = half;
        if (cheer.HasProperty("_BaseMap")) cheer.SetTextureOffset("_BaseMap", half);

        const int per = 3;
        int n = 2 * Stadium.Sectors * per;
        var fans = new Batch[n];
        var poses = new Batch[n, 4];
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
            int c = (s.Tier * Stadium.Sectors + s.Sector) * per + r.Next(per);
            int team = x < -6f ? 0 : x > 6f ? 2 : (r.Next(2) == 0 ? 0 : 2);
            double roll = r.NextDouble();
            int row = roll < 0.78 ? team + (roll < 0.25 ? 1 : 0) : 4 + r.Next(4);
            float sc = 0.92f + 0.16f * (float)r.NextDouble();
            var at = s.Pos - s.In * 0.05f + new NV3(0f, 0.28f, 0f);
            float shift = 0.125f * row;
            (fans[c] ??= new Batch()).Add(body, at, s.In, sc, shift);
            fans[c].Add(screen, at, s.In, sc, shift);
            for (int k = 0; k < 4; k++) (poses[c, k] ??= new Batch()).Add(arms[k], at, s.In, sc, shift);
            sumX[c] += x;
            count[c]++;
        }

        int total = 0;
        for (int c = 0; c < n; c++)
        {
            if (fans[c] == null) continue;
            total += count[c];
            var go = new GameObject("Group " + c);
            go.transform.SetParent(root.transform, false);
            var g = new Group
            {
                T = go.transform, Sector = (c / per) % Stadium.Sectors, Phase = (float)r.NextDouble() * 6.28f,
                NextHype = Time.unscaledTime + 2f + (float)r.NextDouble() * 20f, Poses = new Mesh[4],
            };
            float avg = sumX[c] / Math.Max(1, count[c]);
            g.Side = avg < -8f ? 0 : avg > 8f ? 1 : -1;
            for (int k = 0; k < 4; k++) g.Poses[k] = Keep(poses[c, k].Build("arms " + poseNodes[k] + " " + c));
            g.Fans = Renderer(go.transform, "Fans", Keep(fans[c].Build("fans " + c)), out _);
            g.ArmsR = Renderer(go.transform, "Arms", g.Poses[Down], out g.Arms);
            g.Pose = Down;
            groups.Add(g);
        }
        for (int t = 0; t < 2; t++)
            if (chairs[t].Count > 0) Renderer(root.transform, "Chairs " + t, Keep(chairs[t].Build("chairs " + t)), out _);
        all.Add(this);
        Plugin.Logger.LogInfo($"crowd: {total} fans on {seats.Count} seats, {groups.Count} groups");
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

    static bool shadows;

    internal static int MaterialCount => all.Count * 2;

    internal static IEnumerable<Material> Materials()
    {
        foreach (var c in all) { yield return c.calm; yield return c.cheer; }
    }

    /// Ultra realistic: the fans cast shadows (off otherwise: thousands of them).
    internal static void Shadows(bool on)
    {
        if (on == shadows) { foreach (var c in all) if (c.shadowsOn != on) c.SetShadows(on); return; }
        shadows = on;
        foreach (var c in all) c.SetShadows(on);
    }

    bool shadowsOn;

    void SetShadows(bool on)
    {
        shadowsOn = on;
        var mode = on ? ShadowCastingMode.On : ShadowCastingMode.Off;
        foreach (var g in groups) { g.Fans.shadowCastingMode = mode; g.ArmsR.shadowCastingMode = mode; }
    }

    /// Their team scored (0 red, 1 blue): that half of the stadium jumps and waves.
    internal void Goal(int team, float volume = 0.75f)
    {
        goalAt = Time.unscaledTime;
        goalTeam = team;
        if (Plugin.CrowdSounds.Value) Sfx.Play("roar", volume);
    }

    /// A special shot: everyone gets up for a moment.
    internal static void Ooh()
    {
        if (all.Count == 0) return;
        foreach (var c in all) c.oohAt = Time.unscaledTime;
        if (Plugin.CrowdSounds.Value) Sfx.Play("ooh", 0.6f, Sfx.Vary(0.05f), 0.6f);
    }

    /// ball: where the ball is (world), or null; winner: the team that won at full time (-1 a draw), -2 not over.
    internal void Tick(bool kickoff, bool live, NV3? ball = null, int winner = -2)
    {
        float now = Time.unscaledTime;
        float goalT = now - goalAt, oohT = now - oohAt, waveT = now - waveAt;
        if (nextWave <= 0f) nextWave = now + 15f + (float)rnd.NextDouble() * 15f;
        if (live && now > nextWave && goalT > 10f && waveT > 20f)
        {
            waveAt = now;
            waveT = 0f;
            nextWave = now + 25f + (float)rnd.NextDouble() * 25f;
        }
        // an attack: the ball near a goal gets the attacking team's fans up (red attacks the +X goal)
        int attacking = -1;
        if (live && ball.HasValue)
        {
            var b = ball.Value - center;
            if (b.X > Arena.L / 2f - 14f) attacking = 0;
            else if (b.X < -Arena.L / 2f + 14f) attacking = 1;
        }
        foreach (var g in groups)
        {
            float y, ph = g.Phase;
            int pose = Down;
            bool happy = false;
            bool mine(int team) => g.Side < 0 || g.Side == team;
            if (goalT < 8f && mine(goalTeam))
            {
                float fade = Mathf.Clamp01((8f - goalT) / 1.5f);
                y = 0.28f * MathF.Abs(MathF.Sin(goalT * 6.5f + ph)) * fade;
                pose = goalT > 6.5f ? Wave : (((int)(goalT * 5f + ph * 2f)) & 1) == 0 ? Up : Wave;
                happy = true;
            }
            else if (goalT < 8f)
                y = -0.02f; // the other half: sat down, quiet
            else if (winner > -2 && (winner < 0 || mine(winner)))
            {
                y = 0.2f * MathF.Abs(MathF.Sin(now * 5.5f + ph));
                pose = (((int)(now * 3f + ph)) & 1) == 0 ? Up : Wave;
                happy = true;
            }
            else if (oohT < 1.8f)
            {
                y = 0.16f * MathF.Sin(oohT / 1.8f * MathF.PI);
                pose = oohT < 1.2f && (g.Sector + (int)(ph * 3f)) % 3 != 0 ? Up : Down;
                happy = oohT < 1.2f;
            }
            else if (waveT < 7f)
            {
                float front = waveT * 8f, bump = 0f; // sectors per second, two laps round the bowl
                for (int lap = 0; lap < 2; lap++)
                {
                    float dd = front - (g.Sector + ph * 0.08f + Stadium.Sectors * lap);
                    if (dd > 0f && dd < 2f) bump = MathF.Max(bump, MathF.Sin(dd / 2f * MathF.PI));
                }
                y = 0.32f * bump;
                pose = bump > 0.3f ? Up : Down;
                happy = bump > 0.3f;
            }
            else if (attacking >= 0 && mine(attacking))
            {
                y = 0.09f + 0.04f * MathF.Abs(MathF.Sin(now * 6f + ph));
                pose = (((int)(now * 2.5f + ph)) & 1) == 0 && ph > 2.5f ? Wave : Down;
            }
            else if (kickoff)
            {
                pose = ((int)((now + ph) * 4f) & 1) == 0 ? Clap : Down;
                y = 0.025f * MathF.Sin(now * 8f + ph);
            }
            else
            {
                // murmuring: little pockets get hyped for a few seconds (stand, wave, cheer), the rest sway a bit
                if (now > g.NextHype)
                {
                    g.HypeAt = now;
                    g.HypeLen = 1.5f + (float)rnd.NextDouble() * 2.5f;
                    g.NextHype = now + 6f + (float)rnd.NextDouble() * 22f;
                }
                float h = now - g.HypeAt;
                if (h < g.HypeLen)
                {
                    float k = MathF.Sin(MathF.Min(1f, h / g.HypeLen) * MathF.PI);
                    y = 0.12f * k + 0.05f * MathF.Abs(MathF.Sin(now * 7f + ph)) * k;
                    pose = ph < 2f ? ((((int)(now * 3.5f + ph)) & 1) == 0 ? Wave : Down) : ph < 4f ? Up : Clap;
                    happy = k > 0.3f;
                }
                else y = 0.03f * MathF.Sin(now * 1.6f + ph) + 0.015f * MathF.Sin(now * 4.1f + ph * 2f);
            }
            g.T.localPosition = new Vector3 { x = 0f, y = y, z = 0f };
            if (pose != g.Pose) { g.Arms.sharedMesh = g.Poses[pose]; g.Pose = pose; }
            if (happy != g.Happy)
            {
                var m = happy ? cheer : calm;
                g.Fans.sharedMaterial = m;
                g.ArmsR.sharedMaterial = m;
                g.Happy = happy;
            }
        }
        // the murmur: louder after goals, oohs, during the wave and attacks; quieter the further the camera is
        float vol = 0.22f + 0.45f * Mathf.Clamp01(1f - goalT / 7f) + 0.2f * Mathf.Clamp01(1f - oohT / 2f)
                    + (kickoff ? 0.08f : 0f) + (waveT < 7f ? 0.15f : 0f) + (attacking >= 0 ? 0.1f : 0f) + (winner > -2 ? 0.2f : 0f);
        var cam = MenuScene.Cam != null ? MenuScene.Cam : Camera.main;
        float d = cam != null ? (Fx.N(cam.transform.position) - center).Length() : 0f;
        wantVolume = MathF.Max(wantVolume, vol * Mathf.Clamp01(1f - (d - 70f) / 160f));
    }

    /// Once a frame, after every crowd ticked: the loop at the loudest crowd's volume (off with no stadium about).
    internal static void Frame()
    {
        Sfx.Loop("crowd", Plugin.CrowdSounds.Value ? wantVolume * 0.8f : 0f);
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
                Spin = core ? -1.3f : 0.7f, Bright = core ? 0.8f : 0.6f,
            });
        }
        layers = list.ToArray();
        go.SetActive(false);
    }

    internal void Update(NV3 pos, NV3 vel, float radius, float heat, float now, int kind = Ball.FireShot)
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
        // the flame texture is white-hot greys: the shot's colours tint it (outer flame cooler, core hotter)
        var (hot, cool) = Ball.Colors(kind);
        foreach (var l in layers)
        {
            if (l.Uv == null) continue;
            float off = now * l.Spin;
            int n = l.UvNow.Length;
            for (int i = 0; i < n; i++) l.UvNow[i] = new Vector2 { x = l.Uv[i * 2] + off, y = l.Uv[i * 2 + 1] };
            l.Mesh.uv = l.UvNow;
            var tint = l.Spin < 0f ? hot : Color.Lerp(hot, new Color { r = cool.r, g = cool.g, b = cool.b, a = 1f }, 0.55f);
            float k = b * l.Bright;
            var c = new Color32 { r = (byte)(k * tint.r), g = (byte)(k * tint.g), b = (byte)(k * tint.b), a = (byte)k };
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
