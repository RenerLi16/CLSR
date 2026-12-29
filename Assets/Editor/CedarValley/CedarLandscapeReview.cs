using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Matched before/after views for the landscape refinement: the whole board, a mountain face, a
// branch junction, a path at the closest zoom, the river bend, a crossing and a wooded slope, each
// at a distance a player can reach. The open scene is rendered as it is and never changed.
// Output: process work/Cedar_21_plus/shots/<tag>/.
internal static class CedarLandscapeReview
{
    // name, ground point (x, z), distance from it in metres, forest tier (0 far, 1 mid, 2 close)
    private static readonly (string name, float x, float z, float distance, int tier)[] Scored =
    {
        ("ridge_mid", -100f, 120f, 170f, 1), ("mountain_face", -92f, 74f, 85f, 2), ("cliff_mid", 112f, 88f, 170f, 1), ("junction", -52f, 108f, 60f, 2),
        ("road_close", -40f, 80f, 28f, 2), ("ridge_road", -96f, 64f, 34f, 2), ("river_bend", 30f, 106f, 95f, 2), ("river_close", 26f, 62f, 34f, 2),
        ("bridge", 24.5f, 8f, 42f, 2), ("woods", -68f, 138f, 70f, 2), ("woods_mid", -20f, 190f, 150f, 1), ("camp", 4f, -40f, 62f, 2),
    };
    private static readonly (string name, float x, float z, float distance, int tier)[] Tutorial =
    {
        ("junction", -33f, -8f, 60f, 2), ("road_close", 24f, -20f, 28f, 2), ("woods_mid", 10f, 60f, 150f, 1), ("river", 105f, 60f, 95f, 1),
    };

    [MenuItem("Tools/Cedar Valley/Landscape/Capture Matched Views", false, 120)]
    private static void Menu() => CedarValleyBuilder.Run("landscapeshots.txt", () => Capture("current", 4));

    internal static string Capture(string tag, int aa, string only = null)
    {
        bool scored = EditorSceneManager.GetActiveScene().path == CedarValleyBuilder.ScenePath;
        string dir = Path.GetFullPath("process work/Cedar_21_plus/shots/" + tag);
        Directory.CreateDirectory(dir);
        Camera main = Camera.main;
        Quaternion map = main.transform.rotation;
        Transform sites = GameObject.Find("Graph/Nodes")?.transform;
        int made = 0;
        void Shot(string name, Vector3 at, int tier, int w, int h)
        {
            if (only != null && Array.IndexOf(only.Split(' '), name) < 0) return;
            CedarStageShots.Tier(tier);
            Texture2D tex = CedarStageShots.Render(main, at, map, main.fieldOfView, w, h, aa);
            File.WriteAllBytes(Path.Combine(dir, (scored ? "" : "tutorial_") + name + ".png"), tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);
            made++;
        }
        Shot("overview", main.transform.position, 1, 1920, 1080);
        Shot("overview_far", main.transform.position, 0, 1920, 1080);
        foreach (var v in scored ? Scored : Tutorial)
            Shot(v.name, new Vector3(v.x, Height(v.x, v.z), v.z) - map * Vector3.forward * v.distance, v.tier, 1920, 1080);
        CedarStageShots.Tier(0);
        return made + " views in " + dir;
    }

    // terrain height straight from the live meshes, so the framing does not depend on the generator
    private static float Height(float x, float z)
    {
        Transform land = GameObject.Find("World/Landscape/Terrain")?.transform;
        float best = 0f, near = float.MaxValue;
        foreach (MeshFilter mf in land.GetComponentsInChildren<MeshFilter>(true))
        {
            if (!mf.name.StartsWith("Cedar terrain ")) continue;
            Bounds b = mf.sharedMesh.bounds;
            if (x < b.min.x || x > b.max.x || z < b.min.z || z > b.max.z) continue;
            foreach (Vector3 v in mf.sharedMesh.vertices)
            {
                float d = (v.x - x) * (v.x - x) + (v.z - z) * (v.z - z);
                if (d < near) { near = d; best = v.y; }
            }
        }
        return best;
    }
}
