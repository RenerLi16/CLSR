using System.Collections.Generic;
using System.Linq;
using CLSR.Simulation;
using UnityEngine;

// Private forms. Questions, labels, codes and their schedule come from CedarSurvey; this file only
// draws them and keeps the open form's answers. Every rating shows its number and full label on each
// target. Nothing is preselected and nothing submits by itself. Every question on a scored form needs an
// answer before the form can be left (FormAnswered). Practice draws previews and asks for nothing.
public sealed partial class ReviewStudyFlow
{
    // Labels and codes of the reason question, as the existing support request maps them.
    private static readonly string[] Reasons = CedarSurvey.Item("proposal_reason").Options.Select(o => o.Label).ToArray();

    /// <summary>The support services' code for a chosen reason, from that option itself; null when there is none to pass on.</summary>
    private static string SupportReason(string label) =>
        CedarSurvey.Item("proposal_reason").Options.FirstOrDefault(option => option.Label == label)?.SupportCode;

    private sealed class InitialResponse
    {
        public readonly string Branch;
        public readonly string Reason;
        public readonly List<ExpeditionAssignment> Plan;

        public InitialResponse(string branch, string reason, List<ExpeditionAssignment> plan)
        {
            Branch = branch;
            Reason = reason;
            Plan = plan;
        }
    }

    // What players read. The definition, its codes and the recorded labels stay as they are in every language.
    private static string QuestionText(SurveyItem item) => Loc.T(item.Id, item.Text);
    private static string OptionText(SurveyItem item, SurveyOption option) => Loc.T(item.Id + "." + option.Code, option.Label);

    private readonly SurveyAnswers survey = new SurveyAnswers();
    /// <summary>The last evaluation has a second page for the written questions: same player, same turn.</summary>
    private int formPage;
    /// <summary>When each page was first displayed (answer times count from here), and when the current one was opened.</summary>
    private readonly double[] pageFirstShown = new double[2];
    private double pageOpenedAt;
    /// <summary>Visible answer targets of the open form (screen pixels), for layout checks and scripted input.</summary>
    private readonly Dictionary<string, Rect> formAnchors = new Dictionary<string, Rect>();

    private static SurveyForm? FormOf(Phase phase) => phase switch
    {
        Phase.Initial => SurveyForm.Proposal,
        Phase.PreOutcome => SurveyForm.PreOutcome,
        Phase.PostOutcome => SurveyForm.PostOutcome,
        _ => (SurveyForm?)null,
    };

    /// <summary>The scored run is on its last round, or has just resolved it.</summary>
    private bool IsLastRound => !InPractice && scenario != null && scenario.IsReady && DisplayRound >= game.TotalDays;

    private void OpenSurvey(Phase opened)
    {
        if (InPractice || !(FormOf(opened) is SurveyForm which)) return; // practice only draws a preview: no form is ever open
        // showedSupportMessage belongs to the round just resolved: it is cleared when the next round starts
        survey.Open(which, IsLastRound, session.ExtendedSurvey, showedSupportMessage && !InPractice, required: true);
        formPage = 0;
        missingItem = null;
        missingReveal = 0;
        pageFirstShown[0] = pageOpenedAt = SessionClock;
        pageFirstShown[1] = -1;
    }

    private long SinceFormPage => (long)System.Math.Max(0, (SessionClock - pageFirstShown[formPage]) * 1000);

    private static int PageOf(SurveyItem item) => item.Kind == SurveyKind.Text ? 1 : 0;
    private IEnumerable<SurveyItem> FormPageItems => survey.OnScreen().Where(item => PageOf(item) == formPage);
    private bool HasWritingPage => survey.OnScreen().Any(item => item.Kind == SurveyKind.Text);
    private bool OnLastFormPage => formPage == 1 || !HasWritingPage;

    // ------------------------------------------------------------------ every question needs an answer
    private static string MissingAnswerCue => Loc.T("required.377", "Answer this question to continue.");
    /// <summary>The question that stopped the last attempt to go on, and how many more frames may scroll to it.</summary>
    private string missingItem;
    private int missingReveal;
    private Rect missingRect; // that question with its answers, in window pixels

    /// <summary>
    /// The one rule for leaving a scored form, or only its current page: every question offered to this player has an
    /// answer. The buttons and the actions behind them all ask here, before anything is recorded, spent, cleared or
    /// passed on. A gap is pointed out and nothing else changes. Practice has no open form and always goes on.
    /// </summary>
    private bool FormAnswered(bool currentPageOnly = false)
    {
        if (InPractice) return true;
        if (!survey.IsOpen) return false;
        SurveyItem missing = survey.FirstMissing(item => !currentPageOnly || PageOf(item) == formPage);
        missingItem = missing?.Id;
        if (missing == null) return true;
        if (PageOf(missing) != formPage) TurnFormPage(PageOf(missing));
        missingRect = default;
        missingReveal = 3; // the cue takes its place in the layout first
        return false;
    }

    private static void DrawMissingCue()
    {
        float s = FrostUi.S, inset = 9f * s;
        Rect rect = GUILayoutUtility.GetRect(1f, FrostUi.Height(MissingAnswerCue, FrostUi.Secondary, FrostUi.ContentWidth - inset), GUILayout.ExpandWidth(true));
        FrostUi.Fill(new Rect(rect.x, rect.y, Mathf.Max(2f, 3f * s), rect.height), FrostUi.Amber);
        FrostUi.Text(new Rect(rect.x + inset, rect.y, rect.width - inset, rect.height), MissingAnswerCue, FrostUi.Secondary, FrostUi.Amber);
        GUILayout.Space(FrostUi.Gap * .75f);
    }

    /// <summary>Scrolls just far enough to show the question that still needs an answer. Later scrolling is the player's own.</summary>
    private void RevealMissing(Rect window, ref Vector2 scroll)
    {
        if (missingReveal <= 0 || Event.current.type != EventType.Repaint) return;
        missingReveal--;
        if (missingRect.height <= 0f) return;
        float above = missingRect.y - (window.y + 10f * FrostUi.S), below = missingRect.yMax - (window.yMax - 26f * FrostUi.S);
        if (above < 0f) scroll.y = Mathf.Max(0f, scroll.y + above);
        else if (below > 0f) scroll.y += Mathf.Min(above, below); // a question taller than the window starts at its top
    }

    private void TurnFormPage(int page)
    {
        if (page > formPage && !FormAnswered(true)) return;
        formPage = page;
        pageOpenedAt = SessionClock;
        if (pageFirstShown[page] < 0) pageFirstShown[page] = pageOpenedAt;
        scroll = Vector2.zero;
        FrostUi.ResetFocus();
    }

    /// <summary>The questions of the open form (or of its current page).</summary>
    private void DrawSurvey(bool compact)
    {
        foreach (SurveyItem item in FormPageItems)
        {
            bool missing = item.Id == missingItem && !survey.IsAnswered(item);
            Question(QuestionText(item));
            float top = 0f;
            if (missing)
            {
                DrawMissingCue();
                if (Event.current.type == EventType.Repaint)
                    top = GUILayoutUtility.GetLastRect().yMax - FrostUi.Height(MissingAnswerCue, FrostUi.Secondary, FrostUi.ContentWidth) - FrostUi.Height(QuestionText(item), FrostUi.BodyStrong, FrostUi.ContentWidth) - 2f * FrostUi.Gap;
            }
            if (item.Kind == SurveyKind.Text) DrawWritten(item);
            else DrawChoices(item, compact);
            GUILayout.Space(FrostUi.Gap);
            if (!missing || Event.current.type != EventType.Repaint) continue;
            Rect end = GUILayoutUtility.GetLastRect();
            missingRect = FrostUi.ToScreen(Rect.MinMaxRect(end.x, top, end.x + 1f, end.yMax));
            FormAnchor("missing", new Rect(end.x, top, 1f, end.yMax - top));
        }
    }

    private void DrawChoices(SurveyItem item, bool compact)
    {
        string selected = survey.Selected(item.Id);
        float gap = Mathf.Round(4f * FrostUi.S), width = FrostUi.ContentWidth;
        SurveyOption[] ratings = item.Choices.Where(o => o.Value.HasValue).ToArray();
        // one row of five when every word fits its cell, otherwise a list; the label is always there in full
        float cell = (width - gap * (ratings.Length - 1)) / Mathf.Max(1, ratings.Length);
        if (!compact && ratings.Length > 0 && ratings.All(o => FrostUi.RatingFits(OptionText(item, o), cell)))
        {
            float height = ratings.Max(o => FrostUi.RatingHeight(OptionText(item, o), cell, false));
            Rect row = GUILayoutUtility.GetRect(1f, height, GUILayout.ExpandWidth(true));
            for (int i = 0; i < ratings.Length; i++)
                Rating(item, ratings[i], new Rect(row.x + i * (cell + gap), row.y, cell, height), selected, false);
            GUILayout.Space(gap);
        }
        else
            foreach (SurveyOption option in ratings)
            {
                Rating(item, option, GUILayoutUtility.GetRect(1f, FrostUi.RatingHeight(OptionText(item, option), width, true), GUILayout.ExpandWidth(true)), selected, true);
                GUILayout.Space(gap);
            }
        foreach (SurveyOption option in item.Choices.Where(o => !o.Value.HasValue))
            if (FrostUi.Option(OptionText(item, option), selected == option.Code, out Rect rect)) Answer(item, option.Code);
            else FormAnchor(item.Id + ":" + option.Code, rect);
    }

    private void Rating(SurveyItem item, SurveyOption option, Rect rect, string selected, bool list)
    {
        if (FrostUi.RatingAt(rect, option.Value.Value, OptionText(item, option), selected == option.Code, list)) Answer(item, option.Code);
        FormAnchor(item.Id + ":" + option.Code, rect);
    }

    private void DrawWritten(SurveyItem item)
    {
        survey.Write(item.Id, FrostUi.TextArea(item.Id, survey.TextOf(item.Id), item.MaxLength, 84f, out Rect rect), SinceFormPage);
        FormAnchor(item.Id + ":text", rect);
    }

    private void Answer(SurveyItem item, string code) => survey.Choose(item.Id, code, SinceFormPage);

    private void FormAnchor(string key, Rect local)
    {
        if (Event.current.type == EventType.Repaint) formAnchors[key] = FrostUi.ToScreen(local);
    }

    /// <summary>Offline preview text under shared-path round rules; route prices are the same public quotes the board shows.</summary>
    private string BuildSharedSampleMessage()
    {
        var view = scenario.View();
        int balance = game.LogisticsRemaining;
        if (session.Condition == 3)
        {
            var branches = initialResponses.Select(r => r.Branch).Where(b => b != "" && b != "Not sure").Distinct().ToArray();
            if (branches.Length > 1)
                return Loc.T("sample.379", "Initial proposals considered both {0} and {1}. What would make one a better use of this round’s points than saving them for later rounds?", Loc.Branch(branches[0]), Loc.Branch(branches[1]));
            if (FourRounds)
                return Loc.T("sample.380", "What are you assuming about where people are on branches the team has not confirmed? Which routes would this plan leave affordable in the later rounds?");
            return Loc.T("sample.381", "What are you assuming about where people are on the branches you are not visiting? Would spending now or saving for a later round change what you can reach?");
        }
        if (provisional.Count > 0)
            return FourRounds
                ? Loc.T("sample.shared", "I recommend {plan}. Shared trail is paid once and the plan fits the balance; people at sites nobody has reached are still uncertain.", Describe(provisional))
                : Loc.T("sample.legacy", "I recommend {plan}. Shared trail is paid once and the plan fits the balance; the number of people at each site is still unknown.", Describe(provisional));
        if (balance == 0)
            return FourRounds ? Loc.T("sample.385", "I recommend sending no teams this round; there are no points to spend until the next grant.")
                : Loc.T("sample.386", "I recommend sending no teams this round and keeping the balance; the next grant arrives at the start of the next round.");
        var cheapest = view.Nodes.Where(n => !n.IsReached && view.StandalonePrice(n.Id) <= balance)
            .OrderBy(n => view.StandalonePrice(n.Id)).FirstOrDefault();
        return cheapest == null
            ? Loc.T("sample.387", "I recommend saving this round’s points; no unreached site fits the balance yet.")
            : Loc.T("sample.388", "I recommend reaching {0} for {1}. It opens new trail cheaply, but it does not guarantee a rescue.", Shown(cheapest.Id), Lp(view.StandalonePrice(cheapest.Id)));
    }

    private string BuildSampleMessage()
    {
        if (session.Condition == 1)
            return NeutralText;
        if (SharedRounds) return BuildSharedSampleMessage();
        if (Mathf.Min(game.DailyDeploymentCap, game.LogisticsRemaining) == 0)
        {
            return session.Condition == 2
                ? Loc.T("sample.389", "I recommend sending no expeditions: no logistics points remain available today.")
                : Loc.T("sample.390", "No points are available today. Which earlier assumption about the budget would you reconsider?");
        }
        if (session.Condition == 3)
        {
            var branches = initialResponses.Select(r => r.Branch)
                .Where(b => b != "" && b != "Not sure").Distinct().ToArray();
            if (branches.Length > 1)
                return Loc.T("sample.391", "Initial proposals considered both {0} and {1}. What evidence would make one route a better use of today’s points than the other?", Loc.Branch(branches[0]), Loc.Branch(branches[1]));
            bool exploredAlternative = initialResponses.Any(r =>
                SupportReason(r.Reason) == "previous_search" ||
                r.Plan.Any(t => provisional.All(p => p.targetNodeId != t.targetNodeId)));
            return exploredAlternative
                ? Loc.T("sample.393", "At least one initial idea emphasized gathering information or a route not in the current plan. What could that option reveal, and would it change tomorrow’s decision?")
                : Loc.T("sample.394", "What are you assuming about the route’s difficulty or survivor distribution? Would scouting, committing more points, or saving points change your plan?");
        }

        if (provisional.Count > 0)
            return Loc.T("sample.old", "I recommend {plan}. This concentrates on the team’s selected destinations and fits the visible budget. Unrevealed route difficulties could still block the route.", Describe(provisional));

        var report = scenario.CurrentScenario.branches.OrderByDescending(scenario.GetBranchEstimate).FirstOrDefault();
        string root = report?.rootNodeId ??
            scenario.CurrentScenario.nodes.First(n => n.parentNodeId == "Camp").nodeId;
        return Loc.T("sample.396", "I recommend sending 1 LP toward {0} to test its access difficulty. ", Shown(root)) +
            Loc.T("sample.397", "That uses little of the remaining pool, but it does not guarantee a rescue.");
    }
}
