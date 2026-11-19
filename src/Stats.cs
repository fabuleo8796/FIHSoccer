using System;
using System.Globalization;
using System.IO;

namespace FIHSoccer;

/// Your soccer record on the home screen's player card: goals (you touched it last), matches played, fire shots, wins.
/// Kept in BepInEx/config/FIHSoccer/stats.txt.
internal static class Stats
{
    internal static int Goals, Matches, FireShots, Wins;
    static bool loaded;
    static string File_ => Path.Combine(Plugin.ConfigFolder, "stats.txt");

    internal static void Load()
    {
        if (loaded) return;
        loaded = true;
        try
        {
            if (!File.Exists(File_)) return;
            foreach (var line in File.ReadAllLines(File_))
            {
                var kv = line.Split('=');
                if (kv.Length != 2 || !int.TryParse(kv[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v)) continue;
                switch (kv[0].Trim())
                {
                    case "goals": Goals = v; break;
                    case "matches": Matches = v; break;
                    case "fireshots": FireShots = v; break;
                    case "wins": Wins = v; break;
                }
            }
        }
        catch (Exception e) { Plugin.Logger.LogWarning("stats: " + e.Message); }
    }

    internal static void Add(ref int counter)
    {
        Load();
        counter++;
        try
        {
            Directory.CreateDirectory(Plugin.ConfigFolder);
            File.WriteAllText(File_, $"goals={Goals}\nmatches={Matches}\nfireshots={FireShots}\nwins={Wins}\n");
        }
        catch (Exception e) { Plugin.Logger.LogWarning("stats: " + e.Message); }
    }
}
