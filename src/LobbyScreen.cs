using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace FIHSoccer;

/// The 2D lobby on the home screen (Party): the players with their teams and ready marks, the match settings (the
/// host's to change), your team, START (host) or READY (guests), INVITE FRIENDS (a list of friends playing FIH Soccer)
/// and LEAVE, over the live 3D stadium with your Flippy on the right. Also the invite pop-up ("X invites you to a
/// soccer lobby": JOIN / LATER) that shows on the home screen.
internal static class LobbyScreen
{
    static GameObject go;
    static RectTransform root, invitePanel, popup;
    static CanvasGroup group;
    static int builtVersion = -1;
    static float nextRebuild, shownAt = -1f, popupUntil;
    static bool invitesOpen;
    static ulong popupHost;
    static string popupName = "";

    internal static bool Visible => go != null && go.activeSelf && Party.Active;
    internal static bool InviteShowing => popup != null && popup.gameObject.activeSelf;
    internal static bool HasLobby => Party.Active;

    static readonly Color Card = Fx.C(0.03f, 0.055f, 0.1f, 0.9f), Line = Fx.C(1f, 1f, 1f, 0.07f);

    internal static void Tick()
    {
        bool want = MenuHook.InMenu && HomeUI.AtHome && (Party.Active || InviteShowing);
        if (!want) { if (go != null && go.activeSelf) go.SetActive(false); return; }
        Build();
        if (!go.activeSelf) { go.SetActive(true); shownAt = -1f; }
        float now = Time.unscaledTime;
        if (shownAt < 0f) shownAt = now;
        root.gameObject.SetActive(Party.Active);
        if (Party.Active && (builtVersion != Party.Version || now >= nextRebuild)) Rebuild();
        float k = Mathf.Clamp01((now - shownAt) / 0.3f);
        group.alpha = 1f - (1f - k) * (1f - k);
        root.anchoredPosition = new Vector2((1f - group.alpha) * -40f, 0f);
        if (InviteShowing && now > popupUntil) popup.gameObject.SetActive(false);
    }

    static void Build()
    {
        if (go != null) return;
        Ui.Build();
        go = new GameObject("FIHSoccer Lobby");
        Object.DontDestroyOnLoad(go);
        var canvas = go.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 32010; // over the home screen's column
        var scaler = go.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 0.5f;
        go.AddComponent<GraphicRaycaster>();
        group = go.AddComponent<CanvasGroup>();
        root = Ui.Node(go.transform, "Lobby");
        root.anchorMin = Vector2.zero; root.anchorMax = Vector2.one; root.offsetMin = root.offsetMax = Vector2.zero;
        popup = Ui.Node(go.transform, "Invite popup");
        Ui.Anchor(popup, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-48f, -110f), new Vector2(560f, 168f));
        popup.gameObject.SetActive(false);
        go.SetActive(false);
    }

    // ---------------------------------------------------------------- the lobby
    static void Rebuild()
    {
        builtVersion = Party.Version;
        nextRebuild = Time.unscaledTime + 2f; // the invite list and names refresh now and then
        for (int i = root.childCount - 1; i >= 0; i--) Object.Destroy(root.GetChild(i).gameObject);
        bool host = Party.IsHost;
        var me = Party.Self;

        // a dark scrim over the left of the stadium (your Flippy stays visible on the right)
        var scrim = Ui.At(root, "Scrim", 0f, 0f, 1300f, 1080f);
        var tex = Fx.Texture(256, 1, (x, y) => new Color32(4, 8, 18, (byte)(Mathf.Clamp01(1.15f - x / 255f * 1.1f) * 225)), true);
        var ri = scrim.gameObject.AddComponent<RawImage>();
        ri.texture = tex;
        ri.raycastTarget = true;

        // header
        var title = Ui.Label(root, "<color=#3DFF7A>LOBBY</color>", Ui.semiBold, 64f, Color.white, 92f, 52f, 600f, 80f);
        title.richText = true;
        title.characterSpacing = 4f;
        string hostName = Net.Name(Party.HostId);
        string sub = Party.Members.Count == 0 ? $"Joining {hostName}'s lobby…" : host ? "Your lobby  ·  friends join from JOIN FRIENDS on their FIH Soccer home screen" : $"{hostName}'s lobby";
        Ui.Label(root, sub, Ui.medium, 21f, Ui.Dim, 96f, 128f, 1150f, 30f);

        // players
        var pc = Ui.At(root, "Players", 92f, 182f, 660f, 618f);
        Ui.Fill(pc, Ui.rounded, Card, true);
        Ui.Label(pc, $"PLAYERS", Ui.semiBold, 18f, Ui.Dim, 28f, 22f, 300f, 26f).characterSpacing = 6f;
        Ui.Label(pc, $"{Party.Members.Count} / {Party.Max}", Ui.semiBold, 18f, Ui.Accent, 28f, 22f, 604f, 26f, TextAlignmentOptions.MidlineRight);
        float y = 64f;
        for (int i = 0; i < Party.Max; i++)
        {
            var row = Ui.At(pc, "Row", 18f, y, 624f, 62f);
            if (i < Party.Members.Count)
            {
                var m = Party.Members[i];
                Ui.Fill(row, Ui.rounded, Fx.C(1f, 1f, 1f, m.Id == Net.Me ? 0.09f : 0.05f));
                var av = Ui.At(row, "Avatar", 12f, 9f, 44f, 44f);
                Ui.Fill(av, Ui.circle, m.Team == 0 ? Arena.Red : Arena.Blue);
                Ui.Label(av, m.Name.Length > 0 ? m.Name.Substring(0, 1).ToUpperInvariant() : "?", Ui.semiBold, 22f, Color.white, 0f, 0f, 44f, 44f, TextAlignmentOptions.Center);
                var name = Ui.Label(row, m.Name + (m.Id == Net.Me ? "  <color=#ffffff80>(you)</color>" : ""), Ui.semiBold, 22f, Color.white, 72f, 0f, 330f, 62f);
                name.richText = true;
                name.overflowMode = TextOverflowModes.Ellipsis;
                bool isHost = m.Id == Party.HostId;
                string tag = isHost ? "HOST" : m.Ready ? "READY" : "NOT READY";
                var tagC = isHost ? Fx.C(1f, 0.82f, 0.24f) : m.Ready ? Ui.Accent : Ui.Dim;
                var chip = Ui.At(row, "Tag", 470f, 15f, 140f, 32f);
                Ui.Fill(chip, Ui.rounded, Fx.C(tagC.r, tagC.g, tagC.b, 0.16f));
                Ui.Label(chip, tag, Ui.semiBold, 14f, tagC, 0f, 0f, 140f, 32f, TextAlignmentOptions.Center).characterSpacing = 3f;
                Ui.Label(row, m.Team == 0 ? "RED" : "BLUE", Ui.semiBold, 14f, m.Team == 0 ? Arena.Red : Arena.Blue, 0f, 0f, 452f, 62f, TextAlignmentOptions.MidlineRight).characterSpacing = 4f;
            }
            else
            {
                Ui.Fill(row, Ui.rounded, Line);
                Ui.Label(row, i == Party.Members.Count && host ? "Open slot  ·  invite a friend" : "Open slot", Ui.medium, 17f, Fx.C(1f, 1f, 1f, 0.3f), 72f, 0f, 500f, 62f);
            }
            y += 68f;
        }

        // the match settings (the host's) and your team
        var sc = Ui.At(root, "Match", 776f, 182f, 470f, 618f);
        Ui.Fill(sc, Ui.rounded, Card, true);
        Ui.Label(sc, "MATCH", Ui.semiBold, 18f, Ui.Dim, 28f, 22f, 300f, 26f).characterSpacing = 6f;
        if (!host) Ui.Label(sc, "set by the host", Ui.medium, 15f, Ui.Dim, 28f, 22f, 414f, 26f, TextAlignmentOptions.MidlineRight);
        float sy = 70f;
        Seg(sc, "LENGTH", ref sy, new[] { "3 min", "5 min", "10 min" }, Party.SMinutes <= 3 ? 0 : Party.SMinutes <= 5 ? 1 : 2, host, i => { Match.SetMinutes(i == 0 ? 3 : i == 1 ? 5 : 10); Party.SettingsChanged(); });
        Seg(sc, "BALL", ref sy, Match.BallSizeNames, Party.SBall, host, i => { Match.SetBallSize(i); Party.SettingsChanged(); });
        Seg(sc, "CPU PLAYERS", ref sy, Bots.Sizes, Math.Clamp(Party.SSize, 0, 3), host, i => { Plugin.TeamSize.Value = i; Party.SettingsChanged(); });
        Seg(sc, "CPU LEVEL", ref sy, Bots.Levels, Math.Clamp(Party.SLevel, 0, 3), host, i => { Plugin.CpuLevel.Value = i; Party.SettingsChanged(); });
        sy += 10f;
        Ui.Fill(Ui.At(sc, "Line", 28f, sy, 414f, 1f), null, Line);
        sy += 18f;
        Ui.Label(sc, "YOUR TEAM", Ui.semiBold, 16f, Ui.Dim, 28f, sy, 300f, 24f).characterSpacing = 5f;
        sy += 30f;
        if (me != null)
        {
            Team(sc, 28f, sy, 0, me.Team == 0);
            Team(sc, 240f, sy, 1, me.Team == 1);
        }

        // the bottom bar
        float by = 828f;
        if (Party.Launching)
        {
            var b = Ui.At(root, "Launching", 92f, by, 1154f, 96f);
            Ui.Fill(b, Ui.rounded, Fx.C(0.24f, 1f, 0.48f, 0.16f));
            Ui.Label(b, host ? "LOADING THE STADIUM…" : $"{hostName.ToUpperInvariant()} PRESSED START  ·  GET READY", Ui.semiBold, 30f, Ui.Accent, 0f, 0f, 1154f, 96f, TextAlignmentOptions.Center).characterSpacing = 6f;
        }
        else if (host)
        {
            int ready = Party.ReadyCount(), n = Party.Members.Count;
            Big(root, "START MATCH", n > 1 ? $"{ready} of {n} ready" : "or wait for friends", 92f, by, 560f, Ui.Accent, Ui.AccentText, Party.Start);
            Big(root, "INVITE FRIENDS", "who's online", 670f, by, 340f, Ui.Glass, Color.white, () => { invitesOpen = !invitesOpen; Party.SettingsChanged(); });
            Big(root, "LEAVE", "close the lobby", 1028f, by, 218f, Fx.C(0.6f, 0.12f, 0.15f, 0.85f), Color.white, Party.Leave);
        }
        else
        {
            bool r = me != null && me.Ready;
            Big(root, r ? "READY!" : "READY?", r ? "waiting for the host to start" : "press when you're set", 92f, by, 560f, r ? Ui.Accent : Ui.Glass, r ? Ui.AccentText : Color.white, Party.ToggleReady);
            Big(root, "LEAVE", "back to the menu", 670f, by, 280f, Fx.C(0.6f, 0.12f, 0.15f, 0.85f), Color.white, Party.Leave);
        }
        Ui.Label(root, "Nobody loads into a world until START: then everyone lands in the stadium together.", Ui.medium, 16f, Fx.C(1f, 1f, 1f, 0.4f), 96f, 948f, 1150f, 26f);

        if (host && invitesOpen && !Party.Launching) Invites();
    }

    static void Seg(RectTransform parent, string label, ref float y, string[] names, int sel, bool live, Action<int> pick)
    {
        Ui.Label(parent, label, Ui.semiBold, 14f, Ui.Dim, 28f, y, 300f, 20f).characterSpacing = 4f;
        y += 24f;
        var s = new Ui.Segmented(parent, 28f, y, 414f, 46f, names, live ? pick : (_ => { }), 17f);
        s.Select(sel);
        if (!live)
        {
            var cover = Ui.At(parent, "Locked", 28f, y, 414f, 46f);
            Ui.Fill(cover, Ui.rounded, Fx.C(0.03f, 0.055f, 0.1f, 0.45f), true);
        }
        y += 64f;
    }

    static void Team(RectTransform parent, float x, float y, int team, bool on)
    {
        var c = team == 0 ? Arena.Red : Arena.Blue;
        var b = Ui.At(parent, team == 0 ? "Red team" : "Blue team", x, y, 202f, 64f);
        var img = Ui.Fill(b, Ui.rounded, on ? c : Fx.C(c.r, c.g, c.b, 0.22f), true);
        Ui.Label(b, team == 0 ? "RED" : "BLUE", Ui.semiBold, 24f, Color.white, 0f, 0f, 202f, 64f, TextAlignmentOptions.Center).characterSpacing = 5f;
        Ui.Click(b.gameObject, img, () => Party.SetTeam(team));
    }

    static void Big(RectTransform parent, string text, string sub, float x, float y, float w, Color back, Color ink, Action click)
    {
        var b = Ui.At(parent, text, x, y, w, 96f);
        var img = Ui.Fill(b, Ui.rounded, back, true);
        Ui.Label(b, text, Ui.semiBold, 30f, ink, 0f, 14f, w, 40f, TextAlignmentOptions.Center).characterSpacing = 3f;
        Ui.Label(b, sub, Ui.medium, 15f, Fx.C(ink.r, ink.g, ink.b, 0.7f), 0f, 54f, w, 24f, TextAlignmentOptions.Center);
        Ui.Click(b.gameObject, img, click);
    }

    /// Friends to invite: the ones playing with FIH Soccer first (INVITE), the ones in the game without it (they need
    /// the mod), over the right side.
    static void Invites()
    {
        float W = root.rect.width > 100f ? root.rect.width : 1920f; // 16:10 screens are narrower in canvas units
        var p = Ui.At(root, "Invites", W - 600f, 182f, 560f, 742f);
        Ui.Fill(p, Ui.rounded, Fx.C(0.03f, 0.055f, 0.1f, 0.95f), true);
        Ui.Label(p, "INVITE FRIENDS", Ui.semiBold, 18f, Ui.Dim, 28f, 22f, 400f, 26f).characterSpacing = 6f;
        var x = Ui.At(p, "Close invites", 500f, 14f, 44f, 40f);
        var xi = Ui.Fill(x, Ui.rounded, Fx.C(1f, 1f, 1f, 0.08f), true);
        Ui.Label(x, "X", Ui.semiBold, 20f, Color.white, 0f, 0f, 44f, 40f, TextAlignmentOptions.Center);
        Ui.Click(x.gameObject, xi, () => { invitesOpen = false; Party.SettingsChanged(); });
        var rows = new List<(ulong id, string name, int kind)>(); // 2 with the mod, 1 in the game, 0 online
        foreach (var (id, app, _) in Net.OnlineFriends())
        {
            if (Party.Members.Exists(m => m.Id == id)) continue;
            bool inGame = app == Friends.App;
            bool mod = inGame && Net.FriendRichPresence(id, "fihsoccer").Length > 0;
            rows.Add((id, Net.Name(id), mod ? 2 : inGame ? 1 : 0));
        }
        rows.Sort((a, b) => a.kind != b.kind ? b.kind.CompareTo(a.kind) : string.Compare(a.name, b.name, StringComparison.OrdinalIgnoreCase));
        float y = 64f;
        int shown = 0;
        foreach (var (id, name, kind) in rows)
        {
            if (shown++ >= 9) break;
            var r = Ui.At(p, "Friend", 18f, y, 524f, 66f);
            Ui.Fill(r, Ui.rounded, Fx.C(1f, 1f, 1f, kind == 2 ? 0.07f : 0.03f));
            var n = Ui.Label(r, name, Ui.semiBold, 20f, kind == 2 ? Color.white : Ui.Dim, 18f, 6f, 330f, 32f);
            n.overflowMode = TextOverflowModes.Ellipsis;
            Ui.Label(r, kind == 2 ? "playing FIH Soccer" : kind == 1 ? "in Flipping is Hard  ·  needs FIH Soccer" : "online", Ui.medium, 14f, kind == 2 ? Ui.Accent : Ui.Dim, 18f, 36f, 360f, 22f);
            if (kind == 2)
            {
                bool sent = Party.Invited.Contains(id);
                var b = Ui.At(r, "Invite " + name, 384f, 13f, 126f, 40f);
                var bi = Ui.Fill(b, Ui.rounded, sent ? Ui.Soft : Ui.Accent, true);
                Ui.Label(b, sent ? "INVITED" : "INVITE", Ui.semiBold, 16f, sent ? Ui.Dim : Ui.AccentText, 0f, 0f, 126f, 40f, TextAlignmentOptions.Center).characterSpacing = 2f;
                ulong fid = id; string fname = name;
                Ui.Click(b.gameObject, bi, () => Party.Invite(fid, fname));
            }
            y += 72f;
        }
        if (rows.Count == 0) Ui.Label(p, "No friends online right now.", Ui.medium, 18f, Ui.Dim, 28f, 80f, 500f, 30f);
        Ui.Label(p, "Invites pop up on your friends' FIH Soccer home screen.", Ui.medium, 14f, Fx.C(1f, 1f, 1f, 0.4f), 28f, 700f, 500f, 24f);
    }

    // ---------------------------------------------------------------- the invite pop-up
    internal static void ShowInvite(ulong host, string name)
    {
        Build();
        popupHost = host;
        popupName = name;
        popupUntil = Time.unscaledTime + 20f;
        for (int i = popup.childCount - 1; i >= 0; i--) Object.Destroy(popup.GetChild(i).gameObject);
        var bg = Ui.At(popup, "Card", 0f, 0f, 560f, 168f);
        Ui.Fill(bg, Ui.rounded, Fx.C(0.03f, 0.055f, 0.1f, 0.96f), true);
        Ui.Fill(Ui.At(bg, "Bar", 0f, 0f, 8f, 168f), Ui.rounded, Ui.Accent);
        Ui.Label(bg, "LOBBY INVITE", Ui.semiBold, 15f, Ui.Accent, 30f, 18f, 400f, 22f).characterSpacing = 5f;
        var t = Ui.Label(bg, $"{name} invites you to a soccer lobby", Ui.semiBold, 23f, Color.white, 30f, 44f, 510f, 34f);
        t.overflowMode = TextOverflowModes.Ellipsis;
        var j = Ui.At(bg, "Join invite", 30f, 98f, 250f, 50f);
        var ji = Ui.Fill(j, Ui.rounded, Ui.Accent, true);
        Ui.Label(j, "JOIN", Ui.semiBold, 22f, Ui.AccentText, 0f, 0f, 250f, 50f, TextAlignmentOptions.Center).characterSpacing = 3f;
        Ui.Click(j.gameObject, ji, () => { popup.gameObject.SetActive(false); Party.Join(popupHost); });
        var l = Ui.At(bg, "Later", 296f, 98f, 234f, 50f);
        var li = Ui.Fill(l, Ui.rounded, Ui.Glass, true);
        Ui.Label(l, "LATER", Ui.semiBold, 22f, Color.white, 0f, 0f, 234f, 50f, TextAlignmentOptions.Center).characterSpacing = 3f;
        Ui.Click(l.gameObject, li, () => popup.gameObject.SetActive(false));
        popup.gameObject.SetActive(true);
        go.SetActive(true);
        Sfx.Play("reset", 0.5f);
        Plugin.Logger.LogInfo($"lobby: invite from {name}");
    }
}
