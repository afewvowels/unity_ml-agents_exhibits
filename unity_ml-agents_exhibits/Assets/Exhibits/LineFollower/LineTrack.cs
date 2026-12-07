using System;
using UnityEngine;

/// <summary>
/// A closed loop of black tape on a white floor: r(theta) = R (1 + sum a_k sin(k theta + phase_k)),
/// star-shaped so it never crosses itself, retried until no bend is tighter than minBend.
/// Builds the tape as a flat mesh strip and answers "where is the closest point on the line".
/// sim/line_follower/line_core.js is the reference copy: keep the two in step.
///
/// Track coordinates are metres in this transform's local XZ plane: x = east, y = north (local z).
/// </summary>
[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
public class LineTrack : MonoBehaviour
{
    public const int Samples = 1024;

    public struct Settings
    {
        public float radius, wobble, lineWidth, minBend, startJitter, startAngle;
        public int harmonics;
    }

    /// <summary>difficulty 0 = a wide, gently wobbly loop ... 1 = narrow tape, tight twisty loop.</summary>
    public static Settings For(float difficulty)
    {
        float d = Mathf.Clamp01(difficulty);
        return new Settings
        {
            radius = 3.2f + 0.6f * d,
            wobble = 0.08f + 0.42f * d,
            harmonics = Mathf.RoundToInt(2f + 6f * d),
            lineWidth = 0.08f - 0.04f * d,
            minBend = 0.9f - 0.6f * d,
            startJitter = 0.03f + 0.07f * d,
            startAngle = 5f + 20f * d,
        };
    }

    [Tooltip("Height of the tape above the floor, so it never flickers.")]
    public float lift = 0.002f;

    public Settings S { get; private set; }
    public float[] Xs { get; } = new float[Samples];
    public float[] Ys { get; } = new float[Samples];
    readonly float[] cum = new float[Samples + 1];
    public float Length { get; private set; }

    Mesh mesh;

    public void Generate(float difficulty, System.Random rand)
    {
        S = For(difficulty);
        float wobble = S.wobble;
        int count = Math.Max(0, S.harmonics - 1);
        var amps = new float[count];
        var phases = new float[count];
        for (int attempt = 0; ; attempt++)
        {
            float sum = 0f;
            for (int k = 0; k < count; k++)
            {
                amps[k] = (float)(rand.NextDouble() * 2 - 1) / Mathf.Pow(k + 2, 0.7f);
                phases[k] = (float)(rand.NextDouble() * Math.PI * 2);
                sum += Mathf.Abs(amps[k]);
            }
            float scale = sum > 0f ? wobble / sum : 0f;
            for (int i = 0; i < Samples; i++)
            {
                float th = i / (float)Samples * Mathf.PI * 2f;
                float r = 1f;
                for (int k = 0; k < count; k++) r += amps[k] * scale * Mathf.Sin((k + 2) * th + phases[k]);
                r *= S.radius;
                Xs[i] = Mathf.Sin(th) * r;
                Ys[i] = Mathf.Cos(th) * r;
            }
            if (MinBendRadius() >= S.minBend || attempt >= 30) break;
            if (attempt % 10 == 9) wobble *= 0.8f;
        }

        for (int i = 0; i < Samples; i++)
        {
            int j = (i + 1) % Samples;
            cum[i + 1] = cum[i] + Mathf.Sqrt(Sq(Xs[j] - Xs[i]) + Sq(Ys[j] - Ys[i]));
        }
        Length = cum[Samples];
        BuildMesh();
    }

    /// <summary>Closest point on the line, searching `window` samples either side of `hint`.</summary>
    public void Nearest(float x, float y, int hint, out int index, out float s, out float offset, int window = 40)
    {
        index = hint; s = 0f; offset = float.MaxValue;
        for (int k = -window; k <= window; k++)
        {
            int i = ((hint + k) % Samples + Samples) % Samples, j = (i + 1) % Samples;
            float dx = Xs[j] - Xs[i], dy = Ys[j] - Ys[i], l2 = dx * dx + dy * dy;
            if (l2 < 1e-12f) l2 = 1e-12f;
            float t = Mathf.Clamp01(((x - Xs[i]) * dx + (y - Ys[i]) * dy) / l2);
            float d = Mathf.Sqrt(Sq(x - Xs[i] - t * dx) + Sq(y - Ys[i] - t * dy));
            if (d < offset)
            {
                offset = d;
                index = i;
                s = cum[i] + t * Mathf.Sqrt(l2);
            }
        }
    }

    public Vector3 ToLocal(float x, float y) => new Vector3(x, 0f, y);

    float MinBendRadius()
    {
        float best = float.MaxValue;
        for (int i = 0; i < Samples; i += 2)
        {
            int a = (i - 4 + Samples) % Samples, c = (i + 4) % Samples;
            float ax = Xs[a], ay = Ys[a], bx = Xs[i], by = Ys[i], cx = Xs[c], cy = Ys[c];
            float area2 = Mathf.Abs((bx - ax) * (cy - ay) - (by - ay) * (cx - ax));
            float r = Mathf.Sqrt(Sq(bx - ax) + Sq(by - ay)) * Mathf.Sqrt(Sq(cx - bx) + Sq(cy - by)) *
                      Mathf.Sqrt(Sq(cx - ax) + Sq(cy - ay)) / Mathf.Max(2f * area2, 1e-12f);
            best = Mathf.Min(best, r);
        }
        return best;
    }

    void BuildMesh()
    {
        if (!mesh)
        {
            mesh = new Mesh { name = "LineTape" };
            GetComponent<MeshFilter>().sharedMesh = mesh;
        }
        float half = S.lineWidth * 0.5f;
        var verts = new Vector3[Samples * 2];
        var norms = new Vector3[Samples * 2];
        var tris = new int[Samples * 6];
        for (int i = 0; i < Samples; i++)
        {
            int p = (i - 1 + Samples) % Samples, n = (i + 1) % Samples;
            Vector2 t = new Vector2(Xs[n] - Xs[p], Ys[n] - Ys[p]).normalized;
            Vector2 side = new Vector2(t.y, -t.x) * half; // to the right of the direction of travel
            verts[2 * i] = new Vector3(Xs[i] - side.x, lift, Ys[i] - side.y);
            verts[2 * i + 1] = new Vector3(Xs[i] + side.x, lift, Ys[i] + side.y);
            norms[2 * i] = norms[2 * i + 1] = Vector3.up;
        }
        for (int i = 0; i < Samples; i++)
        {
            int a = 2 * i, b = 2 * i + 1, c = 2 * ((i + 1) % Samples), d = c + 1;
            // left(a) -> next left(c) -> right(b) is clockwise seen from above
            tris[6 * i] = a; tris[6 * i + 1] = c; tris[6 * i + 2] = b;
            tris[6 * i + 3] = b; tris[6 * i + 4] = c; tris[6 * i + 5] = d;
        }
        mesh.Clear();
        mesh.vertices = verts;
        mesh.normals = norms;
        mesh.triangles = tris;
        mesh.RecalculateBounds();
    }

    void OnDestroy()
    {
        if (mesh) Destroy(mesh);
    }

    static float Sq(float v) => v * v;
}
