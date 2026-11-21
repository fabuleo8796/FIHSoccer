using System;
using System.Collections.Generic;
using System.IO;
using Il2CppInterop.Runtime;
using UnityEngine;
using Object = UnityEngine.Object;

namespace FIHSoccer;

/// Team kits: on the pitch every player keeps their charm, hat, cape, face and the rest, but the body skin (the cover)
/// becomes the red or the blue kit of their team: Fabuleo's own jersey (team_kit.png, made by tools/gen_kit.py) drawn
/// over that player's own cover, so the keypad and the screen frame stay theirs.
/// - Only looks: the game's saved skins are never touched; the cover comes back when the match ends or you leave.
/// - Each game dresses everyone it sees (you, and friends by their team), so there's nothing to send online.
internal static class TeamKit
{
    // team_kit.png: R = team colour, G = white, B = gold (R+G+B = brightness), A = 255 kit, 0 own skin, 128 keypad
    static byte[] layer;
    static int layerW, layerH;
    static bool layerFailed;
    static readonly Color32[] teamColour = { new(255, 41, 51, 255), new(38, 115, 255, 255) };

    sealed class Dressed { public Renderer R; public Material Original, Kit; public int Team; public Dictionary<string, Texture> Blocked; }

    static readonly string[] blockTextures = { "_MainTex", "_EmissiveTex", "_NormalTex" };
    static int[] blockIds; // the int versions: the string ones convert the name natively (kit trap 19)
    static MaterialPropertyBlock block;

    /// If the game's property block on this renderer sets the skin's textures, the kit's go on top (theirs kept).
    static Dictionary<string, Texture> Block(Renderer r, Material kit)
    {
        if (!r.HasPropertyBlock()) return null;
        block ??= new MaterialPropertyBlock();
        r.GetPropertyBlock(block);
        blockIds ??= Array.ConvertAll(blockTextures, Shader.PropertyToID);
        Dictionary<string, Texture> kept = null;
        for (int i = 0; i < blockIds.Length; i++)
        {
            int id = blockIds[i];
            if (!block.HasTexture(id)) continue;
            kept ??= new Dictionary<string, Texture>();
            kept[blockTextures[i]] = block.GetTexture(id);
            block.SetTexture(id, kit.GetTexture(id));
        }
        if (kept != null) r.SetPropertyBlock(block);
        return kept;
    }

    static void Unblock(Dressed d)
    {
        if (d.Blocked == null || d.R == null) return;
        block ??= new MaterialPropertyBlock();
        d.R.GetPropertyBlock(block);
        foreach (var kv in d.Blocked) if (kv.Value != null) block.SetTexture(Shader.PropertyToID(kv.Key), kv.Value);
        d.R.SetPropertyBlock(block);
    }

    static readonly Dictionary<IntPtr, Dressed> dressed = new();          // by renderer
    static readonly Dictionary<(IntPtr, int), Material> kits = new();     // by (original material, team)
    static readonly Dictionary<(IntPtr, int), Texture2D> textures = new(); // by (cover texture, team): one per skin
    static float next;

    internal static void Tick(float now)
    {
        if (now < next) return;
        next = now + 0.5f;
        var seen = new HashSet<IntPtr>();
        try
        {
            if (Plugin.TeamKits.Value && Match.Exists && !Training.Active && Load())
                foreach (var o in Object.FindObjectsOfType(Il2CppType.Of<EHS.Skins.PlayerSkins>()))
                {
                    var ps = o.TryCast<EHS.Skins.PlayerSkins>();
                    if (ps == null || ps.playerRef == null || ps.handlers == null) continue;
                    int team = TeamOf(ps.playerRef.OwnerId);
                    if (team < 0) continue;
                    foreach (var h in ps.handlers)
                    {
                        if (h == null || h.category != EHS.Skins.SkinCategory.Cover || h.instanceRef == null) continue;
                        foreach (var r in h.instanceRef.GetComponentsInChildren<Renderer>(true))
                            if (r != null && Dress(r, team)) seen.Add(r.Pointer);
                    }
                }
        }
        catch (Exception e) { Plugin.Logger.LogWarning("team kits: " + e.Message); }
        // everyone no longer on the pitch (or in a team) gets their own cover back
        var gone = new List<IntPtr>();
        foreach (var kv in dressed)
            if (!seen.Contains(kv.Key))
            {
                try
                {
                    if (kv.Value.R != null && kv.Value.R.sharedMaterial == kv.Value.Kit)
                    {
                        kv.Value.R.sharedMaterial = kv.Value.Original;
                        Unblock(kv.Value);
                    }
                }
                catch { }
                gone.Add(kv.Key);
            }
        foreach (var k in gone) dressed.Remove(k);
    }

    /// Which team a player is on: -1 if they're not in the match.
    static int TeamOf(int ownerId)
    {
        if (ownerId < 0) return -1;
        if (ownerId == Match.LocalOwnerId()) return Match.Joined ? Match.MyTeam : -1;
        foreach (var p in Match.Peers.Values)
            if (p.OwnerId == ownerId && p.Joined) return p.Team;
        return -1;
    }

    static bool Dress(Renderer r, int team)
    {
        var current = r.sharedMaterial;
        if (current == null) return false;
        dressed.TryGetValue(r.Pointer, out var d);
        if (d != null && current == d.Kit && d.Team == team) return true; // already
        // a team change keeps the original; a new cover (or the game put one back) is the original now
        var original = d != null && current == d.Kit ? d.Original : current;
        var kit = KitFor(original, team);
        if (kit == null) return false;
        r.sharedMaterial = kit;
        var blocked = Block(r, kit);
        dressed[r.Pointer] = new Dressed { R = r, Original = original, Kit = kit, Team = team, Blocked = d != null && current == d.Kit ? d.Blocked : blocked };
        return true;
    }

    static Material KitFor(Material original, int team)
    {
        var key = (original.Pointer, team);
        if (kits.TryGetValue(key, out var m) && m != null) return m;
        if (!original.HasProperty("_MainTex")) return null;
        var src = original.GetTexture("_MainTex");
        if (src == null) return null;
        var tkey = (src.Pointer, team);
        if (!textures.TryGetValue(tkey, out var tex) || tex == null)
        {
            tex = Compose(src, team);
            if (tex == null) return null;
            textures[tkey] = tex;
            Plugin.Logger.LogInfo($"team kits: {(team == 0 ? "red" : "blue")} kit made over {src.name} ({tex.width}x{tex.height})");
        }
        m = new Material(original) { name = original.name + " (FIH Soccer kit)", hideFlags = HideFlags.HideAndDontSave };
        m.SetTexture("_MainTex", tex);
        if (m.HasProperty("_EmissiveTex")) m.SetTexture("_EmissiveTex", Texture2D.blackTexture);
        if (m.HasProperty("_NormalTex")) m.SetTexture("_NormalTex", Texture2D.normalTexture);
        // the skin's own tint, metal and rim light would colour the kit (the playtester skin tints everything purple)
        if (m.HasProperty("_Tint")) m.SetColor("_Tint", Color.white);
        if (m.HasProperty("_Saturation")) m.SetFloat("_Saturation", 1f);
        if (m.HasProperty("_Value")) m.SetFloat("_Value", 1f);
        if (m.HasProperty("_MetallicStrength")) m.SetFloat("_MetallicStrength", 0f);
        if (m.HasProperty("_SmoothnessStrength")) m.SetFloat("_SmoothnessStrength", 0.55f);
        if (m.HasProperty("_FresnelStrength")) m.SetFloat("_FresnelStrength", Mathf.Min(original.GetFloat("_FresnelStrength"), 0.25f));
        kits[key] = m;
        return m;
    }

    static Texture2D Compose(Texture src, int team)
    {
        var t = TeamLook.Readable(src, 2048f);
        if (t == null) return null;
        int w = t.width, h = t.height;
        var px = t.GetPixels32();
        var tc = teamColour[team];
        for (int y = 0; y < h; y++)
        {
            int ly = y * layerH / h;
            for (int x = 0; x < w; x++)
            {
                int li = (ly * layerW + x * layerW / w) * 4;
                int a = layer[li + 3];
                if (a == 0) continue;
                int i = y * w + x;
                var o = px[i];
                float k;
                if (a == 128)
                {
                    // the keypad: the skin's dark key holes stay
                    if (o.r * 0.3f + o.g * 0.59f + o.b * 0.11f < 41f) continue;
                    k = 1f;
                }
                else k = a / 255f;
                int R = layer[li], G = layer[li + 1], B = layer[li + 2];
                float cr = (R * tc.r + G * 255f + B * 255f) / 255f;
                float cg = (R * tc.g + G * 255f + B * 199f) / 255f;
                float cb = (R * tc.b + G * 255f + B * 64f) / 255f;
                px[i] = new Color32(
                    (byte)Mathf.Clamp(o.r + (cr - o.r) * k, 0f, 255f),
                    (byte)Mathf.Clamp(o.g + (cg - o.g) * k, 0f, 255f),
                    (byte)Mathf.Clamp(o.b + (cb - o.b) * k, 0f, 255f), o.a);
            }
        }
        t.SetPixels32(px);
        t.Apply(true, true);
        t.name = "FIHSoccer kit " + team;
        return t;
    }

    static bool Load()
    {
        if (layer != null) return true;
        if (layerFailed) return false;
        try
        {
            using var s = typeof(TeamKit).Assembly.GetManifestResourceStream("team_kit.png");
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            layer = Picture.Decode(ms.ToArray(), out layerW, out layerH);
            return layer != null;
        }
        catch (Exception e)
        {
            layerFailed = true;
            Plugin.Logger.LogWarning("team kits: couldn't read the kit: " + e.Message);
            return false;
        }
    }

    internal static string Dump()
    {
        var me = EHS.PlayerRef.LocalPlayer;
        if (me == null) return "no player";
        var sb = new System.Text.StringBuilder();
        foreach (var r in me.GetComponentsInChildren<Renderer>(true))
        {
            if (r == null) continue;
            var m = r.sharedMaterial;
            string tex = m != null && m.HasProperty("_MainTex") && m.GetTexture("_MainTex") != null ? m.GetTexture("_MainTex").name : "-";
            sb.Append($" | {r.name} [{r.GetIl2CppType().Name}] on {r.enabled && r.gameObject.activeInHierarchy} mat {(m != null ? m.name : "-")} tex {tex}");
        }
        return sb.ToString();
    }
}
