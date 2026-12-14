using System;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using Il2CppInterop.Runtime.Injection;
using UnityEngine;
using UnityEngine.InputSystem;
using Object = UnityEngine.Object;

namespace FIHSoccer;

/// FIH Soccer for Flipping is Hard: a soccer pitch in the sky, a ball you hit with Flippy (the harder you hit it, the
/// faster it flies, and a fast ball catches fire), a double jump on the pitch, goals, a scoreboard and a match clock,
/// for you alone or for everyone in the lobby who has the mod (Steam peer-to-peer, outside the game's netcode).
/// B opens the soccer menu.
[BepInPlugin(Guid, "FIH Soccer", Version)]
public class Plugin : BasePlugin
{
    public const string Guid = "com.fabuleo8796.fihsoccer", Version = "0.9.1";
    internal static ManualLogSource Logger;
    internal static string Folder;
    internal static ConfigEntry<Key> MenuKey;
    internal static ConfigEntry<bool> DoubleJump, Fire, SoccerHome, AutoMatch, QuickPlay, DebugCommands, Stadium, CrowdSounds, ClothNets, Ultra, StadiumDaylight, TeamColours, TeamKits, Intro;
    internal static ConfigEntry<float> FireSpeed, KickPower, SoundVolume, FirePower, DoubleJumpPower, PurplePower;
    internal static ConfigEntry<int> TeamSize, CpuLevel;
    internal static ConfigEntry<string> SoccerWorld, BotLook, SoccerReturn;
    internal static ConfigEntry<int> SoccerSlot;

    public override void Load()
    {
        Logger = Log;
        Folder = Path.GetDirectoryName(typeof(Plugin).Assembly.Location);
        if (string.IsNullOrEmpty(Folder)) Folder = Path.Combine(Paths.PluginPath, "FIHSoccer");
        MenuKey = Config.Bind("Keys", "Menu", Key.B, "Opens and closes the soccer menu (B: free in the game and in the other FIH mods; Body Accessories uses X).");
        // 0.7.1 moved the menu from Insert (which plenty of keyboards don't have) to X: old settings follow once
        var keyVersion = Config.Bind("Internal", "KeyVersion", 0, "Which default keys this file was written with. Not a setting; leave it alone.");
        if (keyVersion.Value < 1)
        {
            if (MenuKey.Value == Key.Insert) MenuKey.Value = Key.X;
            keyVersion.Value = 1;
        }
        // 0.9.0: X is Body Accessories' panel key (both panels opened at once): the soccer menu moves to B

        DoubleJump = Config.Bind("Soccer", "DoubleJump", true, "A second jump in the air while you're on the pitch (Space again).");
        Fire = Config.Bind("Soccer", "FireEffects", true, "The ball catches fire when it flies fast.");
        FireSpeed = Config.Bind("Soccer", "FireSpeed", 16f, "Ball speed (m/s) where the fire starts.");
        KickPower = Config.Bind("Soccer", "KickPower", 1.25f, "How hard Flippy hits the ball (1 = plain bounce).");
        FirePower = Config.Bind("Soccer", "FirePower", 1.3f, "How much harder a fire shot flies than a normal hit (1 = the same). It also drops slower, so it carries further.");
        PurplePower = Config.Bind("Soccer", "PurplePower", 1.75f, "How much harder a purple shot (a fire shot hit while you're in the air) flies than a normal hit.");
        TeamSize = Config.Bind("Bots", "TeamSize", 2, "CPU players fill each team up to this many players: 0 = no bots, 1 = 1v1, 2 = 2v2, 3 = 3v3 (the host's setting counts).");
        BotLook = Config.Bind("Bots", "Look", "Muddy", "What the CPU players look like: Muddy (the game's own NPC, borrowed from the game's skins) or Phone (the crowd's phones in team colours).");
        CpuLevel = Config.Bind("Bots", "Level", 1, "How good the CPU players are: 0 Easy, 1 Normal, 2 Hard, 3 Pro.");
        DoubleJumpPower = Config.Bind("Soccer", "DoubleJumpPower", 1f, "Strength of the double jump, compared with your normal jump (1 = the same).");
        Stadium = Config.Bind("Soccer", "Stadium", true, "The stadium and its crowd around the pitch (off: just the floating pitch).");
        ClothNets = Config.Bind("Graphics", "ClothNets", true, "The goal nets are real cloth: they bulge and swing when the ball hits them (off: a simple ripple). Only your game; takes effect on the next pitch.");
        StadiumDaylight = Config.Bind("Graphics", "StadiumDaylight", true, "Near the pitch: a clear midday look (white sun, blue sky, neutral colours) instead of the colours of the game area you came from (a late area tinted the whole stadium red). Only your game.");
        Ultra = Config.Bind("Graphics", "UltraRealistic", true, "Ultra realistic look at the pitch and on the soccer home screen: shiny materials and reflections, bumpy grass, bloom, richer colour, floodlight glow, crowd shadows. Only your game. Off if your FPS drops.");
        Intro = Config.Bind("Soccer", "Intro", true, "The intro when the game starts (once per launch; any key skips it).");
        TeamKits = Config.Bind("Soccer", "TeamKits", true, "On the pitch every player wears their team's kit (red or blue) instead of their body skin; charms, hats, capes and the rest stay. Only looks: your skins aren't changed.");
        TeamColours = Config.Bind("Bots", "TeamColours", true, "The Muddy CPU players in their team's colour: a red Muddy and a blue Muddy (off: Muddy's own purple).");
        CrowdSounds = Config.Bind("Soccer", "CrowdSounds", true, "The crowd's murmur, its oohs on fire shots and its roar on goals.");
        SoccerHome = Config.Bind("Home", "SoccerHomeScreen", true, "Replace the game's home screen with the FIH Soccer one (off: the classic Flipping is Hard menu).");
        AutoMatch = Config.Bind("Home", "StartMatchWhenPlaying", true, "After PLAY on the soccer home screen, start a match as soon as you're in the world (after JOIN: join the host's match).");
        QuickPlay = Config.Bind("Home", "QuickPlay", true, "PLAY goes straight to the pitch on the multiplayer save (it hosts a lobby your friends can join; your own runs are never touched). Off: the game's save list.");
        SoundVolume = Config.Bind("Soccer", "SoundVolume", 0.45f, "Volume of the soccer sounds (0 = off).");
        SoccerReturn = Config.Bind("Internal", "ReturnFromPitch", "", "Where you were before your last match (a save made on the pitch brings you back there). Not a setting.");
        if (keyVersion.Value < 2)
        {
            // 0.7.2: quieter by default; the old default (0.8) follows once
            if (MathF.Abs(SoundVolume.Value - 0.8f) < 0.01f) SoundVolume.Value = 0.45f;
            keyVersion.Value = 2;
        }
        if (keyVersion.Value < 3)
        {
            if (MenuKey.Value == Key.X) MenuKey.Value = Key.B;
            keyVersion.Value = 3;
        }
        SoccerWorld = Config.Bind("Home", "SoccerSave", "", "The save PLAY uses (its world id; made the first time in an empty slot, so your runs are never touched). Empty: pick one next time.");
        SoccerSlot = Config.Bind("Home", "SoccerSlotPending", -1, "Internal: the empty slot the soccer save was started in, until its world id is known.");
        DebugCommands = Config.Bind("Debug", "Commands", false, "For testing: run commands from BepInEx/FIHSoccer_cmd.txt (and log every sound). Leave off.");
        Stats.Load();

        Net.Resolve();
        Match.Changed += Menu.MarkDirty;
        ClassInjector.RegisterTypeInIl2Cpp<SoccerDriver>();
        host = new GameObject("FIHSoccer");
        Own.Keep(host);
        host.hideFlags = HideFlags.HideAndDontSave;
        host.AddComponent<SoccerDriver>();
        Log.LogInfo($"FIH Soccer {Version} loaded: {MenuKey.Value} opens the soccer menu.");
    }

    static GameObject host;

    /// FIH Mods Menu can switch the mod off without restarting: the match ends (you're taken back where you were),
    /// the lobby is left, the game's own home screen, skins, sky and controls come back, and every soccer object goes.
    public override bool Unload()
    {
        void Try(System.Action a, string what) { try { a(); } catch (System.Exception e) { Log.LogWarning($"switch off ({what}): {e.Message}"); } }
        Match.Changed -= Menu.MarkDirty;
        Try(Menu.Close, "menu");
        Try(Match.Leave, "leave the pitch");
        Try(Match.Quit, "match");
        Try(Training.Stop, "training");
        Try(Party.Leave, "lobby");
        Try(MenuHook.Shutdown, "home screen");
        // one last pass with no match and no home world: each part puts the game's own look back
        float later = Time.unscaledTime + 1e6f;
        Try(() => TeamKit.Tick(later), "team kits");
        Try(() => NoHelpBeam.Tick(later), "help beam");
        Try(() => StadiumSky.Tick(later), "stadium daylight");
        Try(() => UltraLook.Tick(later), "ultra realistic");
        Try(StadiumSky.Unhook, "camera hooks");
        GameControls.ReleaseNow();
        Try(Own.DestroyAll, "objects");
        Try(Fx.UnloadGlow, "glow shader");
        host = null; // in Own's list: already destroyed
        Log.LogInfo("FIH Soccer switched off");
        return true;
    }

    internal static string ConfigFolder => Path.Combine(Paths.ConfigPath, "FIHSoccer");
}
