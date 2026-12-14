using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using BepInEx;
using Il2CppInterop.Runtime;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace FIHSoccer;

/// Finds the game's main menu (EHS.MainMenu.MainMenuManager in Scene_MainMenu) and puts the FIH Soccer home screen
/// over it. The game's home column is hidden, not removed: our buttons press its buttons (found by name and label),
/// so saves, lobbies, settings and skins stay the game's own. While a game panel is open (save slots, lobbies,
/// settings) the 3D world stays behind it; for the others (skins: they need the game's stage) the game's look comes
/// back. If anything is missing, the classic menu stays and the log says why. The first visit writes a report of the
/// menu (BepInEx/FIHSoccer_menu.txt).
internal static class MenuHook
{
    static EHS.MainMenu.MainMenuManager manager;
    static EHS.UIPanelManager panels;
    static EHS.UIPanelController home;
    static CanvasGroup homeGroup;
    static Canvas root;
    static float nextLook;
    static bool wasIn, reported, homeHidden;
    internal static bool Classic; // this session (the Soccer home screen switch makes it permanent)
    internal static Button Play, Join, Customize, Settings, Exit;
    internal static readonly List<(string label, Button button)> Others = new();

    internal static bool InMenu => manager != null;
    static bool Soccer => Plugin.SoccerHome.Value && !Classic && home != null;

    internal static void Tick()
    {
        if (manager == null)
        {
            if (wasIn) { wasIn = false; Left(); }
            // look for the menu only while the cursor is free (menus): a scene-wide search would hitch the game
            if (Cursor.lockState != CursorLockMode.Locked && Time.unscaledTime >= nextLook)
            {
                nextLook = Time.unscaledTime + 1f;
                Find();
            }
            return;
        }
        if (!wasIn) { wasIn = true; Entered(); }
        Each();
    }

    static void Find()
    {
        try
        {
            var found = Object.FindObjectsOfType(Il2CppType.Of<EHS.MainMenu.MainMenuManager>());
            manager = found != null && found.Length > 0 ? found[0].TryCast<EHS.MainMenu.MainMenuManager>() : null;
        }
        catch (Exception e) { Plugin.Logger.LogWarning("main menu search: " + e.Message); manager = null; }
    }

    static void Entered()
    {
        Match.Quit(); // Save & Exit from a match: back in the menu, the match is over (it doesn't carry on)
        homeGroup = null;
        homeHidden = false;
        try
        {
            panels = manager.panelManager;
            home = panels != null ? panels.firstPanel : null;
            var g = manager.exitGameButton != null ? manager.exitGameButton.targetGraphic : null;
            root = g != null && g.canvas != null ? g.canvas.rootCanvas : null;
            MapButtons();
        }
        catch (Exception e) { Plugin.Logger.LogWarning("main menu: " + e.Message); home = null; }
        if (!reported) { reported = true; Report(); }
        if (home == null) Plugin.Logger.LogWarning("main menu: no home panel found, keeping the classic menu");
        LoadScreen.Cancel(); // back from a game (or a load that failed)
        if (Soccer) { MenuScene.Enter(); HomeUI.Show(); Intro.Maybe(); }
        Plugin.Logger.LogInfo($"main menu: {(Soccer ? "FIH Soccer home screen" : "classic menu")} (play {Found(Play)}, join {Found(Join)}, customize {Found(Customize)}, settings {Found(Settings)}, exit {Found(Exit)}, {Others.Count} more)");
    }

    static string Found(Button b) => b != null ? b.gameObject.name : "-";

    /// The mod is being switched off: the game's own home screen comes back, ours and its 3D world go.
    internal static void Shutdown()
    {
        RestoreHome();
        HomeUI.Hide();
        LoadScreen.Cancel();
        MenuScene.Destroy();
        manager = null; panels = null; home = null; root = null; homeGroup = null; wasIn = false;
        Play = Join = Customize = Settings = Exit = null;
        Others.Clear();
    }

    static void Left()
    {
        RestoreHome();
        HomeUI.Hide();
        if (LoadScreen.ArmedNow && !Classic) LoadScreen.Begin(); // the world keeps turning behind the loading screen
        else { LoadScreen.Cancel(); MenuScene.Destroy(); } // the classic menu's Play (or an old click): the normal game, no soccer
        panels = null; home = null; root = null; homeGroup = null;
        Play = Join = Customize = Settings = Exit = null;
        Others.Clear();
    }

    /// Every frame in the menu: who's on screen, ours or the game's.
    static void Each()
    {
        if (!Soccer)
        {
            RestoreHome();
            MenuScene.SetVisible(false);
            HomeUI.ClassicMode();
            return;
        }
        if (!MenuScene.Running) { MenuScene.Enter(); HomeUI.Show(); }
        EHS.UIPanelController active = null;
        try { active = panels != null ? panels.activePanel : null; } catch { }
        bool atHome = active == null || active.Pointer == home.Pointer;
        HideHome();
        bool overlay = root != null && root.renderMode == RenderMode.ScreenSpaceOverlay;
        bool background = atHome || (overlay && KeepsWorld(active));
        int order = atHome ? 31990 : (root != null ? root.sortingOrder - 1 : 31990);
        HomeUI.SetState(atHome, background, order);
        MenuScene.SetVisible(background);
    }

    /// The game panels that look fine over our world (theirs have their own backgrounds); skins need the game's stage.
    static bool KeepsWorld(EHS.UIPanelController panel)
    {
        if (panel == null) return true;
        try
        {
            if (manager.saveSlotManager != null && manager.saveSlotManager.panelController != null && panel.Pointer == manager.saveSlotManager.panelController.Pointer) return true;
            if (manager.joinGameManager != null && manager.joinGameManager.panelController != null && panel.Pointer == manager.joinGameManager.panelController.Pointer) return true;
            string n = panel.gameObject.name.ToLowerInvariant();
            if (n.Contains("custom") || n.Contains("skin") || n.Contains("wardrobe") || n.Contains("locker") || n.Contains("cosmetic")) return false;
            return n.Contains("setting") || n.Contains("option") || n.Contains("lobb") || n.Contains("save") || n.Contains("slot") || n.Contains("credit");
        }
        catch { return false; }
    }

    static void HideHome()
    {
        if (home == null) return;
        if (homeGroup == null)
        {
            homeGroup = home.gameObject.GetComponent<CanvasGroup>();
            if (homeGroup == null) homeGroup = home.gameObject.AddComponent<CanvasGroup>();
        }
        homeGroup.alpha = 0f;
        homeGroup.interactable = false;
        homeGroup.blocksRaycasts = false;
        homeHidden = true;
    }

    static void RestoreHome()
    {
        if (!homeHidden || homeGroup == null) return;
        try
        {
            homeGroup.alpha = 1f;
            homeGroup.interactable = true;
            homeGroup.blocksRaycasts = true;
        }
        catch { /* gone with its scene */ }
        homeHidden = false;
    }

    internal static void SetClassic(bool on)
    {
        Classic = on;
        if (!on && !Plugin.SoccerHome.Value) Plugin.SoccerHome.Value = true;
        if (on) { HomeUI.ClassicMode(); MenuScene.SetVisible(false); LoadScreen.Cancel(); Party.Leave(); }
        else if (InMenu) { MenuScene.Enter(); HomeUI.Show(); }
        Plugin.Logger.LogInfo(on ? "classic menu" : "FIH Soccer home screen");
    }

    // ---------------------------------------------------------------- pressing the game's buttons

    internal static void Press(Button b)
    {
        if (b == null) return;
        try { b.onClick.Invoke(); }
        catch (Exception e) { Plugin.Logger.LogWarning($"pressing {b.gameObject.name}: {e.Message}"); }
    }

    internal static void PressOther(int index)
    {
        if (index < Others.Count) Press(Others[index].button);
    }

    internal static void PressPlay()
    {
        if (Play != null) { Press(Play); return; }
        try { manager?.saveSlotManager?.panelController?.Open(); } // no Play button found: open the save slots ourselves
        catch (Exception e) { Plugin.Logger.LogWarning("save slots: " + e.Message); }
    }

    internal static void PressJoin()
    {
        if (Join != null) { Press(Join); return; }
        try { manager?.joinGameManager?.Open(); }
        catch (Exception e) { Plugin.Logger.LogWarning("lobbies: " + e.Message); }
    }

    /// Quick play, in the save list the StartGame button just opened. Solo: the soccer save, a world of its own made
    /// the first time in an empty slot and found again by its world id (the player's runs are never touched). With
    /// friends: the multiplayer save, which hosts a lobby.
    internal static bool SelectSoccerSlot(bool friends)
    {
        try
        {
            var sgm = manager != null ? manager.saveSlotManager : null;
            if (sgm == null) return false;
            if (friends) return SelectMultiplayer(sgm);
            int index = SoccerSave(sgm);
            if (index < 0) { Plugin.Logger.LogWarning("quick play: no save for soccer (no empty slot)"); return false; }
            bool ok = sgm.TrySelectSlot(index);
            Plugin.Logger.LogInfo($"quick play: soccer save (slot {index}) selected: {ok}");
            return ok;
        }
        catch (Exception e) { Plugin.Logger.LogWarning("quick play, save: " + e.Message); return false; }
    }

    /// HOST A MATCH: the multiplayer save, which hosts a Steam lobby. TrySelectSlot refuses that one (0.7.1 never
    /// hosted a thing), so it's picked the way a click does, and the lobby is made one friends can join, so they
    /// find it under JOIN FRIENDS.
    static bool SelectMultiplayer(EHS.StartGameManager sgm)
    {
        var slot = sgm.multiplayerSlot;
        if (slot == null) { Plugin.Logger.LogWarning("quick play: no multiplayer save"); return false; }
        slot.OnClick();
        bool ok = MultiplayerPicked(sgm, slot);
        if (!ok)
        {
            try { sgm.HandleSlotSelection(slot.Data); } catch (Exception e) { Plugin.Logger.LogWarning("multiplayer save: " + e.Message); }
            ok = MultiplayerPicked(sgm, slot);
        }
        Plugin.Logger.LogInfo($"quick play: multiplayer save selected: {ok}");
        FriendsCanJoin(sgm);
        return true;
    }

    static bool MultiplayerPicked(EHS.StartGameManager sgm, EHS.SaveSlotButton slot)
    {
        try
        {
            var a = sgm.activeSlotData;
            var d = slot.Data;
            return a != null && d != null && a.Pointer == d.Pointer;
        }
        catch { return false; }
    }

    /// The lobby type: a private (invite only) lobby can't be found by friends, so that one becomes friends only.
    static void FriendsCanJoin(EHS.StartGameManager sgm)
    {
        try
        {
            var dd = sgm.steamLobbyTypeDropdown;
            if (dd == null) return;
            var names = new List<string>();
            int friendsIndex = -1;
            var options = dd.options;
            for (int i = 0; options != null && i < options.Count; i++)
            {
                string t = options[i] != null && options[i].text != null ? options[i].text : "";
                names.Add(t);
                if (friendsIndex < 0 && t.ToLowerInvariant().Contains("friend")) friendsIndex = i;
            }
            string now = dd.value >= 0 && dd.value < names.Count ? names[dd.value].ToLowerInvariant() : "";
            Plugin.Logger.LogInfo($"lobby type: {string.Join(" / ", names)} (now {now})");
            if (friendsIndex >= 0 && (now.Contains("private") || now.Contains("invite") || now.Contains("offline") || now.Contains("solo")))
            {
                dd.value = friendsIndex;
                Plugin.Logger.LogInfo("lobby type: friends can join");
            }
        }
        catch (Exception e) { Plugin.Logger.LogWarning("lobby type: " + e.Message); }
    }

    static int SoccerSave(EHS.StartGameManager sgm)
    {
        string guid = Plugin.SoccerWorld.Value;
        int index = -1;
        if (guid.Length > 0)
        {
            if (sgm.TryGetLocalSlotIndexWithWorldGuid(guid, out index)) return index;
            Plugin.Logger.LogInfo("the soccer save is gone: making a new one");
            Plugin.SoccerWorld.Value = "";
        }
        int pending = Plugin.SoccerSlot.Value;
        if (pending >= 0)
        {
            // started last time in an empty slot: its world exists now, remember it by its id
            var data = sgm.localSlotData;
            for (int i = 0; data != null && i < data.Count; i++)
            {
                var d = data[i];
                if (d == null || d.SlotIndex != pending || d.IsEmptySlot || string.IsNullOrEmpty(d.WorldGuid)) continue;
                Plugin.SoccerWorld.Value = d.WorldGuid;
                Plugin.SoccerSlot.Value = -1;
                Plugin.Logger.LogInfo($"soccer save: slot {pending}, world {d.WorldGuid}");
                return pending;
            }
            Plugin.SoccerSlot.Value = -1;
        }
        if (!sgm.TryGetFirstEmptyLocalSlotIndex(out index)) return -1;
        Plugin.SoccerSlot.Value = index;
        Plugin.Logger.LogInfo($"soccer save: new world in the empty slot {index}");
        return index;
    }

    internal static void StartSelected()
    {
        try
        {
            var sgm = manager != null ? manager.saveSlotManager : null;
            if (sgm == null) return;
            sgm.OnGameStartClicked();
            Plugin.Logger.LogInfo("quick play: start pressed");
        }
        catch (Exception e) { Plugin.Logger.LogWarning("quick play, start: " + e.Message); }
    }

    /// The home column's buttons, by their object name (MainMenuUI_MainButton_*) or their label.
    static void MapButtons()
    {
        Play = Join = Customize = Settings = null;
        Exit = manager.exitGameButton;
        Others.Clear();
        if (home == null) return;
        foreach (var b in home.GetComponentsInChildren<Button>(true))
        {
            if (b == null) continue;
            if (Exit != null && b.Pointer == Exit.Pointer) continue;
            string name = b.gameObject.name ?? "";
            string n = name.ToLowerInvariant();
            string label = "";
            try { var t = b.GetComponentInChildren<TMP_Text>(true); if (t != null && t.text != null) label = t.text.Trim(); } catch { }
            string l = label.ToLowerInvariant();
            bool Has(params string[] keys)
            {
                foreach (var k in keys) if (n.Contains(k) || l.Contains(k)) return true;
                return false;
            }
            if (Play == null && Has("play", "start", "newgame", "new game", "continue", "singleplayer")) Play = b;
            else if (Join == null && Has("join", "lobb", "browse", "server")) Join = b;
            else if (Customize == null && Has("custom", "skin", "wardrobe", "locker", "cosmetic", "outfit")) Customize = b;
            else if (Settings == null && Has("setting", "option")) Settings = b;
            else if (Has("exit", "quit")) { if (Exit == null) Exit = b; }
            else
            {
                if (!b.gameObject.activeInHierarchy) continue; // hidden ones (QQ, Connect) aren't for us either
                string shown = label.Length > 0 ? label : name.Replace("MainMenuUI_MainButton_", "");
                Others.Add((shown.ToUpperInvariant(), b));
            }
        }
    }

    // ---------------------------------------------------------------- the report

    static string Path(Transform t)
    {
        var sb = new StringBuilder(t.name);
        for (var p = t.parent; p != null; p = p.parent) sb.Insert(0, p.name + "/");
        return sb.ToString();
    }

    static void Report()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"FIH Soccer {Plugin.Version}: main menu report, {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        void Section(string title, Action body)
        {
            sb.AppendLine().AppendLine("## " + title);
            try { body(); } catch (Exception e) { sb.AppendLine("  (failed: " + e.Message + ")"); }
        }
        Section("Mapping", () =>
        {
            sb.AppendLine($"  home panel: {(home != null ? Path(home.transform) : "none")}");
            sb.AppendLine($"  play {Found(Play)}, join {Found(Join)}, customize {Found(Customize)}, settings {Found(Settings)}, exit {Found(Exit)}");
            foreach (var (label, b) in Others) sb.AppendLine($"  other: {label} ({b.gameObject.name})");
        });
        Section("Root canvas", () =>
        {
            if (root == null) { sb.AppendLine("  none"); return; }
            sb.AppendLine($"  {Path(root.transform)}: {root.renderMode}, sorting {root.sortingOrder}, camera {(root.worldCamera != null ? root.worldCamera.name : "-")}");
        });
        Section("Canvases", () =>
        {
            foreach (var o in Object.FindObjectsOfType(Il2CppType.Of<Canvas>()))
            {
                var c = o.TryCast<Canvas>();
                if (c != null && c.isRootCanvas) sb.AppendLine($"  {Path(c.transform)}: {c.renderMode}, sorting {c.sortingOrder}, active {c.gameObject.activeInHierarchy}");
            }
        });
        Section("Panels", () =>
        {
            sb.AppendLine($"  active: {(panels != null && panels.activePanel != null ? panels.activePanel.gameObject.name : "-")}");
            foreach (var o in Object.FindObjectsOfType(Il2CppType.Of<EHS.UIPanelController>()))
            {
                var p = o.TryCast<EHS.UIPanelController>();
                if (p != null) sb.AppendLine($"  {Path(p.transform)} (active {p.gameObject.activeInHierarchy})");
            }
        });
        Section("Buttons under the root canvas", () =>
        {
            if (root == null) return;
            foreach (var b in root.GetComponentsInChildren<Button>(true))
            {
                string label = "";
                try { var t = b.GetComponentInChildren<TMP_Text>(true); if (t != null) label = t.text; } catch { }
                sb.AppendLine($"  {Path(b.transform)} \"{label}\" (active {b.gameObject.activeInHierarchy})");
            }
        });
        Section("Camera, time, light", () =>
        {
            var c = Camera.main;
            sb.AppendLine(c != null ? $"  Camera.main {c.name}: depth {c.depth}, clear {c.clearFlags}, mask {c.cullingMask}, fov {c.fieldOfView:0}" : "  Camera.main: none");
            sb.AppendLine($"  timeScale {Time.timeScale}, sun {(RenderSettings.sun != null ? RenderSettings.sun.name : "-")}, skybox {(RenderSettings.skybox != null ? RenderSettings.skybox.name : "-")}");
        });
        try
        {
            var path = System.IO.Path.Combine(Paths.BepInExRootPath, "FIHSoccer_menu.txt");
            File.WriteAllText(path, sb.ToString());
            Plugin.Logger.LogInfo("wrote " + path);
        }
        catch (Exception e) { Plugin.Logger.LogWarning("menu report: " + e.Message); }
    }
}
