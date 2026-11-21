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
    const float subSize = 36f;
    static RectTransform bannerRt;
    static float bannerUntil, bannerStart, countdownEnd;
    static bool built, finalPaused, finalDismissed;
    static int lastCount = -1;
    static RectTransform finalPanel, rematch;
    static TextMeshProUGUI waiting, leaveLabel;

    internal static bool Visible;
    static bool onTop;

    /// Trailer filming: the scoreboard, banners and training card over the trailer camera's picture (or back under).
    internal static void OnTop(bool on)
    {
        onTop = on;
        Build();
        root.GetComponent<Canvas>().sortingOrder = on ? 32730 : -5;
        Training.OnTop(on);
    }

    static void Build()
    {
        if (built) return;
        built = true;
        Ui.Build();
        root = new GameObject("FIHSoccer HUD");
        Object.DontDestroyOnLoad(root);
        var canvas = root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = -5; // under the game's own menus: pausing covers the scoreboard and banners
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

        // full time: REMATCH (the host) and LEAVE, under the result
        finalPanel = Ui.Node(root.transform, "Full time");
        Ui.Anchor(finalPanel, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -150f), new Vector2(540f, 64f));
        rematch = Ui.At(finalPanel, "Rematch", 0f, 0f, 260f, 64f);
        var rb2 = Ui.Fill(rematch, Ui.rounded, Ui.Accent, true);
        Ui.Label(rematch, "REMATCH", Ui.semiBold, 24f, Ui.AccentText, 0f, 0f, 260f, 64f, TextAlignmentOptions.Center).characterSpacing = 4f;
        Ui.Click(rematch.gameObject, rb2, Match.Restart);
        waiting = Ui.Label(finalPanel, "Waiting for the host…", Ui.medium, 20f, Ui.Dim, 0f, 0f, 260f, 64f, TextAlignmentOptions.Center);
        var leave = Ui.At(finalPanel, "Leave", 280f, 0f, 260f, 64f);
        var lb2 = Ui.Fill(leave, Ui.rounded, Fx.C(0.06f, 0.07f, 0.1f, 0.85f), true);
        leaveLabel = Ui.Label(leave, "LOBBY", Ui.semiBold, 24f, Color.white, 0f, 0f, 260f, 64f, TextAlignmentOptions.Center);
        leaveLabel.characterSpacing = 4f;
        // back to the 2D lobby on the home screen (the game's own Save & Exit; the lobby stays open there)
        Ui.Click(leave.gameObject, lb2, () => { finalDismissed = true; if (!Match.ExitToHome()) { Match.BackToLobby(); Menu.Open(); } });
        finalPanel.gameObject.SetActive(false);
    }

    internal static void ClearFinal()
    {
        bannerUntil = 0f;
        countdownEnd = 0f;
    }

    /// The full-time buttons need the mouse: free the cursor and pause the game's controls while they're up.
    static void FinalPanel()
    {
        bool show = Match.Exists && Match.Joined && Match.Phase == Phase.Over && !finalDismissed && !Menu.IsOpen;
        if (finalPanel.gameObject.activeSelf != show)
        {
            finalPanel.gameObject.SetActive(show);
            if (show) { leaveLabel.text = Net.CurrentLobby() != 0 ? "LOBBY" : "MENU"; StatsBoard(); }
            else if (statsPanel != null) { Object.Destroy(statsPanel.gameObject); statsPanel = null; finalPanel.anchoredPosition = new Vector2(0f, -150f); }
        }
        if (show && statsPanel != null) AnimateStats();
        if (show)
        {
            rematch.gameObject.SetActive(Match.IsHost);
            waiting.gameObject.SetActive(!Match.IsHost);
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            if (!finalPaused && !Menu.IsOpen) { finalPaused = true; GameControls.Pause(); }
        }
        else if (finalPaused) { finalPaused = false; if (!Menu.IsOpen) GameControls.Resume(); }
    }

    static void Show(string text, string subtitle, Color color, float seconds)
    {
        Build();
        banner.text = text;
        banner.color = color;
        banner.fontSize = 150f;
        sub.fontSize = subSize;
        sub.text = subtitle;
        bannerStart = Time.unscaledTime;
        bannerUntil = bannerStart + seconds;
        countdownEnd = 0f;
    }

    // ---------------------------------------------------------------- the stats board (full time)

    static RectTransform statsPanel;
    static float statsAt;
    static readonly List<(TextMeshProUGUI label, int value, float at)> counters = new();
    static readonly List<(CanvasGroup group, float at)> statRows = new();

    /// Everyone's saves, purple / fire / blue shots and goals, the MVP on top, under the result.
    static void StatsBoard()
    {
        if (statsPanel != null) Object.Destroy(statsPanel.gameObject);
        counters.Clear();
        statRows.Clear();
        var rows = MatchStats.Rows();
        int n = Math.Min(rows.Count, 8);
        if (n == 0) return;
        const float W = 960f, RowH = 46f;
        float h = 58f + n * RowH + 12f;
        statsAt = Time.unscaledTime;
        statsPanel = Ui.Node(root.transform, "Stats");
        Ui.Anchor(statsPanel, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 1f), new Vector2(0f, 6f), new Vector2(W, h));
        Ui.Fill(statsPanel, Ui.rounded, Fx.C(0.03f, 0.055f, 0.1f, 0.9f));
        string[] cols = { "SAVES", "PURPLE", "FIRE", "BLUE", "GOALS" };
        Color[] cc = { Fx.C(1f, 0.82f, 0.24f), Fx.C(0.75f, 0.4f, 1f), Fx.C(1f, 0.5f, 0.15f), Fx.C(0.35f, 0.65f, 1f), Ui.Accent };
        float x0 = 470f, dx = 98f;
        Ui.Label(statsPanel, "MATCH STATS", Ui.semiBold, 16f, Ui.Dim, 30f, 16f, 300f, 28f).characterSpacing = 5f;
        for (int c = 0; c < cols.Length; c++)
            Ui.Label(statsPanel, cols[c], Ui.semiBold, 14f, cc[c], x0 + c * dx, 16f, dx, 28f, TextAlignmentOptions.Center).characterSpacing = 2f;
        for (int i = 0; i < n; i++)
        {
            var l = rows[i];
            float at = statsAt + 0.5f + i * 0.2f;
            var row = Ui.At(statsPanel, "Row", 14f, 54f + i * RowH, W - 28f, RowH - 4f);
            bool mvp = i == 0 && l.Score > 0;
            Ui.Fill(row, Ui.rounded, mvp ? Fx.C(1f, 0.82f, 0.24f, 0.14f) : Fx.C(1f, 1f, 1f, i % 2 == 0 ? 0.05f : 0.02f));
            var g = row.gameObject.AddComponent<CanvasGroup>();
            g.alpha = 0f;
            statRows.Add((g, at));
            Ui.Fill(Ui.At(row, "Team", 14f, 13f, 16f, 16f), Ui.circle, l.Team == 0 ? Arena.Red : Arena.Blue);
            var name = Ui.Label(row, l.Name + (!l.Cpu && l.Id == Match.Me ? "  <color=#ffffff80>(you)</color>" : ""), Ui.semiBold, 20f, Color.white, 42f, 0f, 330f, RowH - 4f);
            name.richText = true;
            name.overflowMode = TextOverflowModes.Ellipsis;
            if (mvp)
            {
                var tag = Ui.At(row, "MVP", 372f, 9f, 64f, 24f);
                Ui.Fill(tag, Ui.rounded, Fx.C(1f, 0.82f, 0.24f));
                Ui.Label(tag, "MVP", Ui.semiBold, 14f, Fx.C(0.15f, 0.1f, 0f), 0f, 0f, 64f, 24f, TextAlignmentOptions.Center).characterSpacing = 2f;
            }
            int[] v = { l.Saves, l.Purple, l.Fire, l.Blue, l.Goals };
            for (int c = 0; c < v.Length; c++)
            {
                var t = Ui.Label(row, "0", Ui.semiBold, 24f, v[c] > 0 ? Color.white : Fx.C(1f, 1f, 1f, 0.3f), x0 - 14f + c * dx, 0f, dx, RowH - 4f, TextAlignmentOptions.Center);
                counters.Add((t, v[c], at + 0.15f + c * 0.06f));
            }
        }
        finalPanel.anchoredPosition = new Vector2(0f, 6f - h - 56f);
        Sfx.Play("wipe", 0.3f);
    }

    static void AnimateStats()
    {
        float now = Time.unscaledTime;
        foreach (var (g, at) in statRows) g.alpha = Mathf.Clamp01((now - at) / 0.25f);
        foreach (var (label, value, at) in counters)
        {
            int shown = (int)MathF.Round(value * Mathf.Clamp01((now - at) / 0.6f));
            string s = shown.ToString();
            if (label.text != s) label.text = s;
        }
    }

    static bool NearPitch()
    {
        try
        {
            var me = EHS.PlayerRef.LocalPlayer;
            return me != null && Match.Arena != null && Match.Arena.OnPitch(Fx.N(me.transform.position));
        }
        catch { return false; }
    }

    internal static void Countdown(float end) { Build(); countdownEnd = end; bannerUntil = end + 0.8f; bannerStart = Time.unscaledTime; sub.text = "KICKOFF"; lastCount = -1; }
    internal static void Flash(string text, Color c) { if (countdownEnd == 0f && Time.unscaledTime > bannerUntil - 0.2f) Show(text, "", c, 1.1f); }
    internal static void Goal(int team, bool ours) => Show("GOAL!", (team == 0 ? "RED" : "BLUE") + (ours ? " SCORES  ·  NICE ONE" : " SCORES"), team == 0 ? Arena.Red : Arena.Blue, 3f);

    /// A big call-out (WHAT A SAVE!) with who did it, unless a countdown or a goal banner is up.
    internal static void Callout(string text, string who, Color c)
    {
        if (countdownEnd != 0f || Time.unscaledTime < bannerUntil - 0.3f) return;
        Show(text, who, c, 1.6f);
        // smaller than a goal: a call-out, not the main event
        banner.fontSize = 84f;
        sub.fontSize = subSize * 0.8f;
    }

    internal static void Final(int r, int b)
    {
        finalDismissed = false;
        string who = r == b ? "DRAW" : r > b ? "RED WINS" : "BLUE WINS";
        Show(who, $"{r}  -  {b}", r == b ? Color.white : r > b ? Arena.Red : Arena.Blue, 30f);
    }

    internal static void Tick()
    {
        bool show = Match.Exists && (Match.Joined || NearPitch());
        Visible = show;
        if (!show) { if (built) { boardGroup.alpha = 0f; bannerGroup.alpha = 0f; FinalPanel(); } return; }
        Build();
        FinalPanel();
        boardGroup.alpha = 1f;
        red.text = Match.ScoreR.ToString();
        blue.text = Match.ScoreB.ToString();
        int t = (int)MathF.Ceiling(Match.TimeLeft);
        clock.text = Match.Phase == Phase.Warmup ? "LOBBY" : $"{t / 60}:{t % 60:00}";
        clock.color = Match.TimeLeft < 30f && Match.Phase == Phase.Live ? Fx.C(1f, 0.4f, 0.35f) : Color.white;

        float now = Time.unscaledTime;
        if (countdownEnd > 0f)
        {
            float left = countdownEnd - now;
            banner.text = left > 0f ? ((int)MathF.Ceiling(left)).ToString() : "GO!";
            int count = left > 0f ? (int)MathF.Ceiling(left) : 0;
            if (count != lastCount)
            {
                lastCount = count;
                if (count > 0) Sfx.Play("beep", 0.7f);
                else { Sfx.Play("go", 0.8f); Sfx.Play("whistle", 0.7f); }
            }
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
        int mine = -2;
        try { var lp = EHS.PlayerRef.LocalPlayer; if (lp != null) mine = lp.OwnerId; } catch { }
        if (Match.Exists && cam != null)
        {
            foreach (var (name, team, joined, owner) in Match.Players())
            {
                if (!joined || owner < 0 || owner == mine) continue; // gems mark the others, not you
                var p = Find(owner);
                if (p == null || !Match.Arena.OnPitch(Fx.N(p.transform.position))) continue;
                seen.Add(owner);
                if (!markers.TryGetValue(owner, out var m) || m == null) markers[owner] = m = MakeMarker();
                float t = Time.time;
                m.transform.position = p.transform.position + Vector3.up * (2.1f + 0.08f * MathF.Sin(t * 3f + owner));
                m.transform.rotation = Quaternion.Euler(0f, (t * 120f + owner * 40f) % 360f, 0f);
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

    /// The gem modeled in Blender, pointing down, spinning, in the team colour.
    static GameObject MakeMarker()
    {
        markerMesh ??= Models.MeshOf(Models.Get("marker")[0]);
        markerMat ??= Fx.Lit(Color.white, null, 0.8f);
        var go = new GameObject("FIHSoccer marker");
        Object.DontDestroyOnLoad(go);
        go.AddComponent<MeshFilter>().sharedMesh = markerMesh;
        var mr = go.AddComponent<MeshRenderer>();
        mr.material = markerMat;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return go;
    }
}
