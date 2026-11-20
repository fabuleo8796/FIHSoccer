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
    float jumpSpeed = 7f, lastJumpTime = float.NaN, measureUntil, measureBase, measurePeak, prevVy;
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
        if (Time.unscaledTime - started < 3f) return; // let the game start first
        DebugCmd.Tick();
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
        Effects.Tick(Time.unscaledDeltaTime, MenuScene.Cam != null ? MenuScene.Cam : cam);
        try { Crowd.Frame(); }
        catch (Exception e) { if (!loggedHome) { loggedHome = true; Plugin.Logger.LogError("crowd sound: " + e); } }
        Menu.Tick();
        Hud.Tick();
        Hud.Markers(cam);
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
            LoadScreen.Tick();
        }
        catch (Exception e) { if (!loggedHome) { loggedHome = true; Plugin.Logger.LogError("home screen: " + e); } }
    }

    /// Space again in the air (once, until you touch something), only on the pitch. It's a second normal jump from
    /// where you are: as strong as your own jumps (measured), along the way Flippy points: upright it goes up, leaning
    /// it goes more forward (the way he leans) and less up. The up speed is set, not added, so jumping again right
    /// after the first jump doesn't fling you into the sky.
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
        if (usedDouble || Time.time - airSince < 0.12f || !kb.spaceKey.wasPressedThisFrame) return;
        usedDouble = true;
        var v = Fx.N(me.rb.linearVelocity);
        var up = Fx.N(me.transform.up);
        if (up.Y < 0f) up = -up; // upside down: the end that's up
        var dir = NV3.Normalize(up + new NV3(0f, 0.6f, 0f));
        var add = dir * (jumpSpeed * Math.Clamp(Plugin.DoubleJumpPower.Value, 0.2f, 3f));
        var side = new NV3(v.X, 0f, v.Z) * 0.65f + new NV3(add.X, 0f, add.Z);
        me.rb.linearVelocity = Fx.V(new NV3(side.X, MathF.Max(v.Y, add.Y), side.Z));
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
                if (got > 2.5f && got < 16f) jumpSpeed = jumpSpeed * 0.5f + got * 0.5f;
                measureUntil = 0f;
            }
            prevVy = vy;
        }
        catch { }
    }
}
