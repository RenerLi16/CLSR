using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// The training map in the Cedar Valley landscape style. The A-G graph keeps its layout, identities
// and parent links; positions are scaled uniformly from board units to metres so it can stand in
// the same terrain, forest, camp, light and camera as the scored map. The old prototype ground and
// props stay in the scene, inactive. The training scenario asset is not read or changed.
internal static partial class CedarValleyBuilder
{
    private const string PracticeScene = "Assets/Scenes/PrototypeMap.unity";
    private const float PracticeMetres = 11f;          // metres per board unit
    private const float PracticeDetailRadius = 40f;    // near detail this far beyond the graph
    private static bool practiceBuild;

    private static readonly (string from, string to, string name)[] PracticeLinks =
    {
        ("Camp", "A", "T_Camp_A"), ("Camp", "B", "T_Camp_B"), ("A", "C", "T_A_C"), ("A", "D", "T_A_D"),
        ("B", "E", "T_B_E"), ("B", "F", "T_B_F"), ("E", "G", "T_E_G"),
    };

    private static float PracticeDistance(float x0, float x1, float z0, float z1)
    {
        // gap between a forest chunk and the box that holds the training graph
        float dx = Mathf.Max(0f, Mathf.Max(x0 - 66f, -66f - x1)), dz = Mathf.Max(0f, Mathf.Max(z0 - 60f, -55f - z1));
        return Mathf.Sqrt(dx * dx + dz * dz);
    }

    [MenuItem("Tools/Cedar Valley/Practice/Build Practice Valley", false, 70)]
    private static void PracticeMenu() => Run("practicebuild.txt", () =>
    {
        practiceBuild = true;
        try { BuildPracticeValley(); }
        finally { practiceBuild = false; meshAssets.Clear(); }
    });

    private static void BuildPracticeValley()
    {
        var scene = EditorSceneManager.GetActiveScene();
        if (scene.path != PracticeScene)
        {
            if (scene.isDirty) throw new InvalidOperationException("Save the open scene first.");
            scene = EditorSceneManager.OpenScene(PracticeScene);
        }
        meshAssets.Clear();
        GameObject world = GameObject.Find("World"), graph = GameObject.Find("Graph");
        foreach (string group in new[] { "Ground", "Decorations" }) world.transform.Find(group)?.gameObject.SetActive(false);
        Transform previous = world.transform.Find("Landscape");
        if (previous != null) UnityEngine.Object.DestroyImmediate(previous.gameObject);
        SetupWinterLighting();

        // ---- graph: one uniform scale from board units to metres, applied once
        Transform camp = graph.transform.Find("Nodes/N00_Camp");
        bool scaled = Mathf.Abs(camp.position.z) > 20f;
        float k = scaled ? 1f : PracticeMetres;
        var nodes = new Dictionary<string, Vector2> { { "Camp", new Vector2(camp.position.x, camp.position.z) * k } };
        var objects = new Dictionary<string, Transform> { { "Camp", camp } };
        // this assembly cannot reference the game scripts, so sites are found by component name
        foreach (MonoBehaviour n in UnityEngine.Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Exclude))
        {
            if (n == null || n.GetType().Name != "RescueNode") continue;
            string id = new SerializedObject(n).FindProperty("nodeId").stringValue;
            nodes.Add(id, new Vector2(n.transform.position.x, n.transform.position.z) * k);
            objects.Add(id, n.transform);
        }
        if (nodes.Count != 8) throw new InvalidOperationException("Expected Camp and seven training sites, found " + nodes.Count);

        model = CedarModel.Practice(nodes, new List<(string, string, string)>(PracticeLinks));
        CedarTextures.LoadAll();
        Materials();
        PrepareForestLod();
        landscape = new GameObject("Landscape").transform;
        landscape.SetParent(world.transform, false);
        landscape.SetSiblingIndex(0);
        propShadows = new MeshBuilder();
        kitPlaced.Clear();
        BuildTerrain();
        BuildRiver();
        BuildTrailbeds();
        BuildCamp();
        BuildForest();
        BuildRocks();
        BuildShadows();

        foreach (var kv in objects)
        {
            Vector2 p = nodes[kv.Key];
            float g = kv.Key == "Camp" ? model.CampY : model.NodeGround[kv.Key];
            Transform t = kv.Value;
            t.localScale = kv.Key == "Camp" ? new Vector3(4.6f, .62f, 4.6f) : new Vector3(4.06f, .62f, 4.06f);
            t.position = new Vector3(p.x, g + .6f, p.y);
            Info($"{kv.Key}: {t.position}");
        }
        UpdateTrails(graph.transform);
        SoftenTrailMarkings();
        RemapKitMaterials();
        StripColliders(landscape);
        MarkStatic(landscape);
        SetupMapOverlays();
        SetupAtmosphere();

        Camera cam = Camera.main;
        Type framingType = Type.GetType("GraphCameraFraming, Assembly-CSharp", true);
        Component framing = cam.GetComponent(framingType);
        if (framing == null) framing = cam.gameObject.AddComponent(framingType);
        var so = new SerializedObject(framing);
        so.FindProperty("worldLabelScale").floatValue = 3.2f;
        so.FindProperty("extraZoomSteps").intValue = 3;
        so.FindProperty("groundLevel").floatValue = Mathf.Round(model.CampY);
        so.FindProperty("minFocusDistance").floatValue = 28f;
        so.ApplyModifiedPropertiesWithoutUndo();
        cam.transform.position = new Vector3(-22f, model.CampY + 118f, -168f); // refitted at run time

        EditorSceneManager.MarkSceneDirty(scene);
        if (!EditorSceneManager.SaveScene(scene)) throw new IOException("Could not save " + scene.path);
        // the lookout, site dressing and figures come from the same builder as the scored map
        Type telescope = Type.GetType("CedarTelescopeBuilder, Assembly-CSharp-Editor", true);
        const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
        telescope.GetMethod("BuildPractice", any).Invoke(null, null);
        Info((string)telescope.GetMethod("TakeLog", any).Invoke(null, null));
        BakeStructureShadows();
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        AssetDatabase.SaveAssets();
        Info("saved " + scene.path);
    }
}
