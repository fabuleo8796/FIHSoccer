using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using NV3 = System.Numerics.Vector3;
using Object = UnityEngine.Object;

namespace FIHSoccer;

/// On-screen bits during a match: the scoreboard (red score, clock, blue score) at the top, the big centre banner
/// (kickoff countdown, GOAL!, FIRE SHOT!, the final result), and team markers floating over every player on the pitch.
internal static class Hud
{
    static GameObject root;
    static CanvasGroup boardGroup, bannerGroup;
    static TextMeshProUGUI red, blue, clock, banner, sub;
    static RectTransform bannerRt;
    static float bannerUntil, bannerStart, countdownEnd;
    static bool built;

    static void Build()
    {
        if (built) return;
        built = true;
        Ui.Build();
        root = new GameObject("FIHSoccer HUD");
        Object.DontDestroyOnLoad(root);
        var canvas = root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 30010;
        var scaler = root.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 0.5f;

        // scoreboard: [ RED 0 ]  4:59  [ 0 BLUE ]
        var board = Ui.Node(root.transform, "Board");
        Ui.Anchor(board, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -28f), new Vector2(470f, 74f));
        Ui.Fill(board, Ui.rounded, Fx.C(0.04f, 0.05f, 0.08f, 0.82f));
        boardGroup = board.gameObject.AddComponent<CanvasGroup>();
        boardGroup.blocksRaycasts = false;
        var rb = Ui.At(board, "Red", 8f, 8f, 150f, 58f); Ui.Fill(rb, Ui.rounded, Arena.Red);
        red = Ui.Label(rb, "0", Ui.semiBold, 40f, Color.white, 0f, 0f, 150f, 58f, TextAlignmentOptions.Center);
        var bb = Ui.At(board, "Blue", 312f, 8f, 150f, 58f); Ui.Fill(bb, Ui.rounded, Arena.Blue);
        blue = Ui.Label(bb, "0", Ui.semiBold, 40f, Color.white, 0f, 0f, 150f, 58f, TextAlignmentOptions.Center);
        clock = Ui.Label(board, "5:00", Ui.semiBold, 34f, Color.white, 158f, 4f, 154f, 66f, TextAlignmentOptions.Center);

        // centre banner
        bannerRt = Ui.Node(root.transform, "Banner");
        Ui.Anchor(bannerRt, new Vector2(0.5f, 0.62f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(1400f, 220f));
        banner = Ui.Label(bannerRt, "", Ui.semiBold, 150f, Color.white, 0f, 0f, 1400f, 170f, TextAlignmentOptions.Center);
        banner.outlineWidth = 0.18f;
        banner.outlineColor = new Color32(10, 10, 20, 255);
        sub = Ui.Label(bannerRt, "", Ui.semiBold, 36f, Color.white, 0f, 165f, 1400f, 50f, TextAlignmentOptions.Center);
        bannerGroup = bannerRt.gameObject.AddComponent<CanvasGroup>();
        bannerGroup.blocksRaycasts = false;
        bannerGroup.alpha = 0f;
        boardGroup.alpha = 0f;
    }

    static void Show(string text, string subtitle, Color color, float seconds)
    {
        Build();
        banner.text = text;
        banner.color = color;
        sub.text = subtitle;
        bannerStart = Time.unscaledTime;
        bannerUntil = bannerStart + seconds;
        countdownEnd = 0f;
    }

    internal static void Countdown(float end) { Build(); countdownEnd = end; bannerUntil = end + 0.8f; bannerStart = Time.unscaledTime; sub.text = "KICKOFF"; }
    internal static void Flash(string text, Color c) { if (countdownEnd == 0f && Time.unscaledTime > bannerUntil - 0.2f) Show(text, "", c, 1.1f); }
    internal static void Goal(int team, bool ours) => Show("GOAL!", (team == 0 ? "RED" : "BLUE") + (ours ? " SCORES  ·  NICE ONE" : " SCORES"), team == 0 ? Arena.Red : Arena.Blue, 3f);

    internal static void Final(int r, int b)
    {
        string who = r == b ? "DRAW" : r > b ? "RED WINS" : "BLUE WINS";
        Show(who, $"{r}  -  {b}", r == b ? Color.white : r > b ? Arena.Red : Arena.Blue, 6f);
    }

    internal static void Tick()
    {
        if (!Match.Exists) { if (built) { boardGroup.alpha = 0f; bannerGroup.alpha = 0f; } return; }
        Build();
        boardGroup.alpha = 1f;
        red.text = Match.ScoreR.ToString();
        blue.text = Match.ScoreB.ToString();
        int t = (int)MathF.Ceiling(Match.TimeLeft);
        clock.text = $"{t / 60}:{t % 60:00}";
        clock.color = Match.TimeLeft < 30f && Match.Phase == Phase.Live ? Fx.C(1f, 0.4f, 0.35f) : Color.white;

        float now = Time.unscaledTime;
        if (countdownEnd > 0f)
        {
            float left = countdownEnd - now;
            banner.text = left > 0f ? ((int)MathF.Ceiling(left)).ToString() : "GO!";
            banner.color = left > 0f ? Color.white : Fx.C(0.24f, 1f, 0.48f);
            float frac = left > 0f ? left - MathF.Floor(left) : 1f - (now - countdownEnd);
            bannerRt.localScale = Vector3.one * (1f + 0.35f * MathF.Max(0f, frac - 0.5f));
            bannerGroup.alpha = left > -0.8f ? 1f : 0f;
            if (left < -0.8f) countdownEnd = 0f;
            return;
        }
        float k = now < bannerUntil ? 1f : 0f;
        if (k > 0f)
        {
            float age = now - bannerStart, rest = bannerUntil - now;
            float pop = age < 0.18f ? 1.5f - 0.5f * (age / 0.18f) : 1f;
            bannerRt.localScale = Vector3.one * pop;
            k = MathF.Min(1f, rest / 0.35f);
        }
        bannerGroup.alpha = k;
    }

    // ---------------------------------------------------------------- team markers over players

    static readonly Dictionary<int, GameObject> markers = new();
    static Material markerMat;
    static Mesh markerMesh;

    internal static void Markers(Camera cam)
    {
        var seen = new HashSet<int>();
        if (Match.Exists && cam != null)
        {
            foreach (var (name, team, joined, owner) in Match.Players())
            {
                if (!joined || owner < 0) continue;
                var p = Find(owner);
                if (p == null || !Match.Arena.OnPitch(Fx.N(p.transform.position))) continue;
                seen.Add(owner);
                if (!markers.TryGetValue(owner, out var m) || m == null) markers[owner] = m = MakeMarker();
                m.transform.position = p.transform.position + Vector3.up * 2.1f;
                m.transform.rotation = cam.transform.rotation;
                var mr = m.GetComponent<MeshRenderer>();
                Fx.Paint(mr.material, team == 0 ? Arena.Red : Arena.Blue);
            }
        }
        foreach (var key in new List<int>(markers.Keys))
            if (!seen.Contains(key)) { if (markers[key] != null) Object.Destroy(markers[key]); markers.Remove(key); }
    }

    static EHS.PlayerRef Find(int owner)
    {
        try
        {
            var me = EHS.PlayerRef.LocalPlayer;
            if (me != null && me.OwnerId == owner) return me;
            EHS.PlayerRef p = null;
            if (EHS.PlayerRef.TryGetConnectedPlayerByClientId(owner, out p) && p != null) return p;
        }
        catch { }
        return null;
    }

    /// A small down-pointing triangle with a ring, in the team colour.
    static GameObject MakeMarker()
    {
        markerMesh ??= TriangleMesh();
        markerMat ??= Fx.Unlit(Color.white);
        var go = new GameObject("FIHSoccer marker");
        Object.DontDestroyOnLoad(go);
        go.AddComponent<MeshFilter>().sharedMesh = markerMesh;
        var mr = go.AddComponent<MeshRenderer>();
        mr.material = markerMat;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return go;
    }

    static Mesh TriangleMesh()
    {
        var v = new List<NV3> { new(-0.28f, 0.2f, 0), new(0.28f, 0.2f, 0), new(0, -0.22f, 0), new(-0.28f, 0.2f, 0.001f), new(0.28f, 0.2f, 0.001f), new(0, -0.22f, 0.001f) };
        var n = new List<NV3> { -NV3.UnitZ, -NV3.UnitZ, -NV3.UnitZ, NV3.UnitZ, NV3.UnitZ, NV3.UnitZ };
        var u = new List<System.Numerics.Vector2> { new(0, 1), new(1, 1), new(0.5f, 0), new(0, 1), new(1, 1), new(0.5f, 0) };
        return Fx.MeshFrom("Marker", v, n, u, new List<int> { 0, 1, 2, 3, 5, 4 });
    }
}
