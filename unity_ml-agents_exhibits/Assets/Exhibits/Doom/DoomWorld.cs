using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The doom clone's world: a top-down 2D simulation (x right, y = Unity's z forward).
/// Plain C# with no Unity physics, so the same rules can be copied into JavaScript.
///
/// Levels are 1-3 squares in a line or an L. Each next square sits on one side of the
/// previous one, slid along that side by up to half a square, and the whole shared edge is
/// open. Each square is split 3 x 3; things spawn on its four corner cells and its centre.
/// The agent starts in the first square, the exit is in the last.
/// The exit is locked until every enemy is dead.
/// One Step() = 1/50 s.
/// </summary>
public class DoomWorld
{
    // ---- Rules (mirror these in JS) ----
    public const float Dt = 0.02f;
    public const float SquareSize = 8f;
    public const float AgentRadius = 0.35f, EnemyRadius = 0.4f, PickupRadius = 0.3f, ExitRadius = 0.6f;
    public const float Accel = 18f, BackAccel = 10f, StrafeAccel = 14f, TurnRate = 3f, Drag = 4f;  // top speed 4.5
    public const float EnemyAccel = 12f, EnemyDrag = 4f, SightRange = 10f;                         // top speed 3 x speed
    public const float ContactDamage = 20f, HitCooldown = 0.6f;
    public const int EnemyHealth = 2;
    public const float FireCooldown = 0.35f, FireRange = 14f;
    public const float PickupHeal = 30f, MaxHealth = 100f;
    public const int Rays = 15;
    public const float RayFov = 120f * Mathf.Deg2Rad, RayLength = 16f;
    public const int ObservationSize = Rays * 5 + 15;   // 90
    public const float MaxEnemies = 3f;                 // for normalising "enemies left"

    public class Enemy { public Vector2 p, v; public int hp; public float hitCooldown; public bool alive, chasing; }
    public class Pickup { public Vector2 p; public bool taken; }

    // ---- Level ----
    public readonly List<Vector2> squares = new List<Vector2>();   // centres
    public readonly List<Vector4> walls = new List<Vector4>();     // segments (x1, y1, x2, y2)
    public readonly List<Vector2> openings = new List<Vector2>();  // middle of each shared edge
    public Vector2 exit;
    float[] pathAfter;                                             // walking distance from openings[k] to the exit

    // ---- State ----
    public Vector2 agentPos, agentVel;
    public float heading;                                          // radians, 0 = facing +y, positive turns right
    public float health, fireCooldown;
    public readonly List<Enemy> enemies = new List<Enemy>();
    public readonly List<Pickup> pickups = new List<Pickup>();

    // ---- Events from the last Step (for rewards and visuals) ----
    public float damageTaken;
    public int kills;
    public bool reachedExit, died, fired;
    public Vector2 shotEnd;

    public int EnemiesLeft { get { int n = 0; foreach (var e in enemies) if (e.alive) n++; return n; } }
    public bool ExitOpen => EnemiesLeft == 0;

    public Vector2 Forward => new Vector2(Mathf.Sin(heading), Mathf.Cos(heading));
    public Vector2 Right => new Vector2(Mathf.Cos(heading), -Mathf.Sin(heading));

    static readonly Vector2[] Dirs = { new Vector2(1, 0), new Vector2(-1, 0), new Vector2(0, 1), new Vector2(0, -1) };

    // ================================================================ level generation

    /// <param name="squareCount">1 to 3</param>
    /// <param name="stagger">0 = squares line up, 1 = slid by up to half a square</param>
    public void Generate(System.Random rng, int squareCount, int enemyCount, int pickupCount, float stagger)
    {
        squareCount = Mathf.Clamp(squareCount, 1, 3);
        for (int attempt = 0; attempt < 30; attempt++)
        {
            squares.Clear();
            squares.Add(Vector2.zero);
            Vector2 d = Dirs[rng.Next(4)];
            for (int i = 1; i < squareCount; i++)
            {
                if (i == 2 && rng.NextDouble() < 0.5) d = new Vector2(d.y, d.x) * (rng.NextDouble() < 0.5 ? 1 : -1);   // turn: an L
                float slide = attempt < 25 ? (float)(rng.NextDouble() - 0.5) * SquareSize * stagger : 0f;
                Vector2 perp = new Vector2(Mathf.Abs(d.y), Mathf.Abs(d.x));
                squares.Add(squares[i - 1] + d * SquareSize + perp * slide);
            }
            if (squareCount < 3 || !Overlap(squares[0], squares[2])) break;
        }

        BuildWalls();

        // Spawn spots: corner cells and centre of each square's 3 x 3 grid
        var spots = new List<(int sq, Vector2 p)>();
        float c = SquareSize / 3f;
        for (int s = 0; s < squares.Count; s++)
        {
            spots.Add((s, squares[s]));
            spots.Add((s, squares[s] + new Vector2(-c, -c))); spots.Add((s, squares[s] + new Vector2(c, -c)));
            spots.Add((s, squares[s] + new Vector2(-c, c))); spots.Add((s, squares[s] + new Vector2(c, c)));
        }
        var free = new List<(int sq, Vector2 p)>(spots);
        (int sq, Vector2 p) Take(System.Predicate<int> inSquare)
        {
            var options = free.FindAll(x => inSquare(x.sq));
            if (options.Count == 0) options = free;
            var pick = options[rng.Next(options.Count)];
            free.Remove(pick);
            return pick;
        }

        int last = squares.Count - 1;
        var start = Take(s => s == 0);
        agentPos = start.p; agentVel = Vector2.zero;
        heading = (float)(rng.NextDouble() * 2 - 1) * Mathf.PI;
        health = MaxHealth; fireCooldown = 0f;
        exit = Take(s => s == last).p;
        BuildPath();
        // Spots right next to the agent are off-limits for enemies, so he isn't hit on spawn
        free.RemoveAll(x => (x.p - agentPos).magnitude < c * 1.5f);

        enemies.Clear();
        for (int i = 0; i < enemyCount && free.Count > 0; i++)
        {
            var e = Take(s => last == 0 || s > 0);   // in the way: past the first square when there is one
            enemies.Add(new Enemy { p = e.p, v = Vector2.zero, hp = EnemyHealth, alive = true });
        }
        pickups.Clear();
        for (int i = 0; i < pickupCount && free.Count > 0; i++)
            pickups.Add(new Pickup { p = Take(s => true).p });

        ClearEvents();
    }

    static bool Overlap(Vector2 a, Vector2 b) =>
        Mathf.Abs(a.x - b.x) < SquareSize - 1e-3f && Mathf.Abs(a.y - b.y) < SquareSize - 1e-3f;

    void BuildWalls()
    {
        walls.Clear();
        openings.Clear();
        float h = SquareSize / 2f;
        for (int i = 0; i < squares.Count; i++)
        {
            Vector2 c = squares[i];
            for (int side = 0; side < 4; side++)
            {
                Vector2 n = Dirs[side];
                bool alongY = n.x != 0f;             // the side's edge runs along y
                float fixedCoord = alongY ? c.x + n.x * h : c.y + n.y * h;
                float lo = (alongY ? c.y : c.x) - h, hi = (alongY ? c.y : c.x) + h;
                float holeLo = 0f, holeHi = 0f; bool hole = false;
                foreach (int j in new[] { i - 1, i + 1 })
                {
                    if (j < 0 || j >= squares.Count) continue;
                    Vector2 o = squares[j];
                    Vector2 rel = o - c;
                    bool across = alongY ? Mathf.Abs(rel.x - n.x * SquareSize) < 1e-3f : Mathf.Abs(rel.y - n.y * SquareSize) < 1e-3f;
                    if (!across) continue;
                    float olo = (alongY ? o.y : o.x) - h, ohi = (alongY ? o.y : o.x) + h;
                    holeLo = Mathf.Max(lo, olo); holeHi = Mathf.Min(hi, ohi);
                    hole = holeHi > holeLo;
                    if (hole && j == i + 1)
                    {
                        float mid = (holeLo + holeHi) / 2f;
                        openings.Add(alongY ? new Vector2(fixedCoord, mid) : new Vector2(mid, fixedCoord));
                    }
                }
                void Seg(float a, float b)
                {
                    if (b - a < 1e-3f) return;
                    walls.Add(alongY ? new Vector4(fixedCoord, a, fixedCoord, b) : new Vector4(a, fixedCoord, b, fixedCoord));
                }
                if (hole) { Seg(lo, holeLo); Seg(holeHi, hi); }
                else Seg(lo, hi);
            }
        }
    }

    void BuildPath()
    {
        int n = openings.Count;
        pathAfter = new float[n];
        float acc = 0f;
        for (int k = n - 1; k >= 0; k--)
        {
            Vector2 next = k == n - 1 ? exit : openings[k + 1];
            acc += (next - openings[k]).magnitude;
            pathAfter[k] = acc;
        }
    }

    public int SquareOf(Vector2 p)
    {
        float h = SquareSize / 2f + 1e-3f;
        int best = 0; float bestD = float.MaxValue;
        for (int i = squares.Count - 1; i >= 0; i--)
        {
            Vector2 d = p - squares[i];
            if (Mathf.Abs(d.x) <= h && Mathf.Abs(d.y) <= h) return i;
            float m = Mathf.Max(Mathf.Abs(d.x), Mathf.Abs(d.y));
            if (m < bestD) { bestD = m; best = i; }
        }
        return best;
    }

    /// <summary>The next place to walk to: the opening into the next square, or the exit.</summary>
    public Vector2 NextWaypoint(Vector2 p)
    {
        int k = SquareOf(p);
        return k < openings.Count ? openings[k] : exit;
    }

    /// <summary>Walking distance to the exit through the openings.</summary>
    public float PathDistance(Vector2 p)
    {
        int k = SquareOf(p);
        if (k >= openings.Count) return (exit - p).magnitude;
        return (openings[k] - p).magnitude + pathAfter[k];
    }

    /// <summary>Walking distance between any two points, through the openings between their squares.</summary>
    public float PathBetween(Vector2 a, Vector2 b)
    {
        int ka = SquareOf(a), kb = SquareOf(b);
        if (ka == kb) return (b - a).magnitude;
        int step = kb > ka ? 1 : -1;
        float total = 0f; Vector2 at = a;
        for (int k = ka; k != kb; k += step)
        {
            Vector2 door = openings[step > 0 ? k : k - 1];
            total += (door - at).magnitude; at = door;
        }
        return total + (b - at).magnitude;
    }

    /// <summary>The living enemy with the shortest walk, or null.</summary>
    public Enemy NearestEnemy(out float walk)
    {
        Enemy best = null; walk = float.MaxValue;
        foreach (var e in enemies)
        {
            if (!e.alive) continue;
            float d = PathBetween(agentPos, e.p);
            if (d < walk) { walk = d; best = e; }
        }
        return best;
    }

    /// <summary>Where to walk next toward a point: the next opening on the way, or the point itself.</summary>
    public Vector2 NextStepToward(Vector2 target)
    {
        int ka = SquareOf(agentPos), kb = SquareOf(target);
        if (ka == kb) return target;
        return openings[kb > ka ? ka : ka - 1];
    }

    // ================================================================ simulation

    void ClearEvents() { damageTaken = 0f; kills = 0; reachedExit = false; died = false; fired = false; }

    /// <param name="move">0 none, 1 forward, 2 back</param>
    /// <param name="turn">0 none, 1 left, 2 right</param>
    /// <param name="strafe">0 none, 1 left, 2 right</param>
    /// <param name="fire">0 hold, 1 fire</param>
    public void Step(int move, int turn, int strafe, int fire, float enemySpeed)
    {
        damageTaken = 0f; kills = 0; fired = false;

        // Agent
        if (turn == 1) heading -= TurnRate * Dt; else if (turn == 2) heading += TurnRate * Dt;
        if (heading > Mathf.PI) heading -= 2f * Mathf.PI; else if (heading < -Mathf.PI) heading += 2f * Mathf.PI;
        float thrust = move == 1 ? Accel : move == 2 ? -BackAccel : 0f;
        float slide = strafe == 1 ? -StrafeAccel : strafe == 2 ? StrafeAccel : 0f;
        agentVel += (Forward * thrust + Right * slide) * Dt;
        agentVel *= Mathf.Exp(-Drag * Dt);
        agentPos += agentVel * Dt;
        CollideWalls(ref agentPos, ref agentVel, AgentRadius);

        // Shooting: a hitscan along the heading, stopped by walls
        fireCooldown = Mathf.Max(0f, fireCooldown - Dt);
        if (fire == 1 && fireCooldown <= 0f)
        {
            fireCooldown = FireCooldown;
            fired = true;
            Vector2 f = Forward;
            float tWall = CastWalls(agentPos, f, FireRange);
            Enemy hit = null; float tHit = tWall;
            foreach (var e in enemies)
            {
                if (!e.alive) continue;
                float t = CastCircle(agentPos, f, e.p, EnemyRadius);
                if (t >= 0f && t < tHit) { tHit = t; hit = e; }
            }
            shotEnd = agentPos + f * tHit;
            if (hit != null && --hit.hp <= 0) { hit.alive = false; kills++; }
        }

        // Enemies: chase on sight, otherwise drift to a stop
        foreach (var e in enemies)
        {
            if (!e.alive) continue;
            e.hitCooldown = Mathf.Max(0f, e.hitCooldown - Dt);
            Vector2 toAgent = agentPos - e.p;
            float dist = toAgent.magnitude;
            e.chasing = dist < SightRange && LineOfSight(e.p, agentPos);
            if (e.chasing && dist > 1e-4f) e.v += toAgent / dist * (EnemyAccel * enemySpeed * Dt);
            e.v *= Mathf.Exp(-EnemyDrag * Dt);
            e.p += e.v * Dt;
            CollideWalls(ref e.p, ref e.v, EnemyRadius);

            // Contact: push apart, and hurt the agent
            toAgent = agentPos - e.p;
            dist = toAgent.magnitude;
            float minD = AgentRadius + EnemyRadius;
            if (dist < minD && dist > 1e-4f)
            {
                Vector2 n = toAgent / dist;
                float overlap = minD - dist;
                agentPos += n * (overlap * 0.5f); e.p -= n * (overlap * 0.5f);
                if (e.hitCooldown <= 0f)
                {
                    e.hitCooldown = HitCooldown;
                    health -= ContactDamage; damageTaken += ContactDamage;
                    agentVel += n * 3f;   // knockback
                }
            }
        }
        // Enemies don't stack on top of each other
        for (int i = 0; i < enemies.Count; i++)
            for (int j = i + 1; j < enemies.Count; j++)
            {
                var a = enemies[i]; var b = enemies[j];
                if (!a.alive || !b.alive) continue;
                Vector2 d = b.p - a.p; float m = d.magnitude, minD = EnemyRadius * 2f;
                if (m < minD && m > 1e-4f) { Vector2 n = d / m * ((minD - m) * 0.5f); a.p -= n; b.p += n; }
            }
        CollideWalls(ref agentPos, ref agentVel, AgentRadius);

        // Pickups
        foreach (var p in pickups)
            if (!p.taken && (p.p - agentPos).magnitude < AgentRadius + PickupRadius)
            {
                p.taken = true;
                health = Mathf.Min(MaxHealth, health + PickupHeal);
            }

        if (ExitOpen && (exit - agentPos).magnitude < AgentRadius + ExitRadius) reachedExit = true;
        if (health <= 0f) died = true;
    }

    void CollideWalls(ref Vector2 p, ref Vector2 v, float r)
    {
        foreach (var w in walls)
        {
            Vector2 a = new Vector2(w.x, w.y), b = new Vector2(w.z, w.w);
            Vector2 ab = b - a;
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude);
            Vector2 q = a + ab * t;
            Vector2 d = p - q;
            float m = d.magnitude;
            if (m < r && m > 1e-6f)
            {
                Vector2 n = d / m;
                p += n * (r - m);
                float into = Vector2.Dot(v, n);
                if (into < 0f) v -= n * into;
            }
        }
    }

    static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;

    /// <summary>Distance along a unit ray to the first wall, or maxT.</summary>
    public float CastWalls(Vector2 o, Vector2 d, float maxT)
    {
        float best = maxT;
        foreach (var w in walls)
        {
            Vector2 a = new Vector2(w.x, w.y), e = new Vector2(w.z - w.x, w.w - w.y);
            float den = Cross(d, e);
            if (Mathf.Abs(den) < 1e-8f) continue;
            Vector2 ao = a - o;
            float t = Cross(ao, e) / den, u = Cross(ao, d) / den;
            if (t >= 0f && u >= 0f && u <= 1f && t < best) best = t;
        }
        return best;
    }

    /// <summary>Distance along a unit ray to a circle, or -1.</summary>
    public static float CastCircle(Vector2 o, Vector2 d, Vector2 c, float r)
    {
        Vector2 oc = o - c;
        float b = Vector2.Dot(oc, d), cc = Vector2.Dot(oc, oc) - r * r;
        float disc = b * b - cc;
        if (disc < 0f) return -1f;
        float s = Mathf.Sqrt(disc);
        float t = -b - s;
        if (t < 0f) t = -b + s < 0f ? -1f : 0f;
        return t;
    }

    public bool LineOfSight(Vector2 a, Vector2 b)
    {
        Vector2 d = b - a; float m = d.magnitude;
        if (m < 1e-4f) return true;
        return CastWalls(a, d / m, m) >= m - 1e-3f;
    }

    // ================================================================ senses

    Vector2 ToLocal(Vector2 v) => new Vector2(Vector2.Dot(v, Right), Vector2.Dot(v, Forward));

    /// <summary>
    /// 90 numbers. 15 rays across 120 degrees, left to right, each: distance (0..1) and what it hit
    /// (wall, enemy, health, exit as one-hot; all zero if nothing). Then: health, weapon ready,
    /// velocity (his frame), the next waypoint to the exit (his frame, unit direction + distance),
    /// the exit (his frame, unit direction + distance), exit open (0/1), enemies left (0..1), and
    /// the next step toward the nearest enemy (his frame, unit direction + walking distance).
    /// </summary>
    public void Observe(float[] o)
    {
        int i = 0;
        for (int r = 0; r < Rays; r++)
        {
            float a = heading + (r / (float)(Rays - 1) - 0.5f) * RayFov;
            Vector2 d = new Vector2(Mathf.Sin(a), Mathf.Cos(a));
            float best = CastWalls(agentPos, d, RayLength);
            int kind = best < RayLength ? 0 : -1;
            foreach (var e in enemies)
            {
                if (!e.alive) continue;
                float t = CastCircle(agentPos, d, e.p, EnemyRadius);
                if (t >= 0f && t < best) { best = t; kind = 1; }
            }
            foreach (var p in pickups)
            {
                if (p.taken) continue;
                float t = CastCircle(agentPos, d, p.p, PickupRadius);
                if (t >= 0f && t < best) { best = t; kind = 2; }
            }
            float te = CastCircle(agentPos, d, exit, ExitRadius);
            if (te >= 0f && te < best) { best = te; kind = 3; }

            o[i++] = best / RayLength;
            for (int k = 0; k < 4; k++) o[i++] = kind == k ? 1f : 0f;
        }
        o[i++] = health / MaxHealth;
        o[i++] = fireCooldown <= 0f ? 1f : 0f;
        Vector2 vel = ToLocal(agentVel) / 4.5f;
        o[i++] = vel.x; o[i++] = vel.y;
        Vector2 wp = ToLocal(NextWaypoint(agentPos) - agentPos);
        float wpd = wp.magnitude;
        o[i++] = wpd > 1e-4f ? wp.x / wpd : 0f; o[i++] = wpd > 1e-4f ? wp.y / wpd : 0f; o[i++] = Mathf.Min(1f, wpd / (SquareSize * 1.5f));
        Vector2 ex = ToLocal(exit - agentPos);
        float exd = ex.magnitude;
        o[i++] = exd > 1e-4f ? ex.x / exd : 0f; o[i++] = exd > 1e-4f ? ex.y / exd : 0f; o[i++] = Mathf.Min(1f, exd / (SquareSize * 3f));

        o[i++] = ExitOpen ? 1f : 0f;
        o[i++] = EnemiesLeft / MaxEnemies;
        var target = NearestEnemy(out float walk);
        if (target != null)
        {
            Vector2 to = ToLocal(NextStepToward(target.p) - agentPos);
            float m = to.magnitude;
            o[i++] = m > 1e-4f ? to.x / m : 0f; o[i++] = m > 1e-4f ? to.y / m : 0f; o[i++] = Mathf.Min(1f, walk / (SquareSize * 3f));
        }
        else { o[i++] = 0f; o[i++] = 0f; o[i++] = 0f; }
    }
}
