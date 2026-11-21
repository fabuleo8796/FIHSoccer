using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace FIHSoccer;

/// The FIH Soccer home screen (design/home.html is its mockup, same 1920 x 1080 grid): the live 3D world behind,
/// a dark scrim on the left, the Blender-rendered title, PLAY and the menu column, the demo match's LIVE score, the
/// player card with your stats, key hints, and the Soccer settings panel. Its buttons press the game's own buttons
/// (MenuHook found them), so saves, lobbies and settings stay the game's.
internal static class HomeUI
{
    static GameObject bgGo, uiGo, switchGo;
    static Canvas bgCanvas, uiCanvas;
    static RawImage bgImage;
    static CanvasGroup uiGroup, panelGroup;
    static RectTransform uiRoot, panel;
    static bool built, homeOn, panelOpen;
    static float shownAt = -2f, panelAt;

    sealed class Item
    {
        public RectTransform Rt;
        public CanvasGroup Group;
        public float X, Y, W, H, Delay, FromX, FromY, Off;
        public bool Button, WasHover;
        public Image Back, Bar;
        public Color BackColor, HoverColor;
    }

    static readonly List<Item> items = new();
    static TextMeshProUGUI liveR, liveB, cardName, cardInitial, goalText;
    static readonly TextMeshProUGUI[] stats = new TextMeshProUGUI[4];
    static RectTransform goalBug;
    static Image goalBack;
    static CanvasGroup goalGroup;

    internal static bool PanelOpen => panelOpen || friendsOpen;
    internal static bool AtHome => built && homeOn;
    static bool hiddenForLobby;

    // ---------------------------------------------------------------- show and hide

    internal static void Show()
    {
        Build();
        bgGo.SetActive(true);
        uiGo.SetActive(true);
        switchGo.SetActive(false);
        shownAt = -1f; // the intro starts on the next frame (kit trap 4)
        homeOn = true;
        Refresh();
    }

    /// The column's slide-in again (after the intro covered it).
    internal static void Replay()
    {
        if (built) shownAt = -1f;
    }

    internal static void Hide()
    {
        if (!built) return;
        bgGo.SetActive(false);
        uiGo.SetActive(false);
        switchGo.SetActive(false);
        ClosePanel();
        CloseFriends();
    }

    /// home: our menu column on screen (the game's home panel is the active one); background: the 3D world behind;
    /// order: the background canvas' sorting order (just under the game's canvas while a game panel is open).
    internal static void SetState(bool home, bool background, int order)
    {
        if (!built) return;
        if (bgGo.activeSelf != background) bgGo.SetActive(background);
        if (bgCanvas.sortingOrder != order) bgCanvas.sortingOrder = order;
        if (home != homeOn)
        {
            homeOn = home;
            uiGo.SetActive(home);
            if (home) { shownAt = -1f; Refresh(); }
            else { ClosePanel(); CloseFriends(); }
        }
    }

    /// The classic menu is on: only a small button to come back.
    internal static void ClassicMode()
    {
        Build();
        if (bgGo.activeSelf) bgGo.SetActive(false);
        if (uiGo.activeSelf) { uiGo.SetActive(false); homeOn = false; }
        if (!switchGo.activeSelf) switchGo.SetActive(true);
    }

    // ---------------------------------------------------------------- building

    static Canvas MakeCanvas(string name, int order, out GameObject go)
    {
        go = new GameObject(name);
        Object.DontDestroyOnLoad(go);
        var canvas = go.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = order;
        var scaler = go.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 0.5f;
        go.AddComponent<GraphicRaycaster>();
        return canvas;
    }

    static RectTransform Stretch(Transform parent, string name)
    {
        var rt = Ui.Node(parent, name);
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
        return rt;
    }

    static Texture2D title, scrim, scrimUp, triangle, avatar;

    static void Build()
    {
        if (built) return;
        built = true;
        Ui.Build();
        title = Fx.EmbeddedTexture("title.png", true);
        scrim = Fx.Texture(256, 1, (x, y) =>
        {
            float u = x / 255f;
            float a = u < 0.34f / 0.58f ? 0.84f - (0.84f - 0.6f) * (u / (0.34f / 0.58f)) : 0.6f * (1f - (u - 0.34f / 0.58f) / (1f - 0.34f / 0.58f));
            return new Color32(4, 8, 18, (byte)(Mathf.Clamp01(a) * 255));
        }, true);
        scrimUp = Fx.Texture(1, 64, (x, y) => new Color32(4, 8, 18, (byte)(153 * (1f - y / 63f))), true);
        triangle = Fx.Texture(64, 64, (x, y) =>
        {
            float u = (x + 0.5f) / 64f, v = (y + 0.5f) / 64f;
            float d = MathF.Min(u - 0.3f, MathF.Min(0.5f - MathF.Abs(v - 0.5f) - (u - 0.3f) * 0.58f, 1f));
            return new Color32(61, 255, 122, (byte)(Mathf.Clamp01(d * 64f) * 255));
        }, true);
        avatar = Fx.Texture(64, 64, (x, y) =>
        {
            float t = Mathf.Clamp01((x + (63 - y)) / 126f);
            var c = Color.Lerp(Fx.C(1f, 0.2f, 0.28f), Fx.C(0.2f, 1f, 0.4f), t);
            float dx = x - 31.5f, dy = y - 31.5f, edge = Mathf.Clamp01((31.5f - MathF.Sqrt(dx * dx + dy * dy)) * 1.5f);
            return Fx.C32(c.r, c.g, c.b, edge); // round
        }, true);

        // the live 3D world, under everything
        bgCanvas = MakeCanvas("FIHSoccer Home World", 31990, out bgGo); // over other mods' overlays, under the game's modals (32760+)
        var bgRt = Stretch(bgGo.transform, "World");
        bgImage = bgRt.gameObject.AddComponent<RawImage>();
        bgImage.color = Color.white;
        bgImage.raycastTarget = true; // the game's hidden menu under it gets no clicks

        // the menu
        uiCanvas = MakeCanvas("FIHSoccer Home", 32000, out uiGo);
        uiGroup = uiGo.AddComponent<CanvasGroup>();
        uiRoot = Stretch(uiGo.transform, "Home");
        var sc = Ui.Node(uiRoot, "Scrim");
        sc.anchorMin = new Vector2(0f, 0f); sc.anchorMax = new Vector2(0f, 1f); sc.pivot = new Vector2(0f, 0.5f);
        sc.sizeDelta = new Vector2(1150f, 0f); sc.anchoredPosition = Vector2.zero;
        Raw(sc, scrim);
        var sb = Ui.Node(uiRoot, "Scrim bottom");
        sb.anchorMin = new Vector2(0f, 0f); sb.anchorMax = new Vector2(1f, 0f); sb.pivot = new Vector2(0.5f, 0f);
        sb.sizeDelta = new Vector2(0f, 220f); sb.anchoredPosition = Vector2.zero;
        Raw(sb, scrimUp);

        // title and tagline
        var t = Add("Title", 92f, 60f, 660f, 276f, 0f, -30f, 0f);
        if (title != null) Raw(t.Rt, title);
        else Ui.Label(t.Rt, "<color=#FF3348>FIH</color> <color=#33FF66>SOCCER</color>", Ui.semiBold, 110f, Color.white, 0f, 0f, 660f, 276f).richText = true;
        var tag = Add("Tagline", 116f, 330f, 760f, 30f, 0.12f, -30f, 0f);
        var tl = Ui.Label(tag.Rt, "A <color=#3DFF7A>FLIPPING IS HARD</color> MOD  ·  BY FABULEO", Ui.semiBold, 18f, Fx.C(1f, 1f, 1f, 0.72f), 0f, 0f, 760f, 30f);
        tl.richText = true;
        tl.characterSpacing = 9f;

        // PLAY
        var play = Add("Play", 112f, 404f, 560f, 104f, 0.18f, -60f, 0f, true);
        play.BackColor = Ui.Accent;
        play.HoverColor = Color.Lerp(Ui.Accent, Color.white, 0.25f);
        play.Back = Ui.Fill(play.Rt, Ui.rounded, Ui.Accent, true);
        Ui.Label(play.Rt, "PLAY", Ui.semiBold, 50f, Ui.AccentText, 34f, 8f, 300f, 64f).characterSpacing = 3f;
        Ui.Label(play.Rt, "Solo  ·  straight to the pitch", Ui.medium, 17f, Fx.C(0.024f, 0.17f, 0.08f, 0.78f), 36f, 66f, 460f, 26f);
        var go = Ui.At(play.Rt, "Go", 478f, 22f, 60f, 60f);
        Ui.Fill(go, Ui.circle, Fx.C(0.024f, 0.17f, 0.08f, 0.92f));
        Raw(Ui.At(go, "Arrow", 12f, 10f, 40f, 40f), triangle);
        Ui.Click(play.Rt.gameObject, play.Back, LoadScreen.QuickStart);

        // the column
        float y = 530f, delay = 0.24f;
        void Row(string label, string right, Action click, bool soccer = false)
        {
            var it = Add(label, 112f, y, 560f, 62f, delay, -60f, 0f, true);
            it.BackColor = Fx.C(1f, 1f, 1f, 0.1f);
            it.HoverColor = Fx.C(1f, 1f, 1f, 0.2f);
            it.Back = Ui.Fill(it.Rt, Ui.rounded, it.BackColor, true);
            var edge = Ui.At(it.Rt, "Edge", 0f, 0f, 560f, 62f);
            Ui.Fill(edge, Ui.rounded, soccer ? Fx.C(0.24f, 1f, 0.48f, 0.35f) : Fx.C(1f, 1f, 1f, 0.06f));
            edge.SetAsFirstSibling();
            it.Bar = Ui.Fill(Ui.At(it.Rt, "Bar", 0f, 12f, 5f, 38f), Ui.small, Fx.C(0.24f, 1f, 0.48f, 0f));
            Ui.Label(it.Rt, label, Ui.semiBold, 27f, soccer ? Ui.Accent : Ui.Ink, 30f, 0f, 400f, 62f).characterSpacing = 1.5f;
            var r = Ui.Label(it.Rt, right, Ui.medium, 16f, Ui.Dim, 0f, 0f, 534f, 62f, TextAlignmentOptions.MidlineRight);
            r.characterSpacing = 4f;
            Ui.Click(it.Rt.gameObject, it.Back, click);
            y += 70f;
            delay += 0.06f;
        }
        Row("HOST A MATCH", "LOBBY", Party.Host);
        Row("JOIN FRIENDS", "WHO'S PLAYING", OpenFriends);
        Row("TRAINING", "THE BASICS", () => { LoadScreen.QuickStart(); LoadScreen.TrainingNext = true; });
        if (MenuHook.Customize != null) Row("CUSTOMIZE", "SKINS", () => MenuHook.Press(MenuHook.Customize));
        if (MenuHook.Settings != null) Row("SETTINGS", "GAME", () => MenuHook.Press(MenuHook.Settings));
        Row("SOCCER SETTINGS", "MATCH · BOTS", OpenPanel, true);

        // small text buttons: classic menu, quit, and anything else the game's home column has
        float x = 116f;
        void Small(string label, Action click)
        {
            var it = Add(label, x, 896f, 10f, 34f, delay, -40f, 0f);
            var l = Ui.Label(it.Rt, label, Ui.semiBold, 18f, Ui.Dim, 0f, 0f, 400f, 34f);
            l.characterSpacing = 6f;
            float w = l.GetPreferredValues(label).x + 8f;
            it.W = w;
            it.Rt.sizeDelta = new Vector2(w, 34f);
            var hit = Ui.Fill(it.Rt, null, Color.clear, true);
            Ui.Click(it.Rt.gameObject, hit, click);
            x += w + 44f;
        }
        Small("CLASSIC MENU", () => MenuHook.SetClassic(true));
        if (MenuHook.Exit != null) Small("QUIT", () => MenuHook.Press(MenuHook.Exit));
        for (int i = 0; i < Math.Min(3, MenuHook.Others.Count); i++)
        {
            int index = i; // looked up when clicked: the game makes new buttons each time the menu loads
            Small(MenuHook.Others[i].label, () => MenuHook.PressOther(index));
        }

        // key hints (bottom left)
        var hints = Ui.Node(uiRoot, "Hints");
        Ui.Anchor(hints, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(112f, 40f), new Vector2(900f, 34f));
        float hx = 0f;
        void Hint(string text, params string[] keys)
        {
            foreach (var k in keys) { var cap = Ui.KeyCap(hints, k, hx, 2f, out _); hx += cap.sizeDelta.x + 8f; }
            var l = Ui.Label(hints, text, Ui.medium, 16f, Ui.Dim, hx, 0f, 300f, 34f);
            hx += l.GetPreferredValues(text).x + 30f;
        }
        Hint("Soccer menu in game", Ui.KeyName(Plugin.MenuKey.Value).ToUpperInvariant());
        Hint("Double jump", "SPACE", "SPACE");
        Hint("Back", "ESC");

        // LIVE demo score (top right)
        var live = Ui.Node(uiRoot, "Live");
        Ui.Anchor(live, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-48f, -40f), new Vector2(328f, 52f));
        Ui.Fill(live, Ui.rounded, Fx.C(0.03f, 0.055f, 0.1f, 0.86f));
        Ui.Fill(Ui.At(live, "Dot", 16f, 21f, 10f, 10f), Ui.circle, Fx.C(1f, 0.2f, 0.28f));
        Ui.Label(live, "LIVE", Ui.semiBold, 14f, Color.white, 34f, 0f, 60f, 52f).characterSpacing = 5f;
        Ui.Fill(Ui.At(live, "Red", 100f, 0f, 70f, 52f), null, Arena.Red);
        liveR = Ui.Label(live, "0", Ui.semiBold, 26f, Color.white, 100f, 0f, 70f, 52f, TextAlignmentOptions.Center);
        Ui.Fill(Ui.At(live, "Blue", 170f, 0f, 70f, 52f), null, Arena.Blue);
        liveB = Ui.Label(live, "0", Ui.semiBold, 26f, Color.white, 170f, 0f, 70f, 52f, TextAlignmentOptions.Center);
        Ui.Label(live, "DEMO", Ui.semiBold, 18f, Ui.Dim, 240f, 0f, 88f, 52f, TextAlignmentOptions.Center).characterSpacing = 3f;
        goalBug = Ui.Node(uiRoot, "Goal bug");
        Ui.Anchor(goalBug, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-48f, -104f), new Vector2(230f, 44f));
        goalBack = Ui.Fill(goalBug, Ui.rounded, Arena.Blue);
        goalText = Ui.Label(goalBug, "GOAL  ·  BLUE", Ui.semiBold, 19f, Color.white, 0f, 0f, 230f, 44f, TextAlignmentOptions.Center);
        goalText.characterSpacing = 6f;
        goalGroup = goalBug.gameObject.AddComponent<CanvasGroup>();
        goalGroup.alpha = 0f;
        goalGroup.blocksRaycasts = false;

        // version and the player card (bottom right)
        var ver = Ui.Node(uiRoot, "Version");
        Ui.Anchor(ver, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-52f, 236f), new Vector2(300f, 22f));
        Ui.Label(ver, $"FIH SOCCER {Plugin.Version}", Ui.medium, 14f, Ui.Dim, 0f, 0f, 300f, 22f, TextAlignmentOptions.MidlineRight).characterSpacing = 4f;
        var card = Ui.Node(uiRoot, "Card");
        Ui.Anchor(card, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-48f, 48f), new Vector2(440f, 178f));
        Ui.Fill(card, Ui.rounded, Fx.C(0.03f, 0.055f, 0.1f, 0.86f));
        var av = Ui.At(card, "Avatar", 24f, 24f, 64f, 64f);
        var avImg = av.gameObject.AddComponent<RawImage>();
        avImg.texture = avatar;
        avImg.raycastTarget = false;
        var mask = Ui.At(card, "Ring", 22f, 22f, 68f, 68f); // rounds the avatar's corners visually
        Ui.Fill(mask, Ui.circle, Fx.C(0f, 0f, 0f, 0f));
        cardInitial = Ui.Label(av, "F", Ui.semiBold, 30f, Fx.C(0.03f, 0.08f, 0.05f), 0f, 0f, 64f, 64f, TextAlignmentOptions.Center);
        cardName = Ui.Label(card, "Player", Ui.semiBold, 28f, Color.white, 104f, 22f, 320f, 40f);
        Ui.Label(card, "●  Ready to play", Ui.medium, 16f, Ui.Accent, 104f, 60f, 320f, 24f);
        string[] names = { "GOALS", "MATCHES", "FIRE SHOTS", "WINS" };
        float[] sx = { 24f, 120f, 228f, 352f };
        for (int i = 0; i < 4; i++)
        {
            stats[i] = Ui.Label(card, "0", Ui.semiBold, 30f, Color.white, sx[i], 104f, 120f, 36f);
            Ui.Label(card, names[i], Ui.semiBold, 13f, Ui.Dim, sx[i], 140f, 140f, 20f).characterSpacing = 4f;
        }

        BuildPanel();
        BuildFriends();

        // the classic menu's way back
        MakeCanvas("FIHSoccer Home Switch", 32005, out switchGo);
        var sw = Ui.Node(switchGo.transform, "Soccer home");
        Ui.Anchor(sw, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -36f), new Vector2(230f, 48f));
        var swBack = Ui.Fill(sw, Ui.rounded, Ui.Accent, true);
        Ui.Label(sw, "SOCCER HOME", Ui.semiBold, 19f, Ui.AccentText, 0f, 0f, 230f, 48f, TextAlignmentOptions.Center).characterSpacing = 4f;
        Ui.Click(sw.gameObject, swBack, () => MenuHook.SetClassic(false));

        bgGo.SetActive(false);
        uiGo.SetActive(false);
        switchGo.SetActive(false);
    }

    static RawImage Raw(RectTransform rt, Texture tex)
    {
        var img = rt.gameObject.AddComponent<RawImage>();
        img.texture = tex;
        img.raycastTarget = false;
        return img;
    }

    /// An element of the menu column (top-left anchored, y down), with its intro: it slides in from (fromX, fromY).
    static Item Add(string name, float x, float y, float w, float h, float delay, float fromX, float fromY, bool button = false)
    {
        var rt = Ui.At(uiRoot, name, x, y, w, h);
        var it = new Item { Rt = rt, X = x, Y = y, W = w, H = h, Delay = delay, FromX = fromX, FromY = fromY, Button = button };
        it.Group = rt.gameObject.AddComponent<CanvasGroup>();
        items.Add(it);
        return it;
    }

    // ---------------------------------------------------------------- the soccer settings panel

    static void BuildPanel()
    {
        panel = Ui.Node(uiRoot, "Soccer settings");
        Ui.Anchor(panel, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(120f, 0f), new Vector2(640f, 940f));
        Ui.Fill(panel, Ui.rounded, Fx.C(0.03f, 0.055f, 0.1f, 0.94f), true);
        panelGroup = panel.gameObject.AddComponent<CanvasGroup>();
        var h = Ui.Label(panel, "<color=#3DFF7A>SOCCER</color> SETTINGS", Ui.semiBold, 34f, Color.white, 40f, 28f, 480f, 50f);
        h.richText = true;
        Ui.Label(panel, "ESC closes", Ui.medium, 16f, Ui.Dim, 0f, 34f, 600f, 40f, TextAlignmentOptions.MidlineRight);

        Ui.Section(panel, "MATCH LENGTH", 40f, 108f, 560f);
        var len = new Ui.Segmented(panel, 40f, 136f, 560f, 48f, new[] { "3 min", "5 min", "10 min" }, i => Match.SetMinutes(i == 0 ? 3 : i == 1 ? 5 : 10), 19f);
        len.Select(Match.Minutes <= 3 ? 0 : Match.Minutes <= 5 ? 1 : 2);
        Ui.Section(panel, "BALL", 40f, 200f, 560f);
        var ball = new Ui.Segmented(panel, 40f, 228f, 560f, 48f, Match.BallSizeNames, Match.SetBallSize, 19f);
        ball.Select(Match.BallSizeIndex);

        Ui.Section(panel, "CPU PLAYERS", 40f, 292f, 560f);
        var size = new Ui.Segmented(panel, 40f, 320f, 560f, 48f, Bots.Sizes, i => { Plugin.TeamSize.Value = i; Match.Touch(); }, 19f);
        size.Select(Math.Clamp(Plugin.TeamSize.Value, 0, 3));
        var lvl = new Ui.Segmented(panel, 40f, 376f, 560f, 48f, Bots.Levels, i => { Plugin.CpuLevel.Value = i; Match.Touch(); }, 19f);
        lvl.Select(Bots.Level);

        Ui.Section(panel, "GAMEPLAY & GRAPHICS", 40f, 444f, 560f);
        Switch("Double jump on the pitch", null, Plugin.DoubleJump, 474f);
        Switch("Fire on fast balls", null, Plugin.Fire, 520f);
        Switch("Cloth nets", null, Plugin.ClothNets, 566f);
        Switch("Ultra realistic graphics", null, Plugin.Ultra, 612f);
        Ui.Section(panel, "HOME SCREEN", 40f, 672f, 560f);
        Switch("Start a match when I play", "Off: you land in the world, " + Ui.KeyName(Plugin.MenuKey.Value) + " starts one", Plugin.AutoMatch, 702f);
        Switch("Soccer home screen", "Off: the classic Flipping is Hard menu", Plugin.SoccerHome, 770f);

        var done = Ui.At(panel, "Done", 40f, 846f, 560f, 62f);
        var doneBack = Ui.Fill(done, Ui.rounded, Ui.Accent, true);
        Ui.Label(done, "DONE", Ui.semiBold, 24f, Ui.AccentText, 0f, 0f, 560f, 62f, TextAlignmentOptions.Center).characterSpacing = 3f;
        Ui.Click(done.gameObject, doneBack, ClosePanel);
        panel.gameObject.SetActive(false);
    }

    static void Switch(string label, string note, BepInEx.Configuration.ConfigEntry<bool> entry, float y)
    {
        Ui.Label(panel, label, Ui.medium, 20f, Ui.Ink, 40f, y, 460f, 30f);
        if (note != null) Ui.Label(panel, note, Ui.medium, 14f, Ui.Dim, 40f, y + 28f, 460f, 22f);
        Ui.Switch sw = null;
        sw = new Ui.Switch(panel, 546f, y, () =>
        {
            entry.Value = !entry.Value;
            sw.Set(entry.Value);
            if (entry == Plugin.SoccerHome && !entry.Value) { ClosePanel(); MenuHook.SetClassic(true); }
        });
        sw.Set(entry.Value);
    }

    static void OpenPanel()
    {
        panelOpen = true;
        panelAt = -1f;
        panel.gameObject.SetActive(true);
        panel.SetAsLastSibling();
    }

    static void ClosePanel()
    {
        panelOpen = false;
        if (panel != null) panel.gameObject.SetActive(false);
    }

    // ---------------------------------------------------------------- JOIN FRIENDS

    static RectTransform friendsPanel, friendsList;
    static CanvasGroup friendsGroup;
    static bool friendsOpen, scanFailed;
    static float friendsAt, nextScan;
    static string friendsSig = "";

    /// The Steam friends playing with FIH Soccer, each with JOIN when they're in a lobby (live: scanned every 2 s).
    static void BuildFriends()
    {
        friendsPanel = Ui.Node(uiRoot, "Join friends");
        Ui.Anchor(friendsPanel, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(120f, 0f), new Vector2(760f, 800f));
        Ui.Fill(friendsPanel, Ui.rounded, Fx.C(0.03f, 0.055f, 0.1f, 0.95f), true);
        friendsGroup = friendsPanel.gameObject.AddComponent<CanvasGroup>();
        var h = Ui.Label(friendsPanel, "<color=#3DFF7A>JOIN</color> FRIENDS", Ui.semiBold, 34f, Color.white, 40f, 28f, 480f, 50f);
        h.richText = true;
        Ui.Label(friendsPanel, "ESC closes", Ui.medium, 16f, Ui.Dim, 0f, 34f, 720f, 40f, TextAlignmentOptions.MidlineRight);
        Ui.Label(friendsPanel, "Your Steam friends playing Flipping is Hard with FIH Soccer. Updates by itself.", Ui.medium, 17f, Ui.Dim, 40f, 84f, 680f, 28f);
        friendsList = Ui.At(friendsPanel, "List", 40f, 128f, 680f, 540f);
        PanelButton(friendsPanel, "PUBLIC LOBBIES", 40f, 704f, 330f, 64f, Fx.C(1f, 1f, 1f, 0.12f), Color.white,
            () => { CloseFriends(); LoadScreen.Arm(true); MenuHook.PressJoin(); });
        PanelButton(friendsPanel, "HOST A MATCH", 390f, 704f, 330f, 64f, Ui.Accent, Ui.AccentText, () => { CloseFriends(); LoadScreen.QuickStart(true); });
        friendsPanel.gameObject.SetActive(false);
    }

    static void PanelButton(RectTransform parent, string text, float x, float y, float w, float h, Color back, Color ink, Action click)
    {
        var b = Ui.At(parent, text, x, y, w, h);
        var bg = Ui.Fill(b, Ui.rounded, back, true);
        Ui.Label(b, text, Ui.semiBold, 20f, ink, 0f, 0f, w, h, TextAlignmentOptions.Center).characterSpacing = 3f;
        Ui.Click(b.gameObject, bg, click);
    }

    static void FillFriends()
    {
        for (int i = friendsList.childCount - 1; i >= 0; i--) Object.Destroy(friendsList.GetChild(i).gameObject);
        float y = 0f;
        int shown = 0;
        foreach (var f in Friends.List)
        {
            if (shown++ >= 5) break;
            var row = Ui.At(friendsList, "Friend", 0f, y, 680f, 90f);
            Ui.Fill(row, Ui.rounded, Fx.C(1f, 1f, 1f, f.Lobby != 0 ? 0.1f : 0.05f));
            var av = Ui.At(row, "Avatar", 18f, 17f, 56f, 56f);
            Ui.Fill(av, Ui.circle, f.SoccerLobby ? Ui.Accent : Fx.C(1f, 1f, 1f, 0.22f));
            string initial = f.Name.Length > 0 ? f.Name.Substring(0, 1).ToUpperInvariant() : "?";
            Ui.Label(av, initial, Ui.semiBold, 26f, f.SoccerLobby ? Ui.AccentText : Color.white, 0f, 0f, 56f, 56f, TextAlignmentOptions.Center);
            Ui.Label(row, f.Name, Ui.semiBold, 24f, Color.white, 92f, 14f, 410f, 34f).overflowMode = TextOverflowModes.Ellipsis;
            Ui.Label(row, Friends.Status(f), Ui.medium, 16f, f.Hosting ? Ui.Accent : Ui.Dim, 92f, 50f, 420f, 26f).overflowMode = TextOverflowModes.Ellipsis;
            if (f.PartyHost != 0 || f.Lobby != 0)
            {
                var b = Ui.At(row, "Join " + f.Name, 522f, 21f, 140f, 48f);
                var bb = Ui.Fill(b, Ui.rounded, Ui.Accent, true);
                Ui.Label(b, "JOIN", Ui.semiBold, 22f, Ui.AccentText, 0f, 0f, 140f, 48f, TextAlignmentOptions.Center).characterSpacing = 3f;
                ulong lobby = f.Lobby;
                string name = f.Name;
                ulong party = f.PartyHost;
                Ui.Click(b.gameObject, bb, () => { CloseFriends(); if (party != 0) Party.Join(party); else Friends.Join(lobby, name); });
            }
            else Ui.Label(row, "NOT HOSTING", Ui.semiBold, 14f, Ui.Dim, 0f, 0f, 660f, 90f, TextAlignmentOptions.MidlineRight).characterSpacing = 4f;
            y += 100f;
        }
        if (Friends.List.Count == 0)
        {
            Ui.Label(friendsList, Net.Ready() ? "No friends with FIH Soccer online right now" : "Waiting for Steam…", Ui.semiBold, 24f, Ui.Ink, 0f, 170f, 680f, 40f, TextAlignmentOptions.Center);
            var l = Ui.Label(friendsList, "When a friend presses HOST A MATCH, their lobby shows up here with a JOIN button. Or host one yourself and invite them.", Ui.medium, 18f, Ui.Dim, 60f, 218f, 560f, 60f, TextAlignmentOptions.Center);
            l.enableWordWrapping = true;
        }
        if (Friends.OthersWithoutMod > 0)
        {
            string more = Friends.OthersWithoutMod == 1 ? "1 more friend is" : $"{Friends.OthersWithoutMod} more friends are";
            Ui.Label(friendsList, $"{more} playing without the mod: send them FIH Soccer to play together.", Ui.medium, 15f, Ui.Dim, 0f, 508f, 680f, 28f, TextAlignmentOptions.Center);
        }
    }

    static void OpenFriends()
    {
        ClosePanel();
        friendsOpen = true;
        friendsAt = -1f;
        nextScan = 0f;
        friendsSig = "-";
        friendsPanel.gameObject.SetActive(true);
        friendsPanel.SetAsLastSibling();
    }

    static void CloseFriends()
    {
        friendsOpen = false;
        if (friendsPanel != null) friendsPanel.gameObject.SetActive(false);
    }

    static void TickFriends(float now)
    {
        if (friendsAt < 0f) friendsAt = now;
        float p = Mathf.Clamp01((now - friendsAt) / 0.25f);
        float pe = 1f - (1f - p) * (1f - p);
        friendsGroup.alpha = pe;
        friendsPanel.localScale = Vector3.one * (0.96f + 0.04f * pe);
        if (now >= nextScan)
        {
            nextScan = now + 2f;
            try
            {
                Friends.Scan();
                string sig = Friends.Signature();
                if (sig != friendsSig) { friendsSig = sig; FillFriends(); }
            }
            catch (Exception e) { if (!scanFailed) { scanFailed = true; Plugin.Logger.LogWarning("join friends: " + e); } }
        }
        var kb = Keyboard.current;
        if (kb != null && kb.escapeKey.wasPressedThisFrame) CloseFriends();
    }

    // ---------------------------------------------------------------- every frame

    static void Refresh()
    {
        try
        {
            string name = Net.Ready() ? Net.Name(Net.Me) : "Player";
            cardName.text = name;
            cardInitial.text = name.Length > 0 ? name.Substring(0, 1).ToUpperInvariant() : "?";
        }
        catch { /* Steam not up yet */ }
        stats[0].text = Stats.Goals.ToString();
        stats[1].text = Stats.Matches.ToString();
        stats[2].text = Stats.FireShots.ToString();
        stats[3].text = Stats.Wins.ToString();
    }

    internal static void Tick(float dt)
    {
        if (!built) return;
        // the 2D lobby takes the screen: the menu column goes (and slides back in after)
        bool lobby = LobbyScreen.Visible && LobbyScreen.HasLobby;
        if (lobby && uiGo.activeSelf) { uiGo.SetActive(false); hiddenForLobby = true; ClosePanel(); CloseFriends(); }
        else if (!lobby && hiddenForLobby) { hiddenForLobby = false; if (homeOn) { uiGo.SetActive(true); shownAt = -1f; } }
        if (bgGo.activeSelf)
        {
            var tex = MenuScene.Texture;
            if (bgImage.texture != tex) bgImage.texture = tex;
        }
        if (!uiGo.activeSelf) return;
        float now = Time.unscaledTime;
        if (shownAt < 0f)
        {
            shownAt = now;
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
        }
        float t = now - shownAt;

        // the mouse, in the canvas' 1920 x 1080 units (y from the top)
        float s = Math.Max(0.01f, uiCanvas.scaleFactor);
        float mx = -1f, my = -1f;
        var mouse = Mouse.current;
        if (mouse != null) { var m = mouse.position.ReadValue(); mx = m.x / s; my = (Screen.height - m.y) / s; }

        foreach (var it in items)
        {
            float k = Mathf.Clamp01((t - it.Delay) / 0.45f);
            if (t > 2.5f) k = 1f;
            float e = 1f - (1f - k) * (1f - k) * (1f - k);
            it.Group.alpha = e;
            bool hover = it.Button && !PanelOpen && mx >= it.X && mx <= it.X + it.W && my >= it.Y && my <= it.Y + it.H;
            if (hover && !it.WasHover && t > 0.8f) Sfx.Play("hover", 0.45f);
            it.WasHover = hover;
            it.Off += ((hover ? 14f : 0f) - it.Off) * Math.Min(1f, dt * 14f);
            it.Rt.anchoredPosition = new Vector2(it.X + it.Off + (1f - e) * it.FromX, -(it.Y + (1f - e) * it.FromY));
            if (it.Back != null) it.Back.color = Color.Lerp(it.BackColor, it.HoverColor, it.Off / 14f);
            if (it.Bar != null) it.Bar.color = Fx.C(0.24f, 1f, 0.48f, it.Off / 14f);
        }

        liveR.text = MenuScene.ScoreR.ToString();
        liveB.text = MenuScene.ScoreB.ToString();
        float g = now - MenuScene.LastGoalAt;
        goalGroup.alpha = g < 3f ? Mathf.Clamp01(g * 6f) * Mathf.Clamp01((3f - g) * 3f) : 0f;
        if (g < 3f)
        {
            bool red = MenuScene.LastScorer == 0;
            goalBack.color = red ? Arena.Red : Arena.Blue;
            goalText.text = red ? "GOAL  ·  RED" : "GOAL  ·  BLUE";
        }

        if (panelOpen)
        {
            if (panelAt < 0f) panelAt = now;
            float p = Mathf.Clamp01((now - panelAt) / 0.25f);
            float pe = 1f - (1f - p) * (1f - p);
            panelGroup.alpha = pe;
            panel.localScale = Vector3.one * (0.96f + 0.04f * pe);
            var kb = Keyboard.current;
            if (kb != null && kb.escapeKey.wasPressedThisFrame) ClosePanel();
        }
        if (friendsOpen) TickFriends(now);
    }
}
