using System;
using CLSR.Simulation;
using UnityEngine;

// The hosted support route of a web build. The build step (Assets/Editor/CLSRModes/ClsrWebBuild.cs) puts one
// public address into the build. Nothing a player controls can change it: no page address, storage, message or
// form is read here. Practice and the No AI condition never reach any of this.
public sealed partial class ReviewStudyFlow
{
    /// <summary>What the build step writes. Public values only.</summary>
    [Serializable]
    private sealed class HostedBuild
    {
        public string origin, build;
        public bool fixture;
    }

    public const string HostedResource = "CLSRWeb/support-origin";
    private static SupportRoute builtRoute;

    /// <summary>A real browser player. The Editor with WebGL as its target is not one.</summary>
    private static bool WebPlayer
    {
        get
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            return true;
#else
            return false;
#endif
        }
    }

    /// <summary>The route of this build. Without a usable address it is still the hosted one, and says why it cannot send.</summary>
    private static SupportRoute BuiltRoute
    {
        get
        {
            if (builtRoute != null) return builtRoute;
            HostedBuild built = null;
            var file = Resources.Load<TextAsset>(HostedResource);
            try { if (file != null) built = JsonUtility.FromJson<HostedBuild>(file.text); }
            catch (ArgumentException) { /* damaged: the same as missing */ }
#if CLSR_WEB_FIXTURE
            // Compiled only into nonproduction builds: a stand-in service on this computer.
            if (built != null && built.fixture) return builtRoute = SupportRoute.Fixture(built.origin);
#endif
            return builtRoute = SupportRoute.Hosted(built?.origin);
        }
    }

#if UNITY_EDITOR
    /// <summary>
    /// The Editor's hosted-path check (HostedSupportDriver) names its stand-in here, on this computer only.
    /// Players do not contain this field, so no build or page address can use it.
    /// </summary>
    internal static string HostedTestOrigin;
#endif

    /// <summary>
    /// Decides once, when a standard game starts, where support will run. A web player always gets the hosted
    /// route. Elsewhere it is the local service the researcher selected, or nothing.
    /// </summary>
    private static SupportRoute ChooseSupport()
    {
        if (WebPlayer) return BuiltRoute;
#if UNITY_EDITOR
        if (HostedTestOrigin != null) return SupportRoute.Fixture(HostedTestOrigin);
#endif
        return LocalBackendAvailable ? SupportRoute.Local(ConfiguredStage5Provider) : SupportRoute.Off;
    }

    // ------------------------------------------------------------------ what the setup screens say
    /// <summary>The same words for every web player, whatever the condition, before anything is assigned.</summary>
    private static string HostedNotice =>
        Loc.T("hosted.notice", "This demo doesn’t save a survey record. AI rounds send public game history, the survivor counts players enter, and anonymous proposals, including reason choices, to the game server and OpenAI. Please use made-up answers.");

    private static bool ShowsHostedNotice => ChooseSupport().Place == SupportPlace.Hosted;

    /// <summary>Researcher setup: which service this build uses, and what it receives.</summary>
    private static void DrawHostedStatus()
    {
        SupportRoute route = ChooseSupport();
        FrostUi.Status(route.Problem != null ? Loc.T("hosted.unset", "AI support: this build has no server address. AI rounds show “Support unavailable”.") :
            Loc.T("hosted.status", "AI support: OpenAI through the game server. AI rounds send public game history, the survivor counts players enter, and anonymous proposals, including reason choices."),
            route.Problem != null ? FrostUi.Tone.Warning : FrostUi.Tone.Action);
        DrawFixtureMark();
    }

    private static void DrawFixtureMark()
    {
        if (ChooseSupport().IsFixture) FrostUi.Status(Loc.T("hosted.fixture", "TEST BUILD. Support comes from a stand-in on this computer, not from OpenAI."), FrostUi.Tone.Warning);
    }
}
