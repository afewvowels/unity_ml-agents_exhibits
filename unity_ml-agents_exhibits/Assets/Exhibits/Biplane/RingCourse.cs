using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// An endless course of rings. Each ring is placed off the one before: the heading turns by up to
/// maxTurn and the climb angle changes, and the ring faces the way a plane flying a smooth arc would
/// arrive. So the rings always make a flyable line, and passing one leaves the plane roughly pointed
/// at the next. Keeps `queued` rings ahead; the agent sees the first three.
///
/// Rings have no colliders. A pass is the plane's path crossing the ring's plane within
/// radius + passMargin of its centre, so a wing through the ring still counts.
///
/// Everything is in this transform's local space. Keep in step with sim/biplane/biplane_core.js.
/// </summary>
public class RingCourse : MonoBehaviour
{
    public struct Ring
    {
        public Vector3 pos, normal;
        public float radius, spacing;
    }

    public struct Settings
    {
        public float radius, spacing, spacingJitter, maxTurn, maxElevation;
        public float minAltitude, maxAltitude, passMargin;
        public float startRollJitter, startPitchJitter, startSpeedJitter;
    }

    public enum Crossing { None, Pass, Miss }

    /// <summary>difficulty 0 = big rings nearly straight ahead ... 1 = small rings, turns up to 70 degrees, climbs and dives.</summary>
    public static Settings For(float difficulty)
    {
        float d = Mathf.Clamp01(difficulty);
        return new Settings
        {
            radius = Mathf.Lerp(9f, 4.5f, d),
            spacing = Mathf.Lerp(70f, 60f, d),
            spacingJitter = Mathf.Lerp(0f, 12f, d),
            maxTurn = Mathf.Lerp(8f, 70f, d),
            maxElevation = Mathf.Lerp(0f, 20f, d),
            minAltitude = 40f,
            maxAltitude = 170f,
            passMargin = 2f,
            startRollJitter = Mathf.Lerp(0f, 35f, d),
            startPitchJitter = Mathf.Lerp(0f, 12f, d),
            startSpeedJitter = Mathf.Lerp(0f, 6f, d),
        };
    }

    [Tooltip("Rings kept ahead of the plane (at least 3; the agent sees 3).")]
    public int queued = 4;
    public Material currentRingMaterial;
    public Material upcomingRingMaterial;
    [Tooltip("Tube thickness as a fraction of the ring radius.")]
    public float tubeFraction = 0.07f;
    public bool showRings = true;

    readonly List<Ring> rings = new List<Ring>();
    readonly List<Transform> visuals = new List<Transform>();
    static Mesh torus;

    public Settings S { get; private set; }
    public IReadOnlyList<Ring> Rings => rings;
    public Ring Current => rings[0];
    public int Passed { get; private set; }
    /// <summary>Seconds spent on the current ring. The agent adds to it each step.</summary>
    public float RingTime { get; set; }

    /// <summary>Start a course ahead of the plane: the first ring is placed as if the plane had just flown one.</summary>
    public void Begin(float difficulty, Vector3 planePos, Vector3 planeForward)
    {
        S = For(difficulty);
        rings.Clear();
        Passed = 0;
        RingTime = 0f;

        Vector3 flat = new Vector3(planeForward.x, 0f, planeForward.z);
        Vector3 fromPos = planePos;
        Vector3 fromNormal = flat.sqrMagnitude > 1e-6f ? flat.normalized : Vector3.forward;
        while (rings.Count < Mathf.Max(3, queued))
        {
            Ring r = Next(fromPos, fromNormal);
            rings.Add(r);
            fromPos = r.pos;
            fromNormal = r.normal;
        }
        UpdateVisuals();
    }

    public void Advance()
    {
        rings.RemoveAt(0);
        Ring last = rings[rings.Count - 1];
        rings.Add(Next(last.pos, last.normal));
        Passed++;
        RingTime = 0f;
        UpdateVisuals();
    }

    /// <summary>Seconds the plane gets to reach the current ring before it counts as missed.</summary>
    public float Timeout(float minSpeed) => Current.spacing * 2f / minSpeed + 2f;

    /// <summary>Did the step from prevPos to pos cross the current ring's plane, and was it through the ring?</summary>
    public Crossing Check(Vector3 prevPos, Vector3 pos, out float offset)
    {
        offset = 0f;
        Ring ring = rings[0];
        float s0 = Vector3.Dot(prevPos - ring.pos, ring.normal);
        float s1 = Vector3.Dot(pos - ring.pos, ring.normal);
        if (!(s0 < 0f && s1 >= 0f)) return Crossing.None;
        Vector3 hit = Vector3.Lerp(prevPos, pos, s0 / (s0 - s1));
        offset = (hit - ring.pos).magnitude;
        return offset <= ring.radius + S.passMargin ? Crossing.Pass : Crossing.Miss;
    }

    Ring Next(Vector3 prevPos, Vector3 prevNormal)
    {
        float h0 = HeadingOf(prevNormal), e0 = ElevationOf(prevNormal);
        float dh = Random.Range(-S.maxTurn, S.maxTurn);
        float e1 = Random.Range(-S.maxElevation, S.maxElevation);
        // Keep the course inside the altitude band: head back toward the middle near the edges.
        const float band = 30f;
        if (prevPos.y < S.minAltitude + band) e1 = Mathf.Abs(e1) + 0.5f * S.maxElevation;
        if (prevPos.y > S.maxAltitude - band) e1 = -Mathf.Abs(e1) - 0.5f * S.maxElevation;
        e1 = Mathf.Clamp(e1, -25f, 25f);

        float spacing = S.spacing + Random.Range(-S.spacingJitter, S.spacingJitter);
        Vector3 chord = Dir(h0 + dh * 0.5f, (e0 + e1) * 0.5f);
        Vector3 pos = prevPos + chord * spacing;
        pos.y = Mathf.Clamp(pos.y, S.minAltitude, S.maxAltitude);
        return new Ring { pos = pos, normal = Dir(h0 + dh, e1), radius = S.radius, spacing = spacing };
    }

    public static Vector3 Dir(float headingDeg, float elevationDeg)
    {
        float h = headingDeg * Mathf.Deg2Rad, e = elevationDeg * Mathf.Deg2Rad;
        return new Vector3(Mathf.Sin(h) * Mathf.Cos(e), Mathf.Sin(e), Mathf.Cos(h) * Mathf.Cos(e));
    }
    public static float HeadingOf(Vector3 d) => Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
    public static float ElevationOf(Vector3 d) => Mathf.Asin(Mathf.Clamp(d.y, -1f, 1f)) * Mathf.Rad2Deg;

    // ---------- Visuals ----------

    void UpdateVisuals()
    {
        if (!showRings) return;
        if (torus == null) torus = BuildTorus(1f, tubeFraction, 48, 10);

        while (visuals.Count < rings.Count)
        {
            var go = new GameObject("Ring", typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(transform, false);
            go.GetComponent<MeshFilter>().sharedMesh = torus;
            visuals.Add(go.transform);
        }
        for (int i = 0; i < visuals.Count; i++)
        {
            bool used = i < rings.Count;
            visuals[i].gameObject.SetActive(used);
            if (!used) continue;
            Ring r = rings[i];
            visuals[i].localPosition = r.pos;
            visuals[i].localRotation = Quaternion.LookRotation(r.normal);
            visuals[i].localScale = Vector3.one * r.radius;
            Material m = i == 0 ? currentRingMaterial : upcomingRingMaterial;
            if (m) visuals[i].GetComponent<MeshRenderer>().sharedMaterial = m;
        }
    }

    /// <summary>A torus in the XY plane (facing +Z), major radius R, tube radius r.</summary>
    static Mesh BuildTorus(float R, float r, int segments, int sides)
    {
        var verts = new Vector3[(segments + 1) * (sides + 1)];
        var normals = new Vector3[verts.Length];
        var uvs = new Vector2[verts.Length];
        var tris = new int[segments * sides * 6];
        int v = 0;
        for (int i = 0; i <= segments; i++)
        {
            float a = i / (float)segments * Mathf.PI * 2f;
            Vector3 radial = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
            for (int j = 0; j <= sides; j++)
            {
                float b = j / (float)sides * Mathf.PI * 2f;
                Vector3 n = radial * Mathf.Cos(b) + Vector3.forward * Mathf.Sin(b);
                verts[v] = radial * R + n * r;
                normals[v] = n;
                uvs[v] = new Vector2(i / (float)segments, j / (float)sides);
                v++;
            }
        }
        int t = 0;
        for (int i = 0; i < segments; i++)
            for (int j = 0; j < sides; j++)
            {
                int a = i * (sides + 1) + j, b = a + sides + 1;
                // Clockwise seen from outside (Unity's front face)
                tris[t++] = a; tris[t++] = b; tris[t++] = a + 1;
                tris[t++] = b; tris[t++] = b + 1; tris[t++] = a + 1;
            }
        var mesh = new Mesh { name = "RingTorus", vertices = verts, normals = normals, uv = uvs, triangles = tris };
        mesh.RecalculateBounds();
        return mesh;
    }

    void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.yellow;
        for (int i = 0; i + 1 < rings.Count; i++)
            Gizmos.DrawLine(transform.TransformPoint(rings[i].pos), transform.TransformPoint(rings[i + 1].pos));
    }
}
