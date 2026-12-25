using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Repeatable before/after captures for the winter light: the same camera every time, at the
// supported window sizes plus a wide one. Camera renders only (no HUD, no survivor figures).
// Output: Logs/CedarRefinement/02/<tag>/. Each scene is opened, rendered and left unsaved.
internal static class CedarStageShots
{
    private const string Practice = "Assets/Scenes/PrototypeMap.unity";
    private static readonly Vector2Int[] Sizes = { new(960, 600), new(1280, 720), new(1920, 1080), new(2560, 1080) };
    private static string tag;

    [MenuItem("Tools/Cedar Valley/Refinement/Capture Views (before)", false, 80)]
    private static void Before() => CedarValleyBuilder.Run("stageshots.txt", () => Capture("before"));
    [MenuItem("Tools/Cedar Valley/Refinement/Capture Views (after)", false, 81)]
    private static void After() => CedarValleyBuilder.Run("stageshots.txt", () => Capture("after"));
    [MenuItem("Tools/Cedar Valley/Refinement/Capture Views (trial)", false, 82)]
    private static void Trial() => CedarValleyBuilder.Run("stageshots.txt", () => { tag = "trial"; Cedar(false); });

    private static void Capture(string name)
    {
        tag = name;
        if (EditorSceneManager.GetActiveScene().isDirty) throw new InvalidOperationException("Save the open scene first.");
        EditorSceneManager.OpenScene(CedarValleyBuilder.ScenePath);
        Cedar(true);
        EditorSceneManager.OpenScene(Practice);
        Tier(1);
        Shot("practice_overview", Camera.main.transform.position, Camera.main.transform.rotation, Sizes);
        EditorSceneManager.OpenScene(CedarValleyBuilder.ScenePath);
    }

    private static void Cedar(bool all)
    {
        Vector2Int[] sizes = all ? Sizes : new[] { new Vector2Int(1920, 1080) };
        Transform eye = Camera.main.transform;
        Tier(1);
        Shot("cedar_overview", eye.position, eye.rotation, sizes);
        Vector3 camp = GameObject.Find("N00_Camp").transform.position;
        Vector3 woods = new Vector3(-68f, 12f, 138f);
        Quaternion map = eye.rotation;
        Tier(2);
        Shot("camp_close", camp + new Vector3(4f, 0f, 4f) - map * Vector3.forward * 62f, map, sizes);
        Shot("forest_close", woods - map * Vector3.forward * 70f, map, sizes);
        Shot("ridge_mid", new Vector3(-100f, 18f, 120f) - map * Vector3.forward * 170f, map, sizes);
        Tier(0);
    }

    [MenuItem("Tools/Cedar Valley/Refinement/Measure Render Cost", false, 84)]
    private static void CostMenu() => CedarValleyBuilder.Run("rendercost.txt", RenderCost);

    // Camera render plus a one-pixel readback (so the GPU has finished), 1920x1080, 4x MSAA.
    // Independent of the Editor's background frame throttle; comparable between runs on one machine.
    private static void RenderCost()
    {
        CedarValleyBuilder.Info(SystemInfo.graphicsDeviceName + ", " + SystemInfo.operatingSystem + ", Unity " + Application.unityVersion +
            ", quality " + QualitySettings.names[QualitySettings.GetQualityLevel()] + ", scene " + EditorSceneManager.GetActiveScene().path);
        Transform eye = Camera.main.transform;
        Vector3 woods = new Vector3(-68f, 12f, 138f);
        bool cedar = EditorSceneManager.GetActiveScene().path == CedarValleyBuilder.ScenePath;
        foreach (var (name, tier, at) in cedar
            ? new[] { ("overview", 1, eye.position), ("mid", 1, woods - eye.forward * 170f), ("close", 2, woods - eye.forward * 70f) }
            : new[] { ("overview", 1, eye.position) })
        {
            Tier(tier);
            var go = new GameObject("__Cost") { hideFlags = HideFlags.HideAndDontSave };
            var cam = go.AddComponent<Camera>();
            cam.CopyFrom(Camera.main);
            cam.transform.SetPositionAndRotation(at, eye.rotation);
            var rt = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            var px = new Texture2D(1, 1, TextureFormat.RGB24, false);
            cam.targetTexture = rt;
            cam.aspect = 16f / 9f;
            Atmosphere(cam);
            var ms = new System.Collections.Generic.List<double>();
            for (int i = 0; i < 90; i++)
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                cam.Render();
                RenderTexture.active = rt;
                px.ReadPixels(new Rect(0, 0, 1, 1), 0, 0);
                RenderTexture.active = null;
                if (i >= 15) ms.Add(sw.Elapsed.TotalMilliseconds);
            }
            ms.Sort();
            CedarValleyBuilder.Info($"{name}: median {ms[ms.Count / 2]:0.00} ms, p95 {ms[(int)(ms.Count * .95)]:0.00} ms over {ms.Count} renders");
            cam.targetTexture = null;
            UnityEngine.Object.DestroyImmediate(px); UnityEngine.Object.DestroyImmediate(rt); UnityEngine.Object.DestroyImmediate(go);
        }
        Tier(0);
        Atmosphere(Camera.main);
    }

    private static Component Find(string path, string type)
    {
        GameObject g = GameObject.Find(path);
        return g != null ? g.GetComponent(type) : null;
    }

    internal static void Tier(int t)
    {
        Component c = Find("World/Landscape/Forest", "ForestDetailTiers");
        c?.GetType().GetMethod("Apply", BindingFlags.Public | BindingFlags.Instance)?.Invoke(c, new object[] { t });
    }

    internal static void Atmosphere(Camera cam)
    {
        Component c = Find("Winter atmosphere", "WinterAtmosphere");
        c?.GetType().GetMethod("Push", BindingFlags.Public | BindingFlags.Instance)?.Invoke(c, new object[] { cam });
    }

    private static void Shot(string name, Vector3 at, Quaternion rot, Vector2Int[] sizes)
    {
        string dir = Path.GetFullPath("Logs/CedarRefinement/02/" + tag);
        Directory.CreateDirectory(dir);
        foreach (Vector2Int size in sizes)
        {
            Texture2D tex = Render(Camera.main, at, rot, Camera.main.fieldOfView, size.x, size.y, 4);
            File.WriteAllBytes(Path.Combine(dir, name + "_" + size.x + "x" + size.y + ".png"), tex.EncodeToPNG());
            // how much of the frame is near-white, and its mean brightness
            Color32[] px = tex.GetPixels32();
            long sum = 0; int white = 0;
            foreach (Color32 p in px) { int l = (p.r * 54 + p.g * 183 + p.b * 19) >> 8; sum += l; if (l > 238) white++; }
            CedarValleyBuilder.Info($"{name} {size.x}x{size.y}: mean {sum / (float)px.Length:0}, above 238 {100f * white / px.Length:0.0}%");
            UnityEngine.Object.DestroyImmediate(tex);
        }
    }

    internal static Texture2D Render(Camera like, Vector3 at, Quaternion rot, float fov, int w, int h, int aa)
    {
        var go = new GameObject("__StageShot") { hideFlags = HideFlags.HideAndDontSave };
        var cam = go.AddComponent<Camera>();
        cam.CopyFrom(like);
        cam.fieldOfView = fov;
        cam.transform.SetPositionAndRotation(at, rot);
        var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { antiAliasing = aa };
        cam.targetTexture = rt;
        cam.aspect = w / (float)h;
        Atmosphere(cam);
        cam.Render();
        RenderTexture.active = rt;
        var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
        tex.Apply();
        RenderTexture.active = null;
        cam.targetTexture = null;
        UnityEngine.Object.DestroyImmediate(rt);
        UnityEngine.Object.DestroyImmediate(go);
        Atmosphere(like);
        return tex;
    }
}
