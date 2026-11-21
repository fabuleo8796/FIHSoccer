using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using NV3 = System.Numerics.Vector3;
using Object = UnityEngine.Object;

namespace FIHSoccer;

/// Training: the basics, one drill after the other, alone on the pitch (no bots, no clock). Each drill places you and
/// the ball, says what to do on a card under the scoreboard, and moves on when you've done it: a goal, the double jump,
/// a blue shot, a fire shot, a purple shot (a fire shot in the air), a flip reset (land on the ball in the air, then
/// double jump again), and a goal with a fire shot. With the double jump switched off, its two drills are left out.
/// Backspace puts the drill back; the soccer menu skips or leaves. At the end: a celebration and three buttons (again,
/// play a match, leave), with the mouse freed like at full time.
internal static class Training
{
    internal static bool Active;
    static int step = -1;
    static float stepAt, doneAt = -1f, nextToss, placedAt;
    static bool waiting;  // the pitch is set up, waiting for the match to go live
    static bool finished, paused;
    static float finishAt;
    static GameObject root;
    static RectTransform card, endRow;
    static CanvasGroup group;
    static TextMeshProUGUI head, title, text, hint;
    static Image check;

    sealed class Drill
    {
        public string Title, Text, TextNoDouble;
        public Func<float, bool> Done; // given when the drill started
        public Action Setup;
        public bool Toss, Float, NeedsDouble;
    }

    static readonly Drill[] all =
    {
        new() { Title = "SCORE A GOAL", Text = "Flip into the ball and put it in the blue goal.", Setup = () => Place(-6f, 2f, 0f), Done = t => goalAt > t },
        new() { Title = "DOUBLE JUMP", Text = "Jump, then press Space again in the air.", Setup = () => Place(-6f, 6f, 0f), NeedsDouble = true, Done = t => SoccerDriver.DoubleJumpAt > t },
        new() { Title = "BLUE SHOT", Text = "Hit the ball hard: it flies off in blue flames.", Setup = () => Place(-9f, 0f, 0f), Done = t => ShotSince(t) >= Ball.Blue },
        new() { Title = "FIRE SHOT", Text = "Hit it even harder: run, flip and smash it. Orange fire!", Setup = () => Place(-10f, 0f, 0f), Done = t => ShotSince(t) >= Ball.FireShot },
        new()
        {
            Title = "PURPLE SHOT", Text = "A fire shot in the air: jump, double jump and smash the ball as it comes up.",
            TextNoDouble = "A fire shot in the air: jump and smash the ball as it comes up.",
            Setup = () => Place(-8f, -3f, 0f), Toss = true, Done = t => ShotSince(t) == Ball.Purple,
        },
        new()
        {
            Title = "FLIP RESET", Text = "Double jump, then land on the floating ball while you're in the air: your double jump comes back (you'll hear a chime). Then use it!",
            Setup = () => Place(-7f, -2.5f, 0f), Float = true, NeedsDouble = true,
            Done = t => SoccerDriver.FlipResetAt > t || (underAt > t && SoccerDriver.DoubleJumpAt > underAt),
        },
        new() { Title = "FIRE GOAL", Text = "Now score with a fire shot (or a purple one).", Setup = () => Place(-12f, -5f, 0f), Done = t => fireGoalAt > t },
    };

    static Drill[] drills = all;
    static float goalAt = -99f, fireGoalAt = -99f, underAt = -99f;

    static int ShotSince(float t)
    {
        var b = Match.Ball;
        return b != null && b.LastHitTime > t && Time.unscaledTime < b.ShotUntil ? b.Shot : 0;
    }

    static void Pick()
    {
        var list = new List<Drill>();
        foreach (var d in all) if (!d.NeedsDouble || Plugin.DoubleJump.Value) list.Add(d);
        drills = list.ToArray();
    }

    static string TextOf(Drill d) => !Plugin.DoubleJump.Value && d.TextNoDouble != null ? d.TextNoDouble : d.Text;

    /// From the soccer menu or the home screen: a solo match in training mode.
    internal static void Start()
    {
        if (!Match.Exists) Match.Start();
        if (!Match.Exists) return;
        if (!Match.Joined) Match.Join(0);
        Active = true;
        Pick();
        step = 0;
        waiting = true;
        doneAt = -1f;
        finished = false;
        Bots.Clear();
        Plugin.Logger.LogInfo($"training started ({drills.Length} drills)");
        Match.Touch();
    }

    internal static void Stop()
    {
        if (!Active) return;
        Active = false;
        step = -1;
        finished = false;
        Unpause();
        if (group != null) group.alpha = 0f;
        Match.Ball?.Freeze(false);
        Match.Touch();
    }

    internal static void Skip(int by)
    {
        if (!Active) return;
        step = Math.Clamp(step + by, 0, drills.Length);
        Begin();
    }

    internal static void Restart()
    {
        if (!Active) return;
        Pick();
        step = 0;
        Begin();
    }

    internal static void OnGoal(int team)
    {
        if (!Active) return;
        goalAt = Time.unscaledTime;
        var b = Match.Ball;
        if (b != null && b.Shot >= Ball.FireShot && Time.unscaledTime < b.ShotUntil + 0.5f) fireGoalAt = goalAt;
    }

    /// After a goal in training: no kickoff, just the drill again (or the ball to the middle once it's all done).
    internal static void AfterGoal()
    {
        if (!Active) return;
        if (step < drills.Length) Reset();
        else Match.PlaceBall(Match.Center + new NV3(0f, 1.5f, 0f), NV3.Zero);
    }

    static void Begin()
    {
        stepAt = Time.unscaledTime;
        doneAt = -1f;
        waiting = false;
        finished = step >= drills.Length;
        if (finished) { Finish(); return; }
        Unpause();
        Reset();
        Show();
    }

    /// The end: a celebration, the ball back in the middle, and the buttons (the mouse is freed for them).
    static void Finish()
    {
        var ball = Match.Ball;
        if (ball != null) { ball.Freeze(false); Match.PlaceBall(Match.Center + new NV3(0f, 1.5f, 0f), NV3.Zero); }
        Sfx.Play("horn", 0.7f);
        Sfx.Play("cheer", 0.6f);
        try
        {
            Match.Arena?.Crowd?.Goal(Match.MyTeam);
            Effects.Goal(Match.MyTeam, Match.Center, 1f);
        }
        catch { }
        finishAt = Time.unscaledTime;
        Plugin.Logger.LogInfo("training finished");
        Show();
    }

    static void Unpause()
    {
        if (!paused) return;
        paused = false;
        if (!Menu.IsOpen) GameControls.Resume();
    }

    /// The drill back to its start: you and the ball in place.
    internal static void Reset()
    {
        if (!Active || step < 0 || step >= drills.Length || !Match.Exists) return;
        try { drills[step].Setup(); }
        catch (Exception e) { Plugin.Logger.LogWarning("training: " + e.Message); }
        placedAt = Time.unscaledTime;
        nextToss = Time.unscaledTime + 0.8f;
    }

    /// You at x (along the pitch, from its centre), the ball at bx, bz; a tossed or floating ball for the air drills.
    static void Place(float x, float bx, float bz)
    {
        var c = Match.Center;
        Match.Teleport(c + new NV3(x, 1.4f, 0f));
        var ball = Match.Ball;
        if (ball == null) return;
        var d = drills[step];
        if (d.Float)
        {
            ball.Freeze(false);
            Match.PlaceBall(c + new NV3(bx, 3.0f, bz), NV3.Zero);
            ball.Freeze(true); // it hangs in the air until you've landed on it
        }
        else
        {
            ball.Freeze(false);
            Match.PlaceBall(c + new NV3(bx, ball.Radius + 0.05f, bz), NV3.Zero);
        }
    }

    internal static void OnTop(bool on)
    {
        if (root != null) root.GetComponent<Canvas>().sortingOrder = on ? 32731 : -4;
    }

    internal static void Tick()
    {
        if (!Active) { if (group != null && group.alpha > 0f) group.alpha = 0f; return; }
        if (!Match.Exists) { Stop(); return; }
        Build();
        float now = Time.unscaledTime;
        if (waiting)
        {
            if (Match.Phase == Phase.Live) Begin();
            group.alpha = 0f;
            return;
        }
        group.alpha = Hud.Visible ? 1f : 0f;
        if (endRow.gameObject.activeSelf) endRow.gameObject.SetActive(false);
        if (finished)
        {
            // you keep control (nothing is paused): a match against the CPU starts after a short countdown, unless
            // the soccer menu is open, where you can train again or leave instead
            int left = (int)MathF.Ceiling(8f - (now - finishAt));
            if (Menu.IsOpen) finishAt += Time.unscaledDeltaTime;
            else if (left <= 0) { Stop(); Match.Restart(); return; }
            text.text = $"You know the basics. A match against the CPU starts in {Math.Max(0, left)}...";
            return;
        }
        var kb = Keyboard.current;
        if (kb != null && kb.backspaceKey.wasPressedThisFrame && !Menu.IsOpen) { Reset(); Sfx.Play("click", 0.6f); }
        var d = drills[step];
        var ball = Match.Ball;
        if (ball != null && ball.UnderTouchAt > underAt) underAt = ball.UnderTouchAt;
        // the air drills: toss the ball up in front of you every few seconds
        if (d.Toss && ball != null && now > nextToss && Match.Phase == Phase.Live)
        {
            var c = Match.Center;
            Match.PlaceBall(c + new NV3(-3f, ball.Radius + 0.1f, 0f), new NV3(0f, 10.5f, 0f));
            nextToss = now + 4.2f;
        }
        // a hit ball comes back after a while (not while it's flying to the goal)
        if (!d.Toss && !d.Float && ball != null && ball.LastHitTime > placedAt && now - ball.LastHitTime > 4f && doneAt < 0f && Match.Phase == Phase.Live) Reset();
        if (doneAt < 0f && d.Done(stepAt))
        {
            doneAt = now;
            Sfx.Play("ding", 0.7f);
            Crowd.Ooh();
            if (d.Float) ball?.Freeze(false);
            Show();
        }
        if (doneAt > 0f && now - doneAt > 2.2f) { step++; Begin(); }
        if (check != null) check.color = Fx.C(0.24f, 1f, 0.48f, doneAt > 0f ? 1f : 0f);
    }

    static void Show()
    {
        if (root == null) return;
        if (finished)
        {
            head.text = "TRAINING";
            title.text = "TRAINING COMPLETE!";
            text.text = "You know the basics. A match against the CPU starts in 8...";
            hint.text = Ui.KeyName(Plugin.MenuKey.Value) + ": train again or leave";
            check.color = Fx.C(0.24f, 1f, 0.48f, 1f);
            card.sizeDelta = new Vector2(860f, 136f);
            return;
        }
        var d = drills[step];
        head.text = $"TRAINING  ·  {step + 1} / {drills.Length}";
        title.text = doneAt > 0f ? d.Title + "  ✓" : d.Title;
        text.text = TextOf(d);
        hint.text = "Backspace: start the drill again   ·   " + Ui.KeyName(Plugin.MenuKey.Value) + ": skip or leave";
        card.sizeDelta = new Vector2(860f, 136f);
    }

    static void Build()
    {
        if (root != null) return;
        Ui.Build();
        root = new GameObject("FIHSoccer Training");
        Object.DontDestroyOnLoad(root);
        var canvas = root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = -4; // under the game's menus, like the scoreboard
        var scaler = root.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 0.5f;
        card = Ui.Node(root.transform, "Card");
        Ui.Anchor(card, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -116f), new Vector2(860f, 136f));
        Ui.Fill(card, Ui.rounded, Fx.C(0.04f, 0.05f, 0.08f, 0.85f));
        group = card.gameObject.AddComponent<CanvasGroup>();
        group.blocksRaycasts = false;
        group.alpha = 0f;
        head = Ui.Label(card, "", Ui.semiBold, 15f, Fx.C(0.24f, 1f, 0.48f), 28f, 14f, 600f, 22f);
        head.characterSpacing = 3f;
        title = Ui.Label(card, "", Ui.semiBold, 34f, Color.white, 28f, 36f, 700f, 44f);
        text = Ui.Label(card, "", Ui.medium, 19f, Ui.Ink, 28f, 82f, 760f, 46f);
        text.enableWordWrapping = true;
        hint = Ui.Label(card, "", Ui.medium, 13f, Ui.Dim, 0f, 14f, 832f, 22f, TextAlignmentOptions.MidlineRight);
        var c = Ui.At(card, "Check", 790f, 44f, 40f, 40f);
        check = Ui.Fill(c, Ui.circle, Fx.C(0.24f, 1f, 0.48f, 0f));
        // the end: AGAIN, PLAY A MATCH, LEAVE
        endRow = Ui.At(card, "End", 28f, 140f, 804f, 54f);
        Button("AGAIN", 0f, 252f, Ui.Glass, Color.white, () => { Unpause(); Restart(); });
        Button("PLAY A MATCH", 266f, 272f, Ui.Accent, Ui.AccentText, () => { Unpause(); Stop(); Match.Restart(); });
        Button("LEAVE", 552f, 252f, Ui.Glass, Color.white, () => { Unpause(); Match.Leave(); });
        endRow.gameObject.SetActive(false);
        Show();
    }

    static void Button(string label, float x, float w, Color back, Color ink, Action click)
    {
        var rt = Ui.At(endRow, label, x, 0f, w, 54f);
        var img = Ui.Fill(rt, Ui.rounded, back, true);
        Ui.Label(rt, label, Ui.semiBold, 20f, ink, 0f, 0f, w, 54f, TextAlignmentOptions.Center).characterSpacing = 3f;
        Ui.Click(rt.gameObject, img, () => { Sfx.Play("click", 0.6f); click(); });
    }
}
