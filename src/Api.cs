using System;
using System.Linq;
using System.Text.Json;

namespace FIHSoccer;

/// For FlippyOS's FIH Soccer app (it finds this class by name at runtime; neither mod needs the other to load).
/// Call from the game's main thread. Steam ids are text (JavaScript can't hold 64-bit numbers).
public static class Api
{
    public const int Version = 1;

    /// Goes up whenever the lobby changes (FlippyOS also refreshes every few seconds for friends).
    public static int Revision => Party.Version;

    /// { ready, me, version, lobby:{role, host, hostName, members:[{id,name,team,ready,me}], launching} or null,
    ///   friends:[{id,name,status,hosting,partyHost,inParty}] (they have FIH Soccer), others:[{id,name,inGame}] }
    public static string StateJson()
    {
        bool ready = Net.Ready();
        object lobby = null;
        if (Party.Active)
            lobby = new
            {
                role = Party.IsHost ? "host" : "guest",
                host = Party.HostId.ToString(),
                hostName = Net.Name(Party.HostId),
                launching = Party.Launching,
                members = Party.Members.Select(m => new { id = m.Id.ToString(), name = m.Name, team = m.Team, ready = m.Ready, me = m.Id == Net.Me }),
                invited = Party.Invited.Select(i => i.ToString()),
            };
        var withMod = ready ? Friends.List.Select(f => new
        {
            id = f.Id.ToString(), name = f.Name, status = Friends.Status(f),
            hosting = f.PartyHost != 0 && f.PartyHost == f.Id, partyHost = f.PartyHost.ToString(),
            inParty = Party.Active && Party.Members.Any(m => m.Id == f.Id),
        }).ToList() : null;
        var modIds = withMod?.Select(f => f.id).ToHashSet();
        var others = ready ? Friends.Invitable(0).Where(o => !modIds.Contains(o.Id.ToString()))
            .Select(o => new { id = o.Id.ToString(), name = o.Name, inGame = o.InGame }).Take(40).ToList() : null;
        return JsonSerializer.Serialize(new
        {
            ready, me = ready ? Net.Name(Net.Me) : "", version = Plugin.Version, lobby,
            friends = withMod ?? new(), others = others ?? new(),
        }, new JsonSerializerOptions());
    }

    /// Opens a lobby with you as the host (the 2D lobby of FIH Soccer's home screen).
    public static void Host() { if (!Party.Active) Party.Host(); }

    public static void Leave() => Party.Leave();

    /// Invites a friend who has FIH Soccer to your lobby (it pops up on their FIH Soccer home screen).
    public static void Invite(string friend)
    {
        if (!ulong.TryParse(friend, out var id)) return;
        if (!Party.Active) Party.Host();
        Party.Invite(id, Net.Name(id));
    }

    /// Joins the lobby a friend is hosting.
    public static void Join(string host) { if (ulong.TryParse(host, out var id)) Party.Join(id); }

    public static void SetTeam(int team) => Party.SetTeam(team);
    public static void ToggleReady() => Party.ToggleReady();

    /// The host starts the match: everyone loads into the stadium.
    public static void Start() => Party.Start();
}
