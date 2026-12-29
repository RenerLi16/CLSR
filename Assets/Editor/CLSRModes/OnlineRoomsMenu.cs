using System.IO;
using CLSR.Online;
using UnityEditor;
using UnityEngine;

/// <summary>
/// What Start Game does in the Editor: three players at this screen, or online rooms on a service that runs on this computer
/// (backend/rooms/docs/LOCAL.md). The choice stays on this computer, in the Git-ignored UserSettings folder. Builds never
/// read it.
/// </summary>
public static class OnlineRoomsMenu
{
    private const string Menu = "Tools/CLSR Modes/Online Rooms/";
    private const string OffItem = Menu + "Off: one shared device", LocalItem = Menu + "Local room service (127.0.0.1:8791)";
    private const string Preference = "UserSettings/CLSR.Rooms.Editor", Loaded = "CLSR.Rooms.PreferenceLoaded", Local = "http://127.0.0.1:8791";

    [InitializeOnLoadMethod]
    private static void Load()
    {
        if (Application.isBatchMode || SessionState.GetBool(Loaded, false)) return;
        SessionState.SetBool(Loaded, true);
        try { if (File.Exists(Preference)) SessionState.SetString(RoomSettings.EditorKey, File.ReadAllText(Preference).Trim()); }
        catch (System.Exception problem) when (problem is IOException || problem is System.UnauthorizedAccessException) { Debug.LogWarning("Cannot read the local room setting. Online rooms are off."); }
    }

    private static void Choose(string origin)
    {
        SessionState.SetString(RoomSettings.EditorKey, origin);
        try { File.WriteAllText(Preference, origin); }
        catch (System.Exception problem) when (problem is IOException || problem is System.UnauthorizedAccessException) { Debug.LogWarning("Could not save the local room setting. It applies to this Editor session only."); }
        Debug.Log("Online rooms: " + (origin.Length == 0 ? "off. Start Game opens the shared-device game." : "Start Game opens rooms on " + origin + "."));
    }

    private static bool Mark(string item, bool chosen)
    {
        UnityEditor.Menu.SetChecked(item, chosen);
        return !EditorApplication.isPlaying;
    }

    private static string Chosen => SessionState.GetString(RoomSettings.EditorKey, "");

    [MenuItem(OffItem)] private static void Off() => Choose("");
    [MenuItem(OffItem, true)] private static bool MarkOff() => Mark(OffItem, Chosen.Length == 0);
    [MenuItem(LocalItem)] private static void UseLocal() => Choose(Local);
    [MenuItem(LocalItem, true)] private static bool MarkLocal() => Mark(LocalItem, Chosen.Length > 0);
}
