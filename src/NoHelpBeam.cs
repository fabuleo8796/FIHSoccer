using System;
using System.Collections.Generic;
using UnityEngine.InputSystem;

namespace FIHSoccer;

/// No help beam on the pitch: in multiplayer the game's help beam (right mouse) would appear in the middle of a match.
/// While you're in a soccer match its input action is switched off; it comes back when the match ends or you leave.
internal static class NoHelpBeam
{
    static readonly List<InputAction> off = new();
    static float next;
    static bool logged;

    internal static void Tick(float now)
    {
        if (now < next) return;
        next = now + 0.5f;
        bool want = Match.Exists && Match.Joined && !MenuHook.InMenu;
        if (!want)
        {
            if (off.Count > 0) Restore();
            return;
        }
        try
        {
            var enabled = new Il2CppSystem.Collections.Generic.List<InputAction>();
            InputSystem.ListEnabledActions(enabled);
            for (int i = 0; i < enabled.Count; i++)
            {
                var a = enabled[i];
                if (a == null) continue;
                string n = (a.name ?? "").ToLowerInvariant();
                if (!n.Contains("beam") && !n.Contains("helpb")) continue;
                a.Disable();
                off.Add(a);
                if (!logged) { logged = true; Plugin.Logger.LogInfo($"help beam off on the pitch (action \"{a.name}\")"); }
            }
        }
        catch (Exception e) { Plugin.Logger.LogWarning("help beam: " + e.Message); }
    }

    static void Restore()
    {
        foreach (var a in off)
        {
            try { a?.Enable(); } catch { /* its owner may be gone */ }
        }
        off.Clear();
    }
}
