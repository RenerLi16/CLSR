using System.Collections.Generic;
using System.Linq;
using CLSR.Simulation;
using UnityEngine;

public sealed partial class ReviewStudyFlow
{
    private readonly Dictionary<string, int> liteRouteSlots = new();
    private RescueNode liteDestination;
    private int liteDraftPoints = 1;
    private GUIStyle liteText, liteSmall, liteCaption, liteHeading, liteNumber, liteTimer,
        liteSupplyLabel, liteDayLabel, liteMeterCaption, liteArrowLabel;
    private float liteStyleScale;
    private int liteStyleLanguage = -1;
    private Texture2D liteArrowMask, liteArrowEtch, liteLogisticsMask, liteEdgeShade;

    private bool IsLitePlanning => phase == Phase.Practice || phase == Phase.Discuss ||
        phase == Phase.Reconsider || phase == Phase.FinalPlan;
    private bool IsLiteResult => phase == Phase.PracticeResult || phase == Phase.Result;
    private bool UsesLiteBoard => !UsesHud && (IsLitePlanning || IsLiteResult);
    private float LiteScale => FrostUi.ScaleForScreen(.55f);
    private float LitePad => 14f * LiteScale;
    private float LiteTop => 139f * LiteScale;
    private float LiteBottom => 65f * LiteScale;
    private float LiteRail => 0f; // the side column starts at the window edge so the map gets the width
    private float LiteSideWidth => (IsLiteResult ? 326f : 312f) * LiteScale;
    private float LiteMessageHeight => 0f; // the reconsider message now lives in the side column
    // Planning UI: the Lite board (header, side panel, bottom controls) is the default; the
    // tactical HUD overlay is kept behind this switch.
    private const bool UseTacticalHud = false;

    // The Lite board reserves its header, the side column and the bottom control row, and the
    // camera fits the map into the space left between them. The tactical overlay fits the map
    // to the whole viewport instead.
    private Rect LiteMapRect => UseTacticalHud
        ? new Rect(0f, 0f, Screen.width, Screen.height)
        : Rect.MinMaxRect(LitePad + LiteRail + LiteSideWidth + LitePad, LiteTop + LiteMessageHeight,
            Screen.width - LitePad, Screen.height - LiteBottom);

    private void OpenLiteDraft(RescueNode node)
    {
        if (node == null || node.nodeId == "Camp") return;
        var selection = NodeSelectionManager.Instance;
        if (selection != null && selection.SelectedNode != node) selection.SelectNode(node);
        liteDestination = node;
        liteDraftPoints = draft.Find(leg => leg.targetNodeId == node.nodeId)?.assignedGroups ?? 1;
        Tell(null);
    }

    private void CloseLiteDraft()
    {
        if (liteDestination != null) NodeSelectionManager.Instance?.ClearSelection();
        liteDestination = null;
        liteDraftPoints = 1;
    }

    private int LiteDraftMax(ExpeditionAssignment current)
    {
        // Shared-path rules: no per-team allocation; the whole balance is available to the plan.
        if (SharedRounds) return game.GameOver ? 0 : game.LogisticsRemaining;
        if (current == null && draft.Count >= game.MaxExpeditionsPerDay) return 0;
        return Mathf.Max(0, Mathf.Min(game.DailyDeploymentCap, game.LogisticsRemaining) -
            draft.Sum(leg => leg.assignedGroups) + (current?.assignedGroups ?? 0));
    }

    private void SaveLiteDraft(string id, ExpeditionAssignment current, int max)
    {
        if (liteDraftPoints < 1 || liteDraftPoints > max) return;
        if (current == null)
        {
            liteRouteSlots[id] = NextRouteSlot();
            draft.Add(new ExpeditionAssignment { targetNodeId = id, assignedGroups = liteDraftPoints });
        }
        else current.assignedGroups = liteDraftPoints;
        Tell(null);
        CloseLiteDraft();
    }

    /// <summary>The lowest route number not used by the current draft (any number of dispatches).</summary>
    private int NextRouteSlot()
    {
        int slot = 0;
        while (liteRouteSlots.ContainsValue(slot)) slot++;
        return slot;
    }

    private void DrawLiteReadableNote(Rect rect, string value)
    {
        if (FrostUi.Height(value, liteText, rect.width) <= rect.height)
            LabelLite(rect, value, liteText);
        else
        {
            Rect content = new(0, 0, rect.width - 21, FrostUi.Height(value, liteText, rect.width - 21));
            liteNoteScroll = GUI.BeginScrollView(rect, liteNoteScroll, content);
            LabelLite(content, value, liteText);
            GUI.EndScrollView();
        }
    }

    private Vector2 liteNoteScroll;

    private Rect LiteSideRect => Rect.MinMaxRect(LitePad + LiteRail, LiteMapRect.y + 4 * LiteScale,
        LitePad + LiteRail + LiteSideWidth, LiteMapRect.yMax - 3 * LiteScale);

    private int LiteSecondsRemaining => OnlineScored ? Room.SecondsLeft : Mathf.Max(0, Mathf.CeilToInt(phaseEnds - Time.unscaledTime));

    private void AdvanceLiteBoard()
    {
        if (OnlineScored) return; // shared steps belong to the room service
        CloseLiteDraft();
        liteNoteScroll = Vector2.zero;
        switch (phase)
        {
            case Phase.Practice:
                if (Deploy()) Go(Phase.PracticeResult);
                break;
            case Phase.PracticeResult: NextScenario(); break;
            case Phase.Discuss when SharedRounds && PlanShortfallText() != null:
            case Phase.FinalPlan when SharedRounds && PlanShortfallText() != null:
                Tell(PlanShortfall()); // stays editable; nothing is locked or sent
                break;
            case Phase.Discuss:
                provisional = CopyPlan();
                CaptureProvisionalLock();
                LogPlanLocked("provisional_plan_locked", provisional);
                RecordLock("provisional_lock", Pressed);
                StartIntervention();
                break;
            case Phase.Reconsider:
                RecordLock("reconsider_done", Pressed);
                Go(Phase.FinalPlan);
                break;
            case Phase.FinalPlan:
                finalPlan = CopyPlan();
                finalShown = draft.OrderBy(leg => LiteSlot(leg.targetNodeId)).Select(leg => leg.targetNodeId).ToArray();
                CaptureFinalLock();
                LogPlanLocked("final_plan_locked", finalPlan);
                RecordLock("final_lock", Pressed)?.Set("provisional_changed", !SameTargets(provisional, finalPlan));
                if (InPractice) Go(Phase.PreOutcome); // the preview of the survey, on the same screen
                else BeginForms(Phase.PreOutcome);
                break;
            case Phase.Result:
                if (InPractice) Go(Phase.PracticeResult);
                else BeginForms(Phase.PostOutcome);
                break;
        }
    }

    private void EnsureLiteStyles()
    {
        int size = Mathf.Max(18, Mathf.RoundToInt(21f * LiteScale));
        if (liteText != null && liteStyleScale == LiteScale && liteStyleLanguage == Loc.Revision) return;
        liteStyleScale = LiteScale;
        liteStyleLanguage = Loc.Revision;
        liteText = new GUIStyle(GUI.skin.label) { font = FrostUi.SansFont, fontStyle = FontStyle.Normal,
            fontSize = size, wordWrap = true, richText = false,
            normal = { textColor = FrostUiTheme.Enamel }, padding = new RectOffset(0, 0, 0, 0) };
        liteSmall = new GUIStyle(liteText) { fontSize = Mathf.Max(14, Mathf.RoundToInt(size * .82f)),
            normal = { textColor = FrostUiTheme.Frost } };
        liteCaption = new GUIStyle(liteSmall);
        liteHeading = new GUIStyle(liteText) { font = FrostUi.SlabFont, fontSize = Mathf.RoundToInt(size * 1.19f) };
        liteNumber = new GUIStyle(liteHeading) { fontSize = Mathf.RoundToInt(78f * LiteScale),
            alignment = TextAnchor.MiddleLeft, wordWrap = false };
        liteSupplyLabel = new GUIStyle(liteText) { fontSize = Mathf.RoundToInt(28f * LiteScale) };
        liteDayLabel = new GUIStyle(liteText) { fontSize = Mathf.RoundToInt(22f * LiteScale) };
        liteMeterCaption = new GUIStyle(liteCaption) { fontSize = Mathf.Max(12, Mathf.RoundToInt(14f * LiteScale)) };
        liteTimer = new GUIStyle(liteHeading) { fontSize = Mathf.RoundToInt(size * 1.9f) };
        liteArrowLabel = new GUIStyle(liteText) { font = FrostUi.SansStrongFont, alignment = TextAnchor.MiddleCenter };
        if (liteArrowMask == null)
            liteArrowMask = LiteMask(160, 40, (x, y) => FrostUiTheme.ArrowInterior(x, y) ? (byte)255 : (byte)0);
        if (liteArrowEtch == null) liteArrowEtch = LiteMask(160, 40, FrostUiTheme.ArrowEtch);
        if (liteLogisticsMask == null) liteLogisticsMask = LiteMask(32, 32, FrostUiTheme.LogisticsMark);
        if (liteEdgeShade == null) liteEdgeShade = LiteMask(128, 128, FrostUiTheme.EdgeShade);
        EnsureFrostPanelStyles();
    }

    internal static Font StudyFont => FrostUi.SlabFont;

    private static Texture2D LiteMask(int width, int height, System.Func<int, int, byte> opacity)
    {
        var result = new Texture2D(width, height, TextureFormat.RGBA32, false) {
            filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
        var pixels = new Color32[width * height];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                pixels[y * width + x] = new Color32(255, 255, 255, opacity(x, y));
        result.SetPixels32(pixels);
        result.Apply(false, true);
        return result;
    }

    private static void FillLite(Rect rect, Color color) => TintLiteTexture(rect, Texture2D.whiteTexture, color);
    private void DrawFrostRule(float x, float y, float width, int divisions)
    {
        if (Event.current.type != EventType.Repaint || width <= 0) return;
        float s = LiteScale;
        float edge = Mathf.Min(width * .20f, 12 * s);
        float gap = Mathf.Min(width * .05f, 4 * s);
        FillLite(new Rect(x, y, edge, 1), FrostUiTheme.Steel);
        FillLite(new Rect(x + edge + gap, y, width - 2 * (edge + gap), 1), FrostUiTheme.Steel);
        FillLite(new Rect(x + width - edge, y, edge, 1), FrostUiTheme.Steel);
        if (divisions <= 0) return;
        for (int i = 0; i <= divisions; i++)
            FillLite(new Rect(x + width * i / divisions, y + 2, 1, (i % 4 == 0 ? 6 : 3) * s),
                i % 4 == 0 ? FrostUiTheme.Frost : FrostUiTheme.Steel);
    }

    private void DrawFrostMeterTicks(Rect bar, int total)
    {
        if (Event.current.type != EventType.Repaint || total <= 0) return;
        int divisions = Mathf.Min(total, 12);
        float s = LiteScale;
        for (int i = 0; i <= divisions; i++)
        {
            bool terminal = i == 0 || i == divisions;
            FillLite(new Rect(bar.xMax + 3 * s, bar.y + bar.height * i / divisions, (terminal ? 10 : 5) * s, 1),
                terminal ? FrostUiTheme.Frost : FrostUiTheme.Steel);
        }
    }

    private static void TintLiteTexture(Rect rect, Texture texture, Color color)
    {
        Color previous = GUI.color;
        GUI.color = color;
        GUI.DrawTexture(rect, texture);
        GUI.color = previous;
    }
    private static void TintLite(Rect rect, string text, GUIStyle style, Color color) =>
        LabelLite(rect, text, style, color);

    private static void LabelLite(Rect rect, string text, GUIStyle style, Color? color = null, bool outline = false)
    {
        if (Event.current.type != EventType.Repaint || rect.width <= 0 || rect.height <= 0) return;
        // Draw every label in the normal state, even when its button is hovered or pressed.
        GUIContent content = new(FrostUi.Wrapped(text, style, rect.width));
        Color previous = style.normal.textColor;
        if (outline)
        {
            style.normal.textColor = FrostUiTheme.Coal;
            float offset = style.fontSize >= 40 ? 2f : 1f;
            style.Draw(new Rect(rect.x - offset, rect.y, rect.width, rect.height), content, false, false, false, false);
            style.Draw(new Rect(rect.x + offset, rect.y, rect.width, rect.height), content, false, false, false, false);
            style.Draw(new Rect(rect.x, rect.y - offset, rect.width, rect.height), content, false, false, false, false);
            style.Draw(new Rect(rect.x, rect.y + offset, rect.width, rect.height), content, false, false, false, false);
        }
        style.normal.textColor = color ?? previous;
        style.Draw(rect, content, false, false, false, false);
        style.normal.textColor = previous;
    }
}
