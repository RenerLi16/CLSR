using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Renders the start screen's background from the Cedar Valley scene: a low oblique camera among
// the pines, looking up the frozen river toward the ridge. Gameplay objects, the lookout, site
// dressing and figures are hidden for the shot and the scene is never saved. Re-run after any
// landscape or lighting change. The menu loads only the resulting image.
internal static class CedarMenuStill
{
    internal const string AssetPath = "Assets/Resources/CLSRMenu/CedarValleyTitle.jpg";
    private const int Width = 2560, Height = 1440;
    // Camera and lens of the published still (metres and degrees in Cedar Valley space).
    private static readonly Vector3 Eye = new Vector3(42f, 14f, 66f);
    private static readonly Vector3 Angles = new Vector3(-4f, -25f, 0f);
    private const float FieldOfView = 48f;

    [MenuItem("Tools/Cedar Valley/Refinement/Render Start Screen Still", false, 86)]
    private static void Menu() => CedarValleyBuilder.Run("menustill.txt", () =>
    {
        var hidden = Prepare();
        try
        {
            Texture2D tex = Shot(Eye, Angles, FieldOfView, Width, Height);
            Directory.CreateDirectory(Path.GetDirectoryName(AssetPath));
            File.WriteAllBytes(AssetPath, tex.EncodeToJPG(88));
            UnityEngine.Object.DestroyImmediate(tex);
        }
        finally { Restore(hidden); }
        AssetDatabase.ImportAsset(AssetPath);
        var ti = (TextureImporter)AssetImporter.GetAtPath(AssetPath);
        ti.textureType = TextureImporterType.Default;
        ti.npotScale = TextureImporterNPOTScale.None;
        ti.mipmapEnabled = false;
        ti.wrapMode = TextureWrapMode.Clamp;
        ti.filterMode = FilterMode.Bilinear;
        ti.maxTextureSize = 4096;
        ti.textureCompression = TextureImporterCompression.CompressedHQ;
        ti.SaveAndReimport();
        CedarValleyBuilder.Info($"start screen still {Width}x{Height}, eye {Eye}, angles {Angles}, fov {FieldOfView} -> {AssetPath}");
    });

    [MenuItem("Tools/Cedar Valley/Refinement/Scout Start Screen Cameras", false, 87)]
    private static void Scout() => CedarValleyBuilder.Run("menuscout.txt", () =>
    {
        // one line per candidate in Temp/CedarValleyBuild/menuscout-in.txt: x y z pitch yaw fov
        string list = Path.Combine(CedarValleyBuilder.OutDir, "menuscout-in.txt");
        var hidden = Prepare();
        try
        {
            int i = 0;
            foreach (string line in File.ReadAllLines(list))
            {
                float[] v = Array.ConvertAll(line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries), s => float.Parse(s, System.Globalization.CultureInfo.InvariantCulture));
                Texture2D tex = Shot(new Vector3(v[0], v[1], v[2]), new Vector3(v[3], v[4], 0f), v[5], 960, 540);
                File.WriteAllBytes(Path.Combine(CedarValleyBuilder.OutDir, "menuscout_" + i++ + ".png"), tex.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(tex);
            }
        }
        finally { Restore(hidden); }
    });

    private static List<GameObject> Prepare()
    {
        var scene = EditorSceneManager.GetActiveScene();
        if (scene.path != CedarValleyBuilder.ScenePath)
        {
            if (scene.isDirty) throw new InvalidOperationException("Save the open scene first.");
            EditorSceneManager.OpenScene(CedarValleyBuilder.ScenePath);
        }
        var hidden = new List<GameObject>();
        foreach (string path in new[] { "Graph", "World/Telescope", "World/Landscape/Structure cast shadows", "World/Landscape/Camp" })
        {
            GameObject g = GameObject.Find(path);
            if (g == null || !g.activeSelf) continue;
            g.SetActive(false);
            hidden.Add(g);
        }
        CedarStageShots.Tier(2);
        return hidden;
    }

    private static void Restore(List<GameObject> hidden)
    {
        foreach (GameObject g in hidden) if (g != null) g.SetActive(true);
        CedarStageShots.Tier(0);
    }

    private static Texture2D Shot(Vector3 eye, Vector3 angles, float fov, int w, int h)
    {
        Quaternion rot = Quaternion.Euler(angles);
        GameObject sky = Sky(eye), pines = ForegroundPines(eye, angles.y);
        try { return CedarStageShots.Render(Camera.main, eye, rot, fov, w, h, 8); }
        finally { UnityEngine.Object.DestroyImmediate(sky); UnityEngine.Object.DestroyImmediate(pines); }
    }

    // Pines framing the corners of the still: the valley's own conifers, placed relative to the
    // camera (metres right, metres ahead, form, scale, yaw) and removed after the shot.
    private static readonly float[][] Pines =
    {
        new[] { -14.5f, 21f, 0f, 1.3f, 20f }, new[] { -19f, 28f, 3f, 1.35f, 80f }, new[] { -17.2f, 34f, 5f, 1.2f, 140f },
        new[] { 16.6f, 24f, 0f, 1.22f, 200f }, new[] { 22f, 31f, 5f, 1.55f, 60f }, new[] { 20.4f, 26f, 3f, 1.05f, 300f },
    };
    private static CedarModel ground;

    private static GameObject ForegroundPines(Vector3 eye, float yaw)
    {
        if (ground == null)
        {
            var nodes = new Dictionary<string, Vector2>();
            foreach (GameObject root in EditorSceneManager.GetActiveScene().GetRootGameObjects())
                if (root.name == "Graph")
                    foreach (Transform t in root.transform.Find("Nodes"))
                        nodes.Add(t.name == "N00_Camp" ? "Camp" : t.name.Replace("Node_", ""), new Vector2(t.position.x, t.position.z));
            ground = new CedarModel();
            ground.Build(nodes);
        }
        var parent = new GameObject("__Pines") { hideFlags = HideFlags.HideAndDontSave };
        const string mats = "Assets/Art/CedarValley/Generated/Materials/CVW_";
        var needles = AssetDatabase.LoadAssetAtPath<Material>(mats + "ConiferAtlas.mat");
        var cards = AssetDatabase.LoadAssetAtPath<Material>(mats + "FrostedTwigs.mat");
        Quaternion facing = Quaternion.Euler(0f, yaw, 0f);
        foreach (float[] p in Pines)
        {
            Vector3 at = eye + facing * new Vector3(p[0], 0f, p[1]);
            at.y = ground.Surface(at.x, at.z) - .1f;
            foreach (var (mesh, mat) in new[] { (CedarConifers.Build((int)p[2], 1).ToMesh("pine"), needles), (CedarConifers.Build((int)p[2], 2).ToMesh("pine detail"), needles),
                                                (CedarConifers.BuildSprays((int)p[2]).ToMesh("pine sprays"), cards) })
            {
                var g = new GameObject("pine") { hideFlags = HideFlags.HideAndDontSave };
                g.transform.SetParent(parent.transform, false);
                g.transform.SetPositionAndRotation(at, Quaternion.Euler(0f, p[4], 0f));
                g.transform.localScale = Vector3.one * p[3];
                g.AddComponent<MeshFilter>().sharedMesh = mesh;
                g.AddComponent<MeshRenderer>().sharedMaterial = mat;
            }
        }
        return parent;
    }

    // A quiet winter sky for this still only: pale at the horizon, cooler overhead.
    private static GameObject Sky(Vector3 eye)
    {
        var go = new GameObject("__Sky") { hideFlags = HideFlags.HideAndDontSave };
        var mesh = new Mesh { hideFlags = HideFlags.HideAndDontSave };
        const int seg = 48, rows = 12;
        var v = new List<Vector3>(); var c = new List<Color>(); var t = new List<int>();
        for (int j = 0; j <= rows; j++)
        for (int i = 0; i <= seg; i++)
        {
            float elevation = Mathf.Lerp(-6f, 80f, j / (float)rows) * Mathf.Deg2Rad, a = i / (float)seg * Mathf.PI * 2f;
            v.Add(new Vector3(Mathf.Cos(elevation) * Mathf.Sin(a), Mathf.Sin(elevation), Mathf.Cos(elevation) * Mathf.Cos(a)) * 2800f);
            float k = Mathf.Clamp01(elevation * Mathf.Rad2Deg / 34f);
            Color low = new Color(.93f, .885f, .84f), high = new Color(.52f, .62f, .73f);
            c.Add(Color.Lerp(low, high, Mathf.Pow(k, .75f)));
        }
        for (int j = 0; j < rows; j++)
        for (int i = 0; i < seg; i++)
        {
            int a = j * (seg + 1) + i, b = a + 1, d = a + seg + 1, e = d + 1;
            t.AddRange(new[] { a, b, e, a, e, d, a, e, b, a, d, e });
        }
        mesh.SetVertices(v); mesh.SetColors(c); mesh.SetTriangles(t, 0);
        mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 6000f);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = new Material(Shader.Find("Sprites/Default")) { hideFlags = HideFlags.HideAndDontSave, renderQueue = 2001 };
        go.transform.position = eye;
        return go;
    }
}
