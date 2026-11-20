using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using BepInEx;
using UnityEngine;
using NV3 = System.Numerics.Vector3;

namespace FIHSoccer;

/// The soccer sounds, made by the mod itself (synthesised into small WAV files in BepInEx/cache/FIHSoccer, no
/// recordings) and played through the game's own FMOD (its core system, from FMODUnity.RuntimeManager), because the
/// game's audio is FMOD only. World sounds get quieter with distance from the camera.
internal static unsafe class Sfx
{
    const string Lib = "fmodstudio"; // the game's FMOD; its core API is in the same DLL (FMOD5_* exports)
    const uint Mode = 0x1 | 0x8 | 0x100; // LOOP_OFF | 2D | CREATESAMPLE

    [DllImport(Lib)] static extern int FMOD5_System_CreateSound(IntPtr system, byte* name, uint mode, IntPtr exinfo, out IntPtr sound);
    [DllImport(Lib)] static extern int FMOD5_System_PlaySound(IntPtr system, IntPtr sound, IntPtr group, int paused, out IntPtr channel);
    [DllImport(Lib)] static extern int FMOD5_Channel_SetVolume(IntPtr channel, float volume);
    [DllImport(Lib)] static extern int FMOD5_Channel_SetPitch(IntPtr channel, float pitch);
    [DllImport(Lib)] static extern int FMOD5_Channel_SetPaused(IntPtr channel, int paused);
    [DllImport(Lib)] static extern int FMOD5_Channel_Stop(IntPtr channel);
    const uint LoopMode = 0x2 | 0x8 | 0x100; // LOOP_NORMAL | 2D | CREATESAMPLE
    static readonly Dictionary<string, IntPtr> loops = new();

    static IntPtr system;
    static bool off, written;
    static float nextTry;
    static readonly Dictionary<string, IntPtr> sounds = new();
    static readonly Dictionary<string, float> lastPlayed = new();
    static readonly System.Random rnd = new();

    static string Folder => Path.Combine(Paths.CachePath, "FIHSoccer");

    static bool Ready()
    {
        if (system != IntPtr.Zero) return true;
        if (off || Time.unscaledTime < nextTry) return false;
        nextTry = Time.unscaledTime + 2f;
        try
        {
            if (!written) { Synth.WriteAll(Folder); written = true; }
            system = FMODUnity.RuntimeManager.CoreSystem.handle;
            if (system != IntPtr.Zero) Plugin.Logger.LogInfo("sounds ready (the game's FMOD)");
        }
        catch (Exception e)
        {
            off = true;
            Plugin.Logger.LogWarning("no sounds: " + e.Message);
        }
        return system != IntPtr.Zero;
    }

    static IntPtr Sound(string name, bool loop = false)
    {
        string key = loop ? name + "#loop" : name;
        if (sounds.TryGetValue(key, out var s)) return s;
        var path = Path.Combine(Folder, name + ".wav");
        var bytes = Encoding.UTF8.GetBytes(path + "\0");
        int r;
        fixed (byte* p = bytes) r = FMOD5_System_CreateSound(system, p, loop ? LoopMode : Mode, IntPtr.Zero, out s);
        if (r != 0) { Plugin.Logger.LogWarning($"sound {name}: FMOD error {r}"); s = IntPtr.Zero; }
        sounds[key] = s;
        return s;
    }

    /// A looping sound (the crowd) at this volume; 0 stops it. Called every frame: it starts, follows the volume, and
    /// starts again if FMOD dropped the channel.
    internal static void Loop(string name, float volume)
    {
        float v = volume * Plugin.SoundVolume.Value;
        loops.TryGetValue(name, out var ch);
        if (v <= 0.003f)
        {
            if (ch != IntPtr.Zero) { try { FMOD5_Channel_Stop(ch); } catch { } loops.Remove(name); }
            return;
        }
        if (!Ready()) return;
        try
        {
            if (ch != IntPtr.Zero && FMOD5_Channel_SetVolume(ch, Math.Clamp(v, 0f, 1.5f)) == 0) return;
            var s = Sound(name, true);
            if (s == IntPtr.Zero) return;
            if (FMOD5_System_PlaySound(system, s, IntPtr.Zero, 1, out ch) != 0) { loops.Remove(name); return; }
            FMOD5_Channel_SetVolume(ch, Math.Clamp(v, 0f, 1.5f));
            FMOD5_Channel_SetPaused(ch, 0);
            loops[name] = ch;
        }
        catch (Exception e)
        {
            off = true;
            Plugin.Logger.LogWarning("sounds off: " + e.Message);
        }
    }

    /// A sound at full position-free volume (UI, horn, whistle). gap: the shortest time between two of the same.
    internal static void Play(string name, float volume = 1f, float pitch = 1f, float gap = 0.04f)
    {
        float v = volume * Plugin.SoundVolume.Value;
        if (v <= 0.005f || !Ready()) return;
        float now = Time.unscaledTime;
        if (lastPlayed.TryGetValue(name, out var t) && now - t < gap) return;
        lastPlayed[name] = now;
        if (Plugin.DebugCommands.Value) Plugin.Logger.LogInfo($"[test] sound {name} {v:0.00}");
        try
        {
            var s = Sound(name);
            if (s == IntPtr.Zero) return;
            if (FMOD5_System_PlaySound(system, s, IntPtr.Zero, 1, out var ch) != 0) return;
            FMOD5_Channel_SetVolume(ch, Math.Clamp(v, 0f, 1.5f));
            if (Math.Abs(pitch - 1f) > 0.001f) FMOD5_Channel_SetPitch(ch, pitch);
            FMOD5_Channel_SetPaused(ch, 0);
        }
        catch (Exception e)
        {
            off = true;
            Plugin.Logger.LogWarning("sounds off: " + e.Message);
        }
    }

    /// A sound in the world: quieter the further it is from the camera that's drawing (the home screen's or the game's).
    internal static void At(string name, NV3 where, float volume = 1f, float pitch = 1f)
    {
        var cam = MenuScene.Cam != null ? MenuScene.Cam : Camera.main;
        float att = 1f;
        if (cam != null)
        {
            float d = (Fx.N(cam.transform.position) - where).Length();
            att = 1f / (1f + (d / 22f) * (d / 22f));
        }
        Play(name, volume * att, pitch);
    }

    /// A little variety for repeated hits.
    internal static float Vary(float amount = 0.08f) => 1f + ((float)rnd.NextDouble() * 2f - 1f) * amount;
}

/// The recipes: every sound is maths (sines, filtered noise, envelopes), rendered once at 32 kHz into mono WAVs.
internal static class Synth
{
    const int Rate = 32000;
    static readonly System.Random rnd = new(7);

    internal static void WriteAll(string folder)
    {
        Directory.CreateDirectory(folder);
        void W(string name, float[] s) => Wav(Path.Combine(folder, name + ".wav"), s);
        W("kick", Kick(false));
        W("kickhard", Kick(true));
        W("bounce", Bounce());
        W("post", Post());
        W("net", Net());
        W("whistle", Whistle(0.42f));
        W("whistlelong", Whistle(1.15f));
        W("beep", Beep(880f, 0.14f));
        W("go", Beep(1320f, 0.42f));
        W("horn", Horn());
        W("cheer", Cheer());
        W("whoosh", Whoosh(0.35f));
        W("wipe", Whoosh(0.6f));
        W("flame", Flame());
        W("click", Tick(1900f, 0.035f, 0.6f));
        W("hover", Tick(1400f, 0.03f, 0.35f));
        W("crowd", CrowdLoop());
        W("ooh", Ooh());
        W("roar", Roar());
        W("reset", Chime());
        W("ding", Beep(1760f, 0.5f));
    }

    static float N() => (float)rnd.NextDouble() * 2f - 1f;

    static float[] Make(float seconds, Func<float, float> f)
    {
        var s = new float[(int)(seconds * Rate)];
        for (int i = 0; i < s.Length; i++) s[i] = f(i / (float)Rate);
        Normalize(s, 0.9f);
        return s;
    }

    static void Normalize(float[] s, float peak)
    {
        float m = 1e-6f;
        foreach (var v in s) m = Math.Max(m, Math.Abs(v));
        for (int i = 0; i < s.Length; i++) s[i] *= peak / m;
        int fade = Math.Min(64, s.Length / 4); // no click at the end
        for (int i = 0; i < fade; i++) s[s.Length - 1 - i] *= i / (float)fade;
    }

    /// A one-pole low-pass of white noise, updated per sample.
    sealed class Noise
    {
        float lp, lp2;
        readonly float a, b;
        public Noise(float cutoff, float low = 0f)
        {
            a = 1f - MathF.Exp(-2f * MathF.PI * cutoff / Rate);
            b = low > 0f ? 1f - MathF.Exp(-2f * MathF.PI * low / Rate) : 0f;
        }
        public float Next()
        {
            float n = N();
            lp += (n - lp) * a;
            if (b <= 0f) return lp;
            lp2 += (lp - lp2) * b;
            return lp - lp2; // band-pass: low-pass minus a lower low-pass
        }
    }

    static float[] Kick(bool hard)
    {
        float phase = 0f;
        var slap = new Noise(3200f, 500f);
        var crack = new Noise(9000f, 2500f);
        var air = new Noise(1500f);
        return Make(hard ? 0.5f : 0.22f, t =>
        {
            float f = 48f + 95f * MathF.Exp(-t * 30f);
            phase += 2f * MathF.PI * f / Rate;
            float body = MathF.Sin(phase) * MathF.Exp(-t * 22f);
            float s = body + slap.Next() * 1.6f * MathF.Exp(-t * 55f) + N() * 0.35f * MathF.Exp(-t * 420f);
            if (hard) s += crack.Next() * 2.2f * MathF.Exp(-t * 90f) + air.Next() * 2.5f * t * MathF.Exp(-t * 7f);
            return s;
        });
    }

    static float[] Bounce()
    {
        float phase = 0f;
        var soft = new Noise(900f);
        return Make(0.16f, t =>
        {
            phase += 2f * MathF.PI * (40f + 60f * MathF.Exp(-t * 35f)) / Rate;
            return MathF.Sin(phase) * MathF.Exp(-t * 30f) + soft.Next() * 1.2f * MathF.Exp(-t * 50f);
        });
    }

    static float[] Post() => Make(0.8f, t =>
        0.5f * MathF.Sin(2f * MathF.PI * 1180f * t) * MathF.Exp(-t * 6f)
        + 0.35f * MathF.Sin(2f * MathF.PI * 1795f * t) * MathF.Exp(-t * 9f)
        + 0.25f * MathF.Sin(2f * MathF.PI * 2650f * t) * MathF.Exp(-t * 13f)
        + 0.4f * MathF.Sin(2f * MathF.PI * 140f * t) * MathF.Exp(-t * 25f)
        + N() * 0.3f * MathF.Exp(-t * 300f));

    static float[] Net()
    {
        var n = new Noise(4200f, 700f);
        return Make(0.5f, t => n.Next() * (1f - MathF.Exp(-t * 60f)) * MathF.Exp(-t * 7f) * (1f + 0.5f * MathF.Sin(2f * MathF.PI * 23f * t)));
    }

    static float[] Whistle(float seconds)
    {
        float phase = 0f;
        var breath = new Noise(6000f, 2000f);
        return Make(seconds, t =>
        {
            float f = 2850f + 40f * MathF.Sin(2f * MathF.PI * 28f * t);
            phase += 2f * MathF.PI * f / Rate;
            float env = MathF.Min(1f, t / 0.03f) * MathF.Min(1f, (seconds - t) / 0.08f);
            float trill = 0.75f + 0.25f * MathF.Sin(2f * MathF.PI * 34f * t);
            return (MathF.Sin(phase) * trill + breath.Next() * 0.6f) * env;
        });
    }

    static float[] Beep(float f, float seconds) => Make(seconds, t =>
        (MathF.Sin(2f * MathF.PI * f * t) + 0.3f * MathF.Sin(4f * MathF.PI * f * t)) * MathF.Min(1f, t / 0.005f) * MathF.Exp(-t * (3f / seconds)));

    static float[] Horn()
    {
        float p1 = 0f, p2 = 0f, lp = 0f;
        return Make(1.4f, t =>
        {
            float rise = 1f - 0.04f * MathF.Exp(-t * 20f);
            p1 = (p1 + 311f * rise / Rate) % 1f;
            p2 = (p2 + 370f * rise / Rate) % 1f;
            float saw = (p1 * 2f - 1f) + (p2 * 2f - 1f);
            lp += (saw - lp) * 0.35f;
            float env = MathF.Min(1f, t / 0.04f) * MathF.Min(1f, (1.4f - t) / 0.2f);
            return lp * env;
        });
    }

    static float[] Cheer()
    {
        var bands = new Noise[5];
        var mods = new float[5];
        for (int i = 0; i < 5; i++) { bands[i] = new Noise(500f + i * 450f, 200f + i * 300f); mods[i] = 2.5f + i * 1.3f; }
        return Make(3.2f, t =>
        {
            float s = 0f;
            for (int i = 0; i < 5; i++) s += bands[i].Next() * (0.6f + 0.4f * MathF.Sin(2f * MathF.PI * mods[i] * t + i * 1.7f));
            float env = MathF.Min(1f, t / 0.25f) * MathF.Exp(-MathF.Max(0f, t - 0.6f) * 0.9f);
            return s * env;
        });
    }

    /// The crowd's murmur, 8 s that loop seamlessly: bands of noise swelling slowly (thousands of voices), a talking
    /// flutter, a louder voice now and then. The end is crossfaded into the start.
    static float[] CrowdLoop()
    {
        const float len = 8f, fade = 0.6f;
        int n = (int)(len * Rate), f = (int)(fade * Rate);
        var s = new float[n + f];
        var bands = new Noise[6];
        var rates = new float[6];
        for (int b = 0; b < 6; b++) { bands[b] = new Noise(380f + b * 420f, 160f + b * 260f); rates[b] = 0.17f + 0.09f * b; }
        var voice = new Noise(1400f, 350f);
        float chat = 0f;
        for (int i = 0; i < s.Length; i++)
        {
            float t = i / (float)Rate, v = 0f;
            for (int b = 0; b < 6; b++) v += bands[b].Next() * (0.55f + 0.45f * MathF.Sin(2f * MathF.PI * rates[b] * t + b * 1.3f));
            v *= 0.8f + 0.2f * MathF.Sin(2f * MathF.PI * 4.3f * t) * MathF.Sin(2f * MathF.PI * 2.9f * t + 1f);
            if (rnd.NextDouble() < 0.00012) chat = 1f;
            chat *= 0.99985f;
            v += voice.Next() * chat * 0.8f * (0.5f + 0.5f * MathF.Sin(2f * MathF.PI * 5.5f * t));
            s[i] = v;
        }
        for (int i = 0; i < f; i++) { float k = i / (float)f; s[i] = s[i] * k + s[n + i] * (1f - k); }
        var o = new float[n];
        Array.Copy(s, o, n);
        float m = 1e-6f;
        foreach (var v in o) m = Math.Max(m, Math.Abs(v));
        for (int i = 0; i < n; i++) o[i] *= 0.9f / m; // no fade at the end: it loops
        return o;
    }

    /// A crowd's "oooh": two dozen voices on an "oo", rising and falling, with breath.
    static float[] Ooh()
    {
        const int voices = 24;
        var f0 = new float[voices];
        var ph = new float[voices];
        var g = new float[voices];
        for (int v = 0; v < voices; v++) { f0[v] = 150f + (float)rnd.NextDouble() * 170f; g[v] = 0.6f + 0.4f * (float)rnd.NextDouble(); }
        var breath = new Noise(900f, 250f);
        float lp = 0f;
        return Make(1.9f, t =>
        {
            float bend = 1f + 0.12f * MathF.Sin(MathF.Min(1f, t / 1.9f) * MathF.PI);
            float s = 0f;
            for (int v = 0; v < voices; v++)
            {
                ph[v] += 2f * MathF.PI * f0[v] * bend * (1f + 0.004f * MathF.Sin(t * 5f + v)) / Rate;
                s += g[v] * (MathF.Sin(ph[v]) + 0.25f * MathF.Sin(2f * ph[v]) + 0.08f * MathF.Sin(3f * ph[v]));
            }
            s = s / voices * 3f + breath.Next() * 0.8f;
            lp += (s - lp) * 0.25f;
            return lp * MathF.Min(1f, t / 0.3f) * MathF.Exp(-MathF.Max(0f, t - 0.7f) * 2.2f);
        });
    }

    /// The stadium's roar for a goal: thousands of voices as many bands of noise, each swelling on its own, a surge,
    /// applause (lots of tiny claps) and a few whistles, dying away. No tones (the old "aah" voices sounded fake).
    static float[] Roar()
    {
        const int nb = 10;
        var bands = new Noise[nb];
        var rate = new float[nb];
        var phase = new float[nb];
        for (int i = 0; i < nb; i++)
        {
            float f = 320f * MathF.Pow(1.33f, i);
            bands[i] = new Noise(f * 1.5f, f * 0.7f);
            rate[i] = 0.4f + (float)rnd.NextDouble() * 1.6f;
            phase[i] = (float)rnd.NextDouble() * 6.28f;
        }
        var clapTone = new Noise(5000f, 900f);
        float clap = 0f;
        var whistles = new (float at, float f)[4];
        for (int w = 0; w < whistles.Length; w++) whistles[w] = (0.4f + (float)rnd.NextDouble() * 2.4f, 2200f + (float)rnd.NextDouble() * 1300f);
        float wp = 0f;
        return Make(4.8f, t =>
        {
            float s = 0f;
            for (int i = 0; i < nb; i++)
            {
                float tilt = 1f / (1f + i * 0.18f); // more body than hiss
                s += bands[i].Next() * tilt * (0.65f + 0.35f * MathF.Sin(2f * MathF.PI * rate[i] * t + phase[i]));
            }
            float env = MathF.Min(1f, t / 0.12f) * (1f + 0.25f * MathF.Exp(-MathF.Pow((t - 0.7f) / 0.35f, 2f))) * MathF.Exp(-MathF.Max(0f, t - 2.6f) * 1.2f);
            // applause: tiny claps at random
            if (t > 0.3f && rnd.NextDouble() < 0.0022 * MathF.Exp(-MathF.Max(0f, t - 3f))) clap = 1f;
            clap *= 0.93f;
            float c = clapTone.Next() * clap * 1.6f;
            // a few whistles
            float wsum = 0f;
            foreach (var (at, f) in whistles)
            {
                float dt = t - at;
                if (dt < 0f || dt > 0.35f) continue;
                wp += 2f * MathF.PI * (f + 60f * MathF.Sin(2f * MathF.PI * 30f * t)) / Rate;
                wsum += MathF.Sin(wp) * MathF.Sin(dt / 0.35f * MathF.PI) * 0.12f;
            }
            return (s * 0.55f + c) * env + wsum * env;
        });
    }

    /// A flip reset: a quick bright rising chime (three notes).
    static float[] Chime() => Make(0.45f, t =>
    {
        float s = 0f;
        float[] notes = { 1046.5f, 1318.5f, 1568f };
        for (int i = 0; i < 3; i++)
        {
            float t0 = i * 0.06f;
            if (t < t0) continue;
            float tt = t - t0;
            s += (MathF.Sin(2f * MathF.PI * notes[i] * tt) + 0.3f * MathF.Sin(4f * MathF.PI * notes[i] * tt)) * MathF.Exp(-tt * 9f) * MathF.Min(1f, tt / 0.004f);
        }
        return s;
    });

    static float[] Whoosh(float seconds)
    {
        float lp = 0f;
        return Make(seconds, t =>
        {
            float k = t / seconds;
            float cutoff = 4000f * (1f - k) + 400f * k;
            float a = 1f - MathF.Exp(-2f * MathF.PI * cutoff / Rate);
            lp += (N() - lp) * a;
            return lp * MathF.Sin(MathF.PI * k);
        });
    }

    static float[] Flame()
    {
        var roar = new Noise(1100f);
        return Make(0.7f, t =>
        {
            float crackle = rnd.NextDouble() < 0.003 ? N() * 3f : 0f;
            return (roar.Next() * 2f + crackle) * MathF.Min(1f, t / 0.05f) * MathF.Exp(-t * 4f);
        });
    }

    static float[] Tick(float f, float seconds, float level)
    {
        var s = Make(seconds, t => MathF.Sin(2f * MathF.PI * f * t) * MathF.Exp(-t * 160f));
        for (int i = 0; i < s.Length; i++) s[i] *= level;
        return s;
    }

    static void Wav(string path, float[] s)
    {
        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write);
        using var w = new BinaryWriter(fs);
        int bytes = s.Length * 2;
        w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + bytes); w.Write(Encoding.ASCII.GetBytes("WAVE"));
        w.Write(Encoding.ASCII.GetBytes("fmt ")); w.Write(16); w.Write((short)1); w.Write((short)1);
        w.Write(Rate); w.Write(Rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write(Encoding.ASCII.GetBytes("data")); w.Write(bytes);
        foreach (var v in s) w.Write((short)(Math.Clamp(v, -1f, 1f) * 32000f));
    }
}
