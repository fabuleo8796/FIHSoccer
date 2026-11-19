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
/// Insert opens the soccer menu.
[BepInPlugin(Guid, "FIH Soccer", Version)]
public class Plugin : BasePlugin
{
    public const string Guid = "com.fabuleo8796.fihsoccer", Version = "0.2.1";
    internal static ManualLogSource Logger;
    internal static string Folder;
    internal static ConfigEntry<Key> MenuKey;
    internal static ConfigEntry<bool> DoubleJump, Fire, SoccerHome, AutoMatch, QuickPlay;
    internal static ConfigEntry<float> FireSpeed, KickPower, SoundVolume;

    public override void Load()
    {
        Logger = Log;
        Folder = Path.GetDirectoryName(typeof(Plugin).Assembly.Location);
        if (string.IsNullOrEmpty(Folder)) Folder = Path.Combine(Paths.PluginPath, "FIHSoccer");
        MenuKey = Config.Bind("Keys", "Menu", Key.Insert, "Opens and closes the soccer menu (Insert: F1-F11 are taken by your other mods).");
        DoubleJump = Config.Bind("Soccer", "DoubleJump", true, "A second jump in the air while you're on the pitch (Space again).");
        Fire = Config.Bind("Soccer", "FireEffects", true, "The ball catches fire when it flies fast.");
        FireSpeed = Config.Bind("Soccer", "FireSpeed", 16f, "Ball speed (m/s) where the fire starts.");
        KickPower = Config.Bind("Soccer", "KickPower", 1.25f, "How hard Flippy hits the ball (1 = plain bounce).");
        SoccerHome = Config.Bind("Home", "SoccerHomeScreen", true, "Replace the game's home screen with the FIH Soccer one (off: the classic Flipping is Hard menu).");
        AutoMatch = Config.Bind("Home", "StartMatchWhenPlaying", true, "After PLAY on the soccer home screen, start a match as soon as you're in the world (after JOIN: join the host's match).");
        QuickPlay = Config.Bind("Home", "QuickPlay", true, "PLAY goes straight to the pitch on the multiplayer save (it hosts a lobby your friends can join; your own runs are never touched). Off: the game's save list.");
        SoundVolume = Config.Bind("Soccer", "SoundVolume", 0.8f, "Volume of the soccer sounds (0 = off).");
        Stats.Load();

        Net.Resolve();
        Match.Changed += Menu.MarkDirty;
        ClassInjector.RegisterTypeInIl2Cpp<SoccerDriver>();
        var host = new GameObject("FIHSoccer");
        Object.DontDestroyOnLoad(host);
        host.hideFlags = HideFlags.HideAndDontSave;
        host.AddComponent<SoccerDriver>();
        Log.LogInfo($"FIH Soccer {Version} loaded: {MenuKey.Value} opens the soccer menu.");
    }

    internal static string ConfigFolder => Path.Combine(Paths.ConfigPath, "FIHSoccer");
}
