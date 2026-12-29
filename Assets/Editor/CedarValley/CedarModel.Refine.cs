using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

// Visual refinement of the finished valley. Nothing that placement or play reads is changed here:
// trails, benches, site pads, camp, crossings and the woodland field stay exactly as built. Two
// things are corrected on top of them:
//  * the relief beside the trails. TrailDist stops at 5 m, so the old relief mask jumped from 0 to 1
//    on the jagged edge of each trail segment's box and left rows of teeth along the ridges. The
//    refined ground uses the true distance and eases in over the 9 m that were always intended.
//  * the paint. Rock, thin snow and scour are evaluated per texel for the land maps (CedarLandMaps),
//    so their edges no longer follow the 1.5 m grid.
// Tree, stone and shrub choices keep reading the original ground through the Placement functions;
// only the height at which things stand comes from the refined one.
internal sealed partial class CedarModel
{
    public float[] TrailFar;     // true distance to the nearest trail centre line, up to TrailReach
    public const float TrailReach = 15f;
    private float[] placed;      // ground heights that every seeded placement was decided on
    private static readonly Vector2 Sunward = new Vector2(-.86f, .5f);

    private void Refine(float[] carved)
    {
        placed = Ground;
        TrailFar = TrailField(X0, Z0, Step, Step, NX, NZ, TrailReach);
        Ground = (float[])carved.Clone();
        SculptTerrain(TrailFar);
        RefinePaint();
    }

    /// <summary>Distance to the nearest trail centre line on any regular grid (capped at reach); open water under the decks is left out.</summary>
    public float[] TrailField(float x0, float z0, float sx, float sz, int nx, int nz, float reach)
    {
        var field = new float[nx * nz];
        for (int i = 0; i < field.Length; i++) field[i] = reach;
        foreach (TrailModel t in Trails)
            for (int s = 0; s < t.Line.Count - 1; s++)
            {
                if (t.OnDeck[s] && t.OnDeck[s + 1]) continue;
                Vector2 a = t.Line.P[s], b = t.Line.P[s + 1], ab = b - a;
                float l2 = Mathf.Max(1e-6f, ab.sqrMagnitude);
                int i0 = Mathf.Max(0, Mathf.CeilToInt((Mathf.Min(a.x, b.x) - reach - x0) / sx)), i1 = Mathf.Min(nx - 1, Mathf.FloorToInt((Mathf.Max(a.x, b.x) + reach - x0) / sx));
                int j0 = Mathf.Max(0, Mathf.CeilToInt((Mathf.Min(a.y, b.y) - reach - z0) / sz)), j1 = Mathf.Min(nz - 1, Mathf.FloorToInt((Mathf.Max(a.y, b.y) + reach - z0) / sz));
                for (int j = j0; j <= j1; j++)
                for (int i = i0; i <= i1; i++)
                {
                    var p = new Vector2(x0 + i * sx, z0 + j * sz);
                    float d = Vector2.Distance(p, a + ab * Mathf.Clamp01(Vector2.Dot(p - a, ab) / l2));
                    if (d < field[j * nx + i]) field[j * nx + i] = d;
                }
            }
        return field;
    }

    // ------------------------------------------------------------------ what placement decisions read
    public float PlacementSurface(float x, float z) => Triangulated(placed, x, z);
    public float PlacementSlope(int i, int j) => SlopeOf(placed, i, j);
    public Vector3 PlacementNormal(float x, float z)
    {
        const float e = 0.75f;
        float hx = PlacementSurface(x + e, z) - PlacementSurface(x - e, z), hz = PlacementSurface(x, z + e) - PlacementSurface(x, z - e);
        return new Vector3(-hx, 2f * e, -hz).normalized;
    }

    // ------------------------------------------------------------------ what lies on top
    public const float ShelfReach = 1.7f; // how far the river's snow shelf runs up the bank

    /// <summary>Height of the ice sheet and its snow shelf at a river section, e metres from the bank line.</summary>
    public float IceTop(int section, float e, float x, float z)
    {
        float y = River.Level[section] + .17f * S01((e + 1.7f) / 2.3f);
        // from the bank line outward the shelf lies on the ground itself, so the two share one smooth
        // edge instead of meeting along the terrain's triangles
        return e > 0f ? Mathf.Max(y, Surface(x, z) + .05f + .15f * S01((ShelfReach - e) / .5f)) : y;
    }

    /// <summary>The visible surface: ice and shelf over the river, ground elsewhere. Shadows and bank stones rest on it.</summary>
    public float TopSurface(float x, float z)
    {
        var p = new Vector2(x, z);
        float e = RiverInfo(p, out int k, out float side) - River.HalfW[k] - BankOffset(k, side);
        return e > ShelfReach ? Surface(x, z) : IceTop(k, e, x, z);
    }

    // ------------------------------------------------------------------ smooth surface
    // Uniform cubic B-spline through a grid field: continuous curvature, so shading taken from it
    // shows no triangles or grid cells whichever terrain mesh is on screen.
    public float Smooth(float[] grid, float x, float z)
    {
        float fx = Mathf.Clamp((x - X0) / Step, 0f, NX - 1.001f), fz = Mathf.Clamp((z - Z0) / Step, 0f, NZ - 1.001f);
        int i = (int)fx, j = (int)fz;
        float tx = fx - i, tz = fz - j;
        float sum = 0f;
        for (int b = -1; b <= 2; b++)
        {
            float wz = Spline(b, tz), row = 0f;
            int jj = Mathf.Clamp(j + b, 0, NZ - 1) * NX;
            for (int a = -1; a <= 2; a++) row += Spline(a, tx) * grid[jj + Mathf.Clamp(i + a, 0, NX - 1)];
            sum += wz * row;
        }
        return sum;
    }

    private static float Spline(int k, float t)
    {
        switch (k)
        {
            case -1: { float u = 1f - t; return u * u * u / 6f; }
            case 0: return (3f * t * t * t - 6f * t * t + 4f) / 6f;
            case 1: return (-3f * t * t * t + 3f * t * t + 3f * t + 1f) / 6f;
            default: return t * t * t / 6f;
        }
    }

    // ------------------------------------------------------------------ paint at any point
    internal struct Cover { public float Rock, Thin, Scour, Edge, Packed; }

    /// <summary>Ground cover at a point. grad is the surface gradient there, trail the true trail distance.</summary>
    public Cover CoverAt(Vector2 p, float h, Vector2 grad, float trail, float convex)
    {
        var c = new Cover();
        float slope = grad.magnitude;
        float d = RiverInfo(p, out int k, out float side);
        float e = c.Edge = d - River.HalfW[k] - BankOffset(k, side);
        float rd = RidgeDistance(p, out float crest);
        float sd = EscarpSigned(p, out float wc, out float hc);
        float n1 = CedarNoise.Fbm(p.x / 9f, p.y / 9f, 611, 3);

        float exposure = CedarNoise.Ridged((p.x + p.y * .38f) / 29f, h / 8f + p.y / 59f, 615);
        float rock = S01((slope - Mathf.Lerp(.74f, .50f, exposure)) / .42f);
                float crestExposure = S01((crest - 10f) / 15f) * S01((12f - rd) / 9f);
        float cliffExposure = CedarNoise.Gauss((sd - wc * .19f) / 16f) * (hc / 15f);
        // crest and cliff rock needs some slope of its own: level shoulders keep their snow
        rock = Mathf.Max(rock, Mathf.Max(crestExposure, cliffExposure) * S01((exposure - .32f) / .56f) * S01((slope - .28f) / .36f) * .8f);
        rock *= Mathf.Lerp(.5f, 1f, S01((n1 + exposure * .32f - .30f) / .5f));
        rock *= S01((trail - 2.4f) / 3.2f) * S01((e - 2.5f) / 4f); // banks are snow shelves, not rock walls
        c.Rock = Mathf.Clamp01(rock);

        float rc = Vector2.Distance(p, Camp);
        c.Packed = rc < 22f ? .32f * S01((22f - rc) / 8f) * (.6f + .8f * n1) : 0f;

        float thin = Mathf.Max(S01((Vector2.Dot(-grad, Sunward) - .3f) / .5f) * .3f, .34f * CedarNoise.Gauss((trail - 3.6f) / 1.3f));
        thin = Mathf.Max(thin, .5f * MeadowMask(p));
        thin = Mathf.Max(thin, .36f * CedarNoise.Gauss((e - 2.4f) / 1.8f));
        thin = Mathf.Max(thin, .36f * S01((24f - rc) / 8f) * S01((rc - 6f) / 6f));
        thin *= (1f - .8f * c.Rock) * Mathf.Lerp(.35f, 1.35f, CedarNoise.Fbm(p.x / 13f, p.y / 13f, 623, 3));
        c.Thin = Mathf.Clamp01(thin) * S01((trail - 1.5f) / 1.2f) * (1f - .7f * c.Packed);
        c.Scour = Mathf.Clamp01(Mathf.Max(Mathf.Max(crestExposure * .95f, S01((h - 24f) / 30f) * .45f), S01((convex - .06f) / .3f) * .55f));
        return c;
    }

    private void RefinePaint()
    {
        var paint = (Color[])Paint.Clone();
        var thin = new float[NX * NZ];
        var scour = new float[NX * NZ];
        Parallel.For(0, NZ, j =>
        {
            for (int i = 0; i < NX; i++)
            {
                int id = Idx(i, j);
                int ia = Mathf.Max(0, i - 1), ib = Mathf.Min(NX - 1, i + 1), ja = Mathf.Max(0, j - 1), jb = Mathf.Min(NZ - 1, j + 1);
                var grad = new Vector2((Ground[Idx(ib, j)] - Ground[Idx(ia, j)]) / ((ib - ia) * Step), (Ground[Idx(i, jb)] - Ground[Idx(i, ja)]) / ((jb - ja) * Step));
                float lap = (Ground[Idx(ia, j)] + Ground[Idx(ib, j)] + Ground[Idx(i, ja)] + Ground[Idx(i, jb)]) * .25f - Ground[id];
                Cover c = CoverAt(new Vector2(GX(i), GZ(j)), Ground[id], grad, TrailFar[id], -lap);
                float shade = Paint[id].b; // woodland floor, unchanged
                paint[id] = new Color(c.Packed, c.Rock, shade, 1f - .09f * shade - Mathf.Clamp01(lap * .7f) * .12f);
                thin[id] = Mathf.Max(c.Thin, shade * .16f * CedarNoise.Fbm(GX(i) / 7f, GZ(j) / 7f, 624, 2));
                scour[id] = c.Scour;
            }
        });
        Paint = paint; Thin = thin; Scour = scour;
    }
}
