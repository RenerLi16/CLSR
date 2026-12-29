using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Which part of a tree a template holds. Close sets are added on top of Field or Mid.</summary>
internal enum TreeSet
{
    Far,         // overview: slim trunk and whole-crown cards
    Field,       // middle zoom, interior trees: a subset of the real limbs
    Mid,         // middle zoom, trailside trees: every main limb
    CloseField,  // close zoom, interior trees: the main limbs that Field leaves out
    CloseDetail, // close zoom: side shoots, their wood and the hanging sprays, on the same limbs
}

/// <summary>
/// How much snow a tree carries. The level sets the mix of bare, dusted, covered and laden sprays; which
/// spray gets which comes from the tree's own seed, so every tier and zoom shows the same tree.
/// </summary>
internal static class TreeSnow
{
    public const int Levels = 4;                                   // 0 nearly bare, 1 moderate, 2 covered, 3 laden
    private static readonly float[][] Shares =                      // cumulative: bare, light, medium; the rest is heavy
    {
        new[] { .72f, 1f, 1f }, new[] { .16f, .62f, .95f }, new[] { .04f, .22f, .66f }, new[] { 0f, .06f, .34f },
    };

    /// <summary>Snow state of one spray (0 bare .. 3 heavy) for a seeded value in 0..1.</summary>
    public static int State(int level, float r, int less = 0)
    {
        float[] s = Shares[level];
        return Mathf.Max(0, (r < s[0] ? 0 : r < s[1] ? 1 : r < s[2] ? 2 : 3) - less);
    }

    /// <summary>Atlas cell of a green spray cell in a snow state (see CedarTreeTextures).</summary>
    public static int Cell(int green, int state)
    {
        if (state == 0) return green;
        int b = green < 2 ? green : green - 2;
        return state == 1 ? (green < 2 ? green + 2 : green + 8) : (state == 2 ? 16 : 20) + b;
    }

    /// <summary>Overview picture of a whole tree: 0 broadleaf, 1 spruce, 2 pine.</summary>
    public static int Portrait(int kind, int level) => level < 2 ? new[] { 8, 10, 14 }[kind] + level : (level == 2 ? 26 : 29) + kind;
}

/// <summary>One tree template: opaque wood, alpha-tested foliage with its snow painted on, and raised snow pillows (trees beside a trail).</summary>
internal sealed class TreeTemplate
{
    public readonly MeshBuilder Wood = new MeshBuilder(), Green = new MeshBuilder(), Snow = new MeshBuilder();
    public int Triangles(bool snow)
    {
        int n = 0;
        foreach (var s in Wood.Sub) n += s.Count / 3;
        foreach (var s in Green.Sub) n += s.Count / 3;
        if (snow) foreach (var s in Snow.Sub) n += s.Count / 3;
        return n;
    }
}

// Geometry shared by the conifers and broadleaf trees. Wood is a tube with one ring per bend, so
// there are no open joints. A spray is a folded strip that follows its supporting wood; the stem
// drawn in the atlas runs along the strip's fold, so the first opaque pixels sit on the branch.
internal static class CedarTreeParts
{
    internal static float Rand(int a, int b, int seed) => CedarNoise.Rand(a, b, seed);

    internal static Vector3 Along(IList<Vector3> p, float t)
    {
        float f = Mathf.Clamp01(t) * (p.Count - 1);
        int i = Mathf.Min(p.Count - 2, (int)f);
        return Vector3.Lerp(p[i], p[i + 1], f - i);
    }

    internal static float Along(IList<float> r, float t)
    {
        float f = Mathf.Clamp01(t) * (r.Count - 1);
        int i = Mathf.Min(r.Count - 2, (int)f);
        return Mathf.Lerp(r[i], r[i + 1], f - i);
    }

    internal static Vector3 Tangent(IList<Vector3> p, float t)
    {
        float f = Mathf.Clamp01(t) * (p.Count - 1);
        int i = Mathf.Min(p.Count - 2, (int)f);
        return (p[i + 1] - p[i]).normalized;
    }

    /// <summary>Tapered tube through every point, one shared ring per point, closed to a point at the end.</summary>
    internal static void Tube(MeshBuilder mb, IList<Vector3> p, IList<float> r, int sides, Func<int, int, Vector3, Color> colour, Vector2? swatch)
    {
        int n = p.Count, b0 = mb.VertexCount;
        Vector3 d = (p[1] - p[0]).normalized;
        Vector3 side = Vector3.Cross(d, Mathf.Abs(d.y) < .9f ? Vector3.up : Vector3.right).normalized;
        float run = 0f;
        for (int i = 0; i < n; i++)
        {
            Vector3 into = i > 0 ? (p[i] - p[i - 1]).normalized : d, on = i < n - 1 ? (p[i + 1] - p[i]).normalized : into;
            Vector3 axis = (into + on).normalized;
            side = (side - axis * Vector3.Dot(side, axis)).normalized;
            Vector3 other = Vector3.Cross(axis, side);
            if (i > 0) run += Vector3.Distance(p[i], p[i - 1]);
            for (int k = 0; k <= sides; k++)
            {
                float a = k / (float)sides * Mathf.PI * 2f;
                Vector3 o = side * Mathf.Cos(a) + other * Mathf.Sin(a);
                mb.Add(p[i] + o * r[i], o, colour(i, k % sides, o), swatch ?? new Vector2(run, k / (float)sides * Mathf.PI * 2f * r[0]));
            }
        }
        for (int i = 0; i < n - 1; i++)
        for (int k = 0; k < sides; k++)
        {
            int a = b0 + i * (sides + 1) + k, c = a + sides + 1;
            mb.Tri(a, a + 1, c + 1);
            mb.Tri(a, c + 1, c);
        }
    }

    /// <summary>
    /// A spray along <paramref name="spine"/>: two halves folded down from the stem like a roof, so it
    /// keeps thickness edge-on. <paramref name="lift"/> raises the whole strip off the wood and
    /// <paramref name="ridge"/> its middle only (rounded snow). Same spine, width and fold = same mask.
    /// </summary>
    internal static void Spray(MeshBuilder mb, IList<Vector3> spine, Vector3 across, float width, float fold, int cell,
        Func<Vector3, Vector3> normal, Color root, Color tip, float lift = 0f, float ridge = 0f)
    {
        Rect c = CedarWinterTextures.Cell(cell);
        const float px = 1f / 1024f, py = 1f / (256f * CedarWinterTextures.AtlasRows);
        float u0 = c.xMin + 2f * px, u1 = c.xMax - 2f * px, uc = c.center.x, v0 = c.yMin + 3f * py, v1 = c.yMax - 3f * py;
        int n = spine.Count, b = mb.VertexCount;
        float total = 0f, run = 0f;
        bool turned = false; // faces always turn upward: the shader keeps snow off the undersides
        for (int i = 1; i < n; i++) total += Vector3.Distance(spine[i], spine[i - 1]);
        float cos = Mathf.Cos(fold) * width * .5f, sin = Mathf.Sin(fold) * width * .5f;
        for (int i = 0; i < n; i++)
        {
            Vector3 d = (spine[Mathf.Min(n - 1, i + 1)] - spine[Mathf.Max(0, i - 1)]).normalized;
            Vector3 s = (across - d * Vector3.Dot(across, d)).normalized;
            Vector3 up = Vector3.Cross(d, s);
            if (up.y < 0f) { up = -up; if (i == 0) turned = true; }
            if (i > 0) run += Vector3.Distance(spine[i], spine[i - 1]);
            float k = run / Mathf.Max(1e-4f, total), v = Mathf.Lerp(v0, v1, k);
            Color col = Color.Lerp(root, tip, k);
            Vector3 mid = spine[i] + up * (lift + ridge * Mathf.Sin(Mathf.Clamp01(k) * Mathf.PI));
            Vector3 l = spine[i] - s * cos - up * (sin - lift), r = spine[i] + s * cos - up * (sin - lift);
            mb.Add(l, normal(l), col, new Vector2(u0, v));
            mb.Add(mid, normal(mid), col, new Vector2(uc, v));
            mb.Add(r, normal(r), col, new Vector2(u1, v));
        }
        for (int i = 0; i < n - 1; i++)
        for (int h = 0; h < 2; h++)
        {
            int a = b + i * 3 + h;
            if (turned) { mb.Tri(a, a + 4, a + 3); mb.Tri(a, a + 1, a + 4); }
            else { mb.Tri(a, a + 3, a + 4); mb.Tri(a, a + 4, a + 1); }
        }
    }

    /// <summary>Widest reach from the upright axis and highest point of a template's foliage.</summary>
    internal static (float reach, float top) Extent(MeshBuilder green)
    {
        float reach = 0f, top = 0f;
        foreach (Vector3 v in green.V)
        {
            reach = Mathf.Max(reach, new Vector2(v.x, v.z).magnitude);
            top = Mathf.Max(top, v.y);
        }
        return (reach, top);
    }

    /// <summary>Overview crown: three crossed upright cards showing the whole tree from its side.</summary>
    internal static void WholeTree(MeshBuilder mb, Vector3 foot, float height, float width, int cell, float turn, Color tint)
    {
        Rect c = CedarWinterTextures.Cell(cell);
        const float px = 1f / 1024f, py = 1f / (256f * CedarWinterTextures.AtlasRows);
        for (int j = 0; j < 3; j++)
        {
            float a = turn + j * Mathf.PI / 3f;
            Vector3 s = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            int b = mb.VertexCount;
            for (int k = 0; k < 4; k++)
            {
                bool right = k is 1 or 2, top = k >= 2;
                Color col = tint * (top ? 1f : .8f); col.a = .08f; // marks a picture: it has no underside
                mb.Add(foot + s * (right ? .5f : -.5f) * width + Vector3.up * (top ? height : 0f),
                    (s * (right ? .55f : -.55f) + Vector3.up * (top ? .95f : .55f)).normalized, col,
                    new Vector2(right ? c.xMax - 2f * px : c.xMin + 2f * px, top ? c.yMax - 2f * py : c.yMin + 2f * py));
            }
            mb.Tri(b, b + 2, b + 1);
            mb.Tri(b, b + 3, b + 2);
        }
    }
}
