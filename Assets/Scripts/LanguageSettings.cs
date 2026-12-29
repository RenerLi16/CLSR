using System.Collections.Generic;
using CLSR.Simulation;
using UnityEngine;

/// <summary>
/// The one language of this device: chosen with 文/A on any screen, saved as a code only, read before the first layout in
/// any scene. It changes what is drawn from the next pass on (<see cref="Loc.Revision"/>) and nothing else: no game state,
/// no request that is already on its way, and no one else's screen.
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

    private static readonly Dictionary<string, Wording> words = new();

    /// <summary>One language as a value, whatever the screen shows. For checking an answer to a request that named it, and for a message kept in every language.</summary>
    public static Wording Words(Language language)
    {
        if (words.TryGetValue(language.Code, out Wording known)) return known;
        TextAsset catalog = language.IsSource ? null : Resources.Load<TextAsset>(language.Catalog);
        return words[language.Code] = new Wording(language, catalog != null ? catalog.text : null);
    }

    /// <summary>
    /// A text about this moment, put into words now in every language, and read later in the one on screen. For what stays in
    /// sight after the state it speaks about has moved on.
    /// </summary>
    public static System.Func<string> InEveryLanguage(System.Func<string> build)
    {
        System.Func<Wording, string> texts = Texts(build);
        return () => texts(Words(Loc.Current));
    }

    internal static System.Func<Wording, string> Texts(System.Func<string> build)
    {
        var said = new Dictionary<string, string>();
        foreach (Language language in Languages.All)
            if (language.Available) said[language.Code] = Loc.Speaking(Words(language), build);
        return words => said.TryGetValue(words.Language.Code, out string text) ? text : null;
    }

    /// <summary>A player's choice.</summary>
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
