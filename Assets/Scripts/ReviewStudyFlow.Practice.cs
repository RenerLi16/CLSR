using System.Collections.Generic;
using System.Linq;
using CLSR.Presentation;
using CLSR.Simulation;
using UnityEngine;
using UnityEngine.SceneManagement;

// The guided practice round: one unscored round on the training valley, played with the real
// controls and telescope by one learner: their own look and count, two example teammates' observations and
// the common release, their own proposal, then the team decision and its result. There is no hand-off and no survey to answer. It runs on its own specification (PracticeRun) in its own
// scene, asks no support service for anything and leaves only "practice started/completed" in the
// log. Loading Cedar Valley afterwards builds a new screen, so no draft, answer or sighting is left.
// The lesson before the first private turn is drawn over the same map (ReviewStudyFlow.Lesson) and changes nothing on it.
public sealed partial class ReviewStudyFlow
{
    private static string PracticeMessage => Loc.T("practice.000", "In the game, a message may appear here before your team makes its final decision.");
    private static string SurveyPreviewNote => Loc.T("practice.001", "During the game, you’ll complete this survey when you propose a plan. **Answer every question** before continuing.");

    private static string ReportSharingTitle => Loc.T("practice.countTitle", "What did you see?");

    private bool PracticePlanReady => draft.Count == PracticeRun.Destinations.Count && PracticeRun.Destinations.All(InDraft);

    /// <summary>What the exercise still needs before the step can finish; the scored game has no such rules.</summary>
    private string PracticeBlock => phase switch
    {
        Phase.Reconsider or Phase.FinalPlan => PracticePlanReady ? null : Loc.T("practice.002", "Select only {0} to finish the tutorial.", Listed(PracticeRun.Destinations.Select(Shown))),
        _ => null
    };

    private const int PracticeSections = 8;
    private static string PracticeProgress(GuideStep step) => $"{step.Moment}/{PracticeSections}";

    /// <summary>"A, C and D"</summary>
    private static string Listed(IEnumerable<string> ids) => Loc.List(ids);

    /// <summary>Small numbers as words, for sentences, in the languages that write them so.</summary>
    private static string Spelled(int number) => Loc.Number(number);

    /// <summary>"both people", when everyone on a branch is meant.</summary>
    private static string Everyone(int people) => people == 1 ? Loc.T("practice.005", "the only person") : people == 2 ? Loc.T("practice.006", "both people") :
        Loc.T("practice.007", "all {0} people", Spelled(people));

    /// <summary>A count in front of its words, or inside one phrase where the language puts it there. The number is drawn once.</summary>
    private static Fact Counted(FactSign sign, string count, string words, string phrase) =>
        Loc.Current.Digits ? new Fact(sign, "", phrase) : new Fact(sign, count, words);

    private static int LookSeconds => Mathf.RoundToInt(TelescopeOptics.ViewSeconds);

    private PublicView practiceMap;

    private List<GuideStep> BuildPracticeSteps()
    {
        string[] Keys(params string[] keys) => keys;
        string[] Board() => Keys("board");
        // the trail, its prices and the budget stay in view together while the shared plan is edited
        string[] Planning() => hudAnchors.ContainsKey("plan") ? Keys("route:C,D", "lp", "plan") : Keys("route:C,D", "lp");

        // Every number below is read from the practice map as it was at the start, and its rules; every site by the label on its
        // badge. The cards are built once more when the language changes, and must then say the same.
        PublicView map = practiceMap ??= HudView;
        ScenarioSpec spec = scenario.Spec;
        int Cost(string id) => map.Get(id).SiteCost ?? 0;
        int routeC = map.Quote(new[] { "C" }).Total, routeBoth = map.Quote(PracticeRun.Destinations).Total, allowance = map.Pool, spare = allowance - routeC;
        int extraD = map.MarginalPrice(new[] { "C" }, "D");
        int needA = spec.VerificationThreshold("A"), needB = spec.VerificationThreshold("B");
        List<string> sitesA = BranchMembers(map, "A"), sitesB = BranchMembers(map, "B");
        string look = PracticeRun.Looks[0], second = PracticeRun.Looks[1], third = PracticeRun.Looks[2];
        string a = Shown("A"), c = Shown("C"), d = Shown("D"), far = Shown(RangeExample.Answer), from = Shown(RangeExample.Reached), via = Shown(RangeExample.Trail[1]);
        string steps = Spelled(RangeExample.MaxSteps), farSteps = Spelled(RangeExample.Steps(map, RangeExample.Answer)), nearSteps = Spelled(RangeExample.Steps(map, RangeExample.Answer, RangeExample.Reached));
        string Observed(string root) => ObservedText(HudView.Get(root));
        IReadOnlyList<int> grants = PracticeRun.ScoredGrants;
        int start = grants[0], spent = 1, kept = Mathf.Min(start - spent, PracticeRun.CarryLimit), added = grants[1];
        string goal = Listed(PracticeRun.Destinations.Select(Shown));

        return new List<GuideStep>
        {
            // ----- 1/8 the mission and Camp
            new GuideStep { Id = "mission", Moment = 1, Phase = Phase.Observe, Title = Loc.T("practice.009", "Your mission"),
                Body = Loc.T("practice.010", "Your team has **{0} rounds** to rescue as many people as possible. Each marker is a site where people may be waiting.", Spelled(PracticeRun.ScoredRounds)) +
                    (OnlinePlay ? "\n\n" + Loc.T("online.practiceStart", "Complete the tutorial on your own. Your teammates will do the same.") : ""), Focus = Board },
            new GuideStep { Id = "camp", Moment = 1, Phase = Phase.Observe, Title = Loc.T("practice.011", "Every expedition starts at Camp"), Lesson = Lesson.Route,
                Body = Loc.T("practice.012", "An expedition follows a trail, rescues everyone it finds along the way and **brings them back to Camp**. The route **stays cleared** for later rounds."), Focus = () => Keys("route:C") },

            // ----- 2/8 choosing a site
            new GuideStep { Id = "looks", Moment = 2, Phase = Phase.Observe, Title = Loc.T("practice.013", "Which sites can you observe?"), Lesson = Lesson.Looks,
                Body = Loc.T("practice.014", "Each round, you choose **one site with a blue circle** around it. Use the telescope to **count how many people you see** there."), Focus = Board },
            new GuideStep { Id = "range-now", Moment = 2, Phase = Phase.Observe, Title = Loc.T("practice.015", "How far can you see?"), Lesson = Lesson.RangeNow,
                Body = Loc.T("practice.016", "You can observe sites up to **{0} trail steps** from Camp or any site **your team has reached**. {1} is {2} steps from Camp, so it’s out of range.", steps, far, farSteps), Focus = Board },
            new GuideStep { Id = "range-ask", Moment = 2, Phase = Phase.Observe, Title = Loc.T("practice.017", "What if an expedition reached {0}?", from), Lesson = Lesson.RangeAsk,
                Body = Loc.T("practice.018", "Which new site could you observe **next round**? **Select it on the map**."), Focus = Board, Done = () => rangeAnswered, Pick = PickRange, LiveHint = () => RangeHint ?? Loc.T("practice.019", "Select a site **on the map**.") },
            new GuideStep { Id = "range-answer", Moment = 2, Phase = Phase.Observe, Title = Loc.T("practice.020", "{0} would be in range", far), Lesson = Lesson.RangeAnswer, NextLabel = Loc.T("practice.021", "End example"),
                Body = Loc.T("practice.022", "Once an expedition reaches **{0}**, you can observe **{1}** next round. The trail goes through {2}, so {3} is {4} steps away.", from, far, via, far, nearSteps), Focus = Board },

            // ----- 3/8 branch information
            new GuideStep { Id = "branch", Moment = 3, Phase = Phase.Observe, Title = Loc.T("practice.023", "Open Branch A"),
                Body = Loc.T("practice.024", "Each trail out of Camp forms a branch. Select the **Branch A sign** to see its sites."), Focus = () => Keys("branch:A"),
                Done = () => branchPinned && expandedBranch == "A", Perform = () => ExpandBranch("A", true), Hint = Loc.T("practice.025", "Select the highlighted **Branch A sign**.") },
            new GuideStep { Id = "unknown-A", Moment = 3, Phase = Phase.Observe, Title = Loc.T("practice.027", "How do you confirm a branch total?"), Branch = "A", Lesson = Lesson.Sites, Point = "observed:A", BeforeRelease = true,
                Facts = new[] { Counted(FactSign.Site, sitesA.Count.ToString(), "sites · " + Listed(sitesA.Select(Shown)), Loc.T("practice.sites", "{n} sites · {list}", sitesA.Count, Listed(sitesA.Select(Shown)))),
                    Counted(FactSign.Look, "0/" + needA, "different sites observed", Loc.T("practice.distinct", "{count}/{needed} different sites observed", 0, needA)) },
                Body = Loc.T("practice.030", "The number on the sign counts **different sites observed**. Once your team has observed **more than half** the sites on a branch, the sign shows exactly how many people were there."), Focus = () => Keys("whole:A") },
            new GuideStep { Id = "branch-B", Moment = 3, Phase = Phase.Observe, Title = Loc.T("practice.032", "What about Branch B?"),
                Body = Loc.T("practice.033", "Select the **Branch B sign** to see its sites."), Focus = () => Keys("branch:B"),
                Done = () => branchPinned && expandedBranch == "B", Perform = () => ExpandBranch("B", true), Hint = Loc.T("practice.034", "Select the highlighted **Branch B sign**.") },
            new GuideStep { Id = "unknown-B", Moment = 3, Phase = Phase.Observe, Title = Loc.T("practice.036", "Branch B needs {0} different sites", needB), Branch = "B", Lesson = Lesson.Sites, Point = "observed:B",
                Body = Loc.T("practice.037", "Branch B has {0} sites, so you need to observe **{1} different sites**. Empty sites count too. Looking at the same site again **doesn’t add another site**.", Spelled(sitesB.Count), Spelled(needB)), Focus = () => Keys("whole:B") },

            // ----- 4/8 points, introduced with the first price; the picture of a later grant is not the practice balance
            new GuideStep { Id = "points", Moment = 4, Phase = Phase.Observe, Title = Loc.T("practice.038", "LP"), Lesson = Lesson.Route,
                Body = Loc.T("practice.039", "Your team uses **LP** to send expeditions. Each site’s label shows how many it needs. You’ll receive **more LP at the start of each new round**."),
                GrantRound = 2, Grant = added, ExampleCaption = Loc.T("practice.040", "Example"), Focus = () => Keys("route:C", "lp") },
            new GuideStep { Id = "price", Moment = 4, Phase = Phase.Observe, Title = Loc.T("practice.041", "The whole route requires {0}", Lp(routeC)), Lesson = Lesson.Price, Figure = () => RouteSum(new[] { "C" }),
                Facts = new[] { Counted(FactSign.Points, Lp(allowance), "available in the tutorial", Loc.T("practice.fact", "{amount} available in the tutorial", Lp(allowance))) },
                Body = Loc.T("practice.043", "To reach **{0}**, your expedition passes through {1}. It needs {2} for {3} plus {4} for {5}, for a total of **{6}**.", c, a, Lp(Cost("A")), a, Lp(Cost("C")), c, Lp(routeC)), Focus = () => Keys("route:C", "lp") },

            // ----- 5/8 one private turn: the learner's own look and count
            new GuideStep { Id = "private", Moment = 5, Phase = Phase.Observe, Title = Loc.T("practice.044", "Your private turn"),
                Body = Loc.T("practice.045", "Each round starts with **private turns**. Everyone looks through the telescope first. Then you each **suggest a plan** before the team talks."), Focus = () => Keys("action"),
                Done = () => phase != Phase.Observe, Perform = PressHudAction },
            new GuideStep { Id = "choose-" + look, Moment = 5, Phase = Phase.TelescopeSelect, Site = look, Title = Loc.T("practice.046", "Observe site {0}", Shown(look)),
                Body = Loc.T("practice.047", "Select **{0}** in this tutorial round. In the game, you can choose **any site with a blue circle**.", Shown(look)), Focus = () => Keys("site:" + look),
                Done = () => SelectedSite == look || phase != Phase.TelescopeSelect, Perform = () => ChooseTelescopeSite(look, "keyboard"), Hint = Loc.T("practice.048", "Select **{0}** for this example.", Shown(look)) },
            new GuideStep { Id = "look-" + look, Moment = 5, Phase = Phase.TelescopeSelect, Site = look, Title = Loc.T("practice.049", "Ten seconds, one look"),
                Body = Loc.T("practice.050", "Select **Observe {0}** and count the people you see. Drag the wheel or scroll to focus. The look ends automatically after **{1} seconds**.", Shown(look), LookSeconds), Focus = () => Keys("action"),
                Done = () => phase == Phase.TelescopeView || phase == Phase.TelescopeReport, Perform = PressHudAction },
            new GuideStep { Id = "count-" + look, Moment = 5, Phase = Phase.TelescopeReport, Free = true, Title = ReportSharingTitle, NoReview = true,
                Body = ReportMeaning + "\n\n" + ReportSharing,
                Focus = () => Keys("report"), Done = () => phase != Phase.TelescopeReport },

            // ----- 6/8 the common release, then the learner's own proposal on that map
            new GuideStep { Id = "teammates", Moment = 6, Phase = Phase.Initial, Title = Loc.T("practice.056", "Observed sites are marked"), Lesson = Lesson.Teammates,
                Body = Loc.T("practice.reports", "When everyone has finished looking, a **telescope icon** marks each observed site, with the **players’ answers** under it. A **?** means that someone was unsure. It doesn’t say who looked. Numbers can be wrong, and players may disagree.") + "\n\n" +
                    Loc.T("practice.examples", "In this example, one teammate entered **{0}** for **{1}**. The other observed **{2}** and answered **Unsure**.", PracticeRun.Reports[1].Number, Shown(second), Shown(third)), Focus = Board },
            new GuideStep { Id = "release-A", Moment = 6, Phase = Phase.Initial, Title = Loc.T("practice.060", "The number of people on Branch A is confirmed"), Branch = "A", Lesson = Lesson.Confirmed, Point = "total:A", Figure = () => Observed("A"), FigureSign = FactSign.Look,
                LiveBody = () =>
                {
                    PublicNode sign = HudView.Get("A"); // released public values only, as they stand while this is read
                    int total = sign.BranchEstimate ?? 0, left = sign.BranchRemaining ?? 0;
                    // {people} and {need} are English grammar only; a translation uses the two figures
                    return Loc.T("practice.confirm.explanation", "Look at the Branch A sign. **Confirmed {total}** means there {people} on this branch. **{remaining} remaining** means {need} to be rescued.",
                            total, total == 1 ? "was one person" : $"were {Spelled(total)} people", left, Everyone(left) + (left == 1 ? " still needs" : " still need")) + "\n\n" +
                        Loc.T("practice.063", "Your team observed **{0} and {1}**, {2} different sites. Looking at {3} twice would have left the counter at **1/{4} observed**.",
                            Shown(look), Shown(second), Spelled(sign.BranchSitesObserved), Shown(look), sign.BranchObservationsNeeded);
                }, Focus = () => Keys("whole:A") },
            new GuideStep { Id = "release-B", Moment = 6, Phase = Phase.Initial, Title = Loc.T("practice.065", "Branch B is still unknown"), Branch = "B", Point = "observed:B",
                LiveBody = () =>
                {
                    PublicNode sign = HudView.Get("B");
                    return Loc.T("practice.066", "The sign shows **{0}**. Your team needs to observe **{1} more different sites** to confirm this branch. Progress carries into later rounds.", Observed("B"), Spelled(sign.BranchObservationsNeeded - sign.BranchSitesObserved));
                }, Focus = () => Keys("whole:B") },
            new GuideStep { Id = "propose-" + look, Moment = 6, Phase = Phase.Initial, Free = true, Title = Loc.T("practice.053", "Your proposal"),
                Body = Loc.T("practice.054", "Observing a site **doesn’t bring anyone back to Camp** or clear the trail. To rescue people, your team must **send an expedition**.\n\n") +
                    Loc.T("practice.055", "Select the **site markers** you’d like to visit. You can leave your plan empty to propose sending no one."),
                Focus = () => Keys("map", "column", "action"), Beside = Keys("action", "help"), Done = () => phase != Phase.Initial },
            new GuideStep { Id = "discuss", Moment = 6, Phase = Phase.Discuss, Title = Loc.T("practice.067", "Now the team talks"),
                Body = Loc.T("practice.068", "In the game, your teammates can’t see **your view or your proposal**. You decide together what to talk about."), Focus = Board },

            // ----- 7/8 the shared plan, with the draft changing as it is explained
            new GuideStep { Id = "draft-C", Moment = 7, Phase = Phase.Discuss, Site = "C", Title = Loc.T("practice.070", "Plan a route to {0}", c), Lesson = Lesson.Plan,
                Body = Loc.T("practice.071", "In the game, you’ll choose a plan together. In this tutorial, select **{0}** on the map.", c), Focus = Planning, Live = () => Keys("site:C"),
                Done = () => InDraft("C"), Perform = () => ToggleOnMap("C", "keyboard"), Hint = Loc.T("practice.072", "Select site **{0}** on the map.", c) },
            new GuideStep { Id = "draft-D", Moment = 7, Phase = Phase.Discuss, Site = "D", Title = Loc.T("practice.074", "The route to {0} requires {1}", c, Lp(routeC)), Lesson = Lesson.Plan, Figure = () => RouteSum(DraftTargets),
                Body = Loc.T("practice.075", "You have **{0}** left. Select **{1}** to see how many LP it adds to the plan.", Lp(spare), d), Focus = Planning, Live = () => Keys("site:D"),
                Done = () => InDraft("D"), Perform = () => ToggleOnMap("D", "keyboard"), Hint = Loc.T("practice.076", "Select site **{0}** on the map.", d) },
            new GuideStep { Id = "shared", Moment = 7, Phase = Phase.Discuss, Site = "", Title = Loc.T("practice.077", "Both routes pass through {0}", a), Lesson = Lesson.Plan, Figure = () => RouteSum(DraftTargets),
                Body = Loc.T("practice.078", "Your plan **counts {0} once**, so adding {1} needs only an **extra {2}**. Selecting a site again removes it from the plan.", a, d, Lp(extraD)), Focus = Planning },
            new GuideStep { Id = "lock", Moment = 7, Phase = Phase.Discuss, Title = Loc.T("practice.079", "Review your plan"), Lesson = Lesson.Plan, Figure = () => RouteSum(DraftTargets),
                Body = Loc.T("practice.080", "Select **Lock plan** to save your team’s first choice **for review**. You can still change it before the expeditions leave.") +
                    (OnlinePlay ? "\n\n" + Loc.T("online.practiceOwner", "Everyone tries locking a plan in the tutorial. In the game, **only the room owner** can edit and lock the team plan.") : ""), Focus = () => Planning().Append("action").ToArray(), Live = () => Keys("action"),
                Done = () => phase != Phase.Discuss, Perform = PressHudAction },
            new GuideStep { Id = "pause", Moment = 7, Phase = Phase.Intervention, Title = Loc.T("practice.081", "Time to discuss"),
                LiveBody = () => TimingText, Focus = () => Keys("column", "timer", "action"), Live = () => Keys("action"),
                Done = () => phase != Phase.Intervention, Perform = PressHudAction },
            new GuideStep { Id = "reconsider", Moment = 7, Phase = Phase.Reconsider, Free = true, Title = Loc.T("practice.082", "Make any final changes"),
                Body = Loc.T("practice.083", "You can **add or remove sites** here. For this example, keep **{0}** in your plan.", goal), Focus = () => Keys("map", "column", "action"), Beside = Keys("action", "help"),
                Done = () => phase != Phase.Reconsider },
            new GuideStep { Id = "final", Moment = 7, Phase = Phase.FinalPlan, Title = Loc.T("practice.084", "Send the expeditions"),
                Body = Loc.T("practice.085", "Select **Lock final plan** to **send expeditions** to {0} for {1}.", goal, Lp(routeBoth)), Focus = () => Keys("action", "plan"), Live = () => Keys("action"), Site = "",
                Done = () => phase != Phase.FinalPlan, Perform = PressHudAction },
            new GuideStep { Id = "after", Moment = 7, Phase = Phase.PreOutcome, Over = "panel", NoReview = true,
                Body = Loc.T("practice.086", "In the game, you’ll complete a short survey after your team agrees on a final plan. **Answer every question** before continuing."), Commit = ResolvePractice },

            // ----- 8/8 the result, the next round's points, then the real game
            new GuideStep { Id = "result", Moment = 8, Phase = Phase.Result, LiveTitle = () => Loc.T("practice.087", "You rescued {0} people with {1}", game.LastOutcome?.Rescued ?? 0, Lp(game.LastOutcome?.PointsSpent ?? 0)),
                Body = Loc.T("practice.088", "Everyone found along the route is **back at Camp**. Select the **Branch A sign** again."), Focus = () => Keys("route:C,D", "lp", "column", "branch:A"), Live = () => Keys("branch:A"),
                Done = () => branchPinned && expandedBranch == "A", Perform = () => ExpandBranch("A", true), Hint = Loc.T("practice.025", "Select the highlighted **Branch A sign**.") },
            new GuideStep { Id = "safe", Moment = 8, Phase = Phase.Result, Title = Loc.T("practice.089", "Everyone in Branch A is safe"), Branch = "A", Point = "total:A,remaining:A",
                LiveBody = () =>
                {
                    PublicNode sign = HudView.Get("A");
                    return Loc.T("practice.after.explanation", "**Confirmed {total}** still shows the original total. The sign now says **{remaining} remaining** because your team rescued {everyone}.", sign.BranchEstimate, sign.BranchRemaining, Everyone(sign.RescuedInBranch));
                }, Focus = () => Keys("whole:A") },
            new GuideStep { Id = "reached", Moment = 8, Phase = Phase.Result, Title = Loc.T("practice.092", "Cleared routes are free"), Lesson = Lesson.Reached,
                Body = Loc.T("practice.093", "In later rounds, crossing these sites requires **{0}**, and you can observe sites up to **{1} trail steps** beyond them.", Lp(0), steps), Focus = () => Keys("route:C,D") },
            new GuideStep { Id = "carry", Moment = 8, Phase = Phase.Result, Title = Loc.T("practice.094", "How LP carry over"),
                Body = CarryText(PracticeRun.CarryLimit), GrantRound = 2, Grant = added, ExampleCaption = Loc.T("practice.095", "Example from the scored game"),
                Sums = new[] { Loc.T("practice.096", "{0} available − {1} spent = {2} carried over", Lp(start), Lp(spent), Lp(kept)), Loc.T("practice.097", "{0} carried over + {1} new LP = **{2} available**", Lp(kept), added, Lp(kept + added)) }, Focus = () => Keys("round") },
            new GuideStep { Id = "grants", Moment = 8, Phase = Phase.Result, Title = Loc.T("practice.098", "New LP every round"),
                Facts = grants.Select((grant, i) => i == 0
                    ? Counted(FactSign.Points, Lp(grant), "to start Round 1", Loc.T("practice.first", "{amount} to start Round 1", Lp(grant)))
                    : Counted(FactSign.Points, "+" + Lp(grant), "at the start of Round " + (i + 1), Loc.T("practice.when", "{amount} at the start of Round {round}", "+" + Lp(grant), i + 1))).ToArray(),
                Body = Loc.T("practice.101", "Each round’s LP arrive **when that round starts**. They aren’t part of the result before it."), Focus = () => Keys("round"), Commit = () => Go(Phase.PracticeResult) },
            new GuideStep { Id = "ready", Moment = 8, Phase = Phase.PracticeResult, Title = Loc.T("practice.102", "You’re ready to play"), HelpLive = true,
                Body = OnlinePlay ? Loc.T("online.practiceEnd", "Select **Finish tutorial**. Round 1 starts when all three players finish. Use **?** for help during the game.") :
                    Loc.T("practice.103", "Select **Start game** to begin your first round. During the game, use the **? button** to review the rules or get help with the current screen."),
                Focus = () => Keys("action", "help"), Live = () => Keys("action"), Done = () => phase != Phase.PracticeResult, Perform = PressHudAction },
        };
    }

    /// <summary>The points counter first appears in practice together with the first price.</summary>
    private bool HidesPoints => InPractice && phase == Phase.Observe && guideSteps != null && guideIndex < guideSteps.FindIndex(step => step.Id == "points");

    /// <summary>
    /// The greyed-out survey belongs to the card about the proposal: not before it, so the look, the count and the
    /// released map come first, and then for as long as the proposal is edited, also while an earlier card is read again.
    /// </summary>
    private bool ShowsSurveyPreview => InPractice && phase == Phase.Initial &&
        (guideSteps == null || guideIndex >= guideSteps.FindIndex(step => step.Id.StartsWith("propose")));

    /// <summary>
    /// The learner's own look and count are in. The two example teammates observe and report at once, by the ordinary
    /// rules, then all three are released together. Nobody is waited for, and nothing leaves this screen.
    /// </summary>
    private void FinishPracticeObservation()
    {
        ResetForm();
        for (int slot = 1; slot < PracticeRun.Looks.Count; slot++)
            if (scenario.Simulation.BeginObservation(slot, PracticeRun.Looks[slot]) == ObservationError.None && scenario.Simulation.CompleteObservation(slot))
                scenario.Simulation.SubmitReport(slot, PracticeRun.Reports[slot]);
        ReleaseSightings();
        GetMapCamera()?.ResetView();
        form = Phase.Initial;
        Go(Phase.Initial);
    }

    /// <summary>The learner's own proposal is in. It was only practice: nothing of it is kept.</summary>
    private void FinishPracticeProposal()
    {
        draft.Clear();
        liteRouteSlots.Clear();
        ResetForm();
        Timed(Phase.Discuss, StudyProtocol.InitialDiscussionSeconds);
    }

    /// <summary>After the survey preview: the locked plan is dispatched, once.</summary>
    private void ResolvePractice()
    {
        FinishPreOutcome();
        if (phase == Phase.FinalPlan) guideIndex = guideSteps.FindIndex(step => step.Id == "final"); // refused: the plan is open again
    }

    // ------------------------------------------------------------------ the surveys, shown but not answerable
    private float surveyPreviewTop;

    /// <summary>The real questions of a form with nothing selected. No control reacts, takes focus or records anything.</summary>
    private void DrawSurveyPreview(SurveyForm which, bool compact)
    {
        Rect top = GUILayoutUtility.GetRect(1f, 1f, GUILayout.ExpandWidth(true));
        FrostUi.Inert = true;
        foreach (SurveyItem item in CedarSurvey.Scheduled(which, false, session.ExtendedSurvey).Where(item => CedarSurvey.Offered(item, false)))
        {
            Question(QuestionText(item));
            DrawChoices(item, compact);
            GUILayout.Space(FrostUi.Gap);
        }
        FrostUi.Inert = false;
        Rect end = GUILayoutUtility.GetRect(1f, 1f, GUILayout.ExpandWidth(true));
        if (Event.current.type != EventType.Repaint) return;
        if (compact) FrostUi.Fill(Rect.MinMaxRect(top.x, top.y, top.xMax, end.yMax), new Color(.08f, .11f, .14f, .45f)); // elsewhere the guide's shade dims it
        surveyPreviewTop = FromColumn(top).y;
    }

    /// <summary>What the greyed-out questions are, over the part of them in view. It stays while the plan is edited.</summary>
    private void DrawSurveyNote()
    {
        if (Event.current.type != EventType.Repaint || hudColumn.height <= 0f) return;
        EnsureGuideStyles();
        float s = FrostUi.S, pad = Mathf.Round(13f * s), margin = Mathf.Round(16f * s);
        Rect seen = Rect.MinMaxRect(hudColumn.x, Mathf.Max(surveyPreviewTop, hudColumn.y), hudColumn.xMax, hudColumn.yMax);
        float w = seen.width - 2f * margin, h = FrostUi.GuideHeight(SurveyPreviewNote, guideBody, w - 2f * pad) + 2f * pad;
        Rect note = new(Mathf.Round(seen.x + margin), Mathf.Round(seen.center.y - h * .5f), w, h);
        FrostUi.Fill(note, new Color32(20, 29, 36, 252));
        FrostUi.Fill(new Rect(note.x, note.y, note.width, Mathf.Max(3f, 3f * s)), FrostUi.Amber);
        FrostUi.GuideText(new Rect(note.x + pad, note.y + pad, w - 2f * pad, h), SurveyPreviewNote, guideBody);
        Anchor("surveynote", note);
    }

    /// <summary>"A1 1 + A2 2 = 3 LP", by the pricing rule: each site on the way once, with the LP on its badge.</summary>
    private string RouteSum(IEnumerable<string> targets)
    {
        PublicView view = HudView;
        RouteQuote quote = RoutePricing.Quote(targets, id => view.Get(id)?.ParentId, id => view.Get(id)?.SiteCost ?? 0, _ => false); // also when read again after the rescue
        return string.Join(" + ", quote.NewSites.Select(id => $"{Shown(id)} {view.Get(id).SiteCost}")) + " = " + Lp(quote.Total);
    }

    /// <summary>A clean start: the training scene loads again and every draft, look and answer goes with it.</summary>
    private void RestartPractice()
    {
        if (!InPractice) return;
        session.PracticeRestarts++;
        AbortSighting();
        SceneManager.LoadScene(PracticeScene);
    }
}
