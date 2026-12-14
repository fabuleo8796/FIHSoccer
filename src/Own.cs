using System.Collections.Generic;
using UnityEngine;

namespace FIHSoccer;

/// Every object the mod keeps across scenes (DontDestroyOnLoad) is listed here, so switching the mod off
/// (FIH Mods Menu, no restart) can take them all away.
internal static class Own
{
    static readonly List<Object> kept = new();

    internal static void Keep(Object o)
    {
        Object.DontDestroyOnLoad(o);
        kept.Add(o);
    }

    internal static void DestroyAll()
    {
        foreach (var o in kept) if (o != null) Object.Destroy(o);
        kept.Clear();
    }
}
