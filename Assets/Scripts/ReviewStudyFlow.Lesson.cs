using System.Collections.Generic;
using System.Linq;
using CLSR.Simulation;
using UnityEngine;

// The drawings of the guided practice: a rescue route traced from Camp, counted sites, trail steps and an
// imagined rescue. They are read from the public map graph and the step on screen, and only drawn. Nothing
// here selects a site, changes the draft, starts a look or marks a site as reached, so leaving a step
// leaves the real map exactly as it was.
public sealed partial class ReviewStudyFlow
{
    private enum Lesson { None, Route, Price, Sites, Looks, RangeNow, RangeAsk, RangeAnswer, Teammates, Confirmed, Plan, Reached }

    /// <summary>One line of a short list in the guide box: a small sign, a leading value and what it means.</summary>
    private enum FactSign { Site, Person, Look, Yes, No, Points }
    private readonly struct Fact
    {
        public readonly FactSign Sign;
        public readonly string Lead, Text;
        public Fact(FactSign sign, string lead, string text) { Sign = sign; Lead = lead; Text = text; }
    }

    /// <summary>The step whose words are on screen: the live one, or an earlier one being read again.</summary>
    private GuideStep ShownGuide => GuideReviewing && CurrentGuide != null ? guideSteps[guideReview] : CurrentGuide;
    private Lesson ShownLesson => InPractice && !TourOpen && ShownGuide is GuideStep step ? step.Lesson : Lesson.None;
    /// <summary>The branch outlined on the map: the one a practice step explains, else the one players opened.</summary>
    private string OutlinedBranch => InPractice && !TourOpen && ShownGuide?.Branch is string root ? root : expandedBranch;

    private readonly RouteStroke lessonPaths = new RouteStroke(), lessonMarks = new RouteStroke();
    private readonly List<Vector2> lessonLine = new List<Vector2>(), lessonPiece = new List<Vector2>();
    private readonly List<Rect> lessonTags = new List<Rect>(), lessonRings = new List<Rect>();
    private Lesson lessonNow;
    private float lessonSince;

    /// <summary>The site that was pointed out in answer to the question, when it was not the right one.</summary>
    private string rangeMissed;
    private bool rangeAnswered;

    // ------------------------------------------------------------------ the question about the imagined rescue
    /// <summary>A pointed-out site is only compared with the graph. It is never selected, looked at, sent to or recorded.</summary>
    private void PickRange(string id)
    {
        if (id == RangeExample.Answer) { rangeAnswered = true; return; }
        rangeMissed = id;
        ShowGuideHint();
    }

    private string RangeHint => rangeMissed == null ? null : RangeAnswer(rangeMissed);

    private string RangeAnswer(string id)
    {
        string from = Shown(RangeExample.Reached), range = Loc.T("lesson.range", "{0} steps", Spelled(RangeExample.MaxSteps));
        return id == RangeExample.Reached ? Loc.T("lesson.161", "The expedition would **already have reached {0}**. Which new site is **{1} farther** along the trail?", from, range) :
            HudView.PathFromCamp(id).Any(node => node.Id == RangeExample.Reached) ? Loc.T("lesson.beyond", "You can **already see {0}** from Camp. Which site is **{1} from {2}** but {3} steps from Camp?", Shown(id), range, from, Spelled(RangeExample.Steps(HudView, RangeExample.Answer))) :
            Loc.T("lesson.163", "{0} is on the **other branch**. Follow the trail from {1} and **count {2}**.", Shown(id), from, range);
    }

    // ------------------------------------------------------------------ geometry
    private bool LessonTrail(Camera camera, string id, List<Vector2> into)
    {
        into.Clear();
        foreach (Vector3 point in GetLiteTrail(id)) if (Project(camera, point, out Vector2 at)) into.Add(at);
        lessonPaths.Clean(into, .9f * FrostUi.S);
        return into.Count >= 2;
    }

    private static float Length(List<Vector2> line)
    {
        float sum = 0f;
        for (int i = 1; i < line.Count; i++) sum += Vector2.Distance(line[i - 1], line[i]);
        return sum;
    }

    private static Vector2 Along(List<Vector2> line, float distance)
    {
        for (int i = 1; i < line.Count; i++)
        {
            float step = Vector2.Distance(line[i - 1], line[i]);
            if (distance <= step) return Vector2.Lerp(line[i - 1], line[i], step > .001f ? distance / step : 0f);
            distance -= step;
        }
        return line[line.Count - 1];
    }

    /// <summary>The part of a line between two distances, as a line of its own.</summary>
    private void Cut(List<Vector2> line, float from, float to)
    {
        lessonPiece.Clear();
        lessonPiece.Add(Along(line, from));
        float at = 0f;
        for (int i = 1; i < line.Count; i++)
        {
            at += Vector2.Distance(line[i - 1], line[i]);
            if (at > from + .5f && at < to - .5f) lessonPiece.Add(line[i]);
        }
        lessonPiece.Add(Along(line, to));
    }

    private void StrokeTrail(List<Vector2> line, Color color, bool dashed)
    {
        float s = FrostUi.S, width = Mathf.Max(3.2f, 4.4f * s), edge = Mathf.Max(1f, s);
        if (!dashed) { lessonPaths.AddRoute(line, color, width, edge, FrostUiTheme.Coal); return; }
        float length = Length(line), on = 11f * s, off = 9f * s;
        for (float at = 0f; at < length; at += on + off)
        {
            Cut(line, at, Mathf.Min(length, at + on));
            lessonPaths.AddRoute(lessonPiece, color, width, edge, FrostUiTheme.Coal);
        }
    }

    // ------------------------------------------------------------------ under the labels: traced trail
    private void DrawLessonPaths()
    {
        if (Event.current.type != EventType.Repaint) return;
        Lesson lesson = ShownLesson;
        if (lesson != lessonNow) { lessonNow = lesson; lessonSince = Time.unscaledTime; }
        if (!(Camera.main is Camera camera)) return;
        lessonPaths.Clear();
        switch (lesson)
        {
            case Lesson.Route:
            case Lesson.Price:
                // one line from Camp through every site on the way
                var route = new List<Vector2>();
                foreach (string id in new[] { "A", "C" })
                    if (LessonTrail(camera, id, lessonLine)) route.AddRange(route.Count > 0 ? lessonLine.Skip(1) : lessonLine);
                if (route.Count < 2) return;
                float drawn = lesson == Lesson.Price ? 1f : Mathf.SmoothStep(0f, 1f, (Time.unscaledTime - lessonSince) / 1.8f);
                Cut(route, 0f, Mathf.Max(2f, Length(route) * drawn));
                lessonPaths.AddRoute(lessonPiece, FrostUiTheme.RouteOrange, Mathf.Max(3.2f, 4.4f * FrostUi.S), Mathf.Max(1f, FrostUi.S), FrostUiTheme.Coal);
                break;
            case Lesson.RangeNow:
            case Lesson.RangeAsk:
            case Lesson.RangeAnswer:
                string imagined = lesson == Lesson.RangeNow ? null : RangeExample.Reached;
                foreach (string id in RangeExample.Trail)
                {
                    if (!LessonTrail(camera, id, lessonLine)) continue;
                    int steps = RangeExample.Steps(HudView, id, imagined);
                    if (steps == 0) StrokeTrail(lessonLine, FrostUiTheme.VisitedSite, false);
                    else if (lesson != Lesson.RangeAsk) StrokeTrail(lessonLine, steps <= RangeExample.MaxSteps ? FrostUi.NextBlue : (Color)FrostUiTheme.Oxide, steps > RangeExample.MaxSteps);
                }
                break;
            default:
                return;
        }
        lessonPaths.Upload();
        lessonPaths.Draw();
    }

    // ------------------------------------------------------------------ over the labels: counts, rings and tags
    private void DrawLessonMarks()
    {
        lessonTags.Clear();
        lessonRings.Clear();
        if (Event.current.type != EventType.Repaint || ShownLesson == Lesson.None || !(Camera.main is Camera camera)) return;
        float s = FrostUi.S;
        PublicView view = HudView;
        lessonMarks.Clear();
        numerals.Clear();
        switch (ShownLesson)
        {
            case Lesson.Price:
                foreach (string id in new[] { "A", "C" }) Badge(id);
                break;
            case Lesson.Plan:
                foreach (string id in view.Quote(DraftTargets).NewSites) Badge(id);
                if (PracticeRun.Destinations.All(InDraft)) Tag("A", "Paid once", Loc.T("lesson.164", "Counted once"), FrostUi.Amber);
                break;
            case Lesson.Sites:
                List<string> members = BranchMembers(view, ShownGuide.Branch);
                for (int i = 0; i < members.Count; i++) if (sitePoints.TryGetValue(members[i], out Vector2 at)) Numeral(at, (i + 1).ToString(), FrostUi.Enamel, FrostUiTheme.Site);
                break;
            case Lesson.Looks:
                foreach (string id in RangeExample.InRange(view)) RangeRing(id);
                foreach (PublicNode node in view.Nodes)
                    if (RangeExample.Steps(view, node.Id) > RangeExample.MaxSteps) Tag(node.Id, "Out of range", Loc.T("lesson.165", "Out of range"), FrostUiTheme.Oxide);
                break;
            case Lesson.RangeNow:
                foreach (string id in RangeExample.InRange(view)) RangeRing(id);
                CountSteps(camera, view, null);
                StartMark(campDisc.center, "camp", "Start here", Loc.T("lesson.166", "Start here"));
                Tag(RangeExample.Answer, "Out of range", Loc.T("lesson.165", "Out of range"), FrostUiTheme.Oxide);
                Chip("NOW", Loc.T("lesson.167", "NOW"), FrostUi.NextBlue);
                break;
            case Lesson.RangeAsk:
                if (sitePoints.TryGetValue(RangeExample.Reached, out Vector2 start)) StartMark(start, RangeExample.Reached, "Count from " + Shown(RangeExample.Reached), Loc.T("lesson.168", "Count from {0}", Shown(RangeExample.Reached)));
                Chip("EXAMPLE", Loc.T("lesson.169", "EXAMPLE"), FrostUi.Amber);
                break;
            case Lesson.RangeAnswer:
                foreach (string id in RangeExample.InRange(view, RangeExample.Reached)) RangeRing(id);
                CountSteps(camera, view, RangeExample.Reached);
                if (sitePoints.TryGetValue(RangeExample.Reached, out Vector2 from)) StartMark(from, RangeExample.Reached, "Count from " + Shown(RangeExample.Reached), Loc.T("lesson.168", "Count from {0}", Shown(RangeExample.Reached)));
                Tag(RangeExample.Answer, "In range next round", Loc.T("lesson.170", "In range next round"), FrostUi.NextBlue);
                Chip("EXAMPLE", Loc.T("lesson.169", "EXAMPLE"), FrostUi.Amber);
                break;
            case Lesson.Teammates:
                // the exercise's own fixed sites; the scored game never says who looked where
                Pointer(PracticeRun.Looks[0], "You", Loc.T("lesson.171", "You"), FrostUi.Amber);
                Pointer(PracticeRun.Looks[1], "Example teammate 1", Loc.T("lesson.172", "Example teammate 1"), FrostUiTheme.RouteGreen);
                Pointer(PracticeRun.Looks[2], "Example teammate 2", Loc.T("lesson.173", "Example teammate 2"), FrostUi.NextBlue);
                break;
            case Lesson.Confirmed:
                foreach (string id in PracticeRun.Looks)
                    if (scenario.Spec.BranchRootOf(id) == ShownGuide.Branch && sitePoints.TryGetValue(id, out Vector2 seen)) DoubleRing(seen, FrostUi.Amber);
                break;
            case Lesson.Reached:
                foreach (PublicNode node in view.Nodes)
                    if (node.IsReached && sitePoints.TryGetValue(node.Id, out Vector2 reached)) DoubleRing(reached, FrostUiTheme.VisitedSite);
                break;
        }
        lessonMarks.Upload();
        lessonMarks.Draw();
        var centred = new GUIStyle(FrostUi.HudStrong) { alignment = TextAnchor.MiddleCenter, wordWrap = false };
        foreach (var (at, text, ink) in numerals) FrostUi.Text(new Rect(at.x - 20f * s, at.y - 20f * s, 40f * s, 40f * s), text, centred, ink);
    }

    private readonly List<(Vector2 at, string text, Color ink)> numerals = new List<(Vector2, string, Color)>();

    private void Numeral(Vector2 at, string text, Color fill, Color ink)
    {
        float r = Mathf.Max(10.5f, 11f * FrostUi.S);
        Disk(at, r + Mathf.Max(1.5f, 1.6f * FrostUi.S), FrostUiTheme.Coal);
        Disk(at, r, fill);
        numerals.Add((at, text, ink));
        lessonTags.Add(new Rect(at.x - r, at.y - r, 2f * r, 2f * r));
    }

    private void Disk(Vector2 centre, float radius, Color color)
    {
        var corners = new List<Vector2>();
        for (int i = 0; i < 28; i++) corners.Add(centre + new Vector2(Mathf.Cos(i / 14f * Mathf.PI), Mathf.Sin(i / 14f * Mathf.PI)) * radius);
        lessonMarks.AddPolygon(corners, color);
    }

    private void RangeRing(string id)
    {
        if (!sitePoints.TryGetValue(id, out Vector2 at)) return;
        float s = FrostUi.S;
        Ring(lessonMarks, at, SiteMark * 1.32f, SiteMark * 1.02f, FrostUiTheme.Coal, 4.6f * s);
        Ring(lessonMarks, at, SiteMark * 1.32f, SiteMark * 1.02f, FrostUi.NextBlue, 2.8f * s);
    }

    private void DoubleRing(Vector2 at, Color color)
    {
        float s = FrostUi.S, wide = SiteMark * 1.95f + 2f * s, high = wide * .78f;
        lessonRings.Add(new Rect(at.x - wide, at.y - high, 2f * wide, 2f * high)); // the light takes in the whole ring
        foreach (float size in new[] { 1.4f, 1.95f })
        {
            Ring(lessonMarks, at, SiteMark * size, SiteMark * size * .78f, FrostUiTheme.Coal, 4.4f * s);
            Ring(lessonMarks, at, SiteMark * size, SiteMark * size * .78f, color, 2.4f * s);
        }
    }

    // each mark has a fixed name for its anchor and the words that are drawn
    private void StartMark(Vector2 at, string site, string name, string text)
    {
        DoubleRing(at, FrostUi.Amber);
        PutTag(at, name, text, FrostUi.Amber, site);
    }

    private void Pointer(string site, string name, string who, Color ink)
    {
        if (!sitePoints.TryGetValue(site, out Vector2 at)) return;
        DoubleRing(at, ink);
        PutTag(at, name, who, ink, site);
    }

    /// <summary>Numbers each stretch of the example trail, counted from where the looks start.</summary>
    private void CountSteps(Camera camera, PublicView view, string imagined)
    {
        foreach (string id in RangeExample.Trail)
        {
            int steps = RangeExample.Steps(view, id, imagined);
            if (steps < 1 || !LessonTrail(camera, id, lessonLine)) continue;
            float length = Length(lessonLine), r = 13f * FrostUi.S, least = float.MaxValue;
            Vector2 best = Along(lessonLine, length * .5f);
            foreach (float part in new[] { .5f, .42f, .58f, .34f, .66f })
            {
                Vector2 at = Along(lessonLine, length * part);
                float cost = Clash(new Rect(at.x - r, at.y - r, 2f * r, 2f * r), siteBadges.Values.Concat(branchLabels.Values).ToList()) + Mathf.Abs(part - .5f) * 40f;
                if (cost >= least) continue;
                least = cost;
                best = at;
            }
            bool far = steps > RangeExample.MaxSteps;
            Numeral(best, steps.ToString(), far ? (Color)FrostUiTheme.Oxide : FrostUi.NextBlue, FrostUiTheme.Coal);
        }
    }

    /// <summary>The public price a step is talking about.</summary>
    private void Badge(string id)
    {
        if (siteBadges.TryGetValue(id, out Rect badge)) FrostUi.Border(Grown(badge, 2f * FrostUi.S), FrostUiTheme.RouteOrange, Mathf.Max(2f, 2f * FrostUi.S));
    }

    private void Tag(string site, string name, string text, Color accent)
    {
        if (sitePoints.TryGetValue(site, out Vector2 at)) PutTag(at, name, text, accent, site);
    }

    /// <summary>A few words beside a marker, in the nearest place clear of every marker, price, sign and other tag.</summary>
    private void PutTag(Vector2 at, string name, string text, Color accent, string site)
    {
        float s = FrostUi.S, reach = SiteMark * 1.7f + 5f * s;
        Vector2 pad = BadgePad, size = FrostUi.Measure(text, FrostUi.HudSmall) + new Vector2(2f * pad.x + 3f * s, 2f * pad.y);
        float right = siteBadges.TryGetValue(site, out Rect badge) ? badge.xMax + 5f * s : at.x + reach;
        var spots = new[]
        {
            new Vector2(at.x - size.x * .5f, at.y + reach * .8f), new Vector2(at.x - size.x * .5f, at.y - reach * .8f - size.y), new Vector2(at.x - reach - size.x, at.y - size.y * .5f),
            new Vector2(right, at.y - size.y * .5f), new Vector2(at.x + reach * .4f, at.y + reach * .9f), new Vector2(at.x + reach * .4f, at.y - reach * .9f - size.y),
            new Vector2(at.x - reach * .4f - size.x, at.y + reach * .9f), new Vector2(at.x - reach * .4f - size.x, at.y - reach * .9f - size.y),
        };
        PutBox(spots, size, name, text, accent, FrostUi.HudSmall);
    }

    /// <summary>Which of the two states is on screen, in an empty corner of the map.</summary>
    private void Chip(string name, string text, Color accent)
    {
        float s = FrostUi.S;
        Rect graph = default;
        foreach (Vector2 at in sitePoints.Values.Append(campDisc.center))
            graph = graph.width <= 0f ? new Rect(at.x, at.y, 1f, 1f) : Rect.MinMaxRect(Mathf.Min(graph.x, at.x), Mathf.Min(graph.y, at.y), Mathf.Max(graph.xMax, at.x), Mathf.Max(graph.yMax, at.y));
        Vector2 size = FrostUi.Measure(text, FrostUi.HudCount) + new Vector2(23f, 9f) * s;
        var spots = new[]
        {
            new Vector2(graph.x, graph.yMax - size.y), new Vector2(graph.x, graph.center.y + size.y), new Vector2(graph.center.x - size.x, graph.center.y),
            new Vector2(graph.xMax - size.x, graph.yMax - size.y), new Vector2(graph.x, graph.y - size.y),
        };
        PutBox(spots, size, name, text, accent, FrostUi.HudCount);
    }

    private void PutBox(Vector2[] spots, Vector2 size, string name, string text, Color accent, GUIStyle style)
    {
        float s = FrostUi.S, least = float.MaxValue;
        Rect map = Rect.MinMaxRect(HudMapRect.x, HudMapRect.y, HudMapRect.xMax, Screen.height - 6f * s), best = default;
        scratchRects.Clear();
        scratchRects.AddRange(siteBadges.Values);
        scratchRects.AddRange(branchLabels.Values);
        scratchRects.AddRange(lessonTags);
        for (int i = 0; i < spots.Length; i++)
        {
            Rect at = Within(new Rect(spots[i], size), map);
            float cost = i * 5f + (at.position - spots[i]).magnitude + Clash(at, scratchRects) + Clash(at, blocked) + Clash(at, discs);
            foreach (Vector2 dot in trailDots) if (at.Contains(dot)) cost += 14f;
            if (cost >= least) continue;
            least = cost;
            best = at;
        }
        FrostUi.Fill(best, FrostUi.SurfaceHover);
        FrostUi.Fill(new Rect(best.x, best.y, Mathf.Max(3f, 3f * s), best.height), accent);
        FrostUi.Text(best, text, new GUIStyle(style) { alignment = TextAnchor.MiddleCenter, wordWrap = false });
        lessonTags.Add(best);
        Anchor("lesson:" + name, best);
    }

    // ------------------------------------------------------------------ small signs of the guide box
    private static readonly Dictionary<FactSign, Texture2D> factMasks = new Dictionary<FactSign, Texture2D>();

    private static void DrawFactSign(Rect box, FactSign sign)
    {
        float s = FrostUi.S, w = Mathf.Max(2f, 2.2f * s);
        switch (sign)
        {
            case FactSign.Yes: FrostUi.Check(box, FrostUi.Rescued); return;
            case FactSign.No:
                FrostUi.LineSegment(new Vector2(box.x + 3f * s, box.y + 3f * s), new Vector2(box.xMax - 3f * s, box.yMax - 3f * s), FrostUi.Oxide, w);
                FrostUi.LineSegment(new Vector2(box.xMax - 3f * s, box.y + 3f * s), new Vector2(box.x + 3f * s, box.yMax - 3f * s), FrostUi.Oxide, w);
                return;
            case FactSign.Points: FrostUi.LpIcon(box, FrostUi.Lp.Left); return;
            case FactSign.Look: DrawScopeMark(box.center, Mathf.Min(box.width, box.height) / ScopeMarkSpan); return;
        }
        if (!factMasks.TryGetValue(sign, out Texture2D mask) || mask == null)
            factMasks[sign] = mask = LiteMask(48, 48, (px, py) =>
            {
                float x = (px + .5f) / 24f - 1f, y = (py + .5f) / 24f - 1f, inside; // from the centre, y up
                if (sign == FactSign.Site) inside = 1f - Mathf.Sqrt(x * x + y * y / .42f); // a marker seen from above
                else inside = Mathf.Max(.34f - Mathf.Sqrt(x * x + (y - .5f) * (y - .5f)), Mathf.Min(.62f - Mathf.Sqrt(x * x + (y + .75f) * (y + .75f)), y + .85f)); // a person
                return (byte)Mathf.RoundToInt(255f * Mathf.Clamp01(inside * 24f + .5f));
            });
        Color ink = sign == FactSign.Site ? FrostUiTheme.Group : FrostUiTheme.VisitedSite;
        TintLiteTexture(box, mask, ink);
    }
}
