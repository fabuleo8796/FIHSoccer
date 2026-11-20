using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace FIHSoccer;

/// The soccer menu (X by default): start a match (length, ball size), join a team, back to the pitch, reset the ball, leave or
/// end the match, the double jump and fire switches, and who's playing. Glass panel on the left, Geist, accent green.
internal static class Menu
{
    static GameObject root;
    static RectTransform panel;
    static bool open, dirty = true;
    internal static bool IsOpen => open;

    internal static void Toggle()
    {
        open = !open;
        if (open)
        {
            Ui.Build();
            Ui.EnsureEventSystem();
            Rebuild();
            GameControls.Pause();
        }
        else GameControls.Resume();
        if (root != null) root.SetActive(open);
    }

    internal static void MarkDirty() => dirty = true;

    internal static void Tick()
    {
        if (!open) return;
        Cursor.lockState = CursorLockMode.None; // the game grabs the cursor back every frame (kit trap 6)
        Cursor.visible = true;
        if (dirty) Rebuild();
    }

    static void Rebuild()
    {
        dirty = false;
        if (root == null)
        {
            root = new GameObject("FIHSoccer Menu");
            Object.DontDestroyOnLoad(root);
            var canvas = root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 32600; // over other mods' overlays (splits, trainer)
            var scaler = root.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;
            root.AddComponent<GraphicRaycaster>();
        }
        if (panel != null) Object.Destroy(panel.gameObject);
        panel = Ui.Node(root.transform, "Panel");
        Ui.Anchor(panel, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(48f, 0f), new Vector2(440f, 700f));
        Ui.Fill(panel, Ui.rounded, Ui.Back, true);
        float y = 24f, x = 28f, w = 384f;

        // title: the logo colours split down the middle
        var title = Ui.Label(panel, "<color=#FF3348>FIH</color> <color=#33FF66>SOCCER</color>", Ui.semiBold, 34f, Color.white, x, y, w, 44f);
        title.richText = true;
        Ui.Label(panel, Ui.KeyName(Plugin.MenuKey.Value) + " closes", Ui.medium, 15f, Ui.Dim, x, y + 8f, w, 30f, TextAlignmentOptions.MidlineRight);
        y += 58f;

        if (!Match.Exists)
        {
            Ui.Label(panel, "Start a match up in the sky. Everyone in your lobby with FIH Soccer gets an invite.", Ui.medium, 16f, Ui.Ink, x, y, w, 44f).enableWordWrapping = true;
            y += 58f;
            Settings(ref y, x, w);
            Button("Start a match", x, y, w, 54f, Ui.Accent, Ui.AccentText, Match.Start);
            y += 66f;
            Button("Training: the basics", x, y, w, 46f, Ui.Glass, Color.white, Training.Start);
            y += 62f;
        }
        else
        {
            string host = Match.IsHost ? "your match" : $"{Net.Name(Match.Host)}'s match";
            string phase = Match.Phase switch { Phase.Kickoff => "kickoff", Phase.Live => "playing", Phase.Goal => "goal!", _ => "full time" };
            Ui.Label(panel, $"{host}  ·  {phase}", Ui.medium, 17f, Ui.Ink, x, y, w, 26f);
            y += 34f;
            if (!Match.Joined)
            {
                Button("Join RED", x, y, w / 2f - 6f, 54f, Arena.Red, Color.white, () => Match.Join(0));
                Button("Join BLUE", x + w / 2f + 6f, y, w / 2f - 6f, 54f, Arena.Blue, Color.white, () => Match.Join(1));
                y += 70f;
            }
            else
            {
                Ui.Section(panel, "YOUR TEAM", x, y, w); y += 26f;
                var team = new Ui.Segmented(panel, x, y, w, 44f, new[] { "RED", "BLUE" }, i => Match.SetTeam(i));
                team.Select(Match.MyTeam);
                y += 58f;
                Button("Back to the pitch", x, y, w / 2f - 6f, 46f, Ui.Glass, Color.white, Match.BackToPitch);
                Button("Leave match", x + w / 2f + 6f, y, w / 2f - 6f, 46f, Ui.Glass, Color.white, Match.Leave);
                y += 58f;
            }
            if (Training.Active)
            {
                Ui.Section(panel, "TRAINING", x, y, w); y += 26f;
                Button("Previous drill", x, y, w / 2f - 6f, 46f, Ui.Glass, Color.white, () => Training.Skip(-1));
                Button("Next drill", x + w / 2f + 6f, y, w / 2f - 6f, 46f, Ui.Accent, Ui.AccentText, () => Training.Skip(1));
                y += 58f;
                Button("Start again", x, y, w / 2f - 6f, 46f, Ui.Glass, Color.white, Training.Restart);
                Button("Play a match", x + w / 2f + 6f, y, w / 2f - 6f, 46f, Ui.Glass, Color.white, () => { Training.Stop(); Match.Restart(); });
                y += 60f;
            }
            else if (Match.IsHost)
            {
                Button("Restart match", x, y, w, 46f, Ui.Accent, Ui.AccentText, Match.Restart);
                y += 58f;
                Button("Reset ball", x, y, w / 2f - 6f, 46f, Ui.Glass, Color.white, Match.ResetBall);
                Button("End match", x + w / 2f + 6f, y, w / 2f - 6f, 46f, Fx.C(0.6f, 0.12f, 0.15f, 0.9f), Color.white, Match.End);
                y += 60f;
                Settings(ref y, x, w);
            }
        }

        Ui.Section(panel, "SWITCHES", x, y, w); y += 28f;
        SwitchRow("Double jump on the pitch", Plugin.DoubleJump, x, y, w); y += 40f;
        SwitchRow("Fire on fast balls", Plugin.Fire, x, y, w); y += 50f;

        Ui.Section(panel, "GRAPHICS (ONLY YOUR GAME)", x, y, w); y += 28f;
        SwitchRow("Cloth nets (next pitch)", Plugin.ClothNets, x, y, w); y += 40f;
        SwitchRow("Ultra realistic", Plugin.Ultra, x, y, w); y += 50f;

        Ui.Section(panel, "PLAYERS", x, y, w); y += 28f;
        int n = 0;
        foreach (var (name, team, joined, _) in Match.Players())
        {
            if (n++ >= 6) break;
            var dot = Ui.At(panel, "Dot", x, y + 7f, 14f, 14f);
            Ui.Fill(dot, Ui.circle, !joined ? Ui.Dim : team == 0 ? Arena.Red : Arena.Blue);
            Ui.Label(panel, name, Ui.medium, 16f, Ui.Ink, x + 24f, y, w - 120f, 28f);
            Ui.Label(panel, !joined ? "watching" : team == 0 ? "red" : "blue", Ui.medium, 15f, Ui.Dim, x, y, w, 28f, TextAlignmentOptions.MidlineRight);
            y += 30f;
        }
        int cpuR = Bots.Count(0), cpuB = Bots.Count(1);
        if (cpuR + cpuB > 0)
        {
            var dot = Ui.At(panel, "Dot", x, y + 7f, 14f, 14f);
            Ui.Fill(dot, Ui.circle, Ui.Dim);
            Ui.Label(panel, $"CPU  ·  {Bots.Levels[Bots.Level]}", Ui.medium, 16f, Ui.Ink, x + 24f, y, w - 120f, 28f);
            Ui.Label(panel, $"{cpuR} red, {cpuB} blue", Ui.medium, 15f, Ui.Dim, x, y, w, 28f, TextAlignmentOptions.MidlineRight);
            y += 30f;
        }
        if (Match.Peers.Count == 0)
            Ui.Label(panel, "No one else with FIH Soccer in your lobby yet: you can still play alone.", Ui.medium, 14f, Ui.Dim, x, y, w, 40f).enableWordWrapping = true;
        panel.sizeDelta = new Vector2(440f, Mathf.Max(420f, y + 60f));
    }

    static void Settings(ref float y, float x, float w)
    {
        Ui.Section(panel, "MATCH LENGTH", x, y, w); y += 26f;
        var len = new Ui.Segmented(panel, x, y, w, 42f, new[] { "3 min", "5 min", "10 min" }, i => Match.SetMinutes(i == 0 ? 3 : i == 1 ? 5 : 10));
        len.Select(Match.Minutes <= 3 ? 0 : Match.Minutes <= 5 ? 1 : 2);
        y += 54f;
        Ui.Section(panel, "BALL", x, y, w); y += 26f;
        var ball = new Ui.Segmented(panel, x, y, w, 42f, Match.BallSizeNames, Match.SetBallSize);
        ball.Select(Match.BallSizeIndex);
        y += 54f;
        Ui.Section(panel, "CPU PLAYERS", x, y, w); y += 26f;
        var size = new Ui.Segmented(panel, x, y, w, 42f, Bots.Sizes, i => { Plugin.TeamSize.Value = i; Match.Touch(); });
        size.Select(Math.Clamp(Plugin.TeamSize.Value, 0, 3));
        y += 50f;
        var lvl = new Ui.Segmented(panel, x, y, w, 42f, Bots.Levels, i => { Plugin.CpuLevel.Value = i; Match.Touch(); });
        lvl.Select(Bots.Level);
        y += 58f;
    }

    static void SwitchRow(string label, BepInEx.Configuration.ConfigEntry<bool> entry, float x, float y, float w)
    {
        Ui.Label(panel, label, Ui.medium, 17f, Ui.Ink, x, y, w - 70f, 30f);
        Ui.Switch sw = null;
        sw = new Ui.Switch(panel, x + w - 54f, y, () => { entry.Value = !entry.Value; sw.Set(entry.Value); });
        sw.Set(entry.Value);
    }

    static void Button(string text, float x, float y, float w, float h, Color back, Color ink, Action click)
    {
        var rt = Ui.At(panel, text, x, y, w, h);
        var img = Ui.Fill(rt, Ui.rounded, back, true);
        Ui.Label(rt, text, Ui.semiBold, 19f, ink, 0f, 0f, w, h, TextAlignmentOptions.Center);
        Ui.Click(rt.gameObject, img, () => { click(); MarkDirty(); });
    }
}
