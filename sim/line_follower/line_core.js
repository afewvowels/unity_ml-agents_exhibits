// Line Follower: reference copy of the track, robot, camera view and rewards in
// LineTrack.cs / LineFollowerAgent.cs. Keep the two in step.
// Metres. x is east, y is north (Unity z), heights are up (Unity y). Heading 0 faces north and
// positive turns right, so forward = (sin h, cos h). In Unity the heading in degrees is the Y rotation.
'use strict';

const P = {
  // robot (differential drive)
  wheelBase: 0.3,       // metres between the wheels
  maxSpeed: 1.0,        // wheel speed at action 1, m/s
  dt: 0.02,
  decisionPeriod: 2,    // 25 decisions a second
  // camera, looking down ahead of the robot
  camAhead: 0.12,       // in front of the axle
  camHeight: 0.22,
  camPitch: 50,         // degrees below horizontal
  vFov: 60,             // vertical field of view, degrees (Unity Camera.fieldOfView)
  width: 64, height: 48,
  floor: 1.0, line: 0.0, // grey levels: white floor, black tape (unlit, so the same in any colour space)
  // track
  samples: 1024,
  // episode / rewards
  lostDistance: 0.25,   // centre of the robot this far from the line ends the run
  progressReward: 0.1,  // per metre along the line, scaled by how centred it is
  lostPenalty: -1.0,
  actionChangePenalty: 0.002,
  timeLimit: 60,        // seconds (Max Step 3000)
};

function mulberry32(seed) {
  let a = seed >>> 0;
  return () => {
    a = (a + 0x6D2B79F5) >>> 0;
    let t = a;
    t = Math.imul(t ^ (t >>> 15), t | 1);
    t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

// difficulty 0 = a wide, gently wobbly loop ... 1 = narrow tape, tight twisty loop
function settings(d) {
  d = Math.min(1, Math.max(0, d));
  return {
    radius: 3.2 + 0.6 * d,           // base loop radius, m
    wobble: 0.08 + 0.42 * d,         // total relative wobble of the radius
    harmonics: Math.round(2 + 6 * d),// highest wobble frequency (2..8 bumps per lap)
    lineWidth: 0.08 - 0.04 * d,      // tape width, m
    minBend: 0.9 - 0.6 * d,          // tightest allowed bend radius, m
    startJitter: 0.03 + 0.07 * d,    // start this far off the line (m) ...
    startAngle: 5 + 20 * d,          // ... and turned up to this many degrees
  };
}

class Track {
  // Star-shaped closed loop: r(theta) = R (1 + sum a_k sin(k theta + phase_k)). Never crosses itself.
  constructor(difficulty, rand) {
    const s = this.s = settings(difficulty);
    let wobble = s.wobble;
    for (let attempt = 0; ; attempt++) {
      const amps = [], phases = [];
      let sum = 0;
      for (let k = 2; k <= s.harmonics; k++) {
        const a = (rand() * 2 - 1) / Math.pow(k, 0.7);
        amps.push(a); phases.push(rand() * Math.PI * 2); sum += Math.abs(a);
      }
      const scale = sum > 0 ? wobble / sum : 0;
      const n = P.samples, xs = new Float64Array(n), ys = new Float64Array(n);
      for (let i = 0; i < n; i++) {
        const th = i / n * Math.PI * 2;
        let r = 1;
        for (let j = 0; j < amps.length; j++) r += amps[j] * scale * Math.sin((j + 2) * th + phases[j]);
        r *= s.radius;
        xs[i] = Math.sin(th) * r; ys[i] = Math.cos(th) * r;
      }
      if (minBendRadius(xs, ys) >= s.minBend || attempt >= 30) {
        this.xs = xs; this.ys = ys; break;
      }
      if (attempt % 10 === 9) wobble *= 0.8; // too twisty: calm it down a little
    }
    const n = P.samples;
    this.cum = new Float64Array(n + 1);
    for (let i = 0; i < n; i++) {
      const j = (i + 1) % n;
      this.cum[i + 1] = this.cum[i] + Math.hypot(this.xs[j] - this.xs[i], this.ys[j] - this.ys[i]);
    }
    this.length = this.cum[n];
    this.half = s.lineWidth / 2;
    // spatial hash of segments for the camera
    this.cell = 0.25;
    this.grid = new Map();
    for (let i = 0; i < n; i++) {
      const j = (i + 1) % n, pad = this.half;
      const x0 = Math.min(this.xs[i], this.xs[j]) - pad, x1 = Math.max(this.xs[i], this.xs[j]) + pad;
      const y0 = Math.min(this.ys[i], this.ys[j]) - pad, y1 = Math.max(this.ys[i], this.ys[j]) + pad;
      for (let gx = Math.floor(x0 / this.cell); gx <= Math.floor(x1 / this.cell); gx++)
        for (let gy = Math.floor(y0 / this.cell); gy <= Math.floor(y1 / this.cell); gy++) {
          const key = gx * 100003 + gy;
          if (!this.grid.has(key)) this.grid.set(key, []);
          this.grid.get(key).push(i);
        }
    }
  }

  // Closest point on the line near segment `hint`: { index, s (arc length), offset (m), tx, ty (direction) }
  nearest(x, y, hint, window = 40) {
    const n = P.samples;
    let best = null;
    for (let k = -window; k <= window; k++) {
      const i = ((hint + k) % n + n) % n, j = (i + 1) % n;
      const r = segDist(x, y, this.xs[i], this.ys[i], this.xs[j], this.ys[j]);
      if (!best || r.d < best.offset) {
        const len = Math.hypot(this.xs[j] - this.xs[i], this.ys[j] - this.ys[i]) || 1e-9;
        best = { index: i, s: this.cum[i] + r.t * len, offset: r.d,
                 tx: (this.xs[j] - this.xs[i]) / len, ty: (this.ys[j] - this.ys[i]) / len };
      }
    }
    return best;
  }

  onLine(x, y) {
    const list = this.grid.get(Math.floor(x / this.cell) * 100003 + Math.floor(y / this.cell));
    if (!list) return false;
    const n = P.samples;
    for (const i of list) {
      const j = (i + 1) % n;
      if (segDist(x, y, this.xs[i], this.ys[i], this.xs[j], this.ys[j]).d <= this.half) return true;
    }
    return false;
  }
}

class Robot {
  constructor() { this.x = 0; this.y = 0; this.h = 0; this.vl = 0; this.vr = 0; }
  // left, right: -1..1
  step(left, right, dt = P.dt) {
    this.vl = clamp(left, -1, 1) * P.maxSpeed;
    this.vr = clamp(right, -1, 1) * P.maxSpeed;
    const v = (this.vl + this.vr) / 2, w = (this.vl - this.vr) / P.wheelBase; // left faster turns right
    this.h = wrap(this.h + w * dt);
    this.x += Math.sin(this.h) * v * dt;
    this.y += Math.cos(this.h) * v * dt;
  }
}

// What the robot's camera sees: width x height grey levels, row 0 at the top (far), 0 = tape, 1 = floor.
// One sample per pixel centre, like an unsmoothed render texture.
function renderView(track, robot, out = new Float32Array(P.width * P.height)) {
  const W = P.width, H = P.height;
  const tv = Math.tan(P.vFov * Math.PI / 360), th = tv * W / H;
  const pitch = P.camPitch * Math.PI / 180, cp = Math.cos(pitch), sp = Math.sin(pitch);
  const sh = Math.sin(robot.h), ch = Math.cos(robot.h);
  const cx = robot.x + sh * P.camAhead, cy = robot.y + ch * P.camAhead;
  for (let v = 0; v < H; v++) {
    const py = tv * (1 - 2 * (v + 0.5) / H);         // up in the image
    for (let u = 0; u < W; u++) {
      const px = th * (2 * (u + 0.5) / W - 1);       // right in the image
      // ray = px * right + py * camUp + camForward, where the camera is pitched down by p:
      // camForward = (forward cos p, up -sin p), camUp = (forward sin p, up cos p)
      const f = cp + sp * py, up = py * cp - sp;
      let val = P.floor;
      if (up < -1e-6) {
        const t = P.camHeight / -up;
        const rr = px * t, ff = f * t;               // ground point in robot frame
        const gx = cx + ff * sh + rr * ch, gy = cy + ff * ch - rr * sh;
        if (track.onLine(gx, gy)) val = P.line;
      }
      out[v * W + u] = val;
    }
  }
  return out;
}

// An episode with the same rewards as LineFollowerAgent.cs. policy(view, wheels, robot, track) -> [left, right]
function runEpisode(difficulty, rand, policy, opts = {}) {
  const track = new Track(difficulty, rand);
  const robot = new Robot();
  const s = track.s, n = P.samples;
  const dir = rand() < 0.5 ? 1 : -1;
  let hint = Math.floor(rand() * n);
  const i = hint, j = (i + 1) % n;
  let tx = track.xs[j] - track.xs[i], ty = track.ys[j] - track.ys[i];
  const tl = Math.hypot(tx, ty); tx /= tl; ty /= tl;
  if (dir < 0) { tx = -tx; ty = -ty; }
  const side = (rand() * 2 - 1) * s.startJitter;
  robot.x = track.xs[i] + ty * side; robot.y = track.ys[i] - tx * side;
  robot.h = wrap(Math.atan2(tx, ty) + (rand() * 2 - 1) * s.startAngle * Math.PI / 180);
  let near = track.nearest(robot.x, robot.y, hint);
  hint = near.index;
  let lastS = near.s, reward = 0, metres = 0, t = 0, steps = 0, act = [0, 0], prevAct = [0, 0], lost = false;
  const view = new Float32Array(P.width * P.height);
  while (t < (opts.timeLimit ?? P.timeLimit)) {
    if (steps % P.decisionPeriod === 0) {
      renderView(track, robot, view);
      act = policy(view, [robot.vl / P.maxSpeed, robot.vr / P.maxSpeed], robot, track);
      reward -= P.actionChangePenalty * (Math.abs(act[0] - prevAct[0]) + Math.abs(act[1] - prevAct[1]));
      prevAct = act;
    }
    robot.step(act[0], act[1]);
    steps++; t += P.dt;
    near = track.nearest(robot.x, robot.y, hint);
    hint = near.index;
    let ds = near.s - lastS;
    if (ds > track.length / 2) ds -= track.length;
    if (ds < -track.length / 2) ds += track.length;
    ds *= dir;
    lastS = near.s;
    const centred = Math.max(0, 1 - near.offset / P.lostDistance);
    reward += P.progressReward * ds * (ds > 0 ? centred : 1); // backing up always costs the full amount
    metres += ds;
    if (near.offset > P.lostDistance) { reward += P.lostPenalty; lost = true; break; }
  }
  return { reward, metres, laps: metres / track.length, lost, t, length: track.length };
}

function minBendRadius(xs, ys) {
  const n = xs.length; let best = Infinity;
  for (let i = 0; i < n; i += 2) {
    const a = (i - 4 + n) % n, c = (i + 4) % n;
    const ax = xs[a], ay = ys[a], bx = xs[i], by = ys[i], cx = xs[c], cy = ys[c];
    const area2 = Math.abs((bx - ax) * (cy - ay) - (by - ay) * (cx - ax));
    const r = Math.hypot(bx - ax, by - ay) * Math.hypot(cx - bx, cy - by) * Math.hypot(cx - ax, cy - ay) / (2 * area2 || 1e-12);
    best = Math.min(best, r);
  }
  return best;
}

function segDist(px, py, ax, ay, bx, by) {
  const dx = bx - ax, dy = by - ay, l2 = dx * dx + dy * dy || 1e-12;
  const t = clamp(((px - ax) * dx + (py - ay) * dy) / l2, 0, 1);
  return { d: Math.hypot(px - ax - t * dx, py - ay - t * dy), t };
}
function wrap(a) { while (a > Math.PI) a -= 2 * Math.PI; while (a < -Math.PI) a += 2 * Math.PI; return a; }
function clamp(v, a, b) { return v < a ? a : v > b ? b : v; }

module.exports = { P, settings, Track, Robot, renderView, runEpisode, mulberry32, wrap };
