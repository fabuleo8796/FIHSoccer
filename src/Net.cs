using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;

namespace FIHSoccer;

/// Steam peer-to-peer through the game's own steam_api64.dll (already started by the game), with the flat C API, as
/// in FIH Sync (kit traps 19, 27): ISteamNetworkingMessages, relayed by Steam, on our own channel, completely outside
/// the game's FishNet netcode. Ball updates go unreliable (newest wins), events (kicks, goals, the match) reliable.
internal static unsafe class Net
{
    const string Lib = "steam_api64";
    internal const int Channel = 4650; // FIH Sync uses 4649
    const int Unreliable = 0, NoNagle = 1, Reliable = 8, AutoRestartBrokenSession = 32;

    [DllImport(Lib)] static extern IntPtr SteamAPI_SteamNetworkingMessages_SteamAPI_v002();
    [DllImport(Lib)] static extern int SteamAPI_ISteamNetworkingMessages_SendMessageToUser(IntPtr self, Identity* to, void* data, uint size, int flags, int channel);
    [DllImport(Lib)] static extern int SteamAPI_ISteamNetworkingMessages_ReceiveMessagesOnChannel(IntPtr self, int channel, IntPtr* messages, int max);
    [DllImport(Lib)] static extern void SteamAPI_SteamNetworkingMessage_t_Release(IntPtr message);
    [DllImport(Lib)] static extern void SteamAPI_SteamNetworkingIdentity_SetSteamID64(Identity* self, ulong id);
    [DllImport(Lib)] static extern IntPtr SteamAPI_SteamMatchmaking_v009();
    [DllImport(Lib)] static extern int SteamAPI_ISteamMatchmaking_GetNumLobbyMembers(IntPtr self, ulong lobby);
    [DllImport(Lib)] static extern ulong SteamAPI_ISteamMatchmaking_GetLobbyMemberByIndex(IntPtr self, ulong lobby, int index);
    [DllImport(Lib)] static extern IntPtr SteamAPI_SteamUser_v023();
    [DllImport(Lib)] static extern ulong SteamAPI_ISteamUser_GetSteamID(IntPtr self);
    [DllImport(Lib)] static extern IntPtr SteamAPI_SteamFriends_v017();
    [DllImport(Lib)] static extern IntPtr SteamAPI_ISteamFriends_GetFriendPersonaName(IntPtr self, ulong id);

    [StructLayout(LayoutKind.Sequential, Size = 136)]
    struct Identity { public int Type, Size; public ulong Id; }

    static IntPtr messages, matchmaking, friends;
    internal static ulong Me;
    static bool off;

    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandleW(string name);

    internal static void Resolve() => NativeLibrary.SetDllImportResolver(typeof(Net).Assembly, Find);

    /// The game keeps its native DLLs where .NET doesn't look (kit trap 27): hand back the copies it already loaded.
    static IntPtr Find(string name, Assembly assembly, DllImportSearchPath? path) =>
        name == Lib ? GetModuleHandleW("steam_api64.dll") : name == "fmodstudio" ? GetModuleHandleW("fmodstudio.dll") : IntPtr.Zero;

    /// False until the game's own Steam is up (never call Steam before that: kit trap 27).
    internal static bool Ready()
    {
        if (Me != 0) return true;
        if (off) return false;
        try
        {
            if (!EHS.Steam.SteamManagerBase.Initialized || GetModuleHandleW("steam_api64.dll") == IntPtr.Zero) return false;
            messages = SteamAPI_SteamNetworkingMessages_SteamAPI_v002();
            matchmaking = SteamAPI_SteamMatchmaking_v009();
            friends = SteamAPI_SteamFriends_v017();
            var user = SteamAPI_SteamUser_v023();
            if (messages == IntPtr.Zero || matchmaking == IntPtr.Zero || friends == IntPtr.Zero || user == IntPtr.Zero) return false;
            Me = SteamAPI_ISteamUser_GetSteamID(user);
            if (Me != 0) Plugin.Logger.LogInfo($"Steam ready: {Name(Me)}");
        }
        catch (Exception e)
        {
            off = true;
            Plugin.Logger.LogWarning("Steam isn't reachable, soccer stays solo: " + e.Message);
        }
        return Me != 0;
    }

    internal static ulong CurrentLobby()
    {
        try
        {
            EHS.Steam.SteamManager s = null;
            if (EHS.Steam.SteamLobbyService.TryGetSteam(out s) && s != null && s.IsInLobby) return s.CurrentLobbySteamId.m_SteamID;
        }
        catch { /* not in a lobby */ }
        return 0;
    }

    internal static List<ulong> LobbyMembers(ulong lobby)
    {
        var list = new List<ulong>();
        if (lobby == 0 || matchmaking == IntPtr.Zero) return list;
        int n = SteamAPI_ISteamMatchmaking_GetNumLobbyMembers(matchmaking, lobby);
        for (int i = 0; i < n; i++)
        {
            ulong id = SteamAPI_ISteamMatchmaking_GetLobbyMemberByIndex(matchmaking, lobby, i);
            if (id != 0 && id != Me) list.Add(id);
        }
        return list;
    }

    internal static string Name(ulong id)
    {
        if (friends == IntPtr.Zero) return id.ToString();
        var p = SteamAPI_ISteamFriends_GetFriendPersonaName(friends, id);
        return p != IntPtr.Zero ? Marshal.PtrToStringUTF8(p) ?? id.ToString() : id.ToString();
    }

    internal static void Send(ulong to, byte[] data, int length, bool reliable)
    {
        if (Me == 0 || to == 0 || to == Me) return;
        var who = new Identity();
        SteamAPI_SteamNetworkingIdentity_SetSteamID64(&who, to);
        int flags = (reliable ? Reliable : Unreliable | NoNagle) | AutoRestartBrokenSession;
        fixed (byte* p = data)
            SteamAPI_ISteamNetworkingMessages_SendMessageToUser(messages, &who, p, (uint)length, flags, Channel);
    }

    internal static List<(ulong from, byte[] data)> Receive()
    {
        var got = new List<(ulong, byte[])>();
        if (Me == 0) return got;
        var buffer = stackalloc IntPtr[32];
        while (true)
        {
            int n = SteamAPI_ISteamNetworkingMessages_ReceiveMessagesOnChannel(messages, Channel, buffer, 32);
            for (int i = 0; i < n; i++)
            {
                byte* m = (byte*)buffer[i];
                var data = *(IntPtr*)m;
                int size = *(int*)(m + 8);
                int type = *(int*)(m + 16);
                ulong from = *(ulong*)(m + 24);
                if (type == 16 && size > 0 && size < 4096 && data != IntPtr.Zero)
                {
                    var bytes = new byte[size];
                    Marshal.Copy(data, bytes, 0, size);
                    got.Add((from, bytes));
                }
                SteamAPI_SteamNetworkingMessage_t_Release(buffer[i]);
            }
            if (n < 32) break;
        }
        return got;
    }
}
