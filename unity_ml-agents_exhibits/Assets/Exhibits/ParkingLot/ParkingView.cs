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

    [Header("Flying cars (maniac mode)")]
    public float gravity = 9.81f;
    [Tooltip("Seconds a launched car flies and tumbles before it shrinks away.")]
    public float flightTime = 2.5f;
    public float shrinkTime = 0.5f;

    public float lineWidth = 0.12f;
    public float curbHeight = 0.25f;

    readonly List<GameObject> pool = new List<GameObject>();

    struct Flight { public bool on; public Vector3 v, spin; public float t; }
    readonly List<Flight> flights = new List<Flight>();

    void OnEnable() { if (world) world.Launched += OnLaunched; }
    void OnDisable() { if (world) world.Launched -= OnLaunched; }

    void OnLaunched(int i, Vector3 velocity, Vector3 spin)
    {
        while (flights.Count <= i) flights.Add(default);
        flights[i] = new Flight { on = true, v = velocity, spin = spin, t = 0f };
    }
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
                if (i < flights.Count) flights[i] = default;
                pool[i].transform.localScale = Vector3.one;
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
        float dt = Time.deltaTime;
        for (int i = 0; i < flights.Count && i < pool.Count; i++)
        {
            var f = flights[i];
            if (!f.on) continue;
            var tr = pool[i].transform;
            Vector3 p = tr.localPosition + f.v * dt;
            f.v.y -= gravity * dt;
            if (p.y < 0f && f.v.y < 0f)
            {
                p.y = 0f;
                f.v.y *= -0.35f;                       // one tired bounce
                f.v.x *= 0.6f; f.v.z *= 0.6f;
                f.spin *= 0.5f;
            }
            tr.localPosition = p;
            float ang = f.spin.magnitude;
            if (ang > 0f) tr.localRotation = Quaternion.AngleAxis(ang * dt, f.spin / ang) * tr.localRotation;
            f.t += dt;
            if (f.t > flightTime)
            {
                float k = 1f - (f.t - flightTime) / shrinkTime;
                if (k <= 0f) { pool[i].SetActive(false); f.on = false; }
                else tr.localScale = Vector3.one * k;
            }
            flights[i] = f;
        }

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
