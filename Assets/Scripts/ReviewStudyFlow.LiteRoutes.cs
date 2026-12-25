using System.Collections.Generic;
using CLSR.Simulation;
using UnityEngine;

public sealed partial class ReviewStudyFlow : MonoBehaviour
{
    private readonly Dictionary<string, List<Vector3>> liteTrails = new();
    private readonly Dictionary<string, List<int>> liteRouteEdges = new();
    private readonly List<(string target, int slot)> liteShownRoutes = new();

    // One colour per route number; numbers stay distinct beyond the palette, colours repeat.
    private static readonly Color32[] LiteRoutePalette =
    {
        FrostUiTheme.RouteOrange, FrostUiTheme.RouteGreen, FrostUiTheme.RouteBlue,
        FrostUiTheme.RouteViolet, FrostUiTheme.RouteRose, FrostUiTheme.RouteSand,
    };

    private int LiteSlot(string target) => liteRouteSlots.TryGetValue(target, out int slot) ? slot : 0;
    private static Color LiteRouteColor(int slot) => LiteRoutePalette[((slot % LiteRoutePalette.Length) + LiteRoutePalette.Length) % LiteRoutePalette.Length];

    /// <summary>Routes on the map: the draft while planning, the resolved dispatches on the result screen.</summary>
    private List<(string target, int slot)> LiteShownRoutes()
    {
        liteShownRoutes.Clear();
        if (IsLitePlanning || IsHudPlanning || SharedRounds && (phase == Phase.Intervention || phase == Phase.WaitForSupport))
            foreach (var expedition in draft) liteShownRoutes.Add((expedition.targetNodeId, LiteSlot(expedition.targetNodeId)));
        else if (IsLiteResult && SharedRounds && game.LastOutcome is DayOutcome outcome)
            for (int i = 0; i < outcome.Expeditions.Count; i++) liteShownRoutes.Add((outcome.Expeditions[i].Target, i));
        return liteShownRoutes;
    }

    private void DrawLiteRoutes()
    {
        if (!tacticalRoutesVisible || !UsesLiteBoard || Event.current.type != EventType.Repaint) return;
        DrawRouteStrokes(null);
        if (Camera.main is not Camera camera) return;
        foreach (var (target, slot) in LiteShownRoutes())
        {
            if (!scenario.TryGetSceneNode(target, out var node)) continue;
            Vector3 p = camera.WorldToScreenPoint(node.transform.position);
            FrostUi.Chip(new Vector2(p.x + 8 * LiteScale, Screen.height - p.y - 26 * LiteScale), Loc.T("lite.route", "Route {0}", slot + 1), LiteRouteColor(slot));
        }
    }

    private void DrawHudRoutes()
    {
        if (Event.current.type == EventType.Repaint) DrawRouteStrokes(IsHudPlanning ? previewSite : null);
    }

    // ----- continuous strokes: one polyline per route from camp to its destination
    private readonly RouteStroke strokes = new RouteStroke();
    private readonly List<Vector2> strokePoints = new List<Vector2>(), strokeOffset = new List<Vector2>();
    private readonly List<float> strokeLanes = new List<float>();
    private readonly System.Text.StringBuilder strokeKeyText = new System.Text.StringBuilder();
    private string strokeKey;
    private Matrix4x4 strokeView;
    private Vector2Int strokeScreen;

    private void DrawRouteStrokes(string preview)
    {
        if (Camera.main is not Camera camera) return;
        var routes = LiteShownRoutes();
        strokeKeyText.Clear();
        foreach (var node in scenario.CurrentScenario.nodes)
            if (scenario.Simulation.IsReached(node.nodeId)) strokeKeyText.Append(node.nodeId).Append(' ');
        foreach (var (target, slot) in routes) strokeKeyText.Append(target).Append('#').Append(slot).Append(' ');
        strokeKeyText.Append('|').Append(preview);
        string key = strokeKeyText.ToString();
        Matrix4x4 view = camera.projectionMatrix * camera.worldToCameraMatrix;
        var screen = new Vector2Int(Screen.width, Screen.height);
        if (key != strokeKey || view != strokeView || screen != strokeScreen)
        {
            strokeKey = key;
            strokeView = view;
            strokeScreen = screen;
            BuildRouteStrokes(camera, routes, preview);
        }
        strokes.Draw();
    }

    private void BuildRouteStrokes(Camera camera, List<(string target, int slot)> routes, string preview)
    {
        float size = LiteScale, width = Mathf.Max(3.2f, 4.4f * size), edge = Mathf.Max(1f, 1f * size);
        strokes.Clear();
        // which routes share each stretch of trail (by the site it leads to)
        const int visitedLane = -1;
        liteRouteEdges.Clear();
        foreach (var node in scenario.CurrentScenario.nodes)
            if (scenario.Simulation.IsReached(node.nodeId)) liteRouteEdges[node.nodeId] = new List<int> { visitedLane };
        foreach (var (target, slot) in routes)
            foreach (var node in scenario.GetPathFromCamp(target))
            {
                if (!liteRouteEdges.TryGetValue(node.nodeId, out var lanes)) liteRouteEdges[node.nodeId] = lanes = new List<int>();
                if (!lanes.Contains(slot)) lanes.Add(slot);
            }
        foreach (var lanes in liteRouteEdges.Values) lanes.Sort();

        // completed trail, each stretch once
        foreach (var node in scenario.CurrentScenario.nodes)
        {
            if (!scenario.Simulation.IsReached(node.nodeId)) continue;
            if (Trace(camera, new[] { node.nodeId }, visitedLane, size)) strokes.AddRoute(strokeOffset, FrostUiTheme.VisitedSite, width, edge, FrostUiTheme.Coal);
        }
        foreach (var (target, slot) in routes)
            if (Trace(camera, scenario.GetPathFromCamp(target).ConvertAll(n => n.nodeId), slot, size))
                strokes.AddRoute(strokeOffset, LiteRouteColor(slot), width, edge, FrostUiTheme.Coal);

        if (preview != null)
        {
            // lightly: the trail this click would add, or the trail removing it would give back
            bool removing = InDraft(preview);
            var kept = new HashSet<string>();
            foreach (var (target, _) in routes)
                if (target != preview) foreach (var node in scenario.GetPathFromCamp(target)) kept.Add(node.nodeId);
            foreach (var node in scenario.GetPathFromCamp(preview))
            {
                if (scenario.Simulation.IsReached(node.nodeId) || kept.Contains(node.nodeId)) continue;
                int lane = removing ? LiteSlot(preview) : int.MinValue;
                if (!Trace(camera, new[] { node.nodeId }, lane, size)) continue;
                if (removing) strokes.Add(strokeOffset, FrostUiTheme.Coal, width * .42f);
                else strokes.AddRoute(strokeOffset, new Color(.92f, .94f, .94f, .95f), width * .62f, edge, new Color(.08f, .1f, .12f, .8f));
            }
        }
        strokes.Upload();
    }

    /// <summary>Projects consecutive stretches into one clean line, sliding smoothly between lanes at forks.</summary>
    private bool Trace(Camera camera, IReadOnlyList<string> sites, int lane, float size)
    {
        strokeOffset.Clear();
        strokeLanes.Clear();
        foreach (string id in sites)
        {
            strokePoints.Clear();
            foreach (Vector3 point in GetLiteTrail(id))
            {
                Vector3 p = camera.WorldToScreenPoint(point);
                if (p.z > .1f) strokePoints.Add(new Vector2(p.x, Screen.height - p.y));
            }
            strokes.Clean(strokePoints, .9f * size);
            float offset = 0f;
            if (liteRouteEdges.TryGetValue(id, out var lanes) && lanes.Count > 1 && lanes.Contains(lane))
                offset = (lanes.IndexOf(lane) - (lanes.Count - 1) * .5f) * (lanes.Count <= 2 ? 6.2f : 5.2f) * size;
            for (int i = strokeOffset.Count > 0 ? 1 : 0; i < strokePoints.Count; i++)
            {
                strokeOffset.Add(strokePoints[i]);
                strokeLanes.Add(offset);
            }
        }
        if (strokeOffset.Count < 2) return false;
        // ease lane changes over a short distance so a fork bends instead of stepping
        float reach = 16f * size;
        strokePoints.Clear();
        for (int i = 0; i < strokeOffset.Count; i++)
        {
            float sum = strokeLanes[i], weight = 1f, travelled = 0f;
            for (int k = i - 1; k >= 0 && travelled < reach; k--)
            {
                travelled += (strokeOffset[k + 1] - strokeOffset[k]).magnitude;
                float w = Mathf.Clamp01(1f - travelled / reach);
                sum += strokeLanes[k] * w; weight += w;
            }
            travelled = 0f;
            for (int k = i + 1; k < strokeOffset.Count && travelled < reach; k++)
            {
                travelled += (strokeOffset[k] - strokeOffset[k - 1]).magnitude;
                float w = Mathf.Clamp01(1f - travelled / reach);
                sum += strokeLanes[k] * w; weight += w;
            }
            Vector2 d = strokeOffset[Mathf.Min(i + 1, strokeOffset.Count - 1)] - strokeOffset[Mathf.Max(i - 1, 0)];
            Vector2 n = new Vector2(-d.y, d.x).normalized;
            strokePoints.Add(strokeOffset[i] + n * (sum / weight));
        }
        strokeOffset.Clear();
        strokeOffset.AddRange(strokePoints);
        return true;
    }

    private List<Vector3> GetLiteTrail(string id)
    {
        if (liteTrails.TryGetValue(id, out var points)) return points;
        points = new List<Vector3>();
        liteTrails.Add(id, points);
        var node = scenario.GetDefinition(id);
        if (node == null || !scenario.TryGetSceneNode(id, out var target)) return points;
        string parentId = node.parentNodeId;
        string suffix = (parentId + "_" + id).Replace(" ", "_").Replace("'", "");
        GameObject trail = GameObject.Find("Trail_" + suffix) ?? GameObject.Find("T_" + suffix);
        if (trail != null)
        {
            // The authored map uses both continuous lines and ordered dash segments.
            foreach (LineRenderer renderer in trail.GetComponentsInChildren<LineRenderer>())
            {
                for (int i = 0; i < renderer.positionCount; i++)
                {
                    Vector3 p = renderer.GetPosition(i);
                    points.Add(renderer.useWorldSpace ? p : renderer.transform.TransformPoint(p));
                }
            }
        }
        if (points.Count >= 2) return points;

        points.Clear();
        Transform from = parentId == "Camp" ? GameObject.Find("N00_Camp")?.transform :
            scenario.TryGetSceneNode(parentId, out var parent) ? parent.transform : null;
        if (from != null)
        {
            points.Add(from.position);
            points.Add(target.transform.position);
        }
        return points;
    }

    private static void DrawLiteLine(Vector2 a, Vector2 b, Color color, float width)
    {
        Vector2 d = b - a;
        Matrix4x4 matrix = GUI.matrix;
        GUIUtility.RotateAroundPivot(Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg, a);
        FillLite(new Rect(a.x - .4f, a.y - width / 2f, d.magnitude + .8f, width), color);
        GUI.matrix = matrix;
    }
}
