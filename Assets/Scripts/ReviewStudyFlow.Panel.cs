using System.Collections.Generic;
using System.Linq;
using CLSR.Simulation;
using UnityEngine;

// The standard flow's side panel (setup, private forms, end screens, and every step on maps without
// shared-path rounds), drawn with the shared FrostUi kit: a fixed header that owns the screen's one
// heading, a scrolling body, and a fixed footer that always holds the step's primary action. The panel
// is only as tall as its content, up to the window. The map keeps the rest. Private hand-offs use the
// shared opaque hand-off screen.
public sealed partial class ReviewStudyFlow
{
    private float panelHeaderHeight, panelFooterHeight, panelContentHeight;
    private (Phase phase, int page, int width, int height) panelMeasuredFor;
    private bool panelMeasured;
    private Rect panelRect;
    /// <summary>The next question opens its group: the space above it is already there.</summary>
    private bool leadsGroup;

    /// <summary>Usable map area beside the standard panel.</summary>
    private Rect PanelMapRect => Rect.MinMaxRect(PanelWidth + FrostUi.Pad * .5f, FrostUi.Pad, Screen.width - FrostUi.Pad, Screen.height - FrostUi.Pad);

    private void DrawPanelScreen()
    {
        float p = FrostUi.Pad, g = FrostUi.Gap, most = Screen.height - 2 * p;
        var shape = (phase, formPage, Screen.width, Screen.height);
        if (shape != panelMeasuredFor)
        {
            // another screen or window size: nothing measured before applies to it
            panelMeasuredFor = shape;
            panelMeasured = false;
            panelHeaderHeight = panelFooterHeight = panelContentHeight = 0f;
        }
        float above = panelHeaderHeight > 0f && panelContentHeight > 0f ? g : 0f;
        float needed = p + panelHeaderHeight + above + panelContentHeight + g + panelFooterHeight + p;
        bool scrolls = panelMeasured && needed > most + 1f;
        // a new screen is laid out beside the window for the one frame that measures it, so it never appears at a wrong size
        Rect panel = new(panelMeasured ? p : -PanelWidth, p, PanelWidth - p, panelMeasured ? Mathf.Min(most, Mathf.Ceil(needed)) : most);
        panelRect = panel;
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
        float top = panel.y + p + panelHeaderHeight + above, bottom = footer.y - g;
        Rect body = new(x, top, w + 6f, Mathf.Max(1f, bottom - top));
        float inner = scrolls ? w - 14f : w; // room for the scroll bar only while there is one
        GUILayout.BeginArea(body);
#if UNITY_EDITOR
        GameViewInput.ClippedWheel(body, ref scroll);
#endif
        scroll = GUILayout.BeginScrollView(scroll, false, false, GUIStyle.none, scrolls ? GUI.skin.verticalScrollbar : GUIStyle.none, GUIStyle.none);
        FrostUi.Column(inner);
        GUILayout.BeginVertical(GUILayout.Width(inner));
        int first = FrostUi.ControlCount;
        leadsGroup = true;
        DrawPhaseContent();
        GUILayout.EndVertical();
        if (Event.current.type == EventType.Repaint) panelContentHeight = GUILayoutUtility.GetLastRect().height;
        GUILayout.EndScrollView();
        GUILayout.EndArea();
        formViewport = FrostUi.FieldWindow = body;
        RevealMissing(body, ref scroll);
        if (scrolls)
        {
            RevealFocus(first, body, ref scroll);
            MoreBelow(new Rect(body.x, body.y, w, body.height), panelContentHeight - scroll.y - body.height);
        }

        FrostUi.Column(w);
        GUILayout.BeginArea(new Rect(footer.x, footer.y, footer.width, Mathf.Max(footer.height, most * .5f)));
        GUILayout.BeginVertical(GUILayout.Width(w));
        if (!string.IsNullOrEmpty(error)) FrostUi.Status(error, FrostUi.Tone.Warning);
        DrawPhaseActions();
        GUILayout.EndVertical();
        if (Event.current.type == EventType.Repaint)
        {
            panelFooterHeight = GUILayoutUtility.GetLastRect().height;
            panelMeasured = true;
        }
        GUILayout.EndArea();

        FrostUi.ZoomGroup(PanelMapRect, GetMapCamera());
        Anchor("zoom", ZoomControlsRect);
    }

    /// <summary>Keyboard focus that moved to a control out of sight brings it into view.</summary>
    private static void RevealFocus(int firstControl, Rect window, ref Vector2 scroll)
    {
        if (!FrostUi.FocusMovedInto(firstControl, out Rect at)) return;
        float margin = 10f * FrostUi.S, cue = 26f * FrostUi.S;
        if (at.y < window.y + margin) scroll.y = Mathf.Max(0f, scroll.y - (window.y + margin - at.y));
        else if (at.yMax > window.yMax - cue) scroll.y += at.yMax - (window.yMax - cue);
    }

    /// <summary>
    /// The one heading of a panel screen, always in view. Shared-path rounds need nothing else here: the
    /// round, the balance and the step are on the map screens before and after a private form.
    /// </summary>
    private void DrawPanelHeader()
    {
        switch (phase)
        {
            case Phase.Setup:
                FrostUi.Label(GameModes.ResearcherSetup ? Loc.T("panel.259", "Researcher setup") : Loc.T("panel.260", "Before you start"), FrostUi.QuietTitle);
                break;
            case Phase.TelescopeSelect:
            case Phase.Initial:
            case Phase.PreOutcome:
            case Phase.PostOutcome:
                FrostUi.Label(InPractice ? Loc.T("hud.177", "Tutorial Round") : FrostUi.PlayerName(player + 1), SharedRounds ? FrostUi.QuietTitle : FrostUi.Heading);
                if (phase != Phase.PreOutcome) break;
                GUILayout.Space(2f * FrostUi.S);
                FrostUi.Label(LockedPlanText, FrostUi.Body); // the map no longer shows the plan these ratings are about
                break;
            case Phase.ScenarioResult:
                if (SingleScenario) FrostUi.Label(ScoreText(session.Scores.Last()), ScoreStyle);
                else FrostUi.Label(Loc.T("panel.261", "Scenario complete"), FrostUi.QuietTitle);
                break;
            case Phase.Complete:
                FrostUi.Label(SessionRecorded && session.Research.Status != "completed" ? Loc.T("panel.262", "Session ended") : Loc.T("panel.263", "Game complete"), FrostUi.QuietTitle);
                break;
        }
        // the archived point-allocation maps have no map header: their day and pool stay here
        if (!SharedRounds && session != null && (phase == Phase.Observe || phase == Phase.TelescopeSelect || phase == Phase.Initial))
            FrostUi.Label(Loc.T("panel.264", "Day {0} of {1}   ·   Scenario pool {2} LP", game.CurrentDay, game.TotalDays, game.LogisticsRemaining), FrostUi.BodyStrong);
    }

    /// <summary>"B1, D1 · 3 LP" in the order the plan list shows them, or "No dispatch".</summary>
    private string LockedPlanText => finalPlan == null || finalPlan.Count == 0 ? Loc.T("panel.265", "No dispatch") :
        SharedRounds ? Loc.Joined(finalShown.Select(Shown)) + " · " + Lp(PlanCost(finalPlan)) : Describe(finalPlan);

    private static bool SingleScenario => ScoredScenarioCount == 1;

    private void DrawPhaseContent()
    {
        switch (phase)
        {
            case Phase.Setup:
                DrawSetup();
                break;
            case Phase.Observe:
                Heading(Loc.T("panel.266", "1. Observe the map"));
                Label(Loc.T("panel.267", "Spend from a shared scenario pool; unused LP carry forward. A storage camp supplies LP once, the next day. Reaching a junction reveals a separate survivor total for each next branch, but not its exact locations or difficulty. ") +
                    (scenario.Spec.CumulativeCosts ? Loc.T("panel.268", "Each site deducts its DIFF from the LP that team still carries.") : Loc.T("panel.269", "DIFF is the minimum LP to pass.")));
                FrostUi.Section(Loc.T("panel.270", "Latest dispatch"));
                Label(Summary());
                FrostUi.Section(Loc.T("panel.271", "Branch reports"));
                Label(PublicBranches());
                break;
            case Phase.TelescopeSelect:
                DrawTelescopeSelect();
                break;
            case Phase.Initial:
                DrawPlan();
                DrawSurvey(false);
                break;
            case Phase.WaitForSupport:
                Heading(Loc.T("panel.272", "4. Decision pause"));
                FrostUi.Status(session.Stage5Provider != null ? Loc.T("panel.273", "Waiting for the support message…") : Loc.T("panel.274", "Waiting for the local mock backend…"), FrostUi.Tone.Info);
                break;
            case Phase.Intervention:
                Heading(Loc.T("panel.272", "4. Decision pause"));
                FrostUi.Label(interventionLabel.ToUpperInvariant(), FrostUi.Caption);
                GUILayout.Space(4f * FrostUi.S);
                SupportMessage(message);
                break;
            case Phase.PreOutcome:
            case Phase.PostOutcome:
                if (InPractice) DrawSurveyPreview(SurveyForm.PreOutcome, false);
                else DrawSurvey(false);
                break;
            case Phase.BranchReport:
                foreach (string report in scenario.PendingBranchReportMessages(forReading: true))
                    FrostUi.Status(report, FrostUi.Tone.Action);
                break;
            case Phase.ScenarioResult:
                if (!SingleScenario) ScoreLine(session.Scores.Last());
                if (SaveNeedsAttention) DrawSaveState(); // otherwise the closing screen says it once
                break;
            case Phase.Complete:
                if (!SingleScenario) foreach (string score in session.Scores) ScoreLine(score);
                if (session.WriteLog && writtenLogPath == null)
                {
                    LogEvent("session_complete");
                    writtenLogPath = WriteEventLog() ?? "";
                }
                DrawSaveState();
                if (!string.IsNullOrEmpty(writtenLogPath))
                    FrostUi.SecondaryText(Loc.T("panel.275", "Diagnostic log saved."));
                break;
        }
    }

    /// <summary>The fixed footer: the step's next action, always reachable without scrolling.</summary>
    private void DrawPhaseActions()
    {
        switch (phase)
        {
            case Phase.Setup:
                if (FrostUi.Button(Loc.T("panel.276", "Start tutorial"), FrostUi.Kind.Primary)) StartPracticeSession(LocalBackendAvailable, ChooseSupport());
                if (FrostUi.Button(Loc.T("panel.277", "Back to main menu"), FrostUi.Kind.Quiet, minHeight: FrostUi.SmallControlHeight)) GameModes.ReturnToMenu();
                break;
            case Phase.Observe:
                if (FrostUi.Button(Loc.T("panel.278", "Start private judgments"), FrostUi.Kind.Primary)) StartPrivateJudgments();
                break;
            case Phase.TelescopeSelect:
                DrawTelescopeSelectAction();
                break;
            case Phase.Initial:
                if (FrostUi.Button(PrivateActionLabel, FrostUi.Kind.Primary)) FinishInitialJudgment();
                break;
            case Phase.WaitForSupport:
                FrostUi.Button(Loc.T("panel.279", "Continue to further discussion"), FrostUi.Kind.Primary, false, Loc.T("panel.280", "Waiting for the support message."));
                break;
            case Phase.Intervention:
                if (FrostUi.Button(Loc.T("panel.279", "Continue to further discussion"), FrostUi.Kind.Primary)) ContinueAfterIntervention();
                break;
            case Phase.PreOutcome:
                if (InPractice) break; // a preview: the guide's Next moves on
                if (FrostUi.Button(Loc.T("panel.281", "Submit ratings"), FrostUi.Kind.Primary, OnlineBlock == null) && FormSettled) FinishPreOutcome();
                break;
            case Phase.PostOutcome:
                // the last evaluation continues on a second page; both belong to one private turn
                if (!OnLastFormPage) { if (FrostUi.Button(Loc.T("panel.282", "Continue to written questions"), FrostUi.Kind.Primary) && FormSettled) TurnFormPage(1); }
                else if (FrostUi.Button(Loc.T("panel.283", "Submit answers"), FrostUi.Kind.Primary, OnlineBlock == null) && FormSettled) FinishPostOutcome();
                if (formPage == 1 && FrostUi.Button(Loc.T("panel.284", "Back to ratings"), FrostUi.Kind.Quiet, minHeight: FrostUi.SmallControlHeight)) TurnFormPage(0);
                break;
            case Phase.BranchReport:
                if (FrostUi.Button(Loc.T("panel.285", "Acknowledge and update the board"), FrostUi.Kind.Primary)) AcknowledgeBranchReport();
                break;
            case Phase.ScenarioResult:
                if (FrostUi.Button(ScenarioResultAction, FrostUi.Kind.Primary)) FinishScenarioResult();
                break;
            case Phase.Complete:
                if (FrostUi.Button(Loc.T("panel.286", "Return to main menu"), FrostUi.Kind.Primary)) GameModes.ReturnToMenu();
                break;
        }
    }

    /// <summary>A click burst or a held key that ended the last page never submits the next one.</summary>
    private bool FormSettled => Time.unscaledTime - phaseEnteredAt > StepSettle && SessionClock - pageOpenedAt > StepSettle;

    /// <summary>One condition, a few researcher switches and Start practice.</summary>
    private void DrawSetup()
    {
        if (!GameModes.ResearcherSetup)
        {
            // players: what happens next and whether anything is kept; the condition is assigned at random, unseen
            FrostUi.BodyText(Loc.T("setup.287", "You’ll first complete the tutorial round on your own. Then three players share this screen for four rounds."));
            GUILayout.Space(FrostUi.Gap);
            FrostUi.Status(ShowsHostedNotice ? HostedNotice : Loc.T("setup.288", "This session isn’t recorded. Please use made-up answers."), FrostUi.Tone.Info);
            DrawFixtureMark();
            return;
        }
        float s = FrostUi.S, gap = Mathf.Round(5f * s), row = FrostUi.ControlHeight;
        if (DevelopmentBoard.Active)
            FrostUi.Status(DevelopmentBoard.Ruleset == CLSR.Simulation.CedarBalance.Candidate
                ? Loc.T("setup.candidate", "DEVELOPMENT MAP. A2 requires 3 LP and A4 requires 1 LP. This is not the study map.")
                : Loc.T("setup.developmentMap", "DEVELOPMENT MAP: {0}. This is not the study map.", DevelopmentBoard.Ruleset), FrostUi.Tone.Warning);
        Question(Loc.T("setup.289", "Study condition"));
        for (int i = 0; i < Conditions.Length; i += 2)
        {
            Rect line = GUILayoutUtility.GetRect(1f, row, GUILayout.ExpandWidth(true));
            float half = (line.width - gap) * .5f;
            for (int k = 0; k < 2; k++)
            {
                Rect cell = new(line.x + k * (half + gap), line.y, half, row);
                if (FrostUi.ChipOptionAt(cell, Conditions[i + k], chosenCondition == i + k)) chosenCondition = i + k;
                FormAnchor("condition:" + (i + k), cell);
            }
            GUILayout.Space(gap);
        }
        skipTimers = Toggle("skip", Loc.T("setup.290", "Skip countdowns (reviewer)"), skipTimers);
        if (ShowsHostedNotice) DrawHostedStatus();
        else if (ConfiguredStage5Provider is string support)
            FrostUi.Status(support == Stage5OpenAi ? Loc.T("setup.291", "AI support: OpenAI through the local service.") : Loc.T("setup.292", "AI support: local simulation, no model."), FrostUi.Tone.Action);
        else if (LocalBackendAvailable) useMockBackend = Toggle("mock", Loc.T("setup.293", "Use local mock backend"), useMockBackend);
        if (LocalLogAvailable) writeLog = Toggle("log", Loc.T("setup.294", "Diagnostic log (no answers)"), writeLog);
        if (ResearchAvailable)
        {
            recordResearch = Toggle("research", Loc.T("setup.295", "Research CSV (includes private answers)"), recordResearch);
            if (recordResearch)
            {
                runKind = Chips("run", RunKindLabels, runKind);
                sessionMode = Chips("mode", SessionModeLabels, sessionMode);
                extendedSurvey = Toggle("extended", Loc.T("setup.296", "Two extra written questions at the end"), extendedSurvey);
            }
            else extendedSurvey = false;
        }
        bool waiting = unsavedResearch.Count > 0 && !ExportsByDownload;
        if (recordResearch && researchProblem != null && !waiting) FrostUi.Status(Loc.T("hud.failure", "Recording cannot start. {problem}", researchProblem), FrostUi.Tone.Warning);
        else FrostUi.Status(!recordResearch ? Loc.T("setup.298", "Preview. Answers are not saved. Use made-up answers.") :
            ExportsByDownload ? Loc.T("setup.299", "Recording on. Answers stay in this tab.") :
            Loc.T("setup.300", "Recording on. Answers stay on this computer."), recordResearch ? FrostUi.Tone.Action : FrostUi.Tone.Info);
        if (!waiting) return;
        FrostUi.Status(Loc.T("hud.recorder", "{count} finished session not saved yet. {problem}", unsavedResearch.Count, researchProblem), FrostUi.Tone.Warning);
        if (FrostUi.Button(Loc.T("setup.302", "Try saving again"))) SaveResearch();
    }

    private bool Toggle(string key, string label, bool value)
    {
        if (FrostUi.CheckRow(label, value, out Rect rect)) value = !value;
        FormAnchor("toggle:" + key, rect);
        return value;
    }

    private int Chips(string key, string[] labels, int chosen)
    {
        float gap = Mathf.Round(5f * FrostUi.S);
        Rect line = GUILayoutUtility.GetRect(1f, FrostUi.SmallControlHeight, GUILayout.ExpandWidth(true));
        float w = (line.width - gap * (labels.Length - 1)) / labels.Length;
        for (int i = 0; i < labels.Length; i++)
        {
            Rect cell = new(line.x + i * (w + gap), line.y, w, line.height);
            if (FrostUi.ChipOptionAt(cell, labels[i], chosen == i)) chosen = i;
            FormAnchor(key + ":" + i, cell);
        }
        GUILayout.Space(gap);
        return chosen;
    }

    /// <summary>Where the open form is visible, for layout checks and scripted input.</summary>
    private Rect formViewport;

    private static bool LocalBackendAvailable =>
        Application.isEditor || (Debug.isDebugBuild && Application.platform != RuntimePlatform.WebGLPlayer);

    /// <summary>The opaque pass-the-device screen for every private turn (telescope and forms).</summary>
    private void DrawHandoffScreen()
    {
        if (FrostUi.HandoffCard(player + 1) && Time.unscaledTime - phaseEnteredAt > .25f)
        {
            guideConfirming = false;
            Go(IsTelescopeHandoff ? Phase.TelescopeSelect : form);
        }
        DrawHandoffStop();
    }

    // ------------------------------------------------------------------ pieces
    private void Question(string text)
    {
        if (!leadsGroup) GUILayout.Space(FrostUi.Gap);
        leadsGroup = false;
        FrostUi.Label(text, FrostUi.BodyStrong);
        GUILayout.Space(FrostUi.Gap * .75f);
    }

    private void SupportMessage(string text)
    {
        float pad = 16f * FrostUi.S;
        GUIStyle style = FrostUi.Body;
        float height = FrostUi.Height(text ?? "", style, FrostUi.ContentWidth - 2 * pad - 4f) + 2 * pad;
        Rect box = GUILayoutUtility.GetRect(1f, height, GUILayout.ExpandWidth(true));
        FrostUi.Fill(box, FrostUi.SurfaceRaised);
        FrostUi.Border(box, FrostUi.Line);
        FrostUi.Fill(new Rect(box.x, box.y, Mathf.Max(3f, 4f * FrostUi.S), box.height), FrostUi.Amber);
        FrostUi.Text(new Rect(box.x + pad + 4f, box.y + pad, box.width - 2 * pad - 4f, box.height - 2 * pad), text ?? "", style);
        GUILayout.Space(FrostUi.Gap);
    }

    private void ScoreLine(string score)
    {
        // several maps in one session: each keeps its name
        int colon = score.LastIndexOf(':');
        string name = colon > 0 ? score.Substring(0, colon) : score;
        FrostUi.Label(Loc.Authored(name).ToUpperInvariant(), FrostUi.Caption);
        FrostUi.Label(ScoreText(score), ScoreStyle);
        GUILayout.Space(FrostUi.Gap);
    }

    /// <summary>"Cedar Valley: 3/21" -> "3 of 21 rescued". The stored line keeps its form in every language.</summary>
    private static string ScoreText(string score)
    {
        string[] parts = score.Substring(score.LastIndexOf(':') + 1).Trim().Split('/');
        return Loc.T("hud.total", "{rescued} of {population} rescued", parts[0], parts[parts.Length - 1]);
    }
    private GUIStyle ScoreStyle => new GUIStyle(SharedRounds ? FrostUi.QuietTitle : FrostUi.Heading) { normal = { textColor = FrostUi.Rescued } };

    private static string RoutePricingText(int points) => CLSR.Simulation.RoutePricing.FormatPoints(points);

    private void Heading(string text) => FrostUi.HeadingText(text);
    private void Label(string text) => FrostUi.BodyText(text);
    private void Status(string text) => FrostUi.Status(text, FrostUi.Tone.Action);
    private bool Button(string text) => FrostUi.Button(text);

    private void DrawPlan()
    {
        int used = draft.Sum(item => item.assignedGroups);
        int todayMax = Mathf.Min(game.DailyDeploymentCap, game.LogisticsRemaining);
        FrostUi.Status(Loc.T("hud.plan", "Plan: {plan}", Describe(draft)), FrostUi.Tone.Action);
        FrostUi.SecondaryText(Loc.T("setup.305", "{0}/{1} LP today; {2}/{3} expeditions.", used, todayMax, draft.Count, game.MaxExpeditionsPerDay));
        var selection = NodeSelectionManager.Instance;
        string id = selection?.SelectedNode?.nodeId;
        FrostUi.BodyText(Loc.T("setup.destination", "Destination: {0}", id != null ? Shown(id) : Loc.T("setup.307", "Click a node on the map, or choose from the list")), id != null);
        if (FrostUi.Button(showDestinations ? Loc.T("setup.308", "Hide destination list") : Loc.T("setup.309", "Choose from list"), FrostUi.Kind.Quiet, minHeight: FrostUi.SmallControlHeight))
            showDestinations = !showDestinations;
        if (showDestinations)
        {
            foreach (var node in scenario.CurrentScenario.nodes)
            {
                if (node.nodeId == "Camp" || !FrostUi.Option(Shown(node.nodeId), node.nodeId == id)) continue;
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
            if (FrostUi.ButtonAt(new Rect(row.x, row.y, half, row.height), Loc.T("setup.310", "- 1 LP"), FrostUi.Kind.Secondary, trip != null) &&
                trip != null && --trip.assignedGroups == 0) draft.Remove(trip);
            if (FrostUi.ButtonAt(new Rect(row.x + half + FrostUi.Gap, row.y, half, row.height), Loc.T("setup.311", "+ 1 LP")))
            {
                if (used >= todayMax)
                    Tell(() => Loc.T("setup.312", "No further LP can be assigned today."));
                else if (trip == null && draft.Count >= game.MaxExpeditionsPerDay)
                    Tell(() => Loc.T("setup.313", "Expedition limit reached."));
                else
                {
                    Tell(null);
                    if (trip == null)
                        draft.Add(new ExpeditionAssignment { targetNodeId = id, assignedGroups = 1 });
                    else trip.assignedGroups++;
                }
            }
            GUILayout.Space(FrostUi.Gap);
        }
        if (FrostUi.Button(Loc.T("setup.314", "Clear plan / send no expeditions"), FrostUi.Kind.Quiet, minHeight: FrostUi.SmallControlHeight))
        {
            draft.Clear();
            Tell(null);
        }
    }
}
