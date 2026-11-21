using System;
using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEngine;
using NV3 = System.Numerics.Vector3;
using Object = UnityEngine.Object;

namespace FIHSoccer;

/// The match's stats: for every player (and each team's CPUs) the saves, purple, fire and blue shots and goals.
/// - A save: a shot flying into your own goal (fast, crossing the goal mouth within 1.6 s) that you hit away. It gets a
///   "WHAT A SAVE!" call-out, for you, a friend or a CPU keeper.
/// - Each game counts its own player (the host also counts its CPUs) and sends its lines to the others every 2 s.
/// - At full time the board shows them all (Hud), counted up row by row, the MVP on top.
internal static class MatchStats
{
    internal sealed class Line
    {
        public ulong Id;
        public int Team, Goals, Saves, Fire, Purple, Blue;
        public bool Cpu;
        public string Name => Cpu ? (Team == 0 ? "CPU  ·  RED" : "CPU  ·  BLUE") : Net.Name(Id);
        public int Score => Goals * 3 + Saves * 2 + Purple + Fire + (Blue > 0 ? 1 : 0);
    }

    internal const ulong CpuRed = 1, CpuBlue = 2;
    static readonly Dictionary<ulong, Line> lines = new();
    internal static bool LastTouchBot;
    internal static int LastBotTeam;
    static float nextSend;

    internal static ulong CpuId(int team) => team == 0 ? CpuRed : CpuBlue;

    internal static void Reset() { lines.Clear(); LastTouchBot = false; }

    static Line Get(ulong id, int team, bool cpu = false)
    {
        if (!lines.TryGetValue(id, out var l)) { l = new Line { Id = id, Team = team, Cpu = cpu }; lines[id] = l; }
        l.Team = team;
        return l;
    }

    /// A hit: a special shot counts (blue, fire, purple); a hit away from your own goal under fire is a save.
    internal static void Hit(ulong id, int team, bool cpu, int kind, NV3 posBefore, NV3 velBefore)
    {
        if (!Match.Exists || Match.Phase != Phase.Live || Training.Active) return;
        var l = Get(id, team, cpu);
        if (kind == Ball.Blue) l.Blue++;
        else if (kind == Ball.FireShot) l.Fire++;
        else if (kind == Ball.Purple) l.Purple++;
        if (IsSave(posBefore, velBefore, team)) { l.Saves++; Callout(l); }
        LastTouchBot = cpu;
        if (cpu) LastBotTeam = team;
    }

    /// Would this ball (before the hit) have gone into the defending team's goal? (red defends the -X goal)
    static bool IsSave(NV3 pos, NV3 vel, int defending)
    {
        var c = Match.Center;
        float dir = defending == 0 ? -1f : 1f;
        float gx = c.X + dir * Arena.L / 2f;
        if (vel.X * dir < 8f) return false;
        float t = (gx - pos.X) / vel.X;
        if (t <= 0f || t > 1.2f) return false;
        float z = pos.Z + vel.Z * t - c.Z, y = pos.Y + vel.Y * t - 4.9f * t * t - c.Y;
        return MathF.Abs(z) < Arena.GoalW / 2f - 0.2f && y < Arena.GoalH - 0.1f && y > -0.3f; // it was going in
    }

    static void Callout(Line l)
    {
        if (!Match.Joined || l.Team != Match.MyTeam) return; // only your team's saves get the call-out
        Hud.Callout("WHAT A SAVE!", l.Name.ToUpperInvariant(), l.Team == 0 ? Arena.Red : Arena.Blue);
        Sfx.Play("ooh", 0.5f, 1.05f, 0.5f);
        if (Match.Arena?.Crowd != null) Crowd.Ooh();
    }

    /// A goal: to the last player who touched it if they're on the scoring team (not an own goal).
    internal static void Goal(int team)
    {
        if (!Match.Exists || Training.Active) return;
        if (Match.IsHost && LastTouchBot && LastBotTeam == team) Get(CpuId(team), team, true).Goals++;
        else if (!LastTouchBot && Match.Joined && team == Match.MyTeam && Match.Ball != null && Match.Ball.Owner == Match.Me) Get(Match.Me, team).Goals++;
    }

    // ---------------------------------------------------------------- the network
    internal static bool Due(float now)
    {
        if (now < nextSend) return false;
        nextSend = now + 2f;
        return true;
    }

    /// Our own line (and the host's CPU lines).
    internal static void Write(BinaryWriter w)
    {
        var mine = new List<Line>();
        if (lines.TryGetValue(Match.Me, out var me)) mine.Add(me);
        if (Match.IsHost) foreach (var l in lines.Values) if (l.Cpu) mine.Add(l);
        w.Write((byte)mine.Count);
        foreach (var l in mine)
        {
            w.Write(l.Id); w.Write(l.Cpu); w.Write((byte)l.Team);
            w.Write((byte)l.Goals); w.Write((byte)l.Saves); w.Write((byte)l.Fire); w.Write((byte)l.Purple); w.Write((byte)l.Blue);
        }
    }

    internal static void Read(BinaryReader r, ulong from)
    {
        int n = r.ReadByte();
        for (int i = 0; i < n; i++)
        {
            ulong id = r.ReadUInt64(); bool cpu = r.ReadBoolean(); int team = r.ReadByte();
            int goals = r.ReadByte(), saves = r.ReadByte(), fire = r.ReadByte(), purple = r.ReadByte(), blue = r.ReadByte();
            if (id == Match.Me && !cpu) continue; // ours is ours
            if (cpu && from != Match.Host) continue;
            if (!cpu && id != from) continue;
            var l = Get(id, team, cpu);
            bool saved = saves > l.Saves;
            l.Goals = goals; l.Saves = saves; l.Fire = fire; l.Purple = purple; l.Blue = blue;
            if (saved && Match.IsHost == false) Callout(l); // a friend's (or the host's CPUs') save
        }
    }

    /// Everyone who played, the best first (and our own line even if it's all zeros).
    internal static List<Line> Rows()
    {
        if (Match.Joined) Get(Match.Me, Match.MyTeam);
        foreach (var p in Match.Peers) if (p.Value.Joined) Get(p.Key, p.Value.Team);
        var list = new List<Line>(lines.Values);
        list.Sort((a, b) => b.Score != a.Score ? b.Score.CompareTo(a.Score) : a.Team.CompareTo(b.Team));
        return list;
    }
}
