using System;
using Il2CppInterop.Runtime.Attributes;
using UnityEngine;
using UnityEngine.InputSystem;
using NV3 = System.Numerics.Vector3;

namespace FIHSoccer;

/// Runs everything: the menu key, the match (network, ball, phases), the HUD and markers, the fire, and the double
/// jump on the pitch. Kicks run in FixedUpdate, with the game's physics (50 Hz).
public class SoccerDriver : MonoBehaviour
{
    public SoccerDriver(IntPtr ptr) : base(ptr) { }

    float started;
    bool usedDouble;
    float airSince;
    // your normal jump, measured from your own jumps: how much up speed one gives
    float jumpSpeed = 7f, lastJumpTime = float.NaN, measureUntil, measureBase, measurePeak, prevVy, lastReset = -9f;
    internal static float FlipResetAt = -99f, DoubleJumpAt = -99f; // for the training drills
    bool measured;
    static bool loggedError, loggedHome;

    void Start()
    {
        started = Time.unscaledTime;
    }

    void Update()
    {
        try { Frame(); }
        catch (Exception e) { if (!loggedError) { loggedError = true; Plugin.Logger.LogError("soccer: " + e); } }
    }

    void FixedUpdate()
    {
        try { MenuScene.FixedTick(); }
        catch (Exception e) { if (!loggedHome) { loggedHome = true; Plugin.Logger.LogError("home physics: " + e); } }
        try { Match.FixedTick(); }
        catch (Exception e) { if (!loggedError) { loggedError = true; Plugin.Logger.LogError("soccer physics: " + e); } }
    }

    [HideFromIl2Cpp]
    void Frame()
    {
        Sfx.Prepare(); // the sounds are made in the background from the start (once per version)
        if (Time.unscaledTime - started < 3f) return; // let the game start first
        DebugCmd.Tick();
        if (Time.unscaledTime - started > 15f)
        {
            try { GameSkins.Tick(); NpcModel.Tick(); }
            catch (Exception e) { if (!loggedHome) { loggedHome = true; Plugin.Logger.LogError("skins: " + e); } }
        }
        // Flippy Auras loads the same glow shader a few seconds after launch: wait, then reuse its copy (loading ours
        // first would stop Auras' from loading)
        if (Match.Exists || Time.unscaledTime - started > 20f) Fx.TickGlow();
        var kb = Keyboard.current;
        var mouse = Mouse.current;
        Home();
        if (kb != null && kb[Plugin.MenuKey.Value].wasPressedThisFrame && !MenuHook.InMenu && !LoadScreen.Showing) Menu.Toggle();
        if (Menu.IsOpen && kb != null && kb.escapeKey.wasPressedThisFrame) Menu.Toggle();
        GameControls.Tick(kb, mouse);
        var cam = Camera.main;
        Match.Tick(cam);
        TeamKit.Tick(Time.unscaledTime);
        NoHelpBeam.Tick(Time.unscaledTime);
        Friends.Tick();
        try { Party.Tick(); } catch (Exception e) { Plugin.Logger.LogWarning("lobby: " + e.Message); }
        Effects.Tick(Time.unscaledDeltaTime, MenuScene.Cam != null ? MenuScene.Cam : cam);
        try { StadiumSky.Tick(Time.unscaledTime); }
        catch (Exception e) { if (!loggedHome) { loggedHome = true; Plugin.Logger.LogError("stadium daylight: " + e); } }
        try { UltraLook.Tick(Time.unscaledTime); }
        catch (Exception e) { if (!loggedHome) { loggedHome = true; Plugin.Logger.LogError("ultra realistic: " + e); } }
        try { Crowd.Frame(); }
        catch (Exception e) { if (!loggedHome) { loggedHome = true; Plugin.Logger.LogError("crowd sound: " + e); } }
        Menu.Tick();
        Hud.Tick();
        Hud.Markers(cam);
        try { TrailerCam.Tick(); } catch (Exception e) { Plugin.Logger.LogWarning("trailer camera: " + e.Message); }
        Ui.Tick();
        DoubleJump(kb);
    }

    /// The home screen: the menu hook, its 3D world, its UI, the loading screen. Kept apart, so a failure there
    /// never stops the match code (kit trap 27).
    [HideFromIl2Cpp]
    void Home()
    {
        try
        {
            float dt = Time.unscaledDeltaTime;
            MenuHook.Tick();
            MenuScene.Tick(dt);
            HomeUI.Tick(dt);
            LobbyScreen.Tick();
            Intro.Tick();
            LoadScreen.Tick();
        }
        catch (Exception e) { if (!loggedHome) { loggedHome = true; Plugin.Logger.LogError("home screen: " + e); } }
    }

    /// Space again in the air (once, until you touch something), only on the pitch: a fresh jump from where you are,
    /// at least 9.5 m/s up (or 1.3x your own measured jump if that's more), along the way Flippy points (upright: up;
    /// leaning: more forward). The up speed is set, not added (no flinging into the sky right after a jump), and all the
    /// speed you had is kept, so it never feels like it stops you.
    [HideFromIl2Cpp]
    void DoubleJump(Keyboard kb)
    {
        if (!Plugin.DoubleJump.Value || !Match.Exists || !Match.Joined || kb == null || Menu.IsOpen) return;
        var me = EHS.PlayerRef.LocalPlayer;
        if (me == null || me.groundContact == null || me.rb == null) return;
        MeasureJump(me);
        if (!Match.Arena.OnPitch(Fx.N(me.transform.position))) return;
        bool touching = me.groundContact.IsTouching();
        if (touching) { usedDouble = false; airSince = Time.time; return; }
        // a flip reset (as in Rocket League): in the air, Flippy's underside touches the ball: the double jump is back
        var ball = Match.Ball;
        if (usedDouble && ball != null && Time.unscaledTime - ball.UnderTouchAt < 0.12f && Time.time - lastReset > 0.4f)
        {
            usedDouble = false;
            lastReset = Time.time;
            FlipResetAt = Time.unscaledTime;
            var at = Fx.N(me.transform.position);
            Ball.Burst(at, Fx.C(0.35f, 1f, 0.9f), 26, 4.5f);
            Effects.DoubleJump(at - new NV3(0, 0.5f, 0));
            Sfx.Play("reset", 0.7f);
        }
        if (usedDouble || Time.time - airSince < 0.12f || !kb.spaceKey.wasPressedThisFrame) return;
        usedDouble = true;
        DoubleJumpAt = Time.unscaledTime;
        var v = Fx.N(me.rb.linearVelocity);
        var up = Fx.N(me.transform.up);
        if (up.Y < 0f) up = -up; // upside down: the end that's up
        var dir = NV3.Normalize(up + new NV3(0f, 0.9f, 0f));
        float strength = MathF.Max(9.5f, jumpSpeed * 1.3f) * Math.Clamp(Plugin.DoubleJumpPower.Value, 0.2f, 3f);
        var add = dir * strength;
        float vy = MathF.Max(v.Y, MathF.Max(add.Y, strength * 0.75f)); // even leaning hard, it still lifts you
        me.rb.linearVelocity = Fx.V(new NV3(v.X + add.X, vy, v.Z + add.Z));
        Ball.Burst(Fx.N(me.transform.position) - new NV3(0, 0.6f, 0), Fx.C(0.85f, 0.95f, 1f), 18, 3.5f);
        Effects.DoubleJump(Fx.N(me.transform.position) - new NV3(0, 0.7f, 0));
        Sfx.Play("whoosh", 0.55f, Sfx.Vary());
    }

    /// The game's own jump (movementJump.LastJumpTime changes): the up speed it gave, averaged over your jumps.
    [HideFromIl2Cpp]
    void MeasureJump(EHS.PlayerRef me)
    {
        try
        {
            float vy = me.rb.linearVelocity.y;
            var mj = me.movementJump;
            float t = mj != null ? mj.LastJumpTime : float.NaN;
            if (!float.IsNaN(t) && t != lastJumpTime)
            {
                if (!float.IsNaN(lastJumpTime)) { measureUntil = Time.time + 0.25f; measureBase = MathF.Max(prevVy, -2f); measurePeak = vy; }
                lastJumpTime = t;
            }
            if (Time.time < measureUntil) measurePeak = MathF.Max(measurePeak, vy);
            else if (measureUntil > 0f)
            {
                float got = measurePeak - measureBase;
                if (got > 2.5f && got < 16f)
                {
                    bool first = !measured;
                    measured = true;
                    jumpSpeed = first ? got : jumpSpeed * 0.5f + got * 0.5f;
                    if (first) Plugin.Logger.LogInfo($"double jump: your jump gives {got:0.0} m/s up, the double jump {MathF.Max(9.5f, jumpSpeed * 1.3f) * Plugin.DoubleJumpPower.Value:0.0}");
                }
                measureUntil = 0f;
            }
            prevVy = vy;
        }
        catch { }
    }
}
