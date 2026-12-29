using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

// Textures for the winter art pass (generated once, then reused): frozen soil and dead grass,
// snow and rock relief (slope maps), an earth-and-snow trail bed, bark, the crown-card atlas
// (leaf clusters, conifer sprays, shrubs, grass) and the cast-shadow falloff atlas.
internal static class CedarWinterTextures
{
    public const string Folder = CedarTextures.Folder;
    public static Texture2D Soil, SnowNrm, RockNrm, Rock, TrailEarth, Bark, Foliage, ShadowAtlas, IceStructure;

    // Foliage atlas: 4 x 8 cells of 256 px. 6 shrub and 7 grass are drawn here; every other cell
    // belongs to the trees (leaf clusters, needle sprays, their snow, overview crowns): see CedarTreeTextures.
    public const int AtlasCols = 4, AtlasRows = 8;
    public static Rect Cell(int i) => new Rect((i % AtlasCols) / (float)AtlasCols, (i / AtlasCols) / (float)AtlasRows,
                                              1f / AtlasCols, 1f / AtlasRows);

    public static void EnsureAll(bool force = false)
    {
        // Temp/CedarValleyBuild/regen_winter.txt forces regeneration on the next build.
        string flag = Path.Combine(CedarValleyBuilder.OutDir, "regen_winter.txt");
        if (File.Exists(flag)) { force = true; File.Delete(flag); }
        Directory.CreateDirectory(Folder);
        Soil = Get("CV_WinterSoil", force, () => Make(512, SoilPixel), true, false);
        Landscape(force);
        Bark = Get("CV_WinterBark", force, () => Make(256, BarkPixel), true, false);
        Foliage = Get("CV_FoliageAtlas", force, FoliageAtlas, true, false, cutout: true);
        ShadowAtlas = Get("CV_ShadowAtlas", force, ShadowPixels, true, true, shadow: true);
    }

    /// <summary>Snow and rock relief, rock, trail wear and ice structure. The relief maps hold slopes: compressed, they shade as blocks.</summary>
    internal static void Landscape(bool force)
    {
        SnowNrm = Get("CV_SnowRelief", force, () => SlopeMap(512, SnowHeight, 7f), false, false, smooth: true);
        RockNrm = Get("CV_RockRelief", force, () => SlopeMap(512, RockHeight, 5f), false, false, smooth: true);
        Rock = Get("CV_WinterRock", force, () => Make(512, RockPixel), true, false);
        TrailEarth = Get("CV_TrailEarth", force, () => Make(512, TrailPixel()), true, false);
        IceStructure = Get("CV_IceStructure", force, () => Make(512, IcePixel), false, false);
    }

    private static Texture2D Get(string name, bool force, Func<Color[,]> make, bool srgb, bool clamp, bool cutout = false, bool shadow = false, bool smooth = false)
    {
        string path = Folder + "/" + name + ".png";
        var existing = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        if (existing != null && !force) return existing;
        Color[,] px = make();
        int w = px.GetLength(0), h = px.GetLength(1);
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false, !srgb);
        var flat = new Color[w * h];
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) flat[y * w + x] = px[x, y];
        tex.SetPixels(flat);
        tex.Apply();
        File.WriteAllBytes(path, tex.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(tex);
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
        var imp = (TextureImporter)AssetImporter.GetAtPath(path);
        imp.textureType = TextureImporterType.Default;
        imp.sRGBTexture = srgb;
        imp.mipmapEnabled = true;
        imp.wrapMode = clamp || cutout ? TextureWrapMode.Clamp : TextureWrapMode.Repeat;
        imp.filterMode = FilterMode.Trilinear;
        imp.anisoLevel = cutout || shadow ? 1 : 8;
        imp.maxTextureSize = Mathf.Max(w, h);
        imp.alphaIsTransparency = cutout || shadow;
        if (cutout)
        {
            imp.mipMapsPreserveCoverage = true;
            imp.alphaTestReferenceValue = 0.42f;
        }
        imp.textureCompression = smooth ? TextureImporterCompression.Uncompressed : TextureImporterCompression.Compressed;
        imp.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    private static Color[,] Make(int size, Func<float, float, Color> pixel)
    {
        var px = new Color[size, size];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
            px[x, y] = pixel((x + 0.5f) / size, (y + 0.5f) / size);
        return px;
    }

    private static Color Mix(Color a, Color b, float t) => Color.LerpUnclamped(a, b, t);

    // ------------------------------------------------------------ soil (tile 5 m)
    private static Color SoilPixel(float u, float v)
    {
        float n = CedarNoise.FbmP(u, v, 6, 1501, 5);
        float fine = CedarNoise.FbmP(u, v, 40, 1502, 2);
        Color earth = Mix(new Color(0.33f, 0.28f, 0.23f), new Color(0.47f, 0.41f, 0.33f), n * 0.8f + fine * 0.2f);
        // dead grass in clumps; strands run in loose directions
        float clump = Mathf.Clamp01((CedarNoise.FbmP(u, v, 9, 1503, 3) - 0.42f) * 3.2f);
        float strands = CedarNoise.FbmP(u * 1f, v, 90, 1504, 2);
        float strands2 = CedarNoise.FbmP(u + v * 0.3f, v - u * 0.2f, 70, 1505, 2);
        float grass = clump * Mathf.Clamp01((Mathf.Max(strands, strands2) - 0.45f) * 4f);
        Color straw = Mix(new Color(0.55f, 0.48f, 0.34f), new Color(0.71f, 0.63f, 0.47f), fine);
        Color c = Mix(earth, straw, grass * 0.85f);
        // pebbles
        Vector2 w = CedarNoise.WorleyP(u, v, 26, 1506);
        float pebble = Mathf.Clamp01((0.28f - w.x) * 6f) * (CedarNoise.Rand(Mathf.FloorToInt(u * 26), Mathf.FloorToInt(v * 26), 1507) > 0.62f ? 1f : 0f);
        c = Mix(c, new Color(0.52f, 0.51f, 0.49f), pebble * 0.7f);
        // snow lingering in hollows between tufts
        float hollow = Mathf.Clamp01((0.38f - n) * 3f) * (1f - grass);
        c = Mix(c, new Color(0.86f, 0.88f, 0.9f), hollow * 0.55f);
        c.a = Mathf.Clamp01(0.25f + grass * 0.65f + pebble * 0.4f - hollow * 0.3f); // emergence height
        return c;
    }

    // ------------------------------------------------------------ relief maps
    private static float SnowHeight(float u, float v)
    {
        float drift = CedarNoise.FbmP(u, v, 3, 1511, 4);
        float grain = CedarNoise.FbmP(u, v, 64, 1512, 2);
        float warp = CedarNoise.FbmP(u, v, 5, 1513, 2) * 4f;
        float ripple = Mathf.Sin((u * 0.86f + v * 0.5f) * Mathf.PI * 2f * 14f + warp) * 0.5f + 0.5f;
        return drift * 1.0f + ripple * 0.06f * drift + grain * 0.1f;
    }

    // Rock is sampled on its side: u runs along the face, v up it. Creases of falling size divide it
    // into buttresses, blocks and chips, each a little wider than tall; the creases are dark, sharp and
    // where snow lodges (the ground shader reads them from the colour).
    private static float RockForm(float u, float v)
    {
        float wu = u + (CedarNoise.FbmP(u, v, 4, 1521, 3) - .5f) * .16f, wv = v + (CedarNoise.FbmP(u, v, 4, 1522, 3) - .5f) * .10f;
        float C(int p, int seed) => Mathf.Abs(2f * CedarNoise.ValueP(wu * p, wv * p * 2, p, seed) - 1f);
        return Mathf.Clamp01(.44f * C(3, 1523) + .30f * C(7, 1526) + .18f * C(17, 1527) + .12f * C(37, 1528));
    }

    private static float RockHeight(float u, float v) => RockForm(u, v) * 1.15f + CedarNoise.FbmP(u, v, 5, 1529, 3) * .4f;

    private static Color[,] SlopeMap(int size, Func<float, float, float> height, float gain)
    {
        var h = new float[size, size];
        for (int y = 0; y < size; y++) for (int x = 0; x < size; x++) h[x, y] = height((x + 0.5f) / size, (y + 0.5f) / size);
        var px = new Color[size, size];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float dx = h[(x + 1) % size, y] - h[(x + size - 1) % size, y];
            float dz = h[x, (y + 1) % size] - h[x, (y + size - 1) % size];
            float sx = Mathf.Clamp(-dx * gain * size / 512f * 0.5f, -0.5f, 0.5f);
            float sz = Mathf.Clamp(-dz * gain * size / 512f * 0.5f, -0.5f, 0.5f);
            px[x, y] = new Color(0.5f + sx, 0.5f + sz, 0.5f, 1f);
        }
        return px;
    }

    // ------------------------------------------------------------ rock: grey with muted brown
    private static Color RockPixel(float u, float v)
    {
        float form = RockForm(u, v), mass = CedarNoise.FbmP(u, v, 4, 1531, 4);
        float warm = CedarNoise.FbmP(u, v, 3, 1524, 3), fine = CedarNoise.FbmP(u, v, 64, 1530, 2);
        float t = Mathf.Clamp01(Mathf.Pow(form * 1.45f, .75f) + (mass - .5f) * .35f + (fine - .5f) * .22f);
        Color grey = Mix(new Color(0.21f, 0.215f, 0.23f), new Color(0.64f, 0.635f, 0.62f), t);
        Color brown = Mix(new Color(0.24f, 0.215f, 0.195f), new Color(0.60f, 0.555f, 0.50f), t);
        Color c = Mix(grey, brown, Mathf.Clamp01((warm - 0.42f) * 2.4f) * 0.32f);
        float lichen = Mathf.Clamp01((CedarNoise.FbmP(u, v, 16, 1525, 3) - 0.68f) * 5f);
        c = Mix(c, new Color(0.55f, 0.56f, 0.45f), lichen * 0.2f);
        c.a = 1f;
        return c;
    }

    // ------------------------------------------------------------ trail wear: u across 2.6 m, v along 5.2 m
    // Alpha is how worn the snow is. Runner lanes come and go, boots leave shallow marks between them
    // and grit gathers where the snow is thinnest. Untouched packed snow stays transparent.
    private static Func<float, float, Color> TrailPixel()
    {
        const float wide = 2.6f, tall = 5.2f;
        var prints = new Vector4[46]; // x, y in metres, direction, length
        for (int i = 0; i < prints.Length; i++)
            prints[i] = new Vector4(wide * .5f + ((i & 1) == 0 ? -.13f : .13f) + (CedarNoise.Rand(i, 1, 1536) - .5f) * .7f, (i + CedarNoise.Rand(i, 2, 1536)) / prints.Length * tall,
                (CedarNoise.Rand(i, 3, 1536) - .5f) * .7f, Mathf.Lerp(.25f, .31f, CedarNoise.Rand(i, 4, 1536)));
        return (u, v) =>
        {
            float x = u * wide, y = v * tall;
            float n = CedarNoise.FbmP(u, v, 5, 1531, 4), fine = CedarNoise.FbmP(u, v, 48, 1532, 2);
            float wob = (CedarNoise.FbmP(.3f, v, 4, 1533, 2) - .5f) * .22f;
            float lane = 0f;
            for (int side = -1; side <= 1; side += 2)
            {
                float d = x - wide * .5f - side * .43f - wob;
                float hold = Mathf.SmoothStep(0f, 1f, (CedarNoise.FbmP(side * .21f + .5f, v, 6, 1534 + side, 3) - .30f) * 3.2f);
                lane = Mathf.Max(lane, Mathf.Exp(-(d * d) / .013f) * Mathf.Lerp(.35f, 1f, hold));
            }
            float boot = 0f;
            foreach (Vector4 p in prints)
            {
                float dx = x - p.x, dy = Mathf.Repeat(y - p.y + tall * .5f, tall) - tall * .5f;
                if (dx * dx + dy * dy > .06f) continue;
                float c = Mathf.Cos(p.z), s = Mathf.Sin(p.z), a = dx * c + dy * s, b = dy * c - dx * s;
                float sole = a * a / .0026f + (b - p.w * .15f) * (b - p.w * .15f) / (p.w * p.w * .115f), heel = a * a / .0018f + (b + p.w * .31f) * (b + p.w * .31f) / (p.w * p.w * .034f);
                boot = Mathf.Max(boot, Mathf.Clamp01((1.15f - Mathf.Min(sole, heel)) * 2.2f));
            }
            Color trodden = Mix(new Color(.60f, .565f, .52f), new Color(.72f, .69f, .65f), .25f + .6f * n + .15f * fine);
            Color earth = Mix(new Color(.43f, .375f, .315f), new Color(.55f, .49f, .42f), fine);
            float bare = Mathf.Clamp01((lane * (.4f + 1.1f * n) - .62f) * 3f + (fine - .55f) * .5f) * lane;
            Color col = Mix(trodden, earth, bare * .55f);
            col.a = Mathf.Clamp01(lane * (.50f + .35f * n) + bare * .15f + boot * .34f + Mathf.Clamp01(n - .62f) * .35f);
            if (CedarNoise.Rand(Mathf.FloorToInt(u * 512), Mathf.FloorToInt(v * 512), 1535) > .9935f) { col = Mix(col, new Color(.34f, .30f, .26f), .7f); col.a = Mathf.Max(col.a, .55f * lane + .2f); }
            return col;
        };
    }

    // ------------------------------------------------------------ river ice structure (data): R frost clouds, G hairline fractures, B flow streaks
    private static Color IcePixel(float u, float v)
    {
        float wu = u + (CedarNoise.FbmP(u, v, 5, 1561, 3) - .5f) * .13f, wv = v + (CedarNoise.FbmP(u, v, 5, 1562, 3) - .5f) * .13f;
        float frost = CedarNoise.FbmP(u, v, 4, 1563, 5);
        Vector2 a = CedarNoise.WorleyP(wu, wv, 3, 1564), b = CedarNoise.WorleyP(wu, wv, 8, 1565);
        // long fractures stay whole for a while, then heal over; the finer ones are only traces
        float here = Mathf.Clamp01((CedarNoise.FbmP(u, v, 4, 1566, 2) - .50f) * 5f), there = Mathf.Clamp01((CedarNoise.FbmP(u, v, 6, 1567, 2) - .60f) * 5f);
        float crack = Mathf.Max(Mathf.Clamp01(1f - (a.y - a.x) * 60f) * here, Mathf.Clamp01(1f - (b.y - b.x) * 30f) * there * .35f);
        float streak = CedarNoise.FbmP(u * 4f, v, 10, 1568, 3);
        return new Color(frost, crack, streak, 1f);
    }

    private static Color BarkPixel(float u, float v)
    {
        // u runs along the stem (cylinder UV x), v around it
        float n = CedarNoise.FbmP(u * 0.25f, v, 10, 1541, 4);
        float fissure = Mathf.Clamp01((CedarNoise.FbmP(u * 0.15f, v, 18, 1542, 2) - 0.58f) * 5f);
        Color c = Mix(new Color(0.26f, 0.24f, 0.22f), new Color(0.47f, 0.44f, 0.41f), n);
        c *= 1f - 0.4f * fissure;
        float lichen = Mathf.Clamp01((CedarNoise.FbmP(u, v, 12, 1543, 3) - 0.66f) * 4f);
        c = Mix(c, new Color(0.58f, 0.6f, 0.53f), lichen * 0.35f);
        c.a = 1f;
        return c;
    }

    // ------------------------------------------------------------ crown card atlas
    private sealed class Canvas2D
    {
        public readonly int W, H;
        public readonly float[,] A, F, Tn; // coverage, frost amount, tone
        public readonly Color[,] Base;
        public Canvas2D(int w, int h) { W = w; H = h; A = new float[w, h]; F = new float[w, h]; Tn = new float[w, h]; Base = new Color[w, h]; }

        // Antialiased capsule stamp in pixel coordinates, clipped to the cell rect.
        public float Tone = 1f;
        public void Capsule(Vector2 a, Vector2 b, float ra, float rb, Color col, float frost, RectInt clip)
        {
            int x0 = Mathf.Max(clip.xMin, Mathf.FloorToInt(Mathf.Min(a.x, b.x) - Mathf.Max(ra, rb) - 2));
            int x1 = Mathf.Min(clip.xMax - 1, Mathf.CeilToInt(Mathf.Max(a.x, b.x) + Mathf.Max(ra, rb) + 2));
            int y0 = Mathf.Max(clip.yMin, Mathf.FloorToInt(Mathf.Min(a.y, b.y) - Mathf.Max(ra, rb) - 2));
            int y1 = Mathf.Min(clip.yMax - 1, Mathf.CeilToInt(Mathf.Max(a.y, b.y) + Mathf.Max(ra, rb) + 2));
            Vector2 ab = b - a;
            float l2 = Mathf.Max(1e-5f, ab.sqrMagnitude);
            for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                var p = new Vector2(x + 0.5f, y + 0.5f);
                float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / l2);
                float r = Mathf.Lerp(ra, rb, t);
                float d = Vector2.Distance(p, a + ab * t);
                float cov = Mathf.Clamp01(r + 0.5f - d);
                if (cov <= 0f) continue;
                if (cov >= A[x, y])
                {
                    Base[x, y] = col;
                    // frost sits on the upper side of thicker twigs, all over the fine ones
                    Vector2 side = new Vector2(-ab.y, ab.x).normalized;
                    float upper = Mathf.Clamp01(0.5f + Vector2.Dot(p - (a + ab * t), side.y >= 0 ? side : -side) / Mathf.Max(0.5f, r));
                    F[x, y] = Mathf.Clamp01(frost * Mathf.Lerp(1f, upper, Mathf.Clamp01((r - 1f) / 2.5f)));
                    Tn[x, y] = Tone;
                }
                A[x, y] = Mathf.Max(A[x, y], cov);
            }
        }

        public void Dot(Vector2 c, float r, Color col, float frost, RectInt clip) => Capsule(c, c, r, r, col, frost, clip);
    }

    private static Color[,] FoliageAtlas()
    {
        const int cell = 256;
        var cv = new Canvas2D(cell * AtlasCols, cell * AtlasRows);
        for (int i = 0; i < AtlasCols * AtlasRows; i++)
        {
            var clip = new RectInt((i % AtlasCols) * cell, (i / AtlasCols) * cell, cell, cell);
            cv.Tone = 1f;
            if (i == 6) Shrub(cv, clip);
            else if (i == 7) GrassTuft(cv, clip);
        }
        var px = new Color[cv.W, cv.H];
        Color frostCol = new Color(0.87f, 0.885f, 0.905f), fill = new Color(0.66f, 0.68f, 0.7f, 0f);
        for (int y = 0; y < cv.H; y++)
        for (int x = 0; x < cv.W; x++)
        {
            float a = cv.A[x, y];
            if (a <= 0f) { px[x, y] = fill; continue; }
            float sparkle = 0.94f + 0.12f * CedarNoise.Rand(x, y, 1551);
            Color c = Mix(cv.Base[x, y], frostCol * sparkle, cv.F[x, y]) * (cv.Tn[x, y] > 0f ? cv.Tn[x, y] : 1f);
            c.a = a;
            px[x, y] = c;
        }
        CedarTreeTextures.Fill(px); // every tree cell; shrub and grass stay as drawn above
        return px;
    }

    internal static Color[,] FoliagePixels() => FoliageAtlas();

    /// <summary>Rewrites only the tree cells of the saved atlas. Its other cells, GUID and import settings stay.</summary>
    internal static void RefreshTreeCells()
    {
        string path = Folder + "/CV_FoliageAtlas.png";
        var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        tex.LoadImage(File.ReadAllBytes(path));
        const int w = 256 * AtlasCols, h = 256 * AtlasRows;
        if (tex.width != w || tex.height != h && tex.height != 1024) throw new InvalidOperationException("Unexpected atlas size " + tex.width + " x " + tex.height);
        // the first four rows keep their place, so an atlas from before the snow levels grows upward
        Color32[] had = tex.GetPixels32();
        var flat = new Color32[w * h];
        Array.Copy(had, flat, had.Length);
        if (tex.height != h) { UnityEngine.Object.DestroyImmediate(tex); tex = new Texture2D(w, h, TextureFormat.RGBA32, false); }
        var px = new Color[w, h];
        CedarTreeTextures.Fill(px);
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            int cell = y / 256 * AtlasCols + x / 256;
            if (cell != 6 && cell != 7) flat[y * w + x] = px[x, y];
        }
        tex.SetPixels32(flat);
        tex.Apply();
        File.WriteAllBytes(path, tex.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(tex);
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
        var imp = (TextureImporter)AssetImporter.GetAtPath(path);
        if (imp.maxTextureSize < h) { imp.maxTextureSize = h; imp.SaveAndReimport(); }
        Foliage = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    private static void Shrub(Canvas2D cv, RectInt clip)
    {
        int seed = 1800;
        Vector2 root = new Vector2(clip.x + clip.width * 0.5f, clip.y + 2f);
        for (int s = 0; s < 14; s++)
        {
            float ang = Mathf.PI * 0.5f + (CedarNoise.Rand(s, 1, seed) - 0.5f) * 1.7f;
            float len = clip.height * Mathf.Lerp(0.45f, 0.85f, CedarNoise.Rand(s, 2, seed));
            Vector2 p = root + new Vector2((CedarNoise.Rand(s, 3, seed) - 0.5f) * 30f, 0f);
            var stem = Mix(new Color(0.38f, 0.22f, 0.18f), new Color(0.47f, 0.37f, 0.3f), CedarNoise.Rand(s, 4, seed));
            Vector2 prev = p;
            for (int k = 1; k <= 6; k++)
            {
                ang += (CedarNoise.Rand(s, 10 + k, seed) - 0.5f) * 0.3f;
                Vector2 next = prev + new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * len / 6f;
                cv.Capsule(prev, next, 2.2f - k * 0.25f, 2f - k * 0.25f, stem, 0.25f + k * 0.07f, clip);
                if (k > 1)
                {
                    float sa = ang + ((k & 1) == 0 ? 0.7f : -0.7f);
                    cv.Capsule(next, next + new Vector2(Mathf.Cos(sa), Mathf.Sin(sa)) * len * 0.18f, 1f, 0.5f, stem, 0.55f, clip);
                }
                prev = next;
            }
        }
    }

    private static void GrassTuft(Canvas2D cv, RectInt clip)
    {
        int seed = 1900;
        Vector2 root = new Vector2(clip.x + clip.width * 0.5f, clip.y + 2f);
        for (int s = 0; s < 70; s++)
        {
            float ang = Mathf.PI * 0.5f + (CedarNoise.Rand(s, 1, seed) - 0.5f) * 1.3f;
            float len = clip.height * Mathf.Lerp(0.35f, 0.9f, CedarNoise.Rand(s, 2, seed));
            Vector2 p = root + new Vector2((CedarNoise.Rand(s, 3, seed) - 0.5f) * 50f, 0f);
            var straw = Mix(new Color(0.55f, 0.47f, 0.33f), new Color(0.74f, 0.66f, 0.5f), CedarNoise.Rand(s, 4, seed));
            float bend = (CedarNoise.Rand(s, 5, seed) - 0.5f) * 0.6f;
            Vector2 prev = p;
            for (int k = 1; k <= 4; k++)
            {
                ang += bend * 0.25f;
                Vector2 next = prev + new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * len / 4f;
                cv.Capsule(prev, next, 1.3f - k * 0.2f, 1.1f - k * 0.2f, straw, k == 1 ? 0.5f : 0.08f, clip);
                prev = next;
            }
        }
    }

    // ------------------------------------------------------------ shadow atlas (256 x 128)
    private static Color[,] ShadowPixels()
    {
        const int h = 128, w = 256;
        var px = new Color[w, h];
        var twigs = new Canvas2D(128, 128);
        var clip = new RectInt(0, 0, 128, 128);
        for (int s = 0; s < 4; s++)
        {
            int seed = 2000 + s;
            Vector2 c = new Vector2(64, 64);
            for (int k = 0; k < 9; k++)
            {
                float a = CedarNoise.Rand(k, 1, seed) * Mathf.PI * 2f;
                Vector2 end = c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * (30f + 30f * CedarNoise.Rand(k, 2, seed));
                twigs.Capsule(c + (end - c) * 0.2f, end, 3.2f, 1.2f, Color.black, 0f, clip);
                for (int j = 0; j < 7; j++)
                {
                    Vector2 q = Vector2.Lerp(c, end, 0.3f + 0.7f * CedarNoise.Rand(k, 10 + j, seed));
                    float b = a + (CedarNoise.Rand(k, 20 + j, seed) - 0.5f) * 2.2f;
                    twigs.Capsule(q, q + new Vector2(Mathf.Cos(b), Mathf.Sin(b)) * 14f, 1.6f, 0.8f, Color.black, 0f, clip);
                }
            }
        }
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
        {
            int lx = x % 128;
            float dx = (lx + 0.5f) / 64f - 1f, dy = (y + 0.5f) / 64f - 1f;
            float r = Mathf.Sqrt(dx * dx + dy * dy);
            float a = Mathf.Clamp01(1f - r);
            a = a * a * (3f - 2f * a);
            if (x >= 128)
            {
                // blur-free dapple: branch coverage plus light gaps of varying size
                float gaps = CedarNoise.FbmP((lx + 0.5f) / 128f, (y + 0.5f) / 128f, 6, 2011, 3);
                float dapple = Mathf.Clamp01(0.32f + twigs.A[lx, y] * 0.55f + (gaps - 0.45f) * 0.9f);
                a *= Mathf.Lerp(0.55f, 1f, dapple) * Mathf.Lerp(1f, dapple, Mathf.Clamp01(r * 1.3f));
            }
            px[x, y] = new Color(1f, 1f, 1f, a);
        }
        return px;
    }
}
