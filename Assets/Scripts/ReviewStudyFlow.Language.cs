using System;
using System.Linq;
using CLSR.Simulation;
using UnityEngine;

// The language may change on any screen of a running game. Nearly everything on screen is put into words as it is drawn; here
// is what was put into words earlier and is still in sight. Nothing about the game, its clocks or its records changes.
public sealed partial class ReviewStudyFlow
{
    // ------------------------------------------------------------------ the line beside the action
    private Func<string> errorText;
    /// <summary>What the player has to know about the last action, in the language on screen. Null: nothing.</summary>
    private string error => errorText?.Invoke();
    private void Tell(Func<string> words) => errorText = words;

    // ------------------------------------------------------------------ the message of this round
    private Func<Wording, string> interventionTitle, interventionWords;
    private static Wording OnScreen => LanguageSettings.Words(Loc.Current);
    private string interventionLabel => interventionTitle?.Invoke(OnScreen);
    /// <summary>The one decided message, in the language on screen. Null before the first one.</summary>
    private string message => interventionWords?.Invoke(OnScreen);

    // ------------------------------------------------------------------ kept text
    private int languageSeen = -1;

    /// <summary>Before a screen is laid out: the cards of the guide and the tour in the new language, at the same step.</summary>
    private void FollowLanguage()
    {
        if (languageSeen == Loc.Revision) return;
        bool first = languageSeen < 0;
        languageSeen = Loc.Revision;
        if (first) return;
        if (guideSteps != null) guideSteps = BuildPracticeSteps();
        if (tourSteps == null) return;
        tourSteps = BuildTour();
        tourIndex = Mathf.Min(tourIndex, tourSteps.Count - 1);
    }

    /// <summary>The guide keeps its own order of keyboard stops. The picker is the last of them.</summary>
    private bool GuideAtLanguage => CurrentGuide != null && GuideGuards && guideKeyVisible && guideKey == guideButtons.Count + GuideKeyBase;
}
