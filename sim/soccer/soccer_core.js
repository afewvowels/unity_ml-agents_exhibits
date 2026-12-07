// SoccerTwos: reference copy of the world, observations and rewards in SoccerWorld.cs / SoccerTwosAgent.cs.
// Keep the two in step. A rebuild of the ML-Agents "SoccerTwos" example scene (2 v 2, MA-POCA, self-play)
// as a hand-written 2D world, so the same brain can later run in a small JS page.
//
// Units are metres. x runs along the pitch (goal to goal), y across it; in Unity x -> x and y -> z.
// Heading 0 faces +y, positive turns right (clockwise from above), so forward = (sin h, cos h),
// right = (cos h, -sin h), and the Unity Y rotation is h in degrees.
// Team 0 (blue) defends the -x goal and attacks +x; team 1 (purple) the other way round.
'use strict';

const P = {
  dt: 0.02,                 // Unity fixed step (50 Hz)
  halfL: 16, halfW: 10,     // pitch inside the walls: 32 x 20
  corner: 2,                // 45-degree bevels so the ball never wedges in a corner
  goalHalf: 3, goalDepth: 2,
  agentR: 0.5, ballR: 0.45,
  speed: 4.0,               // forward, m/s
  backSpeed: 3.0,
  latSpeed: 3.0,
  turnRate: 3.0,            // rad/s (~170 deg/s)
  accel: 10,                // how fast an agent reaches the speed it asks for (1/s)
  ballDrag: 0.55,           // 1/s
  ballMax: 18,
  wallBounce: 0.75, bodyBounce: 0.5,
  kickSpeed: 7.0,           // added along agent->ball when it runs into the ball moving forward
  kickCone: Math.cos(55 * Math.PI / 180),
  kickCooldown: 0.4,
  // height: the players stay on the ground, the ball can fly
  gravity: 9.81,
  headH: 0.9,               // a ball whose bottom is this high passes over the players
  crossbar: 2.5,            // a ball whose top is above this can't go in (it hits the bar or the net above)
  groundBounce: 0.45,       // vertical bounce on the grass
  airDrag: 0.15,            // 1/s in the air (rolling drag is ballDrag)
  chipUp: 5.5,              // chip: up, m/s
  chipFwd: 3.0,             // chip: added along agent->ball instead of kickSpeed
  chipMin: 2.5, chipMax: 7.5,   // scripted player only: chips over an opponent this far ahead of the ball
  maxSteps: 5000,           // physics steps per game (100 s), like SoccerEnvController.MaxEnvironmentSteps
  // Stalling costs both teams this much over a full game (environment parameter stall_penalty). It's
  // not paid in the last stallQuiet steps, so a game that times out ends on a zero reward and
  // self-play's ELO still reads it as a draw (it calls the game from the sign of the final reward).
  stallPenalty: 0.5,
  stallQuiet: 10,
  // The idle-ball tax (environment parameter idle_penalty): once nobody has touched the ball for
  // idleAfter steps (3 s), both teams pay this much more per 100 s until someone does. soccer-05 would
  // leave a loose ball far from everyone for 20-40 s, each side holding its shape rather than risk the
  // race. Whoever goes for it stops the bill for both; touching itself pays nothing, so it can't be farmed.
  idlePenalty: 1.0,
  idleAfter: 150,
  // ray sensors, laid out like two RayPerceptionSensorComponent3Ds
  rayLength: 20, castRadius: 0.5,
  fwdRays: 5, fwdDeg: 60,   // 11 rays over +-60 degrees
  backRays: 1, backDeg: 45, // 3 rays over +-45 degrees, looking backwards
};
// Detectable tags, relative to the agent's own team (the original uses absolute colours; relative ones
// let one shared brain play either side without having to work out which colour it is).
const TAGS = ['ball', 'ownGoal', 'opponentGoal', 'wall', 'teammate', 'opponent'];
const NT = TAGS.length;
const RAYS = (2 * P.fwdRays + 1) + (2 * P.backRays + 1);
const RAY_OBS = RAYS * (NT + 2);   // 14 rays x 8 = 112, laid out like the original's two ray sensors
// + ball height and vertical speed (2) + the ball compass (7) = 121 per frame; Unity stacks 3 -> 363
const OBS_SIZE = RAY_OBS + 2 + 7;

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

// Wall segments. goal: -1 none, 0 the goal team 0 defends (-x), 1 the goal team 1 defends (+x).
function buildWalls() {
  const L = P.halfL, W = P.halfW, c = P.corner, g = P.goalHalf, D = P.goalDepth;
  const pts = [
    [-L, g], [-L, W - c], [-L + c, W], [L - c, W], [L, W - c], [L, g],
    [L + D, g], [L + D, -g], [L, -g],
    [L, -W + c], [L - c, -W], [-L + c, -W], [-L, -W + c], [-L, -g],
    [-L - D, -g], [-L - D, g], [-L, g],
  ];
  const segs = [];
  for (let i = 0; i < pts.length - 1; i++) {
    const [ax, ay] = pts[i], [bx, by] = pts[i + 1];
    let goal = -1;
    if (Math.min(ax, bx) >= L - 1e-6 && (ax > L + 1e-6 || bx > L + 1e-6)) goal = 1;
    if (Math.max(ax, bx) <= -L + 1e-6 && (ax < -L - 1e-6 || bx < -L - 1e-6)) goal = 0;
    segs.push({ ax, ay, bx, by, goal });
  }
  return segs;
}
const WALLS = buildWalls();
// The goal lines, a wall for the players only: the net is for the ball. A goalie can stand on the line.
const GOAL_LINES = [-1, 1].map(s => ({ ax: s * P.halfL, ay: -P.goalHalf, bx: s * P.halfL, by: P.goalHalf, goal: -1 }));

class SoccerWorld {
  constructor(seed = 1) {
    this.rand = mulberry32(seed);
    // agents 0,1 = team 0 (blue), 2,3 = team 1 (purple)
    this.agents = [0, 1, 2, 3].map(i => ({
      team: i < 2 ? 0 : 1, x: 0, y: 0, h: 0, vx: 0, vy: 0,
      act: [0, 0, 0, 0], cool: 0, touched: false, wasTouching: false, newTouch: false, sincePaid: 0,
    }));
    this.ball = { x: 0, y: 0, z: 0, vx: 0, vy: 0, vz: 0 }; // z = height of the bottom of the ball
    this.steps = 0;
    this.lastTouch = -1;
    this.lastPaid = -1;
    this.idleSteps = 0;
    this.reset();
  }

  // Kick-off: ball near the centre spot, each side near its own half's two spots, facing upfield.
  reset() {
    const r = this.rand;
    this.ball.x = (r() - 0.5) * 4; this.ball.y = (r() - 0.5) * 4;
    this.ball.vx = this.ball.vy = 0;
    this.ball.z = this.ball.vz = 0;
    for (let i = 0; i < 4; i++) {
      const a = this.agents[i];
      const side = a.team === 0 ? -1 : 1;
      const slot = (i % 2) ? 1 : -1;
      a.x = side * (7 + (r() - 0.5) * 3);
      a.y = slot * (3.5 + (r() - 0.5) * 3);
      a.h = (a.team === 0 ? Math.PI / 2 : -Math.PI / 2) + (r() - 0.5) * 1.0;
      a.vx = a.vy = 0; a.act = [0, 0, 0, 0]; a.cool = 0;
      a.touched = a.wasTouching = a.newTouch = false; a.sincePaid = 99;
    }
    this.steps = 0;
    this.lastTouch = -1;
    this.lastPaid = -1;
    this.idleSteps = 0;
  }

  // fwd: none/forward/back, lat: none/right/left, turn: none/left/right, kick: ground/chip
  setAction(i, fwd, lat, turn, kick = 0) { this.agents[i].act = [fwd, lat, turn, kick]; }

  // One physics step. Returns -1 while play goes on, or the team (0/1) that just scored.
  step() {
    const dt = P.dt, k = 1 - Math.exp(-P.accel * dt);
    for (const a of this.agents) {
      const [f, l, t] = a.act;
      a.h += (t === 1 ? -1 : t === 2 ? 1 : 0) * P.turnRate * dt;
      a.h = Math.atan2(Math.sin(a.h), Math.cos(a.h));
      const fs = f === 1 ? P.speed : f === 2 ? -P.backSpeed : 0;
      const ls = l === 1 ? P.latSpeed : l === 2 ? -P.latSpeed : 0;
      const sh = Math.sin(a.h), ch = Math.cos(a.h);
      const dvx = sh * fs + ch * ls, dvy = ch * fs - sh * ls;
      a.vx += (dvx - a.vx) * k; a.vy += (dvy - a.vy) * k;
      a.x += a.vx * dt; a.y += a.vy * dt;
      a.cool = Math.max(0, a.cool - dt);
      a.touched = false;
    }
    const b = this.ball;
    b.x += b.vx * dt; b.y += b.vy * dt;
    if (b.z > 0 || b.vz > 0) {
      b.vz -= P.gravity * dt;
      b.z += b.vz * dt;
      if (b.z <= 0) {
        b.z = 0;
        b.vz = -b.vz > 1.0 ? -b.vz * P.groundBounce : 0;
      }
    }
    const bd = Math.exp(-(b.z > 0 ? P.airDrag : P.ballDrag) * dt);
    b.vx *= bd; b.vy *= bd;
    const low = () => b.z < P.headH;

    for (let pass = 0; pass < 3; pass++) {
      // agent vs agent: equal masses, inelastic
      for (let i = 0; i < 4; i++) for (let j = i + 1; j < 4; j++) {
        const a = this.agents[i], c = this.agents[j];
        let dx = c.x - a.x, dy = c.y - a.y; const d2 = dx * dx + dy * dy, R = 2 * P.agentR;
        if (d2 >= R * R) continue;
        let d = Math.sqrt(d2); if (d < 1e-6) { dx = 1; dy = 0; d = 1; } else { dx /= d; dy /= d; }
        const push = (R - d) / 2;
        a.x -= dx * push; a.y -= dy * push; c.x += dx * push; c.y += dy * push;
        const vn = (c.vx - a.vx) * dx + (c.vy - a.vy) * dy;
        if (vn < 0) { a.vx += dx * vn / 2; a.vy += dy * vn / 2; c.vx -= dx * vn / 2; c.vy -= dy * vn / 2; }
      }
      // agents vs ball: the agent is much heavier, so only the ball gives way (a high ball flies over)
      for (let i = 0; i < 4 && low(); i++) {
        const a = this.agents[i];
        let nx = b.x - a.x, ny = b.y - a.y; const d2 = nx * nx + ny * ny, R = P.agentR + P.ballR;
        if (d2 >= R * R) continue;
        let d = Math.sqrt(d2); if (d < 1e-6) { nx = Math.sin(a.h); ny = Math.cos(a.h); d = 0; } else { nx /= d; ny /= d; }
        b.x = a.x + nx * R; b.y = a.y + ny * R;
        const vn = (b.vx - a.vx) * nx + (b.vy - a.vy) * ny;
        if (vn < 0) { b.vx -= (1 + P.bodyBounce) * vn * nx; b.vy -= (1 + P.bodyBounce) * vn * ny; }
        // kick: running into the ball while moving forward, with the ball in front
        const facing = Math.sin(a.h) * nx + Math.cos(a.h) * ny;
        if (a.act[0] === 1 && a.cool <= 0 && facing > P.kickCone) {
          if (a.act[3] === 1) { // chip
            b.vx += nx * P.chipFwd; b.vy += ny * P.chipFwd;
            b.vz = P.chipUp; b.z = Math.max(b.z, 1e-3);
          } else {
            b.vx += nx * P.kickSpeed; b.vy += ny * P.kickSpeed;
          }
          a.cool = P.kickCooldown;
        }
        a.touched = true;
        this.lastTouch = i;
      }
      // the walls hold the ball; if that leaves it inside an agent, the agent gives way instead
      collideWalls(b, P.ballR, P.wallBounce);
      crossbar(b);
      for (const a of this.agents) {
        if (!low()) break;
        let nx = a.x - b.x, ny = a.y - b.y; const d2 = nx * nx + ny * ny, R = P.agentR + P.ballR;
        if (d2 >= R * R || d2 < 1e-12) continue;
        const d = Math.sqrt(d2); nx /= d; ny /= d;
        a.x = b.x + nx * R; a.y = b.y + ny * R;
        const vn = a.vx * nx + a.vy * ny;
        if (vn < 0) { a.vx -= vn * nx; a.vy -= vn * ny; }
      }
      for (const a of this.agents) { collideWalls(a, P.agentR, 0); collideSegs(a, P.agentR, 0, GOAL_LINES); }
    }
    // Touches for the ball_touch bonus. Dribbling bumps the ball every few steps, so a touch only counts
    // when contact begins and either someone else had the ball since this player's last counted touch,
    // or it's been 3 s. That pays for finding the ball and winning it, not for nudging it along.
    this.idleSteps = this.agents.some((a) => a.touched) ? 0 : this.idleSteps + 1;
    for (let i = 0; i < 4; i++) {
      const a = this.agents[i];
      a.sincePaid += dt;
      a.newTouch = a.touched && !a.wasTouching && (this.lastPaid !== i || a.sincePaid > 3);
      if (a.newTouch) { a.sincePaid = 0; this.lastPaid = i; }
      a.wasTouching = a.touched;
    }

    const sp = Math.hypot(b.vx, b.vy);
    if (sp > P.ballMax) { b.vx *= P.ballMax / sp; b.vy *= P.ballMax / sp; }

    this.steps++;
    // a goal counts once the whole ball is over the line
    if (b.x > P.halfL + P.ballR && Math.abs(b.y) < P.goalHalf) return 0;
    if (b.x < -P.halfL - P.ballR && Math.abs(b.y) < P.goalHalf) return 1;
    return -1;
  }

  // Rewards for a goal by team `scorer`: +1 and -1, even stakes. (The example pays the scorers
  // 1 - share of time used but always takes a full 1 off the others, which made soccer-04 timid: a
  // 50/50 scramble was a losing bet, worse as the clock ran down, so they parked in their nets for a
  // 0-0. The stall penalty below does the "score sooner" job instead.) Returns [team0, team1].
  goalRewards(scorer) {
    const r = [0, 0];
    r[scorer] = 1;
    r[1 - scorer] = -1;
    return r;
  }

  // What each team pays for this step of play, as a share of stall_penalty (0 in the quiet last steps).
  stallShare() { return this.steps <= P.maxSteps - P.stallQuiet ? 1 / P.maxSteps : 0; }

  // The idle-ball tax for this step, as a share of idle_penalty: 0 until the ball has sat untouched for
  // idleAfter steps, and 0 in the quiet last steps like the stall penalty.
  idleShare() { return this.idleSteps > P.idleAfter ? this.stallShare() : 0; }

  timeUp() { return this.steps >= P.maxSteps; }

  // Training wheels: how far the ball is toward team 1's goal, -1 (team 0's goal line) .. +1.
  // SoccerField pays team 0 ball_progress x (change in this) each step and team 1 the opposite, so it's
  // zero-sum and potential-based: a game's total is ball_progress x (where the ball ended - where it
  // started), and taking the ball back costs exactly what bringing it up paid. It can't be farmed.
  progress() { return this.ball.x / P.halfL; }

  // 112 floats for agent i: 11 forward rays then 3 backward rays, each [6 tag one-hot, miss, fraction],
  // in the same order and encoding as RayPerceptionSensor.
  observe(i, out) {
    const a = this.agents[i];
    let o = 0;
    const cast = (sensorH, n, deg) => {
      const delta = (deg / n) * Math.PI / 180;
      for (let r = 0; r <= 2 * n; r++) {
        const off = r === 0 ? 0 : (r % 2 ? 1 : -1) * Math.ceil(r / 2) * delta;
        const hit = this.raycast(i, sensorH + off);
        for (let t = 0; t < NT; t++) out[o + t] = 0;
        if (hit.tag >= 0) out[o + hit.tag] = 1;
        out[o + NT] = hit.tag >= 0 ? 0 : 1;
        out[o + NT + 1] = hit.frac;
        o += NT + 2;
      }
    };
    cast(a.h, P.fwdRays, P.fwdDeg);
    cast(a.h + Math.PI, P.backRays, P.backDeg);
    // the rays are flat, so say how high the ball is and where it's heading
    out[o++] = Math.min(1, this.ball.z / 3);
    out[o++] = Math.max(-1, Math.min(1, this.ball.vz / 8));
    // The ball compass: the rays are 12 degrees apart, so a far ball slips between them. These say where
    // the ball is wherever it is, all in the player's own frame (right, forward), so either team sees the
    // same thing in the mirrored spot.
    const b = this.ball, sh = Math.sin(a.h), ch = Math.cos(a.h);
    const right = (x, y) => x * ch - y * sh, fwd = (x, y) => x * sh + y * ch;
    const dx = b.x - a.x, dy = b.y - a.y, dist = Math.hypot(dx, dy);
    out[o++] = dist > 1e-6 ? right(dx, dy) / dist : 0;   // direction to the ball
    out[o++] = dist > 1e-6 ? fwd(dx, dy) / dist : 1;
    out[o++] = Math.min(1, dist / 40);                   // distance (the pitch diagonal is ~38 m)
    out[o++] = clamp1(right(b.vx, b.vy) / P.ballMax);    // where the ball is heading
    out[o++] = clamp1(fwd(b.vx, b.vy) / P.ballMax);
    out[o++] = clamp1(right(a.vx, a.vy) / P.speed);      // how the player itself is moving
    out[o++] = clamp1(fwd(a.vx, a.vy) / P.speed);
    return out;
  }

  raycast(i, h) {
    const a = this.agents[i], dx = Math.sin(h), dy = Math.cos(h), L = P.rayLength;
    let best = L, tag = -1;
    const circle = (cx, cy, R, tg) => {
      const fx = cx - a.x, fy = cy - a.y;
      const tc = fx * dx + fy * dy;
      const d2 = fx * fx + fy * fy - tc * tc;
      if (d2 > R * R) return;
      const t = tc - Math.sqrt(R * R - d2);
      const tt = t < 0 ? (tc + Math.sqrt(R * R - d2) > 0 ? 0 : -1) : t;
      if (tt >= 0 && tt < best) { best = tt; tag = tg; }
    };
    circle(this.ball.x, this.ball.y, P.ballR + P.castRadius, 0);
    for (let j = 0; j < 4; j++) {
      if (j === i) continue;
      const c = this.agents[j];
      circle(c.x, c.y, P.agentR + P.castRadius, c.team === a.team ? 4 : 5);
    }
    for (const s of WALLS) {
      const ex = s.bx - s.ax, ey = s.by - s.ay;
      const den = dx * ey - dy * ex;
      if (Math.abs(den) < 1e-9) continue;
      const wx = s.ax - a.x, wy = s.ay - a.y;
      const t = (wx * ey - wy * ex) / den;
      const u = (wx * dy - wy * dx) / den;
      if (t >= 0 && t < best && u >= 0 && u <= 1) {
        best = t;
        tag = s.goal < 0 ? 3 : s.goal === a.team ? 1 : 2;
      }
    }
    return { tag, frac: tag >= 0 ? best / L : 1 };
  }

  // Scripted player (checks the scene works; it isn't the agent). The one nearer the ball attacks:
  // it gets behind the ball on the line to the goal and runs through it. The other one guards the
  // space between the ball and its own goal. Returns [fwd, lat, turn, kick].
  autopilot(i) {
    const a = this.agents[i], b = this.ball;
    const mate = this.agents[i ^ 1];
    const atk = a.team === 0 ? 1 : -1; // direction of attack along x
    const dMe = Math.hypot(b.x - a.x, b.y - a.y), dMate = Math.hypot(b.x - mate.x, b.y - mate.y);
    let tx, ty, charge = false, chip = 0;
    if (dMe <= dMate + 0.3) {
      const gx = atk * (P.halfL + 1), gy = 0;
      let ux = gx - b.x, uy = gy - b.y; const ul = Math.hypot(ux, uy); ux /= ul; uy /= ul;
      const behind = P.agentR + P.ballR + 0.6;
      const px = b.x - ux * behind, py = b.y - uy * behind;
      // how well lined up: agent->ball against ball->goal
      let vx = b.x - a.x, vy = b.y - a.y; const vl = Math.hypot(vx, vy) || 1; vx /= vl; vy /= vl;
      const align = vx * ux + vy * uy;
      if (align > 0.85 && vl < 3) {
        tx = b.x + ux; ty = b.y + uy; charge = true;
        // chip it if an opponent stands in the shooting lane, far enough off to clear their head
        for (const o of this.agents) {
          if (o.team === a.team) continue;
          const along = (o.x - b.x) * ux + (o.y - b.y) * uy;
          const across = Math.abs((o.x - b.x) * -uy + (o.y - b.y) * ux);
          if (along > P.chipMin && along < P.chipMax && across < 1.3) chip = 1;
        }
      }
      else if ((a.x - b.x) * ux + (a.y - b.y) * uy > -0.3) {
        // on the wrong side: swing round the ball, not through it
        const sx = -uy, sy = ux, side = ((a.x - b.x) * sx + (a.y - b.y) * sy) >= 0 ? 1 : -1;
        tx = b.x - ux * 1.5 + sx * side * 1.8; ty = b.y - uy * 1.5 + sy * side * 1.8;
      } else { tx = px; ty = py; }
    } else {
      const ox = -atk * P.halfL;
      tx = ox + (b.x - ox) * 0.35; ty = b.y * 0.35;
    }
    tx = Math.max(-P.halfL + 0.6, Math.min(P.halfL - 0.6, tx));
    ty = Math.max(-P.halfW + 0.6, Math.min(P.halfW - 0.6, ty));
    // drive: turn to face the target, walk forward when roughly facing it, strafe to correct
    const want = Math.atan2(tx - a.x, ty - a.y);
    let err = want - a.h; err = Math.atan2(Math.sin(err), Math.cos(err));
    const dist = Math.hypot(tx - a.x, ty - a.y);
    const turn = err > 0.08 ? 2 : err < -0.08 ? 1 : 0;
    let fwd = 0, lat = 0;
    if (charge || (dist > 0.35 && Math.abs(err) < 0.9)) fwd = 1;
    if (dist > 0.35 && Math.abs(err) > 0.25 && Math.abs(err) < 2.4) lat = err > 0 ? 1 : 2;
    return [fwd, lat, turn, chip];
  }
}

// The walls are tall glass boards, so collideWalls holds the ball at any height. The goal mouth is only
// open below the crossbar: a ball too high to fit under it bounces back off the line.
function crossbar(b) {
  if (Math.abs(b.y) >= P.goalHalf || b.z + 2 * P.ballR <= P.crossbar) return;
  const s = b.x > 0 ? 1 : -1, ax = Math.abs(b.x);
  if (ax > P.halfL - P.ballR && ax < P.halfL + P.ballR) {
    b.x = s * (P.halfL - P.ballR);
    if (b.vx * s > 0) b.vx = -b.vx * 0.5;
  }
}

function clamp1(v) { return Math.max(-1, Math.min(1, v)); }

function collideWalls(o, r, bounce) { collideSegs(o, r, bounce, WALLS); }

function collideSegs(o, r, bounce, segs) {
  for (const s of segs) {
    const ex = s.bx - s.ax, ey = s.by - s.ay, l2 = ex * ex + ey * ey;
    let u = ((o.x - s.ax) * ex + (o.y - s.ay) * ey) / l2; u = Math.max(0, Math.min(1, u));
    const cx = s.ax + ex * u, cy = s.ay + ey * u;
    let nx = o.x - cx, ny = o.y - cy; const d2 = nx * nx + ny * ny;
    if (d2 >= r * r || d2 < 1e-12) continue;
    const d = Math.sqrt(d2); nx /= d; ny /= d;
    o.x = cx + nx * r; o.y = cy + ny * r;
    const vn = o.vx * nx + o.vy * ny;
    if (vn < 0) { o.vx -= (1 + bounce) * vn * nx; o.vy -= (1 + bounce) * vn * ny; }
  }
}

module.exports = { P, TAGS, OBS_SIZE, RAY_OBS, RAYS, WALLS, SoccerWorld, mulberry32 };
