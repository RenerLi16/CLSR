using System.Linq;
using CLSR.Simulation;
using UnityEngine;

// Corner help: a compact, read-only review of the rules, one topic at a time, opened over the current
// screen. It uses practice-style examples only and never touches the draft, the clock, the telescope,
// the study condition or the event of the step underneath.
public sealed partial class ReviewStudyFlow
{
    private bool helpOpen;
    private int helpTopic;
    private Rect helpRect;

    private static string[] HelpTopics => new[]
    {
        Loc.T("help.105", "LP"), Loc.T("help.106", "Telescope"), Loc.T("help.107", "Confirming"),
        Loc.T("help.108", "Locking"), Loc.T("help.109", "Carry over"), Loc.T("help.110", "Private turns"),
    };

    private string HelpText(int topic) => topic switch
    {
        0 => Loc.T("help.111", "Each site’s label shows the **LP** it needs. Expeditions start at Camp and use LP for every new site along the route. If two routes share a site, its LP **count only once**. Sites reached in earlier rounds need no more LP. Everyone at a newly reached site is rescued."),
        1 => Loc.T("help.112", "Each round, you observe **one site with a blue circle** around it. The look ends automatically after **{0} seconds**. Blue circles mark sites within {1} trail steps of Camp or any site your team has reached. Drag the wheel or scroll to focus. Only you can see the view.\n\n", LookSeconds, Spelled(RangeExample.MaxSteps)) +
             ReportsText + "\n\n" + Loc.T("help.113", "Observing a site **doesn’t bring anyone back to Camp** or clear the trail."),
        2 => Loc.T("help.114", "The number of people on a branch is unknown at first. Once your team has observed **more than half** its sites, the sign shows the original total and how many people remain.\n\n") +
             Loc.T("help.115", "**Different sites** count, even empty ones, and progress carries into later rounds. Observing a site again or sending an expedition there doesn’t add another site."),
        3 => Loc.T("help.116", "Select a site to add it to your plan. Select it again to remove it. **Lock plan** saves your first choice for review. **Lock final plan** sends the expeditions and uses the LP.\n\n") + (OnlineScored ? OnlineRoleText + "\n\n" : "") + TimingText,
        4 => CarryText(scenario.Spec.CarryLimit) + (InPractice ? "" : "\n\n" + GrantText),
        _ when InPractice => Loc.T("help.117", "In the tutorial, you’ll make one proposal. In the game, all three players **make their own proposals** before discussing a team plan.\n\n") + ReportsText,
        _ when OnlineScored => OnlinePrivateHelp,
        _ => Loc.T("help.118", "When your player number appears, make your choices privately. **Answer every survey question** to continue. When you finish, pass the device to the next player shown on the screen.\n\n") + ReportsText + "\n\n" +
             RecordingNotice + "\n\n" +
             Loc.T("help.119", "The first written question is about the last round. The remaining questions are about the whole game. ") + Loc.T("form.475", CedarSurvey.PrivacyReminder)
    };

    /// <summary>The map's own signs that the topic on confirming talks about.</summary>
    private static Fact[] ConfirmingSigns => new[] { new Fact(FactSign.Look, "", Loc.T("help.120", "A site your team has observed")), new Fact(FactSign.Yes, "", Loc.T("help.121", "A confirmed branch total")) };
    private static Fact[] HelpSigns(int topic) => topic == 2 ? ConfirmingSigns : System.Array.Empty<Fact>();

    /// <summary>What happens to an entered count, in the same words on every device. No advice about what to do with it.</summary>
    private static string ReportsText => Loc.T("help.answer", "After your look, answer **how many people you saw**.") + Loc.T("list.sentence", " ") + ReportMeaning + "\n\n" +
        Loc.T("help.reports", "**When all three observations end, everyone sees the reports** under the observed sites, without names. A **?** means that someone was unsure. Reports can be wrong. Point at a site to see its reports by round.");

    /// <summary>What the countdown is for, in the same words wherever it is explained.</summary>
    private string TimingText => Loc.T("practice.ready.time",
        "Use the countdown to pace your discussion. If you need more time, **you can keep talking after the timer reaches zero**. Select **{action}** when your team is ready.",
        phase == Phase.Discuss ? Loc.T("round.218", "Lock plan") : Loc.T("round.216", "Continue"));

    private static string CarryText(int limit) =>
        Loc.T("help.125", "You can carry **up to {0} unused LP** into the next round. Any extra LP expire. At the start of that round, your team also receives **new LP**.", limit);

    private string GrantText
    {
        get
        {
            var grants = scenario.Spec.RoundGrants;
            return Loc.T("help.126", "Round 1 starts with **{0}**. The next {1} rounds add **{2}**, respectively.", Lp(grants[0]), Spelled(grants.Count - 1), Listed(grants.Skip(1).Select(grant => "+" + Lp(grant))));
        }
    }

    private int ActiveHelpTopic => phase switch
    {
        Phase.Observe or Phase.TelescopeSelect or Phase.TelescopeReport => 1,
        Phase.Initial or Phase.Discuss when roundRelease != null && roundRelease.NewlyVerified.Count > 0 && draft.Count == 0 => 2,
        Phase.WaitForSupport or Phase.Intervention or Phase.FinalPlan => 3,
        Phase.Result => 4,
        _ => 0
    };

    private void ToggleHelp()
    {
        SetHelp(!helpOpen, Pressed);
        FrostUi.ResetFocus();
    }

    private void SetHelp(bool open, string source)
    {
        if (open == helpOpen) return;
        helpOpen = open;
        if (!open) { EndHelp(source); return; }
        helpTopic = ActiveHelpTopic;
        helpSince = SessionClock;
        RecordToggle("help", true, source);
    }

    /// <summary>Nothing under the open panel reacts; a press outside only closes it. Call before the screen draws.</summary>
    private void ShieldHelp()
    {
        if (!helpOpen) return;
        Event input = Event.current;
        bool outside = (input.isMouse || input.type == EventType.ScrollWheel) && !helpRect.Contains(input.mousePosition);
        if (outside)
        {
            if (input.type == EventType.MouseDown) SetHelp(false, "map");
            input.Use();
        }
        FrostUi.Modal = helpOpen;
    }

    private void DrawHelp()
    {
        FrostUi.Modal = false;
        if (!helpOpen) return;
        Event input = Event.current;
        if (input.type == EventType.KeyDown && input.keyCode == KeyCode.Escape)
        {
            SetHelp(false, "keyboard");
            input.Use();
            return;
        }
        float s = FrostUi.S, pad = Mathf.Round(16f * s), tab = Mathf.Max(32f, Mathf.Round(32f * s));
        float right = HudHelpRect.x - Mathf.Round(12f * s), gap = 4f * s, total = 0f;
        foreach (string topic in HelpTopics) total += FrostUi.Measure(topic, FrostUi.HudStrong).x;
        float w = Mathf.Min(Mathf.Max(430f * s, total + (HelpTopics.Length - 1) * gap + HelpTopics.Length * 12f * s + 2f * pad), right - HudPad);
        string text = HelpText(helpTopic);
        float body = 0f;
        float sign = Mathf.Round(FrostUi.HudText.fontSize * 1.25f), signRow = sign + 6f * s;
        for (int i = 0; i < HelpTopics.Length; i++) body = Mathf.Max(body, FrostUi.GuideHeight(HelpText(i), FrostUi.HudText, w - 2f * pad) + HelpSigns(i).Length * signRow);
        float tour = CanTour || CanStop ? tab + 12f * s : 0f;
        float h = pad + tab + 10f * s + tab + 12f * s + body + tour + pad;
        float bottom = Mathf.Min(HudHelpRect.yMax, HudActionRect.y - 8f * s);
        helpRect = new Rect(right - w, Mathf.Max(HudTop, bottom - h), w, h);
        Color surface = FrostUi.QuietSurface;
        surface.a = .98f;
        FrostUi.Fill(helpRect, surface);
        float x = helpRect.x + pad, y = helpRect.y + pad, inner = w - 2f * pad;
        FrostUi.Text(new Rect(x, y, inner, tab), Loc.T("help.127", "Help"), new GUIStyle(FrostUi.HudBranch) { alignment = TextAnchor.MiddleLeft });
        if (FrostUi.IconButton(new Rect(helpRect.xMax - pad - tab, y, tab, tab), FrostUi.Glyph.Close, true)) { string by = Pressed; pendingBoardAction = () => SetHelp(false, by); }
        y += tab + 10f * s;
        float extra = (inner - gap * (HelpTopics.Length - 1) - total) / HelpTopics.Length;
        for (int i = 0; i < HelpTopics.Length; i++)
        {
            float tw = FrostUi.Measure(HelpTopics[i], FrostUi.HudStrong).x + extra;
            int index = i;
            Rect rect = new(x, y, tw, tab);
            if (TopicTab(rect, HelpTopics[i], helpTopic == i)) pendingBoardAction = () => helpTopic = index;
            x += tw + gap;
        }
        x = helpRect.x + pad;
        y += tab + 12f * s;
        FrostUi.GuideText(new Rect(x, y, inner, body + 4f), text, FrostUi.HudText);
        y += FrostUi.GuideHeight(text, FrostUi.HudText, inner) + 6f * s;
        foreach (Fact fact in HelpSigns(helpTopic))
        {
            DrawFactSign(new Rect(x, y, sign, sign), fact.Sign);
            FrostUi.Text(new Rect(x + sign + 9f * s, y, inner - sign - 9f * s, sign), fact.Text, new GUIStyle(FrostUi.HudText) { alignment = TextAnchor.MiddleLeft, wordWrap = false });
            y += signRow;
        }
        if (CanTour)
        {
            // public screens only; private steps keep the text topics
            var show = new Rect(helpRect.x + pad, helpRect.yMax - pad - tab, Mathf.Max(180f, 190f * s), tab);
            if (FrostUi.FlatButton(show, Loc.T("help.128", "Show me on this screen"), true, out _)) pendingBoardAction = OpenTour;
            Anchor("helptour", show);
        }
        if (CanStop)
        {
            float width = Mathf.Max(110f, 116f * s);
            var stop = new Rect(helpRect.xMax - pad - width, helpRect.yMax - pad - tab, width, tab);
            if (FrostUi.FlatButton(stop, Loc.T("help.129", "Stop session"), true, out _)) pendingBoardAction = OpenStop;
            Anchor("helpstop", stop);
        }
        Anchor("helppanel", helpRect);
    }

    private static bool TopicTab(Rect rect, string label, bool selected)
    {
        bool clicked = FrostUi.KeyTarget(rect, true, out bool focused);
        clicked |= GUI.Button(rect, GUIContent.none, GUIStyle.none);
        if (Event.current.type == EventType.Repaint)
        {
            bool hover = rect.Contains(Event.current.mousePosition);
            FrostUi.Fill(rect, selected ? FrostUi.SurfaceSelected : hover ? FrostUi.SurfaceHover : FrostUi.SurfaceRaised);
            FrostUi.Text(rect, label, new GUIStyle(FrostUi.HudStrong) { alignment = TextAnchor.MiddleCenter, wordWrap = false }, selected ? FrostUi.Amber : FrostUi.Enamel);
            if (focused) FrostUi.FocusRing(rect);
        }
        return clicked;
    }
}
