using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Continuous antialiased polylines for the planning map. All strokes of a frame go into one reused
/// mesh in GUI pixels (y down): joined segments, constant width, a feathered edge and round ends, so
/// there are no seams between trail samples and nothing crawls at rest. The mesh is rebuilt only when
/// the caller's key changes (camera, window or plan).
/// </summary>
internal sealed class RouteStroke
{
    private readonly List<Vector3> vertices = new List<Vector3>();
    private readonly List<Color32> colors = new List<Color32>();
    private readonly List<int> triangles = new List<int>();
    private readonly List<Vector2> work = new List<Vector2>(), smooth = new List<Vector2>();
    private Mesh mesh;
    private static Material material;
    private static readonly int PixelsId = Shader.PropertyToID("_StrokePixels");

    public int Rebuilds { get; private set; }

    public void Clear()
    {
        vertices.Clear();
        colors.Clear();
        triangles.Clear();
    }

    /// <summary>Adds a dark-edged stroke along the points (pixels).</summary>
    public void AddRoute(List<Vector2> points, Color color, float width, float edge, Color edgeColor)
    {
        if (points.Count < 2) return;
        Add(points, edgeColor, width + 2f * edge);
        Add(points, color, width);
    }

    public void Add(List<Vector2> points, Color color, float width)
    {
        if (points.Count < 2) return;
        const float feather = 1f;
        float half = Mathf.Max(.5f, width * .5f - feather * .5f);
        Color32 solid = color, clear = solid;
        clear.a = 0;
        int count = points.Count, start = vertices.Count;
        for (int i = 0; i < count; i++)
        {
            Vector2 before = i > 0 ? (points[i] - points[i - 1]).normalized : (points[1] - points[0]).normalized;
            Vector2 after = i < count - 1 ? (points[i + 1] - points[i]).normalized : before;
            Vector2 tangent = before + after;
            tangent = tangent.sqrMagnitude > 1e-4f ? tangent.normalized : after;
            Vector2 normal = new Vector2(-tangent.y, tangent.x);
            // mitred join, limited so a sharp bend stays a bend instead of a spike
            float miter = 1f / Mathf.Max(.6f, Mathf.Abs(Vector2.Dot(normal, new Vector2(-after.y, after.x))));
            Vector2 inner = normal * (half * miter), outer = normal * ((half + feather) * miter);
            Vertex(points[i] - outer, clear);
            Vertex(points[i] - inner, solid);
            Vertex(points[i] + inner, solid);
            Vertex(points[i] + outer, clear);
            if (i == 0) continue;
            int a = start + (i - 1) * 4, b = start + i * 4;
            for (int k = 0; k < 3; k++) Quad(a + k, a + k + 1, b + k + 1, b + k);
        }
        Cap(points[0], points[0] - points[1], half, feather, solid, clear);
        Cap(points[count - 1], points[count - 1] - points[count - 2], half, feather, solid, clear);
    }

    public void AddLine(Vector2 a, Vector2 b, Color color, float width)
    {
        line.Clear();
        line.Add(a);
        line.Add(b);
        Add(line, color, width);
    }

    private readonly List<Vector2> line = new List<Vector2>();

    /// <summary>A closed outline through the points, joined without a seam.</summary>
    public void AddLoop(List<Vector2> points, Color color, float width)
    {
        if (points.Count < 3) return;
        line.Clear();
        line.AddRange(points);
        line.Add(points[0]);
        line.Add(points[1]);
        Add(line, color, width);
    }

    /// <summary>A flat convex polygon (at least three corners, in order).</summary>
    public void AddPolygon(List<Vector2> corners, Color color)
    {
        int first = vertices.Count;
        Color32 c = color;
        foreach (Vector2 corner in corners) Vertex(corner, c);
        for (int i = 2; i < corners.Count; i++) { triangles.Add(first); triangles.Add(first + i - 1); triangles.Add(first + i); }
    }

    /// <summary>Covers everything outside the binocular picture; only the outer edge is softened, over 1.5 pixels.</summary>
    public void AddMask(CLSR.Presentation.BinocularSight sight, Color color)
    {
        const int steps = 180; // a multiple of four, so both notches fall exactly on a vertex
        Color32 solid = color, clear = solid;
        clear.a = 0;
        float cx = sight.Width * .5f, cy = sight.CenterY, far = 2f * (sight.Width + sight.Height);
        int start = vertices.Count;
        for (int i = 0; i <= steps; i++)
        {
            float a = i * 2f * Mathf.PI / steps, edge = sight.EdgeAt(a);
            var d = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
            Vertex(new Vector2(cx, cy) + d * (edge - 1.5f), clear);
            Vertex(new Vector2(cx, cy) + d * edge, solid);
            Vertex(new Vector2(cx, cy) + d * far, solid);
            if (i == 0) continue;
            int p = start + (i - 1) * 3, q = p + 3;
            Quad(p, p + 1, q + 1, q);
            Quad(p + 1, p + 2, q + 2, q + 1);
        }
    }

    private void Cap(Vector2 centre, Vector2 direction, float half, float feather, Color32 solid, Color32 clear)
    {
        const int steps = 8;
        float angle = Mathf.Atan2(direction.y, direction.x) - Mathf.PI * .5f;
        int middle = vertices.Count;
        Vertex(centre, solid);
        for (int i = 0; i <= steps; i++)
        {
            float a = angle + Mathf.PI * i / steps;
            var d = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
            Vertex(centre + d * half, solid);
            Vertex(centre + d * (half + feather), clear);
            if (i == 0) continue;
            int p = middle + 1 + (i - 1) * 2, q = p + 2;
            triangles.Add(middle); triangles.Add(p); triangles.Add(q);
            Quad(p, p + 1, q + 1, q);
        }
    }

    private void Vertex(Vector2 p, Color32 c)
    {
        vertices.Add(new Vector3(p.x, p.y, 0f));
        colors.Add(c);
    }

    private void Quad(int a, int b, int c, int d)
    {
        triangles.Add(a); triangles.Add(b); triangles.Add(c);
        triangles.Add(a); triangles.Add(c); triangles.Add(d);
    }

    /// <summary>
    /// Projected trail samples to a clean centreline: samples closer than a couple of pixels merge,
    /// tiny wobbles are dropped, then one corner-cutting pass rounds the bends. Both ends stay exact.
    /// </summary>
    public void Clean(List<Vector2> points, float tolerance)
    {
        if (points.Count < 3) return;
        work.Clear();
        Simplify(points, 0, points.Count - 1, tolerance);
        work.Add(points[points.Count - 1]);
        smooth.Clear();
        smooth.Add(work[0]);
        for (int i = 1; i < work.Count - 1; i++)
        {
            Vector2 p = work[i];
            smooth.Add(Vector2.Lerp(p, work[i - 1], .25f));
            smooth.Add(p * .5f + (work[i - 1] + work[i + 1]) * .125f + p * .25f);
            smooth.Add(Vector2.Lerp(p, work[i + 1], .25f));
        }
        smooth.Add(work[work.Count - 1]);
        points.Clear();
        foreach (Vector2 p in smooth)
            if (points.Count == 0 || (p - points[points.Count - 1]).sqrMagnitude > .25f) points.Add(p);
        if (points.Count == 1) points.Add(smooth[smooth.Count - 1]);
    }

    private void Simplify(List<Vector2> p, int first, int last, float tolerance)
    {
        float worst = 0f;
        int at = -1;
        Vector2 a = p[first], d = p[last] - a;
        float length = d.magnitude;
        for (int i = first + 1; i < last; i++)
        {
            Vector2 v = p[i] - a;
            float off = length > 1e-3f ? Mathf.Abs(d.x * v.y - d.y * v.x) / length : v.magnitude;
            if (off > worst) { worst = off; at = i; }
        }
        if (worst > tolerance && at > 0)
        {
            Simplify(p, first, at, tolerance);
            Simplify(p, at, last, tolerance);
        }
        else work.Add(a);
    }

    /// <summary>Uploads the strokes added since <see cref="Clear"/>.</summary>
    public void Upload()
    {
        if (mesh == null)
        {
            mesh = new Mesh { name = "Route strokes", hideFlags = HideFlags.HideAndDontSave };
            mesh.MarkDynamic();
        }
        mesh.Clear();
        mesh.indexFormat = vertices.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
        mesh.SetVertices(vertices);
        mesh.SetColors(colors);
        mesh.SetTriangles(triangles, 0, false);
        Rebuilds++;
    }

    /// <summary>Draws the uploaded strokes now (call from a Repaint event).</summary>
    public void Draw()
    {
        if (mesh == null || mesh.vertexCount == 0) return;
        if (material == null)
        {
            Shader shader = Resources.Load<Shader>("CLSRShaders/RouteStroke");
            if (shader == null) { Debug.LogError("Missing CLSRShaders/RouteStroke."); return; }
            material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        }
        // the shader takes its own pixel matrix, so the draw does not depend on the GUI pass's matrix state
        var pixels = Matrix4x4.Ortho(0f, Screen.width, Screen.height, 0f, -1f, 1f);
        material.SetMatrix(PixelsId, GL.GetGPUProjectionMatrix(pixels, RenderTexture.active != null));
        material.SetPass(0);
        Graphics.DrawMeshNow(mesh, Matrix4x4.identity);
    }

    public void Dispose()
    {
        if (mesh != null) Object.Destroy(mesh);
        mesh = null;
    }
}
