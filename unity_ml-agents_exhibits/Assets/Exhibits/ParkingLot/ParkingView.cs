using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Draws a ParkingWorld: asphalt, painted lines, the target spot, curbs and the parked cars
/// (pooled copies of a template car with random paint). Visual only; the agent never reads it.
/// Lives on the same object as the ParkingWorld; every child here uses that object's space.
/// </summary>
public class ParkingView : MonoBehaviour
{
    public ParkingWorld world;
    public Transform ground;
    public MeshFilter lines;
    public Transform target;
    public Transform[] curbs = new Transform[4];
    [Tooltip("An inactive car to copy for the parked cars. Its renderer named \"Body\" gets a random paint.")]
    public GameObject carTemplate;
    public Material[] paints;
    [Tooltip("Optional: shown briefly where the car bumps something.")]
    public Transform bumpMarker;

    public float lineWidth = 0.12f;
    public float curbHeight = 0.25f;

    readonly List<GameObject> pool = new List<GameObject>();
    Mesh lineMesh;
    float bumpTimer, parkTimer;
    Vector3 targetScale;

    public void Redraw()
    {
        if (!world) return;
        float W = world.Width, H = world.Height;

        if (ground)
        {
            ground.localPosition = new Vector3(W * 0.5f, -0.05f, H * 0.5f);
            ground.localScale = new Vector3(W + 1f, 0.1f, H + 1f);
        }

        if (lines) BuildLines();

        if (target)
        {
            var s = world.TargetSpot;
            target.localPosition = new Vector3(s.center.x, 0.015f, s.center.y);
            target.localRotation = Quaternion.Euler(0f, ParkingWorld.HeadingOf(s.into), 0f);
            targetScale = new Vector3(world.SpotWidth - 0.35f, 0.02f, world.spotDepth - 0.35f);
            target.localScale = targetScale;
        }

        for (int i = 0; i < curbs.Length && i < world.walls.Count; i++)
        {
            if (!curbs[i]) continue;
            var w = world.walls[i];
            curbs[i].localPosition = new Vector3(w.c.x, curbHeight * 0.5f, w.c.y);
            curbs[i].localRotation = Quaternion.identity;
            curbs[i].localScale = new Vector3(w.hx * 2f, curbHeight, w.hz * 2f);
        }

        if (carTemplate)
        {
            while (pool.Count < world.parked.Count)
            {
                var car = Instantiate(carTemplate, transform, false);
                car.name = "Parked " + pool.Count;
                pool.Add(car);
            }
            for (int i = 0; i < pool.Count; i++)
            {
                bool on = i < world.parked.Count;
                pool[i].SetActive(on);
                if (!on) continue;
                var b = world.parked[i];
                pool[i].transform.localPosition = new Vector3(b.c.x, 0f, b.c.y);
                pool[i].transform.localRotation = Quaternion.Euler(0f, b.angle, 0f);
                if (paints != null && paints.Length > 0)
                {
                    var body = pool[i].transform.Find("Body");
                    if (body) body.GetComponent<Renderer>().sharedMaterial = paints[Random.Range(0, paints.Length)];
                }
            }
        }
    }

    void BuildLines()
    {
        if (!lineMesh) { lineMesh = new Mesh { name = "ParkingLines" }; lines.sharedMesh = lineMesh; }
        var v = new List<Vector3>();
        var t = new List<int>();
        float A = world.Aisle, w = world.SpotWidth, L = world.spotDepth, hw = lineWidth * 0.5f;
        for (int b = 0; b < world.Bays; b++)
        {
            float z0 = A + b * (A + 2f * L);
            for (int k = 0; k <= world.Cols; k++)
            {
                float x = A + k * w;
                Quad(v, t, new Vector2(x - hw, z0), new Vector2(x + hw, z0 + 2f * L));
            }
            Quad(v, t, new Vector2(A, z0 + L - hw), new Vector2(A + world.Cols * w, z0 + L + hw));
        }
        lineMesh.Clear();
        lineMesh.SetVertices(v);
        lineMesh.SetTriangles(t, 0);
        lineMesh.RecalculateNormals();
        lineMesh.RecalculateBounds();
        lines.transform.localPosition = Vector3.zero;
        lines.transform.localRotation = Quaternion.identity;
        lines.transform.localScale = Vector3.one;
    }

    static void Quad(List<Vector3> v, List<int> t, Vector2 min, Vector2 max)
    {
        int i = v.Count;
        const float y = 0.01f;
        v.Add(new Vector3(min.x, y, min.y));
        v.Add(new Vector3(min.x, y, max.y));
        v.Add(new Vector3(max.x, y, max.y));
        v.Add(new Vector3(max.x, y, min.y));
        t.Add(i); t.Add(i + 1); t.Add(i + 2);
        t.Add(i); t.Add(i + 2); t.Add(i + 3);
    }

    public void Bump(Vector2 where)
    {
        if (!bumpMarker) return;
        bumpMarker.localPosition = new Vector3(where.x, 1.2f, where.y);
        bumpMarker.gameObject.SetActive(true);
        bumpTimer = 0.4f;
    }

    public void Parked() => parkTimer = 0.6f;

    void Update()
    {
        if (bumpTimer > 0f)
        {
            bumpTimer -= Time.deltaTime;
            if (bumpTimer <= 0f && bumpMarker) bumpMarker.gameObject.SetActive(false);
        }
        if (target && parkTimer > 0f)
        {
            parkTimer -= Time.deltaTime;
            float pulse = 1f + 0.15f * Mathf.Sin(Mathf.Clamp01(parkTimer / 0.6f) * Mathf.PI);
            target.localScale = new Vector3(targetScale.x * pulse, targetScale.y, targetScale.z * pulse);
        }
    }
}
