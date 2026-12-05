using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Generates a random road (Catmull-Rom spline -> evenly spaced samples -> flat ribbon mesh)
/// and answers "where am I on the road?" queries for the agent.
/// Pure math: no physics, no colliders, no PathCreator dependency.
/// All points are in this object's local space.
/// </summary>
[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
public class RoadBuilder : MonoBehaviour
{
    [Header("Shape (lerped by difficulty 0 = easy .. 1 = hard)")]
    [Tooltip("Straight run at the start so the car can get moving.")]
    public float leadIn = 12f;
    [Tooltip("Random length of each segment between control points (metres).")]
    public Vector2 segmentLength = new Vector2(18f, 30f);
    public int minSegments = 3;
    public int maxSegments = 12;
    [Tooltip("Max heading change per control point at difficulty 1 (degrees).")]
    public float maxTurnPerNode = 50f;
    [Tooltip("Heading is clamped to +/- this, so the road always moves forward (+Z) and can never cross itself.")]
    public float maxHeading = 80f;
    [Tooltip("Max height change per control point at difficulty 1 (metres).")]
    public float maxHillStep = 2.5f;
    [Tooltip("Full road width range at difficulty 0.")]
    public Vector2 widthEasy = new Vector2(9f, 11f);
    [Tooltip("Full road width range at difficulty 1.")]
    public Vector2 widthHard = new Vector2(5.5f, 7f);
    [Tooltip("Straight run after the finish line.")]
    public float runOut = 15f;

    [Header("Mesh")]
    [Tooltip("Distance between samples along the road (metres).")]
    public float spacing = 0.5f;
    [Tooltip("How many metres of road one texture tile covers lengthwise.")]
    public float uvMetresPerTile = 8f;

    [Header("Optional")]
    [Tooltip("Moved to the finish line each time a road is generated.")]
    public Transform finishMarker;

    public float HalfWidth { get; private set; }
    public float Length { get; private set; }
    public float FinishDistance { get; private set; }
    public int Count => points.Count;
    public float Spacing => spacing;

    readonly List<Vector3> points = new List<Vector3>();
    readonly List<Vector3> tangents = new List<Vector3>();
    readonly List<Vector3> control = new List<Vector3>();
    readonly List<Vector3> dense = new List<Vector3>();
    Mesh mesh;

    public void Generate(float difficulty)
    {
        difficulty = Mathf.Clamp01(difficulty);
        BuildControlPoints(difficulty);
        BuildSamples();

        Vector2 w = Vector2.Lerp(widthEasy, widthHard, difficulty);
        HalfWidth = Random.Range(w.x, w.y) * 0.5f;
        FinishDistance = Mathf.Max(spacing, Length - runOut * 0.6f);

        BuildMesh();

        if (finishMarker != null)
        {
            Vector3 t = TangentAt(FinishDistance);
            finishMarker.SetPositionAndRotation(
                transform.TransformPoint(PointAt(FinishDistance)),
                transform.rotation * Quaternion.LookRotation(new Vector3(t.x, 0f, t.z)));
        }
    }

    void BuildControlPoints(float difficulty)
    {
        control.Clear();
        Vector3 p = Vector3.zero;
        float heading = 0f;
        control.Add(p);
        p += Vector3.forward * leadIn;
        control.Add(p);

        int segments = Mathf.RoundToInt(Mathf.Lerp(minSegments, maxSegments, difficulty));
        float turn = maxTurnPerNode * difficulty;
        float hill = maxHillStep * difficulty;

        for (int i = 0; i < segments; i++)
        {
            heading = Mathf.Clamp(heading + Random.Range(-turn, turn), -maxHeading, maxHeading);
            Vector3 dir = Quaternion.Euler(0f, heading, 0f) * Vector3.forward;
            p += dir * Random.Range(segmentLength.x, segmentLength.y);
            p.y += Random.Range(-hill, hill);
            control.Add(p);
        }

        p += Quaternion.Euler(0f, heading, 0f) * Vector3.forward * runOut;
        control.Add(p);
    }

    void BuildSamples()
    {
        // 1. Dense Catmull-Rom points through the control points.
        dense.Clear();
        int n = control.Count;
        for (int i = 0; i < n - 1; i++)
        {
            Vector3 p0 = i == 0 ? 2f * control[0] - control[1] : control[i - 1];
            Vector3 p1 = control[i];
            Vector3 p2 = control[i + 1];
            Vector3 p3 = i + 2 < n ? control[i + 2] : 2f * control[n - 1] - control[n - 2];
            int steps = Mathf.Max(4, Mathf.CeilToInt(Vector3.Distance(p1, p2) / (spacing * 0.25f)));
            for (int s = 0; s < steps; s++)
                dense.Add(CatmullRom(p0, p1, p2, p3, s / (float)steps));
        }
        dense.Add(control[n - 1]);

        // 2. Resample at even spacing so index * spacing == distance along the road.
        points.Clear();
        points.Add(dense[0]);
        float travelled = 0f;
        float next = spacing;
        for (int i = 1; i < dense.Count; i++)
        {
            float d = Vector3.Distance(dense[i - 1], dense[i]);
            if (d <= 0f) continue;
            while (travelled + d >= next)
            {
                points.Add(Vector3.Lerp(dense[i - 1], dense[i], (next - travelled) / d));
                next += spacing;
            }
            travelled += d;
        }
        Length = (points.Count - 1) * spacing;

        tangents.Clear();
        for (int i = 0; i < points.Count; i++)
        {
            Vector3 a = points[Mathf.Max(0, i - 1)];
            Vector3 b = points[Mathf.Min(points.Count - 1, i + 1)];
            tangents.Add((b - a).normalized);
        }
    }

    static Vector3 CatmullRom(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
    {
        float t2 = t * t, t3 = t2 * t;
        return 0.5f * (2f * p1 + (p2 - p0) * t + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 + (3f * p1 - p0 - 3f * p2 + p3) * t3);
    }

    void BuildMesh()
    {
        if (mesh == null)
        {
            mesh = new Mesh { name = "Road" };
            mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            GetComponent<MeshFilter>().sharedMesh = mesh;
        }
        mesh.Clear();

        int count = points.Count;
        var verts = new Vector3[count * 2];
        var uvs = new Vector2[count * 2];
        var tris = new int[(count - 1) * 6];

        for (int i = 0; i < count; i++)
        {
            Vector3 right = RightOf(tangents[i]);
            verts[i * 2] = points[i] - right * HalfWidth;
            verts[i * 2 + 1] = points[i] + right * HalfWidth;
            float v = i * spacing / uvMetresPerTile;
            uvs[i * 2] = new Vector2(0f, v);
            uvs[i * 2 + 1] = new Vector2(1f, v);
        }

        for (int i = 0; i < count - 1; i++)
        {
            int l0 = i * 2, r0 = l0 + 1, l1 = l0 + 2, r1 = l0 + 3;
            int k = i * 6;
            tris[k] = l0; tris[k + 1] = l1; tris[k + 2] = r0;
            tris[k + 3] = r0; tris[k + 4] = l1; tris[k + 5] = r1;
        }

        mesh.vertices = verts;
        mesh.uv = uvs;
        mesh.triangles = tris;
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
    }

    // ---------- Queries (local space) ----------

    /// <summary>Flat (XZ) right-hand direction for a tangent.</summary>
    public static Vector3 RightOf(Vector3 tangent)
    {
        Vector3 f = new Vector3(tangent.x, 0f, tangent.z).normalized;
        return new Vector3(f.z, 0f, -f.x);
    }

    public Vector3 Point(int i) => points[Mathf.Clamp(i, 0, points.Count - 1)];
    public Vector3 Tangent(int i) => tangents[Mathf.Clamp(i, 0, tangents.Count - 1)];

    public Vector3 PointAt(float distance)
    {
        float f = Mathf.Clamp(distance / spacing, 0f, points.Count - 1);
        int i = Mathf.Min((int)f, points.Count - 2);
        return Vector3.Lerp(points[i], points[i + 1], f - i);
    }

    public Vector3 TangentAt(float distance)
    {
        int i = Mathf.RoundToInt(Mathf.Clamp(distance / spacing, 0f, points.Count - 1));
        return tangents[i];
    }

    /// <summary>Closest sample in XZ, searched only near the last known index so it never jumps across a bend.</summary>
    public int ClosestIndex(Vector3 localPos, int hint, int window = 40)
    {
        int lo = Mathf.Max(0, hint - window);
        int hi = Mathf.Min(points.Count - 1, hint + window);
        int best = hint;
        float bestSqr = float.MaxValue;
        for (int i = lo; i <= hi; i++)
        {
            float dx = points[i].x - localPos.x, dz = points[i].z - localPos.z;
            float sqr = dx * dx + dz * dz;
            if (sqr < bestSqr) { bestSqr = sqr; best = i; }
        }
        return best;
    }
}
