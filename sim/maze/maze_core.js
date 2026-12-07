// Maze: reference copy of the world, observations and rewards in MazeWorld.cs / MazeAgent.cs.
// Keep the two in step. Everything is in cell units: cell (i, j) spans x in [i, i+1], y in [j, j+1],
// x is east, y is north. Heading 0 faces north (+y), positive turns right (clockwise from above),
// so forward = (sin h, cos h). In Unity, x -> x and y -> z, and the heading is the Y rotation.
'use strict';

const N = 1, E = 2, S = 4, W = 8;
const DIRS = [ // bit, dx, dy, opposite
  [N, 0, 1, S], [E, 1, 0, W], [S, 0, -1, N], [W, -1, 0, E],
];

const P = {
  wallHalf: 0.06,      // walls are 0.12 thick, centred on the cell borders
  radius: 0.22,        // the agent is a circle 0.44 across (corridors are 0.88 clear)
  forwardSpeed: 3.0,   // cells per second
  backSpeed: 1.2,
  turnSpeed: 240,      // degrees per second
  dt: 0.02,            // fixed timestep
  decisionPeriod: 5,   // 10 decisions a second
  rays: 16,
  rayRange: 6,         // cells
  patch: 5,            // memory patch is patch x patch cells around the agent
  goalRadius: 0.4,     // reaching within this of the goal's centre wins
  // rewards
  goalReward: 1.0,
  shaping: 1.0,        // total paid for closing the whole maze distance (hidden teacher, training only)
  timePenalty: 0.5,    // total cost of using the whole time limit
  contactPenalty: 0.05,// per second touching a wall
  revisitPenalty: 0.015, // entering a cell for the 4th time or more (no laps); flat, so moving on is never dearer than...
  stillPenalty: 0.06,   // ...standing still: per second with no forward or back
  frontierGoalWeight: 0.5, // the frontier compass prefers openings nearer the goal: path + this x straight-line distance
};
const OBS_SIZE = P.rays * 2 + 3 + P.patch * P.patch + 2 + 2 + 3; // 67

function mulberry32(seed) {
  let a = seed >>> 0;
  return function () {
    a = (a + 0x6D2B79F5) >>> 0;
    let t = a;
    t = Math.imul(t ^ (t >>> 15), t | 1);
    t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

class MazeWorld {
  constructor(rand = Math.random) { this.rand = rand; }

  // ---------- generation ----------
  generate(size, braid = 0.1) {
    const n = size, rand = this.rand;
    this.size = n;
    this.open = new Uint8Array(n * n);
    // recursive backtracker (perfect maze)
    const seen = new Uint8Array(n * n);
    const stack = [Math.floor(rand() * n * n)];
    seen[stack[0]] = 1;
    while (stack.length) {
      const c = stack[stack.length - 1], cx = c % n, cy = (c / n) | 0;
      const opts = [];
      for (const d of DIRS) {
        const nx = cx + d[1], ny = cy + d[2];
        if (nx >= 0 && ny >= 0 && nx < n && ny < n && !seen[ny * n + nx]) opts.push(d);
      }
      if (!opts.length) { stack.pop(); continue; }
      const d = opts[Math.floor(rand() * opts.length)];
      const nc = (cy + d[2]) * n + cx + d[1];
      this.open[c] |= d[0]; this.open[nc] |= d[3];
      seen[nc] = 1; stack.push(nc);
    }
    // braid: knock through some dead ends so there are a few loops
    for (let c = 0; c < n * n; c++) {
      if (bitCount(this.open[c]) !== 1 || rand() >= braid) continue;
      const cx = c % n, cy = (c / n) | 0, opts = [];
      for (const d of DIRS) {
        const nx = cx + d[1], ny = cy + d[2];
        if (nx >= 0 && ny >= 0 && nx < n && ny < n && !(this.open[c] & d[0])) opts.push(d);
      }
      if (!opts.length) continue;
      const d = opts[Math.floor(rand() * opts.length)];
      this.open[c] |= d[0]; this.open[(cy + d[2]) * n + cx + d[1]] |= d[3];
    }
    // start anywhere; goal at least 60% of the farthest maze distance away
    this.start = Math.floor(rand() * n * n);
    const fromStart = this.bfs(this.start);
    let far = 0;
    for (const v of fromStart) far = Math.max(far, v);
    const minD = Math.max(1, Math.ceil(far * 0.6)), cands = [];
    for (let c = 0; c < n * n; c++) if (fromStart[c] >= minD) cands.push(c);
    this.goal = cands[Math.floor(rand() * cands.length)];
    this.dist = this.bfs(this.goal);        // the hidden teacher: maze distance to the goal
    this.visits = new Uint16Array(n * n);
  }

  bfs(from) {
    const n = this.size, d = new Int32Array(n * n).fill(-1), q = [from];
    d[from] = 0;
    for (let h = 0; h < q.length; h++) {
      const c = q[h], cx = c % n, cy = (c / n) | 0;
      for (const dir of DIRS) {
        if (!(this.open[c] & dir[0])) continue;
        const nc = (cy + dir[2]) * n + cx + dir[1];
        if (d[nc] < 0) { d[nc] = d[c] + 1; q.push(nc); }
      }
    }
    return d;
  }

  isOpen(cx, cy, bit) {
    const n = this.size;
    if (cx < 0 || cy < 0 || cx >= n || cy >= n) return false;
    return (this.open[cy * n + cx] & bit) !== 0;
  }
  cellAt(x, y) {
    const n = this.size;
    const cx = Math.min(n - 1, Math.max(0, Math.floor(x))), cy = Math.min(n - 1, Math.max(0, Math.floor(y)));
    return cy * n + cx;
  }

  // ---------- agent ----------
  place(heading) {
    const n = this.size;
    this.x = (this.start % n) + 0.5;
    this.y = ((this.start / n) | 0) + 0.5;
    this.h = heading;
    this.cell = this.start;
    this.visits[this.cell] = 1;
  }

  // move: 0 stay, 1 forward, 2 back. turn: 0 none, 1 left, 2 right. Returns true if touching a wall.
  step(move, turn, dt = P.dt) {
    if (turn === 1) this.h -= P.turnSpeed * Math.PI / 180 * dt;
    if (turn === 2) this.h += P.turnSpeed * Math.PI / 180 * dt;
    this.h = wrap(this.h);
    const v = move === 1 ? P.forwardSpeed : move === 2 ? -P.backSpeed : 0;
    this.x += Math.sin(this.h) * v * dt;
    this.y += Math.cos(this.h) * v * dt;
    const touching = this.collide();
    const c = this.cellAt(this.x, this.y);
    this.entered = c !== this.cell;
    if (this.entered) { this.cell = c; this.visits[c]++; }
    return touching;
  }

  // Push the circle out of every wall near it. Walls are segments on cell borders, thickened by wallHalf
  // with round ends, so corners are smooth and the agent slides.
  collide() {
    const reach = P.radius + P.wallHalf;
    let touching = false;
    for (let pass = 0; pass < 2; pass++) {
      const cx = Math.floor(this.x), cy = Math.floor(this.y);
      for (let j = cy - 1; j <= cy + 1; j++) for (let i = cx - 1; i <= cx + 1; i++) {
        // each cell owns its south and west borders (the outer north/east edges are handled below)
        for (const seg of this.ownedWalls(i, j)) {
          const [ax, ay, bx, by] = seg;
          const px = clamp(this.x, Math.min(ax, bx), Math.max(ax, bx));
          const py = clamp(this.y, Math.min(ay, by), Math.max(ay, by));
          const dx = this.x - px, dy = this.y - py, d2 = dx * dx + dy * dy;
          if (d2 < reach * reach) {
            touching = true;
            const d = Math.sqrt(d2) || 1e-6;
            this.x = px + dx / d * reach;
            this.y = py + dy / d * reach;
          }
        }
      }
    }
    return touching;
  }

  // Closed borders owned by cell (i, j): its south and west sides, plus north/east on the outer edge.
  // Cells outside the maze own nothing, except the row/column just past the edge, which own the boundary.
  ownedWalls(i, j) {
    const n = this.size, out = [];
    if (i < 0 || j < 0 || i > n || j > n) return out;
    // horizontal border at y = j under cell (i, j): the edge of the maze, or a closed south side
    if (i < n && (j === 0 || j === n || !(this.open[j * n + i] & S))) out.push([i, j, i + 1, j]);
    // vertical border at x = i left of cell (i, j)
    if (j < n && (i === 0 || i === n || !(this.open[j * n + i] & W))) out.push([i, j, i, j + 1]);
    return out;
  }

  // Grid ray from the agent: distance to the first closed border (in cells, clipped to range),
  // and whether the ray crosses into the goal cell before it.
  ray(angle) {
    const n = this.size, dx = Math.sin(angle), dy = Math.cos(angle);
    let cx = Math.floor(this.x), cy = Math.floor(this.y);
    const sx = dx > 0 ? 1 : -1, sy = dy > 0 ? 1 : -1;
    const tdx = Math.abs(dx) < 1e-9 ? Infinity : Math.abs(1 / dx);
    const tdy = Math.abs(dy) < 1e-9 ? Infinity : Math.abs(1 / dy);
    let tx = Math.abs(dx) < 1e-9 ? Infinity : ((sx > 0 ? cx + 1 - this.x : this.x - cx) * tdx);
    let ty = Math.abs(dy) < 1e-9 ? Infinity : ((sy > 0 ? cy + 1 - this.y : this.y - cy) * tdy);
    let goalSeen = (cy * n + cx) === this.goal;
    while (true) {
      const t = Math.min(tx, ty);
      if (t >= P.rayRange) return [P.rayRange, goalSeen];
      if (tx < ty) {
        const bit = sx > 0 ? E : W;
        if (!this.isOpen(cx, cy, bit)) return [Math.max(0, t - P.wallHalf / Math.abs(dx)), goalSeen];
        cx += sx; tx += tdx;
      } else {
        const bit = sy > 0 ? N : S;
        if (!this.isOpen(cx, cy, bit)) return [Math.max(0, t - P.wallHalf / Math.abs(dy)), goalSeen];
        cy += sy; ty += tdy;
      }
      if (cy * n + cx === this.goal) goalSeen = true;
    }
  }

  goalCentre() { const n = this.size; return [(this.goal % n) + 0.5, ((this.goal / n) | 0) + 0.5]; }
  atGoal() { const [gx, gy] = this.goalCentre(); return Math.hypot(gx - this.x, gy - this.y) < P.goalRadius; }

  // ---------- the frontier: its own map of where it hasn't been ----------
  // From the cells it has visited it knows their open sides, and so the openings it never went through.
  // frontier() finds the best of those (fewest steps through cells it knows, plus frontierGoalWeight x
  // the straight-line distance from there to the goal) and the first cell to head for on the way.
  // Returns { target, next, steps } or null once there is nowhere new to go.
  frontier() {
    const n = this.size, from = this.cell;
    const d = new Int32Array(n * n).fill(-1), parent = new Int32Array(n * n).fill(-1), q = [from];
    d[from] = 0;
    const [gx, gy] = this.goalCentre();
    let best = -1, bestScore = Infinity;
    for (let h = 0; h < q.length; h++) {
      const c = q[h], cx = c % n, cy = (c / n) | 0;
      for (const dir of DIRS) {
        if (!(this.open[c] & dir[0])) continue;
        const nc = (cy + dir[2]) * n + cx + dir[1];
        if (d[nc] >= 0) continue;
        d[nc] = d[c] + 1; parent[nc] = c;
        if (this.visits[nc] > 0) { q.push(nc); continue; }
        const score = d[nc] + P.frontierGoalWeight * Math.hypot((nc % n) + 0.5 - gx, ((nc / n) | 0) + 0.5 - gy);
        if (score < bestScore) { bestScore = score; best = nc; }
      }
    }
    if (best < 0) return null;
    let next = best;
    while (parent[next] !== from) next = parent[next];
    return { target: best, next, steps: d[best] };
  }

  // ---------- observations (67) ----------
  observe(useCompass = true) {
    const o = [], n = this.size;
    // 1. rays all round, starting straight ahead, clockwise: wall distance 0..1 and goal seen 0/1 (32)
    for (let r = 0; r < P.rays; r++) {
      const [d, g] = this.ray(this.h + r * 2 * Math.PI / P.rays);
      o.push(d / P.rayRange, g ? 1 : 0);
    }
    // 2. compass: straight-line direction to the goal in the agent's frame, and distance / size (3)
    const [gx, gy] = this.goalCentre();
    const wx = gx - this.x, wy = gy - this.y, len = Math.hypot(wx, wy) || 1e-6;
    const s = Math.sin(this.h), c = Math.cos(this.h);
    if (useCompass) o.push((wx * c - wy * s) / len, (wx * s + wy * c) / len, Math.min(1, len / n));
    else o.push(0, 0, 0);
    // 3. memory: visits in the 5 x 5 cells around it, turned to the nearest compass point it faces (25)
    //    -1 = outside the maze, 0 = never been, then log2(1 + visits) / 4: 1 visit 0.25, 3 visits 0.5, 15+ visits 1
    //    (log scale so a loop it keeps lapping still looks busier than the way out)
    const k = ((Math.round(this.h / (Math.PI / 2)) % 4) + 4) % 4;
    const fwd = [[0, 1], [1, 0], [0, -1], [-1, 0]][k], right = [[1, 0], [0, -1], [-1, 0], [0, 1]][k];
    const ccx = this.cell % n, ccy = (this.cell / n) | 0, half = (P.patch - 1) / 2;
    for (let b = half; b >= -half; b--) for (let a = -half; a <= half; a++) {
      const px = ccx + a * right[0] + b * fwd[0], py = ccy + a * right[1] + b * fwd[1];
      if (px < 0 || py < 0 || px >= n || py >= n) o.push(-1);
      else o.push(visitValue(this.visits[py * n + px]));
    }
    // 4. heading left over after that compass point (2)
    const rest = this.h - k * Math.PI / 2;
    o.push(Math.sin(rest), Math.cos(rest));
    // 5. where it is inside its cell, in the same frame, -0.5..0.5 (2)
    const fx = this.x - ccx - 0.5, fy = this.y - ccy - 0.5;
    o.push(fx * right[0] + fy * right[1], fx * fwd[0] + fy * fwd[1]);
    // 6. frontier compass: which way to head for the best opening it hasn't been through yet, in its own
    //    frame, and how many cells away; (0, 0, -1) once there is nowhere new left (3)
    const fr = this.frontier();
    if (fr) {
      const wx2 = (fr.next % n) + 0.5 - this.x, wy2 = ((fr.next / n) | 0) + 0.5 - this.y, l2 = Math.hypot(wx2, wy2) || 1e-6;
      o.push((wx2 * c - wy2 * s) / l2, (wx2 * s + wy2 * c) / l2, Math.min(1, fr.steps / (2 * n)));
    } else o.push(0, 0, -1);
    return o;
  }

  timeLimit() { return 8 + 0.6 * this.size * this.size; } // seconds
}

// Episode runner with the same rewards as MazeAgent.cs. policy(obs, world) -> [move, turn] per decision.
function runEpisode(world, size, policy, opts = {}) {
  const braid = opts.braid ?? 0.25, shaping = opts.shaping ?? P.shaping;
  world.generate(size, braid);
  world.place(Math.floor(world.rand() * 4) * Math.PI / 2 + (world.rand() - 0.5) * 0.6);
  const startD = Math.max(1, world.dist[world.cell]);
  let prevD = world.dist[world.cell], reward = 0, t = 0, steps = 0, action = [0, 0], contacts = 0;
  const limit = world.timeLimit();
  while (true) {
    if (steps % P.decisionPeriod === 0) action = policy(world.observe(opts.useCompass ?? true), world);
    const touching = world.step(action[0], action[1]);
    steps++; t += P.dt;
    reward -= P.timePenalty * P.dt / limit;
    if (touching) { reward -= P.contactPenalty * P.dt; contacts++; }
    if (world.entered && world.visits[world.cell] >= 4) reward -= P.revisitPenalty;
    if (action[0] === 0) reward -= P.stillPenalty * P.dt;
    const d = world.dist[world.cell];
    reward += shaping * (prevD - d) / startD;
    prevD = d;
    if (world.atGoal()) { reward += P.goalReward; return { win: true, reward, t, steps, startD, contacts }; }
    if (t >= limit) return { win: false, reward, t, steps, startD, contacts };
  }
}

// Scripted pilot that cheats: follows the hidden maze distance downhill. Tests that the world is solvable.
function autopilot(_obs, w) {
  const n = w.size, cx = w.cell % n, cy = (w.cell / n) | 0;
  let tx, ty;
  if (w.cell === w.goal) [tx, ty] = w.goalCentre();
  else {
    let best = null;
    for (const d of DIRS) if (w.open[w.cell] & d[0]) {
      const nc = (cy + d[2]) * n + cx + d[1];
      if (!best || w.dist[nc] < w.dist[best[0]]) best = [nc, d];
    }
    const [nc, d] = best;
    // aim for the doorway first if we're off to the side, then the next cell's centre
    const doorX = cx + 0.5 + d[1] * 0.5, doorY = cy + 0.5 + d[2] * 0.5;
    const lateral = d[1] ? Math.abs(w.y - doorY) : Math.abs(w.x - doorX);
    if (lateral > 0.15 && Math.hypot(doorX - w.x, doorY - w.y) > 0.3) { tx = doorX; ty = doorY; }
    else { tx = (nc % n) + 0.5; ty = ((nc / n) | 0) + 0.5; }
  }
  const want = Math.atan2(tx - w.x, ty - w.y), err = wrap(want - w.h);
  const turn = err > 0.2 ? 2 : err < -0.2 ? 1 : 0;
  const move = Math.abs(err) < 0.9 ? 1 : 0;
  return [move, turn];
}

function visitValue(v) { return Math.min(1, Math.log2(1 + v) / 4); }
function wrap(a) { while (a > Math.PI) a -= 2 * Math.PI; while (a < -Math.PI) a += 2 * Math.PI; return a; }
function clamp(v, a, b) { return v < a ? a : v > b ? b : v; }
function bitCount(v) { let c = 0; while (v) { c += v & 1; v >>= 1; } return c; }

module.exports = { MazeWorld, P, OBS_SIZE, N, E, S, W, runEpisode, autopilot, mulberry32, wrap };
