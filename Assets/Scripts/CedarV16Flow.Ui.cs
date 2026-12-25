using System.Collections.Generic;
using System.Linq;
using CLSR.Simulation;
using UnityEngine;

// Screens for the alternative mode, drawn with the shared FrostUi kit: a side panel with a fixed
// header (whose turn, which task), a scrolling body, and a fixed footer holding the decision
// summary and the next action; the Cedar map beside it (pan, the shared zoom group, the routes of
// the plan being previewed); and the shared opaque hand-off screen between private turns.
public sealed partial class CedarV16Flow
{
    private static readonly Color DayOneColor = FrostUiTheme.RouteOrange;
    private static readonly Color DayTwoColor = FrostUiTheme.RouteGreen;
    private static readonly Color DayThreeColor = new Color32(128, 176, 238, 255);

    private int briefAnswer1 = -1, briefAnswer2 = -1;
    private float headerHeight = 70f, footerHeight = 60f;

    private static float Scale => FrostUi.S;
    private static float Pad => FrostUi.Pad;
    private float PanelWidth => Mathf.Clamp(Screen.width * .42f, Mathf.Min(360f, Screen.width - 24f), 600f * Scale);
    private Rect PanelRect => new(Pad, Pad, PanelWidth - Pad, Screen.height - 2f * Pad);

    public bool MapVisible => step != Step.Handoff && step != Step.Sighting;
    public Rect MapRect => Rect.MinMaxRect(PanelWidth + Pad * .5f, Pad, Screen.width - Pad, Screen.height - Pad);
    private bool OverMapControls(Vector2 pointer) => FrostUi.ZoomRect(MapRect).Contains(pointer);

    // =================================================================== frame

    private void OnGUI()
    {
        if (scenario == null || !scenario.IsReady || leaving) return;
        FrostUi.BeginScreen();
        DrawScreen();
        FrostUi.EndScreen();
    }

    private void DrawScreen()
    {
        if (step == Step.Handoff)
        {
            if (FrostUi.Handoff(player + 1, round == 1 ? Loc.T("alternate.644", "Private observation and first vote") : Loc.T("alternate.645", "Second private vote")))
                TakeDevice();
            return;
        }
        if (step == Step.Sighting) { DrawSightingView(); return; }

        HandleMapPointer();
        DrawRoutes();
        float p = Pad, g = FrostUi.Gap;
        Rect panel = PanelRect;
        FrostUi.Panel(panel);
        float x = panel.x + p, w = panel.width - 2 * p;

        FrostUi.Column(w);
        GUILayout.BeginArea(new Rect(x, panel.y + p, w, panel.height));
        GUILayout.BeginVertical(GUILayout.Width(w));
        FrostUi.Label(Loc.T("alternate.646", "CASCADE LAB · ONE SCENE GAME — ALTERNATIVE VERSION"), FrostUi.Caption);
        GUILayout.Space(4f * Scale);
        DrawHeader();
        GUILayout.EndVertical();
        if (Event.current.type == EventType.Repaint) headerHeight = GUILayoutUtility.GetLastRect().height;
        GUILayout.EndArea();

        Rect footer = new(x, panel.yMax - p - footerHeight, w, footerHeight + 2);
        Rect body = Rect.MinMaxRect(x, panel.y + p + headerHeight + g, x + w + 6f, footer.y - g);
        if (body.height > 20f)
        {
            GUILayout.BeginArea(body);
            scroll = GUILayout.BeginScrollView(scroll, false, false, GUIStyle.none, GUI.skin.verticalScrollbar, GUIStyle.none);
            FrostUi.Column(w - 14f);
            GUILayout.BeginVertical(GUILayout.Width(w - 14f));
            DrawBody();
            GUILayout.EndVertical();
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }
        if (Event.current.type == EventType.Repaint)
        {
            FrostUi.Fill(new Rect(x, panel.y + p + headerHeight + g * .5f, w, 1f), FrostUi.Line);
            FrostUi.Fill(new Rect(x, footer.y - g * .5f, w, 1f), FrostUi.Line);
        }

        FrostUi.Column(w);
        GUILayout.BeginArea(new Rect(footer.x, footer.y, footer.width, Mathf.Max(footer.height, panel.height * .5f)));
        GUILayout.BeginVertical(GUILayout.Width(w));
        if (!string.IsNullOrEmpty(error)) FrostUi.Status(error, FrostUi.Tone.Warning);
        DrawFooter();
        GUILayout.EndVertical();
        if (Event.current.type == EventType.Repaint) footerHeight = Mathf.Max(8f, GUILayoutUtility.GetLastRect().height);
        GUILayout.EndArea();

        FrostUi.ZoomGroup(MapRect, GetMapCamera());
        if (sighting != null && sighting.FadeAlpha > 0f)
            FrostUi.Fill(new Rect(0, 0, Screen.width, Screen.height), new Color(0, 0, 0, sighting.FadeAlpha));
    }

    // =================================================================== header (fixed)

    private void DrawHeader()
    {
        switch (step)
        {
            case Step.Setup: Task(Loc.T("alternate.647", "Setup"), Loc.T("alternate.648", "One Scene Game — Alternative Version")); break;
            case Step.Brief: Task(Loc.T("alternate.649", "Team briefing"), Loc.T("alternate.650", "How this decision works")); break;
            case Step.Observation: Task(Loc.T("alternate.651", "Private observation"), Loc.T("handoff.466", "Player {0}", player + 1)); break;
            case Step.Vote:
                Task(round == 1
                    ? Loc.T("v16.vote.first", "First private vote · round 1 of 2")
                    : Loc.T("v16.vote.second", "Second private vote · round 2 of 2"), Loc.T("handoff.466", "Player {0}", player + 1));
                FrostUi.Label(Loc.T("alternate.656", "Two separate decisions. This vote spends nothing and dispatches nobody."), FrostUi.Secondary);
                break;
            case Step.Tentative: Task(Loc.T("alternate.657", "Team decision · after round 1"), Loc.T("alternate.658", "Tentative decision")); break;
            case Step.Support: Task(supportTitle ?? Loc.T("v16.message", "Message"), Loc.T("alternate.659", "Message for the team")); break;
            case Step.Discuss: Task(Loc.T("alternate.660", "Team discussion"), Loc.T("alternate.661", "Talk it through")); break;
            case Step.Captain: Task(Loc.T("alternate.662", "Captain · Player 3"), Loc.T("alternate.663", "Final decision")); break;
            case Step.Confirm: Task(Loc.T("alternate.662", "Captain · Player 3"), Loc.T("alternate.664", "Confirm the final decision")); break;
            case Step.Schedule: Task(Loc.T("alternate.665", "Decision resolved"), ScheduleName); break;
            case Step.Day: Task(Loc.T("alternate.666", "Results · day {0} of {1}", outcomes[daysRun - 1].Day, CedarV16.Days), Loc.T("alternate.667", "Day {0} results", outcomes[daysRun - 1].Day)); break;
            case Step.Final: Task(Loc.T("round.204", "Results"), Loc.T("alternate.668", "Search complete")); break;
        }
    }

    private static void Task(string caption, string heading)
    {
        FrostUi.Label(caption.ToUpperInvariant(), FrostUi.Caption);
        GUILayout.Space(2f * Scale);
        FrostUi.Label(heading, FrostUi.Heading);
    }

    private string ScheduleName => finalScout ? Loc.T("alternate.669", "Dispatcher's revised schedule") : Loc.T("v16.printed", "Plan {0} as printed", CedarV16Deck.LetterName(finalLetter));

    // =================================================================== body (scrolls)

    private void DrawBody()
    {
        switch (step)
        {
            case Step.Setup: DrawSetup(); break;
            case Step.Brief: DrawBrief(); break;
            case Step.Observation: DrawObservation(); break;
            case Step.Vote: DrawVote(); break;
            case Step.Tentative: DrawTentative(); break;
            case Step.Support: SupportMessage(supportText); break;
            case Step.Discuss: DrawDiscuss(); break;
            case Step.Captain: DrawCaptain(); break;
            case Step.Confirm: DrawConfirm(); break;
            case Step.Schedule: DrawScheduleStep(); break;
            case Step.Day: DrawDay(); break;
            case Step.Final: DrawFinal(); break;
        }
    }

    private void DrawSetup()
    {
        FrostUi.BodyText(Loc.T("briefing.672", "Cedar Valley with prepared three-day plans and paid scouting. Three players make one rescue decision before the first dispatch."));
        FrostUi.Section(Loc.T("briefing.673", "Support condition"));
        FrostUi.SecondaryText(Loc.T("briefing.674", "Applies to the whole run. Select one, or use Random."));
        for (int i = 0; i < Conditions.Length; i++)
            if (FrostUi.Option(Conditions[i], setupCondition == i)) setupCondition = i;
        FrostUi.Section(Loc.T("briefing.675", "Researcher options"));
        FrostUi.Label(Loc.T("briefing.676", "Trial variant"), FrostUi.BodyStrong);
        GUILayout.Space(4f * Scale);
        for (int i = 0; i < TrialChoices.Length; i++)
            if (FrostUi.Option(TrialChoices[i], setupTrial == i)) setupTrial = i;
        GUILayout.Space(FrostUi.Gap);
        setupShuffle = FrostUi.Checkbox(Loc.T("briefing.677", "Shuffle which plan carries which letter"), setupShuffle);
        setupSkipTimers = FrostUi.Checkbox(Loc.T("briefing.678", "Skip countdowns for reviewer walkthrough"), setupSkipTimers);
        if (ReviewStudyFlowLogAvailable)
            setupWriteLog = FrostUi.Checkbox(Loc.T("briefing.679", "Write local event log: mode, trial, plan letters, anonymous player-slot votes and confidence, the support message shown, the final decision, the schedule run and rescues. No names or free text."), setupWriteLog);
    }

    private void DrawBrief()
    {
        FrostUi.BodyText(Loc.T("briefing.680", "Three players make one rescue decision together, before the first dispatch. Nothing is spent or dispatched until the captain (Player 3) commits."));
        FrostUi.Section(Loc.T("briefing.681", "Two separate decisions"));
        FrostUi.BodyText(Loc.T("briefing.682", "1.  Which plan would you use if the team skips scouting?"), true);
        FrostUi.BodyText(Loc.T("briefing.683", "2.  Should the team spend 1 logistics point to scout {0}?", CedarV16.VerifiedArea), true);
        FrostUi.Section(Loc.T("briefing.684", "Plan cards"));
        FrostUi.BodyText(Loc.T("briefing.685", "A plan card is a complete three-day schedule prepared by the dispatcher. Each day lists its expeditions (at most 2), where each one goes and how many logistics points it carries. The team chooses one card as a whole: its points cannot be moved, added to or changed, and no destination can be added. Every point a team carries is spent crossing the trail; it keeps walking while it can pay the next stretch."));
        FrostUi.Section(Loc.T("briefing.686", "Budget"));
        FrostUi.BodyText(Loc.T("briefing.687", "The team starts with 6 logistics points and can spend at most 5 on any one day. N3 on North Ridge is a supply camp: the day after a team passes it, 5 more points arrive. A card already assigns every point it will use; points a card leaves unused are not spent anywhere else."));
        FrostUi.Section(Loc.T("briefing.688", "Scouting"));
        FrostUi.BodyText(Loc.T("v16.scouting", "Before Day 1 the team may pay 1 point to send scouts to verify {0}. If the team pays, the dispatcher (the system) runs its own prepared schedule with the 10 points left, based on what the scouts find; the team does not choose or edit routes after that. If the team skips scouting, the chosen card runs exactly as printed, day by day.", CedarV16.VerifiedArea));
        FrostUi.Section(Loc.T("briefing.691", "What is known"));
        FrostUi.BodyText(Loc.T("briefing.692", "The total number of people missing across the map is unknown. Decide from the limited sightings, the trail costs and the budget."));
        FrostUi.BodyText(Loc.T("briefing.693", "Camp briefing (an earlier aerial pass, not re-checked): River Road about 5–7 people, one riverbank section unconfirmed; North Ridge about 3–5; West Woods about 4–6."));
        if (trial == CedarV16Trial.NeedProbe)
        {
            FrostUi.BodyText(Loc.T("v16.echo", "Old thermal and radio record (previous round, not re-checked): three days ago a sweep marked a faint, intermittent echo near the C3 upper tents on Cliff Pass, sized at 4–5 people. Records like this have mostly been false echoes from generators or wind in empty tents; about {0}% turned out to be real.", CedarV16.NeedProbePriorPercent));
            FrostUi.BodyText(Loc.T("v16.weigh", "If the team scouts and people are there, the dispatcher's 10-point schedule is expected to rescue about 13; if the echo is false, about 10, one fewer than running the best card directly (about 11). Weighing those at about {0}%: about 11.0 expected without scouting, about 11.05 with it.", CedarV16.NeedProbePriorPercent));
        }
        else
        {
            FrostUi.BodyText(Loc.T("briefing.698", "Earlier high-resolution aerial photo (older, not re-checked): no clear figures anywhere on Cliff Pass, only one or two suspicious dark spots."));
            FrostUi.BodyText(Loc.T("briefing.699", "If people are on Cliff Pass, the cliff card is expected to rescue 14 and scouting first about 13. If the whole line is empty, the cliff card drops to about 8, the other card still rescues about 9, and scouting first about 10."));
        }
        FrostUi.Section(deck.Count == 3 ? Loc.T("v16.cards.three", "The three plan cards") : Loc.T("v16.cards.two", "The two plan cards"));
        FrostUi.SecondaryText(Loc.T("budget.702", "Click a card to preview its routes on the map."));
        for (int letter = 0; letter < deck.Count; letter++)
            if (PlanCard(letter, false, inspectLetter == letter)) inspectLetter = inspectLetter == letter ? -1 : letter;

        FrostUi.Section(Loc.T("budget.703", "Budget check"));
        FrostUi.Label(Loc.T("budget.704", "1. Without scouting, what is the most the team can spend over the three days?"), FrostUi.BodyStrong);
        GUILayout.Space(4f * Scale);
        ChoiceRow(new[] { 10, 11, 12 }, ref briefAnswer1, budgetChecked);
        FrostUi.Label(Loc.T("budget.705", "2. If the team pays 1 point to scout, what is the most it can spend over the three days?"), FrostUi.BodyStrong);
        GUILayout.Space(4f * Scale);
        ChoiceRow(new[] { 9, 10, 11 }, ref briefAnswer2, budgetChecked);
        if (budgetChecked)
        {
            bool ok1 = budgetAnswer1 == CedarV16.BudgetWithoutScouting, ok2 = budgetAnswer2 == CedarV16.BudgetWithScouting;
            FrostUi.Status((ok1 ? Loc.T("budget.706", "1. Correct: ") : Loc.T("budget.707", "1. Not quite: ")) + Loc.T("budget.708", "11 points (6 at the start + 5 from the supply camp)."),
                ok1 ? FrostUi.Tone.Success : FrostUi.Tone.Warning);
            FrostUi.Status((ok2 ? Loc.T("budget.709", "2. Correct: ") : Loc.T("budget.710", "2. Not quite: ")) + Loc.T("budget.711", "10 points (6 − 1 for scouting + 5 from the supply camp)."),
                ok2 ? FrostUi.Tone.Success : FrostUi.Tone.Warning);
            FrostUi.SecondaryText(Loc.T("budget.712", "There is no reserve: whatever a card does not use is simply not spent."));
        }
    }

    private void ChoiceRow(int[] values, ref int selected, bool locked)
    {
        Rect row = GUILayoutUtility.GetRect(1f, FrostUi.SmallControlHeight, GUILayout.ExpandWidth(true));
        float w = (row.width - (values.Length - 1) * FrostUi.Gap) / values.Length;
        for (int i = 0; i < values.Length; i++)
            if (FrostUi.ChipOptionAt(new Rect(row.x + i * (w + FrostUi.Gap), row.y, w, row.height), values[i] + " LP", selected == values[i], !locked))
                selected = values[i];
        GUILayout.Space(FrostUi.Gap);
    }

    private void DrawObservation()
    {
        Observation observation = ObservationFor(player);
        FrostUi.Label(Loc.T("v16.seen", "{0} · SEEN FROM THE CAMP LOOKOUT", observation.Heading.ToUpperInvariant()), FrostUi.Caption);
        GUILayout.Space(4f * Scale);
        SupportMessage(observation.Note);
        FrostUi.SecondaryText(Loc.T("budget.714", "Only you have seen this. Share it in the discussion if you choose."));
    }

    // ------------------------------------------------------------------ the vote: two labelled decisions
    private void DrawVote()
    {
        if (round == 2 && votes1[player] != null)
        {
            CedarV16Vote first = votes1[player];
            FrostUi.Status(Loc.T("v16.previous", "Your first answers: Plan {letter} · scouting {yesNo} · confidence {rating}. You may keep or change both.", CedarV16Deck.LetterName(first.Letter), 
                    first.Scout == true ? Loc.T("v16.yes", "yes") : Loc.T("v16.no", "no"), first.Confidence),
                FrostUi.Tone.Info);
        }

        DecisionGroup(Loc.T("budget.719", "Decision 1"), Loc.T("budget.720", "Which plan would you use if the team skips scouting?"), () =>
        {
            Rect row = GUILayoutUtility.GetRect(1f, FrostUi.SmallControlHeight, GUILayout.ExpandWidth(true));
            float w = (row.width - (deck.Count - 1) * FrostUi.Gap) / deck.Count;
            for (int letter = 0; letter < deck.Count; letter++)
                if (FrostUi.ChipOptionAt(new Rect(row.x + letter * (w + FrostUi.Gap), row.y, w, row.height),
                        Loc.T("alternate.670", "Plan {0}", CedarV16Deck.LetterName(letter)), draft.Letter == letter))
                {
                    draft.Letter = letter;
                    inspectLetter = letter;
                }
            GUILayout.Space(FrostUi.Gap);
        });
        DecisionGroup(Loc.T("budget.721", "Decision 2"), Loc.T("budget.722", "Should the team spend 1 logistics point to scout?"), () =>
        {
            Rect row = GUILayoutUtility.GetRect(1f, FrostUi.SmallControlHeight, GUILayout.ExpandWidth(true));
            float w = (row.width - FrostUi.Gap) / 2f;
            if (FrostUi.ChipOptionAt(new Rect(row.x, row.y, w, row.height), Loc.T("budget.723", "Yes, scout"), draft.Scout == true)) draft.Scout = true;
            if (FrostUi.ChipOptionAt(new Rect(row.x + w + FrostUi.Gap, row.y, w, row.height), Loc.T("budget.724", "No, skip"), draft.Scout == false)) draft.Scout = false;
            GUILayout.Space(4f * Scale);
            FrostUi.SecondaryText(Loc.T("v16.verifies", "Scouting verifies {0}. Separate from the plan choice.", CedarV16.VerifiedArea));
        });
        draft.Confidence = Mathf.RoundToInt(FrostUi.Slider(draft.Confidence, 0f, 100f, 5f,
            Loc.T("v16.confidence", "How confident are you in these answers?  {0} / 100", draft.Confidence)));

        if (round == 1 && observationDone)
        {
            FrostUi.Section(Loc.T("budget.728", "Your private observation"));
            FrostUi.SecondaryText(ObservationFor(player).Note);
        }
        FrostUi.Section(deck.Count == 3 ? Loc.T("v16.compare.three", "Compare the three plans") : Loc.T("v16.compare.two", "Compare the two plans"));
        FrostUi.SecondaryText(Loc.T("budget.731", "Clicking a card previews its routes on the map; it does not change your vote."));
        for (int letter = 0; letter < deck.Count; letter++)
            if (PlanCard(letter, draft.Letter == letter, inspectLetter == letter, Loc.T("scout.732", "Your vote"))) inspectLetter = letter;
    }

    private static void DecisionGroup(string label, string question, System.Action content)
    {
        float s = Scale;
        GUILayout.Space(FrostUi.Gap);
        Rect top = GUILayoutUtility.GetRect(1f, 1f, GUILayout.ExpandWidth(true));
        FrostUi.Indent(22f * s);
        GUILayout.BeginHorizontal();
        GUILayout.Space(12f * s);
        GUILayout.BeginVertical();
        GUILayout.Space(8f * s);
        FrostUi.Label(label.ToUpperInvariant(), new GUIStyle(FrostUi.Caption) { normal = { textColor = FrostUi.Amber } });
        FrostUi.Label(question, FrostUi.BodyStrong);
        GUILayout.Space(6f * s);
        content();
        GUILayout.EndVertical();
        GUILayout.Space(10f * s);
        GUILayout.EndHorizontal();
        FrostUi.Outdent();
        Rect last = GUILayoutUtility.GetLastRect();
        Rect box = Rect.MinMaxRect(top.x, top.y, top.xMax, last.yMax + 2f * s);
        if (Event.current.type == EventType.Repaint)
        {
            FrostUi.Border(box, FrostUi.Line);
            FrostUi.Fill(new Rect(box.x, box.y, Mathf.Max(3f, 3f * s), box.height), FrostUi.Amber);
        }
        GUILayout.Space(FrostUi.Gap);
    }

    private void DrawTentative()
    {
        DecisionSummary(tally1.Letter, tally1.Scout, Loc.T("scout.733", "Tentative choice"));
        FrostUi.SecondaryText(TallyCounts(tally1));
        FrostUi.BodyText(Loc.T("scout.734", "Discuss it as a team. Nothing has been spent or dispatched. The plan answer is what the team would run without verification; the scouting answer is a separate decision."));
        PlanCard(tally1.Letter, true, inspectLetter < 0 || inspectLetter == tally1.Letter, Loc.T("scout.733", "Tentative choice"));
    }

    private void DrawDiscuss()
    {
        DecisionSummary(tally1.Letter, tally1.Scout, Loc.T("scout.733", "Tentative choice"));
        FrostUi.Label((supportTitle ?? "").ToUpperInvariant(), FrostUi.Caption);
        GUILayout.Space(4f * Scale);
        SupportMessage(supportText);
        FrostUi.BodyText(Loc.T("scout.735", "Talk it through, then each player votes again in private. Players may change either answer."));
    }

    private void DrawCaptain()
    {
        DecisionSummary(tally2.Letter, tally2.Scout, Loc.T("scout.736", "Second-vote result"));
        FrostUi.SecondaryText(TallyCounts(tally2));
        FrostUi.SecondaryText(Loc.T("scout.737", "The captain confirms the team's final scouting choice and plan card. The second-vote result is filled in; the captain may change it after discussion."));
        DecisionGroup(Loc.T("briefing.688", "Scouting"), Loc.T("budget.722", "Should the team spend 1 logistics point to scout?"), () =>
        {
            if (FrostUi.Option(Loc.T("scout.738", "Skip scouting"), !captainScout, true, Loc.T("scout.739", "Run the chosen plan as shown."))) SetCaptain(false, captainLetter);
            if (FrostUi.Option(Loc.T("scout.740", "Scout for 1 LP"), captainScout, true, Loc.T("v16.scout", "Verify {area} and run the dispatcher's revised schedule.", CedarV16.VerifiedArea)))
                SetCaptain(true, captainLetter);
        });
        DecisionGroup(Loc.T("scout.743", "Plan card"), Loc.T("scout.744", "Which plan would the team use if it skips scouting?"), () =>
        {
            Rect row = GUILayoutUtility.GetRect(1f, FrostUi.SmallControlHeight, GUILayout.ExpandWidth(true));
            float w = (row.width - (deck.Count - 1) * FrostUi.Gap) / deck.Count;
            for (int letter = 0; letter < deck.Count; letter++)
                if (FrostUi.ChipOptionAt(new Rect(row.x + letter * (w + FrostUi.Gap), row.y, w, row.height),
                        Loc.T("alternate.670", "Plan {0}", CedarV16Deck.LetterName(letter)), captainLetter == letter))
                {
                    SetCaptain(captainScout, letter);
                    inspectLetter = letter;
                }
            GUILayout.Space(FrostUi.Gap);
        });
        FrostUi.Section(Loc.T("scout.745", "Compare the plans"));
        for (int letter = 0; letter < deck.Count; letter++)
            if (PlanCard(letter, captainLetter == letter, inspectLetter == letter)) inspectLetter = letter;
    }

    private string Consequence(bool scout, int letter) => scout
        ? Loc.T("scout.746", "Verify Cliff Pass and run the dispatcher's revised schedule.")
        : Loc.T("v16.run", "Run Plan {letter} as shown.", CedarV16Deck.LetterName(letter));

    private void DrawConfirm()
    {
        string letter = CedarV16Deck.LetterName(captainLetter);
        FrostUi.Status(Consequence(captainScout, captainLetter), FrostUi.Tone.Action);
        if (captainScout)
        {
            FrostUi.BodyText(Loc.T("v16.spent", "1 logistics point is spent now, before Day 1: the pool goes from 6 to 5 (at most 10 points over three days). Scouts verify {0}. The dispatcher then runs its prepared 10-point schedule for what they find. The team does not get another route-editing turn.", CedarV16.VerifiedArea));
            FrostUi.SecondaryText(Loc.T("v16.recorded", "Plan {0} is recorded as what the team would have run without verification, but it will not run. Choosing a plan and voting yes to scouting are compatible; the scouting decision is what changes the schedule.", letter));
        }
        else
        {
            FrostUi.BodyText(Loc.T("v16.unspent", "No point is spent on scouting. Plan {0} runs day by day with its printed allocations; nobody can edit it after this.", letter));
            PlanCard(captainLetter, true, true, Loc.T("scout.754", "Final choice"));
        }
    }

    private void DrawScheduleStep()
    {
        if (scoutCharged)
        {
            FrostUi.Status(Loc.T("v16.paid", "Scouting paid: 1 LP. Logistics pool now: {0} LP (at most 10 over three days).", PoolNow), FrostUi.Tone.Action);
            SupportMessage(verifiedOccupied
                ? Loc.T("v16.found", "Scouting report: the scouts verified {0} and confirmed people there.", CedarV16.VerifiedArea)
                : trial == CedarV16Trial.NeedProbe
                    ? Loc.T("scout.759", "Scouting report: the C3 upper tents are empty; the echo was false.")
                    : Loc.T("scout.760", "Scouting report: the whole Cliff Pass line is empty; the figures were glare."));
            FrostUi.BodyText(Loc.T("scout.761", "The dispatcher runs its prepared 10-point schedule for this finding:"));
        }
        else
        {
            FrostUi.Status(Loc.T("v16.unpaid", "No scouting. Logistics pool now: {0} LP (at most 11 over three days).", PoolNow), FrostUi.Tone.Action);
            FrostUi.BodyText(Loc.T("v16.exactly", "Plan {0} runs exactly as printed:", CedarV16Deck.LetterName(finalLetter)));
        }
        ScheduleTable(schedule, 0, -1);
    }

    private void DrawDay()
    {
        int index = daysRun - 1;
        DayOutcome outcome = outcomes[index];
        BigNumber(outcome.Rescued.ToString(), outcome.Rescued == 1 ? Loc.T("dispatch.765", "person rescued today") : Loc.T("dispatch.766", "people rescued today"), FrostUi.Rescued);
        FrostUi.SecondaryText(Loc.T("v16.soFar", "Total rescued so far: {0}   ·   Schedule: {1}", scenario.Simulation.TotalRescued, ScheduleName));
        FrostUi.Section(Loc.T("dispatch.769", "Dispatch details · day {0}", outcome.Day));
        foreach (ExpeditionOutcome expedition in outcome.Expeditions)
            FrostUi.BodyText(Loc.T("v16.leg", "{0}, {1} LP: ", CedarV16.SiteName(expedition.Target), expedition.Points) +
                             (expedition.ReachedTarget ? Loc.T("dispatch.771", "reached the destination") : Loc.T("dispatch.772", "stopped at {0}", expedition.StoppedAt)) +
                             (expedition.Rescued > 0 ? Loc.T("v16.leg.rescued", "; rescued {0} ({1})", expedition.Rescued, Loc.Joined(expedition.RescuedAt)) : Loc.T("dispatch.774", "; no one rescued")) +
                             (expedition.Caches.Count > 0 ? Loc.T("v16.leg.supply", "; supply camp: +{0} LP tomorrow", expedition.PointsEarned) : "") + Loc.T("list.stop", "."));
        if (outcome.Expeditions.Count == 0) FrostUi.BodyText(Loc.T("dispatch.777", "No expedition was scheduled for this day."));
        FrostUi.SecondaryText(Loc.T("v16.pool", "LP spent today: {0}.  Pool: {1} → {2}{3}.", outcome.PointsSpent, poolBefore[index], poolBefore[index] - outcome.PointsSpent, 
                outcome.PointsArrived > 0 ? Loc.T("v16.arrived", " (+{0} arrived for the next day)", outcome.PointsArrived) : ""));
        if (daysRun < CedarV16.Days)
        {
            FrostUi.Section(Loc.T("dispatch.781", "Still to run"));
            ScheduleTable(schedule, daysRun, -1);
        }
    }

    private void DrawFinal()
    {
        BigNumber(finalRescued.ToString(), Loc.T("dispatch.782", "people rescued over three days"), FrostUi.Rescued);
        FrostUi.BodyText(finalScout
            ? Loc.T("v16.scouted", "Final decision: scout Cliff Pass first (1 LP), then the dispatcher's 10-point schedule. Plan {letter} was recorded but not run.", CedarV16Deck.LetterName(finalLetter))
            : Loc.T("v16.unscouted", "Final decision: no scouting; Plan {letter} ran as printed.", CedarV16Deck.LetterName(finalLetter)));
        FrostUi.Section(Loc.T("dispatch.787", "Schedule that ran"));
        ScheduleTable(schedule, 0, -1);
        if (!string.IsNullOrEmpty(logPath))
            FrostUi.SecondaryText(Loc.T("dispatch.788", "Event log written (mode, trial, plan letters, anonymous player-slot votes and confidence, the support message, the final decision, schedule and rescues; no names or free text): ") + logPath);
        else
            FrostUi.SecondaryText(Loc.T("dispatch.789", "Nothing from this run was saved."));
    }

    // =================================================================== footer (fixed)

    private void DrawFooter()
    {
        int left = SecondsLeft;
        switch (step)
        {
            case Step.Setup:
                if (FrostUi.Button(Loc.T("navigate.790", "Start the team briefing"), FrostUi.Kind.Primary)) BeginTrial();
                if (FrostUi.Button(Loc.T("panel.277", "Back to main menu"), FrostUi.Kind.Quiet, minHeight: FrostUi.SmallControlHeight)) GameModes.ReturnToMenu();
                break;
            case Step.Brief:
                if (!budgetChecked)
                {
                    if (FrostUi.Button(Loc.T("navigate.791", "Check answers"), FrostUi.Kind.Primary, briefAnswer1 >= 0 && briefAnswer2 >= 0,
                            Loc.T("navigate.792", "Answer both budget questions at the end of the briefing.")))
                        AnswerBudget(briefAnswer1, briefAnswer2);
                }
                else if (FrostUi.Button(Loc.T("navigate.793", "Begin private observations"), FrostUi.Kind.Primary)) FinishBrief();
                break;
            case Step.Observation:
                if (FrostUi.Button(Loc.T("navigate.794", "Continue to my private vote"), FrostUi.Kind.Primary)) FinishObservation();
                break;
            case Step.Vote:
                VoteSummary();
                if (FrostUi.Button(Loc.T("navigate.795", "Submit my private vote"), FrostUi.Kind.Primary, draft.Complete,
                        draft.Letter < 0 && draft.Scout == null ? Loc.T("navigate.796", "Answer Decision 1 and Decision 2 to submit.") :
                        draft.Letter < 0 ? Loc.T("navigate.797", "Missing: Decision 1, the plan choice.") : Loc.T("navigate.798", "Missing: Decision 2, the scouting answer.")))
                    SubmitVote();
                break;
            case Step.Tentative:
                Timer(left, false);
                if (FrostUi.Button(condition == 1 ? Loc.T("navigate.800", "Show the team recap") : Loc.T("navigate.801", "Show the support message"), FrostUi.Kind.Primary, left == 0,
                        Loc.T("navigate.802", "Available when the discussion time ends."))) ShowSupport();
                break;
            case Step.Support:
                Timer(left, true);
                if (FrostUi.Button(Loc.T("navigate.804", "Continue to discussion"), FrostUi.Kind.Primary, left == 0, Loc.T("navigate.805", "Available when the reading time ends."))) FinishSupport();
                break;
            case Step.Discuss:
                Timer(left, false);
                if (FrostUi.Button(Loc.T("navigate.806", "Start second private votes"), FrostUi.Kind.Primary, left == 0, Loc.T("navigate.802", "Available when the discussion time ends.")))
                    StartSecondVotes();
                break;
            case Step.Captain:
                FrostUi.Status(Consequence(captainScout, captainLetter), FrostUi.Tone.Action);
                if (FrostUi.Button(Loc.T("navigate.807", "Review the consequences"), FrostUi.Kind.Primary, captainLetter >= 0)) ReviewConsequences();
                break;
            case Step.Confirm:
                if (FrostUi.Button(committed ? Loc.T("navigate.808", "Committed") : Loc.T("navigate.809", "Commit the final decision"), FrostUi.Kind.Primary, !committed)) Commit();
                if (!committed && FrostUi.Button(Loc.T("v16.back", "Back"), FrostUi.Kind.Quiet, minHeight: FrostUi.SmallControlHeight)) BackToCaptain();
                break;
            case Step.Schedule:
                if (FrostUi.Button(Loc.T("navigate.810", "Run Day 1"), FrostUi.Kind.Primary)) RunNextDay();
                break;
            case Step.Day:
                if (daysRun < CedarV16.Days)
                {
                    if (FrostUi.Button(Loc.T("v16.nextDay", "Continue to Day {0}", daysRun + 1), FrostUi.Kind.Primary)) RunNextDay();
                }
                else if (FrostUi.Button(Loc.T("navigate.812", "See the final result"), FrostUi.Kind.Primary)) ShowFinal();
                break;
            case Step.Final:
                if (FrostUi.Button(Loc.T("panel.286", "Return to main menu"), FrostUi.Kind.Primary)) GameModes.ReturnToMenu();
                break;
        }
    }

    private void VoteSummary()
    {
        float s = Scale;
        Rect row = GUILayoutUtility.GetRect(1f, 42f * s, GUILayout.ExpandWidth(true));
        float half = (row.width - FrostUi.Gap) * .5f;
        SummaryCell(new Rect(row.x, row.y, half, row.height), Loc.T("navigate.813", "Decision 1 · plan"), draft.Letter >= 0 ? Loc.T("alternate.670", "Plan {0}", CedarV16Deck.LetterName(draft.Letter)) : Loc.T("v16.notChosen", "Not chosen"), draft.Letter < 0);
        SummaryCell(new Rect(row.x + half + FrostUi.Gap, row.y, half, row.height), Loc.T("navigate.815", "Decision 2 · scouting"),
            draft.Scout == null ? Loc.T("v16.notAnswered", "Not answered") : draft.Scout.Value ? Loc.T("budget.723", "Yes, scout") : Loc.T("budget.724", "No, skip"), draft.Scout == null);
        GUILayout.Space(FrostUi.Gap);
    }

    private static void SummaryCell(Rect rect, string label, string value, bool missing = false)
    {
        FrostUi.Fill(rect, FrostUi.SurfaceSunken);
        FrostUi.Fill(new Rect(rect.x, rect.y, Mathf.Max(3f, 3f * Scale), rect.height), missing ? FrostUi.Oxide : FrostUi.Amber);
        float s = Scale;
        FrostUi.Text(new Rect(rect.x + 10f * s, rect.y + 4f * s, rect.width - 14f * s, 16f * s), label.ToUpperInvariant(), FrostUi.Caption);
        FrostUi.Text(new Rect(rect.x + 10f * s, rect.y + 19f * s, rect.width - 14f * s, 22f * s),
            value, FrostUi.BodyStrong, missing ? FrostUi.Oxide : FrostUi.Enamel);
    }

    private static void Timer(int left, bool reading)
    {
        if (left <= 0) return;
        string clock = left / 60 + ":" + (left % 60).ToString("00");
        FrostUi.Status(reading ? Loc.T("v16.toRead", "{0} to read", clock) : Loc.T("v16.toDiscuss", "{0} to discuss", clock), FrostUi.Tone.Info);
    }

    // =================================================================== pieces

    private void DecisionSummary(int letter, bool scout, string label)
    {
        float s = Scale;
        FrostUi.Label(label.ToUpperInvariant(), FrostUi.Caption);
        GUILayout.Space(4f * s);
        Rect row = GUILayoutUtility.GetRect(1f, 42f * s, GUILayout.ExpandWidth(true));
        float half = (row.width - FrostUi.Gap) * .5f;
        SummaryCell(new Rect(row.x, row.y, half, row.height), Loc.T("v16.plan", "Plan"), Loc.T("alternate.670", "Plan {0}", CedarV16Deck.LetterName(letter)));
        SummaryCell(new Rect(row.x + half + FrostUi.Gap, row.y, half, row.height), Loc.T("briefing.688", "Scouting"), scout ? Loc.T("navigate.819", "Scout (1 LP)") : Loc.T("navigate.820", "Skip"));
        GUILayout.Space(FrostUi.Gap);
    }

    private string TallyCounts(CedarV16Tally tally)
    {
        var parts = new List<string>();
        for (int i = 0; i < tally.LetterCounts.Length; i++) parts.Add(Loc.T("v16.count", "Plan {0}: {1}", CedarV16Deck.LetterName(i), tally.LetterCounts[i]));
        string line = Loc.T("v16.tally", "Votes — {votes}.  Scouting: {yes} yes, {no} no.", Loc.Joined(parts), tally.ScoutYes, tally.ScoutNo);
        if (tally.CardTieBroken) line += Loc.T("navigate.825", " Plan tie decided by the larger total confidence (then by letter order).");
        if (tally.ScoutTieBroken) line += Loc.T("navigate.826", " Scouting tie decided by the larger total confidence.");
        return line;
    }

    // kept for the self-test's report line
    private string TallyLine(CedarV16Tally tally) =>
        "Tentative choice: Plan " + CedarV16Deck.LetterName(tally.Letter) + ". Scouting: " + (tally.Scout ? "verify (1 point)." : "skip.");

    private static void BigNumber(string value, string label, Color color)
    {
        float s = Scale;
        var big = new GUIStyle(FrostUi.Number) { fontSize = Mathf.RoundToInt(40f * s) };
        Rect row = GUILayoutUtility.GetRect(1f, 48f * s, GUILayout.ExpandWidth(true));
        float w = big.CalcSize(new GUIContent(value)).x + 10f * s;
        FrostUi.Text(new Rect(row.x, row.y, w, row.height), value, big, color);
        FrostUi.Text(new Rect(row.x + w, row.y + 14f * s, row.width - w, 24f * s), label, FrostUi.BodyStrong);
        GUILayout.Space(4f * s);
    }

    private static void SupportMessage(string text)
    {
        float pad = 16f * Scale;
        float height = FrostUi.Height(text ?? "", FrostUi.Body, FrostUi.ContentWidth - 2 * pad - 4f) + 2 * pad;
        Rect box = GUILayoutUtility.GetRect(1f, height, GUILayout.ExpandWidth(true));
        FrostUi.Fill(box, FrostUi.SurfaceRaised);
        FrostUi.Border(box, FrostUi.Line);
        FrostUi.Fill(new Rect(box.x, box.y, Mathf.Max(3f, 4f * Scale), box.height), FrostUi.Amber);
        FrostUi.Text(new Rect(box.x + pad + 4f, box.y + pad, box.width - 2 * pad - 4f, box.height - 2 * pad), text ?? "", FrostUi.Body);
        GUILayout.Space(FrostUi.Gap);
    }

    /// <summary>
    /// One plan card: header (Plan X, LP used), then aligned Day | Destination(s) | LP rows, then the
    /// dispatcher's estimate. Chosen = amber edge with a check and a label; previewing = map badge.
    /// Returns true when the card is clicked (preview).
    /// </summary>
    private bool PlanCard(int letter, bool chosen, bool previewing, string chosenLabel = null)
    {
        chosenLabel ??= Loc.T("navigate.830", "Your choice");
        CedarV16Card card = deck.Card(letter);
        return DrawScheduleCard(Loc.T("alternate.670", "Plan {0}", CedarV16Deck.LetterName(letter)), Loc.T("v16.used", "{0} of {1} LP", card.PointsUsed, CedarV16.BudgetWithoutScouting),
            card.Days, 0, CedarV16.EstimateText(card), chosen ? chosenLabel : null, previewing, true);
    }

    private void ScheduleTable(Leg[][] days, int fromDay, int highlight) =>
        DrawScheduleCard(null, CedarV16.TotalPoints(days) + " LP", days, fromDay, null, null, false, false);

    private static string DayName(int day) => Loc.T("v16.day", "Day {0}", day + 1);

    private static bool DrawScheduleCard(string title, string total, Leg[][] days, int fromDay, string estimate, string chosenLabel,
        bool previewing, bool clickable)
    {
        float s = Scale, pad = 14f * s;
        float width = FrostUi.ContentWidth;
        float dayW = 52f * s;
        for (int d = fromDay; d < days.Length; d++) dayW = Mathf.Max(dayW, FrostUi.Measure(DayName(d), FrostUi.BodyStrong).x + 18f * s);
        float lpW = 40f * s, destW = Mathf.Max(60f, width - 2 * pad - dayW - lpW - 8f * s);
        float headerH = title != null ? 30f * s : 0f, colH = 20f * s;
        float h = pad + headerH + colH;
        var rows = new List<(string day, string[] names, string[] lps, float height)>();
        for (int d = fromDay; d < days.Length; d++)
        {
            Leg[] legs = days[d];
            string[] names = legs.Length == 0 ? new[] { Loc.T("navigate.831", "No expedition") } : legs.Select(l => CedarV16.SiteName(l.Target)).ToArray();
            string[] lps = legs.Length == 0 ? new[] { "—" } : legs.Select(l => l.Points.ToString()).ToArray();
            float rh = names.Sum(n => FrostUi.Height(n, FrostUi.Body, destW) + 2f * s) + 6f * s;
            rows.Add((DayName(d), names, lps, rh));
            h += rh;
        }
        float estH = estimate != null ? FrostUi.Height(estimate, FrostUi.Secondary, width - 2 * pad) + 8f * s : 0f;
        h += estH + pad * .6f;
        Rect box = GUILayoutUtility.GetRect(1f, h, GUILayout.ExpandWidth(true));
        bool clicked = clickable && GUI.Button(box, GUIContent.none, GUIStyle.none);
        if (Event.current.type == EventType.Repaint)
        {
            bool hover = clickable && box.Contains(Event.current.mousePosition);
            bool chosen = chosenLabel != null;
            FrostUi.Fill(box, chosen ? FrostUi.SurfaceSelected : hover ? FrostUi.SurfaceHover : FrostUi.SurfaceRaised);
            FrostUi.Border(box, chosen ? FrostUi.Amber : FrostUi.Line, chosen ? Mathf.Max(1.5f, 2f * s) : 1f);
            float x = box.x + pad, y = box.y + pad * .8f;
            if (title != null)
            {
                var head = new GUIStyle(FrostUi.Heading) { fontSize = Mathf.RoundToInt(20f * s) };
                FrostUi.Text(new Rect(x, y, 140f * s, 26f * s), title, head, chosen ? FrostUi.Amber : FrostUi.Enamel);
                float tagX = box.xMax - pad;
                if (chosen)
                {
                    float w = FrostUi.Caption.CalcSize(new GUIContent(chosenLabel.ToUpperInvariant())).x + 30f * s;
                    Rect tag = new(tagX - w, y + 2f * s, w, 20f * s);
                    FrostUi.Fill(tag, FrostUi.Amber);
                    FrostUi.Check(new Rect(tag.x + 5f * s, tag.y + 3f * s, 14f * s, 14f * s), FrostUiTheme.Coal);
                    FrostUi.Text(new Rect(tag.x + 22f * s, tag.y + 3f * s, w, 16f * s), chosenLabel.ToUpperInvariant(), FrostUi.Caption, FrostUiTheme.Coal);
                    tagX = tag.x - 6f * s;
                }
                if (previewing)
                {
                    float w = FrostUi.Caption.CalcSize(new GUIContent(Loc.T("navigate.833", "ON MAP"))).x + 14f * s;
                    Rect tag = new(tagX - w, y + 2f * s, w, 20f * s);
                    FrostUi.Border(tag, FrostUi.Frost);
                    FrostUi.Text(new Rect(tag.x + 7f * s, tag.y + 3f * s, w, 16f * s), Loc.T("navigate.833", "ON MAP"), FrostUi.Caption, FrostUi.Enamel);
                    tagX = tag.x - 6f * s;
                }
                FrostUi.Text(new Rect(x + 96f * s, y + 5f * s, Mathf.Max(0f, tagX - x - 96f * s), 20f * s), total, FrostUi.BodyStrong, FrostUi.Frost);
                y += headerH;
            }
            FrostUi.Text(new Rect(x, y, dayW, colH), Loc.T("navigate.834", "DAY"), FrostUi.Caption);
            FrostUi.Text(new Rect(x + dayW, y, destW, colH), Loc.T("navigate.835", "DESTINATION(S)"), FrostUi.Caption);
            var right = new GUIStyle(FrostUi.Caption) { alignment = TextAnchor.UpperRight };
            FrostUi.Text(new Rect(box.xMax - pad - lpW, y, lpW, colH), Loc.T("navigate.836", "LP"), right);
            y += colH;
            var lpStyle = new GUIStyle(FrostUi.BodyStrong) { alignment = TextAnchor.UpperRight };
            for (int r = 0; r < rows.Count; r++)
            {
                var row = rows[r];
                FrostUi.Fill(new Rect(x, y, box.width - 2 * pad, 1f), FrostUi.Line);
                int d = fromDay + r;
                Color dayColor = d == 0 ? DayOneColor : d == 1 ? DayTwoColor : DayThreeColor;
                FrostUi.Fill(new Rect(x, y + 6f * s, Mathf.Max(3f, 3f * s), row.height - 10f * s), dayColor);
                FrostUi.Text(new Rect(x + 8f * s, y + 4f * s, dayW, 20f * s), row.day, FrostUi.BodyStrong);
                float ly = y + 4f * s;
                for (int i = 0; i < row.names.Length; i++)
                {
                    float nh = FrostUi.Height(row.names[i], FrostUi.Body, destW);
                    FrostUi.Text(new Rect(x + dayW, ly, destW, nh + 2), row.names[i], FrostUi.Body);
                    FrostUi.Text(new Rect(box.xMax - pad - lpW, ly, lpW, 20f * s), row.lps[i], lpStyle);
                    ly += nh + 2f * s;
                }
                y += row.height;
            }
            if (estimate != null)
            {
                FrostUi.Fill(new Rect(x, y, box.width - 2 * pad, 1f), FrostUi.Line);
                FrostUi.Text(new Rect(x, y + 6f * s, box.width - 2 * pad, estH), estimate, FrostUi.Secondary);
            }
        }
        GUILayout.Space(FrostUi.Gap);
        return clicked;
    }

    private void DestroyTextures()
    {
    }

    // =================================================================== map

    private bool mapHeld, mapDragging;
    private Vector2 mapPress, mapLast;

    private void HandleMapPointer()
    {
        int control = GUIUtility.GetControlID(FocusType.Passive);
        Event input = Event.current;
        Vector2 pointer = input.mousePosition;
        if (!mapHeld && GUIUtility.hotControl == control) GUIUtility.hotControl = 0;
        switch (input.GetTypeForControl(control))
        {
            case EventType.MouseDown when input.button == 0 && GUIUtility.hotControl == 0 && MapVisible &&
                                          MapRect.Contains(pointer) && !OverMapControls(pointer):
                GUIUtility.hotControl = control;
                mapHeld = true;
                mapDragging = false;
                mapPress = mapLast = pointer;
                input.Use();
                break;
            case EventType.MouseDrag when GUIUtility.hotControl == control:
                mapDragging |= (pointer - mapPress).sqrMagnitude >= 36f;
                if (mapDragging)
                {
                    Vector2 delta = pointer - mapLast;
                    GetMapCamera()?.PanByScreenDelta(new Vector2(delta.x, -delta.y));
                    mapLast = pointer;
                }
                input.Use();
                break;
            case EventType.MouseUp when input.button == 0 && GUIUtility.hotControl == control:
                GUIUtility.hotControl = 0;
                mapHeld = mapDragging = false;
                input.Use();
                break;
        }
    }

    /// <summary>The schedule shown on the map for the current step (plan being previewed, or the one running).</summary>
    private Leg[][] MapSchedule(out string label, out int fromDay)
    {
        label = null;
        fromDay = 0;
        switch (step)
        {
            case Step.Schedule:
            case Step.Day:
            case Step.Final:
                label = step == Step.Day
                    ? Loc.T("v16.runningFrom", "Running: {0} · day {1} onward", ScheduleName, daysRun)
                    : Loc.T("v16.running", "Running: {0}", ScheduleName);
                fromDay = step == Step.Day ? Mathf.Max(0, daysRun - 1) : 0;
                return schedule;
            case Step.Confirm when captainScout:
                return null;
            case Step.Confirm:
                label = Loc.T("v16.finalChoice", "Plan {0} (final choice)", CedarV16Deck.LetterName(captainLetter));
                return deck.Card(captainLetter).Days;
        }
        if (deck == null) return null;
        int letter = inspectLetter;
        if (letter < 0 && step == Step.Vote && draft != null && draft.Letter >= 0) letter = draft.Letter;
        else if (letter < 0 && step == Step.Captain && captainLetter >= 0) letter = captainLetter;
        else if (letter < 0 && step == Step.Tentative && tally1 != null) letter = tally1.Letter;
        if (letter < 0 || letter >= deck.Count) return null;
        label = Loc.T("v16.previewing", "Previewing Plan {0}", CedarV16Deck.LetterName(letter));
        return deck.Card(letter).Days;
    }

    private readonly Dictionary<string, List<Vector3>> trails = new Dictionary<string, List<Vector3>>();

    private void DrawRoutes()
    {
        if (!MapVisible || !(Camera.main is Camera camera)) return;
        Leg[][] days = MapSchedule(out string label, out int fromDay);
        if (days == null) return;
        Rect board = MapRect;
        if (board.width <= 0 || board.height <= 0) return;
        float s = Scale;
        if (Event.current.type == EventType.Repaint)
        {
            GUI.BeginGroup(board);
            for (int day = fromDay; day < days.Length; day++)
            {
                Color color = day == 0 ? DayOneColor : day == 1 ? DayTwoColor : DayThreeColor;
                float offset = (day - 1) * 3.4f * s;
                foreach (Leg leg in days[day])
                    foreach (NodeSpec node in scenario.Spec.PathFromCamp(leg.Target))
                    {
                        List<Vector3> points = Trail(node.Id, node.ParentId);
                        for (int i = 1; i < points.Count; i++)
                        {
                            Vector2 a = ToBoard(camera, points[i - 1], board), b = ToBoard(camera, points[i], board), d = b - a;
                            if (d.sqrMagnitude < .01f) continue;
                            Vector2 normal = new Vector2(-d.y, d.x).normalized * offset;
                            FrostUi.LineSegment(a + normal, b + normal, FrostUiTheme.Coal, 6.2f * s);
                            FrostUi.LineSegment(a + normal, b + normal, color, 4.4f * s);
                        }
                    }
            }
            // day tags on solid chips, stacked so two tags on one site never overlap
            var placed = new List<Rect> { FrostUi.ZoomRect(MapRect), new Rect(0, 0, board.width * .7f, 40f * s) };
            for (int i = 0; i < placed.Count; i++) placed[i] = new Rect(placed[i].x - (i == 0 ? board.x : 0), placed[i].y - (i == 0 ? board.y : 0), placed[i].width, placed[i].height);
            for (int day = fromDay; day < days.Length; day++)
            {
                Color color = day == 0 ? DayOneColor : day == 1 ? DayTwoColor : DayThreeColor;
                foreach (Leg leg in days[day])
                {
                    if (!scenario.TryGetSceneNode(leg.Target, out RescueNode target)) continue;
                    string tag = Loc.T("v16.tag", "Day {0} · {1} LP", day + 1, leg.Points);
                    Vector2 p = ToBoard(camera, target.transform.position, board);
                    Vector2 size = FrostUi.Caption.CalcSize(new GUIContent(tag)) + new Vector2(16f * s, 8f * s);
                    Vector2 spot = new(p.x + 10f * s, p.y - 12f * s);
                    // nudge down (then up) until the tag clears every tag and panel already placed
                    for (int tries = 0; tries < 8 && placed.Exists(r => r.Overlaps(new Rect(spot, size))); tries++)
                        spot.y = p.y - 12f * s + ((tries / 2) + 1) * (size.y + 3f * s) * (tries % 2 == 0 ? 1 : -1);
                    placed.Add(FrostUi.Chip(spot, tag, color));
                }
            }
            GUI.EndGroup();
        }
        // legend: what the lines are, top-left of the map (the zoom group is top-right)
        Vector2 at = new(board.x + 10f * s, board.y + 10f * s);
        Rect chip = FrostUi.Chip(at, label, FrostUi.Frost, FrostUi.BodyStrong);
        float x = chip.xMax + 6f * s;
        for (int day = fromDay; day < days.Length; day++)
        {
            Color color = day == 0 ? DayOneColor : day == 1 ? DayTwoColor : DayThreeColor;
            x = FrostUi.Chip(new Vector2(x, at.y), Loc.T("v16.day", "Day {0}", day + 1), color).xMax + 4f * s;
        }
    }

    private List<Vector3> Trail(string id, string parentId)
    {
        if (trails.TryGetValue(id, out List<Vector3> points)) return points;
        points = new List<Vector3>();
        trails.Add(id, points);
        if (!scenario.TryGetSceneNode(id, out RescueNode target)) return points;
        string suffix = (parentId + "_" + id).Replace(" ", "_").Replace("'", "");
        GameObject trail = GameObject.Find("Trail_" + suffix) ?? GameObject.Find("T_" + suffix);
        if (trail != null)
            foreach (LineRenderer renderer in trail.GetComponentsInChildren<LineRenderer>())
                for (int i = 0; i < renderer.positionCount; i++)
                {
                    Vector3 p = renderer.GetPosition(i);
                    points.Add(renderer.useWorldSpace ? p : renderer.transform.TransformPoint(p));
                }
        if (points.Count >= 2) return points;
        points.Clear();
        Transform from = parentId == ScenarioSpec.CampId ? GameObject.Find("N00_Camp")?.transform :
            scenario.TryGetSceneNode(parentId, out RescueNode parent) ? parent.transform : null;
        if (from != null)
        {
            points.Add(from.position);
            points.Add(target.transform.position);
        }
        return points;
    }

    private static Vector2 ToBoard(Camera camera, Vector3 point, Rect board)
    {
        Vector3 projected = camera.WorldToScreenPoint(point);
        return new Vector2(projected.x - board.x, Screen.height - projected.y - board.y);
    }
}
