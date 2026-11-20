using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using UnityEngine;
using Object = UnityEngine.Object;

namespace FIHSoccer;

/// The Muddy NPC itself (not its skin): found in the loaded world (the NPCs carry EHS.Interactables.InteractableNpc),
/// copied once while its copy sits under an inactive parent (so none of its scripts ever start), stripped down to its
/// meshes, renderers and animator, and kept as a template; each CPU player gets its own copy of that, sized to Flippy
/// and standing on the grass. Looked for every few seconds in the world until found; made again when a scene change
/// takes the NPC's meshes away. The skin (GameSkins) is only the fallback.
internal static class NpcModel
{
    static GameObject holder, template;
    static float height = 1f, bottom;
    static float nextLook;
    static bool listed;
    internal static string Found = "";

    internal static bool Ready
    {
        get
        {
            if (template == null) return false;
            foreach (var mf in template.GetComponentsInChildren<MeshFilter>(true)) if (mf != null && mf.sharedMesh == null) { Drop(); return false; }
            foreach (var sr in template.GetComponentsInChildren<SkinnedMeshRenderer>(true)) if (sr != null && sr.sharedMesh == null) { Drop(); return false; }
            return true;
        }
    }

    static void Drop()
    {
        if (holder != null) Object.Destroy(holder);
        holder = null; template = null;
        Plugin.Logger.LogInfo("CPU players: the Muddy NPC copy went away with a scene change, looking again");
    }

    /// Every frame: in the world, look for Muddy every few seconds until there's a template.
    internal static void Tick()
    {
        if (template != null || !Plugin.BotLook.Value.Equals("Muddy", StringComparison.OrdinalIgnoreCase)) return;
        if (Time.unscaledTime < nextLook) return;
        nextLook = Time.unscaledTime + 5f;
        if (EHS.PlayerRef.LocalPlayer == null) return; // the NPCs live in the world
        var npcs = Resources.FindObjectsOfTypeAll(Il2CppType.Of<EHS.Interactables.InteractableNpc>());
        if (npcs == null) return;
        var names = new List<string>();
        Transform best = null;
        foreach (var o in npcs)
        {
            var c = o?.TryCast<Component>();
            if (c == null) continue;
            var root = Root(c.transform);
            string path = Path(root);
            names.Add(path);
            if (path.IndexOf("muddy", StringComparison.OrdinalIgnoreCase) >= 0 && (best == null || (best.parent == null && root.parent != null))) best = root;
        }
        if (!listed && names.Count > 0) { listed = true; Plugin.Logger.LogInfo($"NPCs in the world ({names.Count}): {string.Join(" | ", names)}"); }
        if (best != null) Make(best);
    }

    internal static string List()
    {
        var npcs = Resources.FindObjectsOfTypeAll(Il2CppType.Of<EHS.Interactables.InteractableNpc>());
        if (npcs == null || npcs.Length == 0) return "no NPCs";
        var sb = new System.Text.StringBuilder();
        foreach (var o in npcs)
        {
            var c = o?.TryCast<Component>();
            if (c == null) continue;
            var root = Root(c.transform);
            int r = root.GetComponentsInChildren<Renderer>(true).Length;
            sb.Append($"{Path(root)} ({r} renderers, active {root.gameObject.activeInHierarchy}); ");
        }
        return sb.ToString() + (template != null ? " | template: " + Found : "");
    }

    /// The NPC's own object (InteractableNPC_Muddy): its parents are spawn-area containers with every NPC in them.
    static Transform Root(Transform t) => t;

    static string Path(Transform t)
    {
        string s = t.name;
        for (var p = t.parent; p != null && s.Length < 160; p = p.parent) s = p.name + "/" + s;
        return s;
    }

    static readonly string[] keep = { "Transform", "MeshFilter", "MeshRenderer", "SkinnedMeshRenderer", "Animator" };

    static void Make(Transform npc)
    {
        try
        {
            holder = new GameObject("FIHSoccer Muddy template");
            Object.DontDestroyOnLoad(holder);
            holder.SetActive(false); // the copy never wakes up: its scripts never run
            var clone = Object.Instantiate(npc.gameObject, holder.transform);
            clone.transform.localPosition = Vector3.zero;
            clone.transform.localRotation = Quaternion.identity;
            clone.transform.localScale = npc.lossyScale;
            int removed = 0;
            for (int pass = 0; pass < 3; pass++)
                foreach (var c in clone.GetComponentsInChildren<Component>(true))
                {
                    if (c == null) continue;
                    string type = c.GetIl2CppType().Name;
                    if (Array.IndexOf(keep, type) >= 0) continue;
                    try { Object.DestroyImmediate(c); removed++; } catch { }
                }
            int hidden = 0;
            foreach (var r in clone.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;
                bool shown = r.enabled;
                for (var t = r.transform; t != null && t != clone.transform.parent; t = t.parent) if (!t.gameObject.activeSelf && t != clone.transform) { shown = false; break; }
                // only the detailed model: the game's level-of-detail switch was stripped, so the far ones (LOD1, LOD2) go
                string rn = r.name ?? "";
                if (rn.Contains("_LOD") && !rn.Contains("_LOD0")) shown = false;
                if (!shown) { Object.DestroyImmediate(r.gameObject); hidden++; }
            }
            var anim = clone.GetComponentInChildren<Animator>(true);
            if (anim != null) { anim.applyRootMotion = false; anim.cullingMode = AnimatorCullingMode.AlwaysAnimate; }
            // its size, from the meshes (the copy is inactive: no renderer bounds)
            float minY = float.MaxValue, maxY = float.MinValue;
            var toRoot = clone.transform.worldToLocalMatrix;
            void Measure(Mesh m, Transform t)
            {
                if (m == null) return;
                var b = m.bounds;
                var M = toRoot * t.localToWorldMatrix;
                for (int k = 0; k < 8; k++)
                {
                    var corner = new Vector3
                    {
                        x = b.center.x + ((k & 1) == 0 ? -b.extents.x : b.extents.x),
                        y = b.center.y + ((k & 2) == 0 ? -b.extents.y : b.extents.y),
                        z = b.center.z + ((k & 4) == 0 ? -b.extents.z : b.extents.z),
                    };
                    float y = M.MultiplyPoint3x4(corner).y;
                    minY = MathF.Min(minY, y);
                    maxY = MathF.Max(maxY, y);
                }
            }
            foreach (var mf in clone.GetComponentsInChildren<MeshFilter>(true)) Measure(mf.sharedMesh, mf.transform);
            foreach (var sr in clone.GetComponentsInChildren<SkinnedMeshRenderer>(true)) Measure(sr.sharedMesh, sr.transform);
            if (minY > maxY) throw new Exception("no meshes");
            height = MathF.Max(0.05f, maxY - minY);
            bottom = minY;
            template = clone;
            Found = Path(npc);
            Plugin.Logger.LogInfo($"CPU players: the Muddy NPC copied from the world ({Found}: {clone.GetComponentsInChildren<Renderer>(true).Length} renderers, {hidden} hidden parts and {removed} scripts removed, {height:0.00} m tall{(anim != null ? ", animated" : "")})");
            Plugin.Logger.LogInfo("Muddy's parts: " + Parts());
            TeamLook.Prepare(clone); // the red and the blue Muddy, made once
        }
        catch (Exception e)
        {
            Plugin.Logger.LogWarning("CPU players: couldn't copy the Muddy NPC: " + e.Message);
            if (holder != null) Object.Destroy(holder);
            holder = null; template = null;
        }
    }

    /// Every part of the template: its path, mesh and height range (for tuning; the "npcparts" test command).
    internal static string Parts()
    {
        if (template == null) return "no template";
        var sb = new System.Text.StringBuilder();
        var toRoot = template.transform.worldToLocalMatrix;
        foreach (var r in template.GetComponentsInChildren<Renderer>(true))
        {
            Mesh m = null;
            var smr = r.TryCast<SkinnedMeshRenderer>();
            if (smr != null) m = smr.sharedMesh; else { var mf = r.GetComponent<MeshFilter>(); if (mf != null) m = mf.sharedMesh; }
            string rel = r.name;
            for (var t = r.transform.parent; t != null && t != template.transform; t = t.parent) rel = t.name + "/" + rel;
            if (m == null) { sb.Append($"{rel} (no mesh); "); continue; }
            var b = m.bounds;
            var M = toRoot * r.transform.localToWorldMatrix;
            float lo = float.MaxValue, hi = float.MinValue;
            for (int k = 0; k < 8; k++)
            {
                var corner = new Vector3 { x = b.center.x + ((k & 1) == 0 ? -b.extents.x : b.extents.x), y = b.center.y + ((k & 2) == 0 ? -b.extents.y : b.extents.y), z = b.center.z + ((k & 4) == 0 ? -b.extents.z : b.extents.z) };
                float y = M.MultiplyPoint3x4(corner).y;
                lo = MathF.Min(lo, y); hi = MathF.Max(hi, y);
            }
            sb.Append($"{rel} [{m.name}] y {lo:0.00}..{hi:0.00}; ");
        }
        return sb.ToString();
    }

    /// A copy of Muddy under parent, standing on its origin, facing +Z, height metres tall. False if not ready.
    internal static bool Dress(Transform parent, float targetHeight, List<GameObject> made)
    {
        if (!Ready) return false;
        var go = Object.Instantiate(template, parent);
        float s = targetHeight / height;
        go.transform.localRotation = Quaternion.identity;
        go.transform.localScale = template.transform.localScale * s;
        go.transform.localPosition = Fx.V(0f, -bottom * s, 0f);
        go.SetActive(true);
        made.Add(go);
        return true;
    }
}
