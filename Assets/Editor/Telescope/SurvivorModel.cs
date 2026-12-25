using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// The original low-poly winter figures seen through the telescope. Every part is built here from its own
/// profile (rings of a silhouette, a hood shell with a real opening, a rounded boot), so the source stays
/// editable and a rebuild gives the same meshes. Five outfits in subdued mid tones differ in colour, hood,
/// hat and pack; outfit choice never depends on how many people are at a site. One material, colours in
/// the vertices. Meshes live in one asset file and keep their identity between builds.
/// </summary>
internal static class SurvivorModel
{
    private const string Folder = "Assets/Art/CedarValley/Telescope";
    private const string MeshPath = Folder + "/Meshes/SurvivorFigures.asset";
    private const string MaterialPath = Folder + "/Materials/CVW_Telescope_Survivor.mat";

    /// <summary>Model metres to scene metres: 1.72 m to the top of the hood.</summary>
    private const float K = .95f;
    private const float Hip = .90f, Thigh = .42f, Shin = .46f, UpperArm = .27f;
    private const int Sides = 12;

    internal sealed class Outfit
    {
        public string Name;
        public Color Jacket, Trim, Trousers, Hat, Gloves, Pack;
        public bool HoodUp, Carries;
    }

    private static Color C(float r, float g, float b) => new Color(r, g, b, 0f); // alpha is snow cover in the winter shader
    private static readonly Color Skin = C(.66f, .50f, .41f), Boots = C(.23f, .20f, .18f), Sole = C(.15f, .14f, .13f), Fur = C(.50f, .47f, .42f), Dark = C(.17f, .17f, .18f);

    internal static readonly Outfit[] Outfits =
    {
        new Outfit { Name = "Slate", Jacket = C(.35f, .39f, .44f), Trim = C(.25f, .28f, .32f), Trousers = C(.31f, .31f, .31f), Hat = C(.41f, .36f, .33f), Gloves = C(.27f, .25f, .23f), Pack = C(.33f, .34f, .28f), HoodUp = true, Carries = true },
        new Outfit { Name = "Moss", Jacket = C(.37f, .41f, .32f), Trim = C(.27f, .30f, .24f), Trousers = C(.35f, .32f, .28f), Hat = C(.33f, .36f, .40f), Gloves = C(.26f, .25f, .24f), Pack = C(.40f, .35f, .28f), HoodUp = false, Carries = true },
        new Outfit { Name = "Worn brown", Jacket = C(.43f, .36f, .30f), Trim = C(.31f, .26f, .23f), Trousers = C(.29f, .31f, .33f), Hat = C(.36f, .38f, .35f), Gloves = C(.24f, .23f, .23f), Pack = C(.30f, .33f, .33f), HoodUp = true, Carries = false },
        new Outfit { Name = "Blue grey", Jacket = C(.37f, .44f, .50f), Trim = C(.28f, .33f, .38f), Trousers = C(.33f, .31f, .29f), Hat = C(.44f, .40f, .34f), Gloves = C(.28f, .26f, .24f), Pack = C(.36f, .33f, .29f), HoodUp = false, Carries = false },
        new Outfit { Name = "Stone", Jacket = C(.49f, .46f, .42f), Trim = C(.36f, .34f, .31f), Trousers = C(.32f, .34f, .30f), Hat = C(.34f, .33f, .35f), Gloves = C(.27f, .24f, .22f), Pack = C(.32f, .36f, .38f), HoodUp = true, Carries = true },
    };

    // ================================================================== sculpting
    private struct Ring
    {
        public float Y, X, Z, Forward;
        public Color Color;   // of the band from this ring to the next
        public bool Crease;   // a hard edge across this ring
    }

    private static Ring R(float y, float x, float z, Color c, float forward = 0f, bool crease = false) =>
        new Ring { Y = y, X = x, Z = z, Forward = forward, Color = c, Crease = crease };

    /// <summary>Triangles with a colour and a smoothing group; normals are averaged inside a group only.</summary>
    private sealed class Sculpt
    {
        private readonly List<Vector3> points = new List<Vector3>();
        private readonly List<(Color color, int group)> faces = new List<(Color, int)>();
        private int group;
        public Matrix4x4 Place = Matrix4x4.identity;

        public void NewGroup() => group++;

        public void Tri(Vector3 a, Vector3 b, Vector3 c, Color color)
        {
            a = Place.MultiplyPoint3x4(a); b = Place.MultiplyPoint3x4(b); c = Place.MultiplyPoint3x4(c);
            if (Vector3.Cross(b - a, c - a).sqrMagnitude < 1e-12f) return;
            points.Add(a); points.Add(b); points.Add(c);
            faces.Add((color, group));
        }

        public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color color) { Tri(a, b, c, color); Tri(a, c, d, color); }

        private static Vector3 Around(Ring r, int k, int sides, float square)
        {
            float t = k * 2f * Mathf.PI / sides, c = Mathf.Cos(t), s = Mathf.Sin(t);
            float Soft(float v) => Mathf.Sign(v) * Mathf.Pow(Mathf.Abs(v), square);
            return new Vector3(Soft(c) * r.X, r.Y, Soft(s) * r.Z + r.Forward);
        }

        /// <summary>A body of stacked rings, bottom to top. <paramref name="square"/> below 1 gives fuller corners.</summary>
        public void Loft(Ring[] rings, float square = 1f, bool bottom = true, bool top = true, int sides = Sides)
        {
            NewGroup();
            for (int i = 0; i + 1 < rings.Length; i++)
            {
                if (i > 0 && (rings[i].Crease || rings[i].Color != rings[i - 1].Color)) NewGroup();
                for (int k = 0; k < sides; k++)
                    Quad(Around(rings[i], k, sides, square), Around(rings[i + 1], k, sides, square), Around(rings[i + 1], k + 1, sides, square), Around(rings[i], k + 1, sides, square), rings[i].Color);
            }
            void Cap(Ring r, bool up)
            {
                NewGroup();
                var centre = new Vector3(0f, r.Y, r.Forward);
                for (int k = 0; k < sides; k++)
                {
                    Vector3 a = Around(r, k, sides, square), b = Around(r, k + 1, sides, square);
                    if (up) Tri(centre, b, a, r.Color); else Tri(centre, a, b, r.Color);
                }
            }
            if (bottom) Cap(rings[0], false);
            if (top) { Ring last = rings[rings.Length - 1]; last.Color = rings[rings.Length - 2].Color; Cap(last, true); }
        }

        public void Ball(Vector3 centre, Vector3 radius, Color color, int rows = 6, int sides = 10, float from = 0f, float to = 1f)
        {
            NewGroup();
            Vector3 P(int j, int k)
            {
                float v = Mathf.Lerp(from, to, j / (float)rows) * Mathf.PI, t = k * 2f * Mathf.PI / sides;
                return centre + new Vector3(Mathf.Sin(v) * Mathf.Cos(t) * radius.x, Mathf.Cos(v) * radius.y, Mathf.Sin(v) * Mathf.Sin(t) * radius.z);
            }
            for (int j = 0; j < rows; j++)
                for (int k = 0; k < sides; k++) Quad(P(j, k), P(j, k + 1), P(j + 1, k + 1), P(j + 1, k), color);
        }

        public void Box(Vector3 centre, Vector3 size, Color color, Quaternion? turn = null)
        {
            Quaternion q = turn ?? Quaternion.identity;
            Vector3 V(int x, int y, int z) => centre + q * Vector3.Scale(new Vector3(x, y, z) * .5f, size);
            void Face(Vector3 a, Vector3 b, Vector3 c, Vector3 d) { NewGroup(); Quad(a, b, c, d, color); }
            Face(V(-1, -1, 1), V(1, -1, 1), V(1, 1, 1), V(-1, 1, 1));
            Face(V(1, -1, -1), V(-1, -1, -1), V(-1, 1, -1), V(1, 1, -1));
            Face(V(1, -1, 1), V(1, -1, -1), V(1, 1, -1), V(1, 1, 1));
            Face(V(-1, -1, -1), V(-1, -1, 1), V(-1, 1, 1), V(-1, 1, -1));
            Face(V(-1, 1, 1), V(1, 1, 1), V(1, 1, -1), V(-1, 1, -1));
            Face(V(-1, -1, -1), V(1, -1, -1), V(1, -1, 1), V(-1, -1, 1));
        }

        /// <summary>A flat strap that follows a line a little above the surface behind it.</summary>
        public void Strap(Vector3[] line, float width, float lift, Color color)
        {
            NewGroup();
            var half = new Vector3(width * .5f, 0f, 0f);
            for (int i = 0; i + 1 < line.Length; i++)
            {
                Vector3 a = line[i] + Vector3.forward * lift, b = line[i + 1] + Vector3.forward * lift;
                Quad(a - half, a + half, b + half, b - half, color);
                Quad(a + half, line[i] + half, line[i + 1] + half, b + half, color);
                Quad(line[i] - half, a - half, b - half, line[i + 1] - half, color);
            }
        }

        /// <summary>
        /// A hood: a shell around the head, open toward the front, with a soft rolled rim and a dark lining,
        /// so the opening reads as an opening and not as a painted patch.
        /// </summary>
        public void Hood(Vector3 centre, Vector3 radius, Vector3 toward, float open, Color cloth, Color rim, Color lining)
        {
            Quaternion q = Quaternion.LookRotation(toward.normalized, Vector3.up);
            const int rows = 7, sides = 14;
            Vector3 Shell(float a, int k, float size)
            {
                float b = k * 2f * Mathf.PI / sides;
                Vector3 d = q * new Vector3(Mathf.Sin(a) * Mathf.Cos(b), Mathf.Sin(a) * Mathf.Sin(b), Mathf.Cos(a));
                Vector3 p = Vector3.Scale(d, radius) * size;
                p += new Vector3(0f, .022f, -.018f) * Mathf.Clamp01(Vector3.Dot(d, new Vector3(0f, .75f, -.66f))) * size; // a soft peak at the back
                return centre + p;
            }
            NewGroup();
            for (int j = 0; j < rows; j++)
                for (int k = 0; k < sides; k++)
                {
                    float a = Mathf.Lerp(open, Mathf.PI, j / (float)rows), b = Mathf.Lerp(open, Mathf.PI, (j + 1f) / rows);
                    Quad(Shell(a, k, 1f), Shell(b, k, 1f), Shell(b, k + 1, 1f), Shell(a, k + 1, 1f), cloth);
                }
            NewGroup();
            for (int j = 0; j < 3; j++) // lining, facing the head
                for (int k = 0; k < sides; k++)
                {
                    float a = Mathf.Lerp(open, 2.2f, j / 3f), b = Mathf.Lerp(open, 2.2f, (j + 1f) / 3f);
                    Quad(Shell(a, k, .9f), Shell(a, k + 1, .9f), Shell(b, k + 1, .9f), Shell(b, k, .9f), lining);
                }
            NewGroup();
            const int tube = 5;
            Vector3 Roll(int k, int m)
            {
                Vector3 at = Shell(open, k, .955f), outward = (Shell(open, k, 1.1f) - Shell(open, k, .9f)).normalized, front = q * Vector3.forward;
                float t = m * 2f * Mathf.PI / tube;
                return at + (outward * Mathf.Cos(t) + front * Mathf.Sin(t)) * .017f;
            }
            for (int k = 0; k < sides; k++)
                for (int m = 0; m < tube; m++) Quad(Roll(k, m), Roll(k, m + 1), Roll(k + 1, m + 1), Roll(k + 1, m), rim);
        }

        public void Into(Mesh mesh, float scale)
        {
            var index = new Dictionary<(Vector3Int, int, Color), int>();
            var v = new List<Vector3>(); var n = new List<Vector3>(); var c = new List<Color>(); var t = new List<int>();
            for (int f = 0; f < faces.Count; f++)
            {
                Vector3 a = points[f * 3], b = points[f * 3 + 1], d = points[f * 3 + 2], normal = Vector3.Cross(b - a, d - a);
                for (int i = 0; i < 3; i++)
                {
                    Vector3 p = points[f * 3 + i];
                    var key = (Vector3Int.RoundToInt(p * 20000f), faces[f].group, faces[f].color);
                    if (!index.TryGetValue(key, out int at)) { index[key] = at = v.Count; v.Add(p * scale); n.Add(Vector3.zero); c.Add(faces[f].color); }
                    n[at] += normal;
                    t.Add(at);
                }
            }
            mesh.Clear();
            mesh.SetVertices(v);
            mesh.SetNormals(n.Select(x => x.normalized).ToList());
            mesh.SetColors(c.Select(x => (Color32)x).ToList());
            mesh.SetTriangles(t, 0);
            mesh.RecalculateBounds();
        }
    }

    // ================================================================== parts (pivot at the joint, Y up, facing +Z)
    private static Sculpt Torso(Outfit o)
    {
        var s = new Sculpt();
        s.Loft(new[]
        {
            R(-.185f, .200f, .148f, o.Trim), R(-.140f, .212f, .158f, o.Jacket, 0f, true), R(-.02f, .203f, .150f, o.Jacket), R(.075f, .184f, .134f, o.Trim, 0f, true),
            R(.098f, .184f, .134f, o.Jacket, 0f, true), R(.22f, .206f, .150f, o.Jacket), R(.37f, .222f, .152f, o.Jacket), R(.455f, .214f, .138f, o.Jacket),
            R(.515f, .165f, .116f, o.Jacket), R(.562f, .098f, .092f, o.Trim, .004f, true), R(.635f, .094f, .092f, o.Trim, .008f),
        }, .82f);
        // front seam, pocket flaps and their shadows
        s.Strap(new[] { new Vector3(0f, -.135f, .157f), new Vector3(0f, .08f, .134f), new Vector3(0f, .22f, .149f), new Vector3(0f, .37f, .151f), new Vector3(0f, .47f, .133f) }, .016f, .007f, o.Trim);
        foreach (float side in new[] { -1f, 1f })
        {
            s.Box(new Vector3(side * .100f, .005f, .146f), new Vector3(.092f, .030f, .020f), o.Trim, Quaternion.Euler(0f, side * 14f, 0f));
            s.Box(new Vector3(side * .100f, -.055f, .147f), new Vector3(.088f, .085f, .012f), o.Jacket, Quaternion.Euler(0f, side * 14f, 0f));
        }
        if (o.Carries)
        {
            s.Place = Matrix4x4.Translate(new Vector3(0f, 0f, -.215f));
            s.Loft(new[] { R(.06f, .118f, .062f, o.Pack), R(.10f, .140f, .082f, o.Pack), R(.34f, .138f, .082f, o.Pack), R(.42f, .126f, .076f, o.Trim, 0f, true), R(.47f, .100f, .058f, o.Trim) }, .6f, sides: 10);
            s.Box(new Vector3(0f, .21f, -.088f), new Vector3(.150f, .120f, .030f), Color.Lerp(o.Pack, Dark, .25f));
            s.Place = Matrix4x4.TRS(new Vector3(-.17f, .515f, -.20f), Quaternion.Euler(0f, 0f, -90f), Vector3.one); // bedroll across the top
            s.Loft(new[] { R(0f, .055f, .055f, Color.Lerp(o.Hat, o.Pack, .5f)), R(.34f, .055f, .055f, o.Hat) }, 1f, sides: 9);
            s.Place = Matrix4x4.identity;
            foreach (float side in new[] { -1f, 1f })
                s.Strap(new[] { new Vector3(side * .100f, .505f, .100f), new Vector3(side * .118f, .43f, .137f), new Vector3(side * .132f, .32f, .140f), new Vector3(side * .150f, .20f, .118f) }, .034f, .010f, Color.Lerp(o.Pack, Dark, .4f));
        }
        return s;
    }

    private static Sculpt Head(Outfit o)
    {
        var s = new Sculpt();
        var at = new Vector3(0f, .135f, .012f);
        s.Ball(at, new Vector3(.076f, .103f, .086f), Skin, 7, 11);
        s.Box(at + new Vector3(0f, -.012f, .088f), new Vector3(.020f, .036f, .022f), Skin);
        s.Loft(new[] { R(.015f, .086f, .084f, o.Trim), R(.058f, .083f, .087f, o.Trim, .008f), R(.092f, .070f, .078f, o.Trim, .016f) }, 1f, false, true, 11); // scarf up to the chin
        // knit cap: turned-up brim and a soft crown
        s.Place = Matrix4x4.TRS(new Vector3(0f, .158f, .004f), Quaternion.Euler(-8f, 0f, 0f), Vector3.one);
        s.Loft(new[] { R(0f, .086f, .094f, Color.Lerp(o.Hat, Dark, .25f)), R(.042f, .088f, .095f, o.Hat, 0f, true), R(.072f, .081f, .086f, o.Hat), R(.100f, .054f, .058f, o.Hat), R(.114f, .018f, .020f, o.Hat) }, 1f, false, true, 11);
        s.Place = Matrix4x4.identity;
        if (o.HoodUp) s.Hood(new Vector3(0f, .138f, -.010f), new Vector3(.122f, .156f, .136f), new Vector3(0f, -.10f, 1f), .92f, o.Jacket, Fur, Dark);
        else
        {
            // hood down: a folded roll behind the neck
            s.Place = Matrix4x4.TRS(new Vector3(0f, .022f, -.082f), Quaternion.Euler(-18f, 0f, 0f), Vector3.one);
            s.Ball(Vector3.zero, new Vector3(.128f, .062f, .072f), o.Jacket, 6, 11);
            s.Place = Matrix4x4.identity;
        }
        return s;
    }

    private static Sculpt Sleeve(Outfit o)
    {
        var s = new Sculpt();
        s.Loft(new[] { R(-UpperArm - .010f, .053f, .055f, o.Jacket), R(-.17f, .062f, .064f, o.Jacket), R(-.05f, .070f, .073f, o.Jacket), R(.020f, .062f, .066f, o.Jacket), R(.052f, .032f, .036f, o.Jacket) });
        return s;
    }

    private static Sculpt Forearm(Outfit o)
    {
        var s = new Sculpt();
        s.Loft(new[] { R(-.245f, .050f, .053f, o.Trim), R(-.205f, .054f, .057f, o.Jacket, 0f, true), R(-.10f, .056f, .060f, o.Jacket), R(.012f, .056f, .058f, o.Jacket), R(.030f, .038f, .040f, o.Jacket) });
        // mitten with a thumb
        s.Loft(new[] { R(-.365f, .022f, .018f, o.Gloves, .010f), R(-.345f, .037f, .028f, o.Gloves, .008f), R(-.295f, .043f, .034f, o.Gloves, .004f), R(-.235f, .034f, .032f, o.Gloves) }, .9f, sides: 9);
        s.Place = Matrix4x4.TRS(new Vector3(0f, -.285f, .036f), Quaternion.Euler(-28f, 0f, 0f), Vector3.one);
        s.Ball(Vector3.zero, new Vector3(.015f, .032f, .017f), o.Gloves, 4, 7);
        return s;
    }

    private static Sculpt ThighPart(Outfit o)
    {
        var s = new Sculpt();
        s.Loft(new[] { R(-Thigh - .012f, .062f, .066f, o.Trousers), R(-.36f, .070f, .074f, o.Trousers), R(-.18f, .083f, .090f, o.Trousers), R(.015f, .092f, .100f, o.Trousers), R(.040f, .070f, .080f, o.Trousers) }, .95f);
        return s;
    }

    private static Sculpt ShinPart(Outfit o)
    {
        var s = new Sculpt();
        // trousers gathered over the boot top
        s.Loft(new[] { R(-.292f, .056f, .062f, o.Trousers), R(-.265f, .073f, .080f, o.Trousers, -.004f), R(-.20f, .067f, .076f, o.Trousers, -.006f), R(-.09f, .066f, .072f, o.Trousers), R(.010f, .064f, .069f, o.Trousers), R(.040f, .046f, .050f, o.Trousers) }, .95f);
        s.Loft(new[] { R(-.415f, .052f, .062f, Boots, -.004f), R(-.340f, .055f, .062f, Boots), R(-.275f, .061f, .068f, Boots) }, .9f, sides: 10);
        // the foot, laid along Z: heel, instep, broad toe
        s.Place = Matrix4x4.TRS(new Vector3(0f, -.405f, 0f), Quaternion.Euler(90f, 0f, 0f), Vector3.one);
        s.Loft(new[] { R(-.082f, .036f, .030f, Boots, .010f), R(-.064f, .050f, .046f, Boots, .002f), R(.030f, .054f, .046f, Boots, .002f), R(.110f, .057f, .034f, Boots, .012f), R(.158f, .044f, .022f, Boots, .022f), R(.172f, .024f, .010f, Boots, .028f) }, .72f, sides: 10);
        s.Place = Matrix4x4.identity;
        s.Box(new Vector3(0f, -Shin + .009f, .040f), new Vector3(.108f, .018f, .232f), Sole);
        return s;
    }

    // ================================================================== assets
    private static readonly (string name, Func<Outfit, Sculpt> make)[] Parts =
    {
        ("Torso", Torso), ("Head", Head), ("Sleeve", Sleeve), ("Forearm", Forearm), ("Thigh", ThighPart), ("Shin", ShinPart),
    };

    private static Dictionary<string, Mesh> meshes;
    private static Material material;

    /// <summary>Builds or refreshes every part of every outfit. Returns a one-line cost summary.</summary>
    internal static string Prepare(Texture snow)
    {
        meshes = AssetDatabase.LoadAllAssetsAtPath(MeshPath).OfType<Mesh>().ToDictionary(m => m.name);
        int triangles = 0, most = 0;
        foreach (Outfit outfit in Outfits)
        {
            int figure = 0;
            foreach (var (name, make) in Parts)
            {
                string key = outfit.Name + " " + name;
                if (!meshes.TryGetValue(key, out Mesh mesh))
                {
                    mesh = new Mesh { name = key };
                    if (AssetDatabase.LoadAssetAtPath<Mesh>(MeshPath) == null) AssetDatabase.CreateAsset(mesh, MeshPath);
                    else AssetDatabase.AddObjectToAsset(mesh, MeshPath);
                    meshes[key] = mesh;
                }
                make(outfit).Into(mesh, K);
                EditorUtility.SetDirty(mesh);
                int count = (int)mesh.GetIndexCount(0) / 3;
                triangles += count;
                figure += name == "Torso" || name == "Head" ? count : 2 * count;
            }
            most = Mathf.Max(most, figure);
        }
        material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
        if (material == null) AssetDatabase.CreateAsset(material = new Material(Shader.Find("CLSR/Winter Lit")), MaterialPath);
        material.shader = Shader.Find("CLSR/Winter Lit");
        material.SetColor("_Color", Color.white);
        material.SetFloat("_UseVertexColor", 1f);
        material.SetFloat("_AutoSnow", 0f);
        material.SetFloat("_Wrap", .22f);
        material.enableInstancing = true;
        if (snow != null) material.SetTexture("_SnowTex", snow);
        EditorUtility.SetDirty(material);
        AssetDatabase.SaveAssets();
        return $"survivor figures: {Outfits.Length} outfits, {triangles} triangles of source, at most {most} triangles and 10 renderers per person, one material";
    }

    /// <summary>One person. Feet (or seat) at the root, facing +Z.</summary>
    internal static SurvivorFigure Create(Transform parent, string name, SurvivorFigure.Pose pose, Vector3 at, Quaternion facing, Outfit outfit)
    {
        var root = new GameObject(name).transform;
        root.SetParent(parent, false);
        root.SetPositionAndRotation(at, facing);
        var figure = root.gameObject.AddComponent<SurvivorFigure>();
        figure.pose = pose;
        figure.thighLength = Thigh * K;
        figure.shinLength = Shin * K;

        Transform Part(string label, string mesh, Transform under, Vector3 joint)
        {
            var t = new GameObject(label).transform;
            t.SetParent(under, false);
            t.localPosition = joint * K;
            if (mesh == null) return t;
            t.gameObject.AddComponent<MeshFilter>().sharedMesh = meshes[outfit.Name + " " + mesh];
            t.gameObject.AddComponent<MeshRenderer>().sharedMaterial = material;
            return t;
        }
        bool seated = pose == SurvivorFigure.Pose.Seated;
        const float seat = .20f;
        Transform pelvis = figure.pelvis = Part("Pelvis", null, root, new Vector3(0f, seated ? seat : Hip, 0f));
        Transform torso = figure.torso = Part("Torso", "Torso", pelvis, new Vector3(0f, .04f, 0f));
        figure.head = Part("Head", "Head", torso, new Vector3(0f, .598f, .004f));
        figure.armL = Part("Arm L", "Sleeve", torso, new Vector3(-.222f, .455f, 0f));
        figure.armR = Part("Arm R", "Sleeve", torso, new Vector3(.222f, .455f, 0f));
        figure.foreL = Part("Forearm L", "Forearm", figure.armL, new Vector3(0f, -UpperArm, 0f));
        figure.foreR = Part("Forearm R", "Forearm", figure.armR, new Vector3(0f, -UpperArm, 0f));
        figure.legL = Part("Thigh L", "Thigh", pelvis, new Vector3(-.092f, 0f, 0f));
        figure.legR = Part("Thigh R", "Thigh", pelvis, new Vector3(.092f, 0f, 0f));
        figure.shinL = Part("Shin L", "Shin", figure.legL, new Vector3(0f, -Thigh, 0f));
        figure.shinR = Part("Shin R", "Shin", figure.legR, new Vector3(0f, -Thigh, 0f));

        void Turn(Transform t, float pitch, float yaw = 0f, float roll = 0f) => t.localRotation = Quaternion.Euler(pitch, yaw, roll);
        if (seated)
        {
            Turn(torso, 11f);
            Turn(figure.head, -7f);
            for (int side = -1; side <= 1; side += 2)
            {
                bool left = side < 0;
                SurvivorFigure.Bend(seat * K, left ? .47f : .53f, 0f, Thigh * K, Shin * K, 1f, out float upper, out float lower);
                Turn(left ? figure.legL : figure.legR, upper, side * 7f);
                Turn(left ? figure.shinL : figure.shinR, lower);
                Turn(left ? figure.armL : figure.armR, -34f, 0f, side * -5f);
                Turn(left ? figure.foreL : figure.foreR, -46f, side * -14f);
            }
        }
        else if (pose == SurvivorFigure.Pose.Standing)
        {
            Turn(torso, 2f);
            Turn(figure.armL, -14f, 0f, 7f); Turn(figure.foreL, -44f, 16f);
            Turn(figure.armR, -18f, 0f, -7f); Turn(figure.foreR, -50f, -16f);
            Turn(figure.legL, -2f, -6f); Turn(figure.shinL, 3f);
            Turn(figure.legR, 1f, 8f); Turn(figure.shinR, 2f);
        }
        else
        {
            Turn(figure.armL, 0f, 0f, 5f);
            Turn(figure.armR, 0f, 0f, -5f);
        }
        return figure;
    }
}
