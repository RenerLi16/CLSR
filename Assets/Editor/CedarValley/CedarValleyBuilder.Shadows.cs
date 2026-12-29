using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Cast shadows for the camp buildings, tents, gear and lookout: every sun-facing triangle is
// projected along the winter sun onto the terrain, once, in the Editor. One draw call, no
// real-time shadow pass, the same direction as the baked tree shadows. Site markers and the
// tents at rescue sites are left alone, so shadows carry no information about people.
internal static partial class CedarValleyBuilder
{
    private const string StructureShadowName = "Structure cast shadows";

    [MenuItem("Tools/Cedar Valley/Refinement/Bake Structure Shadows", false, 90)]
    private static void BakeStructureShadowsMenu() => Run("structureshadows.txt", () =>
    {
        var scene = EditorSceneManager.GetActiveScene();
        if (scene.path != ScenePath) throw new System.InvalidOperationException("Open Cedar Valley first.");
        practiceBuild = false;
        landscape = GameObject.Find("World/Landscape").transform;
        var nodes = new Dictionary<string, Vector2>();
        foreach (Transform t in GameObject.Find("Graph/Nodes").transform)
            nodes.Add(t.name == "N00_Camp" ? "Camp" : t.name.Replace("Node_", ""), new Vector2(t.position.x, t.position.z));
        model = new CedarModel();
        model.Build(nodes, ProtectedGraphSites(GameObject.Find("Graph").transform));
        meshAssets.Clear();
        CedarTextures.LoadAll();
        CedarWinterTextures.EnsureAll();
        BakeStructureShadows();
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        AssetDatabase.SaveAssets();
    });

    private static void BakeStructureShadows()
    {
        Transform old = landscape.Find(StructureShadowName);
        if (old != null) Object.DestroyImmediate(old.gameObject);
        Light sun = GameObject.Find("Directional Light")?.GetComponent<Light>();
        if (sun == null) return;
        Vector3 dir = sun.transform.forward;
        var mb = new MeshBuilder();
        var roots = new List<Transform>();
        Transform camp = landscape.Find("Camp");
        if (camp != null) roots.Add(camp);
        GameObject tower = GameObject.Find("World/Telescope/Camp lookout");
        if (tower != null) roots.Add(tower.transform);
        var tint = new Color(.50f, .57f, .72f, .62f);
        var centre = new Vector2(.25f, .5f); // the solid middle of the smooth falloff
        foreach (Transform root in roots)
        foreach (MeshFilter mf in root.GetComponentsInChildren<MeshFilter>())
        {
            string n = mf.gameObject.name;
            if (mf.sharedMesh == null || n.Contains("snow") || n.Contains("shadow") || n.Contains("stones")) continue;
            Matrix4x4 m = mf.transform.localToWorldMatrix;
            Vector3[] v = mf.sharedMesh.vertices;
            var world = new Vector3[v.Length];
            var ground = new Vector3[v.Length];
            for (int i = 0; i < v.Length; i++)
            {
                world[i] = m.MultiplyPoint3x4(v[i]);
                ground[i] = SunGround(world[i], dir);
            }
            for (int s = 0; s < mf.sharedMesh.subMeshCount; s++)
            {
                int[] tri = mf.sharedMesh.GetTriangles(s);
                for (int i = 0; i < tri.Length; i += 3)
                {
                    int a = tri[i], b = tri[i + 1], c = tri[i + 2];
                    if (Vector3.Dot(Vector3.Cross(world[b] - world[a], world[c] - world[a]), dir) >= 0f) continue; // lit faces cast
                    Vector3 up = Vector3.Cross(ground[b] - ground[a], ground[c] - ground[a]);
                    if (Mathf.Abs(up.y) < 1e-5f) continue;
                    int k = mb.Add(ground[a], Vector3.up, tint, centre);
                    mb.Add(ground[b], Vector3.up, tint, centre);
                    mb.Add(ground[c], Vector3.up, tint, centre);
                    if (up.y > 0f) mb.Tri(k, k + 1, k + 2); else mb.Tri(k, k + 2, k + 1);
                }
            }
        }
        if (mb.VertexCount == 0) return;
        var mat = WMat("StructureShadow", "CLSR/Winter Cast Shadow");
        mat.SetTexture("_MainTex", CedarWinterTextures.ShadowAtlas);
        mat.SetFloat("_Strength", 1f);
        mat.renderQueue = 2019; // before the soft contact shadows, which then fill in around it
        Mesh mesh = mb.ToMesh(StructureShadowName);
        MeshUtility.Optimize(mesh);
        SaveMeshes("StructureShadows", new[] { mesh });
        MeshObject(StructureShadowName, landscape, mesh, mat);
        Info("structure shadows: " + mb.VertexCount / 3 + " triangles from " + roots.Count + " groups");
    }

    private static Vector3 SunGround(Vector3 p, Vector3 dir)
    {
        // march down the ray, then settle on the surface height under the hit
        float lo = 0f, hi = 0f;
        for (int i = 0; i < 160; i++)
        {
            Vector3 q = p + dir * hi;
            if (q.y <= model.TopSurface(q.x, q.z)) break;
            lo = hi;
            hi += .6f;
        }
        for (int i = 0; i < 7; i++)
        {
            float mid = (lo + hi) * .5f;
            Vector3 q = p + dir * mid;
            if (q.y <= model.TopSurface(q.x, q.z)) hi = mid; else lo = mid;
        }
        Vector3 g = p + dir * hi;
        return new Vector3(g.x, model.TopSurface(g.x, g.z) + .04f, g.z);
    }
}
