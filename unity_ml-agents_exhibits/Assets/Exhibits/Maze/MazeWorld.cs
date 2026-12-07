using System;
using System.Collections.Generic;

/// <summary>
/// The maze in plain math (no Unity physics), so the same rules port to JS for the web.
/// sim/maze/maze_core.js is the reference copy: keep the two in step.
///
/// Everything is in cell units. Cell (i, j) spans x in [i, i+1], y in [j, j+1]; x is east, y is north.
/// Heading 0 faces north (+y) and positive turns right, so forward = (sin h, cos h). In Unity x maps to x,
/// y to z, and the heading (in degrees) is the Y rotation.
///
/// Walls sit on the cell borders, 2 * WallHalf thick. The agent is a circle that slides along them.
/// </summary>
public class MazeWorld
{
    public const int N = 1, E = 2, S = 4, W = 8;
    static readonly int[,] Dirs = { { N, 0, 1, S }, { E, 1, 0, W }, { S, 0, -1, N }, { W, -1, 0, E } };

    public const float WallHalf = 0.06f;
    public const float Radius = 0.22f;
    public const float ForwardSpeed = 3f;   // cells per second
    public const float BackSpeed = 1.2f;
    public const float TurnSpeed = 240f;    // degrees per second
    public const int Rays = 16;
    public const float RayRange = 6f;
    public const int Patch = 5;
    public const float GoalRadius = 0.4f;
    public const float FrontierGoalWeight = 0.5f;
    public const int ObsSize = Rays * 2 + 3 + Patch * Patch + 2 + 2 + 3; // 67

    public int Size { get; private set; }
    public byte[] Open { get; private set; }     // open sides per cell (N/E/S/W bits)
    public int[] Dist { get; private set; }      // maze distance to the goal: the hidden teacher
    public int[] Visits { get; private set; }    // the agent's own memory of where it has been
    public int Start { get; private set; }
    public int Goal { get; private set; }

    public float X, Y, H;                         // agent position (cells) and heading (radians)
    public int Cell { get; private set; }
    public bool Entered { get; private set; }     // moved into a new cell on the last step

    readonly Random rand;
    public MazeWorld(int seed) { rand = new Random(seed); }
    public float Rand() => (float)rand.NextDouble();

    // ---------- generation ----------

    /// <summary>A recursive-backtracker maze, with `braid` of the dead ends knocked through so there are a few loops.</summary>
    public void Generate(int size, float braid)
    {
        int n = Size = Math.Max(2, size);
        Open = new byte[n * n];
        var seen = new bool[n * n];
        var stack = new List<int> { rand.Next(n * n) };
        seen[stack[0]] = true;
        var opts = new List<int>(4);
        while (stack.Count > 0)
        {
            int c = stack[stack.Count - 1], cx = c % n, cy = c / n;
            opts.Clear();
            for (int d = 0; d < 4; d++)
            {
                int nx = cx + Dirs[d, 1], ny = cy + Dirs[d, 2];
                if (nx >= 0 && ny >= 0 && nx < n && ny < n && !seen[ny * n + nx]) opts.Add(d);
            }
            if (opts.Count == 0) { stack.RemoveAt(stack.Count - 1); continue; }
            int k = opts[rand.Next(opts.Count)];
            int nc = (cy + Dirs[k, 2]) * n + cx + Dirs[k, 1];
            Open[c] |= (byte)Dirs[k, 0];
            Open[nc] |= (byte)Dirs[k, 3];
            seen[nc] = true;
            stack.Add(nc);
        }

        for (int c = 0; c < n * n; c++)
        {
            if (BitCount(Open[c]) != 1 || Rand() >= braid) continue;
            int cx = c % n, cy = c / n;
            opts.Clear();
            for (int d = 0; d < 4; d++)
            {
                int nx = cx + Dirs[d, 1], ny = cy + Dirs[d, 2];
                if (nx >= 0 && ny >= 0 && nx < n && ny < n && (Open[c] & Dirs[d, 0]) == 0) opts.Add(d);
            }
            if (opts.Count == 0) continue;
            int k = opts[rand.Next(opts.Count)];
            Open[c] |= (byte)Dirs[k, 0];
            Open[(cy + Dirs[k, 2]) * n + cx + Dirs[k, 1]] |= (byte)Dirs[k, 3];
        }

        // Start anywhere; the goal at least 60% of the farthest maze distance away.
        Start = rand.Next(n * n);
        int[] fromStart = Bfs(Start);
        int far = 0;
        foreach (int v in fromStart) far = Math.Max(far, v);
        int minD = Math.Max(1, (int)Math.Ceiling(far * 0.6f));
        var cands = new List<int>();
        for (int c = 0; c < n * n; c++) if (fromStart[c] >= minD) cands.Add(c);
        Goal = cands[rand.Next(cands.Count)];
        Dist = Bfs(Goal);
        Visits = new int[n * n];
    }

    public int[] Bfs(int from)
    {
        int n = Size;
        var d = new int[n * n];
        for (int i = 0; i < d.Length; i++) d[i] = -1;
        var q = new List<int> { from };
        d[from] = 0;
        for (int h = 0; h < q.Count; h++)
        {
            int c = q[h], cx = c % n, cy = c / n;
            for (int k = 0; k < 4; k++)
            {
                if ((Open[c] & Dirs[k, 0]) == 0) continue;
                int nc = (cy + Dirs[k, 2]) * n + cx + Dirs[k, 1];
                if (d[nc] < 0) { d[nc] = d[c] + 1; q.Add(nc); }
            }
        }
        return d;
    }

    public bool IsOpen(int cx, int cy, int bit)
    {
        int n = Size;
        if (cx < 0 || cy < 0 || cx >= n || cy >= n) return false;
        return (Open[cy * n + cx] & bit) != 0;
    }

    public int CellAt(float x, float y)
    {
        int n = Size;
        int cx = Math.Min(n - 1, Math.Max(0, (int)Math.Floor(x)));
        int cy = Math.Min(n - 1, Math.Max(0, (int)Math.Floor(y)));
        return cy * n + cx;
    }

    public void CellCentre(int c, out float x, out float y) { x = c % Size + 0.5f; y = c / Size + 0.5f; }

    // ---------- the agent ----------

    public void Place(float heading)
    {
        CellCentre(Start, out X, out Y);
        H = heading;
        Cell = Start;
        Visits[Cell] = 1;
        Entered = false;
    }

    /// <summary>move: 0 stay, 1 forward, 2 back. turn: 0 none, 1 left, 2 right. Returns true if touching a wall.</summary>
    public bool Step(int move, int turn, float dt)
    {
        float rate = TurnSpeed * (float)Math.PI / 180f * dt;
        if (turn == 1) H -= rate;
        if (turn == 2) H += rate;
        H = Wrap(H);
        float v = move == 1 ? ForwardSpeed : move == 2 ? -BackSpeed : 0f;
        X += (float)Math.Sin(H) * v * dt;
        Y += (float)Math.Cos(H) * v * dt;
        bool touching = Collide();
        int c = CellAt(X, Y);
        Entered = c != Cell;
        if (Entered) { Cell = c; Visits[c]++; }
        return touching;
    }

    readonly List<(float ax, float ay, float bx, float by)> segs = new List<(float, float, float, float)>(4);

    bool Collide()
    {
        float reach = Radius + WallHalf;
        bool touching = false;
        for (int pass = 0; pass < 2; pass++)
        {
            int cx = (int)Math.Floor(X), cy = (int)Math.Floor(Y);
            for (int j = cy - 1; j <= cy + 1; j++)
                for (int i = cx - 1; i <= cx + 1; i++)
                {
                    OwnedWalls(i, j, segs);
                    foreach (var s in segs)
                    {
                        float px = Clamp(X, Math.Min(s.ax, s.bx), Math.Max(s.ax, s.bx));
                        float py = Clamp(Y, Math.Min(s.ay, s.by), Math.Max(s.ay, s.by));
                        float dx = X - px, dy = Y - py, d2 = dx * dx + dy * dy;
                        if (d2 < reach * reach)
                        {
                            touching = true;
                            float d = (float)Math.Sqrt(d2);
                            if (d < 1e-6f) d = 1e-6f;
                            X = px + dx / d * reach;
                            Y = py + dy / d * reach;
                        }
                    }
                }
        }
        return touching;
    }

    /// <summary>Closed borders owned by (i, j): the one under it (y = j) and the one left of it (x = i). i and j run 0..Size.</summary>
    public void OwnedWalls(int i, int j, List<(float ax, float ay, float bx, float by)> outList)
    {
        outList.Clear();
        int n = Size;
        if (i < 0 || j < 0 || i > n || j > n) return;
        if (i < n && (j == 0 || j == n || (Open[j * n + i] & S) == 0)) outList.Add((i, j, i + 1, j));
        if (j < n && (i == 0 || i == n || (Open[j * n + i] & W) == 0)) outList.Add((i, j, i, j + 1));
    }

    /// <summary>Grid ray from the agent: distance to the first closed border (clipped to RayRange) and whether it crosses into the goal cell first.</summary>
    public float Ray(float angle, out bool goalSeen)
    {
        int n = Size;
        float dx = (float)Math.Sin(angle), dy = (float)Math.Cos(angle);
        int cx = (int)Math.Floor(X), cy = (int)Math.Floor(Y);
        int sx = dx > 0 ? 1 : -1, sy = dy > 0 ? 1 : -1;
        bool noX = Math.Abs(dx) < 1e-9f, noY = Math.Abs(dy) < 1e-9f;
        float tdx = noX ? float.PositiveInfinity : Math.Abs(1f / dx);
        float tdy = noY ? float.PositiveInfinity : Math.Abs(1f / dy);
        float tx = noX ? float.PositiveInfinity : (sx > 0 ? cx + 1 - X : X - cx) * tdx;
        float ty = noY ? float.PositiveInfinity : (sy > 0 ? cy + 1 - Y : Y - cy) * tdy;
        goalSeen = cy * n + cx == Goal;
        while (true)
        {
            float t = Math.Min(tx, ty);
            if (t >= RayRange) return RayRange;
            if (tx < ty)
            {
                if (!IsOpen(cx, cy, sx > 0 ? E : W)) return Math.Max(0f, t - WallHalf / Math.Abs(dx));
                cx += sx; tx += tdx;
            }
            else
            {
                if (!IsOpen(cx, cy, sy > 0 ? N : S)) return Math.Max(0f, t - WallHalf / Math.Abs(dy));
                cy += sy; ty += tdy;
            }
            if (cy * n + cx == Goal) goalSeen = true;
        }
    }

    public bool AtGoal()
    {
        CellCentre(Goal, out float gx, out float gy);
        float dx = gx - X, dy = gy - Y;
        return dx * dx + dy * dy < GoalRadius * GoalRadius;
    }

    /// <summary>Seconds allowed for this maze.</summary>
    public float TimeLimit => 8f + 0.6f * Size * Size;

    // ---------- the frontier: its own map of where it hasn't been ----------

    /// <summary>
    /// From the cells it has visited it knows their open sides, and so the openings it never went through.
    /// Finds the best of those (fewest steps through cells it knows, plus FrontierGoalWeight x the straight-line
    /// distance from there to the goal) and the first cell to head for on the way. False once there is nowhere new.
    /// </summary>
    public bool Frontier(out int target, out int next, out int steps)
    {
        int n = Size, from = Cell;
        target = next = -1; steps = 0;
        if (fd == null || fd.Length != n * n) { fd = new int[n * n]; fparent = new int[n * n]; }
        for (int i = 0; i < n * n; i++) { fd[i] = -1; fparent[i] = -1; }
        fq.Clear(); fq.Add(from); fd[from] = 0;
        CellCentre(Goal, out float gx, out float gy);
        float bestScore = float.MaxValue;
        for (int h = 0; h < fq.Count; h++)
        {
            int c = fq[h], cx = c % n, cy = c / n;
            for (int k = 0; k < 4; k++)
            {
                if ((Open[c] & Dirs[k, 0]) == 0) continue;
                int nc = (cy + Dirs[k, 2]) * n + cx + Dirs[k, 1];
                if (fd[nc] >= 0) continue;
                fd[nc] = fd[c] + 1; fparent[nc] = c;
                if (Visits[nc] > 0) { fq.Add(nc); continue; }
                float dx = nc % n + 0.5f - gx, dy = nc / n + 0.5f - gy;
                float score = fd[nc] + FrontierGoalWeight * (float)Math.Sqrt(dx * dx + dy * dy);
                if (score < bestScore) { bestScore = score; target = nc; }
            }
        }
        if (target < 0) return false;
        next = target;
        while (fparent[next] != from) next = fparent[next];
        steps = fd[target];
        return true;
    }

    int[] fd, fparent;
    readonly List<int> fq = new List<int>();

    // ---------- observations (ObsSize = 67), same order as maze_core.js ----------

    static readonly int[,] Fwd = { { 0, 1 }, { 1, 0 }, { 0, -1 }, { -1, 0 } };
    static readonly int[,] Right = { { 1, 0 }, { 0, -1 }, { -1, 0 }, { 0, 1 } };

    public void Observe(float[] o, bool useCompass)
    {
        int n = Size, i = 0;
        // 1. rays all round, from straight ahead clockwise: wall distance 0..1 and goal seen 0/1 (32)
        for (int r = 0; r < Rays; r++)
        {
            float d = Ray(H + r * 2f * (float)Math.PI / Rays, out bool g);
            o[i++] = d / RayRange;
            o[i++] = g ? 1f : 0f;
        }
        // 2. compass: straight-line direction to the goal in its own frame, and distance / size (3)
        CellCentre(Goal, out float gx, out float gy);
        float wx = gx - X, wy = gy - Y, len = (float)Math.Sqrt(wx * wx + wy * wy);
        if (len < 1e-6f) len = 1e-6f;
        float s = (float)Math.Sin(H), c = (float)Math.Cos(H);
        if (useCompass)
        {
            o[i++] = (wx * c - wy * s) / len;
            o[i++] = (wx * s + wy * c) / len;
            o[i++] = Math.Min(1f, len / n);
        }
        else { o[i++] = 0f; o[i++] = 0f; o[i++] = 0f; }
        // 3. memory: visits in the 5 x 5 cells around it, turned to the compass point it faces most (25)
        //    -1 outside the maze, 0 never been, then log2(1 + visits) / 4: 1 visit 0.25, 3 visits 0.5, 15+ visits 1
        //    (log scale so a loop it keeps lapping still looks busier than the way out). Rows run far to near, columns left to right.
        int k = (((int)Math.Floor(H / (Math.PI / 2) + 0.5) % 4) + 4) % 4; // rounds like JS Math.round
        int ccx = Cell % n, ccy = Cell / n, half = (Patch - 1) / 2;
        for (int b = half; b >= -half; b--)
            for (int a = -half; a <= half; a++)
            {
                int px = ccx + a * Right[k, 0] + b * Fwd[k, 0], py = ccy + a * Right[k, 1] + b * Fwd[k, 1];
                o[i++] = px < 0 || py < 0 || px >= n || py >= n ? -1f : VisitValue(Visits[py * n + px]);
            }
        // 4. heading left over after that compass point (2)
        float rest = H - k * (float)Math.PI / 2f;
        o[i++] = (float)Math.Sin(rest);
        o[i++] = (float)Math.Cos(rest);
        // 5. where it is inside its cell, in the same frame, -0.5..0.5 (2)
        float fx = X - ccx - 0.5f, fy = Y - ccy - 0.5f;
        o[i++] = fx * Right[k, 0] + fy * Right[k, 1];
        o[i++] = fx * Fwd[k, 0] + fy * Fwd[k, 1];
        // 6. frontier compass: which way to head for the best opening it hasn't been through yet, in its own
        //    frame, and how many cells away; (0, 0, -1) once there is nowhere new left (3)
        if (Frontier(out _, out int next, out int steps))
        {
            float wx2 = next % n + 0.5f - X, wy2 = next / n + 0.5f - Y;
            float l2 = (float)Math.Sqrt(wx2 * wx2 + wy2 * wy2);
            if (l2 < 1e-6f) l2 = 1e-6f;
            o[i++] = (wx2 * c - wy2 * s) / l2;
            o[i++] = (wx2 * s + wy2 * c) / l2;
            o[i++] = Math.Min(1f, steps / (2f * n));
        }
        else { o[i++] = 0f; o[i++] = 0f; o[i++] = -1f; }
    }

    // ---------- scripted pilot (cheats with the hidden distance; for testing the scene) ----------

    public void Autopilot(out int move, out int turn)
    {
        int n = Size, cx = Cell % n, cy = Cell / n;
        float tx, ty;
        if (Cell == Goal) CellCentre(Goal, out tx, out ty);
        else
        {
            int best = -1, bestK = 0;
            for (int k = 0; k < 4; k++)
            {
                if ((Open[Cell] & Dirs[k, 0]) == 0) continue;
                int nc = (cy + Dirs[k, 2]) * n + cx + Dirs[k, 1];
                if (best < 0 || Dist[nc] < Dist[best]) { best = nc; bestK = k; }
            }
            float doorX = cx + 0.5f + Dirs[bestK, 1] * 0.5f, doorY = cy + 0.5f + Dirs[bestK, 2] * 0.5f;
            float lateral = Dirs[bestK, 1] != 0 ? Math.Abs(Y - doorY) : Math.Abs(X - doorX);
            float ddx = doorX - X, ddy = doorY - Y;
            if (lateral > 0.15f && ddx * ddx + ddy * ddy > 0.09f) { tx = doorX; ty = doorY; }
            else CellCentre(best, out tx, out ty);
        }
        float err = Wrap((float)Math.Atan2(tx - X, ty - Y) - H);
        turn = err > 0.2f ? 2 : err < -0.2f ? 1 : 0;
        move = Math.Abs(err) < 0.9f ? 1 : 0;
    }

    public static float Wrap(float a)
    {
        while (a > Math.PI) a -= 2f * (float)Math.PI;
        while (a < -Math.PI) a += 2f * (float)Math.PI;
        return a;
    }

    public static float VisitValue(int v) => Math.Min(1f, (float)(Math.Log(1 + v, 2) / 4.0));

    static float Clamp(float v, float a, float b) => v < a ? a : v > b ? b : v;
    static int BitCount(int v) { int c = 0; while (v != 0) { c += v & 1; v >>= 1; } return c; }
}
