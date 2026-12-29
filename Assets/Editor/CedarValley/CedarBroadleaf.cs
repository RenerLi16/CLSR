using System;
using System.Collections.Generic;
using UnityEngine;

// Oak, birch, maple, alder and the other broadleaf trees: forked wood carrying irregular clusters
// of muted green leaves, with the branching visible inside. Forms and habits come from
// CedarDeciduous.Forms (which placement also reads). One seeded skeleton per form serves the wood,
// leaves, snow and every tier. Forks start inside their parent: trunk limbs and leaders grow from
// the trunk's real, bent centre line, and a single-leader trunk runs on to a slender tip.
internal static class CedarBroadleaf
{
    private sealed class Branch
    {
        public int Id, Depth;            // 0 trunk, 1 limb or leader, 2 lateral
        public Vector3[] Path;
        public float[] Radii;
        public float Length;
    }

    private struct Cluster
    {
        public Branch On;
        public float From, Length, Width, Roll, Tone;
        public bool Inner;               // second spray on a lateral: trailside and close zoom only
        public float Cover;              // seeded place in the tree's order of snow cover
        public bool Spare;               // Spare: left out of the simplified tier, added back at close zoom
        public int Id;
    }

    private sealed class Tree
    {
        public readonly List<Branch> Branches = new List<Branch>();
        public readonly List<Cluster> Clusters = new List<Cluster>();
        public Vector3 Centre;
        public float Reach, Bottom, Top;
    }

    // leaf colour, leaf cell (0 broad, 1 small) and share of clusters that hold snow
    private static readonly (Color leaf, int cell, float snowy)[] Looks =
    {
        (new Color(.89f, .94f, .84f), 0, .78f), // oak: moss
        (new Color(.95f, .98f, .88f), 1, .72f),   // birch: light
        (new Color(.84f, .93f, .86f), 0, .78f), // maple
        (new Color(.93f, .97f, .87f), 1, .70f),   // young
        (new Color(.88f, .90f, .80f), 0, .78f), // broken, old: duller
        (new Color(.82f, .92f, .87f), 1, .74f), // alder: cooler
    };
    internal static int Trees => Looks.Length;

    private static readonly Dictionary<int, Tree> grown = new Dictionary<int, Tree>();
    private static float Rand(int a, int b, int seed) => CedarNoise.Rand(a, b, seed);

    private static Vector3 Perp(Vector3 d) => Vector3.Cross(d, Mathf.Abs(d.y) < .95f ? Vector3.up : Vector3.right).normalized;

    private static Tree Grow(int variant)
    {
        if (grown.TryGetValue(variant, out Tree done)) return done;
        CedarDeciduous.Form f = CedarDeciduous.Forms[variant];
        int seed = 3100 + variant * 211, counter = 0;
        var tree = new Tree();
        float crownR = f.CrownRadius * f.Height;
        Vector3 leanDir = new Vector3(Mathf.Cos(variant * 1.7f), 0f, Mathf.Sin(variant * 1.7f));
        float snowy = Looks[variant].snowy;

        void Leaves(Branch b, float from, float length, float width, bool inner, int salt)
        {
            tree.Clusters.Add(new Cluster
            {
                On = b, From = from, Length = length, Width = width, Inner = inner, Id = b.Id * 4 + salt,
                Roll = Rand(b.Id, 31, seed) * 180f + salt * 84f, Tone = Mathf.Lerp(.80f, 1f, Rand(b.Id, 33 + salt, seed)),
                Cover = Rand(b.Id, 37 + salt, seed) * Mathf.Lerp(.80f, 1.04f, snowy), Spare = b.Depth == 2 && b.Id % 3 == 0,
            });
        }

        Branch Limb(Vector3 start, Vector3 dir, float length, float radius, float endRadius, int depth, float lateralLen, int boughs = 0, int each = 0)
        {
            int segs = depth == 0 ? 5 : depth == 1 ? 3 : 2;
            var b = new Branch { Id = counter++, Depth = depth, Path = new Vector3[segs + 1], Radii = new float[segs + 1], Length = length };
            Vector3 d = dir.normalized;
            b.Path[0] = start; b.Radii[0] = radius;
            for (int s = 0; s < segs; s++)
            {
                Vector3 jitter = new Vector3(Rand(b.Id, s, seed) - .5f, (Rand(b.Id, s + 9, seed) - .5f) * .4f, Rand(b.Id, s + 19, seed) - .5f);
                d = (d + jitter * (depth == 0 ? .11f : .32f)).normalized;
                if (depth >= 2) d = (d + Vector3.down * .12f).normalized;
                if (depth == 1) d = (d + Vector3.up * .06f).normalized;
                b.Path[s + 1] = b.Path[s] + d * length / segs;
                b.Radii[s + 1] = Mathf.Lerp(radius, endRadius, Mathf.Pow((s + 1f) / segs, .8f));
            }
            tree.Branches.Add(b);
            if (depth == 1)
            {
                int lat = each > 0 ? each : Mathf.Max(1, Mathf.RoundToInt(f.Laterals / (float)(segs - 1) * (boughs > 1 ? .8f : 1f)));
                for (int s = 1; s < segs; s++)
                for (int k = 0; k < lat; k++)
                {
                    int lid = counter++;
                    float t = (k + Rand(lid, 1, seed)) / lat, on = (s + t) / segs;
                    Vector3 along = CedarTreeParts.Tangent(b.Path, on);
                    Vector3 side = Quaternion.AngleAxis(lid * 137.508f, along) * Perp(along);
                    if (f.Asymmetry > 0f && Vector3.Dot(side, leanDir) < -.2f && Rand(lid, 2, seed) < f.Asymmetry) continue;
                    float ang = f.LateralAngle * Mathf.Lerp(.75f, 1.2f, Rand(lid, 3, seed)) * Mathf.Deg2Rad;
                    float len = lateralLen * Mathf.Lerp(.7f, 1.15f, Rand(lid, 4, seed)) * Mathf.Lerp(1f, .6f, on);
                    float r = CedarTreeParts.Along(b.Radii, on);
                    Limb(CedarTreeParts.Along(b.Path, on), along * Mathf.Cos(ang) + side * Mathf.Sin(ang), len, Mathf.Max(.012f, r * .55f), .005f, 2, 0f);
                }
                // the big leaders fork again: these boughs round out the crown between them
                for (int k = 0; k < boughs; k++)
                {
                    int lid = counter++;
                    float on = Mathf.Lerp(.30f, .78f, (k + .5f * Rand(lid, 1, seed)) / boughs);
                    Vector3 along = CedarTreeParts.Tangent(b.Path, on);
                    Vector3 side = Quaternion.AngleAxis(k * 180f + Rand(lid, 2, seed) * 110f, along) * Perp(along);
                    if (f.Asymmetry > 0f && Vector3.Dot(side, leanDir) < -.2f) side = -side;
                    float ang = Mathf.Lerp(38f, 62f, Rand(lid, 3, seed)) * Mathf.Deg2Rad, r = CedarTreeParts.Along(b.Radii, on);
                    Limb(CedarTreeParts.Along(b.Path, on), along * Mathf.Cos(ang) + side * Mathf.Sin(ang), length * Mathf.Lerp(.62f, .36f, on), r * .6f, .01f, 1, lateralLen * .9f, 0, 2);
                }
                Leaves(b, .62f, Mathf.Max(lateralLen * .95f, length * .42f), Mathf.Max(lateralLen * 1.0f, length * .40f), false, 0);
                Leaves(b, .34f, lateralLen * .85f, lateralLen * .95f, true, 1);
            }
            else if (depth == 2)
            {
                Leaves(b, .06f, length * 1.24f, length * 1.30f, false, 0);
                Leaves(b, .30f, length * 1.02f, length * 1.12f, true, 1);
            }
            return b;
        }

        for (int stem = 0; stem < f.Stems; stem++)
        {
            float sa = stem * 2.39996f + Rand(stem, 1, seed);
            Vector3 baseOff = f.Stems > 1 ? new Vector3(Mathf.Cos(sa), 0f, Mathf.Sin(sa)) * f.Height * .03f : Vector3.zero;
            Vector3 stemDir = (Vector3.up + leanDir * f.Lean + baseOff.normalized * (f.Stems > 1 ? .22f : 0f)).normalized;
            float h = f.Height * (f.Stems > 1 ? Mathf.Lerp(.72f, 1f, Rand(stem, 2, seed)) : 1f);
            float trunkR = f.TrunkRadius * f.Height * (f.Stems > 1 ? .7f : 1f);
            bool single = f.Leaders == 1;
            Branch trunk = Limb(baseOff - Vector3.up * .3f, stemDir, h * (single ? .97f : f.SplitAt) + .3f, trunkR, single ? .012f : trunkR * .66f, 0, 0f);
            trunk.Radii[0] *= 1.28f; // slight flare where it enters the snow
            if (single) Leaves(trunk, .86f, crownR * .62f, crownR * .55f, false, 0);
            for (int k = 0; k < f.TrunkLaterals; k++)
            {
                int lid = counter++;
                float t = Mathf.Lerp(single ? .32f : .66f, .98f, (k + Rand(lid, 1, seed) * .6f) / Mathf.Max(1, f.TrunkLaterals));
                float spin = lid * 2.39996f;
                Vector3 side = new Vector3(Mathf.Cos(spin), 0f, Mathf.Sin(spin));
                if (f.Asymmetry > 0f && Vector3.Dot(side, leanDir) < -.2f && Rand(lid, 2, seed) < f.Asymmetry) continue;
                float up = Mathf.Lerp(.5f, 1.4f, t) * (single ? 1f : .7f);
                float len = crownR * Mathf.Lerp(1.1f, .45f, t) * Mathf.Lerp(.8f, 1.15f, Rand(lid, 3, seed));
                float at = single ? t * f.SplitAt : t, r = CedarTreeParts.Along(trunk.Radii, at);
                Limb(CedarTreeParts.Along(trunk.Path, at), (side + Vector3.up * up).normalized, len, r * Mathf.Lerp(.5f, .6f, t), .012f, 1, crownR * .42f);
            }
            if (single) continue;
            Vector3 end = trunk.Path[trunk.Path.Length - 1], into = CedarTreeParts.Tangent(trunk.Path, 1f);
            float endR = trunk.Radii[trunk.Radii.Length - 1];
            for (int l = 0; l < f.Leaders; l++)
            {
                int lid = counter++;
                float spin = l * Mathf.PI * 2f / f.Leaders + Rand(lid, 1, seed) * .7f;
                Vector3 side = new Vector3(Mathf.Cos(spin), 0f, Mathf.Sin(spin));
                if (f.Asymmetry > 0f && Vector3.Dot(side, leanDir) < -.3f) side = (side + leanDir).normalized;
                float ang = f.LeaderAngle * Mathf.Lerp(.75f, 1.0f, Rand(lid, 2, seed)) * Mathf.Deg2Rad * (l == 0 && f.Leaders > 2 ? .4f : 1f); // one stays upright and fills the middle
                Vector3 ld = (stemDir * Mathf.Cos(ang) + side * Mathf.Sin(ang)).normalized;
                float len = (h - h * f.SplitAt) / Mathf.Max(.4f, ld.y) * Mathf.Lerp(.82f, 1.02f, Rand(lid, 3, seed));
                // begin below the end of the trunk, inside it, so the fork has no open rim
                Limb(end - into * endR * 1.6f, ld, len, endR * .84f, trunkR * .07f, 1, crownR * .55f, f.Stems > 1 || variant == 3 ? 1 : 2);
            }
        }

        Vector3 sum = Vector3.zero; int n = 0;
        tree.Bottom = float.MaxValue;
        foreach (Cluster c in tree.Clusters)
        {
            Vector3 m = CedarTreeParts.Along(c.On.Path, c.From) + CedarTreeParts.Tangent(c.On.Path, 1f) * c.Length * .5f;
            sum += m; n++;
            tree.Bottom = Mathf.Min(tree.Bottom, m.y);
            tree.Top = Mathf.Max(tree.Top, m.y + c.Length * .5f);
        }
        tree.Centre = sum / Mathf.Max(1, n);
        foreach (Cluster c in tree.Clusters)
        {
            Vector3 m = CedarTreeParts.Along(c.On.Path, 1f) - tree.Centre; m.y = 0f;
            tree.Reach = Mathf.Max(tree.Reach, m.magnitude + c.Length * .3f);
        }
        return grown[variant] = tree;
    }

    internal static TreeTemplate Build(int variant, TreeSet set, int level = 0, bool plain = false)
    {
        Tree tree = Grow(variant);
        CedarDeciduous.Form f = CedarDeciduous.Forms[variant];
        int seed = 3100 + variant * 211;
        var tpl = new TreeTemplate();
        (Color leaf, int cell, float _) = Looks[variant];
        if (plain) leaf = Color.white;

        if (set == TreeSet.Far)
        {
            foreach (Branch b in tree.Branches)
                if (b.Depth == 0) CedarTreeParts.Tube(tpl.Wood, new[] { b.Path[0], b.Path[2], b.Path[5] }, new[] { b.Radii[0], b.Radii[2], b.Radii[5] }, 3, Bark, null);
            (float reach, float top) = CedarTreeParts.Extent(Build(variant, TreeSet.Mid).Green);
            CedarTreeParts.WholeTree(tpl.Green, Vector3.zero, top * 1.03f, reach * 2f, TreeSnow.Portrait(0, level), variant * .5f, leaf);
            return tpl;
        }

        float up = Mathf.Max(1f, tree.Top - tree.Centre.y);
        Vector3 Soft(Vector3 p)
        {
            Vector3 d = p - tree.Centre;
            d = new Vector3(d.x / tree.Reach, Mathf.Max(-.15f, d.y / up), d.z / tree.Reach);
            return (d * .8f + Vector3.up * .85f).normalized;
        }

        foreach (Branch b in tree.Branches)
        {
            bool main = b.Depth <= 1;
            if (set == TreeSet.CloseField || main == (set == TreeSet.CloseDetail)) continue;
            int sides = b.Depth == 0 ? (set == TreeSet.Field ? 4 : 7) : b.Depth == 1 ? (set == TreeSet.Field ? 3 : 4) : 3;
            if (set == TreeSet.Field && b.Depth == 1)
            {
                // the last third is the stem of the spray at the limb's end, on the same line
                CedarTreeParts.Tube(tpl.Wood, new[] { b.Path[0], b.Path[1], b.Path[2] }, new[] { b.Radii[0], b.Radii[1], b.Radii[2] }, sides, Bark, null);
                continue;
            }
            CedarTreeParts.Tube(tpl.Wood, b.Path, b.Radii, sides, Bark, null);
        }
        Color Bark(int ring, int side, Vector3 o)
        {
            // muted brown-grey, warmer on the ridges; alpha = where snow can rest (used by snowy trees only)
            Color c = Color.Lerp(new Color(.86f, .78f, .72f), new Color(1f, .95f, .88f), Rand(ring * 9 + side, 41, seed));
            c.a = .85f * Mathf.SmoothStep(0f, 1f, (o.y - .45f) / .45f);
            return c;
        }

        foreach (Cluster c in tree.Clusters)
        {
            if (set == TreeSet.CloseDetail) continue;
            if (set == TreeSet.CloseField ? !c.Inner : c.Inner) continue;
            if (set == TreeSet.Field && c.Spare) continue;
            Vector3 root = CedarTreeParts.Along(c.On.Path, c.From);
            Vector3 dir = (CedarTreeParts.Along(c.On.Path, 1f) - root).normalized;
            // follow the wood to its end, then arch over a little under the leaves' weight
            float own = Vector3.Distance(root, CedarTreeParts.Along(c.On.Path, 1f));
            var spine = new Vector3[set == TreeSet.Mid ? 3 : 2];
            for (int i = 0; i < spine.Length; i++)
            {
                float s = c.Length * i / (spine.Length - 1f);
                spine[i] = s <= own ? CedarTreeParts.Along(c.On.Path, Mathf.Lerp(c.From, 1f, s / own))
                                    : CedarTreeParts.Along(c.On.Path, 1f) + dir * (s - own) + Vector3.down * (s - own) * .22f;
            }
            Vector3 across = Quaternion.AngleAxis(c.Roll, dir) * Perp(dir);
            Vector3 far = spine[spine.Length - 1];
            float outward = Mathf.Clamp01(Vector3.Scale(far - tree.Centre, new Vector3(1f / tree.Reach, 1f / up, 1f / tree.Reach)).magnitude);
            float height = Mathf.Clamp01((far.y - tree.Bottom) / Mathf.Max(1f, tree.Top - tree.Bottom));
            Color a = leaf * (c.Tone * Mathf.Lerp(.58f, .8f, outward) * Mathf.Lerp(.86f, 1f, height)), z = leaf * (c.Tone * Mathf.Lerp(.74f, 1f, outward) * Mathf.Lerp(.88f, 1f, height));
            a.a = z.a = 0f;
            float full = set == TreeSet.Field ? c.Width * 1.24f : c.Width;
            // snow lies on sprays that are flat enough to hold it; steep and low ones carry a step or two less
            Vector3 top = Vector3.Cross(dir, across);
            int less = (Mathf.Abs(top.y) < .35f ? 1 : 0) + (height < .12f ? 1 : 0);
            CedarTreeParts.Spray(tpl.Green, spine, across, full, .5f, TreeSnow.Cell(cell, TreeSnow.State(level, c.Cover, less)), Soft, a, z);
        }
        return tpl;
    }
}
