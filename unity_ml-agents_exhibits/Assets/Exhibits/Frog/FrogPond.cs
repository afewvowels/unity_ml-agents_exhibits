using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The pond around one frog: the flies (buzzing, leaving, caught), and the reeds and lily pads that
/// clutter the background. No physics: FrogAgent steps it once per agent step and asks it what the
/// tongue touched. Flies and tongue match sim/frog/frog_core.js (keep them in step).
///
/// Everything is in this transform's local frame, with the frog at the origin, y up.
/// One difficulty, 0..1, drives everything: flies start hovering in front of it and in reach, and end
/// up zipping about at up to 1 m/s anywhere around it, some of them out of reach, three at a time.
/// </summary>
public class FrogPond : MonoBehaviour
{
    public enum FlyState { Away, Buzz, Leave, Caught }

    public class Fly
    {
        public FlyState state;
        public Vector3 pos, vel, want;
        public float timer, turn, life, speed, phase;
        public Transform body, wingL, wingR;
    }

    [Header("Built by Exhibits > Create Scene > Frog")]
    public GameObject flyTemplate;      // hidden; cloned for each fly
    public GameObject reedTemplate;     // hidden; cloned for each reed
    public GameObject padTemplate;      // hidden; cloned for each lily pad

    [Header("Flies")]
    public float minR = 0.35f;
    public float maxREasy = 0.95f, maxRHard = 1.3f;  // the tongue reaches 1 m
    public float minY = 0.12f, maxY = 0.85f;
    public float coneEasy = 25f, coneHard = 180f;    // degrees either side of where it's looking
    public float maxFlySpeed = 1f;
    public float lifeMin = 4f, lifeMax = 8f;
    public float leaveSpeed = 1.2f, goneR = 2.6f;
    public float gapMin = 0.3f, gapMax = 1.2f;
    public int maxFlies = 3;

    [Header("Scenery")]
    public int reedsEasy = 5, reedsHard = 16;
    public float reedMinR = 1.5f, reedMaxR = 3.2f;
    public int pads = 6;

    public readonly List<Fly> Flies = new List<Fly>();
    public float Difficulty { get; private set; }

    readonly List<Transform> reeds = new List<Transform>();
    readonly List<Transform> padList = new List<Transform>();
    System.Random rand;
    float clock;

    public static int FlyCount(float d) => 1 + Mathf.FloorToInt(d * 2f + 1e-4f); // 1, 1, 2, 2, 3

    void Awake()
    {
        if (flyTemplate) flyTemplate.SetActive(false);
        if (reedTemplate) reedTemplate.SetActive(false);
        if (padTemplate) padTemplate.SetActive(false);
    }

    float R() => (float)rand.NextDouble();
    float Range(float a, float b) => Mathf.Lerp(a, b, R());

    public void ResetPond(float difficulty, float frogYaw, System.Random r)
    {
        rand = r;
        Difficulty = Mathf.Clamp01(difficulty);
        clock = 0f;

        while (Flies.Count < maxFlies) Flies.Add(MakeFly());
        int n = Mathf.Min(maxFlies, FlyCount(Difficulty));
        for (int i = 0; i < Flies.Count; i++)
        {
            var f = Flies[i];
            f.state = FlyState.Away;
            f.timer = i < n ? (i == 0 ? 0.2f : Range(0.5f, 2f)) : float.PositiveInfinity; // extras never come
            f.phase = Range(0f, 10f);
            Show(f, false);
        }

        // Scenery: more reeds as it gets harder, so the background is busier.
        int nReeds = Mathf.RoundToInt(Mathf.Lerp(reedsEasy, reedsHard, Difficulty));
        Scatter(reeds, reedTemplate, nReeds, reedMinR, reedMaxR, t =>
        {
            float h = Range(0.6f, 1.3f);
            t.localScale = new Vector3(1f, h, 1f);
            t.localRotation = Quaternion.Euler(Range(-6f, 6f), Range(0f, 360f), Range(-6f, 6f));
        });
        Scatter(padList, padTemplate, pads, 0.6f, 3f, t =>
        {
            float s = Range(0.7f, 1.3f);
            t.localScale = new Vector3(s, 1f, s);
            t.localRotation = Quaternion.Euler(0f, Range(0f, 360f), 0f);
        });
    }

    void Scatter(List<Transform> list, GameObject template, int count, float r0, float r1, System.Action<Transform> style)
    {
        if (!template) return;
        while (list.Count < count)
        {
            var go = Instantiate(template, transform);
            go.name = template.name.Replace("Template", "") + " " + list.Count;
            list.Add(go.transform);
        }
        for (int i = 0; i < list.Count; i++)
        {
            bool on = i < count;
            list[i].gameObject.SetActive(on);
            if (!on) continue;
            float a = Range(0f, 2f * Mathf.PI), rr = Range(r0, r1);
            list[i].localPosition = new Vector3(Mathf.Sin(a) * rr, 0f, Mathf.Cos(a) * rr);
            style(list[i]);
        }
    }

    Fly MakeFly()
    {
        var f = new Fly();
        if (flyTemplate)
        {
            var go = Instantiate(flyTemplate, transform);
            go.name = "Fly " + Flies.Count;
            f.body = go.transform;
            f.wingL = f.body.Find("WingL");
            f.wingR = f.body.Find("WingR");
        }
        return f;
    }

    void Show(Fly f, bool on)
    {
        if (f.body && f.body.gameObject.activeSelf != on) f.body.gameObject.SetActive(on);
    }

    void Spawn(Fly f, float frogYaw)
    {
        float d = Difficulty;
        float cone = Mathf.Lerp(coneEasy, coneHard, d) * Mathf.Deg2Rad;
        float a = frogYaw + Range(-cone, cone);
        float rad = Range(minR, Mathf.Lerp(maxREasy, maxRHard, d));
        f.pos = new Vector3(Mathf.Sin(a) * rad, Range(minY, maxY), Mathf.Cos(a) * rad);
        f.vel = f.want = Vector3.zero;
        f.turn = 0f;
        f.life = Range(lifeMin, lifeMax);
        f.speed = Range(0.7f, 1.2f);
        f.state = FlyState.Buzz;
        if (f.body) f.body.localRotation = Quaternion.Euler(0f, Range(0f, 360f), 0f);
        Show(f, true);
    }

    /// <summary>Moves every fly one step. frogYaw (radians) aims where new flies turn up early on.</summary>
    public void Step(float dt, float frogYaw)
    {
        float d = Difficulty;
        clock += dt;
        foreach (var f in Flies)
        {
            if (f.state == FlyState.Away)
            {
                f.timer -= dt;
                if (f.timer <= 0f) Spawn(f, frogYaw);
                continue;
            }
            if (f.state == FlyState.Caught) continue;

            if (f.state == FlyState.Buzz)
            {
                f.life -= dt;
                if (f.life <= 0f)
                {
                    f.state = FlyState.Leave;
                    var out0 = new Vector3(f.pos.x, 0f, f.pos.z);
                    if (out0.sqrMagnitude < 1e-6f) out0 = Vector3.forward;
                    out0.Normalize();
                    f.want = new Vector3(out0.x, 0.6f, out0.z);
                }
                else
                {
                    f.turn -= dt;
                    if (f.turn <= 0f)
                    {
                        float th = Range(0f, 2f * Mathf.PI);
                        f.want = new Vector3(Mathf.Cos(th), Range(-0.5f, 0.5f), Mathf.Sin(th));
                        f.turn = Range(0.5f, 1.5f) * Mathf.Lerp(1.6f, 0.5f, d);
                    }
                    // stay in the zone around the frog
                    float hr = Mathf.Sqrt(f.pos.x * f.pos.x + f.pos.z * f.pos.z);
                    if (hr < 1e-4f) hr = 1e-4f;
                    float ux = f.pos.x / hr, uz = f.pos.z / hr;
                    float maxR = Mathf.Lerp(maxREasy, maxRHard, d);
                    var w = f.want;
                    if (hr < minR) { w.x += ux * 2f; w.z += uz * 2f; }
                    if (hr > maxR) { w.x -= ux * 2f; w.z -= uz * 2f; }
                    if (f.pos.y < minY) w.y += 2f;
                    if (f.pos.y > maxY) w.y -= 2f;
                    f.want = w;
                }
            }

            float speed = f.state == FlyState.Leave ? leaveSpeed : maxFlySpeed * d * f.speed;
            float wl = f.want.magnitude;
            Vector3 target = wl > 1e-6f ? f.want / wl * speed : Vector3.zero;
            float step = (3f + 6f * d) * dt;
            f.vel = new Vector3(
                f.vel.x + Mathf.Clamp(target.x - f.vel.x, -step, step),
                f.vel.y + Mathf.Clamp(target.y - f.vel.y, -step, step),
                f.vel.z + Mathf.Clamp(target.z - f.vel.z, -step, step));
            f.pos += f.vel * dt;
            if (f.pos.y < 0.06f) f.pos.y = 0.06f;

            if (f.state == FlyState.Leave &&
                (new Vector2(f.pos.x, f.pos.z).magnitude > goneR || f.pos.y > 2f))
                Gone(f);
        }
        Sync();
    }

    /// <summary>A fly that left, or was eaten: hide it until the next one arrives.</summary>
    public void Gone(Fly f)
    {
        f.state = FlyState.Away;
        f.timer = Range(gapMin, gapMax);
        Show(f, false);
    }

    /// <summary>
    /// The first catchable fly within radius of the segment a..b (local), or null. closest is the nearest
    /// any catchable fly came to the segment (for the near-miss reward).
    /// </summary>
    public Fly Touch(Vector3 a, Vector3 b, float radius, out float closest)
    {
        closest = float.PositiveInfinity;
        foreach (var f in Flies)
        {
            if (f.state != FlyState.Buzz && f.state != FlyState.Leave) continue;
            float d = SegDist(f.pos, a, b);
            if (d < closest) closest = d;
            if (d < radius) return f;
        }
        return null;
    }

    public static float SegDist(Vector3 p, Vector3 a, Vector3 b)
    {
        Vector3 ab = b - a, ap = p - a;
        float L = ab.sqrMagnitude;
        float s = L > 0f ? Mathf.Clamp01(Vector3.Dot(ap, ab) / L) : 0f;
        return (ap - ab * s).magnitude;
    }

    /// <summary>
    /// Puts each fly's model where it is, facing where it's going, wings buzzing. Called straight after
    /// every step (not in LateUpdate): the Camera Sensor renders between steps, and at time scale 20 there
    /// are many steps per drawn frame.
    /// </summary>
    public void Sync()
    {
        float t = clock;
        foreach (var f in Flies)
        {
            if (!f.body || f.state == FlyState.Away) continue;
            f.body.localPosition = f.pos;
            Vector3 flat = new Vector3(f.vel.x, 0f, f.vel.z);
            if (flat.sqrMagnitude > 1e-4f)
                f.body.localRotation = Quaternion.Slerp(f.body.localRotation, Quaternion.LookRotation(flat), 0.3f);
            float flap = f.state == FlyState.Caught ? 5f : 35f * Mathf.Sin((t + f.phase) * 140f);
            if (f.wingL) f.wingL.localRotation = Quaternion.Euler(0f, -20f, 10f + flap);
            if (f.wingR) f.wingR.localRotation = Quaternion.Euler(0f, 20f, -10f - flap);
        }
    }
}
