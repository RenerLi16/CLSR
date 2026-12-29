using System;
using System.Collections.Generic;
using System.Linq;
using CLSR.Simulation;
using UnityEngine;
using UnityEngine.SceneManagement;

// Shared-screen review. Support comes from the route fixed at the start of a session (see SupportRoute).
public sealed partial class ReviewStudyFlow : MonoBehaviour
{
    private enum Phase { Setup, Practice, PracticeResult, Observe, Handoff, Initial, Discuss,
        WaitForSupport, Intervention, Reconsider, FinalPlan, PreOutcome, Result, PostOutcome,
        ScenarioResult, Complete, BranchReport, TelescopeSelect, TelescopeView,
        /// <summary>The completed look's one question: how many people this player saw.</summary>
        TelescopeReport,
        /// <summary>Online only: this player has finished the step and waits for the others.</summary>
        Waiting }

    private const string PracticeScene = "PrototypeMap";
    private const float MapDragThreshold = 6f;
    private const float PanelButtonHeight = 68f;
    private const float ZoomButtonSize = 64f;
    private const float ResetButtonWidth = 80f;
    private const float ZoomButtonGap = 6f;
    private const float ZoomBarMargin = 14f;
    private const float ZoomBarWidth = 2f * ZoomButtonSize + ResetButtonWidth + 2f * ZoomButtonGap;
    private static string[] Conditions => new[]
    {
        Loc.T("condition.413", "Random"), Loc.T("condition.414", "No AI"),
        Loc.T("condition.415", "Direct Recommendation"), Loc.T("condition.416", "Constructive Dissent"),
    };
    private static ReviewStudyFlow active;
    private static Session session;

    private sealed class Session
    {
        public int Condition;
        public bool SkipTimers;
        public bool UseMockBackend;
        /// <summary>Where Stage 5 support runs and which provider it asks for. Fixed when the run starts.</summary>
        public SupportRoute Support = SupportRoute.Off;
        /// <summary>That provider, or null when the path is off.</summary>
        public string Stage5Provider => Support.Provider;
        /// <summary>The scored game's own decisions and public results; survives scene loads, never saved.</summary>
        public GameHistory History;
        public int ScenarioIndex = -1;
        public string[] Order;
        public GameMode Mode;
        /// <summary>
        /// The language that every support request of this game names, as it was when the game began: the service holds a game to
        /// one. It says nothing about the screen, which follows 文/A at any time.
        /// </summary>
        public string Locale = Loc.Code;
        /// <summary>The board of the scored game, fixed when the run starts. The candidate only where a developer asked for it.</summary>
        public string Board = DevelopmentBoard.Ruleset;
        /// <summary>The Editor's balance preview: scored rounds only, without practice, AI, history or any record. Never set by a normal run.</summary>
        public bool Preview;
        public readonly List<string> Scores = new();
        public double StartedAt;
        public bool WriteLog;
        public ResearchLog Log;
        public double PracticeStartedAt = -1;
        public int PracticeRestarts;
        /// <summary>The researcher's setting before the run: two more written questions at the end.</summary>
        public bool ExtendedSurvey;
        /// <summary>The private research record; null unless the researcher turned it on in Setup. Never used online: the room service keeps that one.</summary>
        public ResearchRecorder Research;
        /// <summary>The room of a three-device game, or null for three players at one screen.</summary>
        public CLSR.Online.OnlineSession Online;
    }

    /// <summary>A study screen owns the map (standard review flow or the v16 Cedar flow).</summary>
    public static bool IsActive => active != null || CedarV16Flow.IsActive;
    public static float PanelWidth => Mathf.Clamp(Screen.width * .42f, Mathf.Min(360f, Screen.width - 24f), 600f * FrostUi.S);
    public static bool TryGetLiteMapRect(out Rect rect)
    {
        if (active != null && active.UsesHud)
        {
            rect = HudMapRect;
            return true;
        }
        if (active != null && active.UsesLiteBoard)
        {
            rect = active.LiteMapRect;
            return true;
        }
        if (CedarV16Flow.TryGetMapRect(out rect)) return true;
        rect = default;
        return false;
    }
    /// <summary>
    /// Where the camera fits the whole map. With the map's own lettering that is the usable area up to its
    /// zoom controls, so the outermost site's price has room beside them.
    /// </summary>
    public static bool TryGetBoardRect(out Rect rect)
    {
        if (!DrawsMapLabels) return TryGetLiteMapRect(out rect);
        rect = active.UsesHud ? HudMapRect : StandardMapRect;
        rect.xMax = active.UsesHud ? rect.xMax - LabelGutter : ZoomControlsRect.x - 4f * LabelGutter;
        return true;
    }

    private static Rect StandardMapRect =>
        Rect.MinMaxRect(PanelWidth + FrostUi.Pad * .5f, FrostUi.Pad, Screen.width - FrostUi.Pad, Screen.height - FrostUi.Pad);
    /// <summary>The shared zoom group sits top-right of whichever map area is in use.</summary>
    private static Rect ZoomControlsRect => FrostUi.ZoomRect(TryGetLiteMapRect(out Rect lite) ? lite : StandardMapRect);

    private bool CanSelectMapNode => phase == Phase.Observe || IsPlanningPhase ||
        phase == Phase.Result || phase == Phase.Intervention || phase == Phase.TelescopeSelect;

    private static bool IsPointerOverMap(Vector2 pointer)
    {
        if (LanguagePicker.Covers(pointer)) return false;
        if (active != null && active.UsesHud)
            return pointer.x >= 0f && pointer.x < Screen.width && pointer.y >= HudTop && pointer.y < Screen.height &&
                !active.IsPointerOverHud(pointer) && !active.IsPointerGuarded(pointer);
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
    private string pressedSite;
    private bool mapPointerHeld, mapDragging;
    private Phase phase, form;
    private int player, chosenCondition;
    private bool skipTimers, showDestinations, useMockBackend, writeLog;
    private string writtenLogPath;
    private Vector2 scroll;
    private GUIStyle labelStyle, headingStyle, statusStyle, noticeStyle;
    private GUIStyle buttonStyle, toggleStyle, textAreaStyle;
    private float phaseEnds;
    private string openChoice;
    private readonly List<ExpeditionAssignment> draft = new();
    private List<ExpeditionAssignment> provisional, finalPlan;
    private string[] finalShown; // the final plan's sites in the order its list showed them (display only)
    private readonly List<InitialResponse> initialResponses = new();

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
        FinishResearch("interrupted", "returned_to_menu");
        CloseHistory();
        if (CLSR.Online.OnlineSession.Current is CLSR.Online.OnlineSession room && room != null) room.Quit();
        session = null;
    }

    private static int ScoredScenarioCount => session?.Order?.Length ?? GameModes.StandardScenarios().Length;

    private void Awake()
    {
        DesignerView.TruthVisible = false;
        game = GetComponent<RescueGameController>();
        scenario = GetComponent<ScenarioController>();
#if UNITY_EDITOR
        ConsumeBalancePreview();
#endif
        phase = session == null ? Phase.Setup :
            OnlineScored ? Phase.Waiting : Phase.Observe;
        sceneFrame = Time.frameCount;
        // The standard flow runs a map's scored study rules wherever the map defines them (Cedar
        // Valley: the four-round run). They are applied before the first frame, so the simulation,
        // site visuals, telescope figures, signs and public view all start from the same values.
        // Practice runs its own isolated fixture; the v16 flow never attaches here.
        if (InPractice && scenario != null && scenario.IsReady) scenario.UsePracticeRules();
        if (scenario != null && scenario.IsReady && scenario.HasStandardRun) scenario.UseStandardRunRules(session?.Board ?? DevelopmentBoard.Ruleset); // before a session: the board it would get
        if (scenario != null && scenario.IsReady && scenario.Spec.TelescopeVerification) ColorSites();
        if (game != null)
        {
            game.DayResolved += CaptureOutcome; // first, so no log or recording problem can skip it
            game.DayResolved += LogDayResolved;
            game.DayResolved += RecordRoundResult;
        }
    }

    private void Start()
    {
        FrostUi.ResetFocus(); // a fresh scene starts with no carried-over keyboard focus
        if (OnlinePlay)
        {
            if (InPractice && session.PracticeStartedAt < 0) session.PracticeStartedAt = SessionClock;
            return; // the timeline, the log and the record of an online game are the room service's
        }
        if (session != null && scenario != null && scenario.IsReady)
        {
            BeginHistory();
            LogSceneStart();
            LogEvent("phase", "from", "", "to", phase.ToString(), "day", game.CurrentDay,
                "scenario", ScenarioLabel(scenario));
            RecordSceneStart();
        }
    }

    private void OnEnable()
    {
        active = this;
        // Wheel zoom only applies over the map itself, never over HUD panels or forms.
        GraphCameraFraming.AllowWheelZoomAt = pointer =>
        {
            bool allowed = active == this && !IsTelescopeScreen && !stopOpen && !LanguagePicker.Open && IsPointerOverMap(pointer);
            if (allowed) zoomSource = "map";
            return allowed;
        };
    }

    private void OnDisable()
    {
        RecordLookInterrupted();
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
                pressedSite = UsesHud ? SiteAt(pointer) : null;
                input.Use();
                break;
            case EventType.MouseDrag when GUIUtility.hotControl == control:
                MoveMapPointer(pointer);
                input.Use();
                break;
            case EventType.MouseUp when input.button == 0 && GUIUtility.hotControl == control:
                MoveMapPointer(pointer);
                if (UsesHud)
                {
                    // a deliberate click or tap (not a camera drag) toggles the draft or picks the look
                    string site = pressedSite;
                    if (!mapDragging && site != null && IsPointerOverMap(pointer) && SiteAt(pointer) == site)
                    {
                        if (IsHudPlanning) pendingBoardAction = () => ToggleOnMap(site, "map");
                        else if (phase == Phase.TelescopeSelect) pendingBoardAction = () => ChooseTelescopeSite(site, "map");
                    }
                    // a click on empty ground closes an open branch; panning the map does not
                    else if (!mapDragging && site == null && branchPinned) CloseBranch("map");
                    if (mapDragging) RecordMapView("pan", "map");
                }
                else if (!mapDragging && CanSelectMapNode && pressedNode != null &&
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
        RecordAppFocus(hasFocus);
        if (hasFocus) return;
        ClearMapGesture();
        frostPopupPointer = null;
    }

    private void ClearMapGesture()
    {
        mapPointerHeld = false;
        mapDragging = false;
        pressedNode = null;
        pressedSite = null;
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
        if (scenario != null && !scenario.IsReady && scenario.LoadProblem != null) DrawLoadProblem();
        if (scenario == null || !scenario.IsReady)
            return;
        // Returning to the menu clears the session before the scene unloads: draw nothing meanwhile.
        if (session == null && phase != Phase.Setup)
            return;

#if UNITY_EDITOR
        GameViewInput.Run(RunScreen);
#else
        RunScreen();
#endif
    }

    /// <summary>Damaged map data never starts a game, and never does so silently.</summary>
    private void DrawLoadProblem()
    {
        LanguagePicker.Guard();
        FrostUi.BeginScreen();
        FrostUi.Fill(new Rect(0, 0, Screen.width, Screen.height), FrostUiTheme.Coal);
        float w = Mathf.Min(620f * FrostUi.S, Screen.width - 32f);
        FrostUi.Column(w);
        GUILayout.BeginArea(new Rect((Screen.width - w) * .5f, Screen.height * .25f, w, Screen.height * .7f));
        FrostUi.Label(Loc.T("flow.418", "The game cannot start"), FrostUi.QuietTitle);
        GUILayout.Space(FrostUi.Gap);
        FrostUi.Status(scenario.LoadProblem, FrostUi.Tone.Warning);
        if (FrostUi.Button(Loc.T("panel.277", "Back to main menu"), FrostUi.Kind.Primary)) GameModes.ReturnToMenu();
        GUILayout.EndArea();
        LanguagePicker.Draw();
        FrostUi.EndScreen();
    }

    private void RunScreen()
    {
        if (session == null && phase != Phase.Setup) return;
        if (phaseEnteredAt < 0f) phaseEnteredAt = Time.unscaledTime; // a scene that has just loaded settles like any new step
        LanguagePicker.Guard(); // before every other reader of the event: it lies above all of them
        FollowLanguage();
        NotePress();
        if (OnlineBlocks) LanguagePicker.GuardAlone();
        else
        {
            GuardReportKeys();
            GuardGuideKeys(); // before the screen's own keyboard focus sees them
        }
        if (ShieldOnline()) return;
        FrostUi.BeginScreen();
        LanguagePicker.Place(); // the header keeps clear of it
        DrawScreen();
        DrawOnlineOver();
        LanguagePicker.Draw(GuideAtLanguage, OnlineBlocks);
        FrostUi.EndScreen();
    }

    private void DrawScreen()
    {
        if (Event.current.type == EventType.Repaint) formAnchors.Clear();
        TickGuide();
        EnsureTextStyles();
        TrackFrostPopupPointer(Event.current);
        if (DrawOnlinePage()) return;
        if (stopOpen) { FrostUi.Quiet = SharedRounds; if (OnlinePlay) DrawOnlineStopScreen(); else DrawStopScreen(); return; }
        // Private hand-offs and the sighting own the whole screen: no map input reaches the map.
        if (phase == Phase.Handoff) { FrostUi.Quiet = SharedRounds; DrawHandoffScreen(); DrawSightingFade(); return; }
        if (phase == Phase.TelescopeView) { FrostUi.Quiet = SharedRounds; DrawTelescopeView(); return; }
        if (UsesHud)
        {
            FrostUi.Quiet = true;
            PressStopCorner();
            GuardGuideInput();
            ShieldHelp();
            HandleMapPointer();
            DrawMapHud();
            DrawGuide();
            DrawStopCorner();
            DrawSightingFade();
            return;
        }
        FrostUi.Quiet = SharedRounds;
        PressStopCorner();
        GuardGuideInput();
        HandleMapPointer();
        if (Event.current.type == EventType.Repaint) hudAnchors.Clear(); // the map header and its controls are not on this screen
        if (DrawsMapLabels) DrawMapLabels(StandardMapRect, false);
        else DrawFrontierSiteCosts();

        if (UsesLiteBoard)
        {
            DrawLiteBoard();
            DrawSightingFade();
            return;
        }

        DrawPanelScreen();
        if (!DrawsMapLabels) DrawFrostNodePopup();
        DrawGuide();
        DrawStopCorner();
        DrawSightingFade();
    }

    private GraphCameraFraming GetMapCamera()
    {
        if (mapCamera == null && Camera.main is Camera camera)
            mapCamera = camera.GetComponent<GraphCameraFraming>();
        return mapCamera;
    }

    private int textLanguage = -1;

    private void EnsureTextStyles()
    {
        if (labelStyle != null && textLanguage == Loc.Revision)
            return;
        textLanguage = Loc.Revision;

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
    /// <summary>Shared-path round rules are in force on this map (the four-round run, or the archived six).</summary>
    private bool SharedRounds => scenario != null && scenario.IsReady && scenario.Spec.SharedPathPricing;
    /// <summary>The Editor's preview session, by its own flag. The rules in force never decide this.</summary>
    private static bool BalancePreview => session != null && session.Preview;
    /// <summary>The four-round standard run: carry limit, telescope coordination and majority verification.</summary>
    private bool FourRounds => SharedRounds && scenario.Spec.TelescopeVerification;
    /// <summary>"Round" under shared-path round rules, "Day" elsewhere (practice).</summary>
    private string RoundWord => SharedRounds ? Loc.T("flow.419", "Round") : Loc.T("flow.420", "Day");
    /// <summary>The round the screen is about: after a result it is still the round just resolved.</summary>
    private int DisplayRound => (phase == Phase.Result || phase == Phase.PostOutcome || phase == Phase.ScenarioResult ||
        phase == Phase.Handoff && form == Phase.PostOutcome) && game.LastOutcome != null ? game.LastOutcome.Day : game.CurrentDay;

    /// <summary>The score's published denominator (21 on Cedar Valley). Where those people are stays hidden.</summary>
    private int ScoreOutOf => game.TotalSurvivors;
    /// <summary>Designer view only (never shown to participants).</summary>
    private string DesignerNote(string root) => Loc.T("flow.421", " (true: {0} left)", scenario.CountRemainingBranchSurvivors(root));

    private bool MoreScenarios => session.ScenarioIndex + 1 < session.Order.Length;
    private string ScenarioResultAction => MoreScenarios ? Loc.T("flow.422", "Start the next scenario") : Loc.T("flow.423", "Finish");

    private void FinishScenarioResult()
    {
        if (MoreScenarios) NextScenario();
        else Go(Phase.Complete);
    }


    /// <summary>
    /// The setup's "Start practice" action: one standard session for the selected mode. The support route is
    /// chosen by the caller, once: scripted starts pass <see cref="SupportRoute.Off"/> and stay offline.
    /// </summary>
    private void StartPracticeSession(bool localBackendAvailable, SupportRoute support)
    {
        session = new Session {
            Condition = chosenCondition == 0 ? UnityEngine.Random.Range(1, 4) : chosenCondition,
            SkipTimers = skipTimers, UseMockBackend = localBackendAvailable && useMockBackend,
            Support = support,
            Order = GameModes.StandardScenarios(),
            Mode = GameModes.Current == GameMode.None ? GameMode.FullGame : GameModes.Current,
            StartedAt = Time.realtimeSinceStartupAsDouble,
            WriteLog = LocalLogAvailable && writeLog,
            Log = new ResearchLog("clsr-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" +
                Guid.NewGuid().ToString("N").Substring(0, 6)),
            ExtendedSurvey = extendedSurvey,
        };
        writtenLogPath = null;
        if (!StartResearch(chosenCondition == 0 ? "random" : "researcher_selected")) { session = null; scroll.y = 9999f; return; } // Setup says why
        LogEvent("session_start", "game_mode", GameModes.Code(session.Mode),
            "condition", StudyProtocol.ConditionCode(session.Condition),
            "condition_source", chosenCondition == 0 ? "random" : "reviewer_selected",
            "scenario_order", string.Join(",", session.Order), "timers_skipped", session.SkipTimers,
            "pacing", StudyProtocol.PacingMode, "practice_mode", StudyProtocol.PracticeMode,
            "survey_version", CedarSurvey.Version(session.ExtendedSurvey),
            "support_source", session.Condition == 1 ? "none" :
                session.Stage5Provider != null ? Stage5Source(session.Stage5Provider) :
                session.UseMockBackend ? "local_mock_backend" : "offline_sample",
            "build", Application.version, "platform", Application.platform.ToString());
        Load(PracticeScene, Phase.Observe);
    }

    private void StartPrivateJudgments()
    {
        initialResponses.Clear();
        provisional = null;
        finalPlan = null;
        showedSupportMessage = false; // exposure belongs to one round only
        if (InPractice) // one learner: straight to the telescope map, nothing to hand over
        {
            form = Phase.TelescopeSelect;
            player = 0;
            ResetForm();
            GetMapCamera()?.ResetView();
            Go(Phase.TelescopeSelect);
            return;
        }
        // First all three observations, then one release, then all three proposals on the released map.
        if (FourRounds && UsesTelescope) { BeginForms(Phase.TelescopeSelect); return; }
        ReleaseSightings(); // a map without a telescope has nothing to wait for
        BeginForms(Phase.Initial);
    }

    /// <summary>
    /// Ends one private turn, once. The player's plan is kept exactly as submitted: no destinations is a
    /// proposal in its own right. Only the final team lock ever spends points.
    /// </summary>
    private void FinishInitialJudgment()
    {
        if (phase != Phase.Initial) return;
        if (InPractice) { FinishPracticeProposal(); return; }
        if (OnlinePlay) { SubmitOnlineForm(); return; }
        if (!FormAnswered()) return; // the plan may be empty, the questions may not
        RecordProposal();
        SubmitSurvey();
        // the branch question is no longer asked: its value stays missing, never guessed from the plan
        initialResponses.Add(new InitialResponse("", survey.LabelOf("proposal_reason"), CopyPlan()));
        draft.Clear();
        liteRouteSlots.Clear();
        if (NextPlayer()) return;
        // All three proposed on the same released map. Nothing more is published when discussion opens.
        Timed(Phase.Discuss, StudyProtocol.InitialDiscussionSeconds);
    }

    private void ContinueAfterIntervention()
    {
        LogInterventionClosed();
        RecordMessageClosed();
        Timed(Phase.Reconsider, StudyProtocol.FurtherDiscussionSeconds);
    }

    private void FinishPreOutcome()
    {
        if (phase != Phase.PreOutcome || !FormAnswered()) return;
        if (OnlineScored) { SubmitOnlineForm(); return; }
        SubmitSurvey();
        // practice only previews this form, so there is no other player to pass it to
        if (InPractice) ResetForm();
        else if (NextPlayer()) return;
        draft.Clear();
        draft.AddRange(finalPlan);
        if (Deploy()) Go(Phase.Result);
        else Go(Phase.FinalPlan, false);
    }

    private void FinishPostOutcome()
    {
        if (phase != Phase.PostOutcome || !FormAnswered()) return;
        if (OnlineScored) { SubmitOnlineForm(); return; }
        SubmitSurvey();
        if (NextPlayer()) return;
        if (game.GameOver) CompleteScenario();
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

    /// <summary>
    /// The last player's last form is in: one score, one completion event, one saved record, then the
    /// result. Reached only from that submission, never from a repaint or a later click.
    /// </summary>
    private void CompleteScenario()
    {
        session.Scores.Add($"{scenario.CurrentScenario.scenarioName}: {game.TotalRescued}/{game.TotalSurvivors}");
        LogEvent("scenario_complete", "scenario", ScenarioLabel(scenario),
            "scenario_index", session.ScenarioIndex, "rescued", game.TotalRescued,
            "total_survivors", game.TotalSurvivors);
        Go(Phase.ScenarioResult);
        RecordScenarioComplete();
        CloseHistory();
        if (!MoreScenarios) FinishResearch("completed", "scenario_finished");
    }

    private bool Deploy()
    {
        if (OnlineScored) return false; // only the room service resolves a scored round
        if (!game.TrySetPlan(draft))
        {
            Tell(SharedRounds ? PlanShortfall() ?? (() => Loc.T("flow.426", "This plan cannot be dispatched. Recheck the destinations.")) :
                () => Loc.T("flow.427", "This plan cannot be dispatched. Recheck destinations and available LP."));
            return false;
        }
        // Bound to the round on screen: a repeated confirmation cannot resolve or grant another round.
        if (!game.ConfirmPlan(game.CurrentDay))
        {
            Tell(() => Loc.T("flow.428", "This round has already been dispatched."));
            return false;
        }
        draft.Clear();
        liteRouteSlots.Clear();
        return true;
    }

    private string Describe(List<ExpeditionAssignment> plan)
    {
        if (plan == null || plan.Count == 0)
            return !SharedRounds ? Loc.T("flow.429", "No expeditions") : FourRounds ? Loc.T("flow.430", "No dispatches") :
                Loc.T("flow.431", "No dispatches (save the balance)");
        if (!SharedRounds) return string.Join(Loc.T("list.semicolon", "; "), plan.Select(r => Loc.T("flow.432", "{0} LP to {1}", r.assignedGroups, Shown(r.targetNodeId))));
        return Loc.T("hud.routeSummary", "{targets} — {price}", Loc.Joined(plan.Select(r => Shown(r.targetNodeId))), Lp(PlanCost(plan)));
    }

    private List<ExpeditionAssignment> CopyPlan() => draft.Select(r => new ExpeditionAssignment
        { targetNodeId = r.targetNodeId, assignedGroups = r.assignedGroups }).ToList();

    private void Load(string scene, Phase sameScenePhase)
    {
        roundRelease = null;
        if (SceneManager.GetActiveScene().name != scene)
            SceneManager.LoadScene(scene);
        else
        {
            game.RestartGame();
            BeginHistory();
            Go(sameScenePhase);
        }
    }

    private void NextScenario()
    {
        if (OnlinePlay) { FinishOnlinePractice(); return; } // the scored round opens for everyone together
        if (InPractice)
        {
            LogPracticeComplete();
            RecordPracticeComplete();
        }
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
        survey.Close();
        formPage = 0;
        missingItem = null;
        missingReveal = 0;
        FrostUi.ResetFocus();
        NodeSelectionManager.Instance?.ClearSelection();
    }

    private void Go(Phase next, bool clearError = true)
    {
        CloseLiteDraft();
        ClearHudInteraction();
        ClearMapGesture();
        FrostUi.ResetFocus();
        pendingBoardAction = null;
        LogAdvisoryTimer(phase, next);
        LogPhaseChange(phase, next);
        RecordPhaseExit(next);
        Phase previous = phase;
        phase = next;
        phaseEnteredAt = Time.unscaledTime;
        if (next == Phase.Initial) CueRelease(); // each proposer sees what the release confirmed
        OpenSurvey(next);
        RecordPhaseEnter(previous);
        scroll = Vector2.zero;
        liteNoteScroll = Vector2.zero;
        showDestinations = false;
        openChoice = null;
        if (clearError) Tell(null);
        if (Event.current != null) GUI.FocusControl(null);
    }

    /// <summary>
    /// Starts a step with a suggested duration. The clock is advisory in every condition: the step's
    /// action is available at once and nothing happens by itself when it reaches zero.
    /// </summary>
    private void Timed(Phase next, int seconds)
    {
        Go(next);
        phaseEnds = Time.unscaledTime + (session.SkipTimers ? 0 : seconds);
        advisorySeconds = seconds;
        advisoryStartedAt = SessionClock;
    }

    private float phaseEnteredAt = -1f;
    private int advisorySeconds;
    private double advisoryStartedAt;

    private string PublicNodeText(string id)
    {
        var view = scenario.View();
        var node = view.Get(id);
        if (node == null) return "";
        string Show(int? value) => value.HasValue ? value.Value.ToString() : "?";
        var childReports = view.ChildrenOf(id)
            .Where(child => child.KnownBranchRemaining.HasValue)
            .Select(child => Loc.T("flow.433", "{0}: {1}", Shown(child.Id), child.KnownBranchRemaining)).ToArray();
        string branchText = node.KnownBranchRemaining.HasValue && node.ParentId != ScenarioSpec.CampId
            ? Loc.T("flow.434", "\nRemaining in this branch: {0}", node.KnownBranchRemaining) : "";
        if (node.KnownRemainingHere.HasValue && childReports.Length > 0)
            branchText += Loc.T("node.next", "\nRemaining by next branch: {0}", string.Join(" | ", childReports));
        string note = Loc.Authored(scenario.GetDefinition(id)?.playerNote);
        if (view.TelescopeVerification)
            // Four-round rules: a site's own cost and distance; its own outcome once reached.
            return Loc.T("flow.436", "Site LP {0} · distance from camp {1}", Show(node.SiteCost), node.Depth) +
                (node.RescuedHere.HasValue ? Loc.T("flow.437", " · {0} rescued here", node.RescuedHere) : "") +
                (string.IsNullOrEmpty(note) ? "" : "\n" + note);
        string cost = view.SharedPathPricing
            ? Loc.T("flow.438", "SITE LP {0} | ROUTE LP {1}", Show(node.SiteCost), view.StandalonePrice(id))
            : Loc.T("flow.439", "DIFF {0}", Show(node.KnownDifficulty));
        return Loc.T("flow.440", "HERE {0} | BEYOND {1} | {2}", Show(node.KnownRemainingHere), Show(node.KnownRemainingBeyond), cost) +
            branchText + (string.IsNullOrEmpty(note) ? "" : "\n" + note);
    }

    private string DiscoveredFrontier()
    {
        var reports = scenario.View().Nodes
            .Where(n => !n.KnownRemainingHere.HasValue && n.KnownBranchRemaining.HasValue &&
                n.ParentId != ScenarioSpec.CampId)
            .Select(n => Loc.T("flow.441", "{0}: {1}", Shown(n.Id), n.KnownBranchRemaining)).ToArray();
        return reports.Length == 0 ? "" :
            Loc.T("node.discovered", "Remaining survivors by discovered branch: {0}", string.Join(" | ", reports));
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
                (scenario.HasRevisedBranchEstimate(report)
                    ? Loc.T("branch.revised", "{0}: {1} revised estimate. {2}", Loc.Branch(report.branchName), scenario.GetBranchEstimate(report), Loc.Authored(report.note))
                    : Loc.T("branch.initial", "{0}: {1} initial estimate. {2}", Loc.Branch(report.branchName), scenario.GetBranchEstimate(report), Loc.Authored(report.note)))));

        // Maps without reports publish exact first-level totals (the practice map).
        return string.Join("\n", scenario.View().ChildrenOf(ScenarioSpec.CampId)
            .Where(node => node.KnownBranchRemaining.HasValue)
            .Select(node => Loc.T("flow.446", "{0}: {1} remaining in branch.", Shown(node.Id), node.KnownBranchRemaining)));
    }

    private string Summary() => game.LastDaySummary.Replace("<b>", "").Replace("</b>", "");

    // ----- Shared-path planning: one pricing rule, read from the committed public view -----

    private static IEnumerable<string> Targets(IEnumerable<ExpeditionAssignment> plan) =>
        plan == null ? Enumerable.Empty<string>() : plan.Select(leg => leg.targetNodeId);

    /// <summary>Joint price of a plan in the committed state (drafts never count as reached).</summary>
    private int PlanCost(IEnumerable<ExpeditionAssignment> plan) => scenario.View().Quote(Targets(plan)).Total;

    /// <summary>Null if the draft fits the balance, otherwise the shortfall message.</summary>
    private string PlanShortfallText() => PlanShortfall()?.Invoke();

    /// <summary>The same with its figures as they are now, in whatever language it is read.</summary>
    private Func<string> PlanShortfall()
    {
        int cost = PlanCost(draft), balance = game.LogisticsRemaining;
        return cost <= balance ? null : () =>
            Loc.T("flow.447", "This plan requires {0} but the team has {1}. Short by {2}.", Lp(cost), Lp(balance), Lp(cost - balance));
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
        Tell(null);
    }
}
