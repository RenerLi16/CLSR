using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Ground, river, trails and their materials of a finished valley, refreshed in place: the same mesh
// assets, objects and scene, new contents. Sites, trails' centre lines, crossings, camp, props,
// overlays, camera and light are never touched. Run Trees > Refresh Trees In Open Valley afterwards,
// so that trees, their shadows and the ground detail stand on the refreshed ground.
internal static partial class CedarValleyBuilder
{
    // one ivory for every snow surface: ground, shelf ice, boulders, roofs and branches
    internal static readonly Color SnowTint = new Color(.985f, .97f, .945f);

    private static void LandscapeMaterials()
    {
        matGround = WMat(practiceBuild ? "GroundTutorial" : "Ground", "CLSR/Winter Ground");
        matGround.SetTexture("_LandMasks", AssetDatabase.LoadAssetAtPath<Texture2D>(CedarLandMaps.MasksPath(practiceBuild)));
        matGround.SetTexture("_LandSlope", AssetDatabase.LoadAssetAtPath<Texture2D>(CedarLandMaps.SlopePath(practiceBuild)));
        matGround.SetVector("_LandRect", CedarLandMaps.Rect);
        matGround.SetTexture("_SnowTex", CedarTextures.FreshSnow); matGround.SetFloat("_SnowTile", 8f);
        matGround.SetTexture("_SnowNrm", CedarWinterTextures.SnowNrm);
        matGround.SetTexture("_PackedTex", CedarTextures.PackedSnow); matGround.SetFloat("_PackedTile", 4f);
        matGround.SetTexture("_SoilTex", CedarWinterTextures.Soil); matGround.SetFloat("_SoilTile", 5f);
        matGround.SetTexture("_RockTex", CedarWinterTextures.Rock); matGround.SetFloat("_RockTile", 7f);
        matGround.SetTexture("_RockNrm", CedarWinterTextures.RockNrm);
        matGround.SetTexture("_MacroTex", CedarTextures.Macro); matGround.SetFloat("_MacroTile", 180f); matGround.SetFloat("_MacroStrength", .1f);
        matGround.SetColor("_SnowColor", SnowTint);
        matGround.SetColor("_ShadeSnow", new Color(.86f, .885f, .92f));
        matGround.SetColor("_ScourColor", new Color(.93f, .935f, .94f));
        matGround.SetColor("_PathColor", new Color(.86f, .835f, .795f)); matGround.SetFloat("_PathHalfWidth", 1.4f);
        matGround.SetColor("_RockTint", new Color(.90f, .895f, .89f));
        matGround.SetFloat("_NormalStrength", .4f);

        matIce = WMat(practiceBuild ? "RiverIceTutorial" : "RiverIce", "CLSR/Winter River Ice");
        matIce.SetTexture("_LandSlope", AssetDatabase.LoadAssetAtPath<Texture2D>(CedarLandMaps.SlopePath(practiceBuild)));
        matIce.SetVector("_LandRect", CedarLandMaps.Rect);
        matIce.SetColor("_ShadeSnow", new Color(.86f, .885f, .92f)); matIce.SetColor("_ScourColor", new Color(.93f, .935f, .94f));
        matIce.SetFloat("_NormalStrength", .4f); matIce.SetFloat("_AOStrength", .55f);
        matIce.SetTexture("_MainTex", CedarWinterTextures.IceStructure);
        matIce.SetTexture("_MacroTex", CedarTextures.Macro); matIce.SetFloat("_MacroTile", 180f); matIce.SetFloat("_MacroStrength", .1f);
        matIce.SetTexture("_SnowTex", CedarTextures.FreshSnow); matIce.SetFloat("_SnowTile", 8f);
        matIce.SetTexture("_SnowNrm", CedarWinterTextures.SnowNrm);
        matIce.SetColor("_SnowColor", SnowTint);
        matIce.SetColor("_IceDeep", new Color(.39f, .465f, .495f));
        matIce.SetColor("_IcePale", new Color(.71f, .755f, .775f));

        matTrailbed = WMat("Trailbed", "CLSR/Winter Decal");
        matTrailbed.SetTexture("_MainTex", CedarWinterTextures.TrailEarth); matTrailbed.SetFloat("_MainWorld", 0f);
        matTrailbed.SetTexture("_NoiseTex", CedarTextures.Macro); matTrailbed.SetFloat("_NoiseTile", 7f);
        matTrailbed.SetFloat("_Wear", 1f);
        matTrailbed.SetColor("_Color", Color.white);
    }

    [MenuItem("Tools/Cedar Valley/Landscape/Refresh Landscape Textures", false, 121)]
    private static void LandscapeTexturesMenu() => Run("landtextures.txt", LandscapeTextures);

    private static void LandscapeTextures()
    {
        CedarTextures.LoadAll();
        CedarTextures.RefreshSnow();
        CedarWinterTextures.Landscape(true);
        int n = 0;
        foreach (string guid in AssetDatabase.FindAssets("CVW_ t:Material", new[] { MatDir }))
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(guid));
            if (m.shader.name != "CLSR/Winter Lit") continue;
            m.SetColor("_SnowColor", SnowTint);
            n++;
        }
        WMat("TrampledSnow", "CLSR/Winter Decal").SetColor("_Color", new Color(.9f, .875f, .84f, .8f));
        AssetDatabase.SaveAssets();
        WMat("CastShadow", "CLSR/Winter Cast Shadow").SetFloat("_Strength", 1.25f);
        AssetDatabase.SaveAssets();
        Info("snow, relief, rock, trail wear and ice textures rewritten; snow tint set on " + n + " materials");
    }

    [MenuItem("Tools/Cedar Valley/Landscape/Refresh Landscape In Open Valley", false, 122)]
    private static void RefreshLandscapeMenu() => Run("landrefresh.txt", () => { RefreshLandscape(); ReloadOpenScene(); });

    /// <summary>The editor keeps drawing the old vertex buffers of meshes replaced in place, so load them again.</summary>
    private static void ReloadOpenScene()
    {
        string path = EditorSceneManager.GetActiveScene().path;
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        EditorUtility.UnloadUnusedAssetsImmediate();
        EditorSceneManager.OpenScene(path);
    }

    private static void RefreshLandscape()
    {
        var scene = EditorSceneManager.GetActiveScene();
        bool practice = scene.path == PracticeScene;
        if (!practice && scene.path != ScenePath) throw new InvalidOperationException("Open Cedar Valley or the tutorial map first.");
        if (scene.isDirty) throw new InvalidOperationException("Save the open scene first.");
        Transform land = GameObject.Find("World/Landscape")?.transform, graph = GameObject.Find("Graph")?.transform;
        if (land == null || graph == null) throw new InvalidOperationException("The finished landscape and graph must already exist.");
        practiceBuild = practice;
        var fresh = new List<(string pack, Mesh mesh)>();
        try
        {
            model = OpenModel(graph, practice);
            HeightReport();
            Light sun = RenderSettings.sun != null ? RenderSettings.sun : UnityEngine.Object.FindAnyObjectByType<Light>();
            Vector3 f = sun.transform.forward;
            shadowDir = new Vector2(f.x, f.z).normalized;
            CedarTextures.LoadAll();
            CedarWinterTextures.EnsureAll();
            CedarLandMaps.Bake(model, practice);
            LandscapeMaterials();

            foreach (Mesh m in CedarMeshes.TerrainChunks(model)) fresh.Add(("Terrain", m));
            fresh.Add(("Terrain", CedarMeshes.Apron(model)));
            foreach (Mesh m in CedarMeshes.TerrainChunks(model, coarse: true)) fresh.Add(("OverviewTerrain", m));
            fresh.Add(("River", CedarMeshes.RiverIce(model)));
            fresh.Add(("Trailbeds", Trailbeds()));
            // boulders keep their seeded places and settle on the refreshed ground
            propShadows = new MeshBuilder();
            freshMeshes = new Dictionary<string, Mesh>();
            BuildRocks();
            foreach (var kv in freshMeshes) fresh.Add((kv.Key.Substring(0, kv.Key.IndexOf('/')), kv.Value));
            freshMeshes = null;

            var packs = new HashSet<string>();
            var replaced = new HashSet<Mesh>();
            long before = 0, after = 0;
            foreach (var (pack, mesh) in fresh)
            {
                string path = MeshDir + "/CV_" + pack + ".asset";
                Mesh old = SavedMesh(path, mesh.name);
                before += Triangles(old); after += Triangles(mesh);
                if (pack == "Rocks" && old.vertexCount != mesh.vertexCount) throw new InvalidOperationException("Boulder placements changed. Nothing more was written.");
                if (!replaced.Add(old)) throw new InvalidOperationException("Two new meshes for " + old.name + " in " + path);
                string kept = old.name;
                EditorUtility.CopySerialized(mesh, old);
                old.name = kept;
                EditorUtility.SetDirty(old);
                packs.Add(path);
            }
            // draped shadows: every vertex lies a fixed height above the ground under it
            Redrape(MeshDir + "/CV_Shadows.asset", .03f, packs);
            Redrape(MeshDir + "/CV_StructureShadows.asset", .04f, packs);
            foreach (string path in packs) AssetDatabase.SaveAssetIfDirty(AssetDatabase.GUIDFromAssetPath(path));
            AssetDatabase.SaveAssets();
            Info($"landscape meshes: {fresh.Count} replaced in place, triangles {before:N0} -> {after:N0}");

            // the tutorial's ground needs its own land maps, hence its own material
            int moved = 0;
            foreach (MeshRenderer r in land.Find("Terrain").GetComponentsInChildren<MeshRenderer>(true))
                if (r.sharedMaterial != matGround) { r.sharedMaterial = matGround; moved++; }
            MeshRenderer river = land.Find("Frozen Cedar River").GetComponent<MeshRenderer>();
            if (river.sharedMaterial != matIce) { river.sharedMaterial = matIce; moved++; }
            if (moved > 0)
            {
                EditorSceneManager.MarkSceneDirty(scene);
                if (!EditorSceneManager.SaveScene(scene)) throw new IOException("Could not save " + scene.path);
                Info(moved + " ground and river renderers moved to " + matGround.name + " and " + matIce.name + "; nothing else in the scene changed");
            }
        }
        finally
        {
            foreach (var (_, mesh) in fresh) if (mesh != null) UnityEngine.Object.DestroyImmediate(mesh);
            freshMeshes = null;
            practiceBuild = false;
        }
    }

    private static Mesh SavedMesh(string path, string name)
    {
        foreach (UnityEngine.Object o in AssetDatabase.LoadAllAssetsAtPath(path)) if (o is Mesh m && m.name == name) return m;
        // the first mesh of a pack is its main asset and carries the file's name
        if (AssetDatabase.LoadMainAssetAtPath(path) is Mesh main) return main;
        throw new InvalidOperationException("No saved mesh " + name + " in " + path);
    }

    private static void Redrape(string path, float above, HashSet<string> packs)
    {
        foreach (UnityEngine.Object o in AssetDatabase.LoadAllAssetsAtPath(path))
        {
            if (!(o is Mesh m)) continue;
            Vector3[] v = m.vertices;
            float most = 0f;
            for (int i = 0; i < v.Length; i++)
            {
                float y = model.TopSurface(v[i].x, v[i].z) + above;
                most = Mathf.Max(most, Mathf.Abs(y - v[i].y));
                v[i].y = y;
            }
            m.vertices = v;
            m.RecalculateBounds();
            EditorUtility.SetDirty(m);
            packs.Add(path);
            Info($"{m.name}: draped again, largest move {most:0.00} m");
        }
    }

    /// <summary>How far the refined ground is from the original one, and proof that it is identical wherever play stands on it.</summary>
    private static void HeightReport()
    {
        float most = 0f, trail = 0f, site = 0f, camp = 0f; double sum = 0; int over = 0, n = 0; Vector2 at = default;
        for (float z = CedarModel.Z0; z <= CedarModel.Z1; z += 1.5f)
        for (float x = CedarModel.X0; x <= CedarModel.X1; x += 1.5f)
        {
            float d = Mathf.Abs(model.Surface(x, z) - model.PlacementSurface(x, z));
            var p = new Vector2(x, z);
            n++; sum += d;
            if (d > .5f) over++;
            if (d > most) { most = d; at = p; }
            if (model.Sample(model.TrailFar, x, z) < 4.5f) trail = Mathf.Max(trail, d);
            foreach (var kv in model.Nodes)
            {
                float r = Vector2.Distance(p, kv.Value);
                if (kv.Key == "Camp") { if (r < 31f) camp = Mathf.Max(camp, d); }
                else if (r < 8f) site = Mathf.Max(site, d);
            }
        }
        Info($"ground change: mean {sum / n:0.000} m, largest {most:0.00} m at {at}, over 0.5 m on {100f * over / n:0.0}% of the board; within 4.5 m of a trail {trail:0.0000}, on site pads {site:0.0000}, in camp {camp:0.0000}");
    }
}
