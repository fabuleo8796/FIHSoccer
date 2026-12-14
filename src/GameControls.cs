using System;
using System.Collections.Generic;
using UnityEngine.InputSystem;

namespace FIHSoccer;

/// Switches the game's controls off while the panel is open, so typing and clicking don't flip the phone or open
/// the game's menus (StickerSwap's GameInputPause, as in Tripod Cam). Controls come back once Enter, Esc, the left
/// mouse button and the panel key are let go, so the closing press never leaks into the game.
internal static class GameControls
{
    static readonly List<InputAction> paused = new();
    static bool waitingForRelease;

    public static bool Active { get; private set; }

    static UnityEngine.CursorLockMode cursorWas = UnityEngine.CursorLockMode.None;
    static bool cursorVisibleWas = true;
    static UnityEngine.CursorLockMode lastLock = UnityEngine.CursorLockMode.None;
    static bool lastVisible = true;

    public static void Pause()
    {
        if (Active && !waitingForRelease) return;
        // the cursor as it was before this frame (another mod's panel on the same key, or our own full-time board,
        // may already have freed it this frame)
        if (!Active) { cursorWas = lastLock; cursorVisibleWas = lastVisible; }
        waitingForRelease = false;
        Active = true;
        try
        {
            var enabled = new Il2CppSystem.Collections.Generic.List<InputAction>();
            InputSystem.ListEnabledActions(enabled);
            for (var i = 0; i < enabled.Count; i++)
            {
                var action = enabled[i];
                if (action == null || IsPointer(action)) continue;
                action.Disable();
                paused.Add(action);
            }
        }
        catch (Exception e)
        {
            Plugin.Logger.LogWarning($"Couldn't pause the game's controls: {e.Message}");
        }
    }

    /// The mod is being switched off: the game gets its controls back now.
    public static void ReleaseNow()
    {
        foreach (var action in paused)
        {
            try { action?.Enable(); } catch { /* the action's owner may be gone */ }
        }
        paused.Clear();
        waitingForRelease = false;
        Active = false;
    }

    public static void Resume()
    {
        if (Active) waitingForRelease = true;
    }

    public static void Tick(Keyboard keyboard, Mouse mouse)
    {
        GuardCursor();
        if (!Active) { lastLock = UnityEngine.Cursor.lockState; lastVisible = UnityEngine.Cursor.visible; }
        if (!waitingForRelease) return;
        if (keyboard != null && (keyboard.enterKey.isPressed || keyboard.numpadEnterKey.isPressed || keyboard.escapeKey.isPressed
                                 || keyboard[Plugin.MenuKey.Value].isPressed)) return;
        if (mouse != null && mouse.leftButton.isPressed) return;
        foreach (var action in paused)
        {
            try { action?.Enable(); } catch { /* the action's owner may be gone */ }
        }
        paused.Clear();
        waitingForRelease = false;
        Active = false;
        // in the world (not the main menu): the cursor locked and hidden again, as the game had it
        if (!MenuHook.InMenu && EHS.PlayerRef.LocalPlayer != null)
        {
            UnityEngine.Cursor.lockState = cursorWas;
            UnityEngine.Cursor.visible = cursorVisibleWas;
            guardUntil = UnityEngine.Time.unscaledTime + 0.6f;
            guardLogged = false;
        }
    }

    static float guardUntil;
    static bool guardLogged;

    /// For a moment after our screens close, the cursor stays the way the game had it (something can take it back
    /// in the frames right after).
    static void GuardCursor()
    {
        if (guardUntil == 0f) return;
        if (Active || UnityEngine.Time.unscaledTime > guardUntil || MenuHook.InMenu) { guardUntil = 0f; return; }
        if (UnityEngine.Cursor.lockState != cursorWas || UnityEngine.Cursor.visible != cursorVisibleWas)
        {
            if (!guardLogged) { guardLogged = true; Plugin.Logger.LogInfo($"cursor taken back after closing ({UnityEngine.Cursor.lockState}): put back to {cursorWas}"); }
            UnityEngine.Cursor.lockState = cursorWas;
            UnityEngine.Cursor.visible = cursorVisibleWas;
        }
    }

    /// The UI's pointing, clicking and scrolling stay on; everything else pauses.
    static bool IsPointer(InputAction action)
    {
        var map = action.actionMap;
        if (map != null && map.name != "UI") return false;
        var name = (action.name ?? "").ToLowerInvariant();
        return name.Contains("point") || name.Contains("click") || name.Contains("scroll") || name.Contains("tracked");
    }
}
