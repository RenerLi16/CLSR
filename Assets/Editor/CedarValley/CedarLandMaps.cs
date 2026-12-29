using System.IO;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;

// Land maps: two board-sized textures that give Winter Ground its paint and its shading at 0.45 m,
// independent of the terrain triangles. Distances are stored rather than painted edges, because a
// distance interpolates cleanly: the shader cuts a sharp, smooth path edge out of it at any zoom.
//   masks  R trail distance (0..6 m)   G exposed rock   B thin snow   A river edge (-5..5 m, water below 0)
//   slope  RG surface slope in x and z (signed square root, so gentle snow keeps its precision)
//          B wind scour                A fine occlusion
// Both stay uncompressed: block compression is what made the old relief maps look pixelated.
internal static class CedarLandMaps
{
    public const int Size = 1024;
    public const float TrailRange = 6f, EdgeRange = 5f, SlopeRange = 2.5f;
    public static readonly Vector4 Rect = new Vector4(CedarModel.X0, CedarModel.Z0, 1f / (CedarModel.X1 - CedarModel.X0), 1f / (CedarModel.Z1 - CedarModel.Z0));

    public static string MasksPath(bool practice) => CedarTextures.Folder + (practice ? "/CV_TutorialMasks.png" : "/CV_LandMasks.png");
    public static string SlopePath(bool practice) => CedarTextures.Folder + (practice ? "/CV_TutorialSlope.png" : "/CV_LandSlope.png");

    public static void Bake(CedarModel m, bool practice)
    {
        const int n = Size;
        float sx = (CedarModel.X1 - CedarModel.X0) / n, sz = (CedarModel.Z1 - CedarModel.Z0) / n;
        float x0 = CedarModel.X0 + sx * .5f, z0 = CedarModel.Z0 + sz * .5f;
        float[] trail = m.TrailField(x0, z0, sx, sz, n, n, CedarModel.TrailReach);
        var shadeGrid = new float[m.Ground.Length];
        for (int i = 0; i < shadeGrid.Length; i++) shadeGrid[i] = m.Paint[i].b;

        var cover = new CedarModel.Cover[n * n];
        var height = new float[n * n];
        Parallel.For(0, n, j =>
        {
            for (int i = 0; i < n; i++)
            {
                float x = x0 + i * sx, z = z0 + j * sz;
                const float e = .75f;
                float h = m.Smooth(m.Ground, x, z);
                float hx0 = m.Smooth(m.Ground, x - e, z), hx1 = m.Smooth(m.Ground, x + e, z), hz0 = m.Smooth(m.Ground, x, z - e), hz1 = m.Smooth(m.Ground, x, z + e);
                var grad = new Vector2(hx1 - hx0, hz1 - hz0) / (2f * e);
                float convex = h * 4f - hx0 - hx1 - hz0 - hz1; // same scale as the grid Laplacian
                CedarModel.Cover c = m.CoverAt(new Vector2(x, z), h, grad, trail[j * n + i], convex);
                float shade = m.Smooth(shadeGrid, x, z);
                c.Thin = Mathf.Max(c.Thin, shade * .16f * CedarNoise.Fbm(x / 7f, z / 7f, 624, 2));
                cover[j * n + i] = c;
                height[j * n + i] = h + Relief(x, z, h, trail[j * n + i], c, shade);
            }
        });

        var masks = new Color32[n * n];
        var slope = new Color32[n * n];
        Parallel.For(0, n, j =>
        {
            for (int i = 0; i < n; i++)
            {
                int id = j * n + i, ia = Mathf.Max(0, i - 1), ib = Mathf.Min(n - 1, i + 1), ja = Mathf.Max(0, j - 1), jb = Mathf.Min(n - 1, j + 1);
                float gx = (height[j * n + ib] - height[j * n + ia]) / ((ib - ia) * sx), gz = (height[jb * n + i] - height[ja * n + i]) / ((jb - ja) * sz);
                // hollows at about 3 m: bank toes, gullies, the foot of rock steps
                const int r = 6;
                float around = (height[j * n + Mathf.Max(0, i - r)] + height[j * n + Mathf.Min(n - 1, i + r)] + height[Mathf.Max(0, j - r) * n + i] + height[Mathf.Min(n - 1, j + r) * n + i]) * .25f;
                float ao = 1f - Mathf.Clamp01((around - height[id]) * .42f) * .5f;
                CedarModel.Cover c = cover[id];
                float dither = CedarNoise.Rand(i, j, 641) - .5f, dither2 = CedarNoise.Rand(i, j, 642) - .5f;
                masks[id] = new Color32(Byte(trail[id] / TrailRange), Byte(c.Rock, dither), Byte(c.Thin, dither), Byte(c.Edge / EdgeRange * .5f + .5f));
                slope[id] = new Color32(Byte(Encode(gx), dither), Byte(Encode(gz), dither2), Byte(c.Scour, dither), Byte(ao, dither2));
            }
        });
        Save(MasksPath(practice), masks);
        Save(SlopePath(practice), slope);
    }

    // Small forms that only the light needs to see (at most a few decimetres): the trodden bed with
    // its low snow banks, wind drifts on open ground and the broken faces of exposed rock.
    private static float Relief(float x, float z, float h, float trail, CedarModel.Cover c, float shade)
    {
        float S(float t) { t = Mathf.Clamp01(t); return t * t * (3f - 2f * t); }
        float bank = .085f * CedarNoise.Gauss((trail - 2.05f) / .5f) * Mathf.Lerp(.35f, 1.35f, CedarNoise.Fbm(x / 3.1f, z / 3.1f, 651, 2));
        float bed = -.05f * (1f - S((trail - 1f) / .7f));
        float open = (1f - c.Rock) * S((trail - 2.6f) / 2f) * (1f - .55f * shade) * S((c.Edge - 1.5f) / 4f) * (1f - .7f * c.Packed);
        // u runs with the wind, v across it
        float u = x * .83f + z * .55f, v = z * .83f - x * .55f;
        float bend = 3f * (CedarNoise.Fbm(x / 31f, z / 31f, 652, 2) - .5f);
        float drift = .34f * (CedarNoise.Fbm(u / 19f, v / 8f + bend, 653, 3) - .5f);
        float ripple = .075f * (CedarNoise.Fbm(u / 7.5f, v / 2.1f + bend * 2f, 654, 2) - .5f) * Mathf.Lerp(.5f, 2.1f, c.Scour);
        // crags: buttresses with narrower ribs across them; the shader keeps snow on whatever comes out level
        float wx = x + 5f * CedarNoise.Fbm(x / 17f, z / 17f, 656, 2), wz = z + 5f * CedarNoise.Fbm(x / 17f + 9f, z / 17f, 657, 2);
        float crag = 2.1f * CedarNoise.Ridged(wx / 12f, wz / 12f, 655) + 1.25f * CedarNoise.Ridged(wx / 5.2f, wz / 5.2f, 658) + .5f * CedarNoise.Fbm(wx / 1.9f, wz / 1.9f, 659, 2);
        float step = S(c.Rock * 1.6f) * (crag - 1.5f);
        return bank + bed + open * (drift + ripple) + step;
    }

    private static float Encode(float slope)
    {
        float t = Mathf.Clamp(slope / SlopeRange, -1f, 1f);
        return Mathf.Sign(t) * Mathf.Sqrt(Mathf.Abs(t)) * .5f + .5f;
    }

    private static byte Byte(float v, float dither = 0f) => (byte)Mathf.Clamp(Mathf.RoundToInt(v * 255f + dither * .9f), 0, 255);

    private static void Save(string path, Color32[] px)
    {
        var tex = new Texture2D(Size, Size, TextureFormat.RGBA32, false, true);
        tex.SetPixels32(px);
        tex.Apply();
        Directory.CreateDirectory(CedarTextures.Folder);
        File.WriteAllBytes(path, tex.EncodeToPNG());
        Object.DestroyImmediate(tex);
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
        var imp = (TextureImporter)AssetImporter.GetAtPath(path);
        imp.textureType = TextureImporterType.Default;
        imp.sRGBTexture = false;
        imp.alphaSource = TextureImporterAlphaSource.FromInput;
        imp.alphaIsTransparency = false;
        imp.mipmapEnabled = true;
        imp.wrapMode = TextureWrapMode.Clamp;
        imp.filterMode = FilterMode.Trilinear;
        imp.anisoLevel = 4;
        imp.maxTextureSize = Size;
        imp.textureCompression = TextureImporterCompression.Uncompressed;
        imp.SaveAndReimport();
    }
}
