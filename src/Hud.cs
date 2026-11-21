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
        Ui.Click(leave.gameObject, lb2, () => { finalDismissed = true; Match.BackToLobby(); Menu.Open(); }); // stays at the stadium: the menu has the way back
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
            if (show) leaveLabel.text = Net.CurrentLobby() != 0 ? "LOBBY" : "MENU";
        }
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
        sub.text = subtitle;
        bannerStart = Time.unscaledTime;
        bannerUntil = bannerStart + seconds;
        countdownEnd = 0f;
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
