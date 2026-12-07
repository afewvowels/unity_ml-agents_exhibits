using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Doom Clone, level 2: a top-down 2D simulation (x right, y = Unity's z forward).
/// Plain C# with no Unity physics, copied line for line into the website's core-v2.js.
///
/// What's new since level 1 (DoomWorld):
/// - Levels are 1-6 squares that grow as a tree: a corridor of rooms, plus dead ends.
///   Rooms open only into their neighbours in the tree, through the whole shared edge.
/// - Two kinds of enemy: chasers (melee, 4 pistol shots) and imps (keep their distance,
///   strafe, and throw fireballs; 3 pistol shots).
/// - Three guns, chosen by the fire action itself: pistol (endless ammo), shotgun (5 pellets),
///   rocket launcher (a projectile with splash damage, which can hurt him too).
///   Shotgun and rocket ammo is capped at 10; their pickups give 10, a health pack gives 5 to each.
/// - A power-up: 10 seconds of invulnerability, endless ammo and 1.5x speed.
/// The exit stays locked until every enemy is dead. One Step() = 1/50 s.
/// </summary>
public class DoomV2World
{
    // ---- Rules (mirror these in JS) ----
    public const float Dt = 0.02f;
    public const float SquareSize = 8f;
    public const float AgentRadius = 0.35f, EnemyRadius = 0.4f, PickupRadius = 0.3f, ExitRadius = 0.6f;
    public const float FireballRadius = 0.25f, FireballSeeRadius = 0.5f, RocketRadius = 0.15f;
    // The agent (top speed 4.5; 6.75 when powered up)
    public const float Accel = 18f, BackAccel = 10f, StrafeAccel = 14f, TurnRate = 3f, Drag = 4f, PowerSpeed = 1.5f;
    public const float MaxHealth = 100f, PickupHeal = 30f;
    // Enemies
    public const float EnemyDrag = 4f, SightRange = 10f, ContactDamage = 20f, HitCooldown = 0.6f;
    public const float ChaserAccel = 12f, ChaserHealth = 4f;
    public const float ImpAccel = 8f, ImpHealth = 3f, ImpNear = 4.5f, ImpFar = 8f, ImpStrafeTime = 1.5f;
    public const float ImpFireCooldown = 1.8f, ImpFirstShot = 1.0f, ImpFireRange = 12f;
    public const float FireballSpeed = 6f, FireballDamage = 15f, FireballLife = 3f;
    // Guns: 0 pistol, 1 shotgun, 2 rocket launcher
    public const float PistolCooldown = 0.35f, PistolRange = 14f;
    public const float ShotgunCooldown = 0.8f, ShotgunSpread = 0.25f, ShotgunRange = 9f;
    public const int ShotgunPellets = 5;
    public const float RocketCooldown = 1.0f, RocketSpeed = 14f, RocketLife = 1.2f, Splash = 2.5f, RocketDamage = 8f, RocketSelfDamage = 60f;
    public const int AmmoCap = 10, WeaponPickupAmmo = 10, HealthPickupAmmo = 5;
    public const float PowerTime = 10f;
    // Senses
    public const int Rays = 15, RayKinds = 8;
    public const float RayFov = 120f * Mathf.Deg2Rad, RayLength = 16f;
    public const float MaxEnemies = 6f, WalkNorm = 40f, VelNorm = 6.75f;
    public const int ObservationSize = Rays * (1 + RayKinds) + 30;   // 165

    // Pickup kinds (SHOTGUN and ROCKET are also the gun numbers)
    public const int Health = 0, Shotgun = 1, Rocket = 2, Power = 3;

    /// <summary>What a level holds. The curriculum sets these.</summary>
    public struct Level
    {
        public int minSquares, maxSquares;
        public float branching;     // 0 = one corridor, 1 = bushy
        public int chasers, imps, health, shotguns, rockets, powerups;
        public float stagger;       // 0 = squares line up, 1 = slid by up to half a square
    }
    public static readonly Level FullGame = new Level
    {
        minSquares = 4, maxSquares = 6, branching = 0.5f, chasers = 3, imps = 2,
        health = 2, shotguns = 1, rockets = 1, powerups = 1, stagger = 1f
    };

    public class Enemy
    {
        public Vector2 p, v; public bool imp; public float hp; public bool alive, sees;
        public float hitCooldown, fireCooldown, strafeTimer; public int strafe;
    }
    public class Pickup { public Vector2 p; public int kind; public bool taken; }
    public class Projectile { public Vector2 p, v; public float life; }
    class Spot { public int sq; public Vector2 p; }

    // ---- Level ----
    public readonly List<Vector2> squares = new List<Vector2>();   // centres
    public readonly List<int> parent = new List<int>(), depth = new List<int>();
    public readonly List<Vector2> door = new List<Vector2>();      // door[k]: between square k and its parent
    public readonly List<Vector4> walls = new List<Vector4>();     // segments (x1, y1, x2, y2)
    public Vector2 exit;
    public int exitSquare;

    // ---- State ----
    public Vector2 agentPos, agentVel;
    public float heading;                                          // radians, 0 = facing +y, positive turns right
    public float health, fireCooldown, power;
    public readonly bool[] hasGun = { true, false, false };
    public readonly int[] ammo = { -1, 0, 0 };                     // the pistol's -1 means endless
    public readonly List<Enemy> enemies = new List<Enemy>();
    public readonly List<Pickup> pickups = new List<Pickup>();
    public readonly List<Projectile> fireballs = new List<Projectile>(), rockets = new List<Projectile>();

    // ---- Events from the last Step (for rewards and visuals) ----
    public float damageTaken;
    public int kills, pickedUp;
    public int fired = -1;                                         // the gun fired this step, or -1
    public bool reachedExit, died;
    public readonly List<Vector2> shots = new List<Vector2>();     // where each bullet / pellet stopped
    public readonly List<Vector2> explosions = new List<Vector2>();

    public int EnemiesLeft { get { int n = 0; foreach (var e in enemies) if (e.alive) n++; return n; } }
    public bool ExitOpen => EnemiesLeft == 0;

    public Vector2 Forward => new Vector2(Mathf.Sin(heading), Mathf.Cos(heading));
    public Vector2 Right => new Vector2(Mathf.Cos(heading), -Mathf.Sin(heading));

    static readonly Vector2[] Dirs = { new Vector2(1, 0), new Vector2(-1, 0), new Vector2(0, 1), new Vector2(0, -1) };
    readonly List<Vector2> doorBuf = new List<Vector2>(), downBuf = new List<Vector2>();

    // ================================================================ level generation

    static bool Overlap(Vector2 a, Vector2 b) =>
        Mathf.Abs(a.x - b.x) < SquareSize - 1e-3f && Mathf.Abs(a.y - b.y) < SquareSize - 1e-3f;

    public void Generate(System.Random rng, Level cfg)
    {
        float S = SquareSize;
        int lo = Mathf.Clamp(cfg.minSquares, 1, 6), hi = Mathf.Max(lo, Mathf.Min(6, cfg.maxSquares));
        int n = lo + rng.Next(hi - lo + 1);
        squares.Clear(); parent.Clear(); depth.Clear();
        squares.Add(Vector2.zero); parent.Add(-1); depth.Add(0);
        for (int i = 1; i < n; i++)
        {
            bool placed = false;
            for (int attempt = 0; attempt < 40 && !placed; attempt++)
            {
                int b = i >= 2 && rng.NextDouble() < cfg.branching ? rng.Next(i) : i - 1;
                Vector2 d = Dirs[rng.Next(4)];
                float slide = (float)(rng.NextDouble() - 0.5) * S * cfg.stagger;
                Vector2 p = squares[b] + d * S + new Vector2(Mathf.Abs(d.y), Mathf.Abs(d.x)) * slide;
                bool clash = false;
                foreach (var q in squares) if (Overlap(p, q)) { clash = true; break; }
                if (clash) continue;
                squares.Add(p); parent.Add(b); depth.Add(depth[b] + 1);
                placed = true;
            }
            if (!placed) break;   // boxed in: a smaller level
        }
        BuildWalls();

        // The exit goes in the square with the longest walk from the start
        int far = 0; float farD = -1f;
        for (int k = 0; k < squares.Count; k++)
        {
            float d = PathBetween(squares[0], squares[k]);
            if (d > farD + 1e-3f) { farD = d; far = k; }
        }
        exitSquare = far;

        // Spawn spots: the centre and four corner cells of each square's 3 x 3 grid
        float c = S / 3f;
        var free = new List<Spot>();
        for (int s = 0; s < squares.Count; s++)
        {
            Vector2 q = squares[s];
            free.Add(new Spot { sq = s, p = q });
            free.Add(new Spot { sq = s, p = q + new Vector2(-c, -c) }); free.Add(new Spot { sq = s, p = q + new Vector2(c, -c) });
            free.Add(new Spot { sq = s, p = q + new Vector2(-c, c) }); free.Add(new Spot { sq = s, p = q + new Vector2(c, c) });
        }
        var reserve = new List<Spot>();
        Spot Take(System.Predicate<int> inSquare)
        {
            var options = free.FindAll(x => inSquare(x.sq));
            if (options.Count == 0) options = new List<Spot>(free);
            if (options.Count == 0) options = new List<Spot>(reserve);   // a crowded level: next to the agent after all
            var pick = options[rng.Next(options.Count)];
            free.Remove(pick); reserve.Remove(pick);
            return pick;
        }

        int last = squares.Count - 1;
        agentPos = Take(s => s == 0).p; agentVel = Vector2.zero;
        heading = (float)(rng.NextDouble() * 2 - 1) * Mathf.PI;
        health = MaxHealth; fireCooldown = 0f; power = 0f;
        hasGun[0] = true; hasGun[1] = false; hasGun[2] = false;
        ammo[0] = -1; ammo[1] = 0; ammo[2] = 0;
        exit = Take(s => s == far).p;
        // Spots right next to the agent are kept back, so he isn't jumped on spawn
        reserve = free.FindAll(x => (x.p - agentPos).magnitude < c * 1.5f);
        free.RemoveAll(x => reserve.Contains(x));

        enemies.Clear();
        void EnemyAt(bool imp)
        {
            var s = Take(sq => last == 0 || sq > 0);   // in the way: past the first square when there is one
            enemies.Add(new Enemy
            {
                p = s.p, v = Vector2.zero, imp = imp, hp = imp ? ImpHealth : ChaserHealth, alive = true,
                fireCooldown = ImpFirstShot, strafe = rng.NextDouble() < 0.5 ? 1 : -1,
                strafeTimer = ImpStrafeTime * (float)rng.NextDouble()
            });
        }
        for (int i = 0; i < cfg.chasers && (free.Count > 0 || reserve.Count > 0); i++) EnemyAt(false);
        for (int i = 0; i < cfg.imps && (free.Count > 0 || reserve.Count > 0); i++) EnemyAt(true);

        pickups.Clear();
        var leaves = new List<int>();
        for (int k = 1; k < squares.Count; k++) if (k != far && !parent.Contains(k)) leaves.Add(k);
        void PickupAt(int kind, System.Predicate<int> inSquare)
        {
            if (free.Count > 0 || reserve.Count > 0) pickups.Add(new Pickup { p = Take(inSquare).p, kind = kind });
        }
        // The power-up sits off the way: in a dead end when there is one
        for (int i = 0; i < cfg.powerups; i++) PickupAt(Power, s => leaves.Count > 0 ? leaves.Contains(s) : s > 0 || last == 0);
        for (int i = 0; i < cfg.shotguns; i++) PickupAt(Shotgun, s => true);
        for (int i = 0; i < cfg.rockets; i++) PickupAt(Rocket, s => true);
        for (int i = 0; i < cfg.health; i++) PickupAt(Health, s => true);

        fireballs.Clear(); rockets.Clear();
        ClearEvents();
    }

    void BuildWalls()
    {
        float h = SquareSize / 2f;
        walls.Clear(); door.Clear();
        for (int i = 0; i < squares.Count; i++) door.Add(Vector2.zero);
        for (int i = 0; i < squares.Count; i++)
        {
            Vector2 c = squares[i];
            for (int side = 0; side < 4; side++)
            {
                Vector2 nrm = Dirs[side];
                bool alongY = nrm.x != 0f;             // the side's edge runs along y
                float fixedCoord = alongY ? c.x + nrm.x * h : c.y + nrm.y * h;
                float lo = (alongY ? c.y : c.x) - h, hi = (alongY ? c.y : c.x) + h;
                float holeLo = 0f, holeHi = 0f; bool hole = false;
                // Rooms open only into their neighbours in the tree: the parent and the children
                for (int j = 0; j < squares.Count; j++)
                {
                    if (j == i || (parent[i] != j && parent[j] != i)) continue;
                    Vector2 o = squares[j];
                    bool across = alongY ? Mathf.Abs(o.x - c.x - nrm.x * SquareSize) < 1e-3f : Mathf.Abs(o.y - c.y - nrm.y * SquareSize) < 1e-3f;
                    if (!across) continue;
                    float olo = (alongY ? o.y : o.x) - h, ohi = (alongY ? o.y : o.x) + h;
                    holeLo = Mathf.Max(lo, olo); holeHi = Mathf.Min(hi, ohi);
                    hole = holeHi > holeLo;
                    if (hole && parent[i] == j)   // the door between i and its parent
                    {
                        float mid = (holeLo + holeHi) / 2f;
                        door[i] = alongY ? new Vector2(fixedCoord, mid) : new Vector2(mid, fixedCoord);
                    }
                    break;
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

    /// <summary>The doors to walk through, in order, from square a to square b (up the tree, then down).
    /// Fills and returns a shared list: use it before calling again.</summary>
    public List<Vector2> DoorsBetween(int a, int b)
    {
        doorBuf.Clear(); downBuf.Clear();
        while (depth[a] > depth[b]) { doorBuf.Add(door[a]); a = parent[a]; }
        while (depth[b] > depth[a]) { downBuf.Add(door[b]); b = parent[b]; }
        while (a != b) { doorBuf.Add(door[a]); a = parent[a]; downBuf.Add(door[b]); b = parent[b]; }
        for (int i = downBuf.Count - 1; i >= 0; i--) doorBuf.Add(downBuf[i]);
        return doorBuf;
    }

    /// <summary>Walking distance between two points, through the doors between their squares.</summary>
    public float PathBetween(Vector2 a, Vector2 b)
    {
        float total = 0f; Vector2 at = a;
        foreach (var d in DoorsBetween(SquareOf(a), SquareOf(b))) { total += (d - at).magnitude; at = d; }
        return total + (b - at).magnitude;
    }

    /// <summary>Where the agent should walk next toward a point: the first door on the way, or the point.</summary>
    public Vector2 NextStepToward(Vector2 target)
    {
        var doors = DoorsBetween(SquareOf(agentPos), SquareOf(target));
        return doors.Count > 0 ? doors[0] : target;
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

    /// <summary>The nearest pickup still lying around whose kind passes the test, by walking distance.</summary>
    public Pickup NearestPickup(System.Predicate<int> test, out float walk)
    {
        Pickup best = null; walk = float.MaxValue;
        foreach (var p in pickups)
        {
            if (p.taken || !test(p.kind)) continue;
            float d = PathBetween(agentPos, p.p);
            if (d < walk) { walk = d; best = p; }
        }
        return best;
    }

    /// <summary>Fire choices: 0 hold, 1 pistol, 2 shotgun, 3 rocket launcher. Guns he doesn't have or
    /// is out of ammo for are masked off for the brain (ML-Agents action masking).</summary>
    public bool CanFire(int choice)
    {
        if (choice <= 1) return true;
        int g = choice - 1;
        return hasGun[g] && (ammo[g] > 0 || power > 0f);
    }

    // ================================================================ simulation

    void ClearEvents()
    {
        damageTaken = 0f; kills = 0; fired = -1; pickedUp = 0;
        reachedExit = false; died = false; shots.Clear(); explosions.Clear();
    }

    void HurtAgent(float amount)
    {
        if (power > 0f || amount <= 0f) return;
        health -= amount; damageTaken += amount;
    }

    void HurtEnemy(Enemy e, float amount)
    {
        if (!e.alive) return;
        e.hp -= amount;
        if (e.hp <= 1e-4f) { e.alive = false; kills++; }
    }

    /// <summary>A hitscan from the agent: the first enemy along the ray before a wall, or null.</summary>
    Enemy Hitscan(Vector2 d, float range)
    {
        float tHit = CastWalls(agentPos, d, range); Enemy hit = null;
        foreach (var e in enemies)
        {
            if (!e.alive) continue;
            float t = CastCircle(agentPos, d, e.p, EnemyRadius);
            if (t >= 0f && t < tHit) { tHit = t; hit = e; }
        }
        shots.Add(agentPos + d * tHit);
        return hit;
    }

    void Explode(Vector2 at)
    {
        explosions.Add(at);
        foreach (var e in enemies)
        {
            if (!e.alive) continue;
            float d = (e.p - at).magnitude;
            if (d < Splash) HurtEnemy(e, RocketDamage * (1f - d / Splash));
        }
        float da = (agentPos - at).magnitude;
        if (da < Splash) HurtAgent(RocketSelfDamage * (1f - da / Splash));
    }

    /// <param name="move">0 none, 1 forward, 2 back</param>
    /// <param name="turn">0 none, 1 left, 2 right</param>
    /// <param name="strafe">0 none, 1 left, 2 right</param>
    /// <param name="fire">0 hold, 1 pistol, 2 shotgun, 3 rocket launcher</param>
    public void Step(int move, int turn, int strafe, int fire, float enemySpeed)
    {
        ClearEvents();
        float boost = power > 0f ? PowerSpeed : 1f;

        // ---- Agent ----
        if (turn == 1) heading -= TurnRate * Dt; else if (turn == 2) heading += TurnRate * Dt;
        if (heading > Mathf.PI) heading -= 2f * Mathf.PI; else if (heading < -Mathf.PI) heading += 2f * Mathf.PI;
        Vector2 f = Forward;
        float thrust = (move == 1 ? Accel : move == 2 ? -BackAccel : 0f) * boost;
        float slide = (strafe == 1 ? -StrafeAccel : strafe == 2 ? StrafeAccel : 0f) * boost;
        agentVel += (f * thrust + Right * slide) * Dt;
        agentVel *= Mathf.Exp(-Drag * Dt);
        agentPos += agentVel * Dt;
        CollideWalls(ref agentPos, ref agentVel, AgentRadius);

        // ---- Guns ----
        fireCooldown = Mathf.Max(0f, fireCooldown - Dt);
        if (fire >= 1 && fire <= 3 && fireCooldown <= 0f && CanFire(fire))
        {
            int g = fire - 1;
            fired = g;
            if (g > 0 && power <= 0f) ammo[g]--;
            if (g == 0)
            {
                fireCooldown = PistolCooldown;
                var hit = Hitscan(f, PistolRange);
                if (hit != null) HurtEnemy(hit, 1f);
            }
            else if (g == 1)
            {
                fireCooldown = ShotgunCooldown;
                for (int p = 0; p < ShotgunPellets; p++)
                {
                    float a = heading + (p / (float)(ShotgunPellets - 1) - 0.5f) * ShotgunSpread;
                    var hit = Hitscan(new Vector2(Mathf.Sin(a), Mathf.Cos(a)), ShotgunRange);
                    if (hit != null) HurtEnemy(hit, 1f);
                }
            }
            else
            {
                fireCooldown = RocketCooldown;
                // Launched from his centre, so a wall in his face stops it right there (and he feels it)
                rockets.Add(new Projectile { p = agentPos, v = f * RocketSpeed, life = RocketLife });
            }
        }

        // ---- Rockets: fly until they meet a wall or an enemy, or burn out ----
        for (int i = rockets.Count - 1; i >= 0; i--)
        {
            var r = rockets[i];
            float sp = r.v.magnitude, travel = sp * Dt;
            Vector2 d = r.v / sp;
            float t = CastWalls(r.p, d, travel + RocketRadius);
            bool boom = t < travel + RocketRadius;
            if (boom) t = Mathf.Max(0f, t - RocketRadius); else t = travel;
            foreach (var e in enemies)
            {
                if (!e.alive) continue;
                float te = CastCircle(r.p, d, e.p, EnemyRadius + RocketRadius);
                if (te >= 0f && te <= t) { t = te; boom = true; }
            }
            r.p += d * t;
            r.life -= Dt;
            if (boom || r.life <= 0f) { Explode(r.p); rockets.RemoveAt(i); }
        }

        // ---- Enemies ----
        float ek = Mathf.Exp(-EnemyDrag * Dt);
        foreach (var e in enemies)
        {
            if (!e.alive) continue;
            e.hitCooldown = Mathf.Max(0f, e.hitCooldown - Dt);
            Vector2 toAgent = agentPos - e.p;
            float dist = toAgent.magnitude;
            e.sees = dist < SightRange && LineOfSight(e.p, agentPos);
            if (e.sees && dist > 1e-4f)
            {
                Vector2 u = toAgent / dist;
                if (!e.imp)
                {
                    e.v += u * (ChaserAccel * enemySpeed * Dt);
                }
                else
                {
                    // Keep between ImpNear and ImpFar, and strafe side to side
                    e.strafeTimer -= Dt;
                    if (e.strafeTimer <= 0f) { e.strafe = -e.strafe; e.strafeTimer = ImpStrafeTime; }
                    float radial = dist < ImpNear ? -1f : dist > ImpFar ? 1f : 0f;
                    Vector2 m = new Vector2(u.x * radial + u.y * e.strafe, u.y * radial - u.x * e.strafe);
                    e.v += m * (ImpAccel * enemySpeed * Dt / m.magnitude);
                    e.fireCooldown -= Dt;
                    if (e.fireCooldown <= 0f && dist < ImpFireRange)
                    {
                        e.fireCooldown = ImpFireCooldown;
                        float o = Mathf.Min(EnemyRadius + FireballRadius + 0.05f, dist);   // never past him
                        fireballs.Add(new Projectile { p = e.p + u * o, v = u * FireballSpeed, life = FireballLife });
                    }
                }
            }
            e.v *= ek;
            e.p += e.v * Dt;
            CollideWalls(ref e.p, ref e.v, EnemyRadius);

            // Contact: push apart, and hurt the agent
            toAgent = agentPos - e.p;
            dist = toAgent.magnitude;
            float minD = AgentRadius + EnemyRadius;
            if (dist < minD && dist > 1e-4f)
            {
                Vector2 nrm = toAgent / dist;
                float overlap = minD - dist;
                agentPos += nrm * (overlap * 0.5f); e.p -= nrm * (overlap * 0.5f);
                if (e.hitCooldown <= 0f)
                {
                    e.hitCooldown = HitCooldown;
                    HurtAgent(ContactDamage);
                    agentVel += nrm * 3f;   // knockback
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
                if (m < minD && m > 1e-4f) { Vector2 push = d / m * ((minD - m) * 0.5f); a.p -= push; b.p += push; }
            }
        // Pushing may have nudged someone into a wall
        foreach (var e in enemies) if (e.alive) CollideWalls(ref e.p, ref e.v, EnemyRadius);
        CollideWalls(ref agentPos, ref agentVel, AgentRadius);

        // ---- Fireballs: fly until they meet a wall or the agent, or burn out ----
        for (int i = fireballs.Count - 1; i >= 0; i--)
        {
            var fb = fireballs[i];
            float sp = fb.v.magnitude, travel = sp * Dt;
            Vector2 d = fb.v / sp;
            float tWall = CastWalls(fb.p, d, travel + FireballRadius);
            float tHit = CastCircle(fb.p, d, agentPos, AgentRadius + FireballRadius);
            fb.life -= Dt;
            if (tHit >= 0f && tHit <= travel && tHit <= tWall) { HurtAgent(FireballDamage); fireballs.RemoveAt(i); continue; }
            if (tWall < travel + FireballRadius || fb.life <= 0f) { fireballs.RemoveAt(i); continue; }
            fb.p += d * travel;
        }

        // ---- Pickups ----
        foreach (var p in pickups)
        {
            if (p.taken || (p.p - agentPos).magnitude >= AgentRadius + PickupRadius) continue;
            p.taken = true; pickedUp++;
            if (p.kind == Health)
            {
                health = Mathf.Min(MaxHealth, health + PickupHeal);
                for (int g = 1; g < 3; g++) if (hasGun[g]) ammo[g] = Mathf.Min(AmmoCap, ammo[g] + HealthPickupAmmo);
            }
            else if (p.kind == Power)
            {
                power = PowerTime;
            }
            else
            {
                int g = p.kind;   // Shotgun = 1, Rocket = 2: the same as the gun numbers
                hasGun[g] = true;
                ammo[g] = Mathf.Min(AmmoCap, ammo[g] + WeaponPickupAmmo);
            }
        }
        power = Mathf.Max(0f, power - Dt);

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
                Vector2 nrm = d / m;
                p += nrm * (r - m);
                float into = Vector2.Dot(v, nrm);
                if (into < 0f) v -= nrm * into;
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
    /// 165 numbers.
    /// 15 rays across 120 degrees, left to right, each: distance (0..1), then what it hit as one-hot
    /// (wall, chaser, imp, fireball, health, gun, power-up, exit; all zero if nothing)            135
    /// health, gun ready, has shotgun, shotgun ammo, has rockets, rocket ammo, power-up time left    7
    /// velocity (his frame)                                                                          2
    /// next step toward the exit (his frame: unit direction + walking distance), the exit itself     6
    /// exit open, enemies left                                                                       2
    /// next step toward the nearest enemy (direction + walk) and whether it's an imp                 4
    /// next step toward the nearest gun pickup, health pickup and power-up (direction + walk each)   9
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
                if (t >= 0f && t < best) { best = t; kind = e.imp ? 2 : 1; }
            }
            foreach (var fb in fireballs)
            {
                float t = CastCircle(agentPos, d, fb.p, FireballSeeRadius);
                if (t >= 0f && t < best) { best = t; kind = 3; }
            }
            foreach (var p in pickups)
            {
                if (p.taken) continue;
                float t = CastCircle(agentPos, d, p.p, PickupRadius);
                if (t >= 0f && t < best) { best = t; kind = p.kind == Health ? 4 : p.kind == Power ? 6 : 5; }
            }
            float te = CastCircle(agentPos, d, exit, ExitRadius);
            if (te >= 0f && te < best) { best = te; kind = 7; }

            o[i++] = best / RayLength;
            for (int k = 0; k < RayKinds; k++) o[i++] = kind == k ? 1f : 0f;
        }
        o[i++] = Mathf.Max(0f, health) / MaxHealth;
        o[i++] = fireCooldown <= 0f ? 1f : 0f;
        o[i++] = hasGun[1] ? 1f : 0f; o[i++] = Mathf.Max(0, ammo[1]) / (float)AmmoCap;
        o[i++] = hasGun[2] ? 1f : 0f; o[i++] = Mathf.Max(0, ammo[2]) / (float)AmmoCap;
        o[i++] = power / PowerTime;
        Vector2 vel = ToLocal(agentVel);
        o[i++] = Mathf.Clamp(vel.x / VelNorm, -1f, 1f); o[i++] = Mathf.Clamp(vel.y / VelNorm, -1f, 1f);

        // A target as: unit direction to the next step on the way (his frame), walking distance (0..1)
        void Toward(Vector2 target, float walk)
        {
            Vector2 to = ToLocal(NextStepToward(target) - agentPos);
            float m = to.magnitude;
            o[i++] = m > 1e-4f ? to.x / m : 0f; o[i++] = m > 1e-4f ? to.y / m : 0f; o[i++] = Mathf.Min(1f, walk / WalkNorm);
        }
        void None() { o[i++] = 0f; o[i++] = 0f; o[i++] = 0f; }

        Toward(exit, PathBetween(agentPos, exit));
        Vector2 ex = ToLocal(exit - agentPos);
        float exd = ex.magnitude;
        o[i++] = exd > 1e-4f ? ex.x / exd : 0f; o[i++] = exd > 1e-4f ? ex.y / exd : 0f; o[i++] = Mathf.Min(1f, exd / WalkNorm);
        o[i++] = ExitOpen ? 1f : 0f;
        o[i++] = EnemiesLeft / MaxEnemies;

        var enemy = NearestEnemy(out float ew);
        if (enemy != null) { Toward(enemy.p, ew); o[i++] = enemy.imp ? 1f : 0f; }
        else { None(); o[i++] = 0f; }

        var gun = NearestPickup(k => k == Shotgun || k == Rocket, out float gw);
        if (gun != null) Toward(gun.p, gw); else None();
        var med = NearestPickup(k => k == Health, out float hw);
        if (med != null) Toward(med.p, hw); else None();
        var pow = NearestPickup(k => k == Power, out float pw);
        if (pow != null) Toward(pow.p, pw); else None();

        if (i != ObservationSize) Debug.LogError($"[DoomV2] Observe wrote {i} numbers, expected {ObservationSize}.");
    }
}
