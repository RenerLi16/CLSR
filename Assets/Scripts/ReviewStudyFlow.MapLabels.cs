using System.Collections.Generic;
using System.Linq;
using CLSR.Simulation;
using UnityEngine;

// Map lettering for the telescope rules, arranged as one set so nothing collides: Camp, a badge with the
// public price at the right of every site, the compact branch signs (which open into a fuller card) and
// the route preview. The arrangement depends only on the view and on public facts. Pointing, choosing,
// drafting and opening a card never move a label. Public values only.
public sealed partial class ReviewStudyFlow
{
    /// <summary>The site names players read on this map, for stable IDs. Translate only when text is drawn.</summary>
    private SiteNames Names => scenario != null && scenario.Spec != null ? SiteNames.For(scenario.Spec.RulesetId) : SiteNames.Stable;
    /// <summary>A1 and the like are the same in every language; the older maps name their sites in words.</summary>
    private string Shown(string id) => Loc.Authored(Names.Site(id));

    private string BadgeAt(Vector2 pointer)
    {
        foreach (var badge in siteBadges) if (badge.Value.Contains(pointer)) return badge.Key;
        return null;
    }

    private readonly Dictionary<string, Rect> siteBadges = new Dictionary<string, Rect>();
    private readonly Dictionary<string, Rect> branchLabels = new Dictionary<string, Rect>();
    private readonly Dictionary<string, Transform> signAnchors = new Dictionary<string, Transform>();
    private Transform campAnchor;
    private string expandedBranch;
    private bool branchPinned;
    private Rect expandedRect;
    private float releaseCueUntil;

    /// <summary>The standard flow letters this map itself; the world-space signs stay as framing anchors only.</summary>
    public static bool DrawsMapLabels => active != null && active.scenario != null && active.scenario.IsReady &&
        active.scenario.Spec.TelescopeVerification;

    private void ExpandBranch(string root, bool pinned)
    {
        expandedBranch = root;
        branchPinned = pinned && root != null;
        if (root == null) expandedRect = default;
    }

    /// <summary>A deliberate press on a sign: opens its branch, switches to it, or closes it when it is already open.</summary>
    private void PressBranch(string root, string source)
    {
        if (branchPinned && expandedBranch == root) { CloseBranch(source); return; }
        string action = branchPinned && expandedBranch != null ? "switch" : "pin";
        ExpandBranch(root, true);
        RecordBranchCard(action, root, source);
    }

    private void CloseBranch(string source)
    {
        string root = expandedBranch;
        bool was = branchPinned;
        ExpandBranch(null, false);
        if (was && root != null) RecordBranchCard("close", root, source);
    }

    /// <summary>Unreached sites in dark blue, set per scene on the sites' own material instances.</summary>
    private void ColorSites()
    {
        foreach (RescueNodeDefinition node in scenario.CurrentScenario.nodes)
            if (scenario.TryGetSceneNode(node.nodeId, out RescueNode site)) site.UseSiteColors(FrostUiTheme.Site, FrostUiTheme.SiteSelected);
    }

    // ------------------------------------------------------------------ the open branch on the map
    private readonly BranchOutline groupOutline = new BranchOutline();
    private readonly RouteStroke groupStrokes = new RouteStroke();
    private string groupRoot, groupKey;
    private Matrix4x4 groupView;
    private Rect groupBounds;

    /// <summary>
    /// The branch's sites by public parent links: its first site and everything beyond it, reached or not.
    /// Camp, the trail from Camp and the other branches are never part of it.
    /// </summary>
    private static List<string> BranchMembers(PublicView view, string root)
    {
        var members = new List<string>();
        if (view.Get(root) == null) return members;
        members.Add(root);
        for (int i = 0; i < members.Count; i++) members.AddRange(view.ChildrenOf(members[i]).Select(child => child.Id));
        return members;
    }

    /// <summary>One padded outline around the open branch, under every label, route and control. Takes no input.</summary>
    private void DrawBranchGroup()
    {
        if (Event.current.type != EventType.Repaint) return;
        string open = OutlinedBranch;
        bool strong = branchPinned || open != expandedBranch;
        if (open == null || !(Camera.main is Camera camera)) { groupRoot = groupKey = null; groupBounds = default; return; }
        Rect map = HudMapRect;
        string key = open + (strong ? "|pinned|" : "|") + Screen.width + "x" + Screen.height;
        Matrix4x4 view = camera.projectionMatrix * camera.worldToCameraMatrix;
        if (key != groupKey || view != groupView)
        {
            groupKey = key;
            groupView = view;
            groupRoot = open;
            BuildBranchGroup(camera, map, strong);
        }
        groupStrokes.Draw();
    }

    private void BuildBranchGroup(Camera camera, Rect map, bool strong)
    {
        float s = FrostUi.S, mark = Mathf.Max(11f, 13f * s);
        PublicView view = HudView;
        List<string> members = BranchMembers(view, groupRoot);
        var sites = new List<Vector2>();
        var others = new List<Vector2>();
        var trails = new List<List<Vector2>>();
        foreach (PublicNode node in view.Nodes)
            if (scenario.TryGetSceneNode(node.Id, out RescueNode scene) && Project(camera, scene.transform.position, out Vector2 at))
                (members.Contains(node.Id) ? sites : others).Add(at);
        campAnchor ??= GameObject.Find("N00_Camp")?.transform;
        if (campAnchor != null && Project(camera, campAnchor.position, out Vector2 camp)) others.Add(camp);
        foreach (string id in members)
        {
            if (id == groupRoot) continue; // its trail comes from Camp
            var trail = new List<Vector2>();
            foreach (Vector3 point in GetLiteTrail(id)) if (Project(camera, point, out Vector2 at)) trail.Add(at);
            groupStrokes.Clean(trail, 2.5f * s);
            if (trail.Count >= 2) trails.Add(trail);
        }
        groupOutline.Build(sites, trails, others, map, mark * 1.75f, mark * 1.1f, mark * 1.5f);
        groupBounds = groupOutline.Bounds;
        groupStrokes.Clear();
        Color ink = FrostUiTheme.Group;
        var wash = new Color(ink.r, ink.g, ink.b, strong ? .20f : .12f);
        foreach (List<Vector2> piece in groupOutline.Fill) groupStrokes.AddPolygon(piece, wash);
        float line = Mathf.Max(2.4f, (strong ? 3.2f : 2.4f) * s);
        foreach (List<Vector2> loop in groupOutline.Loops)
        {
            groupStrokes.AddLoop(loop, new Color(.95f, .98f, 1f, .92f), line + 3f * s);
            groupStrokes.AddLoop(loop, ink, line);
        }
        foreach (Vector2 at in sites)
            if (map.Contains(at)) Ring(groupStrokes, at, mark * 1.18f, mark * .92f, ink, Mathf.Max(2f, 2.2f * s));
        groupStrokes.Upload();
    }

    private static readonly List<Vector2> ringPoints = new List<Vector2>();
    private static void Ring(RouteStroke strokes, Vector2 centre, float rx, float ry, Color color, float width)
    {
        ringPoints.Clear();
        for (int i = 0; i < 28; i++)
        {
            float a = i / 28f * 2f * Mathf.PI;
            ringPoints.Add(centre + new Vector2(Mathf.Cos(a) * rx, Mathf.Sin(a) * ry));
        }
        strokes.AddLoop(ringPoints, color, width);
    }

    private bool IsPointerOverBranchLabel(Vector2 pointer)
    {
        if (expandedBranch != null && expandedRect.Contains(pointer)) return true;
        foreach (Rect label in branchLabels.Values) if (label.Contains(pointer)) return true;
        return false;
    }

    /// <summary>Press a sign to open its branch and press it again to close it. Empty ground closes it on release (HandleMapPointer).</summary>
    private void HandleBranchPointer(Event input)
    {
        if (helpOpen || input.type != EventType.MouseDown || input.button != 0 || OverReport(input.mousePosition)) return;
        foreach (var label in branchLabels)
        {
            if (!label.Value.Contains(input.mousePosition)) continue;
            PressBranch(label.Key, "map");
            input.Use();
            return;
        }
        if (expandedBranch == null || !expandedRect.Contains(input.mousePosition)) return;
        if (!branchPinned) PressBranch(expandedBranch, "map"); // a tap on the previewed card keeps it
        input.Use();
    }

    private static bool Project(Camera camera, Vector3 world, out Vector2 point)
    {
        Vector3 p = camera.WorldToScreenPoint(world);
        point = new Vector2(p.x, Screen.height - p.y);
        return p.z > 0f;
    }

    private Transform SignAnchor(BranchReport branch)
    {
        if (signAnchors.TryGetValue(branch.rootNodeId, out Transform anchor) && anchor != null) return anchor;
        foreach (BranchSign sign in FindObjectsByType<BranchSign>(FindObjectsSortMode.None))
            if (sign.BranchName == branch.branchName) return signAnchors[branch.rootNodeId] = sign.transform;
        return null;
    }

    private void DrawMapLabels(Rect map, bool interactive)
    {
        FrostUi.EnsureHud();
        if (interactive) HandleBranchPointer(Event.current);
        if (Event.current.type == EventType.Repaint && Camera.main is Camera camera && map.width > 60f && map.height > 60f)
            LayoutMapLabels(camera, map, interactive);
        if (!interactive) return;

        // keyboard stops: every site, then every branch label
        string siteFocus = null, branchFocus = null;
        bool planning = IsHudPlanning, choosing = phase == Phase.TelescopeSelect;
        if ((planning || choosing) && !helpOpen)
            foreach (RescueNodeDefinition node in scenario.CurrentScenario.nodes)
            {
                string id = node.nodeId;
                if (id == ScenarioSpec_CampId) continue;
                bool shown = siteBadges.TryGetValue(id, out Rect badge);
                if (FrostUi.KeyTarget(badge, shown, out bool focused))
                    pendingBoardAction = () => { if (planning) ToggleOnMap(id, "keyboard"); else ChooseTelescopeSite(id, "keyboard"); };
                if (!focused) continue;
                siteFocus = id;
                if (Event.current.type == EventType.Repaint) FrostUi.FocusRing(badge);
            }
        if (!helpOpen)
            foreach (BranchReport branch in scenario.CurrentScenario.branches)
            {
                string root = branch.rootNodeId;
                bool shown = branchLabels.TryGetValue(root, out Rect label);
                if (FrostUi.KeyTarget(label, shown, out bool focused))
                    pendingBoardAction = () => PressBranch(root, "keyboard");
                if (focused) branchFocus = root;
            }
        if (Event.current.type != EventType.Repaint) return;
        focusedSite = siteFocus;
        UpdateBranchHover(branchFocus);
    }

    private void UpdateBranchHover(string focused)
    {
        if (branchPinned || helpOpen) return;
        string hovered = focused;
        if (hovered == null && frostPopupPointer is Vector2 pointer && !mapDragging && !IsPointerGuarded(pointer))
        {
            // entering the open card keeps it; leaving both closes it
            if (expandedBranch != null && expandedRect.Contains(pointer)) hovered = expandedBranch;
            else
                foreach (var label in branchLabels)
                    if (label.Value.Contains(pointer)) hovered = label.Key;
        }
        if (hovered == expandedBranch) return;
        expandedBranch = hovered;
        if (hovered == null) expandedRect = default;
    }

    // ------------------------------------------------------------------ arrangement
    private static float Overlap(Rect a, Rect b)
    {
        float w = Mathf.Min(a.xMax, b.xMax) - Mathf.Max(a.x, b.x), h = Mathf.Min(a.yMax, b.yMax) - Mathf.Max(a.y, b.y);
        return w > 0f && h > 0f ? w * h : 0f;
    }

    private static Rect Within(Rect rect, Rect map) => new(
        Mathf.Round(Mathf.Clamp(rect.x, map.x, Mathf.Max(map.x, map.xMax - rect.width))),
        Mathf.Round(Mathf.Clamp(rect.y, map.y, Mathf.Max(map.y, map.yMax - rect.height))), rect.width, rect.height);

    private static Rect Grown(Rect r, float by) => new(r.x - by, r.y - by, r.width + 2f * by, r.height + 2f * by);

    /// <summary>A hard cost for any overlap, then a little more for a larger one.</summary>
    private static float Clash(Rect rect, List<Rect> others)
    {
        float cost = 0f;
        foreach (Rect other in others)
            if (Overlap(rect, other) is float area and > 0f) cost += 600f + area;
        return cost;
    }

    private readonly Dictionary<string, Vector2> sitePoints = new Dictionary<string, Vector2>();
    private readonly List<Rect> blocked = new List<Rect>(), discs = new List<Rect>(), scratchRects = new List<Rect>();
    private readonly List<Vector2> trailDots = new List<Vector2>();
    private readonly System.Text.StringBuilder boardText = new System.Text.StringBuilder();
    private string boardKey;
    private Matrix4x4 boardView;
    private Rect campRect, campDisc;

    private static float SiteMark => Mathf.Max(11f, 13f * FrostUi.S);
    private static Vector2 BadgePad => new Vector2(7f, 2.5f) * FrostUi.S;
    /// <summary>From a site's centre to its badge: clear of the ring around a chosen telescope site.</summary>
    private static float BadgeGap => Mathf.Round(SiteMark * 1.45f + 3f * FrostUi.S);

    private string SiteText(PublicNode node) => node.IsReached || !node.SiteCost.HasValue ? Shown(node.Id) : $"{Shown(node.Id)}  {Lp(node.SiteCost.Value)}";

    /// <summary>
    /// What a sign says under its name: a confirmed total with the people remaining, or only the progress
    /// towards confirming it. An unknown total has no line at all.
    /// </summary>
    private static (string total, string progress) SignText(PublicNode root) => root.BranchVerified
        ? (Loc.T("map.234", "Confirmed {0}", root.BranchEstimate), Loc.T("map.235", "{0} remaining", root.BranchRemaining))
        : (root.BranchEstimate.HasValue ? Loc.T("map.236", "Est. {0}", root.BranchEstimate) : null, ObservedText(root));

    private static string ObservedText(PublicNode root) => Loc.T("map.237", "{0}/{1} observed", root.BranchSitesObserved, root.BranchObservationsNeeded);
    private static string CampText => Loc.T("map.239", "Camp");

    /// <summary>Room for both forms of the count, so the short correction cue never changes the sign's size.</summary>
    private Vector2 SignSize(BranchReport branch, PublicNode root)
    {
        float s = FrostUi.S;
        var (total, progress) = SignText(root);
        float width = total == null ? 0f : FrostUi.Measure(total, FrostUi.HudCount).x;
        if (root.BranchVerified) width = Mathf.Max(width, root.InitialBranchReport.HasValue ? FrostUi.Measure($"{root.InitialBranchReport} → {root.BranchEstimate}", FrostUi.HudCount).x : 0f) + CountLine * .82f;
        if (DesignerView.TruthVisible) width += FrostUi.Measure(DesignerNote(root.Id), FrostUi.HudCount).x;
        width = Mathf.Max(width, FrostUi.Measure(Loc.Branch(branch.branchName), FrostUi.HudBranch).x);
        if (progress != null) width = Mathf.Max(width, FrostUi.Measure(progress, FrostUi.HudSmall).x);
        return new Vector2(Mathf.Round(width + 20f * s), Mathf.Round(NameLine + (total != null || DesignerView.TruthVisible ? CountLine : 0f) + (progress != null ? SmallLine : 0f) + 9f * s));
    }

    private static float SeenLine => Mathf.Round(FrostUi.HudSmall.fontSize * 1.4f);
    private static float NameLine => FrostUi.HudBranch.fontSize * 1.32f;
    private static float CountLine => FrostUi.HudCount.fontSize * 1.32f;
    private static float SmallLine => FrostUi.HudSmall.fontSize * 1.36f;

    private void LayoutMapLabels(Camera camera, Rect map, bool interactive)
    {
        PublicView view = HudView;
        boardText.Clear().Append(Loc.Revision).Append('/').Append(Screen.width).Append('x').Append(Screen.height).Append(map).Append(interactive).Append(DesignerView.TruthVisible);
        foreach (PublicNode node in view.Nodes)
        {
            boardText.Append(SiteText(node)).Append(HasScopeMark(node)).Append(SeenText(node)).Append(';'); // released counts add a line and may widen the badge
            if (node.BranchName != null) boardText.Append(SignText(node)).Append(';');
        }
        string key = boardText.ToString();
        Matrix4x4 eye = camera.projectionMatrix * camera.worldToCameraMatrix;
        if (key != boardKey || eye != boardView)
        {
            boardKey = key;
            boardView = eye;
            Arrange(camera, map, view, interactive);
        }

        foreach (var site in sitePoints) Anchor("marker:" + site.Key, Disc(site.Value));
        if (campRect.width > 0f)
        {
            FrostUi.Fill(campRect, FrostUi.QuietSurface);
            FrostUi.Text(campRect, CampText, new GUIStyle(FrostUi.HudStrong) { alignment = TextAnchor.MiddleCenter, wordWrap = false });
            Anchor("camp", Joined(campRect, campDisc));
        }
        foreach (BranchReport branch in scenario.CurrentScenario.branches) DrawSign(view, branch, interactive);
        DrawSites(map, view, interactive);
    }

    private static Rect Disc(Vector2 at) => new(at.x - SiteMark, at.y - SiteMark * .7f, 2f * SiteMark, 1.4f * SiteMark);
    private static Rect Joined(Rect a, Rect b) => Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.xMax, b.xMax), Mathf.Max(a.yMax, b.yMax));

    /// <summary>Places the whole set: controls and site markers are fixed, then Camp, the site badges, and the signs around them.</summary>
    private void Arrange(Camera camera, Rect map, PublicView view, bool interactive)
    {
        float s = FrostUi.S;
        sitePoints.Clear();
        siteBadges.Clear();
        branchLabels.Clear();
        blocked.Clear();
        discs.Clear();
        campRect = default;
        if (interactive)
        {
            Rect action = HudActionRect;
            float notice = Mathf.Min(240f * s, action.x - map.x - 20f * s);
            blocked.Add(action);
            blocked.Add(new Rect(action.x - notice, action.center.y - 18f * s, notice, 36f * s)); // a short warning may appear here at any time
            blocked.Add(HudZoomRect);
            blocked.Add(HudHelpRect);
        }
        else blocked.Add(ZoomControlsRect);
        blocked.Add(LanguagePicker.Rect);
        foreach (PublicNode node in view.Nodes)
            if (scenario.TryGetSceneNode(node.Id, out RescueNode scene) && Project(camera, scene.transform.position, out Vector2 at)) sitePoints[node.Id] = at;
        foreach (Vector2 at in sitePoints.Values) discs.Add(Disc(at));

        PlaceCamp(camera, map);
        PlaceSites(map, view);
        PlaceSigns(camera, map, view);
    }

    private void PlaceCamp(Camera camera, Rect map)
    {
        float s = FrostUi.S, mark = SiteMark;
        if (campAnchor == null) campAnchor = GameObject.Find("N00_Camp")?.transform;
        if (campAnchor == null || !Project(camera, campAnchor.position, out Vector2 camp) || !map.Contains(camp)) return;
        campDisc = new Rect(camp.x - mark, camp.y - mark, 2f * mark, 2f * mark);
        Vector2 size = FrostUi.Measure(CampText, FrostUi.HudStrong) + new Vector2(16f, 6f) * s;
        Rect wide = Rect.MinMaxRect(map.x, map.y, map.xMax, Screen.height - 6f * s);
        var spots = new[]
        {
            new Rect(camp.x - size.x * .5f, camp.y + mark + 4f * s, size.x, size.y), new Rect(camp.x - mark - 6f * s - size.x, camp.y - size.y * .5f, size.x, size.y),
            new Rect(camp.x + mark + 6f * s, camp.y - size.y * .5f, size.x, size.y), new Rect(camp.x - size.x * .5f, camp.y - mark - 4f * s - size.y, size.x, size.y),
        };
        float least = float.MaxValue;
        foreach (Rect spot in spots)
        {
            Rect at = Within(spot, wide);
            float cost = Clash(at, blocked) + Clash(at, discs) + (spot.position - at.position).magnitude;
            if (cost >= least - .5f) continue;
            least = cost;
            campRect = at;
        }
        blocked.Add(campRect);
        discs.Add(campDisc);
    }

    // Steps away from the ideal spot, in badge heights down and in small steps outward: always on the same side.
    private static readonly float[] BadgeDrops = { 0f, .35f, -.35f, .7f, -.7f, 1.05f, -1.05f, 1.4f, -1.4f, 1.8f, -1.8f, 2.3f, -2.3f };
    private static readonly float[] BadgeSteps = { 0f, 10f, 24f };

    /// <summary>
    /// Every badge stands to the right of its own marker, level with it. Only where another marker or badge
    /// is in the way does it move up, down or a little further out, and then a line joins the two.
    /// </summary>
    private void PlaceSites(Rect map, PublicView view)
    {
        float s = FrostUi.S;
        Vector2 pad = BadgePad;
        float line = Mathf.Round(FrostUi.Measure("W1", FrostUi.HudSmall).y + 2f * pad.y);
        var shown = view.Nodes.Where(n => sitePoints.TryGetValue(n.Id, out Vector2 at) && map.Contains(at)).ToList();
        for (int pass = 0; pass < 3; pass++) // later passes let the first ones settle around the last
            foreach (PublicNode node in shown)
            {
                Vector2 at = sitePoints[node.Id];
                string seen = SeenText(node);
                float height = line + (seen != null ? SeenLine : 0f);
                // wide enough for the largest signed change, so a preview never resizes it
                float width = FrostUi.Measure(node.IsReached ? Shown(node.Id) : Shown(node.Id) + "  +8" + LpUnit, FrostUi.HudSmall).x + 2f * pad.x + 3f * s + (node.IsReached ? 14f * s : 0f);
                if (HasScopeMark(node)) width += 20f * s;
                if (seen != null) width = Mathf.Max(width, FrostUi.Measure(seen, FrostUi.HudSmall).x + 2f * pad.x + 5f * s);
                width = Mathf.Round(width);
                scratchRects.Clear();
                foreach (var other in siteBadges) if (other.Key != node.Id) scratchRects.Add(Grown(other.Value, 1.5f * s));
                Rect best = default;
                float least = float.MaxValue;
                foreach (float step in BadgeSteps)
                    foreach (float drop in BadgeDrops)
                    {
                        Rect spot = Within(new Rect(at.x + BadgeGap + step * s, at.y - height * .5f + drop * height, width, height), map);
                        float cost = step * s * 1.2f + Mathf.Abs(drop) * height + Clash(spot, scratchRects) + Clash(spot, blocked) + Clash(spot, discs);
                        if (cost >= least - .5f) continue;
                        least = cost;
                        best = spot;
                    }
                siteBadges[node.Id] = best;
            }
    }

    private static readonly Vector2[] SignSpots = BuildSignSpots();
    private static Vector2[] BuildSignSpots()
    {
        var spots = new List<Vector2>();
        // offsets in sign widths and heights around the branch's own point
        for (float dy = -2f; dy <= 2.01f; dy += .5f)
            for (float dx = -1.5f; dx <= 1.51f; dx += .375f) spots.Add(new Vector2(dx, dy));
        return spots.OrderBy(v => v.x * v.x + v.y * v.y).ToArray();
    }

    private sealed class Sign
    {
        public string Root;
        public float Middle; // of its sites, left to right
        public readonly List<(Rect rect, float cost)> Spots = new List<(Rect, float)>();
    }

    /// <summary>
    /// The signs go last, near the far end of their branch, clear of every badge, marker, control and as much
    /// trail as possible, and in the same order from left to right as the branches.
    /// </summary>
    private void PlaceSigns(Camera camera, Rect map, PublicView view)
    {
        float s = FrostUi.S;
        trailDots.Clear();
        foreach (PublicNode node in view.Nodes)
        {
            Vector2 last = default;
            bool any = false;
            foreach (Vector3 point in GetLiteTrail(node.Id))
            {
                if (!Project(camera, point, out Vector2 at)) { any = false; continue; }
                if (any && (at - last).sqrMagnitude < 64f * s * s) continue;
                trailDots.Add(at);
                last = at;
                any = true;
            }
        }
        scratchRects.Clear();
        foreach (Rect badge in siteBadges.Values) scratchRects.Add(Grown(badge, 2f * s));
        var signs = new List<Sign>();
        foreach (BranchReport branch in scenario.CurrentScenario.branches)
        {
            PublicNode root = view.Get(branch.rootNodeId);
            if (root == null || !SignPoint(camera, map, branch, out Vector2 at)) continue;
            var sites = BranchMembers(view, root.Id).Where(sitePoints.ContainsKey).Select(id => sitePoints[id].x).ToList();
            var sign = new Sign { Root = root.Id, Middle = sites.Count > 0 ? sites.Average() : at.x };
            Vector2 size = SignSize(branch, root);
            foreach (Vector2 spot in SignSpots)
            {
                Rect rect = Within(new Rect(at.x + spot.x * size.x, at.y - size.y * .5f + spot.y * size.y, size.x, size.y), map);
                if (sign.Spots.Exists(other => (other.rect.position - rect.position).sqrMagnitude < 4f)) continue;
                float cost = Vector2.Distance(rect.center, new Vector2(at.x + size.x * .5f, at.y)) * .5f + Clash(rect, scratchRects) + Clash(rect, blocked) + Clash(rect, discs);
                foreach (Vector2 dot in trailDots) if (rect.Contains(dot)) cost += 9f;
                sign.Spots.Add((rect, cost));
            }
            sign.Spots.Sort((a, b) => a.cost.CompareTo(b.cost));
            if (sign.Spots.Count > 20) sign.Spots.RemoveRange(20, sign.Spots.Count - 20);
            signs.Add(sign);
        }
        signs.Sort((a, b) => a.Middle.CompareTo(b.Middle));
        var trial = new Rect[signs.Count];
        var chosen = new Rect[signs.Count];
        float least = float.MaxValue;
        void Try(int k, float sum)
        {
            if (sum >= least) return;
            if (k == signs.Count) { least = sum; trial.CopyTo(chosen, 0); return; }
            foreach (var (rect, cost) in signs[k].Spots)
            {
                if (sum + cost >= least) break; // cheapest first
                float pair = 0f;
                for (int i = 0; i < k; i++)
                {
                    if (Overlap(Grown(rect, 3f * s), trial[i]) > 0f) pair += 900f;
                    if (trial[i].center.x >= rect.center.x) pair += 700f;
                }
                trial[k] = rect;
                Try(k + 1, sum + cost + pair);
            }
        }
        Try(0, 0f);
        for (int k = 0; k < signs.Count; k++) if (chosen[k].width > 0f) branchLabels[signs[k].Root] = chosen[k];
    }

    /// <summary>Where a branch's sign belongs: its own post, or its farthest site still in view when the post is not.</summary>
    private bool SignPoint(Camera camera, Rect map, BranchReport branch, out Vector2 at)
    {
        Transform post = SignAnchor(branch);
        if (post != null && Project(camera, post.position, out at) && at.x > map.x && at.x < map.xMax && at.y > map.y - 60f * FrostUi.S && at.y < map.yMax) return true;
        at = default;
        float top = float.MaxValue;
        foreach (string id in scenario.Spec.BranchSites(branch.rootNodeId))
            if (sitePoints.TryGetValue(id, out Vector2 p) && map.Contains(p) && p.y < top) { top = p.y; at = p + new Vector2(20f, -46f) * FrostUi.S; }
        return top < float.MaxValue;
    }

    // ------------------------------------------------------------------ drawing
    private void DrawSign(PublicView view, BranchReport branch, bool interactive)
    {
        PublicNode root = view.Get(branch.rootNodeId);
        if (root == null || !branchLabels.TryGetValue(branch.rootNodeId, out Rect rect)) return;
        float s = FrostUi.S;
        bool cue = Time.unscaledTime < releaseCueUntil && roundRelease != null && roundRelease.NewlyVerified.Contains(root.Id);
        var (total, progress) = SignText(root);
        if (cue && root.BranchVerified && root.InitialBranchReport.HasValue && root.InitialBranchReport != root.BranchEstimate) total = $"{root.InitialBranchReport} → {root.BranchEstimate}";
        if (DesignerView.TruthVisible) total += DesignerNote(root.Id);
        float counted = total != null ? CountLine : 0f;

        Color surface = FrostUi.QuietSurface;
        if (groupRoot != null) surface.a = .97f; // an outline may pass behind any sign: it must not show through the text
        FrostUi.Fill(rect, surface);
        if (OutlinedBranch == root.Id && interactive) FrostUi.Border(rect, FrostUiTheme.Group, Mathf.Max(2f, (branchPinned ? 2.6f : 2f) * s));
        if (cue)
        {
            float left = Mathf.Clamp01((releaseCueUntil - Time.unscaledTime) / 2f);
            FrostUi.Border(rect, new Color(FrostUi.Amber.r, FrostUi.Amber.g, FrostUi.Amber.b, left), Mathf.Max(2f, 2f * s));
        }
        float x = rect.x + 9f * s, y = rect.y + 4f * s, count = counted, check = root.BranchVerified ? count * .82f : 0f;
        FrostUi.Text(new Rect(x, y, rect.width, NameLine), Loc.Branch(branch.branchName), FrostUi.HudBranch);
        Color ink = root.BranchVerified ? FrostUi.Rescued : FrostUi.Enamel;
        if (root.BranchVerified) FrostUi.Check(new Rect(x, y + NameLine + count * .2f, count * .62f, count * .62f), ink);
        if (total != null) FrostUi.Text(new Rect(x + check, y + NameLine, rect.width, count), total, FrostUi.HudCount, cue ? FrostUi.Amber : ink);
        if (progress != null) FrostUi.Text(new Rect(x, y + NameLine + count, rect.width, SmallLine), progress, FrostUi.HudSmall, FrostUi.Frost);
        Anchor("branch:" + root.Id, rect);
        if (total != null) Anchor("total:" + root.Id, new Rect(rect.x + 4f * s, y + NameLine - 1f * s, rect.width - 8f * s, count));
        if (progress != null) Anchor((root.BranchVerified ? "remaining:" : "observed:") + root.Id, new Rect(rect.x + 4f * s, y + NameLine + count - 1f * s, rect.width - 8f * s, SmallLine + 3f * s));
    }

    /// <summary>The team's telescope mark. It appears only when a round's sightings are released together.</summary>
    private static bool HasScopeMark(PublicNode node) => node.ObservedByTeam;

    /// <summary>Side of the square that holds the telescope at scale 1.</summary>
    private const float ScopeMarkSpan = 17f;

    /// <summary>The one telescope icon: on the labels of observed sites, in the lesson about observing and in Help.</summary>
    private static void DrawScopeMark(Vector2 center, float s)
    {
        void Stroke(float x1, float y1, float x2, float y2, float w) =>
            FrostUi.LineSegment(center + new Vector2(x1, y1) * s, center + new Vector2(x2, y2) * s,
                FrostUi.Enamel, Mathf.Max(1.3f, s * w));
        Stroke(-7, 1, 0, -2, 2.2f);
        Stroke(-2, -1, 6, -5, 5);
        Stroke(5, -8, 8, -2, 1.6f);
        Stroke(0, -1, -4, 7, 1.6f);
        Stroke(0, -1, 4, 7, 1.6f);
    }

    private void DrawSites(Rect map, PublicView view, bool interactive)
    {
        float s = FrostUi.S;
        Vector2 pad = BadgePad;
        bool planning = IsHudPlanning, choosing = phase == Phase.TelescopeSelect;
        string selected = choosing ? SelectedSite : null, preview = interactive && planning ? previewSite : null;
        if (choosing && interactive) DrawTelescopeRings(sitePoints, map, selected, SiteMark);
        foreach (var badge in siteBadges)
        {
            Vector2 at = sitePoints[badge.Key];
            Rect rect = badge.Value;
            if (Mathf.Abs(rect.center.y - at.y) < 2f && rect.x - at.x < BadgeGap + 2f) continue;
            var from = new Vector2(at.x + SiteMark, at.y);
            var to = new Vector2(rect.x, Mathf.Clamp(at.y, rect.y + 3f * s, rect.yMax - 3f * s));
            FrostUi.LineSegment(from, to, FrostUiTheme.Coal, Mathf.Max(3f, 3.4f * s));
            FrostUi.LineSegment(from, to, FrostUi.Enamel, Mathf.Max(1.4f, 1.5f * s));
        }
        foreach (PublicNode node in view.Nodes)
        {
            if (!siteBadges.TryGetValue(node.Id, out Rect rect)) continue;
            Vector2 at = sitePoints[node.Id];
            bool inDraft = planning && InDraft(node.Id), isPreview = node.Id == preview, inRange = choosing && TelescopeBlockReason(node.Id) == null;
            // at rest the site's own price; under the pointer what one click does to the whole plan
            string text = isPreview && !node.IsReached ? $"{Shown(node.Id)}  {Signed(ToggleDelta(view, node.Id))}" : SiteText(node);
            Color? accent = inDraft ? LiteRouteColor(LiteSlot(node.Id)) : node.IsReached ? (Color)FrostUiTheme.VisitedSite : inRange ? FrostUi.NextBlue : (Color?)null;
            bool strong = isPreview || inDraft || node.Id == selected || inRange || !choosing && !node.IsReached;
            Color surface = node.Id == selected ? FrostUi.SurfaceSelected : isPreview ? FrostUi.SurfaceHover : FrostUi.QuietSurface;
            surface.a = strong ? surface.a : .88f;
            FrostUi.Fill(rect, surface);
            if (accent.HasValue) FrostUi.Fill(new Rect(rect.x, rect.y, Mathf.Max(3f, 3f * s), rect.height), accent.Value);
            if (node.Id == selected) FrostUi.Border(rect, FrostUi.Amber, Mathf.Max(1.5f, 1.5f * s));
            FrostUi.Text(new Rect(rect.x + pad.x + 2f * s, rect.y + pad.y, rect.width, rect.height), text, FrostUi.HudSmall, strong || node.IsReached ? FrostUi.Enamel : FrostUi.Frost);
            // the first line keeps its place; what players entered, when there is a number, stands under it in words
            string seen = SeenText(node);
            float middle = rect.y + (rect.height - (seen != null ? SeenLine : 0f)) * .5f;
            if (seen != null)
            {
                var under = new Rect(rect.x + pad.x + 2f * s, middle * 2f - rect.y - 2f * s, rect.width - pad.x - 2f * s, SeenLine);
                FrostUi.Text(under, seen, new GUIStyle(FrostUi.HudSmall) { alignment = TextAnchor.MiddleLeft, wordWrap = false }, FrostUi.NextBlue);
                Anchor("seen:" + node.Id, under);
            }
            if (HasScopeMark(node))
                DrawScopeMark(new Vector2(rect.xMax - pad.x - (node.IsReached ? 21f : 8f) * s, middle), s);
            if (node.IsReached) // paid for: a tick in place of the price
                FrostUi.Check(new Rect(rect.xMax - pad.x - 9f * s, middle - 4.5f * s, 9f * s, 9f * s), FrostUiTheme.VisitedSite);
            Anchor("label:" + node.Id, rect);
            Anchor("site:" + node.Id, Joined(rect, new Rect(at.x - SiteMark, at.y - SiteMark, 2f * SiteMark, 2f * SiteMark)));
        }
        string pointed = preview ?? (interactive ? detailSite : null);
        if (pointed != null && siteBadges.ContainsKey(pointed)) DrawSiteDetail(map, view.Get(pointed), preview != null ? ToggleDelta(view, preview) : (int?)null);
    }

    /// <summary>
    /// What the badge alone cannot say about a pointed site: trail that has to be paid as well or who was found there
    /// (while planning), and every count players entered, round by round.
    /// </summary>
    private void DrawSiteDetail(Rect map, PublicNode node, int? change)
    {
        int own = node.SiteCost ?? 0;
        string text = !change.HasValue ? null : node.IsReached ? (node.RescuedHere ?? 0) == 0 ? Loc.T("map.241", "No one found") : Loc.T("map.242", "{0} rescued", node.RescuedHere) :
            !InDraft(node.Id) && change > own ? Loc.T("map.243", "Site {0} + trail {1}", Lp(own), Lp(change.Value - own)) : null, reports = ReportDetail(node);
        if (reports != null) text = text == null ? reports : text + "\n" + reports;
        if (text == null) return;
        float s = FrostUi.S, gap = 3f * s;
        Vector2 pad = BadgePad, size = FrostUi.Measure(text, FrostUi.HudSmall) + new Vector2(2f * pad.x, 2f * pad.y);
        Rect badge = siteBadges[node.Id], best = default;
        float least = float.MaxValue;
        var spots = new[]
        {
            new Vector2(badge.x, badge.yMax + gap), new Vector2(badge.x, badge.y - gap - size.y), new Vector2(badge.xMax + gap, badge.y), new Vector2(badge.xMax - size.x, badge.yMax + gap),
            new Vector2(badge.xMax - size.x, badge.y - gap - size.y), new Vector2(badge.x, badge.yMax + 2f * gap + size.y), new Vector2(badge.x, badge.y - 2f * gap - 2f * size.y),
            new Vector2(badge.xMax + gap, badge.yMax + gap), new Vector2(badge.xMax + gap, badge.y - gap - size.y), new Vector2(badge.x - gap - size.x, badge.yMax + gap), new Vector2(badge.x - gap - size.x, badge.y - gap - size.y),
        };
        scratchRects.Clear();
        scratchRects.AddRange(siteBadges.Values);
        scratchRects.AddRange(branchLabels.Values);
        for (int i = 0; i < spots.Length; i++)
        {
            Rect at = Within(new Rect(spots[i], size), map);
            float cost = i * 4f + Clash(at, scratchRects) + Clash(at, blocked) + Clash(at, discs);
            if (cost >= least) continue;
            least = cost;
            best = at;
        }
        FrostUi.Fill(best, FrostUi.SurfaceHover);
        FrostUi.Text(new Rect(best.position + pad, size), text, FrostUi.HudSmall);
        Anchor("pricedetail", best);
    }

    private readonly RouteStroke rangeRings = new RouteStroke();

    /// <summary>Choosing a look: a thin light ring for sites in range, a heavy amber double ring for the chosen one.</summary>
    private void DrawTelescopeRings(Dictionary<string, Vector2> points, Rect map, string selected, float mark)
    {
        float s = FrostUi.S;
        rangeRings.Clear();
        foreach (var point in points)
        {
            if (!map.Contains(point.Value)) continue;
            if (point.Key == selected)
            {
                Ring(rangeRings, point.Value, mark * 1.45f, mark * 1.15f, FrostUiTheme.Coal, 5f * s);
                Ring(rangeRings, point.Value, mark * 1.45f, mark * 1.15f, FrostUi.Amber, 3f * s);
            }
            else if (TelescopeBlockReason(point.Key) == null) Ring(rangeRings, point.Value, mark * 1.22f, mark * .95f, FrostUi.NextBlue, 2f * s);
        }
        rangeRings.Upload();
        rangeRings.Draw();
    }

    // ------------------------------------------------------------------ expanded branch card
    private void DrawExpandedBranch(Rect map)
    {
        string open = expandedBranch;
        if (Event.current.type != EventType.Repaint || open == null || helpOpen) return;
        BranchReport branch = scenario.CurrentScenario.branches.Find(b => b.rootNodeId == open);
        PublicView view = HudView;
        PublicNode root = view.Get(open);
        if (branch == null || root == null || !branchLabels.TryGetValue(open, out Rect label))
        {
            ExpandBranch(null, false);
            return;
        }
        float s = FrostUi.S, pad = 13f * s;
        BranchOutlook outlook = view.Outlook(root.Id);
        // the count to plan with leads, in the largest type; the smaller rows give its background
        bool known = root.BranchEstimate.HasValue; // without a public number the card leads with the progress towards one
        string observed = $"{root.BranchSitesObserved}/{root.BranchObservationsNeeded}";
        string lead = root.BranchVerified ? Loc.T("map.245", "Confirmed total") : known ? Loc.T("map.246", "Estimate") : Loc.T("map.247", "Sites observed");
        string leadValue = known ? root.BranchEstimate.ToString() : observed;
        var rows = new List<(string anchor, string name, string value)>();
        if (root.InitialBranchReport.HasValue && root.BranchVerified) rows.Add((null, Loc.T("map.248", "Original estimate"), root.InitialBranchReport.ToString()));
        rows.Add(("rescued", Loc.T("map.249", "Rescued"), root.RescuedInBranch.ToString()));
        if (root.BranchRemaining.HasValue) rows.Add(root.BranchVerified ? ("remaining", Loc.T("map.250", "Remaining"), root.BranchRemaining.ToString()) :
            (null, Loc.T("map.251", "Remaining (estimated)"), root.BranchRemaining.ToString()));
        // progress while it is still open, then simply how many different sites were looked at
        if (known) rows.Add((null, Loc.T("map.247", "Sites observed"), root.BranchVerified ? root.BranchSitesObserved.ToString() : observed));
        rows.Add((null, Loc.T("map.252", "Trail ends left"), outlook.LeavesLeft.ToString()));
        if (!outlook.AllReached) rows.Add((null, Loc.T("map.253", "Average LP"), outlook.AveragePrice.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)));

        float nameWidth = 0f, valueWidth = 0f, row = FrostUi.HudText.fontSize * 1.5f, head = FrostUi.HudBranch.fontSize * 1.6f;
        foreach (var (_, name, value) in rows)
        {
            nameWidth = Mathf.Max(nameWidth, FrostUi.Measure(name, FrostUi.HudText).x);
            valueWidth = Mathf.Max(valueWidth, FrostUi.Measure(value, FrostUi.HudStrong).x);
        }
        float width = Mathf.Max(nameWidth + valueWidth + 26f * s, FrostUi.Measure(Loc.Branch(branch.branchName), FrostUi.HudBranch).x + 26f * s) + 2f * pad;
        float big = FrostUi.HudNumber.fontSize * 1.3f, height = head + big + rows.Count * row + 2f * pad;
        Rect rect = PlaceCard(label, width, height, Rect.MinMaxRect(map.x, map.y, map.xMax, Mathf.Min(map.yMax, HudActionRect.y - 6f * s)), open);
        expandedRect = rect;
        Color surface = FrostUi.QuietSurface;
        surface.a = .97f;
        FrostUi.Fill(rect, surface);
        FrostUi.Border(rect, FrostUiTheme.Group, Mathf.Max(2f, (branchPinned ? 2.6f : 2f) * s));
        float x = rect.x + pad, y = rect.y + pad;
        if (root.BranchVerified) FrostUi.Check(new Rect(rect.xMax - pad - 16f * s, y, 16f * s, 16f * s), FrostUi.Rescued);
        FrostUi.Text(new Rect(x, y, width, head), Loc.Branch(branch.branchName), FrostUi.HudBranch);
        y += head;
        FrostUi.Text(new Rect(x, y, rect.width, big), lead, new GUIStyle(FrostUi.HudText) { alignment = TextAnchor.MiddleLeft });
        FrostUi.Text(new Rect(x, y, rect.width - 2f * pad, big), leadValue, new GUIStyle(FrostUi.HudNumber) { alignment = TextAnchor.MiddleRight }, root.BranchVerified ? FrostUi.Rescued : FrostUi.Enamel);
        y += big;
        var right = new GUIStyle(FrostUi.HudStrong) { alignment = TextAnchor.UpperRight, wordWrap = false };
        foreach (var (anchor, name, value) in rows)
        {
            FrostUi.Text(new Rect(x, y, rect.width, row), name, FrostUi.HudText, FrostUi.Frost);
            FrostUi.Text(new Rect(x, y - 1f * s, rect.width - 2f * pad, row), value, right);
            if (anchor != null) Anchor("card:" + root.Id + ":" + anchor, new Rect(x - 5f * s, y - 1f * s, rect.width - 2f * pad + 10f * s, row));
            y += row;
        }
        Anchor("card:" + root.Id, rect); // the sign keeps its own place: it is what a second press closes
    }

    private string cardFor;
    private int cardSpot;

    /// <summary>
    /// The card opens at its sign when that covers none of the branch's own sites; otherwise beside the
    /// outlined group, so the sites and their card can be read together.
    /// </summary>
    private Rect PlaceCard(Rect label, float w, float h, Rect area, string open)
    {
        float gap = 12f * FrostUi.S;
        Rect g = groupBounds.width > 0f ? groupBounds : label;
        List<Rect> own = new List<Rect>(), ownDiscs = new List<Rect>();
        Rect all = g; // the group with its sites' own prices
        foreach (string id in BranchMembers(HudView, open))
        {
            if (siteBadges.TryGetValue(id, out Rect badge)) { own.Add(badge); all = Joined(all, badge); }
            if (sitePoints.TryGetValue(id, out Vector2 point)) ownDiscs.Add(Disc(point));
        }
        var spots = new[]
        {
            new Rect(label.x, label.y, w, h), new Rect(label.xMax - w, label.y, w, h), new Rect(label.x, label.yMax - h, w, h), new Rect(label.xMax - w, label.yMax - h, w, h),
            new Rect(g.xMax + gap, g.y, w, h), new Rect(g.x - gap - w, g.y, w, h), new Rect(g.xMax + gap, g.yMax - h, w, h), new Rect(g.x - gap - w, g.yMax - h, w, h),
            new Rect(g.center.x - w * .5f, g.yMax + gap, w, h), new Rect(g.center.x - w * .5f, g.y - gap - h, w, h),
            new Rect(all.xMax + gap, g.y, w, h), new Rect(all.xMax + gap, g.yMax - h, w, h), new Rect(all.x - gap - w, g.y, w, h),
        };
        Rect best = default;
        float bestCost = float.MaxValue;
        int bestSpot = 0;
        for (int i = 0; i < spots.Length; i++)
        {
            Rect at = Within(spots[i], area);
            float cost = i * 40f + Vector2.Distance(at.center, label.center) + Overlap(at, g) * .35f;
            foreach (Rect site in ownDiscs) cost += Overlap(at, site) * 60f; // the sites first, then their prices
            foreach (Rect price in own) cost += Overlap(at, price) * 12f;
            foreach (var sign in branchLabels) // over its own sign the card replaces it; half over any sign it only hides words
                if (i >= 4 || sign.Key != open) cost += Overlap(at, sign.Value) / (FrostUi.S * FrostUi.S) * .12f;
            foreach (var badge in siteBadges) if (!own.Contains(badge.Value)) cost += Overlap(at, badge.Value) / (FrostUi.S * FrostUi.S) * .06f;
            if (cardFor == open && i == cardSpot) cost -= 120f * FrostUi.S; // stay put while the map moves
            if (cost >= bestCost) continue;
            best = at;
            bestCost = cost;
            bestSpot = i;
        }
        cardFor = open;
        cardSpot = bestSpot;
        return best;
    }
}
