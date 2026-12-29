using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Trees and what lies under them. Rebuilds the forest meshes and tree texture cells of a finished
// valley without touching anything else: same placements, same mesh assets (identities kept, contents
// replaced), no terrain, materials, camera, overlays or atmosphere. Shadows, stones and fallen wood
// keep their places and settle on the current ground. The one possible scene change is a new mesh
// object where a chunk had no crown mesh before.
internal static partial class CedarValleyBuilder
{
    private static TreeTemplate[][] coniferTpl, broadleafTpl; // [form][level * sets + TreeSet]
    private static readonly int Sets = Enum.GetValues(typeof(TreeSet)).Length;
    private static Dictionary<string, Mesh> freshMeshes;      // set while refreshing: SaveForestMeshes collects here

    private static void PrepareTreeTemplates()
    {
        TreeTemplate[][] Make(int forms, Func<int, TreeSet, int, TreeTemplate> build, Func<int, string> name)
        {
            var all = new TreeTemplate[forms][];
            for (int v = 0; v < forms; v++)
            {
                all[v] = new TreeTemplate[Sets * TreeSnow.Levels];
                for (int level = 0; level < TreeSnow.Levels; level++)
                    for (int s = 0; s < Sets; s++) all[v][level * Sets + s] = build(v, (TreeSet)s, level);
                int T(TreeSet s) => all[v][(int)s].Triangles(false);
                int W(TreeSet s) => all[v][3 * Sets + (int)s].Triangles(true) - T(s);
                Info($"{name(v)}: far {T(TreeSet.Far)}, interior {T(TreeSet.Field)}, trailside {T(TreeSet.Mid)}, close +{T(TreeSet.CloseField)} / +{T(TreeSet.CloseDetail)} triangles; raised snow on a laden trailside tree +{W(TreeSet.Mid)}");
            }
            return all;
        }
        coniferTpl = Make(CedarConifers.Forms.Length, (v, s, level) => CedarConifers.Build(v, s, level), v => CedarConifers.Forms[v].Name);
        broadleafTpl = Make(CedarBroadleaf.Trees, (v, s, level) => CedarBroadleaf.Build(v, s, level), v => CedarDeciduous.Forms[v].Name);
        snowCount = new int[TreeSnow.Levels];
    }

    private static int[] snowCount;

    /// <summary>
    /// Snow level of a tree, from its place alone. Neighbours tend to match, with exceptions. Sheltered
    /// stands keep more; on exposed ground the wind strips some trees and leaves others loaded in the lee.
    /// </summary>
    private static int SnowLevel(Vector2 p, int kind, int variant, int ix, int iy)
    {
        float group = CedarNoise.Fbm(p.x / 30f + 7f, p.y / 30f, 1270, 2) - .5f;
        float own = CedarNoise.Rand(ix, iy, 1271) + CedarNoise.Rand(ix, iy, 1272) - 1f;
        float shelter = model.Sample(model.Forest, p.x, p.y) - .45f;
        float scour = model.Sample(model.Scour, p.x, p.y);
        float form = kind == 1 ? -.02f : variant is 3 or 6 ? .10f : variant is 1 or 4 ? -.07f : .04f;
        float cover = .53f + group * .95f + own * Mathf.Lerp(.34f, .52f, scour) + shelter * .14f - scour * .10f + form;
        int level = cover < .30f ? 0 : cover < .50f ? 1 : cover < .78f ? 2 : 3;
        if (snowCount != null) snowCount[level]++;
        return level;
    }

    /// <summary>Adds one part of one tree. Its foliage comes with the snow of its level; the wood carries snow in the same measure.</summary>
    private static void AppendTree(MeshBuilder wood, MeshBuilder crowns, TreeTemplate[] parts, TreeSet set, Matrix4x4 m, Color tint, int level)
    {
        TreeTemplate t = parts[level * Sets + (int)set];
        void Put(MeshBuilder dst, MeshBuilder src, Color c, float weight)
        {
            int b = dst.VertexCount;
            dst.Append(src, m);
            for (int i = b; i < dst.VertexCount; i++)
            {
                Color k = dst.C[i];
                dst.C[i] = new Color(Mathf.Min(1f, k.r * c.r), Mathf.Min(1f, k.g * c.g), Mathf.Min(1f, k.b * c.b), k.a * weight);
            }
        }
        Put(wood, t.Wood, tint, level == 0 ? .15f : level == 1 ? .6f : 1f);
        Put(crowns, t.Green, tint, 1f);
        Put(crowns, t.Snow, Color.white, 0f);
    }

    [MenuItem("Tools/Cedar Valley/Trees/Check Placements Against Saved Meshes", false, 100)]
    private static void CheckTreesMenu() => Run("treecheck.txt", () => RefreshTrees(false));

    [MenuItem("Tools/Cedar Valley/Trees/Refresh Trees In Open Valley", false, 101)]
    private static void RefreshTreesMenu() => Run("treerefresh.txt", () =>
    {
        RefreshTrees(true);
        ReloadOpenScene();
    });

    [MenuItem("Tools/Cedar Valley/Trees/Refresh Tree Texture Cells", false, 102)]
    private static void RefreshTreeTextureMenu() => Run("treetexture.txt", () => { CedarWinterTextures.RefreshTreeCells(); Info("tree cells rewritten; shrub and grass cells kept"); });

    private static readonly string[] TreeParts =
    {
        " far", " far broadleaf wood", " far broadleaf crowns", " mid", " mid broadleaf wood", " mid broadleaf crowns",
        " close", " close broadleaf wood", " close crown cards",
    };

    /// <summary>Shows the new trees in the open valley for <paramref name="look"/> only. Nothing is saved; the scene is reloaded.</summary>
    internal static void TryTrees(Texture2D atlas, Action look)
    {
        string path = EditorSceneManager.GetActiveScene().path;
        var crowns = AssetDatabase.LoadAssetAtPath<Material>(MatDir + "/CVW_FrostedTwigs.mat");
        Texture saved = crowns.GetTexture("_MainTex");
        try
        {
            if (atlas != null) crowns.SetTexture("_MainTex", atlas);
            RefreshTrees(false, look);
        }
        finally
        {
            crowns.SetTexture("_MainTex", saved);
            EditorUtility.ClearDirty(crowns);
            EditorSceneManager.OpenScene(path);
        }
    }

    /// <summary>The landscape model of the open scored map or tutorial, from the sites where they stand.</summary>
    private static CedarModel OpenModel(Transform graph, bool practice)
    {
        if (practice)
        {
            var nodes = new Dictionary<string, Vector2>();
            Transform camp = graph.Find("Nodes/N00_Camp");
            nodes.Add("Camp", new Vector2(camp.position.x, camp.position.z));
            foreach (MonoBehaviour n in UnityEngine.Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Exclude))
                if (n != null && n.GetType().Name == "RescueNode")
                    nodes.Add(new SerializedObject(n).FindProperty("nodeId").stringValue, new Vector2(n.transform.position.x, n.transform.position.z));
            return CedarModel.Practice(nodes, new List<(string, string, string)>(PracticeLinks));
        }
        else
        {
            var nodes = new Dictionary<string, Vector2>();
            foreach (Transform t in graph.Find("Nodes"))
                nodes.Add(t.name == "N00_Camp" ? "Camp" : t.name.Replace("Node_", ""), new Vector2(t.position.x, t.position.z));
            var valley = new CedarModel();
            valley.Build(nodes, ProtectedGraphSites(graph));
            return valley;
        }
    }

    private static void RefreshTrees(bool write, Action look = null)
    {
        var scene = EditorSceneManager.GetActiveScene();
        bool practice = scene.path == PracticeScene;
        if (!practice && scene.path != ScenePath) throw new InvalidOperationException("Open Cedar Valley or the tutorial map first.");
        if (scene.isDirty) throw new InvalidOperationException("Save the open scene first.");
        Transform forest = GameObject.Find("World/Landscape/Forest")?.transform, graph = GameObject.Find("Graph")?.transform;
        if (forest == null || graph == null) throw new InvalidOperationException("The finished forest and graph must already exist.");

        practiceBuild = practice;
        Transform keep = landscape;
        var stage = new GameObject("__Tree refresh") { hideFlags = HideFlags.HideAndDontSave };
        try
        {
            model = OpenModel(graph, practice);
            Light sun = RenderSettings.sun != null ? RenderSettings.sun : UnityEngine.Object.FindAnyObjectByType<Light>();
            Vector3 f = sun.transform.forward;
            shadowDir = new Vector2(f.x, f.z).normalized;
            biome = CedarForestBiome.LoadOrCreate();
            shadowK = 1f / Mathf.Tan(biome.shadowSunElevation * Mathf.Deg2Rad);
            matConifer = AssetDatabase.LoadAssetAtPath<Material>(MatDir + "/CVW_ConiferAtlas.mat");
            matBark = AssetDatabase.LoadAssetAtPath<Material>(MatDir + "/CVW_Bark.mat");
            matTwigs = AssetDatabase.LoadAssetAtPath<Material>(MatDir + "/CVW_FrostedTwigs.mat");
            PrepareTreeTemplates();
            PrepareBroadleafLod();

            landscape = stage.transform;
            freshMeshes = new Dictionary<string, Mesh>();
            BuildForest();

            var saved = new Dictionary<string, (Mesh mesh, string pack)>();
            foreach (string group in new[] { "ForestTierBand0", "ForestTierBand1", "ForestTierBand2", "ForestTierBand3", "ForestSurroundTiers" })
            {
                string path = MeshDir + "/CV_" + group + ".asset";
                foreach (UnityEngine.Object o in AssetDatabase.LoadAllAssetsAtPath(path))
                    if (o is Mesh m) saved.Add(group + "/" + m.name, (m, path));
            }
            int same = 0, different = 0, replaced = 0, added = 0, gone = 0;
            long before = 0, after = 0;
            var packs = new HashSet<string>();
            foreach (var kv in saved)
            {
                before += Triangles(kv.Value.mesh);
                bool tree = IsTree(kv.Key);
                if (!freshMeshes.TryGetValue(kv.Key, out Mesh fresh))
                {
                    gone++;
                    Info("WARNING: no new mesh for " + kv.Key);
                    after += Triangles(kv.Value.mesh);
                    continue;
                }
                after += Triangles(tree ? fresh : kv.Value.mesh);
                if (!tree)
                {
                    // shadows, stones and ground detail prove the placements: they must come out the same
                    // in plan, that is: their heights follow the ground, which the landscape refresh may have eased
                    Vector3 off = fresh.bounds.center - kv.Value.mesh.bounds.center; off.y = 0f;
                    bool equal = fresh.vertexCount == kv.Value.mesh.vertexCount && off.magnitude < .05f;
                    if (equal) same++; else { different++; Info($"DIFFERENT {kv.Key}: {kv.Value.mesh.vertexCount} -> {fresh.vertexCount} vertices"); }
                }
            }
            Info($"placement check: {same} untouched meshes match, {different} differ, {gone} missing");
            if (write && (different > 0 || gone > 0)) throw new InvalidOperationException("Placements do not match the saved valley. Nothing was written.");
            var staticFlags = GameObjectUtility.GetStaticEditorFlags(forest.GetComponentInChildren<MeshRenderer>(true).gameObject);
            foreach (var kv in freshMeshes)
            {
                if (saved.TryGetValue(kv.Key, out var old))
                {
                    replaced++;
                    if (!write) continue;
                    EditorUtility.CopySerialized(kv.Value, old.mesh);
                    EditorUtility.SetDirty(old.mesh);
                    packs.Add(old.pack);
                    continue;
                }
                added++;
                after += Triangles(kv.Value);
                Info("new crown mesh: " + kv.Key);
                if (!write) continue;
                string pack = MeshDir + "/CV_" + kv.Key.Substring(0, kv.Key.IndexOf('/')) + ".asset";
                Mesh mesh = UnityEngine.Object.Instantiate(kv.Value);
                mesh.name = kv.Value.name;
                AssetDatabase.AddObjectToAsset(mesh, pack);
                packs.Add(pack);
                AddCrownObject(forest, mesh, staticFlags);
            }
            Info($"snow: nearly bare {snowCount[0]}, moderate {snowCount[1]}, covered {snowCount[2]}, laden {snowCount[3]}");
            Info($"forest meshes: {replaced} replaced in place, {added} new; forest triangles {before:N0} -> {after:N0}");
            if (look != null)
            {
                stage.SetActive(false);
                foreach (MeshFilter mf in forest.GetComponentsInChildren<MeshFilter>(true))
                {
                    if (mf.sharedMesh == null) continue;
                    foreach (var kv in freshMeshes)
                        if (kv.Value.name == mf.sharedMesh.name) { mf.sharedMesh = kv.Value; break; }
                }
                foreach (var kv in freshMeshes)
                    if (IsTree(kv.Key) && !saved.ContainsKey(kv.Key)) AddCrownObject(forest, kv.Value, staticFlags);
                look();
            }
            if (!write) return;
            foreach (string pack in packs) AssetDatabase.SaveAssetIfDirty(AssetDatabase.GUIDFromAssetPath(pack));
            if (added > 0)
            {
                EditorSceneManager.MarkSceneDirty(scene);
                if (!EditorSceneManager.SaveScene(scene)) throw new IOException("Could not save " + scene.path);
                Info("saved " + scene.path + " with the new crown objects only");
            }
        }
        finally
        {
            if (freshMeshes != null) foreach (Mesh m in freshMeshes.Values) if (m != null) UnityEngine.Object.DestroyImmediate(m);
            freshMeshes = null;
            UnityEngine.Object.DestroyImmediate(stage);
            landscape = keep;
            practiceBuild = false;
        }
    }

    private static bool IsTree(string key)
    {
        if (key.StartsWith("ForestSurroundTiers/")) return true;
        int cut = key.IndexOf("(tiers)", StringComparison.Ordinal);
        return cut >= 0 && Array.IndexOf(TreeParts, key.Substring(cut + 7)) >= 0;
    }

    private static long Triangles(Mesh m)
    {
        long n = 0;
        for (int i = 0; i < m.subMeshCount; i++) n += (long)m.GetIndexCount(i) / 3;
        return n;
    }

    private static void AddCrownObject(Transform forest, Mesh mesh, StaticEditorFlags flags)
    {
        string n = mesh.name;
        int cut = n.IndexOf(" (tiers) ", StringComparison.Ordinal);
        Transform parent;
        string label;
        Material mat;
        if (cut < 0)
        {
            parent = forest.Find("Surrounding woodland");
            label = n;
            mat = n.EndsWith("crowns") ? matTwigs : n.EndsWith("wood") ? matBark : matConifer;
        }
        else
        {
            string part = n.Substring(cut + 9);
            string tier = part.StartsWith("far") ? "Far" : part.StartsWith("mid") ? "Mid" : "Close";
            parent = forest.Find(n.Substring(0, cut + 8) + "/" + tier);
            bool crowns = part.EndsWith("crowns") || part.EndsWith("cards"), wood = part.EndsWith("wood");
            label = tier == "Close" ? crowns ? "Twig and spray cards" : wood ? "Branch detail" : "Bough detail"
                                    : crowns ? "Broadleaf crowns" : wood ? "Broadleaf wood" : "Conifers";
            mat = crowns ? matTwigs : wood ? matBark : matConifer;
        }
        if (parent == null) throw new InvalidOperationException("No parent in the scene for " + n);
        GameObject go = MeshObject(label, parent, mesh, mat);
        GameObjectUtility.SetStaticEditorFlags(go, flags);
    }
}
