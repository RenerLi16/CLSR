using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Chooses support for the next game. Only checkouts with a local preference remember the menu
/// across Editor restarts. Credentials and permission to make billable calls stay in the backend.
/// </summary>
public static class Stage5SupportMenu
{
    private const string Menu = "Tools/CLSR Modes/Stage 5 AI Support/";
    private const string OffItem = Menu + "Off (samples and v2 mock)";
    private const string SimulationItem = Menu + "Local simulation (no model)";
    private const string OpenAiItem = Menu + "OpenAI through the local service";
    private const string LocalPreference = "UserSettings/CLSR.Stage5.Provider";
    private const string PreferenceLoaded = "CLSR.Stage5.LocalPreferenceLoaded";

    [InitializeOnLoadMethod]
    private static void LoadLocalPreference()
    {
        // Preserve temporary overrides used by scripted checks across domain reloads.
        if (Application.isBatchMode || SessionState.GetBool(PreferenceLoaded, false)) return;
        SessionState.SetBool(PreferenceLoaded, true);
        if (!File.Exists(LocalPreference)) return;
        try
        {
            string value = File.ReadAllText(LocalPreference).Trim();
            SessionState.SetString(ReviewStudyFlow.Stage5SettingKey,
                value == ReviewStudyFlow.Stage5OpenAi || value == ReviewStudyFlow.Stage5Simulation ? value : "");
        }
        catch (System.Exception error) when (error is IOException || error is System.UnauthorizedAccessException)
        {
            SessionState.SetString(ReviewStudyFlow.Stage5SettingKey, "");
            Debug.LogWarning("Cannot read the local AI setting. Stage 5 is off.");
        }
    }

    private static string Chosen => SessionState.GetString(ReviewStudyFlow.Stage5SettingKey, "");

    private static void Choose(string provider)
    {
        SessionState.SetString(ReviewStudyFlow.Stage5SettingKey, provider);
        if (File.Exists(LocalPreference))
        {
            try { File.WriteAllText(LocalPreference, provider.Length == 0 ? "off" : provider); }
            catch (System.Exception error) when (error is IOException || error is System.UnauthorizedAccessException)
            {
                Debug.LogWarning("Could not save the local AI setting. This change applies only to this Editor session.");
            }
        }
        Debug.Log("Stage 5 AI support: " + (provider.Length == 0 ? "off" : provider) + ". Applies when the next game starts.");
    }

    private static bool Mark(string item, string provider)
    {
        UnityEditor.Menu.SetChecked(item, Chosen == provider);
        return true;
    }

    [MenuItem(OffItem)] private static void Off() => Choose("");
    [MenuItem(OffItem, true)] private static bool MarkOff() => Mark(OffItem, "");
    [MenuItem(SimulationItem)] private static void Simulation() => Choose(ReviewStudyFlow.Stage5Simulation);
    [MenuItem(SimulationItem, true)] private static bool MarkSimulation() => Mark(SimulationItem, ReviewStudyFlow.Stage5Simulation);
    [MenuItem(OpenAiItem)] private static void OpenAi() => Choose(ReviewStudyFlow.Stage5OpenAi);
    [MenuItem(OpenAiItem, true)] private static bool MarkOpenAi() => Mark(OpenAiItem, ReviewStudyFlow.Stage5OpenAi);
}
