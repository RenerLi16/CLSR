using System.Collections.Generic;
using UnityEngine;

// Practice valley: the same terrain functions as Cedar Valley (river, ridge, scarp, relief, snow
// and woodland fields) with the large landforms moved apart, so the small training graph sits on
// an open, gently rolling floor. It has its own trails and no crossings. Nothing here changes
// what Build produces for the scored map.
internal sealed partial class CedarModel
{
    private Vector2 riverShift;
    private List<(string from, string to, string name)> links;

    private static Vector2[] Shifted(Vector2[] points, Vector2 by)
    {
        if (by == Vector2.zero) return points;
        var moved = new Vector2[points.Length];
        for (int i = 0; i < points.Length; i++) moved[i] = points[i] + by;
        return moved;
    }

    public static CedarModel Practice(Dictionary<string, Vector2> nodes, List<(string from, string to, string name)> trails)
    {
        var m = new CedarModel { links = trails };
        m.Build(nodes);
        return m;
    }

    private void BuildPractice()
    {
        riverShift = new Vector2(82f, 0f);
        BuildRiver();
        var ridge = new Vector2(-62f, 0f);
        var scarp = new Vector2(98f, 0f);
        RidgeMain = Polyline.Smooth(Shifted(RidgeMainCtrl, ridge), 1f);
        RidgeSpur = Polyline.Smooth(Shifted(RidgeSpurCtrl, ridge), 1f);
        Escarp = Polyline.Smooth(Shifted(EscarpCtrl, scarp), 1f);
        // a few low rock knolls give the training area its own landmarks
        Knobs.Add(new Knob(-14f, 6f, 4.5f, 6.5f));
        Knobs.Add(new Knob(62f, -34f, 5f, 7f));
        Knobs.Add(new Knob(-44f, 58f, 6f, 8f));
        Knobs.Add(new Knob(44f, 62f, 5.5f, 7f));
        Meadows.Add(new Vector4(0f, -14f, 16f, 11f));
        Meadows.Add(new Vector4(-34f, 2f, 9f, 8f));
        Meadows.Add(new Vector4(40f, 8f, 10f, 8f));
        BuildNatural();
        foreach (var (from, to, name) in links)
        {
            // gentle S-curves between the original graph positions
            Vector2 a = Nodes[from], b = Nodes[to], d = (b - a).normalized, n = new Vector2(d.y, -d.x);
            float bend = Mathf.Min(4.2f, Vector2.Distance(a, b) * .075f) * (CedarNoise.Rand(name.Length, name[name.Length - 1], 77) < .5f ? -1f : 1f);
            AddTrail(from, to, new List<Vector2> { a, Vector2.Lerp(a, b, .28f) + n * bend, Vector2.Lerp(a, b, .52f) - n * bend * .25f, Vector2.Lerp(a, b, .76f) - n * bend, b });
            Trails[Trails.Count - 1].Name = name;
        }
        GradeTrails();
        CarveTrails();
        var carved = (float[])Ground.Clone();
        SculptTerrain(TrailDist);
        BuildPaint();
        // small groups of trees rather than a closed forest on the training floor
        for (int id = 0; id < Forest.Length; id++)
        {
            var p = new Vector2(GX(id % NX), GZ(id / NX));
            float floor = 1f - S01((Mathf.Max(Mathf.Abs(p.x) - 74f, Mathf.Max(-66f - p.y, p.y - 72f)) + 4f) / 22f);
            float group = S01((CedarNoise.Fbm(p.x / 21f, p.y / 21f, 1907, 2) - .5f) / .12f);
            Forest[id] *= Mathf.Lerp(1f, .85f * group, floor);
        }
        Refine(carved);
    }
}
