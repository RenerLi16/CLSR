using System.Collections.Generic;
using System.Linq;
using CLSR.Simulation;
using UnityEngine;

// The standard flow's side panel (setup, observation, private forms, support message, results),
// drawn with the shared FrostUi kit: a fixed header (task and day/pool), a vertically scrolling
// body, and a fixed footer that always holds the step's primary action. The map keeps the rest
// of the window. Private hand-offs use the shared opaque hand-off screen.
public sealed partial class ReviewStudyFlow
{
    private float panelHeaderHeight = 60f, panelFooterHeight = 52f;
    private readonly HashSet<string> skippedAnswers = new();

    /// <summary>Usable map area beside the standard panel.</summary>
    private Rect PanelMapRect => Rect.MinMaxRect(PanelWidth + FrostUi.Pad * .5f, FrostUi.Pad, Screen.width - FrostUi.Pad, Screen.height - FrostUi.Pad);

    private void DrawPanelScreen()
    {
        float p = FrostUi.Pad, g = FrostUi.Gap;
        Rect panel = new(p, p, PanelWidth - p, Screen.height - 2 * p);
        FrostUi.Panel(panel);
        float x = panel.x + p, w = panel.width - 2 * p;

        FrostUi.Column(w);
        GUILayout.BeginArea(new Rect(x, panel.y + p, w, panel.height));
        GUILayout.BeginVertical(GUILayout.Width(w));
        DrawPanelHeader();
        GUILayout.EndVertical();
        if (Event.current.type == EventType.Repaint) panelHeaderHeight = GUILayoutUtility.GetLastRect().height;
        GUILayout.EndArea();

        Rect footer = new(x, panel.yMax - p - panelFooterHeight, w, panelFooterHeight + 2);
        Rect body = Rect.MinMaxRect(x, panel.y + p + panelHeaderHeight + g * .5f, x + w + 6f, footer.y - g);
        if (body.height > 20f)
        {
            GUILayout.BeginArea(body);
            scroll = GUILayout.BeginScrollView(scroll, false, false, GUIStyle.none, GUI.skin.verticalScrollbar, GUIStyle.none);
            FrostUi.Column(w - 14f);
            GUILayout.BeginVertical(GUILayout.Width(w - 14f));
            DrawPhaseContent();
            GUILayout.EndVertical();
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        FrostUi.Column(w);
        GUILayout.BeginArea(new Rect(footer.x, footer.y, footer.width, Mathf.Max(footer.height, panel.height * .5f)));
        GUILayout.BeginVertical(GUILayout.Width(w));
        if (!string.IsNullOrEmpty(error)) FrostUi.Status(error, FrostUi.Tone.Warning);
        DrawPhaseActions();
        GUILayout.EndVertical();
        if (Event.current.type == EventType.Repaint) panelFooterHeight = Mathf.Max(8f, GUILayoutUtility.GetLastRect().height);
        GUILayout.EndArea();
        if (Event.current.type == EventType.Repaint)
            FrostUi.Fill(new Rect(x, footer.y - g * .5f, w, 1f), FrostUi.Line);

        FrostUi.ZoomGroup(PanelMapRect, GetMapCamera());
    }

    private string ModeTitle => (session != null ? session.Mode : GameModes.Current == GameMode.None ? GameMode.FullGame : GameModes.Current)
        is GameMode mode ? GameModes.Title(mode) : "";

    private void DrawPanelHeader()
    {
        GUILayout.Label("CASCADE LAB · " + ModeTitle.ToUpperInvariant(), FrostUi.Caption);
        if (phase == Phase.Setup || phase == Phase.Complete || session == null)
        {
            GUILayout.Space(2);
            return;
        }
        GUILayout.Space(4f * FrostUi.S);
        GUILayout.Label(ScenarioProgressText, FrostUi.Secondary);
        if (phase != Phase.Result && phase != Phase.PostOutcome && phase != Phase.Reasoning &&
            phase != Phase.ScenarioResult && phase != Phase.PracticeResult)
            GUILayout.Label(SharedRounds
                ? $"Round {game.CurrentDay} of {game.TotalDays}   ·   Balance {RoutePricingText(game.LogisticsRemaining)}"
                : $"Day {game.CurrentDay} of {game.TotalDays}   ·   Scenario pool {game.LogisticsRemaining} LP", FrostUi.BodyStrong);
    }

    private void DrawPhaseContent()
    {
        switch (phase)
        {
            case Phase.Setup:
                Heading(ModeTitle + " setup");
                Label("Three players work together to rescue as many people as possible. This walkthrough uses one practice dispatch, " +
                    "then six rounds on one scored map, Cedar Valley. Each round the team submits one joint plan.");
                FrostUi.Section("Preview condition");
                FrostUi.SecondaryText("Select a preview condition, or use Random. It stays the same for all six rounds.");
                for (int i = 0; i < Conditions.Length; i++)
                    if (FrostUi.Option(Conditions[i], chosenCondition == i)) chosenCondition = i;
                FrostUi.Section("Researcher options");
                skipTimers = FrostUi.Checkbox("Skip countdowns for reviewer walkthrough", skipTimers);
                if (LocalBackendAvailable)
                    useMockBackend = FrostUi.Checkbox("Use local mock backend", useMockBackend);
                if (LocalLogAvailable)
                    writeLog = FrostUi.Checkbox("Write local event log (no answers or names)", writeLog);
                GUILayout.Space(FrostUi.Gap);
                FrostUi.SecondaryText("Demonstration only. Use fictional answers. No live AI or saved responses.");
                break;
            case Phase.Observe when SharedRounds:
                Heading("1. Observe the map");
                Label($"Round {game.CurrentDay} of {game.TotalDays}. The team shares one balance: 4 points in round 1 and 2 more at the start of each later round; unspent points carry over. " +
                    "A plan may send teams to any number of destinations. Each site on a route costs its listed points the first time any team reaches it; " +
                    "shared trail in one plan is paid once, and trail already reached is free. Reaching a junction reveals a separate survivor total for each next branch.");
                FrostUi.Section("Latest dispatch");
                Label(Summary());
                FrostUi.Section("Branch reports");
                Label(PublicBranches());
                break;
            case Phase.Observe:
                Heading("1. Observe the map");
                Label("Spend from a shared scenario pool; unused logistics points carry forward. A storage camp pays once, the next day. Reaching a junction reveals a separate survivor total for each next branch, but not its exact locations or difficulty. " + (scenario.Spec.CumulativeCosts ? "Each site deducts its DIFF from the points that team still carries." : "DIFF is the minimum points to pass."));
                FrostUi.Section("Latest dispatch");
                Label(Summary());
                FrostUi.Section("Branch reports");
                Label(PublicBranches());
                break;
            case Phase.TelescopeSelect:
                DrawTelescopeSelect();
                break;
            case Phase.Initial:
                TaskHeading("2. Private judgment");
                Choice("branch", "Which branch of the trail network do you think your team should prioritize right now?",
                    BranchChoices().Append("Not sure").ToArray());
                Question(SharedRounds ? "Which destinations would you send teams to this round?" :
                    "What rescue deployment plan would you propose for today?");
                if (SharedRounds) DrawSharedPrivatePlan();
                else DrawPlan();
                Choice("confidence", "How confident are you that your proposed deployment plan is a good choice?",
                    new[] { "Very low", "Low", "Moderate", "High", "Very high" });
                Choice("reason", "Which consideration most influenced your proposal?", Reasons);
                Written("explanation", "Briefly explain why you chose this deployment plan.", 600);
                break;
            case Phase.WaitForSupport:
                Heading("4. Decision pause");
                FrostUi.Status("Waiting for the local mock backend…", FrostUi.Tone.Info);
                break;
            case Phase.Intervention:
                Heading("4. Decision pause");
                GUILayout.Label(interventionLabel.ToUpperInvariant(), FrostUi.Caption);
                GUILayout.Space(4f * FrostUi.S);
                SupportMessage(message);
                break;
            case Phase.PreOutcome:
                TaskHeading("Before the outcome");
                FrostUi.Status("Final plan: " + Describe(finalPlan), FrostUi.Tone.Action);
                DrawPreOutcome();
                break;
            case Phase.PostOutcome:
                TaskHeading("After the outcome");
                DrawPostOutcome();
                break;
            case Phase.BranchReport:
                Heading("New intelligence report");
                foreach (string report in scenario.PendingBranchReportMessages())
                    FrostUi.Status(report, FrostUi.Tone.Action);
                Label(SharedRounds
                    ? "These revise the estimated original number of people on a branch. Rescues already made and survivor locations do not change."
                    : "These are revised estimates. Use the updated board when planning the next dispatch.");
                break;
            case Phase.Reasoning:
                TaskHeading("Scenario reasoning");
                for (int i = 0; i < Reasoning.Length; i++)
                    Written("reasoning" + i, Reasoning[i], 1000);
                break;
            case Phase.ScenarioResult:
                Heading("Scenario complete");
                ScoreLine(session.Scores.Last());
                break;
            case Phase.Complete:
                Heading("Walkthrough complete");
                foreach (string score in session.Scores) ScoreLine(score);
                if (session.WriteLog && writtenLogPath == null)
                {
                    LogEvent("session_complete");
                    writtenLogPath = WriteEventLog() ?? "";
                }
                Label("No responses were saved. Mock requests, if enabled, stayed on this computer.");
                if (!string.IsNullOrEmpty(writtenLogPath))
                    FrostUi.SecondaryText("Event log (phases, timing, plans, outcomes and displayed messages; no answers): " + writtenLogPath);
                break;
        }
    }

    /// <summary>The fixed footer: the step's next action, always reachable without scrolling.</summary>
    private void DrawPhaseActions()
    {
        switch (phase)
        {
            case Phase.Setup:
                if (FrostUi.Button("Start practice", FrostUi.Kind.Primary)) StartPracticeSession(LocalBackendAvailable);
                if (FrostUi.Button("Back to main menu", FrostUi.Kind.Quiet, minHeight: FrostUi.SmallControlHeight)) GameModes.ReturnToMenu();
                break;
            case Phase.Observe:
                if (FrostUi.Button("Start private judgments", FrostUi.Kind.Primary)) StartPrivateJudgments();
                break;
            case Phase.TelescopeSelect:
                DrawTelescopeSelectAction();
                break;
            case Phase.Initial:
                if (FrostUi.Button("Finish private judgment", FrostUi.Kind.Primary)) FinishInitialJudgment();
                break;
            case Phase.WaitForSupport:
                FrostUi.Button("Continue to further discussion", FrostUi.Kind.Primary, false, "Waiting for the support message.");
                break;
            case Phase.Intervention:
                int remaining = Mathf.Max(0, Mathf.CeilToInt(phaseEnds - Time.unscaledTime));
                if (FrostUi.Button("Continue to further discussion", FrostUi.Kind.Primary, remaining == 0,
                        $"{remaining} seconds remaining — available when the reading time ends."))
                    ContinueAfterIntervention();
                break;
            case Phase.PreOutcome:
                if (FrostUi.Button("Finish private ratings", FrostUi.Kind.Primary)) FinishPreOutcome();
                break;
            case Phase.PostOutcome:
                if (FrostUi.Button("Finish individual evaluation", FrostUi.Kind.Primary)) FinishPostOutcome();
                break;
            case Phase.BranchReport:
                if (FrostUi.Button("Acknowledge and update the board", FrostUi.Kind.Primary)) AcknowledgeBranchReport();
                break;
            case Phase.Reasoning:
                if (FrostUi.Button("Finish scenario reasoning", FrostUi.Kind.Primary)) FinishReasoning();
                break;
            case Phase.ScenarioResult:
                if (FrostUi.Button(ScenarioResultAction, FrostUi.Kind.Primary)) FinishScenarioResult();
                break;
            case Phase.Complete:
                if (FrostUi.Button("Return to main menu", FrostUi.Kind.Primary)) GameModes.ReturnToMenu();
                break;
        }
    }

    private static bool LocalBackendAvailable =>
        Application.isEditor || (Debug.isDebugBuild && Application.platform != RuntimePlatform.WebGLPlayer);

    /// <summary>The opaque pass-the-device screen for every private turn (telescope and forms).</summary>
    private void DrawHandoffScreen()
    {
        string purpose = IsTelescopeHandoff ? "Private telescope look and judgment" :
            form == Phase.Initial ? "Private judgment" : form == Phase.PreOutcome ? "Private ratings before the outcome" :
            form == Phase.PostOutcome ? "Private evaluation after the outcome" : "Private scenario reasoning";
        if (FrostUi.Handoff(player + 1, purpose, "Use fictional responses for this demo. You may skip any question."))
            Go(IsTelescopeHandoff ? Phase.TelescopeSelect : form);
    }

    // ------------------------------------------------------------------ pieces
    private void TaskHeading(string task)
    {
        GUILayout.Label(task.ToUpperInvariant(), FrostUi.Caption);
        GUILayout.Space(2f * FrostUi.S);
        GUILayout.Label($"Player {player + 1}", FrostUi.Heading);
        FrostUi.SecondaryText("Private: other players should not see this screen.");
    }

    private void Question(string text)
    {
        GUILayout.Space(FrostUi.Gap);
        GUILayout.Label(text, FrostUi.BodyStrong);
        GUILayout.Space(FrostUi.Gap * .75f);
    }

    private void SupportMessage(string text)
    {
        var content = new GUIContent(text ?? "");
        float pad = 16f * FrostUi.S;
        GUIStyle style = FrostUi.Body;
        float height = style.CalcHeight(content, FrostUi.ContentWidth - 2 * pad - 4f) + 2 * pad;
        Rect box = GUILayoutUtility.GetRect(1f, height, GUILayout.ExpandWidth(true));
        FrostUi.Fill(box, FrostUi.SurfaceRaised);
        FrostUi.Border(box, FrostUi.Line);
        FrostUi.Fill(new Rect(box.x, box.y, Mathf.Max(3f, 4f * FrostUi.S), box.height), FrostUi.Amber);
        FrostUi.Text(new Rect(box.x + pad + 4f, box.y + pad, box.width - 2 * pad - 4f, box.height - 2 * pad), text ?? "", style);
        GUILayout.Space(FrostUi.Gap);
    }

    private void ScoreLine(string score)
    {
        // "Cedar Valley: 3/21" -> lead with the rescue count
        int colon = score.LastIndexOf(':');
        string name = colon > 0 ? score.Substring(0, colon) : score;
        string value = colon > 0 ? score.Substring(colon + 1).Trim() : "";
        GUILayout.Label(name.ToUpperInvariant(), FrostUi.Caption);
        GUILayout.Label(value.Replace("/", " of ") + " rescued", new GUIStyle(FrostUi.Heading) { normal = { textColor = FrostUi.Rescued } });
        GUILayout.Space(FrostUi.Gap);
    }

    private static string RoutePricingText(int points) => CLSR.Simulation.RoutePricing.FormatPoints(points);

    private void Heading(string text) => FrostUi.HeadingText(text);
    private void Label(string text) => FrostUi.BodyText(text);
    private void Status(string text) => FrostUi.Status(text, FrostUi.Tone.Action);
    private bool Button(string text) => FrostUi.Button(text);

    // Optional single-choice question: every option is visible, including the explicit skip.
    private void Choice(string key, string question, string[] options)
    {
        Question(question);
        string current = Value(key);
        foreach (string option in options)
            if (FrostUi.Option(option, current == option))
            {
                answers[key] = option;
                skippedAnswers.Remove(key);
            }
        if (FrostUi.Option("Skip / no response", current == "" && skippedAnswers.Contains(key)))
        {
            answers[key] = "";
            skippedAnswers.Add(key);
        }
        GUILayout.Space(FrostUi.Gap);
    }

    private void Written(string key, string question, int limit)
    {
        Question(question);
        answers[key] = FrostUi.TextArea(key, Value(key), limit, 110f);
    }

    private void DrawPlan()
    {
        int used = draft.Sum(item => item.assignedGroups);
        int todayMax = Mathf.Min(game.DailyDeploymentCap, game.LogisticsRemaining);
        FrostUi.Status("Plan: " + Describe(draft), FrostUi.Tone.Action);
        FrostUi.SecondaryText($"{used}/{todayMax} points today; {draft.Count}/{game.MaxExpeditionsPerDay} expeditions.");
        var selection = NodeSelectionManager.Instance;
        string id = selection?.SelectedNode?.nodeId;
        FrostUi.BodyText("Destination: " + (id ?? "Click a node on the map, or choose from the list"), id != null);
        if (FrostUi.Button(showDestinations ? "Hide destination list" : "Choose from list", FrostUi.Kind.Quiet, minHeight: FrostUi.SmallControlHeight))
            showDestinations = !showDestinations;
        if (showDestinations)
        {
            foreach (var node in scenario.CurrentScenario.nodes)
            {
                if (node.nodeId == "Camp" || !FrostUi.Option(node.nodeId, node.nodeId == id)) continue;
                if (scenario.TryGetSceneNode(node.nodeId, out var target) && selection != null &&
                    selection.SelectedNode != target) selection.SelectNode(target);
                showDestinations = false;
                return;
            }
        }
        if (id != null)
        {
            FrostUi.SecondaryText(PublicNodeText(id));
            var trip = draft.Find(item => item.targetNodeId == id);
            Rect row = GUILayoutUtility.GetRect(1f, FrostUi.ControlHeight, GUILayout.ExpandWidth(true));
            float half = (row.width - FrostUi.Gap) * .5f;
            if (FrostUi.ButtonAt(new Rect(row.x, row.y, half, row.height), "- Point", FrostUi.Kind.Secondary, trip != null) &&
                trip != null && --trip.assignedGroups == 0) draft.Remove(trip);
            if (FrostUi.ButtonAt(new Rect(row.x + half + FrostUi.Gap, row.y, half, row.height), "+ Point"))
            {
                if (used >= todayMax)
                    error = "No further points can be assigned today.";
                else if (trip == null && draft.Count >= game.MaxExpeditionsPerDay)
                    error = "Expedition limit reached.";
                else
                {
                    error = null;
                    if (trip == null)
                        draft.Add(new ExpeditionAssignment { targetNodeId = id, assignedGroups = 1 });
                    else trip.assignedGroups++;
                }
            }
            GUILayout.Space(FrostUi.Gap);
        }
        if (FrostUi.Button("Clear plan / send no expeditions", FrostUi.Kind.Quiet, minHeight: FrostUi.SmallControlHeight))
        {
            draft.Clear();
            error = null;
        }
    }
}
