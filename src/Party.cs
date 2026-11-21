using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace FIHSoccer;

/// The pre-game lobby ("party"): a 2D lobby on the home screen, so nobody waits inside a world. The host's mod keeps
/// the list of players, the teams, who's ready and the match settings, and sends it to everyone over our own Steam P2P
/// channel (no Steam lobby and no game session until START). Friends find it in JOIN FRIENDS (our rich presence says
/// "hosting a lobby") or get an invite (the host's presence lists who's invited: a popup on their home screen).
/// START: the host loads the stadium (the multiplayer save hosts the game's lobby); once that lobby exists, its id goes
/// to every player, whose mod joins it the game's own way, and they land straight in the match on the team they chose.
/// The kickoff waits until everyone is in (or 50 s).
///   messages (30-34): join (guest -> host), state (host -> all), set team/ready (guest -> host), leave, go (lobby id)
internal static class Party
{
    internal enum Role { None, Host, Guest }

    internal sealed class Member
    {
        public ulong Id;
        public string Name = "";
        public int Team;
        public bool Ready;
        public float Seen;
    }

    const byte PJoin = 30, PState = 31, PSet = 32, PLeave = 33, PGo = 34;
    internal const int Max = 8;

    internal static Role Me = Role.None;
    internal static ulong HostId;
    internal static readonly List<Member> Members = new();
    internal static readonly HashSet<ulong> Invited = new();
    internal static bool Launching;   // the host pressed START: the stadium is loading
    internal static ulong LastHost;   // the host of the lobby this match came from (the way back after it)
    static ulong rejoin;              // after the match: open that lobby again (us) or join it (a friend's)
    static float rejoinAt;

    /// Full time with "back to the lobby": once we're on the home screen, the same lobby again.
    internal static void RejoinAfterMatch() { if (LastHost != 0) { rejoin = LastHost; rejoinAt = Time.unscaledTime + (LastHost == Net.Me ? 0.5f : 3f); } }
    internal static bool FromLobby;   // this load came from the 2D lobby (no in-game lobby menu after it)
    internal static int Version;      // bumped on every change (the lobby screen rebuilds)
    internal static int PreferredTeam = -1; // the team picked in the lobby, used when joining the match
    internal static int SMinutes = 5, SBall, SSize = 2, SLevel = 1; // the host's settings (as the guests see them)

    static float nextSend, lastHeard, joinGiveUp, launchedAt = -1f, worldAt = -1f, nextGo, nextWaitToast, nextInviteLook;
    static ulong goLobby;
    static bool listed; // a guest the host has put on its list (a state without us before that isn't a kick)
    static readonly Dictionary<ulong, float> inviteShown = new();

    internal static bool Active => Me != Role.None;
    internal static bool IsHost => Me == Role.Host;
    internal static Member Self => Members.Find(m => m.Id == Net.Me);

    static void Changed() { Version++; Friends.MarkNow(); }

    // ---------------------------------------------------------------- actions
    internal static void Host()
    {
        if (!Net.Ready()) { Ui.Toast("Steam isn't ready yet"); return; }
        Reset();
        Me = Role.Host;
        HostId = Net.Me;
        Members.Add(new Member { Id = Net.Me, Name = Net.Name(Net.Me), Team = 0, Ready = true, Seen = Time.unscaledTime });
        ReadSettings();
        Changed();
        Plugin.Logger.LogInfo("lobby: hosting");
    }

    internal static void Join(ulong host)
    {
        if (!Net.Ready() || host == 0 || host == Net.Me) return;
        Reset();
        Me = Role.Guest;
        HostId = host;
        joinGiveUp = Time.unscaledTime + 20f;
        lastHeard = Time.unscaledTime;
        Net.Accept(host);
        Send(host, w => { w.Write(PJoin); });
        Changed();
        Plugin.Logger.LogInfo($"lobby: joining {Net.Name(host)}'s");
    }

    internal static void Leave()
    {
        if (!Active) return;
        if (IsHost) { foreach (var m in Members) if (m.Id != Net.Me) Send(m.Id, w => w.Write(PLeave)); }
        else Send(HostId, w => w.Write(PLeave));
        Plugin.Logger.LogInfo("lobby: left");
        Reset();
        Changed();
    }

    static void Reset()
    {
        listed = false;
        Me = Role.None;
        HostId = 0;
        Members.Clear();
        Invited.Clear();
        Launching = false;
        launchedAt = worldAt = -1f;
        goLobby = 0;
    }

    internal static void SetTeam(int team)
    {
        var s = Self;
        if (s == null) return;
        s.Team = team;
        if (IsHost) Broadcast(); else SendSet();
        Changed();
    }

    internal static void ToggleReady()
    {
        var s = Self;
        if (s == null || IsHost) return;
        s.Ready = !s.Ready;
        SendSet();
        Changed();
    }

    internal static void Invite(ulong id, string name)
    {
        if (!IsHost) return;
        Invited.Add(id);
        Net.Accept(id);
        Send(id, w => w.Write(PState)); // opens the P2P way to them (an empty state: they ignore it)
        Ui.Toast($"Invited {name}: it pops up on their FIH Soccer home screen");
        Changed();
    }

    /// The host's settings changed (the lobby screen's buttons): everyone sees them.
    internal static void SettingsChanged() { if (IsHost) { ReadSettings(); Broadcast(); Changed(); } }

    static void ReadSettings()
    {
        SMinutes = Match.Minutes; SBall = Match.BallSizeIndex; SSize = Plugin.TeamSize.Value; SLevel = Plugin.CpuLevel.Value;
    }

    internal static int ReadyCount() { int n = 0; foreach (var m in Members) if (m.Ready) n++; return n; }

    /// START (host): load the stadium; the players follow once the game's lobby exists.
    internal static void Start()
    {
        if (!IsHost || Launching) return;
        Launching = true;
        FromLobby = true;
        launchedAt = Time.unscaledTime;
        PreferredTeam = Self?.Team ?? 0;
        Broadcast();
        Changed();
        Plugin.Logger.LogInfo($"lobby: START with {Members.Count} players");
        LoadScreen.QuickStart(true);
    }

    // ---------------------------------------------------------------- every frame
    internal static void Tick()
    {
        if (!Net.Ready()) return;
        float now = Time.unscaledTime;
        if (Active) LastHost = HostId;
        if (!Active && rejoin != 0 && MenuHook.InMenu && HomeUI.AtHome && !LoadScreen.Showing && now >= rejoinAt)
        {
            ulong h = rejoin;
            rejoin = 0;
            if (h == Net.Me) Host(); else Join(h);
            Plugin.Logger.LogInfo("lobby: back after the match");
        }
        if (!Active) { LookForInvites(now); return; }
        if (IsHost)
        {
            if (now >= nextSend)
            {
                nextSend = now + 1f;
                if (!Launching) WelcomeKnockers();
                Broadcast();
                // players we haven't heard from in 10 s are gone
                if (Members.RemoveAll(m => m.Id != Net.Me && now - m.Seen > 10f) > 0) Changed();
            }
            if (Launching) HostLaunch(now);
        }
        else
        {
            if (now >= nextSend) { nextSend = now + 1f; if (Members.Count == 0) Send(HostId, w => w.Write(PJoin)); else SendSet(); }
            if (Members.Count == 0 && now > joinGiveUp) { Ui.Toast("Couldn't reach that lobby"); Reset(); Changed(); }
            else if (Members.Count > 0 && now - lastHeard > 10f) { Ui.Toast("The lobby closed"); Reset(); Changed(); }
        }
    }

    /// Friends whose presence says they want to join us: say hello first (the P2P messages need both sides to have
    /// talked), the state goes out every second anyway.
    static void WelcomeKnockers()
    {
        foreach (var (id, app, _) in Net.OnlineFriends())
        {
            if (app != Friends.App || Members.Exists(m => m.Id == id)) continue;
            var p = Net.FriendRichPresence(id, "fihsoccer").Split('|');
            if (p.Length > 3 && ulong.TryParse(p[3], out var h) && h == Net.Me) { Net.Accept(id); SendState(id); }
        }
    }

    static void HostLaunch(float now)
    {
        if (EHS.PlayerRef.LocalPlayer != null && worldAt < 0f) worldAt = now;
        ulong lobby = Net.CurrentLobby();
        if (lobby != 0 && now >= nextGo && worldAt > 0f)
        {
            nextGo = now + 2f;
            goLobby = lobby;
            foreach (var m in Members) if (m.Id != Net.Me) Send(m.Id, w => { w.Write(PGo); w.Write(lobby); });
        }
        if (worldAt < 0f) { if (now - launchedAt > 90f) { Reset(); Changed(); } return; }
        // the kickoff once everyone's in the match (or after 50 s)
        int want = Members.Count - 1, here = 0;
        foreach (var m in Members) if (m.Id != Net.Me && Match.Peers.TryGetValue(m.Id, out var p) && p.Joined) here++;
        if (Match.Exists && Match.IsHost && Match.Phase == Phase.Warmup && !LoadScreen.Showing && (here >= want || now - worldAt > 50f))
        {
            Match.StartFromLobby();
            Ui.Toast(want > 0 ? "Everyone's here: kickoff!" : "Kickoff!");
            Plugin.Logger.LogInfo($"lobby: kickoff with {here} of {want} players in");
            Reset();
            Changed();
        }
        else if (now >= nextWaitToast && want > here && !LoadScreen.Showing)
        {
            nextWaitToast = now + 5f;
            Ui.Toast($"Waiting for {want - here} player{(want - here == 1 ? "" : "s")} to load the stadium…");
        }
    }

    static void LookForInvites(float now)
    {
        if (now < nextInviteLook || !MenuHook.InMenu || LobbyScreen.InviteShowing) return;
        nextInviteLook = now + 3f;
        foreach (var (id, app, _) in Net.OnlineFriends())
        {
            if (app != Friends.App) continue;
            var inv = Net.FriendRichPresence(id, "fihsoccer_inv");
            if (inv.Length == 0 || !inv.Contains(Net.Me.ToString())) continue;
            if (inviteShown.TryGetValue(id, out var t) && now - t < 90f) continue;
            inviteShown[id] = now;
            LobbyScreen.ShowInvite(id, Net.Name(id));
            return;
        }
    }

    // ---------------------------------------------------------------- messages
    static void Send(ulong to, Action<BinaryWriter> write)
    {
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms)) write(w);
        var b = ms.ToArray();
        Net.Send(to, b, b.Length, true);
    }

    static void Broadcast()
    {
        foreach (var m in Members) if (m.Id != Net.Me) SendState(m.Id);
    }

    static void SendState(ulong to)
    {
        Send(to, w =>
        {
            w.Write(PState);
            w.Write(HostId);
            w.Write((byte)(Launching ? 1 : 0));
            w.Write((byte)SMinutes); w.Write((byte)SBall); w.Write((byte)SSize); w.Write((byte)SLevel);
            w.Write((byte)Members.Count);
            foreach (var m in Members) { w.Write(m.Id); w.Write((byte)m.Team); w.Write(m.Ready); }
        });
    }

    static void SendSet()
    {
        var s = Self;
        if (s == null) return;
        Send(HostId, w => { w.Write(PSet); w.Write((byte)s.Team); w.Write(s.Ready); });
    }

    /// From Match's receive loop: the lobby's messages (types 30-34), from anyone (they're not match peers yet).
    internal static void Handle(ulong from, byte type, BinaryReader r)
    {
        float now = Time.unscaledTime;
        switch (type)
        {
            case PJoin:
                if (!IsHost || Launching) return;
                if (!Members.Exists(m => m.Id == from))
                {
                    if (Members.Count >= Max) return;
                    var reds = Members.FindAll(m => m.Team == 0).Count;
                    Members.Add(new Member { Id = from, Name = Net.Name(from), Team = reds * 2 > Members.Count ? 1 : 0, Seen = now });
                    Sfx.Play("ding", 0.5f);
                    Ui.Toast($"{Net.Name(from)} joined your lobby");
                    Changed();
                }
                Members.Find(m => m.Id == from).Seen = now;
                SendState(from);
                break;
            case PSet:
            {
                if (!IsHost) return;
                var m = Members.Find(x => x.Id == from);
                if (m == null) { Handle(from, PJoin, r); return; }
                int team = r.ReadByte(); bool ready = r.ReadBoolean();
                m.Seen = now;
                if (m.Team != team || m.Ready != ready) { m.Team = team; m.Ready = ready; Changed(); }
                break;
            }
            case PState:
            {
                if (Me != Role.Guest || from != HostId || r.BaseStream.Length < 2) return;
                ulong host = r.ReadUInt64();
                bool launching = r.ReadByte() == 1;
                SMinutes = r.ReadByte(); SBall = r.ReadByte(); SSize = r.ReadByte(); SLevel = r.ReadByte();
                int n = r.ReadByte();
                var mine = Self;
                int myTeam = mine?.Team ?? -1; bool myReady = mine?.Ready ?? false;
                bool first = Members.Count == 0;
                Members.Clear();
                for (int i = 0; i < n; i++)
                {
                    var m = new Member { Id = r.ReadUInt64(), Team = r.ReadByte(), Ready = r.ReadBoolean(), Seen = now };
                    m.Name = Net.Name(m.Id);
                    if (m.Id == Net.Me && myTeam >= 0) { m.Team = myTeam; m.Ready = myReady; } // ours wins until the host has it
                    Members.Add(m);
                }
                if (!Members.Exists(m => m.Id == Net.Me))
                {
                    // not on the list yet (the host's hello came before our join): keep knocking
                    if (listed) { Ui.Toast("You left the lobby"); Reset(); Changed(); return; }
                    Members.Clear();
                    lastHeard = now;
                    return;
                }
                listed = true;
                lastHeard = now;
                if (launching && !Launching) Ui.Toast($"{Net.Name(host)} pressed START: loading the stadium…");
                Launching = launching;
                if (first) { Sfx.Play("ding", 0.5f); Plugin.Logger.LogInfo($"lobby: in {Net.Name(host)}'s"); }
                Changed();
                break;
            }
            case PLeave:
                if (IsHost) { if (Members.RemoveAll(m => m.Id == from) > 0) { Ui.Toast($"{Net.Name(from)} left"); Changed(); } }
                else if (from == HostId) { Ui.Toast("The host closed the lobby"); Reset(); Changed(); }
                break;
            case PGo:
            {
                if (Me != Role.Guest || from != HostId) return;
                ulong lobby = r.ReadUInt64();
                PreferredTeam = Self?.Team ?? -1;
                string host = Net.Name(HostId);
                Plugin.Logger.LogInfo($"lobby: GO, joining {host}'s game lobby {lobby}");
                Reset();
                FromLobby = true;
                Changed();
                Friends.Join(lobby, host);
                break;
            }
        }
    }

    /// For our rich presence: the lobby we're in (its host), and how full it is.
    internal static string PresenceTag => Active ? $"{HostId}|{Math.Max(1, Members.Count)}" : "0|0";
    internal static string InviteTag => IsHost && !Launching && Invited.Count > 0 ? string.Join(",", Invited) : "";
}
