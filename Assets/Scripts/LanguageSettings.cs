using CLSR.Simulation;
using UnityEngine;

/// <summary>
/// The one language of this device: chosen on the start screen, saved as a code only, read before the first layout in any
/// scene. No other screen offers it, so it stays fixed while a game runs.
/// </summary>
public static class LanguageSettings
{
    public const string PreferenceKey = "CLSR.Language";

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ReadSaved()
    {
        Loc.OnMissing = key => Debug.LogWarning("No " + Loc.Code + " text for \"" + key + "\"; English is shown.");
        // scripted checks look for the English words
        Apply(Languages.Find(Application.isBatchMode ? null : PlayerPrefs.GetString(PreferenceKey, "")));
    }

    /// <summary>A player's choice on the start screen.</summary>
    public static void Choose(Language language)
    {
        Apply(language);
        PlayerPrefs.SetString(PreferenceKey, Loc.Code);
        PlayerPrefs.Save();
    }

    private static void Apply(Language language)
    {
        TextAsset words = language.IsSource ? null : Resources.Load<TextAsset>(language.Catalog);
        if (!Loc.Use(language, words != null ? words.text : null)) Debug.LogError("The text for " + language.Code + " could not be read; English is used.");
    }
}
