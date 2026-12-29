using System;
using System.Collections.Generic;
using UnityEngine;

// The tree cells of the foliage atlas. Shrub (6) and grass (7) stay with CedarWinterTextures.
//   sprays       broad leaf   small leaf   spruce   pine
//   green             0            1          4       5
//   light snow        2            3         12      13
//   medium           16           17         18      19
//   heavy            20           21         22      23
//   raised pillow     -            -         24      25     laid over heavy sprays beside a trail
//   whole trees  nearly bare  moderate  covered  laden:  broadleaf 8 9 26 29, spruce 10 11 27 30, pine 14 15 28 31
// Every spray's stem rises from the bottom centre along x = 0.5: that line is laid on the wood.
// Snow is painted onto the needles it rests on, never outside them, and stops short of the tips.
// Whole trees are drawn from the real templates, so the overview shows the same trees, with the same
// snow, as the closer tiers.
internal static class CedarTreeTextures
{
    private const int S = 256;
    private static readonly Color Twig = new Color(.38f, .29f, .22f);

    private sealed class Cell
    {
        public readonly Color[] C = new Color[S * S];
        public readonly float[] A = new float[S * S];
        public readonly List<(Vector2 a, Vector2 b)> Shoots = new List<(Vector2, Vector2)>();

        public void Stroke(Vector2 a, Vector2 b, float ra, float rb, Color ca, Color cb)
        {
            float rm = Mathf.Max(ra, rb) + 1.5f;
            int x0 = Mathf.Max(3, Mathf.FloorToInt(Mathf.Min(a.x, b.x) - rm)), x1 = Mathf.Min(S - 4, Mathf.CeilToInt(Mathf.Max(a.x, b.x) + rm));
            int y0 = Mathf.Max(1, Mathf.FloorToInt(Mathf.Min(a.y, b.y) - rm)), y1 = Mathf.Min(S - 5, Mathf.CeilToInt(Mathf.Max(a.y, b.y) + rm));
            Vector2 ab = b - a;
            float l2 = Mathf.Max(1e-5f, ab.sqrMagnitude);
            for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                var p = new Vector2(x + .5f, y + .5f);
                float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / l2);
                float cov = Mathf.Clamp01(Mathf.Lerp(ra, rb, t) + .5f - Vector2.Distance(p, a + ab * t));
                if (cov > 0f) Put(x, y, Color.Lerp(ca, cb, t), cov);
            }
        }

        // a pointed leaf: widest a third of the way along, with a lighter midrib
        public void Leaf(Vector2 root, float angle, float length, float width, Color col)
        {
            var d = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
            var s = new Vector2(-d.y, d.x);
            int r = Mathf.CeilToInt(length + 2f);
            for (int y = Mathf.Max(1, (int)root.y - r); y <= Mathf.Min(S - 5, (int)root.y + r); y++)
            for (int x = Mathf.Max(3, (int)root.x - r); x <= Mathf.Min(S - 4, (int)root.x + r); x++)
            {
                Vector2 p = new Vector2(x + .5f, y + .5f) - root;
                float t = Vector2.Dot(p, d) / length, w = Vector2.Dot(p, s);
                if (t < 0f || t > 1f) continue;
                float half = width * .5f * Mathf.Pow(Mathf.Max(0f, Mathf.Sin(Mathf.Pow(t, .72f) * Mathf.PI)), .8f);
                float cov = Mathf.Clamp01(half + .5f - Mathf.Abs(w));
                if (cov <= 0f || half < .3f) continue;
                Color c = col * (Mathf.Abs(w) < .7f ? 1.12f : w > 0f ? 1.03f : .92f);
                Put(x, y, c, cov);
            }
        }

        public void Put(int x, int y, Color c, float cov)
        {
            int i = y * S + x;
            C[i] = A[i] <= 0f ? c : Color.Lerp(C[i], c, cov);
            A[i] = Mathf.Max(A[i], cov);
        }
    }

    private static float R(int a, int b, int seed) => CedarNoise.Rand(a, b, seed);
    private static Vector2 Dir(float a) => new Vector2(Mathf.Cos(a), Mathf.Sin(a));

    /// <summary>Writes the tree cells into the atlas (bottom row first), leaving other cells alone.</summary>
    public static void Fill(Color[,] atlas)
    {
        Cell[] green = { LeafCluster(false), LeafCluster(true), SpruceSpray(), PineSpray() };
        int[] cell = { 0, 1, 4, 5 };
        float[] patch = { 26f, 24f, 30f, 26f };
        for (int k = 0; k < 4; k++)
        {
            Set(atlas, cell[k], green[k]);
            int seed = 2110 + k * 10;
            Set(atlas, TreeSnow.Cell(cell[k], 1), Laid(green[k], SnowOn(green[k], seed, .43f, patch[k], 6.5f, .97f)));
            Set(atlas, TreeSnow.Cell(cell[k], 2), Laid(green[k], SnowOn(green[k], seed, .345f, patch[k], 11f, .92f)));
            Cell heavy = SnowOn(green[k], seed, .25f, patch[k], 16f, .90f);
            Set(atlas, TreeSnow.Cell(cell[k], 3), Laid(green[k], heavy));
            if (k > 1) Set(atlas, 22 + k, heavy);
        }
        for (int level = 0; level < TreeSnow.Levels; level++)
        {
            Set(atlas, TreeSnow.Portrait(0, level), Portrait(atlas, CedarBroadleaf.Build(0, TreeSet.Mid, level, true)));
            Set(atlas, TreeSnow.Portrait(1, level), Portrait(atlas, Whole(CedarConifers.Build(0, TreeSet.Mid, level, true), CedarConifers.Build(0, TreeSet.CloseDetail, level, true))));
            Set(atlas, TreeSnow.Portrait(2, level), Portrait(atlas, Whole(CedarConifers.Build(1, TreeSet.Mid, level, true), CedarConifers.Build(1, TreeSet.CloseDetail, level, true))));
        }
    }

    private static TreeTemplate Whole(TreeTemplate a, TreeTemplate b)
    {
        a.Wood.Append(b.Wood, Matrix4x4.identity);
        a.Green.Append(b.Green, Matrix4x4.identity);
        a.Snow.Append(b.Snow, Matrix4x4.identity);
        return a;
    }

    private static void Set(Color[,] atlas, int index, Cell c)
    {
        int ox = index % CedarWinterTextures.AtlasCols * S, oy = index / CedarWinterTextures.AtlasCols * S;
        // colour under transparent texels: this cell's own average, so edges never pick up a pale fringe
        Color sum = Color.clear; float n = 0f;
        for (int i = 0; i < c.A.Length; i++) if (c.A[i] > .5f) { sum += c.C[i]; n++; }
        Color under = n > 0f ? sum / n : new Color(.3f, .38f, .26f);
        for (int y = 0; y < S; y++)
        for (int x = 0; x < S; x++)
        {
            int i = y * S + x;
            Color col = c.A[i] > 0f ? Color.Lerp(under, c.C[i], Mathf.Clamp01(c.A[i] * 2f)) : under;
            col.r = Mathf.Clamp01(col.r); col.g = Mathf.Clamp01(col.g); col.b = Mathf.Clamp01(col.b);
            col.a = c.A[i];
            atlas[ox + x, oy + y] = col;
        }
    }

    private static readonly Color Deep = new Color(.195f, .262f, .222f), Middle = new Color(.355f, .432f, .348f), Fresh = new Color(.515f, .585f, .455f);
    private static Color Green(float t) => t < .5f ? Color.Lerp(Deep, Middle, t * 2f) : Color.Lerp(Middle, Fresh, t * 2f - 1f);

    // Short needles on both sides of a shoot, denser inside, lighter toward its tip.
    private static void NeedleShoot(Cell c, Vector2 a, Vector2 b, float needle, float light, int seed)
    {
        float len = Vector2.Distance(a, b);
        if (len < 2f) return;
        Vector2 d = (b - a) / len;
        float ang = Mathf.Atan2(d.y, d.x);
        int n = Mathf.CeilToInt(len / 1.8f);
        for (int pass = 0; pass < 2; pass++)
        for (int k = 0; k <= n; k++)
        {
            float t = k / (float)n;
            Vector2 on = a + d * len * t;
            for (int side = -1; side <= 1; side += 2)
            {
                int id = k * 4 + side + 1 + pass * 2000;
                float open = Mathf.Lerp(1.05f, .45f, t) * Mathf.Lerp(.75f, 1.2f, R(id, 1, seed));
                float l = needle * Mathf.Lerp(1f, .72f, t) * Mathf.Lerp(.7f, 1.2f, R(id, 2, seed)) * (pass == 0 ? 1.08f : .92f);
                Vector2 e = on + Dir(ang + side * open) * l;
                float tone = pass == 0 ? light * .2f : Mathf.Clamp01(light * Mathf.Lerp(.55f, 1.05f, t) + (R(id, 3, seed) - .5f) * .28f);
                c.Stroke(on, e, .95f, .35f, Green(tone * .7f), Green(tone));
            }
        }
        c.Stroke(b, b + d * needle * .8f, 1.1f, .4f, Green(light), Green(light));
    }

    // A flat spruce or fir spray: a straight stem, staggered side shoots angled forward, each with
    // smaller shoots of its own. Lengths vary, so the outline breaks into uneven pointed tips.
    private static Cell SpruceSpray()
    {
        var c = new Cell();
        const int seed = 2010;
        var side = new List<(Vector2 a, Vector2 b, float light, int id)>();
        float y = 24f;
        for (int k = 0; y < 232f; k++)
        {
            float s = y / 246f, sgn = (k & 1) == 0 ? 1f : -1f;
            float reach = 156f * Mathf.Min(1f, .46f + s * 2.1f) * Mathf.Pow(1f - s, .74f) * Mathf.Lerp(.62f, 1.1f, R(k, 1, seed));
            float ang = Mathf.PI * .5f - sgn * Mathf.Lerp(1.02f, .62f, s) * Mathf.Lerp(.86f, 1.12f, R(k, 2, seed));
            side.Add((new Vector2(128f, y), new Vector2(128f, y) + Dir(ang) * Mathf.Max(9f, reach), Mathf.Lerp(.5f, .85f, R(k, 3, seed)), k));
            y += Mathf.Lerp(9.5f, 15f, R(k, 4, seed)) * Mathf.Lerp(1.1f, .6f, s);
        }
        side.Sort((p, q) => R(p.id, 5, seed).CompareTo(R(q.id, 5, seed)));
        foreach (var (a, b, light, id) in side)
        {
            Vector2 d = (b - a).normalized; float len = Vector2.Distance(a, b), ang = Mathf.Atan2(d.y, d.x);
            // slight sweep toward the tip of the spray
            Vector2 m = a + d * len * .55f, e = m + Dir(Mathf.Lerp(ang, Mathf.PI * .5f, .22f)) * len * .45f;
            c.Stroke(a, m, 1.5f, 1f, Twig * .8f, Twig * .9f);
            int subs = Mathf.FloorToInt(len / 19f);
            for (int j = 0; j < subs; j++)
            {
                float t = (j + 1f) / (subs + 1f), g = (j & 1) == 0 ? 1f : -1f;
                Vector2 on = t < .55f ? Vector2.Lerp(a, m, t / .55f) : Vector2.Lerp(m, e, (t - .55f) / .45f);
                float sl = Mathf.Min(34f, len * .32f) * (1f - t * .6f) * Mathf.Lerp(.7f, 1.2f, R(id * 9 + j, 6, seed));
                NeedleShoot(c, on, on + Dir(ang + g * Mathf.Lerp(.6f, .85f, R(id * 9 + j, 7, seed))) * sl, 7f, light * .9f, seed + id * 31 + j);
            }
            NeedleShoot(c, Vector2.Lerp(a, m, .12f), m, 7.4f, light * .8f, seed + id * 31 + 20);
            NeedleShoot(c, m, e, 7f, light, seed + id * 31 + 21);
            c.Shoots.Add((Vector2.Lerp(a, m, .1f), m)); c.Shoots.Add((m, Vector2.Lerp(m, e, .8f)));
        }
        NeedleShoot(c, new Vector2(128f, 34f), new Vector2(128f, 236f), 7f, .50f, seed + 7);
        c.Stroke(new Vector2(128f, 1f), new Vector2(128f, 120f), 3.4f, 1.6f, Twig, Twig);
        c.Shoots.Add((new Vector2(128f, 60f), new Vector2(128f, 200f)));
        return c;
    }

    // A pine spray: a bare twig that forks into three brushes of long needles. Needles sweep forward
    // from the twig and shorten round its end, so each brush closes into a rounded, spiky tuft.
    private static Cell PineSpray()
    {
        var c = new Cell();
        const int seed = 2020;
        void Brush(Vector2 a, Vector2 b, float reach, float light, int id)
        {
            float ang = Mathf.Atan2(b.y - a.y, b.x - a.x);
            for (int pass = 0; pass < 2; pass++)
            for (int k = 0; k < 120; k++)
            {
                int n = k + pass * 1000;
                float t = R(n, 5, seed + id), side = (k & 1) == 0 ? 1f : -1f;
                Vector2 on = Vector2.Lerp(a, b, t);
                float open = Mathf.Lerp(.05f, 1.18f, Mathf.Pow(R(n, 6, seed + id), .8f)) * Mathf.Lerp(1f, .85f, t);
                float l = reach * Mathf.Lerp(.72f, 1.08f, R(n, 7, seed + id)) * Mathf.Lerp(.85f, 1f, Mathf.Sin(t * Mathf.PI));
                float tone = pass == 0 ? light * .22f : Mathf.Clamp01(light + (R(n, 8, seed + id) - .5f) * .5f);
                c.Stroke(on, on + Dir(ang + side * open) * l, 1.15f, .4f, Green(tone * .35f), Green(tone));
            }
            // a few stronger needle bundles reach past the rest: they keep the outline spiky at a distance
            for (int k = 0; k < 17; k++)
            {
                float fan = (k - 8f) / 8f, t = .25f + .7f * (1f - Mathf.Abs(fan)), tone = Mathf.Clamp01(light + (R(k, 9, seed + id) - .4f) * .5f);
                Vector2 on = Vector2.Lerp(a, b, t), e = on + Dir(ang + fan * 1.2f) * reach * Mathf.Lerp(1.1f, 1.5f, R(k, 10, seed + id));
                c.Stroke(on, e, 2.4f, .8f, Green(tone * .4f), Green(tone));
            }
            // snow settles in strips across the brush, along the needles' own direction
            for (int k = -3; k <= 3; k++)
                c.Shoots.Add((Vector2.Lerp(a, b, .25f + .12f * Mathf.Abs(k)), Vector2.Lerp(a, b, .6f) + Dir(ang + k * .3f) * reach * .85f));
        }
        var fork = new Vector2(128f, 62f);
        Vector2 left = fork + Dir(Mathf.PI * .5f + .82f) * 76f, right = new Vector2(128f, 84f) + Dir(Mathf.PI * .5f - .74f) * 70f, top = new Vector2(128f, 188f);
        c.Stroke(fork, left, 2.2f, 1.2f, Twig, Twig);
        c.Stroke(new Vector2(128f, 84f), right, 2.2f, 1.2f, Twig, Twig);
        Brush(Vector2.Lerp(fork, left, .42f), left, 36f, .60f, 1);
        Brush(Vector2.Lerp(new Vector2(128f, 84f), right, .42f), right, 37f, .70f, 2);
        Brush(new Vector2(128f, 122f), top, 42f, .78f, 3);
        c.Stroke(new Vector2(128f, 1f), new Vector2(128f, 132f), 3.6f, 1.8f, Twig, Twig);
        return c;
    }

    // Leaves on forking twigs: a stem with staggered side twigs, each with twiglets of its own. The
    // twigs end at different lengths, so the outline is ragged and sky shows between them.
    private static Cell LeafCluster(bool small)
    {
        var c = new Cell();
        int seed = small ? 2040 : 2030;
        var leaves = new List<(Vector2 at, float ang, int id)>();
        var twigs = new List<(Vector2 a, Vector2 b, float w)>();
        float gap = small ? 7.5f : 11f;
        void Twiglet(Vector2 a, float ang, float len, float w, int id)
        {
            Vector2 m = a + Dir(ang) * len * .5f, b = m + Dir(ang + (R(id, 1, seed) - .5f) * .7f) * len * .5f;
            twigs.Add((a, m, w)); twigs.Add((m, b, w * .7f));
            c.Shoots.Add((a, m)); c.Shoots.Add((m, b));
            int n = Mathf.Max(2, Mathf.RoundToInt(len / gap));
            for (int k = 0; k < n; k++)
            {
                float t = (k + .6f + .5f * R(id * 40 + k, 2, seed)) / (n + .3f);
                Vector2 on = t < .5f ? Vector2.Lerp(a, m, t * 2f) : Vector2.Lerp(m, b, t * 2f - 1f);
                float g = (k & 1) == 0 ? 1f : -1f;
                leaves.Add((on, ang + g * Mathf.Lerp(.45f, 1.25f, R(id * 40 + k, 3, seed)), id * 40 + k));
            }
            leaves.Add((b, ang + (R(id, 4, seed) - .5f) * .5f, id * 40 + 38));
        }
        const int main = 11;
        for (int k = 0; k < main; k++)
        {
            float t = k / (main - 1f), g = (k & 1) == 0 ? 1f : -1f;
            float y = Mathf.Lerp(46f, 172f, t) + (R(k, 5, seed) - .5f) * 10f;
            float ang = Mathf.PI * .5f - g * Mathf.Lerp(1.18f, .28f, t) * Mathf.Lerp(.85f, 1.12f, R(k, 6, seed));
            float len = Mathf.Lerp(96f, 58f, t) * Mathf.Lerp(.66f, 1.08f, R(k, 7, seed));
            var a = new Vector2(128f, y);
            Twiglet(a, ang, len, 1.9f, k + 1);
            for (int j = 0; j < 2; j++)
                Twiglet(a + Dir(ang) * len * Mathf.Lerp(.34f, .62f, j), ang + (j == 0 ? 1f : -1f) * Mathf.Lerp(.6f, 1f, R(k * 3 + j, 8, seed)),
                    len * Mathf.Lerp(.34f, .5f, R(k * 3 + j, 9, seed)), 1.3f, 100 + k * 3 + j);
        }
        Twiglet(new Vector2(128f, 176f), Mathf.PI * .5f + .1f, 52f, 1.6f, 90);
        float L = small ? 14f : 22f, W = small ? 8f : 12.5f;
        for (int pass = 0; pass < 3; pass++)
        {
            if (pass == 1)
            {
                foreach (var (a, b, w) in twigs) c.Stroke(a, b, w, w * .8f, Twig, Twig);
                c.Stroke(new Vector2(128f, 1f), new Vector2(128f, 178f), 3.6f, 1.6f, Twig, Twig);
            }
            foreach (var (at, ang, id) in leaves)
            {
                if ((int)(R(id, 16, seed) * 2.99f) != pass) continue;
                float tone = Mathf.Lerp(.14f, .74f, pass * .5f) + (R(id, 17, seed) - .5f) * .3f, k = Mathf.Lerp(.72f, 1.15f, R(id, 18, seed));
                Vector2 end = at + Dir(ang) * L * k;
                if (end.x < 6f || end.x > 250f || end.y > 246f) continue;
                c.Leaf(at, ang, L * k, W * k, Green(Mathf.Clamp01(tone)));
            }
        }
        return c;
    }

    // Broken pillows of settled snow along the shoots. level is how much of the shoots stays bare,
    // widest the thickness of a pillow in texels, reach how far out along a shoot snow can lie. They
    // bridge the gaps between needles, stop short of the outline and taper at both ends.
    private static Cell SnowOn(Cell green, int seed, float level, float patch, float widest, float reach)
    {
        var near = new float[S * S];
        const int r = 2;
        for (int y = r; y < S - r; y++)
        for (int x = r; x < S - r; x++)
        {
            float sum = 0f;
            for (int j = -r; j <= r; j++) for (int i = -r; i <= r; i++) sum += Mathf.Min(1f, green.A[(y + j) * S + x + i] * 1.5f);
            near[y * S + x] = sum / ((2 * r + 1) * (2 * r + 1));
        }
        var c = new Cell();
        int id = 0;
        foreach (var (a, b) in green.Shoots)
        {
            id++;
            float len = Vector2.Distance(a, b);
            int n = Mathf.CeilToInt(len / 2f);
            for (int k = 0; k <= n; k++)
            {
                float t = k / (float)n;
                if (t > reach) break;
                Vector2 p = Vector2.Lerp(a, b, t);
                float hold = CedarNoise.Fbm(p.x / patch, p.y / patch, seed, 2) + (R(id, 1, seed) - .5f) * .12f - level;
                if (hold <= 0f) continue;
                float w = Mathf.Min(widest, hold * 42f) * Mathf.Lerp(.55f, 1.15f, CedarNoise.Fbm(p.x / 6f, p.y / 6f, seed + 5, 2)) * Mathf.Lerp(1f, .6f, t);
                if (w > 1.2f) c.Stroke(p, p + (b - a) / Mathf.Max(1f, len) * 1.5f, w, w, Color.white, Color.white);
            }
        }
        // thickness: how deep a texel lies inside its pillow, for a lit crown and a cooler rim
        var thick = Blur(c.A, 4);
        for (int y = 0; y < S; y++)
        for (int x = 0; x < S; x++)
        {
            int i = y * S + x;
            if (c.A[i] <= 0f) continue;
            float grain = CedarNoise.Fbm(x / 5f, y / 5f, seed + 9, 2);
            float keep = Mathf.Clamp01((near[i] - .50f) * 5f) * Mathf.Clamp01(c.A[i] * 1.6f - (1f - grain) * .55f);
            c.A[i] = keep < .08f ? 0f : keep;
            c.C[i] = Color.Lerp(new Color(.80f, .83f, .87f), new Color(.975f, .965f, .945f), Mathf.Clamp01(thick[i] * 1.25f - .25f + (grain - .5f) * .5f));
        }
        return c;
    }

    private static float[] Blur(float[] a, int r)
    {
        var t = new float[S * S]; var o = new float[S * S];
        for (int y = 0; y < S; y++) for (int x = 0; x < S; x++) { float s = 0f; for (int k = -r; k <= r; k++) s += a[y * S + Mathf.Clamp(x + k, 0, S - 1)]; t[y * S + x] = s / (2 * r + 1); }
        for (int y = 0; y < S; y++) for (int x = 0; x < S; x++) { float s = 0f; for (int k = -r; k <= r; k++) s += t[Mathf.Clamp(y + k, 0, S - 1) * S + x]; o[y * S + x] = s / (2 * r + 1); }
        return o;
    }

    /// <summary>The green spray with its snow painted on and a little shade on the needles around each pillow.</summary>
    private static Cell Laid(Cell green, Cell snow)
    {
        float[] round = Blur(snow.A, 3);
        var c = new Cell();
        for (int i = 0; i < c.A.Length; i++)
        {
            c.A[i] = green.A[i];
            Color under = green.C[i] * (1f - .30f * Mathf.Clamp01(round[i] * 1.6f));
            c.C[i] = Color.Lerp(under, snow.C[i], Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(snow.A[i] * 1.3f)));
        }
        return c;
    }

    // View of a real template from a little above, rasterised once: this is what the overview cards show.
    private static Cell Portrait(Color[,] atlas, TreeTemplate t)
    {
        const int k = 3, n = S * k;
        var depth = new float[n * n]; var col = new Color[n * n]; var hit = new bool[n * n];
        for (int i = 0; i < depth.Length; i++) depth[i] = float.MaxValue;
        float half = 0f, top = 0f;
        Quaternion q = Quaternion.Euler(-20f, 0f, 0f) * Quaternion.Euler(0f, 25f, 0f);
        foreach (Vector3 v in t.Green.V) { Vector3 p = q * v; half = Mathf.Max(half, Mathf.Abs(p.x)); top = Mathf.Max(top, p.y); }
        Vector3 To(Vector3 v) { Vector3 p = q * v; return new Vector3((p.x / (half * 2.06f) + .5f) * n, Mathf.Max(0f, p.y / (top * 1.03f)) * n, p.z); }
        void Draw(MeshBuilder m, int kind)
        {
            foreach (List<int> sub in m.Sub)
            for (int i = 0; i < sub.Count; i += 3)
            {
                int ia = sub[i], ib = sub[i + 1], ic = sub[i + 2];
                Vector3 a = To(m.V[ia]), b = To(m.V[ib]), c = To(m.V[ic]);
                float area = (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);
                if (Mathf.Abs(area) < 1e-3f) continue;
                int x0 = Mathf.Max(0, (int)Mathf.Min(a.x, Mathf.Min(b.x, c.x))), x1 = Mathf.Min(n - 1, (int)Mathf.Max(a.x, Mathf.Max(b.x, c.x)) + 1);
                int y0 = Mathf.Max(0, (int)Mathf.Min(a.y, Mathf.Min(b.y, c.y))), y1 = Mathf.Min(n - 1, (int)Mathf.Max(a.y, Mathf.Max(b.y, c.y)) + 1);
                for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    float px = x + .5f, py = y + .5f;
                    float wb = ((px - a.x) * (c.y - a.y) - (py - a.y) * (c.x - a.x)) / area;
                    float wc = ((b.x - a.x) * (py - a.y) - (b.y - a.y) * (px - a.x)) / area;
                    float wa = 1f - wb - wc;
                    if (wa < 0f || wb < 0f || wc < 0f) continue;
                    float z = a.z * wa + b.z * wb + c.z * wc;
                    int at = y * n + x;
                    if (z >= depth[at]) continue;
                    Color vc = m.C[ia] * wa + m.C[ib] * wb + m.C[ic] * wc;
                    Color o;
                    if (kind == 0) o = new Color(.40f, .36f, .32f) * vc.r;
                    else
                    {
                        Vector2 uv = m.UV[ia] * wa + m.UV[ib] * wb + m.UV[ic] * wc;
                        Color tx = atlas[Mathf.Clamp((int)(uv.x * S * CedarWinterTextures.AtlasCols), 0, S * CedarWinterTextures.AtlasCols - 1), Mathf.Clamp((int)(uv.y * S * CedarWinterTextures.AtlasRows), 0, S * CedarWinterTextures.AtlasRows - 1)];
                        if (tx.a < .42f) continue;
                        // needles take the shade of their place in the crown; snow only cools a little there
                        float white = Mathf.Clamp01((Mathf.Min(tx.r, Mathf.Min(tx.g, tx.b)) - .58f) * 6f), lum = vc.g;
                        Color hue = Color.Lerp(vc, Color.Lerp(new Color(.80f, .85f, .92f), Color.white, Mathf.Clamp01(lum * 1.6f - .6f)), white);
                        o = new Color(tx.r * hue.r, tx.g * hue.g, tx.b * hue.b);
                    }
                    float ny = m.N[ia].y * wa + m.N[ib].y * wb + m.N[ic].y * wc;
                    depth[at] = z; hit[at] = true; col[at] = o * (kind == 0 ? 1f : Mathf.Lerp(.84f, 1.06f, ny));
                }
            }
        }
        Draw(t.Wood, 0); Draw(t.Green, 1);
        Draw(t.Snow, 2);
        var cell = new Cell();
        for (int y = 0; y < S - 3; y++)
        for (int x = 2; x < S - 2; x++)
        {
            Color sum = Color.clear; int got = 0;
            for (int j = 0; j < k; j++) for (int i = 0; i < k; i++) { int at = (y * k + j) * n + x * k + i; if (hit[at]) { sum += col[at]; got++; } }
            if (got == 0) continue;
            cell.C[y * S + x] = sum / got;
            cell.A[y * S + x] = got / (float)(k * k);
        }
        return cell;
    }
}
