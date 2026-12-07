using System;

/// <summary>
/// SoccerTwos world: plain math, no Unity physics. sim/soccer/soccer_core.js is the reference copy;
/// keep the two in step (the random numbers differ, nothing else should).
///
/// Units are metres. x runs along the pitch (goal to goal), y across it; in Unity x -> x and y -> z.
/// Heading 0 faces +y, positive turns right (clockwise from above): forward = (sin h, cos h),
/// right = (cos h, -sin h), Unity Y rotation = h in degrees.
/// Agents 0, 1 are team 0 (blue), defending the -x goal; agents 2, 3 are team 1 (purple), defending +x.
/// </summary>
public class SoccerWorld
{
    // ---- Tuning (same values as P in soccer_core.js) ----
    public const float Dt = 0.02f;
    public const float HalfL = 16f, HalfW = 10f, Corner = 2f, GoalHalf = 3f, GoalDepth = 2f;
    public const float AgentR = 0.5f, BallR = 0.45f;
    public const float Speed = 4f, BackSpeed = 3f, LatSpeed = 3f, TurnRate = 3f, Accel = 10f;
    public const float BallDrag = 0.55f, BallMax = 18f, WallBounce = 0.75f, BodyBounce = 0.5f;
    public const float KickSpeed = 7f, KickCooldown = 0.4f;
    // Height: the players stay on the ground, the ball can fly.
    public const float Gravity = 9.81f;
    public const float HeadH = 0.9f;        // a ball whose bottom is this high passes over the players
    public const float Crossbar = 2.5f;     // a ball whose top is above this can't go in
    public const float GroundBounce = 0.45f, AirDrag = 0.15f;
    public const float ChipUp = 5.5f, ChipFwd = 3f;
    public const float ChipMin = 2.5f, ChipMax = 7.5f; // scripted player only
    static readonly float KickCone = (float)Math.Cos(55.0 * Math.PI / 180.0);
    public const int MaxSteps = 5000; // 100 s a game, like SoccerEnvController.MaxEnvironmentSteps
    /// <summary>
    /// Stalling costs both teams stall_penalty over a full game, but not in the last StallQuiet steps, so a
    /// game that times out ends on a zero reward and self-play's ELO still reads it as a draw (it calls the
    /// game from the sign of the final reward).
    /// </summary>
    public const int StallQuiet = 10;
    /// <summary>
    /// The idle-ball tax: once nobody has touched the ball for IdleAfter steps (3 s), both teams pay
    /// idle_penalty per 100 s more until someone does. soccer-05 would leave a loose ball far from everyone
    /// for 20-40 s, each side holding its shape rather than risk the race. Touching pays nothing, so it
    /// can't be farmed.
    /// </summary>
    public const int IdleAfter = 150;
    public int IdleSteps;

    public const float RayLength = 20f, CastRadius = 0.5f;
    public const int FwdRays = 5, BackRays = 1;
    public const float FwdDeg = 60f, BackDeg = 45f;
    /// <summary>ball, ownGoal, opponentGoal, wall, teammate, opponent (relative to the agent's team).</summary>
    public const int NumTags = 6;
    public const int Rays = (2 * FwdRays + 1) + (2 * BackRays + 1);
    public const int RayObs = Rays * (NumTags + 2); // 112, laid out like the original's two ray sensors
    /// <summary>112 from rays + ball height and vertical speed (2) + the ball compass (7) = 121; stacked 3 -> 363.</summary>
    public const int ObsSize = RayObs + 2 + 7;

    public class Body
    {
        public int team;
        public float x, y, z, h, vx, vy, vz, cool; // z, vz: the ball's height (of its bottom)
        public int fwd, lat, turn, kick;
        public bool touched, wasTouching, newTouch;
        public float sincePaid;
    }

    public struct Seg { public float ax, ay, bx, by; public int goal; }
    public static readonly Seg[] Walls = BuildWalls();
    /// <summary>The goal lines, a wall for the players only: the net is for the ball. A goalie can stand on the line.</summary>
    public static readonly Seg[] GoalLines =
    {
        new Seg { ax = -HalfL, ay = -GoalHalf, bx = -HalfL, by = GoalHalf, goal = -1 },
        new Seg { ax = HalfL, ay = -GoalHalf, bx = HalfL, by = GoalHalf, goal = -1 },
    };

    public readonly Body[] Agents = new Body[4];
    public readonly Body Ball = new Body { team = -1 };
    public int Steps;
    public int LastTouch = -1;
    public int LastPaid = -1;
    readonly Random rng;

    public SoccerWorld(int seed)
    {
        rng = new Random(seed);
        for (int i = 0; i < 4; i++) Agents[i] = new Body { team = i < 2 ? 0 : 1 };
        Reset();
    }

    public float Rand() => (float)rng.NextDouble();

    static Seg[] BuildWalls()
    {
        float L = HalfL, W = HalfW, c = Corner, g = GoalHalf, D = GoalDepth;
        float[,] p =
        {
            { -L, g }, { -L, W - c }, { -L + c, W }, { L - c, W }, { L, W - c }, { L, g },
            { L + D, g }, { L + D, -g }, { L, -g },
            { L, -W + c }, { L - c, -W }, { -L + c, -W }, { -L, -W + c }, { -L, -g },
            { -L - D, -g }, { -L - D, g }, { -L, g },
        };
        int n = p.GetLength(0) - 1;
        var segs = new Seg[n];
        for (int i = 0; i < n; i++)
        {
            float ax = p[i, 0], ay = p[i, 1], bx = p[i + 1, 0], by = p[i + 1, 1];
            int goal = -1;
            if (Math.Min(ax, bx) >= L - 1e-4f && (ax > L + 1e-4f || bx > L + 1e-4f)) goal = 1;
            if (Math.Max(ax, bx) <= -L + 1e-4f && (ax < -L - 1e-4f || bx < -L - 1e-4f)) goal = 0;
            segs[i] = new Seg { ax = ax, ay = ay, bx = bx, by = by, goal = goal };
        }
        return segs;
    }

    /// <summary>Kick-off: ball near the centre spot, each side on its own half, facing upfield.</summary>
    public void Reset()
    {
        Ball.x = (Rand() - 0.5f) * 4f; Ball.y = (Rand() - 0.5f) * 4f;
        Ball.vx = Ball.vy = 0f;
        Ball.z = Ball.vz = 0f;
        for (int i = 0; i < 4; i++)
        {
            var a = Agents[i];
            float side = a.team == 0 ? -1f : 1f;
            float slot = (i % 2) == 1 ? 1f : -1f;
            a.x = side * (7f + (Rand() - 0.5f) * 3f);
            a.y = slot * (3.5f + (Rand() - 0.5f) * 3f);
            a.h = (a.team == 0 ? (float)Math.PI / 2f : -(float)Math.PI / 2f) + (Rand() - 0.5f) * 1f;
            a.vx = a.vy = 0f; a.fwd = a.lat = a.turn = a.kick = 0; a.cool = 0f;
            a.touched = a.wasTouching = a.newTouch = false; a.sincePaid = 99f;
        }
        Steps = 0;
        LastTouch = -1;
        LastPaid = -1;
        IdleSteps = 0;
    }

    /// <summary>fwd: none/forward/back, lat: none/right/left, turn: none/left/right, kick: ground/chip.</summary>
    public void SetAction(int i, int fwd, int lat, int turn, int kick)
    {
        var a = Agents[i];
        a.fwd = fwd; a.lat = lat; a.turn = turn; a.kick = kick;
    }

    /// <summary>One physics step. Returns -1 while play goes on, or the team (0/1) that just scored.</summary>
    public int Step()
    {
        float dt = Dt, k = 1f - (float)Math.Exp(-Accel * dt);
        foreach (var a in Agents)
        {
            a.h += (a.turn == 1 ? -1f : a.turn == 2 ? 1f : 0f) * TurnRate * dt;
            a.h = (float)Math.Atan2(Math.Sin(a.h), Math.Cos(a.h));
            float fs = a.fwd == 1 ? Speed : a.fwd == 2 ? -BackSpeed : 0f;
            float ls = a.lat == 1 ? LatSpeed : a.lat == 2 ? -LatSpeed : 0f;
            float sh = (float)Math.Sin(a.h), ch = (float)Math.Cos(a.h);
            float dvx = sh * fs + ch * ls, dvy = ch * fs - sh * ls;
            a.vx += (dvx - a.vx) * k; a.vy += (dvy - a.vy) * k;
            a.x += a.vx * dt; a.y += a.vy * dt;
            a.cool = Math.Max(0f, a.cool - dt);
            a.touched = false;
        }
        var b = Ball;
        b.x += b.vx * dt; b.y += b.vy * dt;
        if (b.z > 0f || b.vz > 0f)
        {
            b.vz -= Gravity * dt;
            b.z += b.vz * dt;
            if (b.z <= 0f)
            {
                b.z = 0f;
                b.vz = -b.vz > 1f ? -b.vz * GroundBounce : 0f;
            }
        }
        float bd = (float)Math.Exp(-(b.z > 0f ? AirDrag : BallDrag) * dt);
        b.vx *= bd; b.vy *= bd;

        for (int pass = 0; pass < 3; pass++)
        {
            // agent vs agent: equal masses, inelastic
            for (int i = 0; i < 4; i++)
                for (int j = i + 1; j < 4; j++)
                {
                    var a = Agents[i]; var c = Agents[j];
                    float dx = c.x - a.x, dy = c.y - a.y, d2 = dx * dx + dy * dy, R = 2f * AgentR;
                    if (d2 >= R * R) continue;
                    float d = (float)Math.Sqrt(d2);
                    if (d < 1e-6f) { dx = 1f; dy = 0f; d = 1f; } else { dx /= d; dy /= d; }
                    float push = (R - d) / 2f;
                    a.x -= dx * push; a.y -= dy * push; c.x += dx * push; c.y += dy * push;
                    float vn = (c.vx - a.vx) * dx + (c.vy - a.vy) * dy;
                    if (vn < 0f) { a.vx += dx * vn / 2f; a.vy += dy * vn / 2f; c.vx -= dx * vn / 2f; c.vy -= dy * vn / 2f; }
                }
            // agents vs ball: the agent is much heavier, so only the ball gives way (a high ball flies over)
            for (int i = 0; i < 4 && b.z < HeadH; i++)
            {
                var a = Agents[i];
                float nx = b.x - a.x, ny = b.y - a.y, d2 = nx * nx + ny * ny, R = AgentR + BallR;
                if (d2 >= R * R) continue;
                float d = (float)Math.Sqrt(d2);
                if (d < 1e-6f) { nx = (float)Math.Sin(a.h); ny = (float)Math.Cos(a.h); } else { nx /= d; ny /= d; }
                b.x = a.x + nx * R; b.y = a.y + ny * R;
                float vn = (b.vx - a.vx) * nx + (b.vy - a.vy) * ny;
                if (vn < 0f) { b.vx -= (1f + BodyBounce) * vn * nx; b.vy -= (1f + BodyBounce) * vn * ny; }
                // kick: running into the ball while moving forward, with the ball in front
                float facing = (float)Math.Sin(a.h) * nx + (float)Math.Cos(a.h) * ny;
                if (a.fwd == 1 && a.cool <= 0f && facing > KickCone)
                {
                    if (a.kick == 1) // chip
                    {
                        b.vx += nx * ChipFwd; b.vy += ny * ChipFwd;
                        b.vz = ChipUp; b.z = Math.Max(b.z, 1e-3f);
                    }
                    else
                    {
                        b.vx += nx * KickSpeed; b.vy += ny * KickSpeed;
                    }
                    a.cool = KickCooldown;
                }
                a.touched = true;
                LastTouch = i;
            }
            // the walls hold the ball; if that leaves it inside an agent, the agent gives way instead
            CollideWalls(b, BallR, WallBounce);
            CrossbarCheck(b);
            foreach (var a in Agents)
            {
                if (b.z >= HeadH) break;
                float nx = a.x - b.x, ny = a.y - b.y, d2 = nx * nx + ny * ny, R = AgentR + BallR;
                if (d2 >= R * R || d2 < 1e-12f) continue;
                float d = (float)Math.Sqrt(d2); nx /= d; ny /= d;
                a.x = b.x + nx * R; a.y = b.y + ny * R;
                float vn = a.vx * nx + a.vy * ny;
                if (vn < 0f) { a.vx -= vn * nx; a.vy -= vn * ny; }
            }
            foreach (var a in Agents) { CollideWalls(a, AgentR, 0f); CollideSegs(a, AgentR, 0f, GoalLines); }
        }
        // Touches for the ball_touch bonus. Dribbling bumps the ball every few steps, so a touch only counts
        // when contact begins and either someone else had the ball since this player's last counted touch,
        // or it's been 3 s. That pays for finding the ball and winning it, not for nudging it along.
        bool anyTouch = false;
        foreach (var a in Agents) anyTouch |= a.touched;
        IdleSteps = anyTouch ? 0 : IdleSteps + 1;
        for (int i = 0; i < 4; i++)
        {
            var a = Agents[i];
            a.sincePaid += dt;
            a.newTouch = a.touched && !a.wasTouching && (LastPaid != i || a.sincePaid > 3f);
            if (a.newTouch) { a.sincePaid = 0f; LastPaid = i; }
            a.wasTouching = a.touched;
        }

        float sp = (float)Math.Sqrt(b.vx * b.vx + b.vy * b.vy);
        if (sp > BallMax) { b.vx *= BallMax / sp; b.vy *= BallMax / sp; }

        Steps++;
        // a goal counts once the whole ball is over the line
        if (b.x > HalfL + BallR && Math.Abs(b.y) < GoalHalf) return 0;
        if (b.x < -HalfL - BallR && Math.Abs(b.y) < GoalHalf) return 1;
        return -1;
    }

    public bool TimeUp => Steps >= MaxSteps;

    /// <summary>
    /// Training wheels: how far the ball is toward team 1's goal, -1 (team 0's goal line) .. +1. SoccerField
    /// pays team 0 ball_progress x (change in this) each step and team 1 the opposite: zero-sum and
    /// potential-based, so a game's total is ball_progress x (where the ball ended - where it started) and
    /// it can't be farmed.
    /// </summary>
    public float Progress => Ball.x / HalfL;

    /// <summary>
    /// A goal: +1 to the scorers, -1 to the others, even stakes. (The example pays the scorers 1 - share of
    /// time used but always takes a full 1 off the others, which made soccer-04 timid: a 50/50 scramble was
    /// a losing bet, worse as the clock ran down, so they parked in their nets for a 0-0. The stall penalty
    /// does the "score sooner" job instead.)
    /// </summary>
    public const float GoalReward = 1f;

    /// <summary>What each team pays for this step of play, as a share of stall_penalty (0 in the quiet last steps).</summary>
    public float StallShare => Steps <= MaxSteps - StallQuiet ? 1f / MaxSteps : 0f;

    /// <summary>The idle-ball tax for this step, as a share of idle_penalty (0 until the ball has sat untouched for 3 s).</summary>
    public float IdleShare => IdleSteps > IdleAfter ? StallShare : 0f;

    /// <summary>
    /// The walls are tall glass boards, so CollideWalls holds the ball at any height. The goal mouth is
    /// only open below the crossbar: a ball too high to fit under it bounces back off the line.
    /// </summary>
    static void CrossbarCheck(Body b)
    {
        if (Math.Abs(b.y) >= GoalHalf || b.z + 2f * BallR <= Crossbar) return;
        float s = b.x > 0f ? 1f : -1f, ax = Math.Abs(b.x);
        if (ax > HalfL - BallR && ax < HalfL + BallR)
        {
            b.x = s * (HalfL - BallR);
            if (b.vx * s > 0f) b.vx = -b.vx * 0.5f;
        }
    }

    static void CollideWalls(Body o, float r, float bounce) => CollideSegs(o, r, bounce, Walls);

    static void CollideSegs(Body o, float r, float bounce, Seg[] segs)
    {
        foreach (var s in segs)
        {
            float ex = s.bx - s.ax, ey = s.by - s.ay, l2 = ex * ex + ey * ey;
            float u = ((o.x - s.ax) * ex + (o.y - s.ay) * ey) / l2;
            u = Math.Max(0f, Math.Min(1f, u));
            float cx = s.ax + ex * u, cy = s.ay + ey * u;
            float nx = o.x - cx, ny = o.y - cy, d2 = nx * nx + ny * ny;
            if (d2 >= r * r || d2 < 1e-12f) continue;
            float d = (float)Math.Sqrt(d2); nx /= d; ny /= d;
            o.x = cx + nx * r; o.y = cy + ny * r;
            float vn = o.vx * nx + o.vy * ny;
            if (vn < 0f) { o.vx -= (1f + bounce) * vn * nx; o.vy -= (1f + bounce) * vn * ny; }
        }
    }

    // ---------------- Observations ----------------

    /// <summary>
    /// 121 floats for agent i: 112 from rays, ball height and vertical speed, then the ball compass. The rays: 11 forward rays then 3 backward rays, each [6 tag one-hot, miss, fraction],
    /// in the same order and encoding as RayPerceptionSensor (centre ray, then right/left pairs outward).
    /// </summary>
    public void Observe(int i, float[] o)
    {
        var a = Agents[i];
        int off = 0;
        Cast(i, a.h, FwdRays, FwdDeg, o, ref off);
        Cast(i, a.h + (float)Math.PI, BackRays, BackDeg, o, ref off);
        // the rays are flat, so say how high the ball is and where it's heading
        o[off++] = Math.Min(1f, Ball.z / 3f);
        o[off++] = Math.Max(-1f, Math.Min(1f, Ball.vz / 8f));
        // The ball compass: the rays are 12 degrees apart, so a far ball slips between them. These say where
        // the ball is wherever it is, all in the player's own frame (right, forward), so either team sees
        // the same thing in the mirrored spot.
        var b = Ball;
        float sh = (float)Math.Sin(a.h), ch = (float)Math.Cos(a.h);
        float dx = b.x - a.x, dy = b.y - a.y, dist = (float)Math.Sqrt(dx * dx + dy * dy);
        o[off++] = dist > 1e-6f ? (dx * ch - dy * sh) / dist : 0f;  // direction to the ball (right, forward)
        o[off++] = dist > 1e-6f ? (dx * sh + dy * ch) / dist : 1f;
        o[off++] = Math.Min(1f, dist / 40f);                         // distance (the pitch diagonal is ~38 m)
        o[off++] = Clamp1((b.vx * ch - b.vy * sh) / BallMax);        // where the ball is heading
        o[off++] = Clamp1((b.vx * sh + b.vy * ch) / BallMax);
        o[off++] = Clamp1((a.vx * ch - a.vy * sh) / Speed);          // how the player itself is moving
        o[off++] = Clamp1((a.vx * sh + a.vy * ch) / Speed);
    }

    static float Clamp1(float v) => Math.Max(-1f, Math.Min(1f, v));

    void Cast(int i, float sensorH, int n, float deg, float[] o, ref int off)
    {
        float delta = deg / n * (float)Math.PI / 180f;
        for (int r = 0; r <= 2 * n; r++)
        {
            float ang = r == 0 ? 0f : ((r % 2) == 1 ? 1f : -1f) * ((r + 1) / 2) * delta;
            Raycast(i, sensorH + ang, out int tag, out float frac);
            for (int t = 0; t < NumTags; t++) o[off + t] = 0f;
            if (tag >= 0) o[off + tag] = 1f;
            o[off + NumTags] = tag >= 0 ? 0f : 1f;
            o[off + NumTags + 1] = frac;
            off += NumTags + 2;
        }
    }

    public void Raycast(int i, float h, out int tag, out float frac)
    {
        var a = Agents[i];
        float dx = (float)Math.Sin(h), dy = (float)Math.Cos(h);
        float best = RayLength; int bestTag = -1;

        void Circle(float cx, float cy, float R, int tg)
        {
            float fx = cx - a.x, fy = cy - a.y;
            float tc = fx * dx + fy * dy;
            float d2 = fx * fx + fy * fy - tc * tc;
            if (d2 > R * R) return;
            float sq = (float)Math.Sqrt(R * R - d2);
            float t = tc - sq;
            float tt = t < 0f ? (tc + sq > 0f ? 0f : -1f) : t;
            if (tt >= 0f && tt < best) { best = tt; bestTag = tg; }
        }

        Circle(Ball.x, Ball.y, BallR + CastRadius, 0);
        for (int j = 0; j < 4; j++)
        {
            if (j == i) continue;
            var c = Agents[j];
            Circle(c.x, c.y, AgentR + CastRadius, c.team == a.team ? 4 : 5);
        }
        foreach (var s in Walls)
        {
            float ex = s.bx - s.ax, ey = s.by - s.ay;
            float den = dx * ey - dy * ex;
            if (Math.Abs(den) < 1e-9f) continue;
            float wx = s.ax - a.x, wy = s.ay - a.y;
            float t = (wx * ey - wy * ex) / den;
            float u = (wx * dy - wy * dx) / den;
            if (t >= 0f && t < best && u >= 0f && u <= 1f)
            {
                best = t;
                bestTag = s.goal < 0 ? 3 : s.goal == a.team ? 1 : 2;
            }
        }
        tag = bestTag;
        frac = bestTag >= 0 ? best / RayLength : 1f;
    }

    // ---------------- Scripted player ----------------

    /// <summary>
    /// Checks the scene works; it isn't the agent. The one nearer the ball attacks: gets behind the ball
    /// on the line to the goal and runs through it. The other guards between the ball and its own goal.
    /// </summary>
    public void Autopilot(int i, out int fwd, out int lat, out int turn, out int kick)
    {
        var a = Agents[i]; var b = Ball; var mate = Agents[i ^ 1];
        float atk = a.team == 0 ? 1f : -1f;
        float dMe = Hyp(b.x - a.x, b.y - a.y), dMate = Hyp(b.x - mate.x, b.y - mate.y);
        float tx, ty; bool charge = false; kick = 0;
        if (dMe <= dMate + 0.3f)
        {
            float gx = atk * (HalfL + 1f), gy = 0f;
            float ux = gx - b.x, uy = gy - b.y, ul = Hyp(ux, uy); ux /= ul; uy /= ul;
            float behind = AgentR + BallR + 0.6f;
            float px = b.x - ux * behind, py = b.y - uy * behind;
            float vx = b.x - a.x, vy = b.y - a.y, vl = Hyp(vx, vy); if (vl < 1e-6f) vl = 1f; vx /= vl; vy /= vl;
            float align = vx * ux + vy * uy;
            if (align > 0.85f && vl < 3f)
            {
                tx = b.x + ux; ty = b.y + uy; charge = true;
                // chip it if an opponent stands in the shooting lane, far enough off to clear their head
                foreach (var o in Agents)
                {
                    if (o.team == a.team) continue;
                    float along = (o.x - b.x) * ux + (o.y - b.y) * uy;
                    float across = Math.Abs((o.x - b.x) * -uy + (o.y - b.y) * ux);
                    if (along > ChipMin && along < ChipMax && across < 1.3f) kick = 1;
                }
            }
            else if ((a.x - b.x) * ux + (a.y - b.y) * uy > -0.3f)
            {
                float sx = -uy, sy = ux, side = ((a.x - b.x) * sx + (a.y - b.y) * sy) >= 0f ? 1f : -1f;
                tx = b.x - ux * 1.5f + sx * side * 1.8f; ty = b.y - uy * 1.5f + sy * side * 1.8f;
            }
            else { tx = px; ty = py; }
        }
        else
        {
            float ox = -atk * HalfL;
            tx = ox + (b.x - ox) * 0.35f; ty = b.y * 0.35f;
        }
        tx = Math.Max(-HalfL + 0.6f, Math.Min(HalfL - 0.6f, tx));
        ty = Math.Max(-HalfW + 0.6f, Math.Min(HalfW - 0.6f, ty));
        float want = (float)Math.Atan2(tx - a.x, ty - a.y);
        float err = want - a.h; err = (float)Math.Atan2(Math.Sin(err), Math.Cos(err));
        float dist = Hyp(tx - a.x, ty - a.y);
        turn = err > 0.08f ? 2 : err < -0.08f ? 1 : 0;
        fwd = 0; lat = 0;
        if (charge || (dist > 0.35f && Math.Abs(err) < 0.9f)) fwd = 1;
        if (dist > 0.35f && Math.Abs(err) > 0.25f && Math.Abs(err) < 2.4f) lat = err > 0f ? 1 : 2;
    }

    static float Hyp(float x, float y) => (float)Math.Sqrt(x * x + y * y);
}
