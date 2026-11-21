using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Il2CppInterop.Runtime;
using UnityEngine;
using NV3 = System.Numerics.Vector3;
using Object = UnityEngine.Object;

namespace FIHSoccer;

/// Warmup: the lobby on the pitch (HOST A MATCH, and after full time): the ball is free, no clock, no CPUs, goals
/// don't count, until the host presses START MATCH.
internal enum Phase : byte { Kickoff, Live, Goal, Over, Warmup }

internal sealed class Peer
{
    public int OwnerId = -1, Team;
    public bool Joined;
    public float LastSeen;
    public string Name = "";
}

/// The match: who hosts it, the pitch, the ball, the score, the clock and the phases (kickoff countdown, play, goal
/// celebration, final whistle), shared with every modded player in the lobby. The host runs the clock; whoever touched
/// the ball last is the reference for the ball and calls goals. Everything also works alone (no lobby, no Steam).
internal static class Match
{
    const byte Ver = 1;
    const byte MHello = 1, MMatch = 2, MBall = 3, MKick = 4, MGoal = 5, MEnd = 6, MRestart = 7, MBots = 8, MStats = 9;

    internal static bool Exists, Joined;
    internal static int Id;
    internal static ulong Host;
    internal static NV3 Center;
    internal static int Minutes = 5, BallSizeIndex;
    internal static float TimeLeft;
    internal static int ScoreR, ScoreB;
    internal static Phase Phase;
    internal static float PhaseEnd;
    internal static int LastScorer = -1;
    internal static float FireShotAt = -99f; // the LED boards show FIRE SHOT for a moment
    internal static int FireShotKind;        // fire, or purple (the boards turn purple)
    internal static Arena Arena;
    internal static Ball Ball;
    internal static int MyTeam;
    internal static readonly Dictionary<ulong, Peer> Peers = new();
    internal static event Action Changed;

    static float nextHello, nextMatch, nextLobby, lastHostMsg, nextBots;
    static int sentBots;
    static NV3 returnPos;
    static bool hasReturn;
    static ulong lobby;

    internal static ulong Me => Net.Me != 0 ? Net.Me : 1;
    internal static bool IsHost => Exists && Host == Me;
    internal static readonly float[] BallSizes = { 0.75f, 1.15f, 1.5f }; // Mega still fits under the bar
    internal static readonly string[] BallSizeNames = { "Normal", "Big", "Mega" };
    internal static float Now => Time.unscaledTime;

    static void Notify() { try { Changed?.Invoke(); } catch (Exception e) { Plugin.Logger.LogError(e.ToString()); } }
    internal static void Touch() => Notify();

    /// The host puts the ball somewhere (training drills): it owns it, everyone gets the new state.
    internal static void PlaceBall(NV3 pos, NV3 vel)
    {
        if (!Exists || Ball == null) return;
        Ball.Owner = Me;
        Ball.KickSeq += 2;
        Ball.SetState(pos, vel, NV3.Zero);
        SendBall(true, 0f);
    }

    /// A CPU player's kick (the host runs them): the host takes the ball and tells everyone.
    internal static void BotKick(NV3 vel, NV3 contact, int kind)
    {
        if (!Exists || Ball == null || !IsHost || Phase != Phase.Live || Ball.Frozen) return;
        Ball.Owner = Me;
        Ball.KickSeq++;
        Ball.Launch(vel, contact, kind);
        SendBall(true, Ball.Pack(Ball.LastHitSpeed, kind));
    }

    // ---------------------------------------------------------------- local actions

    internal static void Start() => Start(false);

    /// warmup: the stadium as the lobby (HOST A MATCH): everyone warms up until the host's START MATCH.
    internal static void Start(bool warmup)
    {
        var me = EHS.PlayerRef.LocalPlayer;
        if (me == null) { Ui.Toast("Get into a level first"); return; }
        if (!Party.FromLobby && !Party.Active) Party.LastHost = 0; // a match of our own: no lobby to go back to
        if (Exists) Cleanup(false);
        var p = Fx.N(me.transform.position);
        Create(new System.Random().Next(1, int.MaxValue), Me, FreeSpot(p), Minutes, BallSizeIndex);
        TimeLeft = Minutes * 60f;
        ScoreR = ScoreB = 0;
        Ball.Owner = Me;
        Join(Party.PreferredTeam >= 0 ? Party.PreferredTeam : Teams().red <= Teams().blue ? 0 : 1);
        if (warmup) SetPhase(Phase.Warmup, 99999f);
        else SetPhase(Phase.Kickoff, LoadScreen.Showing ? 9999f : 3f); // behind the loading screen it waits for it to lift
        SendMatch();
        Plugin.Logger.LogInfo($"started match {Id} ({Minutes} min, {BallSizeNames[BallSizeIndex]} ball){(warmup ? ", warming up in the lobby" : "")}");
    }

    static void Create(int id, ulong host, NV3 center, int minutes, int ballSize)
    {
        Id = id; Host = host; Center = center; Minutes = minutes; BallSizeIndex = Math.Clamp(ballSize, 0, 2);
        Arena = new Arena(center);
        Ball = new Ball(Arena.BallStart, BallSizes[BallSizeIndex]) { GroundY = center.Y, ArenaCenter = center };
        Arena.BallRef = Ball;
        Ball.Freeze(true);
        Exists = true;
        Joined = false;
        MatchStats.Reset();
        lastHostMsg = Now;
        Notify();
    }

    /// Where the pitch goes: empty space beside the map, at about your height (no climbing progress from it). Each
    /// spot is checked against the map's colliders and its meshes (decor has no colliders), from 350 m out to 2.6 km.
    static NV3 FreeSpot(NV3 player)
    {
        var boxes = new List<(NV3 min, NV3 max)>();
        try
        {
            foreach (var o in Object.FindObjectsOfType(Il2CppType.Of<MeshRenderer>()))
            {
                var r = o.TryCast<MeshRenderer>();
                if (r == null || !r.enabled) continue;
                var b = r.bounds;
                var e = b.extents;
                if (e.x > 1500f || e.y > 1500f || e.z > 1500f) continue; // sky domes and the like
                boxes.Add((Fx.N(b.min), Fx.N(b.max)));
            }
        }
        catch (Exception e) { Plugin.Logger.LogWarning("map bounds: " + e.Message); }
        var half = Plugin.Stadium.Value ? new NV3(62f, 46f, 54f) : new NV3(48f, 32f, 38f); // the stadium, its rock and floodlights
        float[] dists = { 350f, 600f, 900f, 1300f, 1800f, 2600f, 3500f, 5000f };
        // the game's invisible zones (area names like "Storm Drain", player triggers, ambient sound): never inside one
        const int zones = (1 << 9) | (1 << 11) | (1 << 12) | (1 << 13); // 11: the areas' colour volumes
        var zoneHalf = half + new NV3(30f, 30f, 30f);
        int inZone = 0;
        foreach (float d in dists)
            for (int k = 0; k < 16; k++)
            {
                float a = k * MathF.PI / 8f;
                var c = new NV3(MathF.Round(player.X + MathF.Cos(a) * d), MathF.Round(player.Y - 3f), MathF.Round(player.Z + MathF.Sin(a) * d));
                if (Physics.CheckBox(Fx.V(c), Fx.V(half), Quaternion.identity, -1, QueryTriggerInteraction.Ignore)) continue;
                if (Physics.CheckBox(Fx.V(c), Fx.V(zoneHalf), Quaternion.identity, zones, QueryTriggerInteraction.Collide)) { inZone++; continue; }
                var lo = c - half;
                var hi = c + half;
                bool hit = false;
                foreach (var (mn, mx) in boxes)
                    if (mn.X < hi.X && mx.X > lo.X && mn.Y < hi.Y && mx.Y > lo.Y && mn.Z < hi.Z && mx.Z > lo.Z) { hit = true; break; }
                if (hit) continue;
                Plugin.Logger.LogInfo($"pitch placed {d:0} m from you, clear of the map ({boxes.Count} meshes checked, {inZone} spots skipped inside the game's zones)");
                return c;
            }
        Plugin.Logger.LogWarning($"no clear spot near the map ({inZone} inside the game's zones): the pitch goes 8 km away");
        return new NV3(MathF.Round(player.X + 8000f), MathF.Round(player.Y - 3f), MathF.Round(player.Z));
    }

    /// The kickoff again (host): after the loading screen, so the countdown is seen.
    internal static void Kickoff()
    {
        if (!Exists || !IsHost || Phase == Phase.Over || Phase == Phase.Warmup) return;
        // a fresh start: nothing that happened behind the loading screen counts
        MatchStats.Reset();
        ScoreR = ScoreB = 0;
        LastScorer = -1;
        TimeLeft = Minutes * 60f;
        Hud.ClearFinal();
        ResetBall();
        if (Joined) Teleport(Arena.Spawn(MyTeam, (int)(Me % 3)));
        SetPhase(Phase.Kickoff, 3f);
        SendMatch();
    }

    /// A rematch (host): score and clock back to the start, everyone to their side, kickoff.
    internal static void Restart()
    {
        if (!Exists || !IsHost) return;
        TimeLeft = Minutes * 60f;
        Broadcast(w => { w.Write(MRestart); w.Write(Id); }, true);
        Restarted();
        SendMatch();
    }

    static void Restarted()
    {
        ScoreR = ScoreB = 0;
        LastScorer = -1;
        MatchStats.Reset();
        if (IsHost) { Ball.Owner = Me; Ball.KickSeq += 2; }
        Ball.SetState(Arena.BallStart, NV3.Zero, NV3.Zero);
        if (Joined) Teleport(Arena.Spawn(MyTeam, (int)(Me % 3)));
        Hud.ClearFinal();
        SetPhase(Phase.Kickoff, 3f);
        Plugin.Logger.LogInfo("match restarted");
    }

    /// START MATCH in the lobby (host): everyone to their side, kickoff.
    internal static void StartFromLobby()
    {
        if (!Exists) { Start(); return; }
        if (!IsHost) return;
        Restart();
        Plugin.Logger.LogInfo("the host started the match from the lobby");
    }

    /// Back to the lobby on the pitch (host): after full time, or the LOBBY button.
    /// Out of the world to the soccer home screen (where the 2D lobby is), through the game's own Save & Exit.
    internal static bool ExitToHome()
    {
        try
        {
            foreach (var o in Object.FindObjectsOfType(Il2CppType.Of<EHS.GamePauseMenuController>(), true))
            {
                var p = o.TryCast<EHS.GamePauseMenuController>();
                if (p == null) continue;
                Plugin.Logger.LogInfo("full time: back to the lobby on the home screen");
                Party.RejoinAfterMatch();
                p.ExecuteSaveAndExitAction();
                return true;
            }
        }
        catch (Exception e) { Plugin.Logger.LogWarning("back to the home screen: " + e.Message); }
        return false;
    }

    internal static void BackToLobby()
    {
        if (!Exists || !IsHost || Phase == Phase.Warmup) return;
        ScoreR = ScoreB = 0;
        LastScorer = -1;
        TimeLeft = Minutes * 60f;
        Ball.Owner = Me;
        Ball.KickSeq += 2;
        Ball.SetState(Arena.BallStart, NV3.Zero, NV3.Zero);
        SetPhase(Phase.Warmup, 99999f);
        SendMatch();
        SendBall(true, 0f);
    }

    internal static void Join(int team)
    {
        if (!Exists) return;
        var me = EHS.PlayerRef.LocalPlayer;
        if (!Joined && me != null)
        {
            returnPos = Fx.N(me.transform.position);
            hasReturn = true;
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            Plugin.SoccerReturn.Value = string.Format(ci, "{0},{1},{2}|{3},{4},{5}", Center.X, Center.Y, Center.Z, returnPos.X, returnPos.Y, returnPos.Z);
        }
        Joined = true;
        MyTeam = team;
        Teleport(Arena.Spawn(team, (int)(Me % 3)));
        SendHelloAll();
        Notify();
    }

    internal static void SetTeam(int team)
    {
        MyTeam = team;
        if (Joined) Teleport(Arena.Spawn(team, (int)(Me % 3)));
        SendHelloAll();
        Notify();
    }

    internal static void BackToPitch()
    {
        if (Exists && Joined) Teleport(Arena.Spawn(MyTeam, (int)(Me % 3)));
    }

    internal static void Leave()
    {
        if (!Joined) return;
        Joined = false;
        if (hasReturn) { Teleport(returnPos); Plugin.SoccerReturn.Value = ""; }
        hasReturn = false;
        SendHelloAll();
        // nobody left to play with (alone, or the match is over anyway): the match ends here
        if (Phase == Phase.Over || (IsHost && Peers.Count == 0)) { Cleanup(false); return; }
        Notify();
    }

    /// Left the world (Save & Exit, the main menu): the match ends for good; the others hear it ended.
    internal static void Quit()
    {
        if (!Exists) return;
        if (IsHost) Broadcast(w => { w.Write(MEnd); w.Write(Id); w.Write(ScoreR); w.Write(ScoreB); }, true);
        Training.Stop();
        Cleanup(false);
        Plugin.Logger.LogInfo("left the world: the match is over");
    }

    internal static void ResetBall()
    {
        if (!Exists) return;
        Ball.Owner = Me;
        Ball.KickSeq += 2;
        Ball.SetState(Arena.BallStart, NV3.Zero, NV3.Zero);
        SendBall(true, 0f);
    }

    internal static void End()
    {
        if (!Exists) return;
        if (IsHost) Broadcast(w => { w.Write(MEnd); w.Write(Id); w.Write(ScoreR); w.Write(ScoreB); }, true);
        Over();
    }

    internal static void SetMinutes(int m)
    {
        Minutes = m;
        if (IsHost) { TimeLeft = Math.Min(TimeLeft, m * 60f); SendMatch(); }
        Notify();
    }

    internal static void SetBallSize(int i)
    {
        BallSizeIndex = Math.Clamp(i, 0, 2);
        if (Exists && IsHost) { Ball.Resize(BallSizes[BallSizeIndex]); SendMatch(); }
        Notify();
    }

    /// The final whistle: the result shows for a few seconds, then the pitch goes away.
    static void Over()
    {
        // the full-time screen (REMATCH / LOBBY): everyone stays at the stadium until the host's rematch, or until
        // they choose to go back to the world (the soccer menu)
        SetPhase(Phase.Over, IsHost ? 15f : 99999f); // then the host takes everyone back to the lobby on the pitch
        Sfx.Play("whistlelong", 0.9f);
        Ball?.Freeze(true);
        Hud.Final(ScoreR, ScoreB);
        if (Joined)
        {
            Stats.Add(ref Stats.Matches);
            if ((MyTeam == 0 && ScoreR > ScoreB) || (MyTeam == 1 && ScoreB > ScoreR)) Stats.Add(ref Stats.Wins);
        }
        Notify();
    }

    static int closedId; // a match we left at full time: the host's updates don't bring it back

    static void Cleanup(bool sendBack)
    {
        if (Exists) closedId = Id;
        if (sendBack && Joined && hasReturn) { Teleport(returnPos); Plugin.SoccerReturn.Value = ""; }
        Arena?.Destroy(); Ball?.Destroy();
        Bots.Clear();
        Training.Stop();
        Effects.Clear();
        Arena = null; Ball = null;
        Exists = Joined = false;
        hasReturn = false;
        Notify();
    }

    internal static (int red, int blue) Teams()
    {
        int r = 0, b = 0;
        foreach (var p in Peers.Values) if (p.Joined) { if (p.Team == 0) r++; else b++; }
        return (r, b);
    }

    static void SetPhase(Phase p, float seconds)
    {
        Phase = p;
        PhaseEnd = Now + seconds;
        if (Ball != null) Ball.Freeze(p == Phase.Kickoff || p == Phase.Over); // after a goal it flies on into the net
        if (p == Phase.Warmup) Hud.ClearFinal();
        if (p == Phase.Kickoff) { Hud.Countdown(PhaseEnd); if (IsHost) Bots.ToSpawn(); }
        Notify();
    }

    internal static void Teleport(NV3 to)
    {
        var me = EHS.PlayerRef.LocalPlayer;
        if (me == null) return;
        var face = Center - to; face.Y = 0;
        var rot = face.LengthSquared() > 0.01f ? Quaternion.LookRotation(Fx.V(NV3.Normalize(face)), Vector3.up) : me.transform.rotation;
        bool done = false;
        try
        {
            var target = new GameObject("FIHSoccer spawn");
            target.transform.position = Fx.V(to);
            target.transform.rotation = rot;
            if (me.playerTeleportController != null) { me.playerTeleportController.TeleportTo(target.transform); done = true; }
            Object.Destroy(target);
        }
        catch (Exception e) { Plugin.Logger.LogWarning("game teleport: " + e.Message); }
        if (!done)
        {
            me.rb.position = Fx.V(to);
            me.transform.position = Fx.V(to);
        }
        try { me.rb.linearVelocity = Vector3.zero; me.rb.angularVelocity = Vector3.zero; } catch { }
    }

    // ---------------------------------------------------------------- every frame / physics step

    internal static void FixedTick()
    {
        try { Bots.FixedTick(); }
        catch (Exception e) { Plugin.Logger.LogError("bots: " + e); Bots.Clear(); }
        if (!Exists || Ball == null) return;
        var me = EHS.PlayerRef.LocalPlayer;
        var preP = Ball.Pos;
        var preV = Ball.Vel;
        if (Joined && (Phase == Phase.Live || Phase == Phase.Warmup) && Ball.TryKick(me, Now))
        {
            MatchStats.Hit(Me, MyTeam, false, Ball.Now() < Ball.ShotUntil ? Ball.Shot : 0, preP, preV);
            SendBall(true, Ball.Pack(Ball.LastHitSpeed, Ball.Now() < Ball.ShotUntil ? Ball.Shot : 0));
            if (Ball.Shot >= Ball.FireShot && Ball.Now() < Ball.ShotUntil) Stats.Add(ref Stats.FireShots);
        }
        Ball.Walls(Arena.Center);
        Arena.NetTouch(Ball, Now);
        Ball.Fly(Now);
        // the reference game calls goals and rescues a lost ball
        if (Ball.Owner == Me && (Phase == Phase.Live || Phase == Phase.Warmup))
        {
            int s = Arena.Scored(Ball.Pos, Ball.Radius);
            if (s >= 0 && Phase == Phase.Warmup)
            {
                // warming up: a goal doesn't count, the ball comes back to the middle
                Ball.Burst(Ball.Pos, s == 0 ? Arena.Red : Arena.Blue, 50, 9f);
                Sfx.Play("horn", 0.25f);
                ResetBall();
            }
            else if (s >= 0)
            {
                if (s == 0) ScoreR++; else ScoreB++;
                Broadcast(w => { w.Write(MGoal); w.Write(Id); w.Write((byte)s); w.Write(ScoreR); w.Write(ScoreB); }, true);
                Goal(s);
            }
            else if (Arena.Lost(Ball.Pos)) ResetBall();
            else if (Arena.Stuck(Ball.Pos, Ball.Radius, out var back, out var outward))
            {
                // squeezed through a board or into the grass: back in where it was, not to the middle
                Ball.Unstick(back, outward);
                Ball.KickSeq++;
                SendBall(true, 0f);
            }
        }
    }

    internal static void Tick(Camera cam)
    {
        float now = Now;
        Lobby(now);
        Receive(now);
        PendingJoin();
        ReturnFix(now);
        VoidRescue(now);
        if (!Exists) return;
        Ball?.IgnorePlayers();
        Ball?.Tick(Time.deltaTime, now, cam);
        Arena?.Tick(now);
        Bots.Tick(Time.deltaTime);
        Training.Tick();
        if (IsHost && now >= nextBots && (Bots.All.Count > 0 || sentBots > 0))
        {
            nextBots = now + 0.1f;
            sentBots = Bots.All.Count;
            Broadcast(w => { w.Write(MBots); w.Write(Id); Bots.Write(w); }, false);
        }

        if (Phase == Phase.Live && IsHost && !Training.Active)
        {
            TimeLeft -= Time.deltaTime;
            if (TimeLeft <= 0f) { TimeLeft = 0f; End(); }
        }
        if (now >= PhaseEnd)
        {
            switch (Phase)
            {
                case Phase.Goal when Training.Active:
                    SetPhase(Phase.Live, 99999f);
                    Training.AfterGoal();
                    break;
                case Phase.Goal:
                    Ball.SetState(Arena.BallStart, NV3.Zero, NV3.Zero);
                    if (IsHost) { Ball.Owner = Me; Ball.KickSeq += 2; }
                    if (Joined) Teleport(Arena.Spawn(MyTeam, (int)(Me % 3)));
                    SetPhase(Phase.Kickoff, 3f);
                    break;
                case Phase.Kickoff:
                    SetPhase(Phase.Live, 99999f);
                    Ball.Burst(Arena.BallStart, Color.white, 30, 6f);
                    break;
                case Phase.Over:
                    // a match from the 2D lobby: everyone back to it on the home screen (not an empty pitch)
                    if (Party.Active || Party.LastHost != 0) { PhaseEnd = Now + 99999f; ExitToHome(); }
                    else if (IsHost) BackToLobby(); // no 2D lobby: the stadium stays as the lobby
                    else PhaseEnd = Now + 99999f;
                    break;
            }
        }
        if (Ball != null && Ball.Owner == Me && now >= nextBall) { nextBall = now + 0.05f; SendBall(false, 0f); }
        if (Peers.Count > 0 && MatchStats.Due(now)) Broadcast(w => { w.Write(MStats); w.Write(Id); MatchStats.Write(w); }, true);
        if (IsHost && now >= nextMatch) { nextMatch = now + 1f; SendMatch(); }
        if (!IsHost && now - lastHostMsg > 8f)
        {
            lastHostMsg = now + 100f;
            if (Phase == Phase.Over) { Ui.Toast("The host closed the match"); Cleanup(true); return; }
            Ui.Toast("The match host left: match over");
            Over();
        }
    }

    static float nextBall;

    static void Goal(int team)
    {
        LastScorer = team;
        SetPhase(Phase.Goal, 3f);
        Ball.Burst(Ball.Pos, team == 0 ? Arena.Red : Arena.Blue, 120, 14f);
        Hud.Goal(team, team == 0 ? MyTeam == 0 : MyTeam == 1);
        Sfx.Play("horn", 0.55f);
        if (Arena?.Crowd == null) Sfx.Play("cheer", 0.8f); // with the stadium, its crowd roars instead
        Arena?.Crowd?.Goal(team);
        Training.OnGoal(team);
        if (Joined && team == MyTeam && Ball != null && Me != 0 && Ball.Owner == Me && !MatchStats.LastTouchBot) Stats.Add(ref Stats.Goals);
        MatchStats.Goal(team);
        float side = team == 0 ? 1f : -1f; // red scores in the +X goal
        Effects.Goal(team, Arena.Center + new NV3(side * Arena.L / 2f, 0f, 0f), side);
    }

    // ---------------------------------------------------------------- network

    static void Lobby(float now)
    {
        if (!Net.Ready()) return;
        if (now >= nextLobby)
        {
            nextLobby = now + 2f;
            lobby = Net.CurrentLobby();
            var members = Net.LobbyMembers(lobby);
            foreach (var id in Peers.Keys.ToList())
                if (!members.Contains(id) || now - Peers[id].LastSeen > 12f) { Peers.Remove(id); Notify(); }
        }
        if (now >= nextHello) { nextHello = now + 2.5f; SendHelloAll(); }
    }

    static void SendHelloAll()
    {
        if (!Net.Ready() || lobby == 0) return;
        var buf = Pack(w =>
        {
            w.Write(MHello); w.Write(Ver); w.Write(LocalOwnerId()); w.Write((byte)MyTeam); w.Write(Exists ? Id : 0); w.Write(Joined);
        });
        foreach (var id in Net.LobbyMembers(lobby)) Net.Send(id, buf, buf.Length, true);
    }

    internal static int LocalOwnerId()
    {
        try { var p = EHS.PlayerRef.LocalPlayer; return p != null ? p.OwnerId : -1; }
        catch { return -1; }
    }

    static void SendMatch()
    {
        if (!Exists) return;
        Broadcast(w =>
        {
            w.Write(MMatch); w.Write(Id); w.Write(Host);
            w.Write(Center.X); w.Write(Center.Y); w.Write(Center.Z);
            w.Write((byte)Minutes); w.Write((byte)BallSizeIndex);
            w.Write(TimeLeft); w.Write(ScoreR); w.Write(ScoreB);
            w.Write((byte)Phase); w.Write(MathF.Max(0f, PhaseEnd - Now));
        }, true);
    }

    static void SendBall(bool kick, float hitSpeed)
    {
        if (!Exists || Ball == null) return;
        var p = Ball.Pos; var v = Ball.Vel; var s = Ball.Spin;
        Broadcast(w =>
        {
            w.Write(kick ? MKick : MBall); w.Write(Id); w.Write(Ball.Owner); w.Write(Ball.KickSeq);
            w.Write(p.X); w.Write(p.Y); w.Write(p.Z); w.Write(v.X); w.Write(v.Y); w.Write(v.Z); w.Write(s.X); w.Write(s.Y); w.Write(s.Z);
            w.Write(hitSpeed);
        }, kick);
    }

    static byte[] Pack(Action<BinaryWriter> write)
    {
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms)) write(w);
        return ms.ToArray();
    }

    static void Broadcast(Action<BinaryWriter> write, bool reliable)
    {
        if (Peers.Count == 0 || !Net.Ready()) return;
        var buf = Pack(write);
        foreach (var id in Peers.Keys) Net.Send(id, buf, buf.Length, reliable);
    }

    static void Receive(float now)
    {
        if (!Net.Ready()) return;
        foreach (var (from, data) in Net.Receive())
        {
            try { Handle(from, data, now); }
            catch (Exception e) { Plugin.Logger.LogWarning($"bad message from {from}: {e.Message}"); }
        }
    }

    static void Handle(ulong from, byte[] data, float now)
    {
        using var r = new BinaryReader(new MemoryStream(data));
        byte type = r.ReadByte();
        if (type >= 30 && type < 40) { Party.Handle(from, type, r); return; } // the 2D lobby: before the match
        if (type == MHello)
        {
            if (lobby == 0 || !Net.LobbyMembers(lobby).Contains(from)) return;
            r.ReadByte();
            bool isNew = !Peers.TryGetValue(from, out var p);
            if (isNew) { p = new Peer { Name = Net.Name(from) }; Peers[from] = p; Plugin.Logger.LogInfo($"soccer peer: {p.Name}"); SendHelloAll(); }
            p.OwnerId = r.ReadInt32(); p.Team = r.ReadByte(); r.ReadInt32(); p.Joined = r.ReadBoolean(); p.LastSeen = now;
            if (isNew && IsHost) SendMatch();
            Notify();
            return;
        }
        if (!Peers.TryGetValue(from, out var peer)) return; // only modded players in our lobby
        peer.LastSeen = now;
        int id = r.ReadInt32();
        switch (type)
        {
            case MMatch:
            {
                ulong host = r.ReadUInt64();
                var c = new NV3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                int minutes = r.ReadByte(), size = r.ReadByte();
                float left = r.ReadSingle(); int sr = r.ReadInt32(), sb = r.ReadInt32();
                var phase = (Phase)r.ReadByte(); float phaseLeft = r.ReadSingle();
                bool fresh = false;
                if (!Exists || id != Id)
                {
                    if (id == closedId) return; // we left that one when it ended
                    if (Exists && Joined && IsHost) return; // we host our own match: keep it
                    if (Exists) Cleanup(true);
                    Create(id, host, c, minutes, size);
                    fresh = true;
                }
                lastHostMsg = now;
                Minutes = minutes;
                if (size != BallSizeIndex) { BallSizeIndex = size; Ball.Resize(BallSizes[size]); }
                TimeLeft = left;
                if (phase == Phase.Warmup) { ScoreR = sr; ScoreB = sb; } // the lobby: the score is back to 0 - 0
                else { ScoreR = Math.Max(ScoreR, sr); ScoreB = Math.Max(ScoreB, sb); }
                if (phase != Phase && phase != Phase.Goal)
                {
                    if (phase == Phase.Over) Over();
                    else SetPhase(phase, phase == Phase.Live ? 99999f : phaseLeft);
                }
                if (fresh)
                {
                    if (!Joined && phase != Phase.Over && AutoJoin(host)) pendingJoin = true; // in as soon as our Flippy is there
                    else Ui.Toast($"⚽ {Net.Name(host)} started a soccer match! {Ui.KeyName(Plugin.MenuKey.Value)} to join");
                }
                Notify();
                break;
            }
            case MBall:
            case MKick:
            {
                if (!Exists || id != Id || Ball == null) return;
                ulong owner = r.ReadUInt64(); int seq = r.ReadInt32();
                var p = new NV3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                var v = new NV3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                var s = new NV3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                float hit = r.ReadSingle();
                bool newer = seq > Ball.KickSeq || (seq == Ball.KickSeq && (owner == Ball.Owner || owner > Ball.Owner));
                if (!newer) return;
                Ball.Owner = owner; Ball.KickSeq = seq;
                if (type == MKick) { Ball.SetState(p, v, s); var (hs, hk) = Ball.Unpack(hit); if (hs > 0f) Ball.HitFx(p, hs, hk); }
                else Ball.Correct(p, v, s, 0.05f);
                break;
            }
            case MStats:
            {
                if (!Exists || id != Id) return;
                MatchStats.Read(r, from);
                break;
            }
            case MBots:
            {
                if (!Exists || id != Id || IsHost || from != Host) return;
                Bots.Read(r);
                break;
            }
            case MGoal:
            {
                if (!Exists || id != Id) return;
                int team = r.ReadByte(); int sr = r.ReadInt32(), sb = r.ReadInt32();
                if (sr <= ScoreR && sb <= ScoreB) return; // we already have this goal
                ScoreR = Math.Max(ScoreR, sr); ScoreB = Math.Max(ScoreB, sb);
                Goal(team);
                break;
            }
            case MRestart:
            {
                if (!Exists || id != Id) return;
                TimeLeft = Minutes * 60f;
                Restarted();
                break;
            }
            case MEnd:
            {
                if (!Exists || id != Id) return;
                ScoreR = r.ReadInt32(); ScoreB = r.ReadInt32();
                Over();
                break;
            }
        }
    }

    /// The lobby host's match (or one we joined them for, from JOIN FRIENDS): their START puts us straight in.
    static bool AutoJoin(ulong host) =>
        host != Me && (Friends.AutoJoinHost || (lobby != 0 && Net.LobbyOwner(lobby) == host));

    static bool pendingJoin;
    static IntPtr seenPlayer;
    static float seenAt = -1f;

    /// A world loaded with you standing where an old pitch was (a Save & Exit made during a match: the pitch is gone,
    /// you'd fall for ever): back where you were before that match.
    static void ReturnFix(float now)
    {
        var me = EHS.PlayerRef.LocalPlayer;
        if (me == null) { seenPlayer = IntPtr.Zero; return; }
        if (me.Pointer != seenPlayer) { seenPlayer = me.Pointer; seenAt = now; return; }
        if (seenAt < 0f || now - seenAt < 1.5f) return;
        seenAt = -1f;
        string saved = Plugin.SoccerReturn.Value;
        if (!Exists && !MenuHook.InMenu) { rescueFrom = Fx.N(me.transform.position); rescueUntil = now + 25f; }
        if (saved.Length == 0 || Exists) return;
        try
        {
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            var parts = saved.Split('|');
            var a = parts[0].Split(','); var b = parts[1].Split(',');
            var pitch = new NV3(float.Parse(a[0], ci), float.Parse(a[1], ci), float.Parse(a[2], ci));
            var back = new NV3(float.Parse(b[0], ci), float.Parse(b[1], ci), float.Parse(b[2], ci));
            var p = Fx.N(me.transform.position);
            var flat = new NV3(p.X - pitch.X, 0f, p.Z - pitch.Z);
            if (flat.Length() < 300f && p.Y > pitch.Y - 400f)
            {
                Teleport(back);
                Plugin.Logger.LogInfo("this save had you on an old pitch: back where you were before that match");
            }
        }
        catch (Exception e) { Plugin.Logger.LogWarning("return from the pitch: " + e.Message); }
        Plugin.SoccerReturn.Value = "";
    }

    static NV3 rescueFrom;
    static float rescueUntil = -1f, nextRescueLook;

    /// A save from an older version made on the pitch (nothing kept to bring you back): right after the world loads
    /// you fall and there's nothing at all below. Onto the nearest solid ground around instead of falling for ever.
    static void VoidRescue(float now)
    {
        if (rescueUntil < 0f) return;
        var me = EHS.PlayerRef.LocalPlayer;
        if (me == null || Exists || MenuHook.InMenu || now > rescueUntil) { rescueUntil = -1f; return; }
        if (LoadScreen.Showing || now < nextRescueLook) return; // the soccer loading screen builds its own pitch
        nextRescueLook = now + 0.5f;
        var p = Fx.N(me.transform.position);
        if (p.Y > rescueFrom.Y - 120f) return;
        int mask = ~((1 << 9) | (1 << 11) | (1 << 12) | (1 << 13) | (1 << 31) | (1 << me.gameObject.layer));
        if (Physics.Raycast(Fx.V(p), Vector3.down, 8000f, mask, QueryTriggerInteraction.Ignore)) { rescueUntil = -1f; return; } // a real fall
        rescueUntil = -1f;
        float[] rings = { 60f, 120f, 200f, 300f, 420f, 600f, 850f, 1200f, 1700f, 2400f, 3400f, 5000f };
        foreach (float d in rings)
        {
            bool found = false;
            NV3 best = default;
            float bestDy = float.MaxValue;
            for (int k = 0; k < 24; k++)
            {
                float a = k * MathF.PI / 12f;
                var top = new Vector3(rescueFrom.X + MathF.Cos(a) * d, rescueFrom.Y + 400f, rescueFrom.Z + MathF.Sin(a) * d);
                if (!Physics.Raycast(top, Vector3.down, out RaycastHit hit, 3000f, mask, QueryTriggerInteraction.Ignore)) continue;
                if (hit.normal.y < 0.6f) continue;
                var h = Fx.N(hit.point);
                float dy = MathF.Abs(h.Y - rescueFrom.Y);
                if (dy < bestDy) { bestDy = dy; best = h; found = true; }
            }
            if (!found) continue;
            Teleport(best + new NV3(0f, 2f, 0f));
            Plugin.Logger.LogInfo($"this save had you over the void (an old pitch): put on the ground {d:0} m away");
            return;
        }
        Plugin.Logger.LogWarning("this save has you over the void and no ground was found around");
    }

    /// The lobby host's match came in: join it once Flippy is in the world (the loading screen joins by itself).
    static void PendingJoin()
    {
        if (!pendingJoin) return;
        if (!Exists || Joined || Phase == Phase.Over) { pendingJoin = false; return; }
        if (EHS.PlayerRef.LocalPlayer == null || LoadScreen.Showing) return;
        pendingJoin = false;
        var (tr, tb) = Teams();
        Join(Party.PreferredTeam >= 0 ? Party.PreferredTeam : tr <= tb ? 0 : 1); // the team picked in the 2D lobby
        Menu.Close();
        Ui.Toast(Phase == Phase.Warmup ? $"⚽ You're in {Net.Name(Host)}'s lobby on the pitch: warm up!" : $"⚽ {Net.Name(Host)} started the match: you're in!");
        Plugin.Logger.LogInfo("joined the lobby host's match by itself");
    }

    /// Modded players in the lobby with their team, for the menu and the markers.
    internal static IEnumerable<(string name, int team, bool joined, int owner)> Players()
    {
        yield return (Net.Me != 0 ? Net.Name(Net.Me) + " (you)" : "You", MyTeam, Joined, LocalOwnerId());
        foreach (var p in Peers.Values) yield return (p.Name, p.Team, p.Joined, p.OwnerId);
    }
}
