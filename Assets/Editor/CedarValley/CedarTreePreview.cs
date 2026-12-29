using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

// Isolated tree previews: real shaders and the valley's sun, a neutral background, and tree cells
// drawn in memory. Writes only to Temp/CedarValleyBuild/trees. No asset or scene is changed.
internal static class CedarTreePreview
{
    private static string Dir => Path.Combine(CedarValleyBuilder.OutDir, "trees");
    private static Texture2D atlas;
    private static Material needles, bark, crowns;

    private static void Load(bool redraw)
    {
        const string mats = "Assets/Art/CedarValley/Generated/Materials/CVW_";
        if (atlas == null || redraw)
        {
            if (atlas != null) UnityEngine.Object.DestroyImmediate(atlas);
            Color[,] px = CedarWinterTextures.FoliagePixels();
            int w = px.GetLength(0), h = px.GetLength(1);
            atlas = new Texture2D(w, h, TextureFormat.RGBA32, true) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear };
            var flat = new Color[w * h];
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) flat[y * w + x] = px[x, y];
            atlas.SetPixels(flat);
            atlas.Apply(true);
            Directory.CreateDirectory(Dir);
            File.WriteAllBytes(Path.Combine(Dir, "atlas.png"), atlas.EncodeToPNG());
        }
        Material Copy(string n) => new Material(AssetDatabase.LoadAssetAtPath<Material>(mats + n + ".mat")) { hideFlags = HideFlags.HideAndDontSave };
        needles = Copy("ConiferAtlas"); bark = Copy("Bark"); crowns = Copy("FrostedTwigs");
        crowns.SetTexture("_MainTex", atlas);
    }

    /// <summary>Unsaved look at the new trees in the open valley: the start screen still and the matched map views.</summary>
    internal static void Valley(string tag, bool redraw, bool cost)
    {
        CedarValleyBuilder.Run("treetry.txt", () =>
        {
            Load(redraw);
            string dir = Path.Combine(Dir, tag);
            Directory.CreateDirectory(dir);
            bool cedar = UnityEditor.SceneManagement.EditorSceneManager.GetActiveScene().path == CedarValleyBuilder.ScenePath;
            if (cost) Cost();
            CedarValleyBuilder.TryTrees(atlas, () =>
            {
                if (cedar) MenuStill(Path.Combine(dir, "menu.jpg"));
                Views(dir, cedar);
                if (cost) Cost();
            });
            if (cost) Cost();
        });
    }

    // same machine, same minute: saved forest, new trees, saved forest again
    private static void Cost() => typeof(CedarStageShots).GetMethod("RenderCost", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic).Invoke(null, null);

    // the approved still pipeline, unchanged, written somewhere other than the live image
    private static void MenuStill(string path)
    {
        const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
        Type still = typeof(CedarMenuStill);
        object F(string n) => still.GetField(n, any).GetValue(null);
        object hidden = still.GetMethod("Prepare", any).Invoke(null, null);
        try
        {
            var tex = (Texture2D)still.GetMethod("Shot", any).Invoke(null, new[] { F("Eye"), F("Angles"), F("FieldOfView"), F("Width"), F("Height") });
            File.WriteAllBytes(path, tex.EncodeToJPG(88));
            UnityEngine.Object.DestroyImmediate(tex);
        }
        finally { still.GetMethod("Restore", any).Invoke(null, new[] { hidden }); }
    }

    private static void Views(string dir, bool cedar)
    {
        Transform eye = Camera.main.transform;
        Quaternion map = eye.rotation;
        void Shot(string name, int tier, Vector3 at)
        {
            CedarStageShots.Tier(tier);
            Texture2D tex = CedarStageShots.Render(Camera.main, at, map, Camera.main.fieldOfView, 1920, 1080, 4);
            File.WriteAllBytes(Path.Combine(dir, name + ".png"), tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);
        }
        Shot("overview", 1, eye.position);
        if (cedar)
        {
            Vector3 camp = GameObject.Find("N00_Camp").transform.position, woods = new Vector3(-68f, 12f, 138f);
            Shot("overview_far", 0, eye.position);
            Shot("forest_mid", 1, woods - map * Vector3.forward * 170f);
            Shot("forest_mid_close_tier", 2, woods - map * Vector3.forward * 170f);
            Shot("forest_close", 2, woods - map * Vector3.forward * 70f);
            Shot("camp_close", 2, camp + new Vector3(4f, 0f, 4f) - map * Vector3.forward * 62f);
        }
        CedarStageShots.Tier(0);
    }

    /// <summary>
    /// One picture. Each entry is "kind form:tiers:options": c0:M:s2 = ridge spruce, trailside, snow level 2.
    /// Tiers: F far, I interior, M trailside, i interior close-up, m trailside close-up. Options: s0..s3 snow level, w wood only, yNN turn.
    /// </summary>
    internal static string Sheet(string file, string entries, float elevation, float turn, int width, int height, bool redraw)
    {
        Directory.CreateDirectory(Dir);
        Load(redraw);
        var made = new List<GameObject>();
        var meshes = new List<Mesh>();
        string note = "";
        try
        {
            var root = new Vector3(0f, 2000f, 0f);
            float x = 0f, top = 0f, last = 0f;
            foreach (string e in entries.Split(' '))
            {
                string[] p = e.Split(':');
                bool conifer = p[0][0] == 'c';
                int form = int.Parse(p[0].Substring(1));
                int s0 = p[2].IndexOf('s'), level = s0 >= 0 ? p[2][s0 + 1] - '0' : 0;
                bool woodOnly = p[2].Contains("w");
                int y = p[2].IndexOf('y');
                float yaw = y >= 0 ? float.Parse(p[2].Substring(y + 1)) : 0f;
                TreeSet[] sets = p[1] == "F" ? new[] { TreeSet.Far } : p[1] == "I" ? new[] { TreeSet.Field } : p[1] == "M" ? new[] { TreeSet.Mid }
                    : p[1] == "i" ? new[] { TreeSet.Field, TreeSet.CloseField, TreeSet.CloseDetail } : conifer ? new[] { TreeSet.Mid, TreeSet.CloseDetail } : new[] { TreeSet.Mid, TreeSet.CloseField, TreeSet.CloseDetail };
                float reach = conifer ? CedarConifers.Forms[form].Radius : CedarDeciduous.CrownRadius(form);
                float tall = conifer ? CedarConifers.Forms[form].Height : CedarDeciduous.Forms[form].Height;
                x += last + reach * 1.15f; last = reach * 1.15f; top = Mathf.Max(top, tall);
                int tris = 0;
                var wood = new MeshBuilder(); var leaf = new MeshBuilder();
                foreach (TreeSet s in sets)
                {
                    TreeTemplate t = conifer ? CedarConifers.Build(form, s, level) : CedarBroadleaf.Build(form, s, level);
                    tris += t.Triangles(true);
                    int b = wood.VertexCount;
                    wood.Append(t.Wood, Matrix4x4.identity);
                    if (level == 0) for (int i = b; i < wood.VertexCount; i++) { Color c = wood.C[i]; c.a = 0f; wood.C[i] = c; }
                    if (woodOnly) continue;
                    leaf.Append(t.Green, Matrix4x4.identity);
                    leaf.Append(t.Snow, Matrix4x4.identity);
                }
                note += e + "=" + tris + " ";
                foreach (var (mb, mat) in new[] { (wood, conifer ? needles : bark), (leaf, crowns) })
                {
                    if (mb.VertexCount == 0) continue;
                    var go = new GameObject("__tree") { hideFlags = HideFlags.HideAndDontSave };
                    Mesh mesh = mb.ToMesh("preview"); meshes.Add(mesh);
                    go.AddComponent<MeshFilter>().sharedMesh = mesh;
                    var mr = go.AddComponent<MeshRenderer>();
                    mr.sharedMaterial = mat; mr.receiveShadows = false; mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    go.transform.SetPositionAndRotation(root + Vector3.right * x, Quaternion.Euler(0f, yaw, 0f));
                    made.Add(go);
                }
            }
            x += last;
            // the row stays put; the camera orbits, so the sun keeps its angle to the trees
            var camGo = new GameObject("__treecam") { hideFlags = HideFlags.HideAndDontSave };
            made.Add(camGo);
            var cam = camGo.AddComponent<Camera>();
            cam.CopyFrom(Camera.main);
            cam.orthographic = false; cam.fieldOfView = 14f; cam.nearClipPlane = 1f; cam.farClipPlane = 900f;
            cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(.66f, .69f, .73f);
            float aspect = width / (float)height, tan = Mathf.Tan(7f * Mathf.Deg2Rad);
            float dist = Mathf.Max((top * 1.12f + (elevation > 0 ? Mathf.Sin(elevation * Mathf.Deg2Rad) * 6f : 0f)) * .5f / tan, x * .5f / (tan * aspect)) * 1.03f;
            Quaternion rot = Quaternion.Euler(elevation, turn, 0f);
            cam.transform.SetPositionAndRotation(root + new Vector3(x * .5f, top * .5f, 0f) - rot * Vector3.forward * dist, rot);
            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            cam.targetTexture = rt; cam.aspect = aspect;
            CedarStageShots.Atmosphere(cam);
            cam.backgroundColor = new Color(.66f, .69f, .73f);
            Vector4 haze = Shader.GetGlobalVector("_WinterHaze");
            Shader.SetGlobalVector("_WinterHaze", Vector4.zero);
            cam.Render();
            Shader.SetGlobalVector("_WinterHaze", haze);
            RenderTexture.active = rt;
            var tex = new Texture2D(width, height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            RenderTexture.active = null; cam.targetTexture = null;
            File.WriteAllBytes(Path.Combine(Dir, file + ".png"), tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex); UnityEngine.Object.DestroyImmediate(rt);
            CedarStageShots.Atmosphere(Camera.main);
        }
        finally
        {
            foreach (GameObject g in made) UnityEngine.Object.DestroyImmediate(g);
            foreach (Mesh m in meshes) UnityEngine.Object.DestroyImmediate(m);
            foreach (Material m in new[] { needles, bark, crowns }) UnityEngine.Object.DestroyImmediate(m);
        }
        return note;
    }
}
