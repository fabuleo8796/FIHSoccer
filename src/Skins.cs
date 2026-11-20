using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace FIHSoccer;

/// The game's own looks for the CPU players: Muddy (the NPC's cover on Flippy's body, the default face, its flower hat),
/// borrowed from the running game's skin prefabs. Nothing is copied into the mod: the meshes and materials stay the
/// game's (toon shading and outlines included). Found the way FIH Blender Pack's copier finds them: each asset bundle
/// the game has loaded is read for its prefabs (asynchronously, one bundle at a time: the sync loaders can crash, kit
/// trap 19) until Skin_Cover_NPCMuddy, Skin_Face_Default and Skin_AccessoryHead_MuddyFlower turn up. Then the CPU
/// players are built from them; until then (or if they're not found) they're the crowd's phones.
internal static class GameSkins
{
    internal sealed class Piece
    {
        public Mesh Mesh;
        public Material[] Mats;
        public Matrix4x4 M; // in the skin's frame (the phone along +Z, centred)
        public bool Outline;
    }

    static readonly string[] wanted = { "Skin_Cover_NPCMuddy", "Skin_Face_Default", "Skin_AccessoryHead_MuddyFlower" };
    static readonly Dictionary<string, GameObject> found = new();
    static List<AssetBundle> bundles;
    static int index;
    static AssetBundleRequest req;
    static float startAt = -1f, giveUpAt;
    static bool done;
    static int tries;
    static List<Piece> muddy;
    internal static bool Failed;

    /// Muddy's pieces, or null while not found (or not wanted).
    internal static List<Piece> Muddy
    {
        get
        {
            if (muddy == null) return null;
            foreach (var p in muddy)
                if (p.Mesh == null)
                {
                    // the game let go of the skins bundle (a scene change): look again, with a fresh time limit
                    muddy = null; done = false; Failed = false; found.Clear(); startAt = -1f; req = null;
                    Plugin.Logger.LogInfo("CPU players: Muddy's look went away with a scene change, looking again");
                    return null;
                }
            return muddy;
        }
    }

    internal static bool Wanted => Plugin.BotLook.Value.Equals("Muddy", StringComparison.OrdinalIgnoreCase) && Plugin.TeamSize.Value > 0;

    /// Every frame (after the game has started): a little of the search.
    internal static void Tick()
    {
        if (done || Failed || !Wanted) return;
        float now = Time.unscaledTime;
        if (now < retryAt) return;
        try
        {
            if (startAt < 0f)
            {
                startAt = now;
                giveUpAt = now + 90f;
                bundles = new List<AssetBundle>();
                foreach (var b in Resources.FindObjectsOfTypeAll<AssetBundle>()) if (b != null) bundles.Add(b);
                index = 0;
                return;
            }
            if (now > giveUpAt) { Give("not found in time"); return; }
            if (req != null)
            {
                if (!req.isDone) return;
                var all = req.allAssets;
                req = null;
                if (all != null)
                    foreach (var o in all)
                    {
                        var go = o?.TryCast<GameObject>();
                        if (go == null) continue;
                        string name = go.name;
                        if (Array.IndexOf(wanted, name) >= 0 && !found.ContainsKey(name)) found[name] = go;
                    }
                index++;
                if (found.ContainsKey(wanted[0])) { Build(); return; }
            }
            if (index >= bundles.Count) { Give(found.ContainsKey(wanted[0]) ? "" : "Muddy isn't in the loaded skins"); return; }
            var bundle = bundles[index];
            if (bundle == null) { index++; return; }
            req = bundle.LoadAllAssetsAsync(Il2CppType.Of<GameObject>());
        }
        catch (Exception e) { req = null; index++; if (index > 200) Give(e.Message); }
    }

    static float retryAt;

    static void Give(string why)
    {
        if (found.ContainsKey(wanted[0])) { Build(); return; }
        // not now: try again in a while (the world may load the skins later), up to a few times
        if (++tries < 4) { startAt = -1f; retryAt = Time.unscaledTime + 20f; Plugin.Logger.LogInfo($"CPU players: Muddy's look not found yet ({why}), trying again soon"); return; }
        Failed = true;
        Plugin.Logger.LogWarning("CPU players: Muddy's look not found (" + why + "): they stay phones");
    }

    static void Build()
    {
        done = true;
        var list = new List<Piece>();
        foreach (var name in wanted)
            if (found.TryGetValue(name, out var prefab) && prefab != null) Extract(prefab, list);
        if (list.Count == 0) { Failed = true; Plugin.Logger.LogWarning("CPU players: Muddy's prefab has no meshes"); return; }
        muddy = list;
        tries = 0;
        Plugin.Logger.LogInfo($"CPU players: Muddy's look borrowed from the game ({list.Count} pieces from {found.Count} skins)");
    }

    /// The full-detail meshes of a skin (and their outline shells), with their place in the skin's frame.
    static void Extract(GameObject prefab, List<Piece> into)
    {
        var root = prefab.transform.worldToLocalMatrix;
        foreach (var r in prefab.GetComponentsInChildren<Renderer>(true))
        {
            if (r == null) continue;
            string n = r.gameObject.name;
            if (n.Contains("_LOD") && !n.Contains("_LOD0")) continue;
            Mesh mesh = null;
            var smr = r.TryCast<SkinnedMeshRenderer>();
            if (smr != null) mesh = smr.sharedMesh;
            else { var mf = r.GetComponent<MeshFilter>(); if (mf != null) mesh = mf.sharedMesh; }
            if (mesh == null) continue;
            var mats = r.sharedMaterials;
            var copy = new Material[mats != null ? mats.Length : 0];
            for (int i = 0; i < copy.Length; i++) copy[i] = mats[i];
            into.Add(new Piece { Mesh = mesh, Mats = copy, M = root * r.transform.localToWorldMatrix, Outline = n.Contains("Outline") });
        }
    }

    /// Muddy under parent, standing on its origin (feet), facing +Z, about height metres tall. False if not ready.
    internal static bool Dress(Transform parent, float height, List<GameObject> made)
    {
        var pieces = Muddy;
        if (pieces == null) return false;
        // the skin's frame has the phone along +Z: stood up, turned so its screen looks forward, scaled, on the ground
        var holder = new GameObject("Muddy");
        holder.transform.SetParent(parent, false);
        made.Add(holder);
        float minZ = float.MaxValue, maxZ = float.MinValue, screenY = 0f, bodyY = 0f;
        foreach (var p in pieces)
        {
            var b = p.Mesh.bounds;
            var c = p.M.MultiplyPoint3x4(b.center);
            var e = b.extents;
            for (int k = 0; k < 8; k++)
            {
                var corner = new Vector3 { x = b.center.x + ((k & 1) == 0 ? -e.x : e.x), y = b.center.y + ((k & 2) == 0 ? -e.y : e.y), z = b.center.z + ((k & 4) == 0 ? -e.z : e.z) };
                float z = p.M.MultiplyPoint3x4(corner).z;
                minZ = MathF.Min(minZ, z);
                maxZ = MathF.Max(maxZ, z);
            }
            string mn = p.Mesh.name ?? "";
            if (mn.Contains("Screen")) screenY = c.y;
            else if (mn.Contains("Front") || mn.Contains("Player")) bodyY = c.y;
        }
        float tall = MathF.Max(0.1f, maxZ - minZ);
        float s = height / tall;
        bool screenAtPlusY = screenY > bodyY;
        holder.transform.localRotation = Quaternion.Euler(0f, screenAtPlusY ? 180f : 0f, 0f) * Quaternion.Euler(-90f, 0f, 0f);
        holder.transform.localScale = Fx.V(s, s, s);
        holder.transform.localPosition = Fx.V(0f, -minZ * s, 0f);
        foreach (var p in pieces)
        {
            var go = new GameObject(p.Mesh.name);
            go.transform.SetParent(holder.transform, false);
            go.transform.localPosition = p.M.GetColumn(3);
            go.transform.localRotation = p.M.rotation;
            go.transform.localScale = p.M.lossyScale;
            go.AddComponent<MeshFilter>().sharedMesh = p.Mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterials = p.Mats;
            mr.shadowCastingMode = p.Outline ? ShadowCastingMode.Off : ShadowCastingMode.On;
            made.Add(go);
        }
        return true;
    }
}
