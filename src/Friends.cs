using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace FIHSoccer;

/// Playing with friends: who has the mod, hosting, joining, inviting.
/// - Everyone with FIH Soccer marks themselves in Steam (rich presence "fihsoccer" = version|where|lobby), and a host
///   marks its lobby (lobby data "fihsoccer", the host, the player count), every few seconds (the game may clear
///   presence).
/// - JOIN FRIENDS (home screen) lists the Steam friends playing Flipping is Hard with the mod: hosting, in a soccer
///   lobby, or just playing, with JOIN when there's a lobby to join. Joining goes through the game's own Steam join
///   (the same as accepting an invite); the host's START then puts the joiner in the match.
/// - The host's lobby screen (the soccer menu) has Invite friends: the game's Steam invite overlay.
internal static class Friends
{
    internal const ulong App = 3826670;

    internal sealed class Friend
    {
        public ulong Id, Lobby;
        public string Name = "", Version = "", Where = "";
        public bool Hosting, SoccerLobby;
        public int Players;
    }

    internal static readonly List<Friend> List = new();
    internal static int OthersWithoutMod;
    internal static bool AutoJoinHost; // we joined someone's lobby to play: their next match takes us in
    static float nextMark, nextWait, joinAt = -999f;
    static bool logged;

    static string Where => Match.Exists && Match.Joined ? "match" : EHS.PlayerRef.LocalPlayer != null ? "world" : "menu";

    /// Every frame: keep our marks up, remind a joiner what's going on.
    internal static void Tick()
    {
        try { Marks(); }
        catch (Exception e) { if (!logged) { logged = true; Plugin.Logger.LogWarning("friends: " + e.Message); } }
    }

    static void Marks()
    {
        if (!Net.Ready()) return;
        float now = Time.unscaledTime;
        ulong lobby = 0;
        bool looked = false;
        if (now >= nextMark)
        {
            nextMark = now + 8f;
            lobby = Net.CurrentLobby();
            looked = true;
            Net.SetRichPresence("fihsoccer", $"{Plugin.Version}|{Where}|{lobby}");
            if (lobby != 0 && Net.LobbyOwner(lobby) == Net.Me)
            {
                Net.SetLobbyData(lobby, "fihsoccer", Plugin.Version);
                Net.SetLobbyData(lobby, "fihsoccer_host", Net.Me.ToString());
                Net.SetLobbyData(lobby, "fihsoccer_players", (Net.LobbyMembers(lobby).Count + 1).ToString());
            }
            if (lobby == 0 && now - joinAt > 90f) AutoJoinHost = false;
        }
        // waiting in a friend's world for their match: a reminder now and then (the soccer menu says it too)
        if (now < nextWait || Match.Exists || Menu.IsOpen || LoadScreen.Showing || MenuHook.InMenu || EHS.PlayerRef.LocalPlayer == null) return;
        nextWait = now + 15f;
        if (!looked) lobby = Net.CurrentLobby();
        ulong host = lobby != 0 ? Net.LobbyOwner(lobby) : 0;
        if (host != 0 && host != Net.Me && Match.Peers.ContainsKey(host))
            Ui.Toast($"Waiting for {Net.Name(host)} to start the match  ·  {Ui.KeyName(Plugin.MenuKey.Value)}: lobby");
    }

    /// Friends in Flipping is Hard right now: the ones with the mod in List, the rest counted.
    internal static void Scan()
    {
        List.Clear();
        OthersWithoutMod = 0;
        if (!Net.Ready()) return;
        foreach (var (id, gameLobby) in Net.FriendsInGame(App))
        {
            string presence = Net.FriendRichPresence(id, "fihsoccer");
            if (presence.Length == 0) Net.RequestFriendRichPresence(id); // it comes in a moment: the next scan reads it
            var parts = presence.Split('|');
            ulong lobby = gameLobby;
            if (lobby == 0 && parts.Length > 2) ulong.TryParse(parts[2], out lobby);
            string lobbyMark = "";
            if (lobby != 0)
            {
                Net.RequestLobbyData(lobby);
                lobbyMark = Net.LobbyData(lobby, "fihsoccer");
            }
            if (presence.Length == 0 && lobbyMark.Length == 0) { OthersWithoutMod++; continue; }
            var f = new Friend { Id = id, Lobby = lobby, Name = Net.Name(id) };
            f.Version = parts[0].Length > 0 ? parts[0] : lobbyMark;
            f.Where = parts.Length > 1 ? parts[1] : "";
            if (lobby != 0 && lobbyMark.Length > 0)
            {
                f.SoccerLobby = true;
                f.Hosting = Net.LobbyData(lobby, "fihsoccer_host") == id.ToString();
                int.TryParse(Net.LobbyData(lobby, "fihsoccer_players"), out f.Players);
            }
            List.Add(f);
        }
        List.Sort((a, b) => Rank(b).CompareTo(Rank(a)));
    }

    static int Rank(Friend f) => f.Hosting ? 3 : f.SoccerLobby ? 2 : f.Lobby != 0 ? 1 : 0;

    internal static string Signature()
    {
        var sb = new StringBuilder();
        sb.Append(Net.Ready()).Append(OthersWithoutMod);
        foreach (var f in List) sb.Append('|').Append(f.Id).Append(':').Append(f.Lobby).Append(':').Append(Status(f));
        return sb.ToString();
    }

    internal static string Status(Friend f)
    {
        string v = f.Version.Length > 0 && f.Version != Plugin.Version ? $"  ·  has {f.Version}, you {Plugin.Version}" : "";
        string where = f.Where == "match" ? "in a match" : "waiting";
        if (f.Hosting) return $"Hosting  ·  {Math.Max(1, f.Players)} in the lobby  ·  {where}{v}";
        if (f.SoccerLobby) return $"In a soccer lobby  ·  {Math.Max(1, f.Players)} players{v}";
        if (f.Lobby != 0) return "In a lobby" + v;
        return (f.Where == "match" ? "Playing solo (a match)" : f.Where == "world" ? "Playing solo" : "In the menu") + v;
    }

    /// Into a friend's lobby, the game's own way (as accepting an invite); our loading screen comes up as the menu goes.
    internal static void Join(ulong lobby, string name)
    {
        if (lobby == 0) return;
        try
        {
            if (!EHS.Steam.SteamLobbyService.TryGetSteam(out var steam) || steam == null) { Ui.Toast("Steam isn't ready"); return; }
            AutoJoinHost = true;
            joinAt = Time.unscaledTime;
            LoadScreen.Arm(true);
            var id = new Steamworks.CSteamID();
            id.m_SteamID = lobby;
            steam.RequestClientLobbyJoin(id);
            Ui.Toast($"Joining {name}…");
            Plugin.Logger.LogInfo($"joining {name}'s lobby {lobby}");
        }
        catch (Exception e)
        {
            Plugin.Logger.LogWarning("join a friend: " + e.Message);
            Ui.Toast("Couldn't join: " + e.Message);
            LoadScreen.Cancel();
        }
    }

    /// The game's Steam invite overlay (pick friends to invite to your lobby).
    internal static void Invite()
    {
        try
        {
            if (EHS.Steam.SteamLobbyService.TryGetSteam(out var steam) && steam != null) steam.RequestInviteFriend();
            else Ui.Toast("Steam isn't ready");
        }
        catch (Exception e) { Plugin.Logger.LogWarning("invite: " + e.Message); Ui.Toast("Couldn't open the invite window"); }
    }
}
