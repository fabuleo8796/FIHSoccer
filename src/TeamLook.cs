using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace FIHSoccer;

/// Muddy in the team colours (Bots / TeamColours): a red Muddy and a blue Muddy. His own textures and colours are
/// copied once per team with his main colour (purple, found from the texture itself) turned to the team's red or
/// blue; everything else (his screen, his face, the dark outline) keeps its colours. The copies are made once, when
/// Muddy is found in the world, and shared by every CPU player of that team.
internal static class TeamLook
{
    static readonly Dictionary<(IntPtr, int), Material> mats = new();
    static readonly Dictionary<(IntPtr, int), Texture> texs = new();
    static float mainHue = -1f;
    static bool failed;

    static float TeamHue(int team)
    {
        ToHsv(team == 0 ? Arena.Red : Arena.Blue, out float h, out _, out _);
        return h;
    }

    /// Once, on the template: find Muddy's main colour and make both teams' materials.
    internal static void Prepare(GameObject template)
    {
        mats.Clear();
        texs.Clear();
        mainHue = -1f;
        if (!Plugin.TeamColours.Value || template == null) return;
        try
        {
            var renderers = template.GetComponentsInChildren<Renderer>(true);
            mainHue = MainHue(renderers);
            if (mainHue < 0f) { Plugin.Logger.LogInfo("team colours: Muddy has no main colour to change"); return; }
            int made = 0;
            foreach (var r in renderers)
                foreach (var m in r.sharedMaterials)
                    for (int team = 0; team < 2; team++)
                        if (For(m, team) != m) made++;
            Plugin.Logger.LogInfo($"team colours: Muddy's main colour is at {mainHue * 360f:0} deg; {made / 2} materials and {texs.Count / 2} textures copied for a red Muddy ({TeamHue(0) * 360f:0} deg) and a blue one ({TeamHue(1) * 360f:0} deg)");
        }
        catch (Exception e)
        {
            failed = true;
            Plugin.Logger.LogWarning("team colours: " + e.Message + " (Muddy keeps his own colours, the gem shows the team)");
        }
    }

    /// A CPU player's copy of Muddy in its team's colours.
    internal static void Apply(GameObject root, int team)
    {
        if (failed || mainHue < 0f || root == null || !Plugin.TeamColours.Value) return;
        try
        {
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                var list = r.sharedMaterials;
                bool changed = false;
                for (int i = 0; i < list.Length; i++)
                {
                    var t = For(list[i], team);
                    if (t != null && t != list[i]) { list[i] = t; changed = true; }
                }
                if (changed) r.sharedMaterials = list;
            }
        }
        catch (Exception e) { failed = true; Plugin.Logger.LogWarning("team colours: " + e.Message); }
    }

    static Material For(Material m, int team)
    {
        if (m == null || m.shader == null) return m;
        var key = (m.Pointer, team);
        if (mats.TryGetValue(key, out var done)) return done ?? m;
        Material copy = null;
        var sh = m.shader;
        float to = TeamHue(team);
        int n = sh.GetPropertyCount();
        for (int i = 0; i < n; i++)
        {
            var type = sh.GetPropertyType(i);
            int id = sh.GetPropertyNameId(i);
            string name = sh.GetPropertyName(i).ToLowerInvariant();
            if (type == ShaderPropertyType.Color)
            {
                var c = m.GetColor(id);
                var nc = Shift(c, to, out bool moved);
                if (!moved) continue;
                copy ??= NewCopy(m, team);
                copy.SetColor(id, nc);
            }
            else if (type == ShaderPropertyType.Texture)
            {
                if (name.Contains("normal") || name.Contains("bump") || name.Contains("height")) continue;
                var tex = m.GetTexture(id);
                if (tex == null) continue;
                var shifted = Recolored(tex, team, to);
                if (shifted == null) continue;
                copy ??= NewCopy(m, team);
                copy.SetTexture(id, shifted);
            }
        }
        mats[key] = copy;
        return copy ?? m;
    }

    static Material NewCopy(Material m, int team)
    {
        var c = new Material(m) { name = m.name + (team == 0 ? " (red team)" : " (blue team)") };
        c.hideFlags = HideFlags.HideAndDontSave;
        return c;
    }

    /// The texture with Muddy's main colour turned to the team's (null when it has none of that colour).
    static Texture Recolored(Texture src, int team, float to)
    {
        var key = (src.Pointer, team);
        if (texs.TryGetValue(key, out var done)) return done;
        texs[key] = null;
        var t = Readable(src);
        if (t == null) return null;
        var px = t.GetPixels32();
        int moved = 0, count = px.Length;
        for (int i = 0; i < count; i++)
        {
            var p = px[i];
            var c = new Color(p.r / 255f, p.g / 255f, p.b / 255f, p.a / 255f);
            var nc = Shift(c, to, out bool m);
            if (!m) continue;
            moved++;
            px[i] = new Color32((byte)(Mathf.Clamp01(nc.r) * 255f), (byte)(Mathf.Clamp01(nc.g) * 255f), (byte)(Mathf.Clamp01(nc.b) * 255f), p.a);
        }
        if (moved < count / 200) { Object.Destroy(t); return null; } // hardly any of his colour in it: keep the original
        t.SetPixels32(px);
        t.Apply(true, true);
        t.name = src.name + (team == 0 ? " (red team)" : " (blue team)");
        texs[key] = t;
        return t;
    }

    /// A CPU-readable copy of a texture (the game's aren't): drawn into a render texture and read back once.
    internal static Texture2D Readable(Texture src, float max = 1024f)
    {
        if (src.dimension != TextureDimension.Tex2D) return null;
        int w = src.width, h = src.height;
        float k = Mathf.Min(1f, max / Mathf.Max(w, h)); // at most 1024 by default: plenty for a 1.5 m CPU player
        w = Mathf.Max(4, (int)(w * k)); h = Mathf.Max(4, (int)(h * k));
        var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        var was = RenderTexture.active;
        try
        {
            Graphics.Blit(src, rt);
            RenderTexture.active = rt;
            var t = new Texture2D(w, h, TextureFormat.RGBA32, true, false);
            t.hideFlags = HideFlags.HideAndDontSave;
            t.wrapMode = src.wrapMode;
            t.filterMode = FilterMode.Bilinear;
            t.anisoLevel = 4;
            t.ReadPixels(new Rect(0f, 0f, w, h), 0, 0, false);
            t.Apply(false, false);
            return t;
        }
        finally
        {
            RenderTexture.active = was;
            RenderTexture.ReleaseTemporary(rt);
        }
    }

    /// Muddy's main colour: the most common saturated hue in his textures and colours.
    static float MainHue(Il2CppArrayBase<Renderer> renderers)
    {
        var bins = new float[36];
        foreach (var r in renderers)
            foreach (var m in r.sharedMaterials)
            {
                if (m == null || m.shader == null) continue;
                var sh = m.shader;
                for (int i = 0; i < sh.GetPropertyCount(); i++)
                {
                    int id = sh.GetPropertyNameId(i);
                    var type = sh.GetPropertyType(i);
                    string name = sh.GetPropertyName(i).ToLowerInvariant();
                    if (type == ShaderPropertyType.Color) Vote(bins, m.GetColor(id), 400f);
                    else if (type == ShaderPropertyType.Texture && !name.Contains("normal") && !name.Contains("bump"))
                    {
                        var tex = m.GetTexture(id);
                        if (tex == null) continue;
                        var t = Readable(tex);
                        if (t == null) continue;
                        var px = t.GetPixels32();
                        for (int p = 0; p < px.Length; p += 7) { var c = px[p]; Vote(bins, new Color(c.r / 255f, c.g / 255f, c.b / 255f), 1f); }
                        Object.Destroy(t);
                    }
                }
            }
        int best = -1;
        float most = 0f;
        for (int b = 0; b < 36; b++)
        {
            float v = bins[b] + 0.5f * (bins[(b + 35) % 36] + bins[(b + 1) % 36]);
            if (v > most) { most = v; best = b; }
        }
        return best < 0 || most < 50f ? -1f : (best + 0.5f) / 36f;
    }

    static void Vote(float[] bins, Color c, float weight)
    {
        ToHsv(c, out float h, out float s, out float v);
        if (s < 0.25f || v < 0.15f) return;
        bins[Math.Clamp((int)(h * 36f), 0, 35)] += weight * s * v;
    }

    /// Near Muddy's main hue and colourful enough: turned to the team's hue (keeping the little hue differences, so
    /// his shading stays), a touch more saturated.
    static Color Shift(Color c, float to, out bool moved)
    {
        moved = false;
        ToHsv(c, out float h, out float s, out float v);
        if (s < 0.16f || v < 0.06f) return c;
        float d = h - mainHue;
        if (d > 0.5f) d -= 1f;
        if (d < -0.5f) d += 1f;
        if (Math.Abs(d) > 0.13f) return c;
        moved = true;
        float nh = to + d * 0.5f;
        nh -= MathF.Floor(nh);
        var o = FromHsv(nh, Math.Min(1f, s * 1.12f), v);
        o.a = c.a;
        return o;
    }

    static void ToHsv(Color c, out float h, out float s, out float v)
    {
        float max = Math.Max(c.r, Math.Max(c.g, c.b)), min = Math.Min(c.r, Math.Min(c.g, c.b)), d = max - min;
        v = max;
        s = max > 1e-5f ? d / max : 0f;
        if (d < 1e-5f) { h = 0f; return; }
        if (max == c.r) h = (c.g - c.b) / d / 6f;
        else if (max == c.g) h = ((c.b - c.r) / d + 2f) / 6f;
        else h = ((c.r - c.g) / d + 4f) / 6f;
        if (h < 0f) h += 1f;
    }

    static Color FromHsv(float h, float s, float v)
    {
        float i = MathF.Floor(h * 6f), f = h * 6f - i;
        float p = v * (1f - s), q = v * (1f - f * s), t = v * (1f - (1f - f) * s);
        return ((int)i % 6) switch
        {
            0 => new Color(v, t, p),
            1 => new Color(q, v, p),
            2 => new Color(p, v, t),
            3 => new Color(p, q, v),
            4 => new Color(t, p, v),
            _ => new Color(v, p, q),
        };
    }
}
