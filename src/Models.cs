using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;
using NM4 = System.Numerics.Matrix4x4;
using NQ = System.Numerics.Quaternion;
using NV3 = System.Numerics.Vector3;
using Object = UnityEngine.Object;

namespace FIHSoccer;

/// One drawable piece of a model, already in Unity axes.
internal sealed class Part
{
    public string Model = "", Node = "", Material = "";
    public float[] Positions = Array.Empty<float>(); // x, y, z per vertex
    public float[] Normals;                           // or null: recalculated
    public float[] Uvs;                               // u, v per vertex (v up), or null
    public byte[] Image;                              // the base colour texture (PNG/JPEG from Blender), or null
    public int ImageIndex = -1;
    public int[] Triangles = Array.Empty<int>();      // clockwise for Unity
    public float[] Color = { 1, 1, 1, 1 };            // linear
    public float[] Emissive = { 0, 0, 0 };
    public float Roughness = 1f;
    public int VertexCount => Positions.Length / 3;
}

/// The models made in Blender (blender/model.py): arena, goal, ball, marker, embedded as gzipped .glb files. Read
/// once, every mesh primitive with its node transform applied. Blender (x, y, z) becomes glTF (x, z, -y) on export,
/// and the arena is built so Unity = (bx, bz, by): Unity = (gx, gy, -gz), a mirror, so triangle winding flips too.
internal static class Models
{
    static readonly Dictionary<string, List<Part>> loaded = new();
    static readonly Dictionary<Part, Mesh> shared = new();
    static readonly Dictionary<string, Material> materials = new();

    internal static List<Part> Get(string name)
    {
        if (loaded.TryGetValue(name, out var parts)) return parts;
        using var s = typeof(Models).Assembly.GetManifestResourceStream(name + ".glb.gz") ?? throw new FileNotFoundException("model " + name + " isn't in the DLL");
        using var gz = new GZipStream(s, CompressionMode.Decompress);
        using var ms = new MemoryStream();
        gz.CopyTo(ms);
        parts = Read(ms.ToArray());
        foreach (var p in parts) p.Model = name;
        loaded[name] = parts;
        int tris = 0;
        foreach (var p in parts) tris += p.Triangles.Length / 3;
        Plugin.Logger.LogInfo($"model {name}: {parts.Count} parts, {tris} triangles");
        return parts;
    }

    /// A Unity mesh for the part: shared between every copy, or a fresh one (for meshes we move, like the nets).
    internal static Mesh MeshOf(Part p, bool fresh = false)
    {
        if (!fresh && shared.TryGetValue(p, out var m) && m != null) return m;
        int n = p.VertexCount;
        var v = new Il2CppStructArray<Vector3>(n);
        for (int i = 0; i < n; i++) v[i] = new Vector3 { x = p.Positions[i * 3], y = p.Positions[i * 3 + 1], z = p.Positions[i * 3 + 2] };
        var t = new Il2CppStructArray<int>(p.Triangles.Length);
        for (int i = 0; i < p.Triangles.Length; i++) t[i] = p.Triangles[i];
        var mesh = new Mesh { name = "FIHSoccer " + p.Node, hideFlags = HideFlags.HideAndDontSave };
        if (n > 65000) mesh.indexFormat = IndexFormat.UInt32;
        mesh.vertices = v;
        mesh.triangles = t;
        if (p.Uvs != null)
        {
            var uv = new Il2CppStructArray<Vector2>(n);
            for (int i = 0; i < n; i++) uv[i] = new Vector2 { x = p.Uvs[i * 2], y = p.Uvs[i * 2 + 1] };
            mesh.uv = uv;
        }
        if (p.Normals != null)
        {
            var nr = new Il2CppStructArray<Vector3>(n);
            for (int i = 0; i < n; i++) nr[i] = new Vector3 { x = p.Normals[i * 3], y = p.Normals[i * 3 + 1], z = p.Normals[i * 3 + 2] };
            mesh.normals = nr;
        }
        else mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        if (!fresh) shared[p] = mesh;
        return mesh;
    }

    /// Glowing materials are drawn unlit, "Team"/"TeamLight" take the given team colour, the rest are lit with the
    /// Blender colour and roughness.
    internal static Material MaterialOf(Part p, Color? team)
    {
        var tc = team ?? Color.white;
        string key = p.Material + (team.HasValue && p.Material.StartsWith("Team") ? $" {tc.r:F2},{tc.g:F2},{tc.b:F2}" : "");
        if (materials.TryGetValue(key, out var m) && m != null) return m;
        float smooth = Math.Clamp(1f - p.Roughness, 0.05f, 0.8f);
        var tex = TextureOf(p);
        if (tex != null && p.Emissive[0] + p.Emissive[1] + p.Emissive[2] > 0.01f) m = Fx.UnlitOpaque(Color.white, tex); // the LED screens
        else if (tex != null) m = Fx.Lit(Color.white, tex, smooth);
        else if (team.HasValue && p.Material == "Team") m = Fx.Lit(team.Value, null, smooth);
        else if (team.HasValue && p.Material == "TeamLight") m = Fx.Lit(Color.Lerp(team.Value, Color.white, 0.35f), null, smooth);
        else if (p.Material == "TeamRed") m = Fx.Lit(Arena.Red, null, smooth);
        else if (p.Material == "TeamBlue") m = Fx.Lit(Arena.Blue, null, smooth);
        else if (p.Emissive[0] + p.Emissive[1] + p.Emissive[2] > 0.01f) m = Fx.Unlit(Srgb(p.Emissive));
        else m = Fx.Lit(Srgb(p.Color), null, smooth);
        materials[key] = m;
        return m;
    }

    internal static int MaterialCount => materials.Count;

    internal static IEnumerable<(string name, Material mat)> AllMaterials()
    {
        foreach (var kv in materials) yield return (kv.Key, kv.Value);
    }

    /// The first loaded part using this material (its texture, for the normal maps), or null.
    internal static Part PartWithMaterial(string material)
    {
        foreach (var list in loaded.Values)
            foreach (var p in list)
                if (p.Material == material && p.Image != null) return p;
        return null;
    }

    /// A material made for a part of a spawned model (the LED screens get scrolled), or null.
    internal static Material Find(string material)
    {
        materials.TryGetValue(material, out var m);
        return m;
    }

    static readonly Dictionary<string, Texture2D> textures = new();

    /// The part's texture (made once per model image), or null.
    internal static Texture2D TextureFor(Part p) => TextureOf(p);

    static Texture2D TextureOf(Part p)
    {
        if (p.Image == null) return null;
        string key = p.Model + "#" + p.ImageIndex;
        if (textures.TryGetValue(key, out var t)) return t;
        try
        {
            if (p.Material == "LedScreen")
            {
                // the models carry led_mask.png (one pixel per LED): the full LED picture is drawn from it here
                var px = Picture.Decode(p.Image, out int w, out int h);
                t = w == 128 && h == 64 ? Fx.LedFromMask(px, w, h, "FIHSoccer LedScreen") : Fx.TextureFromFile(p.Image, "FIHSoccer LedScreen", 4);
            }
            else t = Fx.TextureFromFile(p.Image, "FIHSoccer " + p.Material, 8);
        }
        catch (Exception e)
        {
            Plugin.Logger.LogWarning($"texture of {p.Material}: {e.Message} (plain colour instead)");
            t = null;
        }
        textures[key] = t;
        return t;
    }

    static readonly HashSet<string> noShadow = new() { "Net", "Line", "Grass", "TeamLight", "Rail", "LedScreen", "Sky", "Cloud", "IslandGrass", "IslandRock", "Lamp", "Turf", "Flag", "Glass" }; // a closed sky dome casting shadows would darken the whole pitch

    /// Every part of the model as a child of parent (at its origin). unique: parts that get their own mesh copy.
    internal static List<(Part part, MeshFilter filter)> Spawn(string name, Transform parent, Color? team = null, Func<Part, bool> unique = null)
    {
        var made = new List<(Part, MeshFilter)>();
        var root = new GameObject(name);
        root.transform.SetParent(parent, false);
        foreach (var p in Get(name))
        {
            var go = new GameObject(p.Node);
            go.transform.SetParent(root.transform, false);
            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = MeshOf(p, unique != null && unique(p));
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = MaterialOf(p, team);
            mr.shadowCastingMode = noShadow.Contains(p.Material) ? ShadowCastingMode.Off : ShadowCastingMode.On;
            made.Add((p, mf));
        }
        return made;
    }

    /// glTF colours are linear; Unity's SetColor takes sRGB.
    static Color Srgb(float[] c)
    {
        static float S(float v)
        {
            v = Math.Clamp(v, 0f, 1f);
            return v <= 0.0031308f ? v * 12.92f : 1.055f * MathF.Pow(v, 1f / 2.4f) - 0.055f;
        }
        return Fx.C(S(c[0]), S(c[1]), S(c[2]), c.Length > 3 ? c[3] : 1f);
    }

    // ---------------------------------------------------------------- .glb reader (from Body Accessories)

    static List<Part> Read(byte[] data)
    {
        if (data.Length < 20 || BitConverter.ToUInt32(data, 0) != 0x46546C67) throw new InvalidDataException("not a .glb file");
        int pos = 12;
        string json = null;
        byte[] bin = Array.Empty<byte>();
        while (pos + 8 <= data.Length)
        {
            int len = BitConverter.ToInt32(data, pos);
            uint type = BitConverter.ToUInt32(data, pos + 4);
            if (type == 0x4E4F534A) json = Encoding.UTF8.GetString(data, pos + 8, len);
            else if (type == 0x004E4942) { bin = new byte[len]; Buffer.BlockCopy(data, pos + 8, bin, 0, len); }
            pos += 8 + len;
        }
        if (json == null) throw new InvalidDataException("no JSON chunk");
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var g = new Gltf(root, bin);
        var parts = new List<Part>();
        int sceneIndex = root.TryGetProperty("scene", out var sc) ? sc.GetInt32() : 0;
        if (root.TryGetProperty("scenes", out var scenes) && scenes.GetArrayLength() > sceneIndex && scenes[sceneIndex].TryGetProperty("nodes", out var top))
            foreach (var n in top.EnumerateArray()) g.Node(n.GetInt32(), NM4.Identity, parts, 0);
        return parts;
    }

    sealed class Gltf
    {
        readonly JsonElement root;
        readonly byte[] bin;

        public Gltf(JsonElement root, byte[] bin) { this.root = root; this.bin = bin; }

        public void Node(int index, NM4 parent, List<Part> parts, int depth)
        {
            if (depth > 32) return;
            var node = root.GetProperty("nodes")[index];
            var world = Local(node) * parent; // row vectors: child first, then parent
            string name = node.TryGetProperty("name", out var nm) ? nm.GetString() : $"node {index}";
            if (node.TryGetProperty("mesh", out var m)) Mesh(m.GetInt32(), world, name, parts);
            if (node.TryGetProperty("children", out var kids))
                foreach (var k in kids.EnumerateArray()) Node(k.GetInt32(), world, parts, depth + 1);
        }

        static NM4 Local(JsonElement node)
        {
            if (node.TryGetProperty("matrix", out var mt))
            {
                var a = new float[16];
                int i = 0;
                foreach (var v in mt.EnumerateArray()) a[i++] = v.GetSingle();
                return new NM4(a[0], a[1], a[2], a[3], a[4], a[5], a[6], a[7], a[8], a[9], a[10], a[11], a[12], a[13], a[14], a[15]);
            }
            var t = Vec(node, "translation", 3, 0f);
            var r = Vec(node, "rotation", 4, 0f, 1f);
            var s = Vec(node, "scale", 3, 1f);
            return NM4.CreateScale(s[0], s[1], s[2]) * NM4.CreateFromQuaternion(new NQ(r[0], r[1], r[2], r[3])) * NM4.CreateTranslation(t[0], t[1], t[2]);
        }

        static float[] Vec(JsonElement e, string key, int n, float fill, float last = float.NaN)
        {
            var v = new float[n];
            for (int i = 0; i < n; i++) v[i] = fill;
            if (!float.IsNaN(last)) v[n - 1] = last;
            if (e.TryGetProperty(key, out var a))
            {
                int i = 0;
                foreach (var x in a.EnumerateArray()) if (i < n) v[i++] = x.GetSingle();
            }
            return v;
        }

        void Mesh(int index, NM4 world, string name, List<Part> parts)
        {
            var mesh = root.GetProperty("meshes")[index];
            NM4.Invert(world, out var inv);
            var normalM = NM4.Transpose(inv);
            bool mirrored = world.GetDeterminant() < 0;
            foreach (var prim in mesh.GetProperty("primitives").EnumerateArray())
            {
                if (prim.TryGetProperty("mode", out var mode) && mode.GetInt32() != 4) continue;
                var attrs = prim.GetProperty("attributes");
                if (!attrs.TryGetProperty("POSITION", out var posA)) continue;
                var p = new Part { Node = name };
                var raw = Floats(posA.GetInt32(), out int count, out int comps);
                p.Positions = new float[count * 3];
                for (int v = 0; v < count; v++)
                {
                    var w = NV3.Transform(new NV3(raw[v * comps], raw[v * comps + 1], raw[v * comps + 2]), world);
                    p.Positions[v * 3] = w.X; p.Positions[v * 3 + 1] = w.Y; p.Positions[v * 3 + 2] = -w.Z;
                }
                if (attrs.TryGetProperty("TEXCOORD_0", out var uvA))
                {
                    var uv = Floats(uvA.GetInt32(), out _, out int uc);
                    p.Uvs = new float[count * 2];
                    for (int v = 0; v < count; v++) { p.Uvs[v * 2] = uv[v * uc]; p.Uvs[v * 2 + 1] = 1f - uv[v * uc + 1]; } // glTF's v runs down
                }
                if (attrs.TryGetProperty("NORMAL", out var nA))
                {
                    var n = Floats(nA.GetInt32(), out _, out int nc);
                    p.Normals = new float[count * 3];
                    for (int v = 0; v < count; v++)
                    {
                        var w = NV3.Normalize(NV3.TransformNormal(new NV3(n[v * nc], n[v * nc + 1], n[v * nc + 2]), normalM));
                        p.Normals[v * 3] = w.X; p.Normals[v * 3 + 1] = w.Y; p.Normals[v * 3 + 2] = -w.Z;
                    }
                }
                int[] idx;
                if (prim.TryGetProperty("indices", out var iA)) idx = Ints(iA.GetInt32());
                else { idx = new int[count]; for (int i = 0; i < count; i++) idx[i] = i; }
                bool flip = !mirrored; // the axis change mirrors; a mirrored node mirrors back
                p.Triangles = new int[idx.Length - idx.Length % 3];
                for (int i = 0; i + 2 < idx.Length; i += 3)
                {
                    p.Triangles[i] = idx[i];
                    p.Triangles[i + 1] = flip ? idx[i + 2] : idx[i + 1];
                    p.Triangles[i + 2] = flip ? idx[i + 1] : idx[i + 2];
                }
                if (prim.TryGetProperty("material", out var mat)) Material(mat.GetInt32(), p);
                parts.Add(p);
            }
        }

        void Material(int index, Part p)
        {
            if (!root.TryGetProperty("materials", out var mats) || index >= mats.GetArrayLength()) return;
            var m = mats[index];
            if (m.TryGetProperty("name", out var mn) && mn.ValueKind == JsonValueKind.String) p.Material = mn.GetString();
            if (m.TryGetProperty("emissiveFactor", out _)) p.Emissive = Vec(m, "emissiveFactor", 3, 0f);
            if (!m.TryGetProperty("pbrMetallicRoughness", out var pbr)) return;
            if (pbr.TryGetProperty("baseColorFactor", out _)) p.Color = Vec(pbr, "baseColorFactor", 4, 1f);
            if (pbr.TryGetProperty("roughnessFactor", out var rf) && rf.ValueKind == JsonValueKind.Number) p.Roughness = rf.GetSingle();
            if (pbr.TryGetProperty("baseColorTexture", out var bt) && root.TryGetProperty("textures", out var texs))
            {
                var tex = texs[bt.GetProperty("index").GetInt32()];
                if (tex.TryGetProperty("source", out var src) && root.TryGetProperty("images", out var imgs))
                {
                    var img = imgs[src.GetInt32()];
                    if (img.TryGetProperty("bufferView", out var bv)) { p.Image = View(bv.GetInt32(), out _).ToArray(); p.ImageIndex = src.GetInt32(); }
                }
            }
        }

        ReadOnlySpan<byte> View(int index, out int stride)
        {
            var bv = root.GetProperty("bufferViews")[index];
            int off = bv.TryGetProperty("byteOffset", out var o) ? o.GetInt32() : 0;
            int len = bv.GetProperty("byteLength").GetInt32();
            stride = bv.TryGetProperty("byteStride", out var st) ? st.GetInt32() : 0;
            return new ReadOnlySpan<byte>(bin, off, len);
        }

        static int Comps(string type) => type switch { "SCALAR" => 1, "VEC2" => 2, "VEC3" => 3, "VEC4" => 4, _ => 1 };

        /// An accessor's values as floats: plain floats, or integers (normalized), stored interleaved or the packed way
        /// blender/quantize.py writes them ("layout": "planes", maybe "delta"), then scaled back ("qo"/"qs" extras).
        float[] Floats(int accessor, out int count, out int comps)
        {
            var a = root.GetProperty("accessors")[accessor];
            count = a.GetProperty("count").GetInt32();
            comps = Comps(a.GetProperty("type").GetString());
            int ct = a.GetProperty("componentType").GetInt32();
            bool norm = a.TryGetProperty("normalized", out var nz) && nz.GetBoolean();
            var outv = new float[count * comps];
            if (ct == 5126)
            {
                var view = View(a.GetProperty("bufferView").GetInt32(), out int stride);
                int off = a.TryGetProperty("byteOffset", out var o) ? o.GetInt32() : 0;
                if (stride == 0) stride = 4 * comps;
                for (int i = 0; i < count; i++)
                    for (int c = 0; c < comps; c++)
                        outv[i * comps + c] = BitConverter.ToSingle(view.Slice(off + i * stride + c * 4, 4));
                return outv;
            }
            var raw = Raw(a, count, comps, ct);
            float[] qo = null, qs = null;
            if (a.TryGetProperty("extras", out var ex) && ex.ValueKind == JsonValueKind.Object && ex.TryGetProperty("qs", out _))
            {
                qo = Vec(ex, "qo", comps, 0f);
                qs = Vec(ex, "qs", comps, 1f);
            }
            for (int i = 0; i < count; i++)
                for (int c = 0; c < comps; c++)
                {
                    int k = i * comps + c;
                    float v = raw[k];
                    if (norm)
                        v = ct switch
                        {
                            5122 => Math.Max(-1f, v / 32767f),
                            5123 => v / 65535f,
                            5121 => v / 255f,
                            5120 => Math.Max(-1f, v / 127f),
                            _ => v,
                        };
                    if (qs != null) v = v * qs[c] + qo[c];
                    outv[k] = v;
                }
            return outv;
        }

        int[] Ints(int accessor)
        {
            var a = root.GetProperty("accessors")[accessor];
            int count = a.GetProperty("count").GetInt32();
            int ct = a.GetProperty("componentType").GetInt32();
            return Raw(a, count, Comps(a.GetProperty("type").GetString()), ct);
        }

        /// The integers of an accessor (count * comps), interleaved or packed in planes (low bytes, high bytes),
        /// delta coded or not.
        int[] Raw(JsonElement a, int count, int comps, int ct)
        {
            int size = ct switch { 5125 => 4, 5123 => 2, 5122 => 2, _ => 1 };
            var view = View(a.GetProperty("bufferView").GetInt32(), out int stride);
            int off = a.TryGetProperty("byteOffset", out var o) ? o.GetInt32() : 0;
            bool planes = false, delta = false;
            if (a.TryGetProperty("extras", out var ex) && ex.ValueKind == JsonValueKind.Object)
            {
                planes = ex.TryGetProperty("layout", out var lay) && lay.ValueKind == JsonValueKind.String && lay.GetString() == "planes";
                delta = ex.TryGetProperty("delta", out var dl) && dl.ValueKind == JsonValueKind.True;
            }
            var outv = new int[count * comps];
            if (planes && size <= 2)
            {
                int p = off;
                for (int c = 0; c < comps; c++)
                {
                    if (size == 1)
                    {
                        for (int i = 0; i < count; i++) outv[i * comps + c] = ct == 5120 ? (sbyte)view[p + i] : view[p + i];
                        p += count;
                    }
                    else
                    {
                        int prev = 0;
                        for (int i = 0; i < count; i++)
                        {
                            int u = view[p + i] | (view[p + count + i] << 8);
                            if (delta) { u = (prev + u) & 0xFFFF; prev = u; }
                            outv[i * comps + c] = ct == 5122 ? (short)u : u;
                        }
                        p += 2 * count;
                    }
                }
                return outv;
            }
            if (stride == 0) stride = size * comps;
            for (int i = 0; i < count; i++)
                for (int c = 0; c < comps; c++)
                {
                    int b = off + i * stride + c * size;
                    outv[i * comps + c] = ct switch
                    {
                        5125 => (int)BitConverter.ToUInt32(view.Slice(b, 4)),
                        5123 => BitConverter.ToUInt16(view.Slice(b, 2)),
                        5122 => BitConverter.ToInt16(view.Slice(b, 2)),
                        5120 => (sbyte)view[b],
                        _ => view[b],
                    };
                }
            return outv;
        }
    }
}
