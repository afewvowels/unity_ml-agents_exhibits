using System.Collections.Generic;
using UnityEngine;

/// <summary>A rotated rectangle on the ground plane. x/y of the Vector2s are the world's x/z.</summary>
public struct Box2
{
    public Vector2 c;       // centre
    public float hx, hz;    // half width (along Right), half length (along Forward)
    public float angle;     // degrees, 0 = +Z, positive = turned right (same as the car's heading)
    public Vector2 r, f;    // right and forward unit vectors
    public float radius;

    public Box2(Vector2 centre, float halfX, float halfZ, float deg)
    {
        c = centre; hx = halfX; hz = halfZ; angle = deg;
        float a = deg * Mathf.Deg2Rad;
        f = new Vector2(Mathf.Sin(a), Mathf.Cos(a));
        r = new Vector2(Mathf.Cos(a), -Mathf.Sin(a));
        radius = Mathf.Sqrt(hx * hx + hz * hz);
    }

    public Vector2 Corner(int i) =>
        c + r * hx * ((i & 1) == 0 ? -1f : 1f) + f * hz * ((i & 2) == 0 ? -1f : 1f);

    public bool Contains(Vector2 p)
    {
        Vector2 d = p - c;
        return Mathf.Abs(Vector2.Dot(d, r)) <= hx && Mathf.Abs(Vector2.Dot(d, f)) <= hz;
    }

    void Project(Vector2 axis, out float centre, out float extent)
    {
        centre = Vector2.Dot(c, axis);
        extent = hx * Mathf.Abs(Vector2.Dot(r, axis)) + hz * Mathf.Abs(Vector2.Dot(f, axis));
    }

    /// <summary>Separating-axis test.</summary>
    public static bool Overlap(in Box2 a, in Box2 b)
    {
        float rr = a.radius + b.radius;
        if ((a.c - b.c).sqrMagnitude > rr * rr) return false;
        return !Separated(a, b, a.r) && !Separated(a, b, a.f) && !Separated(a, b, b.r) && !Separated(a, b, b.f);
    }

    static bool Separated(in Box2 a, in Box2 b, Vector2 axis)
    {
        a.Project(axis, out float c1, out float e1);
        b.Project(axis, out float c2, out float e2);
        return Mathf.Abs(c1 - c2) > e1 + e2;
    }

    /// <summary>
    /// Area of the convex polygon (corners in order) that lies inside this box: clips it against the
    /// box's four sides (Sutherland-Hodgman), then the shoelace formula.
    /// </summary>
    public float ClipArea(Vector2[] polygon)
    {
        var poly = new System.Collections.Generic.List<Vector2>(polygon);
        var next = new System.Collections.Generic.List<Vector2>(8);
        for (int side = 0; side < 4; side++)
        {
            if (poly.Count == 0) return 0f;
            Vector2 axis = side switch { 0 => r, 1 => -r, 2 => f, _ => -f };
            float h = side < 2 ? hx : hz;
            next.Clear();
            for (int i = 0; i < poly.Count; i++)
            {
                Vector2 a = poly[i], b = poly[(i + 1) % poly.Count];
                float da = Vector2.Dot(a - c, axis) - h, db = Vector2.Dot(b - c, axis) - h; // <= 0 is inside
                if (da <= 0f) next.Add(a);
                if ((da <= 0f) != (db <= 0f)) next.Add(a + (b - a) * (da / (da - db)));
            }
            var t = poly; poly = next; next = t;
        }
        float area = 0f;
        for (int i = 0; i < poly.Count; i++)
        {
            Vector2 a = poly[i], b = poly[(i + 1) % poly.Count];
            area += a.x * b.y - b.x * a.y;
        }
        return Mathf.Abs(area) * 0.5f;
    }

    /// <summary>Distance along a unit ray to this box, or range if it misses (0 if the origin is inside).</summary>
    public float Ray(Vector2 o, Vector2 dir, float range)
    {
        float reach = range + radius;
        if ((o - c).sqrMagnitude > reach * reach) return range;
        Vector2 p = o - c;
        float lo = 0f, hi = range;
        if (!Slab(Vector2.Dot(p, r), Vector2.Dot(dir, r), hx, ref lo, ref hi)) return range;
        if (!Slab(Vector2.Dot(p, f), Vector2.Dot(dir, f), hz, ref lo, ref hi)) return range;
        return lo;
    }

    static bool Slab(float o, float d, float h, ref float lo, ref float hi)
    {
        if (Mathf.Abs(d) < 1e-6f) return Mathf.Abs(o) <= h;
        float t1 = (-h - o) / d, t2 = (h - o) / d;
        if (t1 > t2) { float t = t1; t1 = t2; t2 = t; }
        lo = Mathf.Max(lo, t1);
        hi = Mathf.Min(hi, t2);
        return lo <= hi;
    }
}

/// <summary>
/// Parking Lot world: a procedural lot of back-to-back parking bays with aisles between them and an
/// end lane down each side, parked cars, a target spot, and the queries the agent needs
/// (collisions, rays, the route to the spot). Pure math, no physics, so it ports to JS like the
/// other exhibits. Lot-local space: x along the aisles (0..Width), z across them (0..Height).
///
///   z ^   aisle 2           ──────────────
///     |   bay 1, row 1      | | | | | | |   (spots open onto aisle 2)
///     |   bay 1, row 0      | | | | | | |   (spots open onto aisle 1)
///     |   aisle 1           ──────────────
///     |   bay 0 ...
///     |   aisle 0
///     +---------------------------------> x    (an end lane, as wide as an aisle, on each side)
/// </summary>
public class ParkingWorld : MonoBehaviour
{
    [Header("Cars (parked cars and the agent share this size)")]
    public float carLength = 4f;
    public float carWidth = 1.8f;

    [Header("Layout (x = difficulty 0, y = difficulty 1)")]
    [Tooltip("Spot depth. A 4 m car leaves 2 m spare.")]
    public float spotDepth = 6f;
    [Tooltip("Spot width. 2.7 m means a 1.8 m car fills about 2/3 of it.")]
    public Vector2 spotWidth = new Vector2(3.4f, 2.7f);
    [Tooltip("Aisle (and end lane) width.")]
    public Vector2 aisleWidth = new Vector2(9f, 8f);
    [Tooltip("Spots per row, min/max, at difficulty 0.")]
    public Vector2Int colsEasy = new Vector2Int(4, 6);
    [Tooltip("Spots per row, min/max, at difficulty 1.")]
    public Vector2Int colsHard = new Vector2Int(6, 12);
    [Tooltip("Most bays (double rows) in a lot, at difficulty 1. Difficulty below 0.25 always has 1.")]
    public int maxBays = 3;
    [Tooltip("Chance each other spot is taken, at difficulty 1 (scales from 0 at difficulty 0).")]
    [Range(0f, 1f)] public float fillHard = 0.85f;
    public float wallThickness = 0.5f;
    [Tooltip("Chance of a tight start at difficulty 1 (it ramps up from a quarter of this at 0.35): on the near side of the target's aisle, " +
             "beside or just past the spot, too close to swing straight in. Teaches backing up, three-point " +
             "turns and reversing in.")]
    [Range(0f, 1f)] public float tightChance = 0.3f;
    [Tooltip("Share of the lined-up (early lesson) starts that face AWAY from the spot, so it has to back " +
             "straight in. Teaches reversing from the first lesson.")]
    [Range(0f, 1f)] public float reverseInChance = 0.4f;
    [Tooltip("What turning round costs in the route, in metres: if the way to the nearer end lane starts " +
             "behind the car, the route goes to the lane ahead unless that's this much further.")]
    public float turnaroundMetres = 12f;

    public struct Spot
    {
        public Vector2 center;
        public Vector2 into;   // unit vector from its aisle into the spot
        public int aisle;      // the aisle it opens onto
        public bool occupied;
    }

    public readonly List<Spot> spots = new List<Spot>();
    public readonly List<Box2> parked = new List<Box2>();
    public readonly List<Box2> walls = new List<Box2>();
    readonly List<Box2> obstacles = new List<Box2>();   // parked cars first (same indices), then walls
    readonly List<bool> gone = new List<bool>();         // parked cars knocked flying (maniac mode)

    /// <summary>
    /// A parked car was hit by the maniac's wedge and launched: its index in parked, its velocity
    /// (lot space: x, up, z, m/s) and its spin (lot-space axis x degrees per second). It stops being
    /// an obstacle at once; the flight itself is only drawn (ParkingView).
    /// </summary>
    public event System.Action<int, Vector3, Vector3> Launched;

    public bool IsGone(int i) => gone[i];

    public int Target { get; private set; }
    public Spot TargetSpot => spots[Target];
    public float Width { get; private set; }
    public float Height { get; private set; }
    public float Aisle { get; private set; }
    public float SpotWidth { get; private set; }
    public int Bays { get; private set; }
    public int Cols { get; private set; }
    /// <summary>Goes up every time a lot is generated, so the view knows to redraw.</summary>
    public int Version { get; private set; }

    /// <summary>What kind of start the last Spawn gave, for the training stats.</summary>
    public string LastStart { get; private set; } = "";

    /// <summary>Distance from the rear axle (the car model's reference point) to the middle of the car.</summary>
    public const float AxleToCentre = 1.3f;

    public float AisleZ(int i) => i * (Aisle + 2f * spotDepth) + Aisle * 0.5f;

    public int NearestAisle(float z) =>
        Mathf.Clamp(Mathf.RoundToInt((z - Aisle * 0.5f) / (Aisle + 2f * spotDepth)), 0, Bays);

    public static float HeadingOf(Vector2 v) => Mathf.Atan2(v.x, v.y) * Mathf.Rad2Deg;

    /// <summary>The car's box for a rear-axle position and heading.</summary>
    public Box2 CarBox(Vector2 axle, float heading)
    {
        float h = heading * Mathf.Deg2Rad;
        return new Box2(axle + new Vector2(Mathf.Sin(h), Mathf.Cos(h)) * AxleToCentre, carWidth * 0.5f, carLength * 0.5f, heading);
    }

    public Box2 TargetBox(float margin)
    {
        var s = TargetSpot;
        return new Box2(s.center, SpotWidth * 0.5f + margin, spotDepth * 0.5f + margin, HeadingOf(s.into));
    }

    public void Generate(float difficulty)
    {
        float d = Mathf.Clamp01(difficulty);
        float L = spotDepth;
        Aisle = Mathf.Lerp(aisleWidth.x, aisleWidth.y, d);
        SpotWidth = Mathf.Lerp(spotWidth.x, spotWidth.y, d);
        Bays = d < 0.25f ? 1 : Random.Range(1, Mathf.RoundToInt(Mathf.Lerp(1f, maxBays, d)) + 1);
        int cmin = Mathf.RoundToInt(Mathf.Lerp(colsEasy.x, colsHard.x, d));
        int cmax = Mathf.RoundToInt(Mathf.Lerp(colsEasy.y, colsHard.y, d));
        Cols = Random.Range(cmin, cmax + 1);
        Width = 2f * Aisle + Cols * SpotWidth;
        Height = (Bays + 1) * Aisle + 2f * L * Bays;

        spots.Clear();
        for (int b = 0; b < Bays; b++)
        {
            float baseZ = Aisle + b * (Aisle + 2f * L);
            for (int row = 0; row < 2; row++)
                for (int c = 0; c < Cols; c++)
                {
                    float cx = Aisle + (c + 0.5f) * SpotWidth;
                    spots.Add(row == 0
                        ? new Spot { center = new Vector2(cx, baseZ + L * 0.5f), into = Vector2.up, aisle = b }
                        : new Spot { center = new Vector2(cx, baseZ + L * 1.5f), into = Vector2.down, aisle = b + 1 });
                }
        }
        Target = Random.Range(0, spots.Count);

        // Parked cars, jittered a little inside their own spots (never over a line).
        float fill = fillHard * d;
        parked.Clear();
        for (int i = 0; i < spots.Count; i++)
        {
            if (i == Target || Random.value >= fill) continue;
            var s = spots[i];
            s.occupied = true;
            spots[i] = s;

            float ang = Random.Range(-1f, 1f) * Mathf.Lerp(1f, 5f, d);
            float ar = Mathf.Abs(ang) * Mathf.Deg2Rad;
            float rotExtra = carLength * 0.5f * Mathf.Sin(ar) + carWidth * 0.5f * (1f - Mathf.Cos(ar));
            float latMax = Mathf.Max(0f, (SpotWidth - carWidth) * 0.5f - 0.08f - rotExtra) * Mathf.Lerp(0.3f, 1f, d);
            float lat = Random.Range(-latMax, latMax);
            float dep = Random.Range(-0.4f, 0.4f);
            float baseHeading = HeadingOf(s.into) + (Random.value < 0.5f ? 180f : 0f); // nose in or tail in
            parked.Add(new Box2(s.center + new Vector2(lat, 0f) + s.into * dep, carWidth * 0.5f, carLength * 0.5f, baseHeading + ang));
        }

        float t = wallThickness, W = Width, H = Height;
        walls.Clear();
        walls.Add(new Box2(new Vector2(-t * 0.5f, H * 0.5f), t * 0.5f, H * 0.5f + t, 0f));
        walls.Add(new Box2(new Vector2(W + t * 0.5f, H * 0.5f), t * 0.5f, H * 0.5f + t, 0f));
        walls.Add(new Box2(new Vector2(W * 0.5f, -t * 0.5f), W * 0.5f + t, t * 0.5f, 0f));
        walls.Add(new Box2(new Vector2(W * 0.5f, H + t * 0.5f), W * 0.5f + t, t * 0.5f, 0f));

        gone.Clear();
        for (int i = 0; i < parked.Count; i++) gone.Add(false);
        obstacles.Clear();
        obstacles.AddRange(parked);
        obstacles.AddRange(walls);
        Version++;
    }

    public bool Blocked(in Box2 box)
    {
        for (int i = 0; i < obstacles.Count; i++)
        {
            if (i < gone.Count && gone[i]) continue;
            if (Box2.Overlap(box, obstacles[i])) return true;
        }
        return false;
    }

    public bool HitsWall(in Box2 box)
    {
        for (int i = 0; i < walls.Count; i++)
            if (Box2.Overlap(box, walls[i])) return true;
        return false;
    }

    /// <summary>Indices of the parked cars (still on the ground) that a box overlaps.</summary>
    public void OverlappingParked(in Box2 box, List<int> into)
    {
        into.Clear();
        for (int i = 0; i < parked.Count; i++)
            if (!gone[i] && Box2.Overlap(box, parked[i])) into.Add(i);
    }

    public void Launch(int i, Vector3 velocity, Vector3 spin)
    {
        if (gone[i]) return;
        gone[i] = true;
        Launched?.Invoke(i, velocity, spin);
    }

    public float Ray(Vector2 origin, Vector2 dir, float range)
    {
        float best = range;
        for (int i = 0; i < obstacles.Count; i++)
        {
            if (i < gone.Count && gone[i]) continue;
            float t = obstacles[i].Ray(origin, dir, best);
            if (t < best) best = t;
        }
        return best;
    }

    /// <summary>
    /// Driving distance from p (the car's middle) to the middle of the target spot, and the next two
    /// points on the way. Inside the band of the target's aisle (the aisle plus the rows opening onto
    /// it) it's "along the aisle, then in"; anywhere else it goes round by the nearer end lane.
    /// </summary>
    public float Route(Vector2 p, out Vector2 w1, out Vector2 w2, float heading = float.NaN)
    {
        var s = TargetSpot;
        float zt = AisleZ(s.aisle);
        var entry = new Vector2(s.center.x, zt);

        if (Mathf.Abs(p.y - zt) < Aisle * 0.5f + spotDepth)
        {
            float lat = Mathf.Abs(p.x - s.center.x);
            float dep = Mathf.Abs(Vector2.Dot(s.center - p, s.into));
            w1 = Vector2.Dot(p - entry, s.into) <= 0f ? entry : s.center;
            w2 = s.center;
            return lat + dep;
        }

        float tail = Aisle * 0.5f + spotDepth * 0.5f;
        int ca = NearestAisle(p.y);
        float best = float.MaxValue;
        w1 = w2 = entry;
        for (int side = 0; side < 2; side++)
        {
            float lx = side == 0 ? Aisle * 0.5f : Width - Aisle * 0.5f;
            bool inLane = side == 0 ? p.x < Aisle : p.x > Width - Aisle;
            Vector2 a = inLane ? p : new Vector2(lx, AisleZ(ca));
            Vector2 b = new Vector2(lx, zt);
            float dist = (p - a).magnitude + (a - b).magnitude + (b - entry).magnitude + tail;
            Vector2 first = inLane ? b : a;
            if (!float.IsNaN(heading))
            {
                // Turning round costs: if this way starts behind the car, charge a three-point turn
                Vector2 to = first - p;
                float len = to.magnitude;
                float hr = heading * Mathf.Deg2Rad;
                if (len > 3f && Vector2.Dot(to / len, new Vector2(Mathf.Sin(hr), Mathf.Cos(hr))) < -0.3f)
                    dist += turnaroundMetres;
            }
            if (dist < best)
            {
                best = dist;
                w1 = first;
                w2 = inLane ? entry : b;
            }
        }
        return best;
    }

    /// <summary>
    /// A start for the car (rear axle and heading).
    /// Below difficulty 0.3 it often starts lined up in front of the spot (always at 0, never from 0.3),
    /// pointing in, or for reverseInChance of them pointing away so it has to back in: the on-ramp,
    /// because a random driver parks from there (~43% nose in, ~29% reversing).
    /// From 0.35, some starts are tight (tightChance x 0.25 at 0.35, ramping to tightChance at 1): hugging the spot's side of its aisle, beside or just
    /// past it, where no single forward swing gets in (checked: 0 of 200), so it has to back up or
    /// reverse in. Otherwise, below 0.35 it starts in the target's own aisle, close by; above that
    /// it's more and more often anywhere in the lot.
    /// </summary>
    public void Spawn(float difficulty, out Vector2 axle, out float heading)
    {
        float d = Mathf.Clamp01(difficulty);
        var s = TargetSpot;
        float A = Aisle;
        axle = Vector2.zero; heading = 0f;

        if (Random.value < 1f - d / 0.3f)
        {
            float t = Mathf.Clamp01(d / 0.3f);
            for (int tries = 0; tries < 50; tries++)
            {
                float back = Random.Range(1f, Mathf.Lerp(3f, 6f, t)) + spotDepth * 0.5f; // middle of the car, out from the spot's middle
                float lat = Random.Range(-1f, 1f) * Mathf.Lerp(0.4f, 1.5f, t);
                heading = HeadingOf(s.into) + Random.Range(-1f, 1f) * Mathf.Lerp(10f, 45f, t);
                bool away = Random.value < reverseInChance;
                if (away) heading += 180f;   // facing away: back straight in
                LastStart = away ? "Lined up facing away" : "Lined up";
                Vector2 centre = s.center + new Vector2(lat, 0f) - s.into * back;
                float hr = heading * Mathf.Deg2Rad;
                axle = centre - new Vector2(Mathf.Sin(hr), Mathf.Cos(hr)) * AxleToCentre;
                if (!Blocked(CarBox(axle, heading))) return;
            }
        }

        if (d >= 0.35f && Random.value < tightChance * Mathf.Lerp(0.25f, 1f, Mathf.Clamp01((d - 0.35f) / 0.65f)))
        {
            LastStart = "Tight";
            for (int tries = 0; tries < 50; tries++)
            {
                heading = (Random.value < 0.5f ? 90f : -90f) + Random.Range(-5f, 5f);
                float along = heading > 0f ? 1f : -1f;
                float tt = Mathf.Clamp01((d - 0.35f) / 0.65f);
                // beside the spot, or past it: lots of room to reverse in at first, then less
                float x = s.center.x + along * Random.Range(Mathf.Lerp(2f, -1f, tt), Mathf.Lerp(7f, 4f, tt));
                float z = AisleZ(s.aisle) + s.into.y * (A * 0.5f - 1.3f);          // hugging the spot's side of the aisle
                float hr = heading * Mathf.Deg2Rad;
                axle = new Vector2(x, z) - new Vector2(Mathf.Sin(hr), Mathf.Cos(hr)) * AxleToCentre;
                if (x > A * 0.5f && x < Width - A * 0.5f && !Blocked(CarBox(axle, heading))) return;
            }
        }

        for (int tries = 0; tries < 50; tries++)
        {
            float x, z;
            bool far = d >= 0.35f && Random.value < (d - 0.35f) / 0.65f;
            LastStart = far ? "Anywhere" : "Same aisle";
            if (!far)
            {
                float win = Mathf.Lerp(6f, 18f, Mathf.Clamp01(d / 0.35f));
                x = Mathf.Clamp(s.center.x + Random.Range(-win, win), A * 0.5f, Width - A * 0.5f);
                z = AisleZ(s.aisle) + Random.Range(-0.15f, 0.15f) * A;
                heading = (Random.value < 0.5f ? 90f : -90f) + Random.Range(-15f, 15f);
            }
            else if (Random.value < 0.7f)
            {
                x = Random.Range(A * 0.5f, Width - A * 0.5f);
                z = AisleZ(Random.Range(0, Bays + 1)) + Random.Range(-0.15f, 0.15f) * A;
                heading = (Random.value < 0.5f ? 90f : -90f) + Random.Range(-15f, 15f);
            }
            else
            {
                x = (Random.value < 0.5f ? A * 0.5f : Width - A * 0.5f) + Random.Range(-0.15f, 0.15f) * A;
                z = Random.Range(A * 0.5f + 1f, Height - A * 0.5f - 1f);
                heading = (Random.value < 0.5f ? 0f : 180f) + Random.Range(-15f, 15f);
            }
            if (far)
            {
                // Mostly face a way the route can be driven forwards; wrong-way starts (which need a
                // turnaround) come in gradually, 10% -> 30%
                Route(new Vector2(x, z), out Vector2 first, out _, heading);
                Vector2 to = first - new Vector2(x, z);
                float hr0 = heading * Mathf.Deg2Rad;
                if (to.magnitude > 3f && Vector2.Dot(to.normalized, new Vector2(Mathf.Sin(hr0), Mathf.Cos(hr0))) < -0.3f
                    && Random.value >= Mathf.Lerp(0.1f, 0.3f, Mathf.Clamp01((d - 0.35f) / 0.65f)))
                    heading += 180f;
            }
            // (x, z) is where the middle of the car goes; the car model's reference is its rear axle
            float h = heading * Mathf.Deg2Rad;
            Vector2 fwd = new Vector2(Mathf.Sin(h), Mathf.Cos(h));
            axle = new Vector2(x, z) - fwd * AxleToCentre;
            // never nose-to-curb: at least 6 m clear ahead of the bumper (tight starts teach reversing out)
            if (!Blocked(CarBox(axle, heading)) && Ray(new Vector2(x, z), fwd, 30f) - carLength * 0.5f >= 6f) return;
        }
    }
}
