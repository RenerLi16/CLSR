using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// One closed, padded contour around a branch: its projected sites and the trails between them. The shape
/// is the edge of a distance field (rounded corridors along the trails, wider rounds at the sites) sampled
/// on a small grid, so intertwined branches get an outline that follows their own trails. Sites that do
/// not belong are kept outside by construction, and the shape stops at the map area. Window pixels, y down.
/// </summary>
internal sealed class BranchOutline
{
    public readonly List<List<Vector2>> Loops = new List<List<Vector2>>();
    public readonly List<List<Vector2>> Fill = new List<List<Vector2>>();
    public Rect Bounds { get; private set; }

    private float[] field = new float[0];
    private int nx, ny;
    private float cell;
    private Vector2 origin;
    private readonly Dictionary<int, (Vector2 at, int next)> edges = new Dictionary<int, (Vector2, int)>();
    private readonly List<int> starts = new List<int>();

    public void Build(List<Vector2> sites, List<List<Vector2>> trails, List<Vector2> outsiders, Rect clip,
        float siteRadius, float trailRadius, float outsiderRadius)
    {
        Loops.Clear();
        Fill.Clear();
        Bounds = default;
        if (sites.Count == 0) return;
        float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
        void Grow(Vector2 p, float r)
        {
            x0 = Mathf.Min(x0, p.x - r); y0 = Mathf.Min(y0, p.y - r);
            x1 = Mathf.Max(x1, p.x + r); y1 = Mathf.Max(y1, p.y + r);
        }
        foreach (Vector2 p in sites) Grow(p, siteRadius);
        foreach (List<Vector2> trail in trails) foreach (Vector2 p in trail) Grow(p, trailRadius);
        x0 = Mathf.Max(x0, clip.x); y0 = Mathf.Max(y0, clip.y); x1 = Mathf.Min(x1, clip.xMax); y1 = Mathf.Min(y1, clip.yMax);
        if (x1 - x0 < 4f || y1 - y0 < 4f) return;

        // a grid fine enough for the corridor, and never larger than a few thousand cells
        cell = Mathf.Max(trailRadius * .42f, Mathf.Sqrt((x1 - x0) * (y1 - y0) / 5200f));
        origin = new Vector2(x0 - 2f * cell, y0 - 2f * cell);
        nx = Mathf.CeilToInt((x1 - x0) / cell) + 5;
        ny = Mathf.CeilToInt((y1 - y0) / cell) + 5;
        if (field.Length < nx * ny) field = new float[nx * ny];
        float blend = trailRadius * .8f;
        for (int j = 0; j < ny; j++)
            for (int i = 0; i < nx; i++)
            {
                Vector2 p = origin + new Vector2(i, j) * cell;
                float d = float.MaxValue;
                foreach (List<Vector2> trail in trails)
                    for (int k = 1; k < trail.Count; k++) d = Mathf.Min(d, Segment(p, trail[k - 1], trail[k]));
                d -= trailRadius;
                foreach (Vector2 site in sites) d = Blend(d, (p - site).magnitude - siteRadius, blend);
                foreach (Vector2 other in outsiders) d = Mathf.Max(d, outsiderRadius - (p - other).magnitude);
                float inside = Mathf.Min(Mathf.Min(p.x - clip.x, clip.xMax - p.x), Mathf.Min(p.y - clip.y, clip.yMax - p.y));
                field[j * nx + i] = Mathf.Max(d, 1f - inside);
            }
        Trace();
        x0 = y0 = float.MaxValue; x1 = y1 = float.MinValue;
        foreach (List<Vector2> loop in Loops) foreach (Vector2 p in loop) Grow(p, 0f);
        if (Loops.Count > 0) Bounds = Rect.MinMaxRect(x0, y0, x1, y1);
    }

    /// <summary>Whether a point is inside the drawn outline (even-odd rule), for checks.</summary>
    public bool Contains(Vector2 p)
    {
        bool inside = false;
        foreach (List<Vector2> loop in Loops)
            for (int i = 0, j = loop.Count - 1; i < loop.Count; j = i++)
                if (loop[i].y > p.y != loop[j].y > p.y &&
                    p.x < (loop[j].x - loop[i].x) * (p.y - loop[i].y) / (loop[j].y - loop[i].y) + loop[i].x) inside = !inside;
        return inside;
    }

    private static float Segment(Vector2 p, Vector2 a, Vector2 b)
    {
        Vector2 d = b - a;
        float length = d.sqrMagnitude, t = length > 1e-6f ? Mathf.Clamp01(Vector2.Dot(p - a, d) / length) : 0f;
        return (p - a - d * t).magnitude;
    }

    private static float Blend(float a, float b, float k)
    {
        if (a > 1e6f) return b;
        float h = Mathf.Clamp01(.5f + .5f * (b - a) / k);
        return Mathf.Lerp(b, a, h) - k * h * (1f - h) * .5f;
    }

    // ------------------------------------------------------------------ marching squares
    private static readonly List<Vector2> corners = new List<Vector2>();

    private float At(int i, int j) => field[j * nx + i];
    private Vector2 Grid(int i, int j) => origin + new Vector2(i, j) * cell;

    private Vector2 Crossing(int i0, int j0, int i1, int j1)
    {
        float a = At(i0, j0), b = At(i1, j1);
        return Vector2.Lerp(Grid(i0, j0), Grid(i1, j1), Mathf.Clamp01(a / (a - b)));
    }

    private void Trace()
    {
        edges.Clear();
        starts.Clear();
        for (int j = 0; j < ny - 1; j++)
        {
            int run = -1;
            for (int i = 0; i < nx - 1; i++)
            {
                // corners clockwise from the top left; an edge id names the grid edge after each corner
                bool a = At(i, j) < 0f, b = At(i + 1, j) < 0f, c = At(i + 1, j + 1) < 0f, d = At(i, j + 1) < 0f;
                if (a && b && c && d) { if (run < 0) run = i; continue; }
                if (run >= 0) { AddRun(run, i, j); run = -1; }
                if (!a && !b && !c && !d) continue;
                corners.Clear();
                int entered = -1, first = -1;
                void Corner(bool here, bool next, int i0, int j0, int i1, int j1, int edge)
                {
                    if (here) corners.Add(Grid(i0, j0));
                    if (here == next) return;
                    Vector2 at = Crossing(i0, j0, i1, j1);
                    corners.Add(at);
                    if (here) { entered = edge; edges[edge] = (at, -1); } // leaving the shape: an outline segment starts here…
                    else if (entered >= 0) { Link(entered, edge); entered = -1; }
                    else first = edge; // …and ends where the walk comes back in
                }
                int top = 2 * (j * nx + i), left = top + 1, bottom = 2 * ((j + 1) * nx + i), right = 2 * (j * nx + i + 1) + 1;
                Corner(a, b, i, j, i + 1, j, top);
                Corner(b, c, i + 1, j, i + 1, j + 1, right);
                Corner(c, d, i + 1, j + 1, i, j + 1, bottom);
                Corner(d, a, i, j + 1, i, j, left);
                if (entered >= 0 && first >= 0) Link(entered, first);
                if (corners.Count >= 3) Fill.Add(new List<Vector2>(corners));
            }
            if (run >= 0) AddRun(run, nx - 1, j);
        }
        while (starts.Count > 0)
        {
            int start = starts[starts.Count - 1];
            starts.RemoveAt(starts.Count - 1);
            if (!edges.ContainsKey(start)) continue;
            var loop = new List<Vector2>();
            int at = start;
            while (edges.TryGetValue(at, out var edge))
            {
                loop.Add(edge.at);
                edges.Remove(at);
                at = edge.next;
            }
            if (loop.Count > 6) Loops.Add(Smooth(loop));
        }
    }

    private void Link(int from, int to)
    {
        edges[from] = (edges[from].at, to);
        starts.Add(from);
    }

    private void AddRun(int from, int to, int j) =>
        Fill.Add(new List<Vector2> { Grid(from, j), Grid(to, j), Grid(to, j + 1), Grid(from, j + 1) });

    /// <summary>Averages neighbours twice: grid steps disappear, the shape stays within half a cell.</summary>
    private static List<Vector2> Smooth(List<Vector2> loop)
    {
        for (int pass = 0; pass < 2; pass++)
        {
            var next = new List<Vector2>(loop.Count);
            for (int i = 0; i < loop.Count; i++)
                next.Add(loop[i] * .5f + (loop[(i + loop.Count - 1) % loop.Count] + loop[(i + 1) % loop.Count]) * .25f);
            loop = next;
        }
        return loop;
    }
}
