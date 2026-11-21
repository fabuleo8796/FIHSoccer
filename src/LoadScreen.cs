using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace FIHSoccer;

/// From the home screen to the pitch. After PLAY (or JOIN) the game loads its world; meanwhile this covers the screen:
/// red, dark and green bars wipe across, then the live 3D world (still turning) under the title, a spinner, "LOADING
/// THE PITCH" and a tip. Once Flippy is in the world, the match starts by itself (or, after JOIN, we join the host's
/// match) and the screen fades away on the kickoff. 40 s at most, and it gives way if the menu comes back.
internal static class LoadScreen
{
    internal static bool Armed;
    static bool joinMode, started, quick, friends;
    static int quickStep;
    static float cinematicSeen = -1f, nextCinematicLook, nextFadeLook;
    static Canvas gameFade;
    static CanvasGroup gameFadeGroup;
    static IntPtr skippedCinematic;
    static GameObject go;
    static CanvasGroup group;
    static RawImage world;
    static RectTransform spinner, bars;
    static TextMeshProUGUI message, tip;
    static float began = -1f, playerSeenAt = -1f, doneAt = -1f, readyAt = -1f;

    static readonly string[] tips =
    {
        "Hit the ball harder to set it on fire.",
        "Space in the air for a double jump on the pitch.",
        "A fast flip into the ball is a fire shot.",
        "HOST A MATCH, invite friends, then press START when everyone's in.",
        "JOIN FRIENDS shows the friends playing with FIH Soccer.",
        "The nets catch the ball: aim for the back of the goal.",
        "KEY opens the soccer menu: teams, ball size, match length.",
    };

    internal static void Arm(bool join)
    {
        Armed = true;
        armedAt = Time.unscaledTime;
        joinMode = join;
        friends = false;
    }

    static float armedAt = -999f;

    /// Only a load started from our own buttons in the last minute counts: the classic menu's Play is the normal game.
    internal static bool ArmedNow => Armed && Time.unscaledTime - armedAt < 60f;

    internal static bool Showing => go != null && go.activeSelf;

    /// PLAY on the home screen: the loading screen covers everything at once, and behind it the game's StartGame
    /// panel opens, the multiplayer save is picked and started, so the save list never shows. If the game doesn't
    /// start within 8 s (a question we didn't expect), the screen gives way to the game's save list.
    internal static void QuickStart() => QuickStart(false);

    internal static bool TrainingNext; // the home screen's TRAINING: training mode once the pitch is there

    internal static void QuickStart(bool withFriends)
    {
        Arm(false);
        friends = withFriends;
        if (!Plugin.QuickPlay.Value) { MenuHook.PressPlay(); return; }
        quick = true;
        quickStep = 0;
        Begin();
    }

    internal static void Begin()
    {
        if (Showing) return; // already covering (quick play): the world load just continues under it
        try
        {
            Sfx.Play("wipe", 0.7f);
            cinematicSeen = -1f;
            Build();
            MenuScene.SetVisible(true); // the world keeps turning behind the loading screen
            go.SetActive(true);
            group.alpha = 1f;
            began = Time.unscaledTime;
            started = false;
            playerSeenAt = doneAt = readyAt = -1f;
            tip.text = "<color=#3DFF7A>TIP</color>   " + tips[new System.Random().Next(tips.Length)].Replace("KEY", Ui.KeyName(Plugin.MenuKey.Value));
            Plugin.Logger.LogInfo("loading the pitch" + (joinMode ? " (joining)" : ""));
        }
        catch (Exception e)
        {
            Plugin.Logger.LogError("loading screen: " + e);
            Armed = false;
            MenuScene.Destroy();
        }
    }

    internal static void Cancel()
    {
        TrainingNext = false;
        if (Showing) go.SetActive(false);
        GameFade(false);
        Armed = false;
    }

    /// The game's own loading screen (SceneFadeManager: a black fade and "LOADING...") sits above everything at 32760:
    /// switched off while ours shows, back on afterwards. Its fade's alpha still tells when the game has faded in.
    static void GameFade(bool hide)
    {
        if (gameFade == null && hide && Time.unscaledTime >= nextFadeLook)
        {
            nextFadeLook = Time.unscaledTime + 0.5f;
            try
            {
                var found = Object.FindObjectsOfType(Il2CppInterop.Runtime.Il2CppType.Of<EHS.SceneFadeManager>());
                var m = found != null && found.Length > 0 ? found[0].TryCast<EHS.SceneFadeManager>() : null;
                var effect = m != null ? m.sceneFadeEffect : null;
                if (effect != null)
                {
                    gameFadeGroup = effect.canvasGroup;
                    for (var t = effect.transform; t != null; t = t.parent)
                    {
                        var c = t.gameObject.GetComponent<Canvas>();
                        if (c != null) gameFade = c; // the outermost one is the root
                    }
                }
            }
            catch (Exception e) { Plugin.Logger.LogWarning("game fade: " + e.Message); nextFadeLook = Time.unscaledTime + 5f; }
        }
        try { if (gameFade != null && gameFade.enabled == hide) gameFade.enabled = !hide; } catch { gameFade = null; }
    }

    static bool GameFading
    {
        get
        {
            try { return gameFadeGroup != null && gameFadeGroup.alpha > 0.05f; }
            catch { gameFadeGroup = null; return false; }
        }
    }

    static void Build()
    {
        if (go != null) return;
        Ui.Build();
        go = new GameObject("FIHSoccer Loading");
        Object.DontDestroyOnLoad(go);
        var canvas = go.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 32767; // the top (the game's own fade canvas is switched off while we show)
        var scaler = go.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 0.5f;
        group = go.AddComponent<CanvasGroup>();
        group.blocksRaycasts = true;

        var bg = Ui.Node(go.transform, "Back");
        bg.anchorMin = Vector2.zero; bg.anchorMax = Vector2.one; bg.offsetMin = bg.offsetMax = Vector2.zero;
        Ui.Fill(bg, null, Fx.C(0.04f, 0.06f, 0.12f));
        var w = Ui.Node(go.transform, "World");
        w.anchorMin = Vector2.zero; w.anchorMax = Vector2.one; w.offsetMin = w.offsetMax = Vector2.zero;
        world = w.gameObject.AddComponent<RawImage>();
        world.color = Fx.C(0.45f, 0.45f, 0.47f); // darker, so the title reads
        world.raycastTarget = false;

        var title = Ui.Node(go.transform, "Title");
        Ui.Anchor(title, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(40f, 150f), new Vector2(660f, 276f));
        var tex = Fx.EmbeddedTexture("title.png", true);
        if (tex != null) { var img = title.gameObject.AddComponent<RawImage>(); img.texture = tex; img.raycastTarget = false; }
        else Ui.Label(title, "<color=#FF3348>FIH</color> <color=#33FF66>SOCCER</color>", Ui.semiBold, 100f, Color.white, 0f, 0f, 660f, 276f, TextAlignmentOptions.Center).richText = true;

        spinner = Ui.Node(go.transform, "Spinner");
        Ui.Anchor(spinner, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -100f), new Vector2(84f, 84f));
        var ring = spinner.gameObject.AddComponent<RawImage>();
        ring.texture = Fx.Texture(128, 128, (x, y) =>
        {
            float u = (x + 0.5f) / 64f - 1f, v = (y + 0.5f) / 64f - 1f;
            float r = MathF.Sqrt(u * u + v * v), a = (MathF.Atan2(v, u) / MathF.PI + 1f) * 0.5f;
            float band = Mathf.Clamp01((0.12f - MathF.Abs(r - 0.82f)) * 40f);
            var c = Color.Lerp(Fx.C(1f, 0.2f, 0.28f), Fx.C(0.24f, 1f, 0.48f), a);
            float alpha = band * (0.15f + 0.85f * a);
            return Fx.C32(c.r, c.g, c.b, alpha);
        }, true);
        ring.raycastTarget = false;

        message = Ui.Label(go.transform, "LOADING THE PITCH", Ui.semiBold, 30f, Color.white, 0f, 0f, 1000f, 50f, TextAlignmentOptions.Center);
        Ui.Anchor(message.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -190f), new Vector2(1000f, 50f));
        message.characterSpacing = 14f;
        tip = Ui.Label(go.transform, "", Ui.medium, 20f, Ui.Dim, 0f, 0f, 1600f, 40f, TextAlignmentOptions.Center);
        Ui.Anchor(tip.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 80f), new Vector2(1600f, 40f));
        tip.richText = true;

        // the wipe: three slanted bars in the logo's colours
        bars = Ui.Node(go.transform, "Wipe");
        Ui.Anchor(bars, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(10f, 10f));
        Color[] cols = { Fx.C(1f, 0.2f, 0.28f), Fx.C(0.043f, 0.07f, 0.125f), Fx.C(0.2f, 1f, 0.4f) };
        float[] xs = { -760f, 0f, 760f };
        for (int i = 0; i < 3; i++)
        {
            var b = Ui.Node(bars, "Bar");
            Ui.Anchor(b, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(xs[i], 0f), new Vector2(i == 1 ? 900f : 760f, 2000f));
            b.localRotation = Quaternion.Euler(0f, 0f, -18f);
            Ui.Fill(b, null, cols[i]);
        }
        go.SetActive(false);
    }

    internal static void Tick()
    {
        if (!Showing) return;
        float now = Time.unscaledTime, t = now - began;
        var tex = MenuScene.Texture;
        if (world.texture != tex) world.texture = tex;
        world.enabled = tex != null;
        spinner.localRotation = Quaternion.Euler(0f, 0f, -(t * 300f) % 360f);
        int dots = (int)(t * 2.5f) % 4;
        message.text = "LOADING THE PITCH" + new string('.', dots) + new string(' ', 3 - dots);
        // the bars sweep across in the first 0.8 s, from covering the screen to gone on the right
        float k = Mathf.Clamp01(t / 0.8f);
        k = k * k * (3f - 2f * k);
        bars.anchoredPosition = new Vector2(k * 3200f, 0f);

        if (doneAt > 0f)
        {
            float f = (now - doneAt) / 0.6f;
            group.alpha = Mathf.Clamp01(1f - f);
            if (f >= 1f) { go.SetActive(false); GameFade(false); Armed = false; MenuScene.Destroy(); }
            return;
        }
        GameFade(true);
        if (MenuHook.InMenu)
        {
            if (quick && quickStep < 4) { Quick(t); return; }
            Cancel();
            return;
        }
        quick = false;
        SkipCinematic(now);

        var me = EHS.PlayerRef.LocalPlayer;
        if (me != null && playerSeenAt < 0f) playerSeenAt = now;
        // Flippy is in the world and the game has finished fading in (or it's been long enough)
        if (playerSeenAt > 0f && now - playerSeenAt > 1.2f && (!GameFading || now - playerSeenAt > 15f))
        {
            float since = now - playerSeenAt;
            if (joinMode)
            {
                // into a friend's world: their match if it's on, else their lobby screen until they press START
                if (Match.Exists && !Match.Joined) { var (r, b) = Match.Teams(); int team = Party.PreferredTeam >= 0 ? Party.PreferredTeam : r <= b ? 0 : 1; Ui.Safe(() => Match.Join(team)); readyAt = now + 0.6f; }
                if (Match.Joined && now > readyAt) Done();
                else if (!Match.Exists && since > 5f) { bool fromLobby = Party.FromLobby; Done(); if (!fromLobby && Net.CurrentLobby() != 0) Ui.Safe(Menu.Open); }
                else if (since > 9f) Done();
            }
            else if (friends)
            {
                // hosting: the stadium is the lobby (warming up), and the match starts when the host presses START
                if (!started)
                {
                    started = true;
                    Ui.Safe(() => Match.Start(true));
                    readyAt = now + 0.6f;
                }
                if ((Match.Exists && Match.Joined && now > readyAt) || since > 6f) { bool fromLobby = Party.FromLobby; Done(); if (!fromLobby) Ui.Safe(Menu.Open); } // from the 2D lobby: straight to the kickoff
            }
            else if (!Plugin.AutoMatch.Value) Done();
            else
            {
                if (!started)
                {
                    started = true;
                    Ui.Safe(Match.Start);
                    if (TrainingNext) { TrainingNext = false; Ui.Safe(Training.Start); }
                    readyAt = now + 0.6f;
                }
                if ((Match.Exists && Match.Joined && now > readyAt) || since > 6f) Done();
            }
        }
        if (t > 40f) Done();
    }

    static void Quick(float t)
    {
        if (quickStep == 0 && t > 0.15f) { quickStep = 1; MenuHook.PressPlay(); }
        else if (quickStep == 1 && t > 0.6f)
        {
            if (MenuHook.SelectSoccerSlot(friends)) quickStep = 2;
            else { quickStep = 3; began -= 8f; } // nothing to start: straight to the save list
        }
        else if (quickStep == 2 && t > 1.0f) { quickStep = 3; MenuHook.StartSelected(); }
        else if (quickStep == 3 && t > 8f)
        {
            quickStep = 4;
            quick = false;
            go.SetActive(false); // still armed: the loading screen comes back when the world loads
            Plugin.Logger.LogWarning("quick play didn't start the game: showing the save list");
            Ui.Toast("Pick a save, then Start");
        }
    }

    /// The new-world intro (Scene_Cinematic_Intro, with its voice lines) would play under the loading screen: skip it
    /// the way the game's own skip does.
    static void SkipCinematic(float now)
    {
        if (now < nextCinematicLook) return;
        nextCinematicLook = now + 0.25f;
        try
        {
            var found = Object.FindObjectsOfType(Il2CppInterop.Runtime.Il2CppType.Of<EHS.CinematicManager>());
            var cm = found != null && found.Length > 0 ? found[0].TryCast<EHS.CinematicManager>() : null;
            if (cm == null || cm.Pointer == skippedCinematic) { cinematicSeen = -1f; return; }
            if (cinematicSeen < 0f) { cinematicSeen = now; return; }
            if (now - cinematicSeen < 0.4f) return; // let it start before skipping it
            skippedCinematic = cm.Pointer;
            cm.LoadNextSceneOnSkip();
            Plugin.Logger.LogInfo("skipped the intro cinematic");
        }
        catch (Exception e)
        {
            nextCinematicLook = now + 5f;
            Plugin.Logger.LogWarning("intro cinematic: " + e.Message);
        }
    }

    static void Done()
    {
        if (doneAt >= 0f) return;
        doneAt = Time.unscaledTime;
        Party.PreferredTeam = -1; // the 2D lobby's team choice has been used
        Party.FromLobby = false;
        Ui.Safe(Match.Kickoff); // the countdown starts now, as the screen fades, so it's seen
    }
}
