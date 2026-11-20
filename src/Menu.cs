using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace FIHSoccer;

/// The soccer menu (X by default), which is also the lobby screen. Glass panel on the left, two columns: the match or
/// the lobby on the left (start, rematch, teams, invite friends, who's in and who has the mod), the match settings
/// (whoever sets the match up), switches and graphics on the right.
/// - Solo: START MATCH or training.
/// - Hosting a lobby (HOST A MATCH): invite friends, see who's in with FIH Soccer, START MATCH when everyone's there.
/// - In a friend's lobby: waiting for them to start (their START puts you in the match).
/// - After full time everyone stays at the stadium: REMATCH (the host) or waiting, or back to the normal world.
internal static class Menu
{
    static GameObject root;
    static RectTransform panel;
    static bool open, dirty = true;
    static float nextLook;
    static string lastSig = "";
    internal static bool IsOpen => open;

    const float W = 864f, LX = 28f, LW = 392f, RX = 452f, RW = 384f;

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

    internal static void Open() { if (!open) Toggle(); else MarkDirty(); }
    internal static void Close() { if (open) Toggle(); }

    internal static void MarkDirty() => dirty = true;

    internal static void Tick()
    {
        if (!open) return;
        Cursor.lockState = CursorLockMode.None; // the game grabs the cursor back every frame (kit trap 6)
        Cursor.visible = true;
        float now = Time.unscaledTime;
        if (now >= nextLook)
        {
            // the lobby changes without telling us (someone joins, leaves, gets the mod's hello through)
            nextLook = now + 1f;
            string sig = Signature();
            if (sig != lastSig) { lastSig = sig; dirty = true; }
        }
        if (dirty) Rebuild();
    }

    static string Signature()
    {
        if (!Net.Ready()) return "";
        ulong lobby = Net.CurrentLobby();
        var sb = new System.Text.StringBuilder();
        sb.Append(lobby).Append(':').Append(Net.LobbyOwner(lobby)).Append(':').Append(Match.Peers.Count);
        foreach (var id in Net.LobbyMembers(lobby)) sb.Append(',').Append(id);
        if (lobby != 0 && Net.LobbyOwner(lobby) == Net.Me) sb.Append('/').Append(Friends.InviteSignature(lobby));
        return sb.ToString();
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
        Ui.Anchor(panel, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(48f, 0f), new Vector2(W, 700f));
        Ui.Fill(panel, Ui.rounded, Ui.Back, true);
        float y = 24f;

        // title: the logo colours split down the middle
        var title = Ui.Label(panel, "<color=#FF3348>FIH</color> <color=#33FF66>SOCCER</color>", Ui.semiBold, 34f, Color.white, LX, y, 400f, 44f);
        title.richText = true;
        Ui.Label(panel, Ui.KeyName(Plugin.MenuKey.Value) + " closes", Ui.medium, 15f, Ui.Dim, LX, y + 8f, W - 2f * LX, 30f, TextAlignmentOptions.MidlineRight);
        y += 62f;

        ulong lobby = Net.Ready() ? Net.CurrentLobby() : 0;
        ulong owner = lobby != 0 ? Net.LobbyOwner(lobby) : 0;
        bool guest = lobby != 0 && owner != 0 && owner != Net.Me; // in a friend's lobby
        bool hosting = lobby != 0 && !guest;                         // our own lobby
        bool picks = Match.Exists ? Match.IsHost : !guest;          // who sets the match up

        float ly = y;
        if (!Match.Exists)
        {
            if (guest) Waiting(ref ly, lobby, owner);
            else if (hosting) HostLobby(ref ly, lobby, owner);
            else Solo(ref ly);
        }
        else if (Match.Phase == Phase.Warmup) LobbyPitch(ref ly, lobby, owner, hosting);
        else InMatch(ref ly, lobby, owner, hosting);

        float ry = y;
        if (picks) Settings(ref ry, RX, RW);
        else
        {
            Ui.Section(panel, "MATCH SETTINGS", RX, ry, RW); ry += 28f;
            Ui.Label(panel, "The host picks the match length, the ball and the CPUs.", Ui.medium, 15f, Ui.Dim, RX, ry, RW, 40f).enableWordWrapping = true;
            ry += 54f;
        }
        Ui.Section(panel, "SWITCHES", RX, ry, RW); ry += 28f;
        SwitchRow("Double jump on the pitch", Plugin.DoubleJump, RX, ry, RW); ry += 40f;
        SwitchRow("Fire on fast balls", Plugin.Fire, RX, ry, RW); ry += 50f;
        Ui.Section(panel, "GRAPHICS (ONLY YOUR GAME)", RX, ry, RW); ry += 28f;
        SwitchRow("Cloth nets (next pitch)", Plugin.ClothNets, RX, ry, RW); ry += 40f;
        SwitchRow("Ultra realistic", Plugin.Ultra, RX, ry, RW); ry += 40f;
        SwitchRow("Stadium daylight", Plugin.StadiumDaylight, RX, ry, RW); ry += 40f;

        // the column divider
        var line = Ui.At(panel, "Divider", RX - 18f, y, 1f, Mathf.Max(ly, ry) - y);
        Ui.Fill(line, null, Fx.C(1f, 1f, 1f, 0.08f));
        panel.sizeDelta = new Vector2(W, Mathf.Max(420f, Mathf.Max(ly, ry) + 30f));
    }

    // ---------------------------------------------------------------- the left column

    static void Solo(ref float y)
    {
        Ui.Label(panel, "A match up in the sky, against the CPUs. To play with friends, use HOST A MATCH on the home screen.", Ui.medium, 16f, Ui.Ink, LX, y, LW, 44f).enableWordWrapping = true;
        y += 60f;
        Button("START MATCH", LX, y, LW, 62f, Ui.Accent, Ui.AccentText, StartMatch, 24f);
        y += 74f;
        Button("Training: the basics", LX, y, LW, 46f, Ui.Glass, Color.white, Training.Start);
        y += 58f;
    }

    static void HostLobby(ref float y, ulong lobby, ulong owner)
    {
        Ui.Label(panel, "YOUR LOBBY", Ui.semiBold, 24f, Ui.Accent, LX, y, LW, 32f).characterSpacing = 3f;
        y += 34f;
        Ui.Label(panel, "Invite your friends and wait for them here. Nothing starts until you press START.", Ui.medium, 16f, Ui.Ink, LX, y, LW, 44f).enableWordWrapping = true;
        y += 58f;
        Button("START MATCH", LX, y, LW, 62f, Ui.Accent, Ui.AccentText, StartMatch, 24f);
        y += 74f;
        InviteList(ref y, lobby);
        LobbyList(ref y, lobby, owner);
    }

    /// The lobby on the pitch: everyone warms up (no clock, no CPUs) until the host presses START MATCH.
    static void LobbyPitch(ref float y, ulong lobby, ulong owner, bool hosting)
    {
        if (Match.IsHost)
        {
            Ui.Label(panel, "YOUR LOBBY", Ui.semiBold, 24f, Ui.Accent, LX, y, LW, 32f).characterSpacing = 3f;
            y += 34f;
            Ui.Label(panel, hosting ? "Warm up on the pitch while your friends join. Nothing starts until you press START." : "Warm up on the pitch. You're solo: HOST A MATCH on the home screen to play with friends.",
                Ui.medium, 16f, Ui.Ink, LX, y, LW, 44f).enableWordWrapping = true;
            y += 58f;
            Button("START MATCH", LX, y, LW, 62f, Ui.Accent, Ui.AccentText, () => { Match.StartFromLobby(); Close(); }, 24f);
            y += 74f;
        }
        else WaitBox(ref y, $"Waiting for {Net.Name(Match.Host)}", "Warm up on the pitch: their START begins the match.");

        if (!Match.Joined)
        {
            Button("Join RED", LX, y, LW / 2f - 6f, 50f, Arena.Red, Color.white, () => { Match.Join(0); Close(); });
            Button("Join BLUE", LX + LW / 2f + 6f, y, LW / 2f - 6f, 50f, Arena.Blue, Color.white, () => { Match.Join(1); Close(); });
            y += 64f;
        }
        else
        {
            Ui.Section(panel, "YOUR TEAM", LX, y, LW); y += 26f;
            var team = new Ui.Segmented(panel, LX, y, LW, 42f, new[] { "RED", "BLUE" }, i => Match.SetTeam(i));
            team.Select(Match.MyTeam);
            y += 56f;
        }
        if (hosting && Match.IsHost) InviteList(ref y, lobby);
        if (lobby != 0) LobbyList(ref y, lobby, owner);
        if (Match.Joined)
        {
            Button("Back to the world", LX, y, LW, 42f, Ui.Glass, Color.white, Match.Leave);
            y += 54f;
        }
    }

    /// Friends online, with INVITE: a Steam lobby invite each (no overlay needed), plus Steam's own window.
    static void InviteList(ref float y, ulong lobby)
    {
        Ui.Section(panel, "INVITE FRIENDS", LX, y, LW); y += 28f;
        var list = Friends.Invitable(lobby);
        int n = 0;
        foreach (var f in list)
        {
            if (n++ >= 5) break;
            var dot = Ui.At(panel, "Dot", LX, y + 11f, 12f, 12f);
            Ui.Fill(dot, Ui.circle, f.Mod ? Ui.Accent : f.InGame ? Color.white : Ui.Dim);
            string tag = f.Mod ? "  <color=#3DFF7A>FIH Soccer</color>" : f.InGame ? "  <alpha=#80>in FIH" : "";
            var name = Ui.Label(panel, f.Name + tag, Ui.medium, 17f, Ui.Ink, LX + 22f, y, LW - 140f, 34f);
            name.richText = true;
            name.overflowMode = TextOverflowModes.Ellipsis;
            bool sent = Friends.Sent(f.Id);
            ulong id = f.Id;
            string who = f.Name;
            Button(sent ? "SENT" : "INVITE", LX + LW - 108f, y + 2f, 108f, 30f, sent ? Ui.Soft : Ui.Accent, sent ? Ui.Dim : Ui.AccentText,
                () => Friends.InviteFriend(id, who), 15f);
            y += 38f;
        }
        if (list.Count == 0)
        {
            Ui.Label(panel, Net.Ready() ? "No friends online right now." : "Waiting for Steam…", Ui.medium, 15f, Ui.Dim, LX, y, LW, 28f);
            y += 32f;
        }
        else if (list.Count > 5)
        {
            Ui.Label(panel, $"+{list.Count - 5} more online: use Steam's window", Ui.medium, 14f, Ui.Dim, LX + 22f, y, LW, 24f);
            y += 26f;
        }
        Button("Steam invite window", LX, y + 4f, LW, 36f, Ui.Glass, Color.white, Friends.Invite, 16f);
        y += 54f;
    }

    static void Waiting(ref float y, ulong lobby, ulong owner)
    {
        WaitBox(ref y, $"Waiting for {Net.Name(owner)}", "When they press START, you're put in the match.");
        LobbyList(ref y, lobby, owner);
        if (!Match.Peers.ContainsKey(owner))
        {
            Ui.Label(panel, "The host doesn't have FIH Soccer (or it's still connecting).", Ui.medium, 14f, Ui.Dim, LX, y, LW, 40f).enableWordWrapping = true;
            y += 44f;
        }
    }

    static void InMatch(ref float y, ulong lobby, ulong owner, bool hosting)
    {
        string host = Match.IsHost ? "Your match" : $"{Net.Name(Match.Host)}'s match";
        string phase = Match.Phase switch { Phase.Kickoff => "kickoff", Phase.Live => "playing", Phase.Goal => "goal!", Phase.Warmup => "lobby", _ => "full time" };
        Ui.Label(panel, $"{host}  ·  {phase}", Ui.medium, 17f, Ui.Ink, LX, y, LW, 26f);
        y += 36f;

        if (Match.Phase == Phase.Over)
        {
            var score = Ui.Label(panel, $"FULL TIME   <color=#FF4A5C>{Match.ScoreR}</color>  -  <color=#4A8CFF>{Match.ScoreB}</color>", Ui.semiBold, 28f, Color.white, LX, y, LW, 40f);
            score.richText = true;
            y += 50f;
            if (Match.IsHost)
            {
                Button("REMATCH", LX, y, LW, 62f, Ui.Accent, Ui.AccentText, () => { Match.Restart(); Close(); }, 24f);
                y += 74f;
            }
            else WaitBox(ref y, $"Waiting for {Net.Name(Match.Host)}", "Their REMATCH puts everyone back on the pitch.");
        }

        if (!Match.Joined)
        {
            Button("Join RED", LX, y, LW / 2f - 6f, 54f, Arena.Red, Color.white, () => { Match.Join(0); Close(); });
            Button("Join BLUE", LX + LW / 2f + 6f, y, LW / 2f - 6f, 54f, Arena.Blue, Color.white, () => { Match.Join(1); Close(); });
            y += 70f;
        }
        else
        {
            Ui.Section(panel, "YOUR TEAM", LX, y, LW); y += 26f;
            var team = new Ui.Segmented(panel, LX, y, LW, 44f, new[] { "RED", "BLUE" }, i => Match.SetTeam(i));
            team.Select(Match.MyTeam);
            y += 58f;
            Button("Back to the pitch", LX, y, LW / 2f - 6f, 46f, Ui.Glass, Color.white, Match.BackToPitch);
            Button("Back to the world", LX + LW / 2f + 6f, y, LW / 2f - 6f, 46f, Ui.Glass, Color.white, Match.Leave);
            y += 58f;
        }

        if (Training.Active)
        {
            Ui.Section(panel, "TRAINING", LX, y, LW); y += 26f;
            Button("Previous drill", LX, y, LW / 2f - 6f, 46f, Ui.Glass, Color.white, () => Training.Skip(-1));
            Button("Next drill", LX + LW / 2f + 6f, y, LW / 2f - 6f, 46f, Ui.Accent, Ui.AccentText, () => Training.Skip(1));
            y += 58f;
            Button("Start again", LX, y, LW / 2f - 6f, 46f, Ui.Glass, Color.white, Training.Restart);
            Button("Play a match", LX + LW / 2f + 6f, y, LW / 2f - 6f, 46f, Ui.Glass, Color.white, () => { Training.Stop(); Match.Restart(); });
            y += 60f;
        }
        else if (Match.IsHost && Match.Phase != Phase.Over)
        {
            Button("Restart match", LX, y, LW, 46f, Ui.Accent, Ui.AccentText, Match.Restart);
            y += 58f;
            Button("Reset ball", LX, y, LW / 2f - 6f, 46f, Ui.Glass, Color.white, Match.ResetBall);
            Button("End match", LX + LW / 2f + 6f, y, LW / 2f - 6f, 46f, Fx.C(0.6f, 0.12f, 0.15f, 0.9f), Color.white, Match.End);
            y += 58f;
        }
        if (hosting && Match.IsHost)
        {
            Button("Invite friends (Steam window)", LX, y, LW, 42f, Ui.Glass, Color.white, Friends.Invite, 16f);
            y += 56f;
        }

        Ui.Section(panel, "PLAYERS", LX, y, LW); y += 28f;
        int n = 0;
        foreach (var (name, team, joined, _) in Match.Players())
        {
            if (n++ >= 6) break;
            var dot = Ui.At(panel, "Dot", LX, y + 7f, 14f, 14f);
            Ui.Fill(dot, Ui.circle, !joined ? Ui.Dim : team == 0 ? Arena.Red : Arena.Blue);
            Ui.Label(panel, name, Ui.medium, 16f, Ui.Ink, LX + 24f, y, LW - 120f, 28f);
            Ui.Label(panel, !joined ? "watching" : team == 0 ? "red" : "blue", Ui.medium, 15f, Ui.Dim, LX, y, LW, 28f, TextAlignmentOptions.MidlineRight);
            y += 30f;
        }
        int cpuR = Bots.Count(0), cpuB = Bots.Count(1);
        if (cpuR + cpuB > 0)
        {
            var dot = Ui.At(panel, "Dot", LX, y + 7f, 14f, 14f);
            Ui.Fill(dot, Ui.circle, Ui.Dim);
            Ui.Label(panel, $"CPU  ·  {Bots.Levels[Bots.Level]}", Ui.medium, 16f, Ui.Ink, LX + 24f, y, LW - 120f, 28f);
            Ui.Label(panel, $"{cpuR} red, {cpuB} blue", Ui.medium, 15f, Ui.Dim, LX, y, LW, 28f, TextAlignmentOptions.MidlineRight);
            y += 30f;
        }
        if (Match.Peers.Count == 0)
        {
            Ui.Label(panel, lobby != 0 ? "No one else with FIH Soccer in your lobby yet." : "Playing solo: HOST A MATCH on the home screen to play with friends.", Ui.medium, 14f, Ui.Dim, LX, y, LW, 40f).enableWordWrapping = true;
            y += 44f;
        }
    }

    static void StartMatch()
    {
        Match.Start();
        if (Match.Exists) Close();
    }

    static void WaitBox(ref float y, string head, string line)
    {
        var box = Ui.At(panel, "Waiting", LX, y, LW, 86f);
        Ui.Fill(box, Ui.rounded, Fx.C(0.24f, 1f, 0.48f, 0.13f));
        var dot = Ui.At(box, "Dot", 20f, 21f, 12f, 12f);
        Ui.Fill(dot, Ui.circle, Ui.Accent);
        Ui.Label(box, head, Ui.semiBold, 21f, Color.white, 42f, 10f, LW - 60f, 34f);
        Ui.Label(box, line, Ui.medium, 15f, Ui.Dim, 20f, 46f, LW - 36f, 28f).enableWordWrapping = true;
        y += 100f;
    }

    /// Everyone in the Steam lobby, with who has FIH Soccer (they've said hello) and who's the host.
    static void LobbyList(ref float y, ulong lobby, ulong owner)
    {
        var members = Net.LobbyMembers(lobby);
        Ui.Section(panel, $"IN THE LOBBY  ·  {members.Count + 1}", LX, y, LW); y += 28f;
        Member(ref y, Net.Name(Net.Me) + " (you)", owner == Net.Me, true);
        int n = 0, noMod = 0;
        foreach (var id in members)
        {
            bool mod = Match.Peers.ContainsKey(id);
            if (!mod) noMod++;
            if (n++ < 7) Member(ref y, Net.Name(id), id == owner, mod);
        }
        if (members.Count > 7)
        {
            Ui.Label(panel, $"+{members.Count - 7} more", Ui.medium, 14f, Ui.Dim, LX + 24f, y, LW, 24f);
            y += 26f;
        }
        y += 6f;
        if (members.Count == 0)
        {
            Ui.Label(panel, "Nobody else yet. Invite friends, or they find you under JOIN FRIENDS on their home screen.", Ui.medium, 14f, Ui.Dim, LX, y, LW, 40f).enableWordWrapping = true;
            y += 46f;
        }
        else if (noMod > 0)
        {
            Ui.Label(panel, "NO MOD: they can't play soccer until they install FIH Soccer (or it's still connecting).", Ui.medium, 14f, Ui.Dim, LX, y, LW, 40f).enableWordWrapping = true;
            y += 46f;
        }
    }

    static void Member(ref float y, string name, bool host, bool mod)
    {
        var dot = Ui.At(panel, "Dot", LX, y + 8f, 12f, 12f);
        Ui.Fill(dot, Ui.circle, mod ? Ui.Accent : Ui.Dim);
        Ui.Label(panel, name, Ui.medium, 17f, Ui.Ink, LX + 24f, y, LW - 170f, 28f).overflowMode = TextOverflowModes.Ellipsis;
        var tag = Ui.Label(panel, (host ? "HOST  ·  " : "") + (mod ? "FIH SOCCER" : "NO MOD"), Ui.semiBold, 13f, mod ? Ui.Accent : Ui.Dim, LX, y, LW, 28f, TextAlignmentOptions.MidlineRight);
        tag.characterSpacing = 3f;
        y += 31f;
    }

    // ---------------------------------------------------------------- the right column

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

    static void Button(string text, float x, float y, float w, float h, Color back, Color ink, Action click, float size = 19f)
    {
        var rt = Ui.At(panel, text, x, y, w, h);
        var img = Ui.Fill(rt, Ui.rounded, back, true);
        var l = Ui.Label(rt, text, Ui.semiBold, size, ink, 0f, 0f, w, h, TextAlignmentOptions.Center);
        if (size > 20f) l.characterSpacing = 3f;
        Ui.Click(rt.gameObject, img, () => { click(); MarkDirty(); });
    }
}
