using System;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace FIHSoccer;

/// The launch intro (Soccer / Intro), once per launch when the soccer home screen first shows, about 6 s, any key or
/// click skips it. All code: our own textures, fonts and synthesised sounds over the live 3D stadium (no video file).
/// - a light streak flies across the black and leaves a glowing line; Fabuleo's logo pops up out of it (a bounce, a
///   ring, a flash), "PRESENTS";
/// - a riser builds, the name pulls back... white flash and a deep boom with a brass sting: the stadium, crowd
///   roaring, zooms in under cinema bars, the FIH SOCCER title slams down and shakes, red and green bars sweep past;
/// - the tagline types itself out, then everything fades into the home screen (its buttons slide in as usual).
internal static class Intro
{
    static GameObject go;
    static CanvasGroup group;
    static RectTransform worldRt, streak, flare, line, logoRt, glow, ring, burst, titleRt, barRed, barGreen, underline, top, bottom;
    static RawImage world, streakImg, flareImg, lineImg, glowImg, logoImg, ringImg, burstImg, titleImg;
    static Image flash;
    static TextMeshProUGUI presents, tagline, credit, skipHint, logoText;
    static bool shown, playing, replayed;
    static float start = -1f, waitFrom, skipAt = -1f;
    static int cues, typed;

    const float Len = 6.3f, HitAt = 2.65f, Land = 1.42f, LogoW = 241f, LogoH = 290f, LogoY = 40f + LogoH / 2f + 14f;
    const string Tag = "FLIP IT.   KICK IT.   SCORE IT.";

    internal static bool Playing => playing;

    /// The first time the soccer home screen shows this launch.
    internal static void Maybe()
    {
        if (shown || !Plugin.Intro.Value) return;
        shown = true;
        Play();
    }

    internal static void Play()
    {
        shown = true;
        try
        {
            Build();
            go.SetActive(true);
            playing = true;
            replayed = false;
            start = -1f;
            waitFrom = Time.unscaledTime;
            skipAt = -1f;
            cues = 0;
            typed = 0;
            tagline.maxVisibleCharacters = 0; // a replay starts with nothing typed
            group.alpha = 1f;
            Layout(0f);
            Plugin.Logger.LogInfo("intro");
        }
        catch (Exception e)
        {
            Plugin.Logger.LogError("intro: " + e);
            playing = false;
            if (go != null) go.SetActive(false);
        }
    }

    internal static void Tick()
    {
        if (!playing) return;
        try { Step(); }
        catch (Exception e) { Plugin.Logger.LogError("intro: " + e); Stop(); }
    }

    static void Step()
    {
        float now = Time.unscaledTime;
        if (!MenuHook.InMenu) { Stop(); return; }
        if (start < 0f)
        {
            // black until the sounds are ready (they're made in the background at launch), 3 s at most
            if (!Sfx.IsReady && now - waitFrom < 3f) { Layout(0f); return; }
            start = now;
        }
        float t = now - start;
        if (skipAt < 0f && t > 0.45f && AnyInput()) skipAt = t;
        Layout(t);
        if (skipAt < 0f) Cues(t);
        float fadeFrom = skipAt >= 0f ? skipAt : Len - 0.65f;
        float end = skipAt >= 0f ? skipAt + 0.35f : Len;
        group.alpha = Mathf.Clamp01(1f - (t - fadeFrom) / (end - fadeFrom));
        if (!replayed && t >= fadeFrom) { replayed = true; HomeUI.Replay(); }
        if (t >= end) Stop();
    }

    static void Stop()
    {
        playing = false;
        if (go != null) go.SetActive(false);
        if (!replayed) { replayed = true; HomeUI.Replay(); }
    }

    static void Skip() { if (playing && skipAt < 0f && start >= 0f) skipAt = Time.unscaledTime - start; }

    static bool AnyInput()
    {
        var kb = Keyboard.current;
        var mouse = Mouse.current;
        return (kb != null && kb.anyKey.wasPressedThisFrame) || (mouse != null && (mouse.leftButton.wasPressedThisFrame || mouse.rightButton.wasPressedThisFrame));
    }

    // ---------------------------------------------------------------- sound cues

    static void Cue(int bit, float t, float at, Action play)
    {
        if ((cues & (1 << bit)) != 0 || t < at) return;
        cues |= 1 << bit;
        play();
    }

    static void Cues(float t)
    {
        Cue(0, t, 0.36f, () => Sfx.Play("intro_whoosh", 0.55f));
        Cue(1, t, HitAt - 2.25f, () => Sfx.Play("intro_riser", 0.7f));
        Cue(2, t, Land, () => { Sfx.Play("intro_shine", 0.42f); Sfx.Play("bounce", 0.35f); });
        Cue(3, t, HitAt, () => { Sfx.Play("intro_hit", 1f); Sfx.Play("intro_sting", 0.62f); });
        Cue(4, t, HitAt + 0.1f, () => Sfx.Play("roar", 0.32f));
        Cue(5, t, HitAt + 0.12f, () => Sfx.Play("wipe", 0.35f));
    }

    // ---------------------------------------------------------------- every frame: where everything is at time t

    static float Ease(float k) { k = Mathf.Clamp01(k); return 1f - (1f - k) * (1f - k) * (1f - k); }
    static float Back(float k) { k = Mathf.Clamp01(k); const float c1 = 1.9f, c3 = c1 + 1f; return 1f + c3 * MathF.Pow(k - 1f, 3f) + c1 * MathF.Pow(k - 1f, 2f); }
    static float Win(float t, float a, float b) => Mathf.Clamp01((t - a) / (b - a));

    static void Layout(float t)
    {
        // 1. the streak (0.35 - 1.0 s) and its flare
        float ks = Win(t, 0.35f, 1.0f);
        bool streaking = ks > 0f && ks < 1f;
        streak.gameObject.SetActive(streaking);
        flare.gameObject.SetActive(streaking);
        if (streaking)
        {
            float x = Mathf.Lerp(-1500f, 1500f, Ease(ks * 0.9f + 0.1f * ks * ks));
            streak.anchoredPosition = new Vector2(x - 300f, 40f);
            flare.anchoredPosition = new Vector2(x + 120f, 40f);
            float a = Mathf.Sin(ks * Mathf.PI);
            streakImg.color = new Color(1f, 1f, 1f, a);
            flareImg.color = new Color(1f, 1f, 1f, a);
        }
        // 2. the line it leaves (0.7 - 2.45 s)
        float kl = Ease(Win(t, 0.7f, 1.2f));
        float lineOut = Win(t, 2.15f, 2.45f);
        line.sizeDelta = new Vector2(1250f * kl * (1f - 0.3f * lineOut), 3f + 2f * Mathf.Exp(-Mathf.Max(0f, t - 0.9f) * 4f));
        lineImg.color = new Color(1f, 1f, 1f, (t > 0.7f ? 1f : 0f) * (1f - lineOut));
        // 3. the logo pops up out of the line (1.0 - 2.5 s): a bounce, a ring and a flash as it lands, "PRESENTS"
        float rise = Win(t, 1.0f, Land), wordOut = Win(t, 2.2f, 2.5f);
        float cy = Mathf.Lerp(40f - LogoH / 2f - 20f, LogoY, Back(rise)) + 30f * Ease(wordOut);
        float kq = Win(t, Land, Land + 0.55f);
        float squash = 0.09f * Mathf.Sin(kq * Mathf.PI * 3f) * (1f - kq);
        float tilt = 5f * Mathf.Sin(kq * Mathf.PI * 4f) * (1f - kq);
        float sc = 1f - 0.15f * wordOut;
        logoRt.anchoredPosition = new Vector2(0f, cy - 40f); // from the line: the mask's bottom edge
        logoRt.localScale = new Vector3(sc * (1f + squash), sc * (1f - squash), 1f);
        logoRt.localRotation = Quaternion.Euler(0f, 0f, -tilt);
        var lc = new Color(1f, 1f, 1f, t > 1.0f ? 1f - wordOut : 0f);
        if (logoImg != null) logoImg.color = lc;
        if (logoText != null) logoText.color = lc;
        glowImg.color = new Color(0.24f, 1f, 0.48f, 0.32f * Ease(rise) * (1f - wordOut) * (0.85f + 0.15f * Mathf.Sin(t * 6f)));
        float kb = Win(t, Land, Land + 0.5f);
        bool popping = kb > 0f && kb < 1f;
        ring.gameObject.SetActive(popping);
        burst.gameObject.SetActive(popping);
        if (popping)
        {
            float rs = Mathf.Lerp(260f, 900f, Ease(kb));
            ring.sizeDelta = new Vector2(rs, rs);
            ringImg.color = new Color(1f, 1f, 1f, 0.8f * (1f - kb) * (1f - kb));
            burstImg.color = new Color(1f, 1f, 1f, 0.6f * (1f - kb));
        }
        float kp = Win(t, 1.65f, 2.05f);
        presents.color = new Color(1f, 1f, 1f, 0.6f * kp * (1f - wordOut));
        presents.characterSpacing = Mathf.Lerp(40f, 26f, kp);

        // 4. the hit: flash, the stadium zooming in, the title slamming down
        float h = t - HitAt;
        bool after = h >= 0f;
        flash.color = new Color(1f, 1f, 1f, after ? Mathf.Exp(-h * 6.5f) : 0f);
        var tex = MenuScene.Texture;
        if (world.texture != tex) world.texture = tex;
        world.enabled = after && tex != null;
        if (after)
        {
            float kz = Ease(h / 1.9f);
            worldRt.localScale = Vector3.one * Mathf.Lerp(1.38f, 1.0f, kz);
            worldRt.localRotation = Quaternion.Euler(0f, 0f, Mathf.Lerp(2.5f, 0f, kz));
            float lit = Mathf.Lerp(0.55f, 0.92f, Mathf.Clamp01(h / 0.8f));
            world.color = new Color(lit, lit, lit, 1f);
        }
        titleRt.gameObject.SetActive(after);
        if (after)
        {
            float s;
            if (h < 0.18f) { float k = h / 0.18f; s = Mathf.Lerp(2.7f, 0.93f, k * k); }
            else s = 1f - 0.07f * Mathf.Exp(-(h - 0.18f) * 7f) * Mathf.Cos((h - 0.18f) * 22f);
            float shake = 22f * Mathf.Exp(-h * 5.5f);
            titleRt.localScale = Vector3.one * s;
            titleRt.anchoredPosition = new Vector2(Mathf.Sin(t * 91f) * Mathf.Cos(t * 37f) * shake, 70f + Mathf.Cos(t * 83f) * Mathf.Sin(t * 29f) * shake);
            titleImg.color = new Color(1f, 1f, 1f, Mathf.Clamp01(h / 0.06f));
        }
        // the bars sweeping past behind the title
        float kr = Win(t, HitAt + 0.05f, HitAt + 0.6f), kg = Win(t, HitAt + 0.14f, HitAt + 0.7f);
        barRed.gameObject.SetActive(kr > 0f && kr < 1f);
        barGreen.gameObject.SetActive(kg > 0f && kg < 1f);
        barRed.anchoredPosition = new Vector2(Mathf.Lerp(-2300f, 2300f, Ease(kr)), 110f);
        barGreen.anchoredPosition = new Vector2(Mathf.Lerp(2300f, -2300f, Ease(kg)), 20f);
        // the underline and the tagline typing itself
        float ku = Ease(Win(t, HitAt + 0.55f, HitAt + 0.95f));
        underline.sizeDelta = new Vector2(600f * ku, 4f);
        int show = Mathf.Clamp((int)((t - HitAt - 0.75f) * 24f), 0, Tag.Length);
        if (show != typed)
        {
            if (show > typed && skipAt < 0f && Tag[show - 1] != ' ') Sfx.Play("click", 0.13f, 1.35f, 0.02f);
            typed = show;
            tagline.maxVisibleCharacters = show;
        }
        tagline.gameObject.SetActive(after);
        credit.color = new Color(1f, 1f, 1f, 0.6f * Win(t, HitAt + 1.4f, HitAt + 1.9f));
        // cinema bars: in with the hit, out at the end
        float kc = Ease(Win(t, HitAt, HitAt + 0.4f)) * (1f - Ease(Win(t, Len - 1.1f, Len - 0.5f)));
        top.anchoredPosition = new Vector2(0f, 120f * (1f - kc));
        bottom.anchoredPosition = new Vector2(0f, -120f * (1f - kc));
        skipHint.color = new Color(1f, 1f, 1f, 0.45f * Win(t, 0.8f, 1.3f));
    }

    // ---------------------------------------------------------------- building

    static RectTransform Centered(Transform parent, string name, float w, float h, float x = 0f, float y = 0f)
    {
        var rt = Ui.Node(parent, name);
        Ui.Anchor(rt, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(x, y), new Vector2(w, h));
        return rt;
    }

    static RawImage Raw(RectTransform rt, Texture tex)
    {
        var img = rt.gameObject.AddComponent<RawImage>();
        img.texture = tex;
        img.raycastTarget = false;
        return img;
    }

    static void Build()
    {
        if (go != null) return;
        Ui.Build();
        go = new GameObject("FIHSoccer Intro");
        Object.DontDestroyOnLoad(go);
        var canvas = go.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 32766; // over everything (under the loading screen, which never shows at the same time)
        var scaler = go.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 0.5f;
        go.AddComponent<GraphicRaycaster>();
        group = go.AddComponent<CanvasGroup>();
        var root = go.transform;

        var accent = new Color(0.24f, 1f, 0.48f);
        var streakTex = Fx.Texture(256, 32, (x, y) =>
        {
            float u = (x + 0.5f) / 256f, v = (y + 0.5f) / 32f - 0.5f;
            float taper = MathF.Pow(u, 1.8f) * MathF.Min(1f, (1f - u) * 12f); // a long tail, a bright head
            float a = taper * MathF.Exp(-v * v / 0.03f);
            var c = Color.Lerp(accent, Color.white, MathF.Exp(-v * v / 0.004f));
            return Fx.C32(c.r, c.g, c.b, a);
        }, true);
        var glowTex = Fx.Texture(128, 128, (x, y) =>
        {
            float u = (x + 0.5f) / 64f - 1f, v = (y + 0.5f) / 64f - 1f;
            return Fx.C32(1f, 1f, 1f, MathF.Exp(-(u * u + v * v) * 4.5f));
        }, true);
        var ringTex = Fx.Texture(128, 128, (x, y) =>
        {
            float u = (x + 0.5f) / 64f - 1f, v = (y + 0.5f) / 64f - 1f, r = MathF.Sqrt(u * u + v * v);
            return Fx.C32(1f, 1f, 1f, Mathf.Clamp01((0.045f - MathF.Abs(r - 0.85f)) * 30f));
        }, true);
        var vignette = Fx.Texture(128, 128, (x, y) =>
        {
            // soft, squarish: darkens the corners and edges, never a round spyglass
            float u = (x + 0.5f) / 64f - 1f, v = (y + 0.5f) / 64f - 1f;
            float r = MathF.Pow(MathF.Pow(MathF.Abs(u), 4f) + MathF.Pow(MathF.Abs(v), 4f), 0.25f);
            float a = Mathf.SmoothStep(0.62f, 1.12f, r) * 0.62f;
            return Fx.C32(0f, 0f, 0f, a);
        }, true);

        // the black, the stadium, its vignette
        var back = Ui.Node(root, "Black");
        back.anchorMin = Vector2.zero; back.anchorMax = Vector2.one; back.offsetMin = back.offsetMax = Vector2.zero;
        var backImg = Ui.Fill(back, null, Color.black, true);
        Ui.Click(back.gameObject, backImg, Skip); // a click skips (and never reaches the home screen under it)
        worldRt = Ui.Node(root, "Stadium");
        worldRt.anchorMin = Vector2.zero; worldRt.anchorMax = Vector2.one; worldRt.offsetMin = worldRt.offsetMax = Vector2.zero;
        world = Raw(worldRt, null);
        var vig = Ui.Node(root, "Vignette");
        vig.anchorMin = Vector2.zero; vig.anchorMax = Vector2.one; vig.offsetMin = vig.offsetMax = Vector2.zero;
        Raw(vig, vignette);

        // the streak, its flare, the line, the logo
        line = Centered(root, "Line", 0f, 3f, 0f, 40f);
        lineImg = Raw(line, glowTex);
        lineImg.color = Color.clear;
        streak = Centered(root, "Streak", 900f, 52f);
        streakImg = Raw(streak, streakTex);
        flare = Centered(root, "Flare", 300f, 300f);
        flareImg = Raw(flare, glowTex);
        glow = Centered(root, "Glow", 900f, 660f, 0f, LogoY);
        glowImg = Raw(glow, glowTex);
        glowImg.color = Color.clear;
        burst = Centered(root, "Burst", 700f, 700f, 0f, LogoY);
        burstImg = Raw(burst, glowTex);
        ring = Centered(root, "Ring", 260f, 260f, 0f, LogoY);
        ringImg = Raw(ring, ringTex);
        // the logo comes up out of the line: a mask whose bottom edge is the line
        var mask = Ui.Node(root, "Logo mask");
        Ui.Anchor(mask, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0f), new Vector2(0f, 40f), new Vector2(1000f, 700f));
        mask.gameObject.AddComponent<RectMask2D>();
        logoRt = Ui.Node(mask, "Logo");
        Ui.Anchor(logoRt, new Vector2(0.5f, 0f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(LogoW, LogoH));
        var logoTex = Fx.EmbeddedTexture("fabuleo_logo.png", true);
        if (logoTex != null) logoImg = Raw(logoRt, logoTex);
        else logoText = Ui.Label(logoRt, "FABULEO", Ui.semiBold, 96f, Color.clear, -500f, 0f, 1241f, LogoH, TextAlignmentOptions.Center);
        var p = Centered(root, "Presents", 800f, 40f, 0f, -40f);
        presents = Ui.Label(p, "PRESENTS", Ui.medium, 22f, Color.clear, 0f, 0f, 800f, 40f, TextAlignmentOptions.Center);

        // the bars, the title, its underline, the tagline
        barRed = Centered(root, "Red bar", 2600f, 92f);
        barRed.localRotation = Quaternion.Euler(0f, 0f, -12f);
        Ui.Fill(barRed, null, Fx.C(1f, 0.2f, 0.28f, 0.92f));
        barGreen = Centered(root, "Green bar", 2600f, 64f);
        barGreen.localRotation = Quaternion.Euler(0f, 0f, -12f);
        Ui.Fill(barGreen, null, Fx.C(0.2f, 1f, 0.4f, 0.92f));
        titleRt = Centered(root, "Title", 760f, 318f, 0f, 70f);
        var tt = Fx.EmbeddedTexture("title.png", true);
        if (tt != null) titleImg = Raw(titleRt, tt);
        else
        {
            titleImg = Raw(titleRt, null);
            titleImg.color = Color.clear;
            Ui.Label(titleRt, "<color=#FF3348>FIH</color> <color=#33FF66>SOCCER</color>", Ui.semiBold, 120f, Color.white, 0f, 0f, 760f, 318f, TextAlignmentOptions.Center).richText = true;
        }
        underline = Centered(root, "Underline", 0f, 4f, 0f, -110f);
        Ui.Fill(underline, null, accent);
        var tg = Centered(root, "Tagline", 1400f, 50f, 0f, -150f);
        tagline = Ui.Label(tg, Tag, Ui.semiBold, 30f, Color.white, 0f, 0f, 1400f, 50f, TextAlignmentOptions.Center);
        tagline.characterSpacing = 10f;
        tagline.maxVisibleCharacters = 0;
        var cr = Ui.Node(root, "Credit");
        Ui.Anchor(cr, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 150f), new Vector2(1200f, 30f));
        credit = Ui.Label(cr, "A FLIPPING IS HARD MOD  ·  BY FABULEO", Ui.semiBold, 16f, Color.clear, 0f, 0f, 1200f, 30f, TextAlignmentOptions.Center);
        credit.characterSpacing = 8f;

        // cinema bars and the skip hint
        top = Ui.Node(root, "Top bar");
        top.anchorMin = new Vector2(0f, 1f); top.anchorMax = new Vector2(1f, 1f); top.pivot = new Vector2(0.5f, 1f);
        top.sizeDelta = new Vector2(0f, 120f);
        Ui.Fill(top, null, Color.black);
        bottom = Ui.Node(root, "Bottom bar");
        bottom.anchorMin = new Vector2(0f, 0f); bottom.anchorMax = new Vector2(1f, 0f); bottom.pivot = new Vector2(0.5f, 0f);
        bottom.sizeDelta = new Vector2(0f, 120f);
        Ui.Fill(bottom, null, Color.black);
        var sk = Ui.Node(root, "Skip");
        Ui.Anchor(sk, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-48f, 40f), new Vector2(500f, 30f));
        skipHint = Ui.Label(sk, "PRESS ANY KEY TO SKIP", Ui.medium, 15f, Color.clear, 0f, 0f, 500f, 30f, TextAlignmentOptions.MidlineRight);
        skipHint.characterSpacing = 6f;

        // the white flash, on top of it all
        var fl = Ui.Node(root, "Flash");
        fl.anchorMin = Vector2.zero; fl.anchorMax = Vector2.one; fl.offsetMin = fl.offsetMax = Vector2.zero;
        flash = Ui.Fill(fl, null, Color.clear);
        go.SetActive(false);
    }
}
