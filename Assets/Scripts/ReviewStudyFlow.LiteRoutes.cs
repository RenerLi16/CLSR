using System.Collections.Generic;
using CLSR.Simulation;
using UnityEngine;

public sealed partial class ReviewStudyFlow : MonoBehaviour
{
    private readonly Dictionary<string, List<Vector3>> liteTrails = new();
    private readonly Dictionary<string, List<int>> liteRouteEdges = new();
    private readonly List<Vector2> liteProjected = new();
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
        if (IsLitePlanning)
            foreach (var expedition in draft) liteShownRoutes.Add((expedition.targetNodeId, LiteSlot(expedition.targetNodeId)));
        else if (IsLiteResult && SharedRounds && game.LastOutcome is DayOutcome outcome)
            for (int i = 0; i < outcome.Expeditions.Count; i++) liteShownRoutes.Add((outcome.Expeditions[i].Target, i));
        return liteShownRoutes;
    }

    private void DrawLiteRoutes()
    {
        if (!tacticalRoutesVisible || !UsesLiteBoard || Event.current.type != EventType.Repaint ||
            Camera.main is not Camera camera)
            return;
        var routes = LiteShownRoutes();

        liteRouteEdges.Clear();
        const int visitedLane = -1;
        // Each reached site owns its incoming trail. Shared prefixes appear just once.
        foreach (var node in scenario.CurrentScenario.nodes)
            if (scenario.Simulation.IsReached(node.nodeId))
                liteRouteEdges[node.nodeId] = new List<int> { visitedLane };
        foreach (var (target, slot) in routes)
        {
            foreach (var node in scenario.GetPathFromCamp(target))
            {
                if (!liteRouteEdges.TryGetValue(node.nodeId, out var lanes))
                    liteRouteEdges[node.nodeId] = lanes = new List<int>();
                if (!lanes.Contains(slot)) lanes.Add(slot);
            }
        }

        Rect board = LiteMapRect;
        if (board.width <= 0 || board.height <= 0) return;
        GUI.BeginGroup(board);
        float size = LiteScale;
        foreach (var edge in liteRouteEdges)
        {
            liteProjected.Clear();
            foreach (var point in GetLiteTrail(edge.Key))
                liteProjected.Add(ToLiteMap(camera, point, board));

            // Shared trail gets one lane per route so no colour overwrites another.
            List<int> lanes = edge.Value;
            lanes.Sort();
            float spacing = (lanes.Count <= 2 ? 6.4f : 5.0f) * size;
            for (int i = 1; i < liteProjected.Count; i++)
            {
                Vector2 a = liteProjected[i - 1], b = liteProjected[i], d = b - a;
                if (d.sqrMagnitude < .01f) continue;
                Vector2 normal = new Vector2(-d.y, d.x).normalized;
                for (int lane = 0; lane < lanes.Count; lane++)
                {
                    Vector2 offset = normal * ((lane - (lanes.Count - 1) * .5f) * spacing);
                    Color color = lanes[lane] == visitedLane ? (Color)FrostUiTheme.VisitedSite : LiteRouteColor(lanes[lane]);
                    DrawLiteRouteStroke(a + offset, b + offset, color, size);
                }
            }
        }

        foreach (var (target, slot) in routes)
        {
            if (!scenario.TryGetSceneNode(target, out var node)) continue;
            Vector2 point = ToLiteMap(camera, node.transform.position, board);
            // route number on a solid chip, coloured edge = route colour
            FrostUi.Chip(new Vector2(point.x + 8 * size, point.y - 26 * size), "Route " + (slot + 1), LiteRouteColor(slot));
        }
        GUI.EndGroup();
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

    private static Vector2 ToLiteMap(Camera camera, Vector3 point, Rect board)
    {
        Vector3 projected = camera.WorldToScreenPoint(point);
        return new Vector2(projected.x - board.x, Screen.height - projected.y - board.y);
    }

    private static void DrawLiteLine(Vector2 a, Vector2 b, Color color, float width)
    {
        Vector2 d = b - a;
        Matrix4x4 matrix = GUI.matrix;
        GUIUtility.RotateAroundPivot(Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg, a);
        FillLite(new Rect(a.x - .4f, a.y - width / 2f, d.magnitude + .8f, width), color);
        GUI.matrix = matrix;
    }

    private static void DrawLiteRouteStroke(Vector2 a, Vector2 b, Color color, float scale)
    {
        // A clean dark edge makes planned routes legible on bright snow as well as rock.
        DrawLiteLine(a, b, FrostUiTheme.Coal, 6.2f * scale);
        DrawLiteLine(a, b, color, 4.6f * scale);
    }
}
