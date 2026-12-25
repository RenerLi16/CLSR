using CLSR.Simulation;
using UnityEngine;
using UnityEngine.UI;

public class RescuePlanningUI : MonoBehaviour
{
    [Header("Game")]
    [SerializeField]
    private RescueGameController gameController;

    [Header("Text")]
    [SerializeField]
    private Text dayText;

    [SerializeField]
    private Text groupsText;

    [SerializeField]
    private Text selectedText;

    [SerializeField]
    private Text assignmentText;

    [SerializeField]
    private Text rescuedText;

    [SerializeField]
    private Text resultText;

    private static readonly Color PanelColor = Color.white;
    private static readonly Color TextColor = Color.black;
    private static readonly Color ButtonColor = new Color(0.05f, 0.29f, 0.31f, 1f);
    private static readonly Color ButtonTextColor = Color.white;
    private static readonly Color InactiveButtonColor = new Color(0.55f, 0.55f, 0.55f, 1f);

    private const float PanelWidth = 720f;
    private const float PanelHeight = 860f;
    private const int MinFontSize = 16;

    public RectTransform PanelRect { get; private set; }

    private Text todayText;
    private Text beginSearchLabel;
    private Text noteText;
    private Image playerViewButton;
    private Image truthViewButton;
    private ScenarioController scenarioController;

    private GameObject planningContent;
    private GameObject gameOverContent;
    private Text gameOverTitleText;
    private Text gameOverScoreText;

    private void Awake()
    {
        if (gameController == null)
        {
            gameController = GetComponent<RescueGameController>();
        }

        scenarioController = FindAnyObjectByType<ScenarioController>();

        if (dayText == null)
        {
            BuildPrototypeInterface();
        }
    }

    private void Update()
    {
        RefreshDisplay();
    }

    public void AddGroup()
    {
        gameController.AddGroupToSelectedNode();
        RefreshDisplay();
    }

    public void RemoveGroup()
    {
        gameController.RemoveGroupFromSelectedNode();
        RefreshDisplay();
    }

    public void ClearPlan()
    {
        gameController.ClearPlan();
        RefreshDisplay();
    }

    public void BeginSearch()
    {
        gameController.ConfirmPlan();
        RefreshDisplay();
    }

    public void ShowPlayerView()
    {
        DesignerView.TruthVisible = false;
        RefreshDisplay();
    }

    public void ShowDesignerTruth()
    {
        DesignerView.TruthVisible = true;
        RefreshDisplay();
    }

    public void RestartGame()
    {
        gameController.RestartGame();
        RefreshDisplay();
    }

    private void RefreshDisplay()
    {
        if (gameController == null)
        {
            return;
        }

        bool gameOver = gameController.GameOver;

        if (playerViewButton != null)
        {
            playerViewButton.color = DesignerView.TruthVisible ? InactiveButtonColor : ButtonColor;
            truthViewButton.color = DesignerView.TruthVisible ? ButtonColor : InactiveButtonColor;
        }

        if (planningContent != null)
        {
            planningContent.SetActive(!gameOver);
            gameOverContent.SetActive(gameOver);
        }

        if (gameOver)
        {
            gameOverTitleText.text = Loc.T("planning.1380", "SEARCH COMPLETE");
            gameOverScoreText.text =
                Loc.T("planning.score", "{0} OF {1} SURVIVORS RESCUED", gameController.TotalRescued, gameController.TotalSurvivors);
            return;
        }

        dayText.text =
            Loc.T("planning.day", "DAY {0} OF {1}", gameController.CurrentDay, gameController.TotalDays);

        groupsText.text =
            Loc.T("planning.left", "POINTS LEFT: {0}", gameController.LogisticsRemaining);

        todayText.text =
            Loc.T("planning.today", "Today: <b>{0} / {1}</b> points · <b>{2} / {3}</b> expeditions", gameController.PointsPlannedToday, gameController.DailyDeploymentCap, 
                gameController.ExpeditionsPlannedToday, gameController.MaxExpeditionsPerDay) +
            (gameController.PendingLogistics > 0
                ? Loc.T("planning.pending", " · <b>+{0}</b> tomorrow", gameController.PendingLogistics)
                : "");

        beginSearchLabel.text =
            gameController.ExpeditionsPlannedToday > 0
                ? Loc.T("planning.1388", "BEGIN SEARCH")
                : Loc.T("planning.1389", "END DAY");

        rescuedText.text =
            Loc.T("planning.total", "TOTAL RESCUED: {0} / {1}", gameController.TotalRescued, gameController.TotalSurvivors);

        resultText.text =
            Loc.T("planning.1391", "<b>LAST SEARCH</b>\n") +
            gameController.LastDaySummary;

        RescueNode selectedNode = null;

        if (NodeSelectionManager.Instance != null)
        {
            selectedNode =
                NodeSelectionManager.Instance.SelectedNode;
        }

        noteText.text = BuildNodeExplanation(selectedNode);

        if (selectedNode == null)
        {
            selectedText.text = Loc.T("planning.1392", "SELECTED LOCATION: <b>NONE</b>");
            assignmentText.text =
                Loc.T("planning.1393", "Status: <b>No location selected</b>\n") +
                Loc.T("planning.1394", "Points assigned: <b>0</b>");
            return;
        }

        selectedText.text =
            Loc.T("planning.selected", "SELECTED LOCATION: <b>{0}</b>", Loc.Authored(selectedNode.nodeId).ToUpper());
        assignmentText.text = BuildSelectedNodeDetails(selectedNode);
    }

    private string BuildNodeExplanation(RescueNode node)
    {
        bool truth = DesignerView.TruthVisible;
        string truthColor = "<color=#" + DesignerView.TruthOnLightHex + ">";

        if (node == null)
        {
            return truth
                ? truthColor + Loc.T("planning.1396", "Designer truth is visible. Select a node for its hidden values.</color>")
                : Loc.T("planning.1397", "Select a node to see what players know about it.");
        }

        RescueNodeDefinition definition =
            scenarioController != null ? scenarioController.GetDefinition(node.nodeId) : null;

        if (truth)
        {
            string truthNote =
                Loc.Current.IsSource && definition != null && !string.IsNullOrWhiteSpace(definition.truthNote)
                    ? definition.truthNote
                    : Loc.T("planning.truth", "DIFF {0} · HERE {1}.", node.difficulty, node.survivorCount);

            return truthColor + Loc.T("planning.1400", "<b>Truth:</b> ") + truthNote + "</color>";
        }

        string playerNote =
            definition != null && !string.IsNullOrWhiteSpace(definition.playerNote)
                ? Loc.Authored(definition.playerNote)
                : Loc.T("planning.1401", "No report for this location.");

        return Loc.T("planning.1402", "<b>Intel:</b> ") + playerNote;
    }

    private string BuildSelectedNodeDetails(RescueNode node)
    {
        int assignedGroups =
            gameController.GetAssignedGroups(node.nodeId);
        string assigned = Loc.T("old.points", "Points assigned: <b>{points}</b>", assignedGroups);

        if (!node.explored)
        {
            return
                Loc.T("planning.1403", "Status: <b>Unexplored</b>\n") + assigned;
        }

        if (!node.reached)
        {
            return
                (scenarioController.Spec.CumulativeCosts
                    ? Loc.T("planning.cost", "Status: <b>Blocked · crossing cost {0} points</b>", node.difficulty)
                    : Loc.T("planning.needs", "Status: <b>Blocked · needs {0} points</b>", node.difficulty)) +
                "\n" + assigned;
        }

        return
            Loc.T("planning.1410", "Status: <b>Passed</b>") + "\n" + assigned;
    }

    private void BuildPrototypeInterface()
    {
        GameObject canvasObject = new GameObject(
            "GameUI",
            typeof(RectTransform),
            typeof(Canvas),
            typeof(CanvasScaler),
            typeof(GraphicRaycaster)
        );

        Canvas canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;

        CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        GameObject panel = CreateUIObject("PlanningPanel", canvasObject.transform);
        Image panelImage = panel.AddComponent<Image>();
        panelImage.color = PanelColor;

        RectTransform panelRect = panel.GetComponent<RectTransform>();
        panelRect.anchorMin = Vector2.zero;
        panelRect.anchorMax = Vector2.zero;
        panelRect.pivot = Vector2.zero;
        panelRect.anchoredPosition = new Vector2(30f, 30f);
        panelRect.sizeDelta = new Vector2(PanelWidth, PanelHeight);
        PanelRect = panelRect;

        planningContent = CreateStretchContainer("PlanningContent", panel.transform);
        gameOverContent = CreateStretchContainer("GameOverContent", panel.transform);

        const float pad = 32f;
        const float contentWidth = PanelWidth - pad * 2f;
        const float gap = 12f;
        const float buttonHeight = 66f;

        dayText = CreateText(planningContent.transform, "DayText", pad, -26f, 330f, 56f, false, 44, TextAnchor.MiddleLeft, true);
        groupsText = CreateText(planningContent.transform, "GroupsText", pad + 330f, -26f, contentWidth - 330f, 56f, false, 32, TextAnchor.MiddleRight, true);

        todayText = CreateText(planningContent.transform, "TodayText", pad, -86f, contentWidth, 38f, false, 26);

        selectedText = CreateText(planningContent.transform, "SelectedText", pad, -142f, contentWidth, 46f, false, 32);
        assignmentText = CreateText(planningContent.transform, "AssignmentText", pad, -194f, contentWidth, 84f, true, 29, TextAnchor.UpperLeft);

        noteText = CreateText(planningContent.transform, "NoteText", pad, -284f, contentWidth, 80f, true, 24, TextAnchor.UpperLeft);
        noteText.color = new Color(0.27f, 0.27f, 0.27f, 1f);

        rescuedText = CreateText(planningContent.transform, "RescuedText", pad, -372f, contentWidth, 50f, false, 36, TextAnchor.MiddleLeft, true);

        float buttonsTop = pad + buttonHeight * 2f + gap;
        float resultTop = 440f;
        resultText = CreateText(planningContent.transform, "ResultText", pad, -resultTop, contentWidth, PanelHeight - resultTop - buttonsTop - 24f, true, 28, TextAnchor.UpperLeft);

        float smallWidth = (contentWidth - gap * 2f) / 3f;
        CreateButton(planningContent.transform, "RemoveGroupButton", Loc.T("planning.1411", "- POINT"), pad, pad + buttonHeight + gap, smallWidth, buttonHeight, RemoveGroup);
        CreateButton(planningContent.transform, "AddGroupButton", Loc.T("planning.1412", "+ POINT"), pad + smallWidth + gap, pad + buttonHeight + gap, smallWidth, buttonHeight, AddGroup);
        CreateButton(planningContent.transform, "ClearPlanButton", Loc.T("planning.1413", "CLEAR PLAN"), pad + (smallWidth + gap) * 2f, pad + buttonHeight + gap, smallWidth, buttonHeight, ClearPlan);
        beginSearchLabel = CreateButton(planningContent.transform, "BeginSearchButton", Loc.T("planning.1388", "BEGIN SEARCH"), pad, pad, contentWidth, buttonHeight, BeginSearch, 34)
            .GetComponentInChildren<Text>();

        gameOverTitleText = CreateText(gameOverContent.transform, "GameOverTitle", pad, -180f, contentWidth, 70f, false, 46, TextAnchor.MiddleCenter, true);
        gameOverScoreText = CreateText(gameOverContent.transform, "GameOverScore", pad, -270f, contentWidth, 110f, true, 36, TextAnchor.MiddleCenter);
        CreateButton(gameOverContent.transform, "RestartButton", Loc.T("planning.1414", "RESTART"), (PanelWidth - 420f) / 2f, 110f, 420f, 72f, RestartGame, 34);
        gameOverContent.SetActive(false);

        if (DesignerView.Available)
        {
            // Player view / Designer truth toggle, just above the panel.
            const float toggleHeight = 56f;
            float toggleY = 30f + PanelHeight + 10f;
            float toggleWidth = (PanelWidth - gap) / 2f;

            playerViewButton = CreateButton(canvasObject.transform, "PlayerViewButton", Loc.T("planning.1415", "PLAYER VIEW"), 30f, toggleY, toggleWidth, toggleHeight, ShowPlayerView, 26)
                .GetComponent<Image>();
            truthViewButton = CreateButton(canvasObject.transform, "DesignerTruthButton", Loc.T("planning.1416", "DESIGNER TRUTH"), 30f + toggleWidth + gap, toggleY, toggleWidth, toggleHeight, ShowDesignerTruth, 26)
                .GetComponent<Image>();
        }
    }

    private static GameObject CreateStretchContainer(string objectName, Transform parent)
    {
        GameObject container = CreateUIObject(objectName, parent);
        RectTransform rect = container.GetComponent<RectTransform>();
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        return container;
    }

    private static GameObject CreateUIObject(string objectName, Transform parent)
    {
        GameObject result = new GameObject(objectName, typeof(RectTransform));
        result.transform.SetParent(parent, false);
        return result;
    }

    private static Text CreateText(
        Transform parent,
        string objectName,
        float x,
        float y,
        float width,
        float height,
        bool wrap = false,
        int fontSize = 21,
        TextAnchor alignment = TextAnchor.MiddleLeft,
        bool bold = false
    )
    {
        GameObject textObject = CreateUIObject(objectName, parent);
        Text text = textObject.AddComponent<Text>();
        text.font = ReviewStudyFlow.StudyFont;
        text.fontSize = fontSize;
        text.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
        text.supportRichText = true;
        text.color = TextColor;
        text.alignment = alignment;
        text.raycastTarget = false;
        // Wrap/truncate inside the rect and shrink the font if the text
        // would not otherwise fit, so nothing spills out of the panel.
        text.horizontalOverflow = HorizontalWrapMode.Wrap;
        text.verticalOverflow = VerticalWrapMode.Truncate;
        text.resizeTextForBestFit = true;
        text.resizeTextMinSize = MinFontSize;
        text.resizeTextMaxSize = fontSize;

        RectTransform rect = textObject.GetComponent<RectTransform>();
        rect.anchorMin = new Vector2(0f, 1f);
        rect.anchorMax = new Vector2(0f, 1f);
        rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = new Vector2(x, y);
        rect.sizeDelta = new Vector2(width, height);

        return text;
    }

    private static Button CreateButton(
        Transform parent,
        string objectName,
        string label,
        float x,
        float y,
        float width,
        float height,
        UnityEngine.Events.UnityAction action,
        int fontSize = 30
    )
    {
        GameObject buttonObject = CreateUIObject(objectName, parent);
        Image image = buttonObject.AddComponent<Image>();
        image.color = ButtonColor;

        Button button = buttonObject.AddComponent<Button>();
        button.targetGraphic = image;
        button.onClick.AddListener(action);

        RectTransform rect = buttonObject.GetComponent<RectTransform>();
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.zero;
        rect.pivot = Vector2.zero;
        rect.anchoredPosition = new Vector2(x, y);
        rect.sizeDelta = new Vector2(width, height);

        GameObject labelObject = CreateUIObject("Label", buttonObject.transform);
        Text labelText = labelObject.AddComponent<Text>();
        labelText.font = ReviewStudyFlow.StudyFont;
        labelText.text = label;
        labelText.fontSize = fontSize;
        labelText.fontStyle = FontStyle.Bold;
        labelText.resizeTextForBestFit = true;
        labelText.resizeTextMinSize = MinFontSize;
        labelText.resizeTextMaxSize = fontSize;
        labelText.raycastTarget = false;
        labelText.color = ButtonTextColor;
        labelText.alignment = TextAnchor.MiddleCenter;

        RectTransform labelRect = labelObject.GetComponent<RectTransform>();
        labelRect.anchorMin = Vector2.zero;
        labelRect.anchorMax = Vector2.one;
        labelRect.offsetMin = Vector2.zero;
        labelRect.offsetMax = Vector2.zero;

        return button;
    }
}
