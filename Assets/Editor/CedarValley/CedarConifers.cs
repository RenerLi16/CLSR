using System;
using System.Collections.Generic;
using UnityEngine;

// Conifers grown from the wood outward. All dimensions are in metres. Each form has an authored
// habit; a fixed seed turns it into one skeleton (trunk, limbs, side shoots). The wood, the green
// sprays, the snow and every level of detail read that same skeleton: a simpler tier draws fewer of
// the same limbs, never different ones. Every limb starts on the trunk's centre line and every shoot
// on its limb's centre line, so nothing can hang free.
internal static class CedarConifers
{
    internal readonly struct Form
    {
        public readonly string Name;
        public readonly float Height, Radius, CrownStart, Droop, Lean, Snow, Green;
        public readonly int Whorls, Boughs;

        public Form(string name, float height, float radius, float crownStart, float droop,
            float lean, float snow, float green, int whorls, int boughs)
        {
            Name = name; Height = height; Radius = radius; CrownStart = crownStart;
            Droop = droop; Lean = lean; Snow = snow; Green = green; Whorls = whorls; Boughs = boughs;
        }
    }

    // Height, radius, crown start and lean also drive placement, spacing and cast shadows: keep them.
    internal static readonly Form[] Forms =
    {
        new("Ridge spruce", 12.4f, 2.45f, .12f, .32f, .16f, .46f, .219f, 9, 7),
        new("Broad woodland pine", 10.2f, 3.85f, .33f, .06f, .34f, .32f, .406f, 7, 8),
        new("Wind-bent sapling", 4.3f, 1.35f, .19f, .09f, .72f, .40f, .594f, 5, 5),
        new("Snow fir", 9.7f, 2.95f, .08f, .19f, .08f, .78f, .406f, 9, 7),
        new("Open-grown old pine", 11.2f, 3.55f, .46f, .02f, .59f, .26f, .219f, 6, 7),
        new("Black spruce", 8.6f, 2.0f, .24f, .38f, .24f, .38f, .219f, 8, 6),
        new("Young balsam", 5.9f, 2.0f, .08f, .13f, .09f, .58f, .594f, 6, 6),
    };

    // How each form carries its limbs: count, rise at the trunk, sag, tip upturn (all per metre of
    // limb), spray width per metre, share of limbs that hold snow, and needle colour.
    private readonly struct Habit
    {
        public readonly int Limbs;
        public readonly float Rise, Sag, Turn, Width, Snowy;
        public readonly bool Tufted, Hanging;
        public readonly Color Needle;
        public Habit(int limbs, float rise, float sag, float turn, float width, float snowy, bool tufted, bool hanging, Color needle)
        { Limbs = limbs; Rise = rise; Sag = sag; Turn = turn; Width = width; Snowy = snowy; Tufted = tufted; Hanging = hanging; Needle = needle; }
    }

    private static readonly Habit[] Habits =
    {
        new(66, .02f, .42f, .16f, 1.10f, .66f, false, true, new Color(.86f, .96f, .93f)),  // blue-green
        new(36, .26f, .20f, .16f, 1.15f, .70f, true, false, new Color(.93f, .95f, .83f)),  // warm olive
        new(28, .42f, .30f, .06f, 1f, .55f, false, false, new Color(.92f, .97f, .86f)),
        new(64, .10f, .30f, .24f, 1.05f, .82f, false, false, new Color(.88f, .97f, .90f)),
        new(26, .30f, .22f, .16f, 1.25f, .66f, true, false, new Color(.90f, .93f, .82f)),
        new(58, -.06f, .44f, .14f, 1.04f, .60f, false, true, new Color(.78f, .89f, .87f)), // darker, cool
        new(44, .28f, .22f, .10f, 1.02f, .68f, false, false, new Color(.94f, .97f, .86f)),   // soft fresh green
    };

    internal sealed class Limb
    {
        public int Id;
        public float At, Crown, Length, Radius, Roll, Tone; // At = position on the trunk, Crown = 0 bottom .. 1 top
        public Vector3 Out, Across;
        public Vector3[] Path;                              // from inside the trunk to the tip
        public bool Field;                                  // also drawn in the simplified tier
        public float Cover;                                 // seeded place in the tree's order of snow cover
        public readonly List<Shoot> Shoots = new List<Shoot>();
    }

    internal sealed class Shoot
    {
        public Limb Parent;
        public float On, Length, Radius, Tone;              // On = position along the parent limb
        public Vector3 Across;
        public Vector3[] Path;
        public float Cover;
        public bool Hanging, First, Main;                   // Main: a real fork, drawn with its limb; First: upper hanging spray
    }

    internal sealed class Tree
    {
        public Vector3[] Trunk;
        public float[] Radii;
        public readonly List<Limb> Limbs = new List<Limb>();
    }

    private static readonly Dictionary<int, Tree> grown = new Dictionary<int, Tree>();
    private static float Rand(int a, int b, int seed) => CedarNoise.Rand(a, b, seed);

    internal static Tree Skeleton(int variant)
    {
        if (grown.TryGetValue(variant, out Tree done)) return done;
        Form f = Forms[variant];
        Habit h = Habits[variant];
        int seed = 2100 + variant * 197;
        var tree = new Tree();

        // trunk: enters the ground at the pivot, flares at the foot, a few slight changes of
        // direction, then tapers without a break into the leader
        const int knots = 9;
        tree.Trunk = new Vector3[knots];
        tree.Radii = new float[knots];
        float foot = f.Radius * (variant == 4 ? .088f : variant == 1 ? .06f : .058f);
        for (int i = 0; i < knots; i++)
        {
            float t = i == 0 ? 0f : i == 1 ? .035f : Mathf.Lerp(.035f, 1f, (i - 1f) / (knots - 2f));
            float sway = Mathf.Sin(t * Mathf.PI) * f.Height * (variant == 4 ? .02f : .009f);
            tree.Trunk[i] = new Vector3(f.Lean * t * t + (Rand(i, 3, seed) - .5f) * sway, i == 0 ? -.3f : f.Height * t,
                                        -.25f * f.Lean * t * t + (Rand(i, 4, seed) - .5f) * sway);
            tree.Radii[i] = foot * Mathf.Pow(1f - t, .95f) * (i == 0 ? 1.45f : i == 1 ? 1.12f : 1f) + .006f;
        }

        for (int i = 0; i < h.Limbs; i++)
        {
            float place = Mathf.Clamp01((i + .85f * Rand(i, 1, seed)) / h.Limbs);
            if (i > 3 && place < .8f && Rand(i, 2, seed) < .06f) continue; // an interrupted gap here and there
            float crown = Mathf.Pow(place, .88f);
            float at = Mathf.Lerp(f.CrownStart, .95f, crown);
            float angle = i * 2.39996f + (Rand(i, 5, seed) - .5f) * .9f;
            var outward = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
            Vector3 across = Vector3.Cross(Vector3.up, outward);
            float length = CrownRadius(variant, f, crown) * Mathf.Lerp(.74f, 1.16f, Rand(i, 6, seed));
            float chance = Rand(i, 7, seed);
            if (chance < .10f) length *= .66f; else if (chance > .92f) length *= 1.12f;
            if (variant is 2 or 4) length *= Mathf.Lerp(.55f, 1.25f, .5f + outward.x * .5f); // sheltered side grows out
            length = Mathf.Max(length, f.Height * Mathf.Lerp(.045f, .024f, crown));
            // upper shoots climb; long lower limbs sag under their own weight and lift at the tip
            float climb = Mathf.Lerp(h.Rise, variant is 1 or 4 ? .75f : 1.15f, Mathf.Pow(crown, 2.4f)) + (Rand(i, 8, seed) - .5f) * .22f;
            float sag = h.Sag * (1f - .85f * crown) * Mathf.Lerp(.7f, 1.25f, Rand(i, 9, seed));
            float turn = h.Turn * (1f - .5f * crown), bow = (Rand(i, 10, seed) - .5f) * .26f;
            float level = 1f / Mathf.Sqrt(1f + climb * climb * .8f);
            var limb = new Limb
            {
                Id = i, At = at, Crown = crown, Length = length, Out = outward, Across = across,
                Roll = (Rand(i, 11, seed) - .5f) * 1.5f, Tone = Mathf.Lerp(.84f, 1f, Rand(i, 12, seed)),
                Radius = Mathf.Min(length * .021f + .006f, CedarTreeParts.Along(tree.Radii, Knot(at)) * .62f),
                Path = new Vector3[6], Field = i % 3 != 1,
                // firs load up evenly; sparser forms shed more. The crown's top and sheltered skirts hold a little less.
                Cover = Mathf.Clamp01(Rand(i, 13, seed) * Mathf.Lerp(.82f, 1.06f, h.Snowy) - .22f * Mathf.Max(0f, crown - .72f) - .10f * Mathf.Max(0f, .2f - crown)),
            };
            Vector3 root = CedarTreeParts.Along(tree.Trunk, Knot(at));
            for (int k = 0; k < limb.Path.Length; k++)
            {
                float s = k / (limb.Path.Length - 1f);
                float y = climb * s - sag * s * s + turn * s * s * s * s;
                limb.Path[k] = root + outward * (length * level * s) + across * (length * bow * s * s) + Vector3.up * (length * y);
            }
            tree.Limbs.Add(limb);
            Fork(limb, h, seed + 1000 + i * 17);
        }
        return grown[variant] = tree;
    }

    // Side shoots alternate along the limb, angled forward and shorter toward its end. Spruces also
    // drop short sprays below the limb. Pines keep the inner limb bare and fork toward the outside.
    private static void Fork(Limb limb, Habit h, int seed)
    {
        void Add(float on, Vector3 dir, float length, bool hanging, bool main, int id)
        {
            Vector3 start = CedarTreeParts.Along(limb.Path, on);
            var path = new Vector3[4];
            for (int k = 0; k < path.Length; k++)
            {
                float s = k / (path.Length - 1f);
                float y = hanging ? 0f : h.Tufted ? .16f * s * s : -.20f * s * s + .10f * s * s * s;
                path[k] = start + dir * (length * s) + Vector3.up * (length * y);
            }
            // the first hanging spray faces outward and screens the trunk; the second runs along the limb
            Vector3 across = id == 40 ? limb.Across : hanging ? CedarTreeParts.Tangent(limb.Path, on) : Vector3.Cross(Vector3.up, dir).normalized;
            across = Quaternion.AngleAxis((Rand(id, 21, seed) - .5f) * 50f, dir) * across;
            limb.Shoots.Add(new Shoot
            {
                Parent = limb, On = on, Length = length, Radius = Mathf.Max(.005f, limb.Radius * (1f - on) * .6f), Across = across, Path = path,
                Hanging = hanging, First = id == 40, Main = main, Tone = Mathf.Lerp(.86f, 1f, Rand(id, 22, seed)), Cover = Mathf.Clamp01(limb.Cover + (Rand(id, 23, seed) - .55f) * .5f),
            });
        }
        if (h.Tufted)
        {
            int forks = limb.Length > 2.2f ? 5 : limb.Length > 1.1f ? 4 : 2;
            for (int k = 0; k < forks; k++)
            {
                float on = Mathf.Lerp(.40f, .86f, (k + .6f * Rand(k, 1, seed)) / forks), side = (k & 1) == 0 ? 1f : -1f;
                Vector3 t = CedarTreeParts.Tangent(limb.Path, on);
                Vector3 dir = (t + limb.Across * side * Mathf.Lerp(.55f, 1f, Rand(k, 2, seed)) + Vector3.up * Mathf.Lerp(-.12f, .5f, Rand(k, 3, seed))).normalized;
                Add(on, dir, Mathf.Clamp(limb.Length * Mathf.Lerp(.46f, .34f, on) * Mathf.Lerp(.85f, 1.2f, Rand(k, 4, seed)), .32f, 1.7f), false, k < 3, k);
            }
            return;
        }
        if (limb.Length < .6f) return;
        int count = limb.Length > 1.8f ? 4 : limb.Length > 1.2f ? 3 : 2;
        for (int k = 0; k < count; k++)
        {
            float on = Mathf.Lerp(.24f, .78f, (k + .5f * Rand(k, 1, seed)) / count), side = (k & 1) == 0 ? 1f : -1f;
            Vector3 t = CedarTreeParts.Tangent(limb.Path, on);
            Vector3 dir = (t + limb.Across * side * Mathf.Lerp(.8f, 1.25f, Rand(k, 2, seed)) + Vector3.down * Mathf.Lerp(.05f, .32f, Rand(k, 3, seed))).normalized;
            Add(on, dir, limb.Length * Mathf.Lerp(.56f, .30f, on) * Mathf.Lerp(.85f, 1.15f, Rand(k, 4, seed)), false, false, k);
        }
        if (limb.Crown > .88f) return;
        int hangs = h.Hanging && limb.Crown < .8f ? 2 : 1;
        for (int k = 0; k < hangs; k++)
        {
            float on = k == 0 ? Mathf.Lerp(.08f, .22f, Rand(k, 5, seed)) : Mathf.Lerp(.52f, .82f, Rand(k, 5, seed));
            Vector3 t = CedarTreeParts.Tangent(limb.Path, on);
            Vector3 dir = (Vector3.down + t * (k == 0 ? .5f : .55f) + limb.Across * (Rand(k, 6, seed) - .5f) * .7f).normalized;
            Add(on, dir, k == 0 ? Mathf.Clamp(limb.Length * .45f + .28f, .45f, 1.25f) : Mathf.Clamp(limb.Length * (h.Hanging ? .42f : .34f), .32f, 1.15f), true, false, 40 + k);
        }
    }

    // Trunk knots are evenly spaced above the foot; this maps a height share onto them.
    private static float Knot(float t) => t < .035f ? 1f / 8f : (1f + 7f * (t - .035f) / .965f) / 8f;

    private static float CrownRadius(int variant, Form f, float crown)
    {
        float taper = Mathf.Pow(1f - crown, variant is 1 or 4 ? .56f : .78f);
        float baseShape = variant is 1 or 4 ? Mathf.Lerp(.73f, 1f, Mathf.Sin(crown * Mathf.PI)) : 1f;
        return f.Radius * taper * baseShape;
    }

    private static readonly Vector2 BarkSwatch = new Vector2(12.5f / 16f, .5f); // light neutral; vertex colour makes it bark

    private static Color Bark(int ring, int side, int seed, float light)
    {
        float r = Rand(ring * 7 + side, 31, seed);
        Color c = Color.Lerp(new Color(.46f, .37f, .32f), new Color(.70f, .55f, .47f), r) * light;
        c.a = 0f;
        return c;
    }

    /// <summary>One part of a form; see <see cref="TreeSet"/>. <paramref name="plain"/> leaves out the species colour.</summary>
    internal static TreeTemplate Build(int variant, TreeSet set, int level = 0, bool plain = false)
    {
        Form f = Forms[variant];
        Habit h = Habits[variant];
        int seed = 2100 + variant * 197;
        Tree tree = Skeleton(variant);
        var tpl = new TreeTemplate();
        Color needle = plain ? Color.white : h.Needle;

        void Trunk(int sides, int step)
        {
            var p = new List<Vector3>(); var r = new List<float>();
            for (int i = 0; i < tree.Trunk.Length; i++)
                if (i % step == 0 || i == tree.Trunk.Length - 1 || i == 1) { p.Add(tree.Trunk[i]); r.Add(tree.Radii[i]); }
            CedarTreeParts.Tube(tpl.Wood, p, r, sides, (i, k, o) => Bark(i, k, seed, .95f), BarkSwatch);
        }
        if (set == TreeSet.Far)
        {
            Trunk(3, 4);
            (float reach, float top) = CedarTreeParts.Extent(Build(variant, TreeSet.Mid).Green);
            CedarTreeParts.WholeTree(tpl.Green, Vector3.zero, top * 1.03f, reach * 2f, TreeSnow.Portrait(variant is 1 or 4 ? 2 : 1, level), variant * .6f, needle);
            return tpl;
        }

        Vector3 Axis(float y) => CedarTreeParts.Along(tree.Trunk, Knot(Mathf.Clamp01(y / f.Height)));
        Vector3 Soft(Vector3 p)
        {
            // normals of the whole crown rather than of each card, leaning up so shade stays green
            Vector3 away = p - Axis(p.y); away.y = 0f;
            float reach = Mathf.Clamp01(away.magnitude / (f.Radius * .55f));
            return (away.normalized * (.62f * reach) + Vector3.up * .8f).normalized;
        }
        Vector3 Snowy(Vector3 p) => (Soft(p) + Vector3.up * .7f).normalized;

        void Wood(IList<Vector3> path, float radius, int sides, float upTo, int points)
        {
            var p = new List<Vector3>(); var r = new List<float>();
            for (int i = 0; i < points; i++)
            {
                float s = upTo * i / (points - 1f);
                p.Add(CedarTreeParts.Along(path, s));
                r.Add(Mathf.Max(.003f, radius * Mathf.Pow(1f - s * .92f, .9f)));
            }
            CedarTreeParts.Tube(tpl.Wood, p, r, sides, (i, k, o) => Bark(i, k, seed + 5, .86f + .14f * Mathf.Clamp01(o.y + .5f)), BarkSwatch);
        }
        Color Shade(float tone, float depth, float crown)
        {
            // sheltered inside and low down, lighter at the tips
            Color c = needle * (tone * Mathf.Lerp(.64f, 1f, depth) * Mathf.Lerp(.88f, 1f, crown));
            c.a = 0f;
            return c;
        }
        Vector3[] Stretch(IList<Vector3> path, float from, float to, int rows)
        {
            var p = new Vector3[rows];
            for (int i = 0; i < rows; i++)
            {
                float s = Mathf.Lerp(from, to, i / (rows - 1f));
                p[i] = s <= 1f ? CedarTreeParts.Along(path, s)
                               : path[path.Count - 1] + CedarTreeParts.Tangent(path, 1f) * ((s - 1f) * Vector3.Distance(path[0], path[path.Count - 1]));
            }
            return p;
        }
        int cell = h.Tufted ? 5 : 4, pillow = h.Tufted ? 25 : 24;
        void Needles(Vector3[] spine, Vector3 across, float width, float fold, Color root, Color tip, int snow, bool raised = false)
        {
            CedarTreeParts.Spray(tpl.Green, spine, across, width, fold, TreeSnow.Cell(cell, snow), Soft, root, tip);
            if (raised && snow == 3) CedarTreeParts.Spray(tpl.Snow, spine, across, width, fold, pillow, Snowy, SnowShade, Color.white, .05f, width * .09f);
        }
        void ForkSpray(Limb limb, Shoot s, int rows)
        {
            Needles(Stretch(s.Path, 0f, 1f, rows), s.Across, s.Length * (h.Tufted ? 1.12f : s.First ? 1.15f : s.Hanging ? .95f : .88f), s.Hanging ? .3f : h.Tufted ? .4f : .6f,
                Shade(limb.Tone * s.Tone, .25f + .5f * s.On, limb.Crown), Shade(limb.Tone * s.Tone, s.Hanging ? .75f : 1f, limb.Crown), TreeSnow.State(level, s.Cover, s.Hanging ? 1 : 0));
        }

        if (set == TreeSet.CloseDetail)
        {
            foreach (Limb limb in tree.Limbs)
            {
                if (!h.Tufted && limb.Shoots.Count > 0) Wood(limb.Path, limb.Radius, 3, .86f, 4); // past its last fork
                foreach (Shoot s in limb.Shoots)
                {
                    if (!s.Hanging && s.Length > .4f) Wood(s.Path, s.Radius, 3, .55f, 2);
                    if (!s.Main && !(s.First && limb.Crown < .55f)) ForkSpray(limb, s, s.Hanging ? 2 : 3);
                }
            }
            return tpl;
        }

        if (set != TreeSet.CloseField) Trunk(set == TreeSet.Field ? 3 : 6, set == TreeSet.Field ? 2 : 1);
        foreach (Limb limb in tree.Limbs)
        {
            if (set == TreeSet.Field && !limb.Field) continue;
            if (set == TreeSet.CloseField && limb.Field)
            {
                // this limb is already there: add only the hanging spray that the simplified tier leaves out
                if (!h.Tufted && limb.Crown < .55f) foreach (Shoot s in limb.Shoots) if (s.First) ForkSpray(limb, s, 2);
                continue;
            }
            // the simplified tier draws two thirds of the limbs, each a little fuller
            float full = set == TreeSet.Field ? 1.32f : 1f;
            Vector3 across = Quaternion.AngleAxis(limb.Roll * Mathf.Rad2Deg * .6f, limb.Out) * limb.Across;
            int rows = limb.Length < .7f || set == TreeSet.Field && limb.Crown > .3f ? 2 : limb.Length < 2f || set == TreeSet.Field ? 3 : 4;
            if (h.Tufted)
            {
                Wood(limb.Path, limb.Radius, 3, .88f, set == TreeSet.Field ? 3 : 4);
                Vector3[] end = Stretch(limb.Path, .56f, 1.12f, 2);
                Needles(end, across, Mathf.Max(.5f, limb.Length * .52f) * h.Width * full, .35f, Shade(limb.Tone, .45f, limb.Crown), Shade(limb.Tone, 1f, limb.Crown), TreeSnow.State(level, limb.Cover), set == TreeSet.Mid);
                if (set != TreeSet.Field) Needles(end, Vector3.up, Mathf.Max(.45f, limb.Length * .42f) * h.Width, .2f, Shade(limb.Tone * .9f, .35f, limb.Crown), Shade(limb.Tone * .94f, .9f, limb.Crown), TreeSnow.State(level, limb.Cover, 1));
                foreach (Shoot s in limb.Shoots) if (s.Main) ForkSpray(limb, s, 2);
                continue;
            }
            if (set != TreeSet.Field && limb.Crown < .34f) Wood(limb.Path, limb.Radius, 3, .5f, 2);
            Needles(Stretch(limb.Path, .02f, 1f, rows), across, limb.Length * h.Width * full * Mathf.Lerp(1f, .66f, limb.Crown), .6f,
                Shade(limb.Tone, 0f, limb.Crown), Shade(limb.Tone, 1f, limb.Crown), TreeSnow.State(level, limb.Cover), set == TreeSet.Mid);
            // short sprays hang below the lower limbs, so the crown keeps its depth when seen side-on
            if (set != TreeSet.Field && limb.Crown < .55f) foreach (Shoot s in limb.Shoots) if (s.Hanging && s.First) ForkSpray(limb, s, 2);
        }
        if (set != TreeSet.CloseField)
        {
            // the living tip: two narrow sprays wrapped round the last of the trunk
            var tip = new[] { Axis(f.Height * .90f), Axis(f.Height * .955f), Axis(f.Height) + Vector3.up * f.Height * .012f };
            for (int k = 0; k < 2; k++)
                CedarTreeParts.Spray(tpl.Green, tip, k == 0 ? Vector3.right : Vector3.forward, f.Height * (h.Tufted ? .085f : .046f), .15f, TreeSnow.Cell(cell, Mathf.Max(0, level - 1)), Soft,
                    Shade(.95f, .7f, 1f), Shade(1f, 1f, 1f));
        }
        return tpl;
    }

    private static readonly Color SnowShade = new Color(.94f, .955f, .985f, 0f);

    // ------------------------------------------------------------ single trees (start screen still)
    /// <summary>Wood of one free-standing tree: 1 = trunk and main limbs, 2 = side shoots.</summary>
    internal static MeshBuilder Build(int variant, int detail) => Build(variant, detail <= 1 ? TreeSet.Mid : TreeSet.CloseDetail).Wood;

    /// <summary>All sprays of one free-standing tree; the snow fir carries more than the others.</summary>
    internal static MeshBuilder BuildSprays(int variant)
    {
        var all = new MeshBuilder();
        foreach (TreeSet set in new[] { TreeSet.Mid, TreeSet.CloseDetail })
        {
            TreeTemplate t = Build(variant, set, variant == 3 ? 2 : 1);
            all.Append(t.Green, Matrix4x4.identity);
            all.Append(t.Snow, Matrix4x4.identity);
        }
        return all;
    }
}
