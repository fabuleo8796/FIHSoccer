using System;
using System.IO;
using System.Text;
using BepInEx;
using UnityEngine;
using Object = UnityEngine.Object;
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
            case "intro": Intro.Play(); return "intro";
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
            case "bots": return Bots.Describe();
            case "npcs": return NpcModel.List();
            case "npcparts": return NpcModel.Parts();
            case "view": return View(arg);
            case "tcam": return TrailerCam.Command(arg);
            case "kitdump": return TeamKit.Dump();
            case "posebots": Bots.Posed = arg == "red" ? 0 : arg == "blue" ? 1 : arg == "both" ? 2 : -1; return "posebots " + Bots.Posed;
            case "shot":
            {
                // a special shot at the goal: shot blue|fire|purple|normal speed [height]
                if (!Match.Exists || Match.Ball == null) return "no match";
                var a = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                int k = a[0] == "blue" ? Ball.Blue : a[0] == "fire" ? Ball.FireShot : a[0] == "purple" ? Ball.Purple : 0;
                float speed = a.Length > 1 ? float.Parse(a[1], System.Globalization.CultureInfo.InvariantCulture) : 25f;
                float up = a.Length > 2 ? float.Parse(a[2], System.Globalization.CultureInfo.InvariantCulture) : 2.5f;
                var b = Match.Ball.Pos;
                var goal = Match.Arena.Center + new NV3(Match.MyTeam == 0 ? Arena.L / 2f : -Arena.L / 2f, 1.2f, 0f);
                var dir = NV3.Normalize(goal - b);
                Match.Ball.Owner = Net.Me != 0 ? Net.Me : 1;
                Match.Ball.Launch(dir * speed + new NV3(0f, up, 0f), b - dir * Match.Ball.Radius, k);
                return $"{a[0]} shot at {speed} m/s";
            }
            case "place":
            {
                // the ball at x y z from the centre, still
                if (!Match.Exists || Match.Ball == null) return "no match";
                var a = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                float P(int i) => float.Parse(a[i], System.Globalization.CultureInfo.InvariantCulture);
                Match.Ball.Owner = Net.Me != 0 ? Net.Me : 1;
                Match.Ball.SetState(Match.Arena.Center + new NV3(P(0), P(1), P(2)), NV3.Zero, NV3.Zero);
                return "placed";
            }
            case "team": Match.SetTeam(arg == "blue" ? 1 : 0); return "team " + arg;
            case "cpus":
            {
                var a = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                Plugin.TeamSize.Value = int.Parse(a[0]);
                if (a.Length > 1) Plugin.CpuLevel.Value = int.Parse(a[1]);
                Match.Touch();
                return $"cpus {Plugin.TeamSize.Value} level {Plugin.CpuLevel.Value}";
            }
            case "training": Training.Start(); return "training";
        }
        return "unknown command";
    }

    static GameObject viewGo;

    /// A test camera over the screen: "view x y z tx ty tz" (metres from the pitch's centre, or the home world's), from
    /// a point looking at a point; "view off" removes it.
    static string View(string arg)
    {
        if (arg == "off" || arg.Length == 0) { if (viewGo != null) Object.Destroy(viewGo); viewGo = null; return "view off"; }
        var n = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (n.Length < 6) return "view x y z tx ty tz";
        float F(int i) => float.Parse(n[i], System.Globalization.CultureInfo.InvariantCulture);
        var c = Match.Exists ? Match.Center : MenuScene.Center;
        if (viewGo == null)
        {
            viewGo = new GameObject("FIHSoccer test view");
            Object.DontDestroyOnLoad(viewGo);
            var cam = viewGo.AddComponent<Camera>();
            cam.depth = 100f;
            cam.fieldOfView = 50f;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 1500f;
        }
        var at = c + new NV3(F(0), F(1), F(2));
        var to = c + new NV3(F(3), F(4), F(5));
        viewGo.transform.position = Fx.V(at);
        viewGo.transform.rotation = Quaternion.LookRotation(Fx.V(to - at), Vector3.up);
        return $"view at {at}";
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
