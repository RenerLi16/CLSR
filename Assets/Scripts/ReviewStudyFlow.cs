using System;
using System.Collections.Generic;
using System.Linq;
using CLSR.Simulation;
using UnityEngine;
using UnityEngine.SceneManagement;

// Shared-screen review only, with an optional local mock backend.
public sealed partial class ReviewStudyFlow : MonoBehaviour
{
    private enum Phase { Setup, Practice, PracticeResult, Observe, Handoff, Initial, Discuss,
        WaitForSupport, Intervention, Reconsider, FinalPlan, PreOutcome, Result, PostOutcome, Reasoning,
        ScenarioResult, Complete, BranchReport, TelescopeSelect, TelescopeView }

    private const string PracticeScene = "PrototypeMap";
    private const float MapDragThreshold = 6f;
    private const float PanelButtonHeight = 68f;
    private const float ZoomButtonSize = 64f;
    private const float ResetButtonWidth = 80f;
    private const float ZoomButtonGap = 6f;
    private const float ZoomBarMargin = 14f;
    private const float ZoomBarWidth = 2f * ZoomButtonSize + ResetButtonWidth + 2f * ZoomButtonGap;
    private static readonly string[] Conditions =
        { "Random", "No AI", "Direct Recommendation", "Constructive Dissent" };
    private static ReviewStudyFlow active;
    private static Session session;

    private sealed class Session
    {
        public int Condition;
        public bool SkipTimers;
        public bool UseMockBackend;
        public int ScenarioIndex = -1;
        public string[] Order;
        public GameMode Mode;
        public readonly List<string> Scores = new();
        public double StartedAt;
        public bool WriteLog;
        public ResearchLog Log;
    }

    /// <summary>A study screen owns the map (standard review flow or the v16 Cedar flow).</summary>
    public static bool IsActive => active != null || CedarV16Flow.IsActive;
    public static float PanelWidth => Mathf.Clamp(Screen.width * .42f, Mathf.Min(360f, Screen.width - 24f), 600f * FrostUi.S);
    public static bool TryGetLiteMapRect(out Rect rect)
    {
        if (active != null && active.UsesLiteBoard)
        {
            rect = active.LiteMapRect;
            return true;
        }
        if (CedarV16Flow.TryGetMapRect(out rect)) return true;
        rect = default;
        return false;
    }
    private static Rect StandardMapRect =>
        Rect.MinMaxRect(PanelWidth + FrostUi.Pad * .5f, FrostUi.Pad, Screen.width - FrostUi.Pad, Screen.height - FrostUi.Pad);
    /// <summary>The shared zoom group sits top-right of whichever map area is in use.</summary>
    private static Rect ZoomControlsRect => FrostUi.ZoomRect(TryGetLiteMapRect(out Rect lite) ? lite : StandardMapRect);

    private bool CanSelectMapNode => phase == Phase.Observe || IsPlanningPhase ||
        phase == Phase.Result || phase == Phase.Intervention || phase == Phase.TelescopeSelect;

    private static bool IsPointerOverMap(Vector2 pointer)
    {
        if (TryGetLiteMapRect(out Rect liteRect))
            return liteRect.Contains(pointer) && !ZoomControlsRect.Contains(pointer) &&
                (active == null || !active.IsPointerOverTacticalHud(pointer));
        return pointer.x > PanelWidth && pointer.x < Screen.width &&
            pointer.y >= 0f && pointer.y < Screen.height &&
            !ZoomControlsRect.Contains(pointer);
    }

    private RescueGameController game;
    private ScenarioController scenario;
    private GraphCameraFraming mapCamera;
    private RescueNode pressedNode;
    private Vector2 mapPressPosition, lastDragPosition;
    private bool mapPointerHeld, mapDragging;
    private Phase phase, form;
    private int player, chosenCondition;
    private bool skipTimers, showDestinations, useMockBackend, writeLog;
    private string writtenLogPath;
    private Vector2 scroll;
    private GUIStyle labelStyle, headingStyle, statusStyle, noticeStyle;
    private GUIStyle buttonStyle, toggleStyle, textAreaStyle;
    private float phaseEnds;
    private string message, error, openChoice;
    private readonly List<ExpeditionAssignment> draft = new();
    private List<ExpeditionAssignment> provisional, finalPlan;
    private readonly List<InitialResponse> initialResponses = new();
    private readonly Dictionary<string, string> answers = new();

    private bool IsPlanningPhase => phase == Phase.Practice || phase == Phase.Initial ||
        phase == Phase.Discuss || phase == Phase.Reconsider || phase == Phase.FinalPlan;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Install()
    {
        session = null;
        SceneManager.sceneLoaded -= Attach;
        SceneManager.sceneLoaded += Attach;
    }

    private static void Attach(Scene scene, LoadSceneMode mode)
    {
        var controller = FindAnyObjectByType<RescueGameController>();
        if (controller == null) return;
        // Exactly one study controller per gameplay scene: the v16 Cedar flow for the alternative
        // mode, otherwise the standard review flow (Full Game, One Scene Game, direct Editor play).
        if (GameModes.Current == GameMode.CedarV16)
        {
            if (scene.name == GameModes.CedarScene) controller.gameObject.AddComponent<CedarV16Flow>();
            else
            {
                Debug.LogError("The alternative mode only runs in Cedar Valley; returning to the menu.");
                GameModes.ReturnToMenu();
            }
            return;
        }
        controller.gameObject.AddComponent<ReviewStudyFlow>();
    }

    /// <summary>Clears the standard session when a run returns to the start menu.</summary>
    internal static void ResetForMenu()
    {
        session = null;
    }

    private static int ScoredScenarioCount => session?.Order?.Length ?? GameModes.StandardScenarios().Length;

    private void Awake()
    {
        DesignerView.TruthVisible = false;
        game = GetComponent<RescueGameController>();
        scenario = GetComponent<ScenarioController>();
        phase = session == null ? Phase.Setup :
            session.ScenarioIndex < 0 ? Phase.Practice : Phase.Observe;
        // The standard flow runs a map's six-round study rules wherever the map defines them
        // (Cedar Valley). Practice keeps its own rules; the v16 flow never attaches here.
        if (scenario != null && scenario.IsReady && scenario.HasSixRoundRun) scenario.UseSixRoundRules();
        if (game != null) game.DayResolved += LogDayResolved;
    }

    private void Start()
    {
        FrostUi.ResetFocus(); // a fresh scene starts with no carried-over keyboard focus
        if (session != null && scenario != null && scenario.IsReady)
        {
            LogSceneStart();
            LogEvent("phase", "from", "", "to", phase.ToString(), "day", game.CurrentDay,
                "scenario", ScenarioLabel(scenario));
        }
    }

    private void OnEnable()
    {
        active = this;
        // Wheel zoom only applies over the map itself, never over HUD panels or forms.
        GraphCameraFraming.AllowWheelZoomAt = pointer => active == this && !IsTelescopeScreen && IsPointerOverMap(pointer);
    }

    private void OnDisable()
    {
        AbortSighting();
        if (active != this) return;
        active = null;
        GraphCameraFraming.AllowWheelZoomAt = null;
    }

    private void HandleMapPointer()
    {
        int control = GUIUtility.GetControlID(FocusType.Passive);
        Event input = Event.current;
        Vector2 pointer = input.mousePosition;
        if (!mapPointerHeld && GUIUtility.hotControl == control)
            GUIUtility.hotControl = 0;

        switch (input.GetTypeForControl(control))
        {
            case EventType.MouseDown when input.button == 0 && GUIUtility.hotControl == 0 &&
                IsPointerOverMap(pointer):
                GUIUtility.hotControl = control;
                mapPointerHeld = true;
                mapDragging = false;
                mapPressPosition = lastDragPosition = pointer;
                pressedNode = CanSelectMapNode ? GetNodeAt(pointer) : null;
                input.Use();
                break;
            case EventType.MouseDrag when GUIUtility.hotControl == control:
                MoveMapPointer(pointer);
                input.Use();
                break;
            case EventType.MouseUp when input.button == 0 && GUIUtility.hotControl == control:
                MoveMapPointer(pointer);
                if (!mapDragging && CanSelectMapNode && pressedNode != null &&
                    IsPointerOverMap(pointer) && GetNodeAt(pointer) == pressedNode)
                {
                    if (IsLitePlanning) OpenLiteDraft(pressedNode);
                    else NodeSelectionManager.Instance?.SelectNode(pressedNode);
                }
                GUIUtility.hotControl = 0;
                ClearMapGesture();
                input.Use();
                break;
        }
    }

    private void MoveMapPointer(Vector2 pointer)
    {
        mapDragging |= (pointer - mapPressPosition).sqrMagnitude >= MapDragThreshold * MapDragThreshold;
        if (!mapDragging)
            return;

        Vector2 delta = pointer - lastDragPosition;
        GetMapCamera()?.PanByScreenDelta(new Vector2(delta.x, -delta.y));
        lastDragPosition = pointer;
    }

    private void OnApplicationFocus(bool hasFocus)
    {
        if (hasFocus) return;
        ClearMapGesture();
        frostPopupPointer = null;
    }

    private void ClearMapGesture()
    {
        mapPointerHeld = false;
        mapDragging = false;
        pressedNode = null;
    }

    private static RescueNode GetNodeAt(Vector2 pointer)
    {
        Camera camera = Camera.main;
        if (camera == null)
            return null;

        int layers = camera.eventMask & camera.cullingMask & Physics.DefaultRaycastLayers;
        Ray ray = camera.ScreenPointToRay(new Vector2(pointer.x, Screen.height - pointer.y));
        return Physics.Raycast(ray, out RaycastHit hit, camera.farClipPlane - camera.nearClipPlane, layers)
            ? hit.collider.GetComponentInParent<RescueNode>() : null;
    }

    private void OnGUI()
    {
        if (scenario == null || !scenario.IsReady)
            return;
        // Returning to the menu clears the session before the scene unloads: draw nothing meanwhile.
        if (session == null && phase != Phase.Setup)
            return;

        FrostUi.BeginScreen();
        DrawScreen();
        FrostUi.EndScreen();
    }

    private void DrawScreen()
    {
        EnsureTextStyles();
        TrackFrostPopupPointer(Event.current);
        // Private hand-offs and the sighting own the whole screen: no map input reaches the map.
        if (phase == Phase.Handoff) { DrawHandoffScreen(); return; }
        if (phase == Phase.TelescopeView) { DrawTelescopeView(); return; }
        HandleMapPointer();
        DrawFrontierSiteCosts();

        if (UsesLiteBoard)
        {
            DrawLiteBoard();
            DrawSightingFade();
            return;
        }

        DrawPanelScreen();
        DrawFrostNodePopup();
        DrawSightingFade();
    }

    private GraphCameraFraming GetMapCamera()
    {
        if (mapCamera == null && Camera.main is Camera camera)
            mapCamera = camera.GetComponent<GraphCameraFraming>();
        return mapCamera;
    }

    private void EnsureTextStyles()
    {
        if (labelStyle != null)
            return;

        labelStyle = new GUIStyle(GUI.skin.label) {
            font = StudyFont, fontStyle = FontStyle.Normal, fontSize = 38, wordWrap = true,
            normal = { textColor = Color.black } };
        headingStyle = new GUIStyle(labelStyle) { fontSize = 50 };
        statusStyle = new GUIStyle(labelStyle) { fontSize = 42 };
        noticeStyle = new GUIStyle(labelStyle) { fontSize = 28 };
        buttonStyle = new GUIStyle(GUI.skin.button) {
            font = StudyFont, fontStyle = FontStyle.Normal, fontSize = 36, wordWrap = true,
            fixedHeight = 0, padding = new RectOffset(12, 12, 9, 9)
        };
        buttonStyle.hover.textColor = buttonStyle.normal.textColor;
        buttonStyle.onHover.textColor = buttonStyle.onNormal.textColor;
        toggleStyle = new GUIStyle(GUI.skin.toggle) {
            font = StudyFont, fontStyle = FontStyle.Normal, fontSize = 36, wordWrap = true,
            fixedHeight = 0, normal = { textColor = Color.black },
            onNormal = { textColor = Color.black }, hover = { textColor = Color.black },
            onHover = { textColor = Color.black }, active = { textColor = Color.black },
            onActive = { textColor = Color.black }, focused = { textColor = Color.black },
            onFocused = { textColor = Color.black }
        };
        textAreaStyle = new GUIStyle(GUI.skin.textArea) {
            font = StudyFont, fontStyle = FontStyle.Normal, fontSize = 38, wordWrap = true };
        textAreaStyle.hover.textColor = textAreaStyle.normal.textColor;
    }

    // ----- Button actions (shared by the panel UI and the development self-test)
    /// <summary>Header progress, derived from the active session's scenario list and the round.</summary>
    private string ScenarioProgressText => scenario.CurrentScenario.scenarioName + (session.ScenarioIndex < 0 ? " / practice" :
        SharedRounds ? $" / round {Mathf.Min(DisplayRound, game.TotalDays)} of {game.TotalDays}" :
        session.Order.Length == 1 ? " / scored scenario" : $" / scenario {session.ScenarioIndex + 1} of {session.Order.Length}");

    /// <summary>The six-round shared-path rules are in force on this map.</summary>
    private bool SharedRounds => scenario != null && scenario.IsReady && scenario.Spec.SharedPathPricing;
    /// <summary>"Round" under the six-round rules, "Day" elsewhere (practice).</summary>
    private string RoundWord => SharedRounds ? "Round" : "Day";
    /// <summary>The round the screen is about: after a result it is still the round just resolved.</summary>
    private int DisplayRound => (phase == Phase.Result || phase == Phase.PostOutcome || phase == Phase.Reasoning ||
        phase == Phase.ScenarioResult) && game.LastOutcome != null ? game.LastOutcome.Day : game.CurrentDay;

    private bool MoreScenarios => session.ScenarioIndex + 1 < session.Order.Length;
    private string ScenarioResultAction => MoreScenarios ? "Start the next scenario" : "Finish walkthrough";

    private void FinishScenarioResult()
    {
        if (MoreScenarios) NextScenario();
        else Go(Phase.Complete);
    }


    /// <summary>The setup's "Start practice" action: one standard session for the selected mode.</summary>
    private void StartPracticeSession(bool localBackendAvailable)
    {
        session = new Session {
            Condition = chosenCondition == 0 ? UnityEngine.Random.Range(1, 4) : chosenCondition,
            SkipTimers = skipTimers, UseMockBackend = localBackendAvailable && useMockBackend,
            Order = GameModes.StandardScenarios(),
            Mode = GameModes.Current == GameMode.None ? GameMode.FullGame : GameModes.Current,
            StartedAt = Time.realtimeSinceStartupAsDouble,
            WriteLog = LocalLogAvailable && writeLog,
            Log = new ResearchLog("clsr-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" +
                Guid.NewGuid().ToString("N").Substring(0, 6))
        };
        writtenLogPath = null;
        LogEvent("session_start", "game_mode", GameModes.Code(session.Mode),
            "condition", StudyProtocol.ConditionCode(session.Condition),
            "condition_source", chosenCondition == 0 ? "random" : "reviewer_selected",
            "scenario_order", string.Join(",", session.Order), "timers_skipped", session.SkipTimers,
            "support_source", session.Condition == 1 ? "none" :
                session.UseMockBackend ? "local_mock_backend" : "offline_sample",
            "build", Application.version, "platform", Application.platform.ToString());
        Load(PracticeScene, Phase.Practice);
    }

    private void StartPrivateJudgments()
    {
        initialResponses.Clear();
        provisional = null;
        finalPlan = null;
        BeginForms(Phase.Initial);
    }

    private void FinishInitialJudgment()
    {
        initialResponses.Add(new InitialResponse(Value("branch"), Value("reason"), CopyPlan()));
        draft.Clear();
        if (!NextPlayer()) Timed(Phase.Discuss, StudyProtocol.InitialDiscussionSeconds);
    }

    private void ContinueAfterIntervention()
    {
        LogInterventionClosed();
        Timed(Phase.Reconsider, StudyProtocol.FurtherDiscussionSeconds);
    }

    private void FinishPreOutcome()
    {
        if (NextPlayer()) return;
        draft.Clear();
        draft.AddRange(finalPlan);
        if (Deploy()) Go(Phase.Result);
        else Go(Phase.FinalPlan, false);
    }

    private void FinishPostOutcome()
    {
        if (NextPlayer()) return;
        if (game.GameOver) BeginForms(Phase.Reasoning);
        else Go(scenario.HasPendingBranchReports ? Phase.BranchReport : Phase.Observe);
    }

    private void AcknowledgeBranchReport()
    {
        LogEvent("branch_report_acknowledged", "day", game.CurrentDay, "round", game.CurrentDay,
            "after_round", game.CurrentDay - 1,
            "reports", string.Join(" | ", scenario.PendingBranchReportMessages()));
        scenario.AcknowledgeBranchReports();
        Go(Phase.Observe);
    }

    private void FinishReasoning()
    {
        if (NextPlayer()) return;
        session.Scores.Add($"{scenario.CurrentScenario.scenarioName}: {game.TotalRescued}/{game.TotalSurvivors}");
        LogEvent("scenario_complete", "scenario", ScenarioLabel(scenario),
            "scenario_index", session.ScenarioIndex, "rescued", game.TotalRescued,
            "total_survivors", game.TotalSurvivors);
        Go(Phase.ScenarioResult);
    }

    private bool Deploy()
    {
        if (!game.TrySetPlan(draft))
        {
            error = SharedRounds ? PlanShortfallText() ?? "This plan cannot be dispatched. Recheck the destinations." :
                "This plan cannot be dispatched. Recheck destinations and available points.";
            return false;
        }
        // Bound to the round on screen: a repeated confirmation cannot resolve or grant another round.
        if (!game.ConfirmPlan(game.CurrentDay))
        {
            error = "This round has already been dispatched.";
            return false;
        }
        draft.Clear();
        liteRouteSlots.Clear();
        return true;
    }

    private string Describe(List<ExpeditionAssignment> plan)
    {
        if (plan == null || plan.Count == 0) return SharedRounds ? "No dispatches (save the balance)" : "No expeditions";
        if (!SharedRounds) return string.Join("; ", plan.Select(r => $"{r.assignedGroups} LP to {r.targetNodeId}"));
        return string.Join(", ", plan.Select(r => r.targetNodeId)) + " — " + CLSR.Simulation.RoutePricing.FormatPoints(PlanCost(plan));
    }

    private List<ExpeditionAssignment> CopyPlan() => draft.Select(r => new ExpeditionAssignment
        { targetNodeId = r.targetNodeId, assignedGroups = r.assignedGroups }).ToList();

    private void Load(string scene, Phase sameScenePhase)
    {
        if (SceneManager.GetActiveScene().name != scene)
            SceneManager.LoadScene(scene);
        else
        {
            game.RestartGame();
            Go(sameScenePhase);
        }
    }

    private void NextScenario()
    {
        session.ScenarioIndex++;
        Load(session.Order[session.ScenarioIndex], Phase.Observe);
    }

    private void BeginForms(Phase target)
    {
        form = target;
        player = 0;
        ResetForm();
        if (UsesTelescope) GetMapCamera()?.ResetView();
        Go(Phase.Handoff);
    }

    private bool NextPlayer()
    {
        LogFormComplete();
        ResetForm();
        if (++player >= 3) return false;
        if (UsesTelescope) GetMapCamera()?.ResetView();
        Go(Phase.Handoff);
        return true;
    }

    private void ResetForm()
    {
        answers.Clear();
        skippedAnswers.Clear();
        FrostUi.ResetFocus();
        NodeSelectionManager.Instance?.ClearSelection();
    }

    private void Go(Phase next, bool clearError = true)
    {
        CloseLiteDraft();
        LogPhaseChange(phase, next);
        phase = next;
        scroll = Vector2.zero;
        liteNoteScroll = Vector2.zero;
        showDestinations = false;
        openChoice = null;
        if (clearError) error = null;
        if (Event.current != null) GUI.FocusControl(null);
    }

    private void Timed(Phase next, int seconds)
    {
        phaseEnds = Time.unscaledTime + (session.SkipTimers ? 0 : seconds);
        Go(next);
    }

    private bool TimedButton(string text)
    {
        int remaining = Mathf.Max(0, Mathf.CeilToInt(phaseEnds - Time.unscaledTime));
        if (remaining == 0) return Button(text);
        Status($"{remaining} seconds remaining");
        return false;
    }

    private string PublicNodeText(string id)
    {
        var view = scenario.View();
        var node = view.Get(id);
        if (node == null) return "";
        string Show(int? value) => value.HasValue ? value.Value.ToString() : "?";
        var childReports = view.ChildrenOf(id)
            .Where(child => child.KnownBranchRemaining.HasValue)
            .Select(child => $"{child.Id}: {child.KnownBranchRemaining}").ToArray();
        string branchText = node.KnownBranchRemaining.HasValue && node.ParentId != ScenarioSpec.CampId
            ? $"\nRemaining in this branch: {node.KnownBranchRemaining}" : "";
        if (node.KnownRemainingHere.HasValue && childReports.Length > 0)
            branchText += "\nRemaining by next branch: " + string.Join(" | ", childReports);
        string note = scenario.GetDefinition(id)?.playerNote;
        string cost = view.SharedPathPricing
            ? $"COST {Show(node.SiteCost)} | ROUTE {view.StandalonePrice(id)}"
            : $"DIFF {Show(node.KnownDifficulty)}";
        return $"HERE {Show(node.KnownRemainingHere)} | BEYOND {Show(node.KnownRemainingBeyond)} | {cost}" +
            branchText + (string.IsNullOrEmpty(note) ? "" : "\n" + note);
    }

    private string DiscoveredFrontier()
    {
        var reports = scenario.View().Nodes
            .Where(n => !n.KnownRemainingHere.HasValue && n.KnownBranchRemaining.HasValue &&
                n.ParentId != ScenarioSpec.CampId)
            .Select(n => $"{n.Id}: {n.KnownBranchRemaining}").ToArray();
        return reports.Length == 0 ? "" :
            "Remaining survivors by discovered branch: " + string.Join(" | ", reports);
    }

    private string[] BranchChoices() => scenario.CurrentScenario.nodes
        .Where(n => n.parentNodeId == "Camp")
        .Select(n => scenario.CurrentScenario.branches.Find(r => r.rootNodeId == n.nodeId)?.branchName
            ?? n.nodeId).ToArray();

    private string PublicBranches()
    {
        var map = scenario.CurrentScenario;
        if (map.branches.Count != 0 && SharedRounds)
        {
            var view = scenario.View();
            return string.Join("\n", map.branches.Select(report => BranchLine(view, report)));
        }
        if (map.branches.Count != 0)
            return string.Join("\n", map.branches.Select(report =>
                $"{report.branchName}: {scenario.GetBranchEstimate(report)} " +
                (scenario.HasRevisedBranchEstimate(report) ? "revised estimate. " : "initial estimate. ") + report.note));

        // Maps without reports publish exact first-level totals (the practice map).
        return string.Join("\n", scenario.View().ChildrenOf(ScenarioSpec.CampId)
            .Where(node => node.KnownBranchRemaining.HasValue)
            .Select(node => $"{node.Id}: {node.KnownBranchRemaining} remaining in branch."));
    }

    private string Summary() => game.LastDaySummary.Replace("<b>", "").Replace("</b>", "");

    // ----- Six-round planning: one pricing rule, read from the committed public view -----

    private static IEnumerable<string> Targets(IEnumerable<ExpeditionAssignment> plan) =>
        plan == null ? Enumerable.Empty<string>() : plan.Select(leg => leg.targetNodeId);

    /// <summary>Joint price of a plan in the committed state (drafts never count as reached).</summary>
    private int PlanCost(IEnumerable<ExpeditionAssignment> plan) => scenario.View().Quote(Targets(plan)).Total;

    /// <summary>Null if the draft fits the balance, otherwise the shortfall message.</summary>
    private string PlanShortfallText()
    {
        int cost = PlanCost(draft), balance = game.LogisticsRemaining;
        return cost <= balance ? null :
            $"This plan costs {CLSR.Simulation.RoutePricing.FormatPoints(cost)} but the team has {balance}. Short by {cost - balance}.";
    }

    /// <summary>Adds or removes one destination in the working draft (no state change in the game).</summary>
    private void ToggleDestination(string id)
    {
        var current = draft.Find(leg => leg.targetNodeId == id);
        if (current != null)
        {
            draft.Remove(current);
            liteRouteSlots.Remove(id);
        }
        else
        {
            liteRouteSlots[id] = NextRouteSlot();
            draft.Add(new ExpeditionAssignment { targetNodeId = id, assignedGroups = 0 });
        }
        error = null;
    }
}
