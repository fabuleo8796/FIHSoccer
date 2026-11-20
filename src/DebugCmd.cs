using System;
using System.IO;
using System.Text;
using BepInEx;
using UnityEngine;
using NV3 = System.Numerics.Vector3;

namespace FIHSoccer;

/// Test commands (only with [Debug] Commands = true): the mod reads BepInEx/FIHSoccer_cmd.txt a few times a second,
/// runs each line and logs what happened, so a test can drive a match without a person at the keyboard. Commands:
/// (screenshots come from outside: ScreenCapture's rebuilt string binding can crash the game, kit trap 19) state, play, start, menu, click NAME, where NAME, goal red|blue, kick SPEED, ball, end, restart, leave,
/// back, quit.
internal static class DebugCmd
{
    static float next;
    static string File_ => Path.Combine(Paths.BepInExRootPath, "FIHSoccer_cmd.txt");
    internal static string Shots => Path.Combine(Paths.BepInExRootPath, "FIHSoccer_shots");

    internal static void Tick()
    {
        if (!Plugin.DebugCommands.Value || Time.unscaledTime < next) return;
        next = Time.unscaledTime + 0.25f;
        string[] lines;
        try
        {
            if (!File.Exists(File_)) return;
            lines = File.ReadAllLines(File_);
            File.Delete(File_);
        }
        catch { return; }
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            string result;
            try { result = Run(line); }
            catch (Exception e) { result = "failed: " + e; }
            Plugin.Logger.LogInfo($"[test] {line} -> {result}");
        }
    }

    static string Run(string line)
    {
        int sp = line.IndexOf(' ');
        string cmd = sp < 0 ? line : line.Substring(0, sp), arg = sp < 0 ? "" : line.Substring(sp + 1).Trim();
        switch (cmd)
        {
            case "state": return State();
            case "play": LoadScreen.QuickStart(); return "quick start";
            case "start": Match.Start(); return Match.Exists ? "started" : "not started";
            case "menu": Menu.Toggle(); return Menu.IsOpen ? "open" : "closed";
            case "click": return Ui.ClickNamed(arg) ? "clicked" : "not found";
            case "where": return Ui.Where(arg);
            case "goal":
            {
                if (!Match.Exists || Match.Ball == null) return "no match";
                float side = arg == "blue" ? -1f : 1f; // red scores in the +X goal
                var c = Match.Arena.Center;
                Match.Ball.Owner = Net.Me != 0 ? Net.Me : 1;
                Match.Ball.SetState(c + new NV3(side * (Arena.L / 2f - 1.5f), 1.2f, 0.5f), new NV3(side * 22f, 1f, 0f), NV3.Zero);
                return "shot at the " + (side > 0 ? "+X (blue's)" : "-X (red's)") + " goal";
            }
            case "kick":
            {
                if (!Match.Exists || Match.Ball == null) return "no match";
                float speed = arg.Length > 0 ? float.Parse(arg, System.Globalization.CultureInfo.InvariantCulture) : 20f;
                var b = Match.Ball.Pos;
                var goal = Match.Arena.Center + new NV3(Match.MyTeam == 0 ? Arena.L / 2f : -Arena.L / 2f, 1.5f, 0f);
                var dir = NV3.Normalize(goal - b);
                Match.Ball.Owner = Net.Me != 0 ? Net.Me : 1;
                Match.Ball.Launch(dir * speed + new NV3(0f, 3f, 0f), b - dir * Match.Ball.Radius);
                return $"kicked at {speed} m/s";
            }
            case "roll":
            {
                // the real kick path: the ball rolls into Flippy, whose collider hits it back (Ball.TryKick)
                if (!Match.Exists || Match.Ball == null) return "no match";
                var me = EHS.PlayerRef.LocalPlayer;
                if (me == null) return "no player";
                var p = Fx.N(me.transform.position);
                var c = Match.Arena.Center;
                var dir = new NV3(c.X - p.X, 0f, c.Z - p.Z);
                dir = dir.LengthSquared() > 0.01f ? NV3.Normalize(dir) : NV3.UnitX;
                var start = p + dir * 5f;
                start.Y = c.Y + Match.Ball.Radius + 0.05f;
                float speed = arg.Length > 0 ? float.Parse(arg, System.Globalization.CultureInfo.InvariantCulture) : 9f;
                Match.Ball.SetState(start, -dir * speed, NV3.Zero);
                return $"rolling at Flippy from 5 m at {speed} m/s";
            }
            case "size":
            {
                int i = int.Parse(arg);
                Match.SetBallSize(i);
                return "ball size " + Match.BallSizeNames[Match.BallSizeIndex] + (Match.Ball != null ? $" r {Match.Ball.Radius}" : "");
            }
            case "ball": Match.ResetBall(); return "reset";
            case "end": Match.End(); return "ended";
            case "restart": Match.Restart(); return "restart";
            case "leave": Match.Leave(); return "left";
            case "back": Match.BackToPitch(); return "back";
            case "quit": Application.Quit(); return "quitting";
        }
        return "unknown command";
    }

    static string State()
    {
        var sb = new StringBuilder();
        sb.Append($"screen {Screen.width}x{Screen.height} {Screen.fullScreenMode}; menu {MenuHook.InMenu}; loading {LoadScreen.Showing}; home world {MenuScene.Running}");
        sb.Append($"; match {Match.Exists} joined {Match.Joined} host {Match.IsHost} phase {Match.Phase} score {Match.ScoreR}-{Match.ScoreB} time {Match.TimeLeft:0}");
        if (Match.Exists && Match.Arena != null) sb.Append($"; centre {Match.Arena.Center}");
        if (Match.Ball != null) sb.Append($"; ball {Match.Ball.Pos} v {Match.Ball.Vel.Length():0.0} frozen {Match.Ball.Frozen}");
        var me = EHS.PlayerRef.LocalPlayer;
        if (me != null) sb.Append($"; me {Fx.N(me.transform.position)}");
        sb.Append($"; soccer menu {Menu.IsOpen}; cursor {Cursor.lockState} {Cursor.visible}");
        return sb.ToString();
    }
}
