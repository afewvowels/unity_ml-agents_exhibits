// Frog: reference copy of the frog, the flies, the tongue and the rewards.
// Keep in step with Assets/Exhibits/Frog/FrogAgent.cs and FrogPond.cs.
// Units: metres, seconds, radians. x right, y up, z forward; yaw 0 faces +z, pitch up is positive.
'use strict';

const C = {
  dt: 0.02,                 // Unity fixed step
  decisionPeriod: 2,        // 25 decisions a second
  maxStep: 1500,            // 30 s
  // frog
  headHeight: 0.12,         // head pivot above the pad
  mouthAhead: 0.09,         // mouth in front of the pivot
  maxYawRate: 200 * Math.PI / 180,
  maxPitchRate: 150 * Math.PI / 180,
  minPitch: -10 * Math.PI / 180,
  maxPitch: 60 * Math.PI / 180,
  // tongue
  windup: 0.08,             // the "slight delay" between deciding and the tongue leaving the mouth
  reach: 1.0,
  extendSpeed: 9,
  retractSpeed: 6,
  catchRadiusEasy: 0.09,    // tip sweep radius at Hover...
  catchRadiusHard: 0.055,   // ...down to this from Buzz on (fly body ~2 cm + sticky blob)
  // flies
  minR: 0.35,               // horizontal distance from the frog
  maxREasy: 0.95, maxRHard: 1.3, // past 1.0 is out of reach: it has to judge distance
  minY: 0.12, maxY: 0.85,
  coneEasy: 25 * Math.PI / 180, coneHard: Math.PI, // where new flies appear around its heading
  maxFlySpeed: 1.0,
  lifeMin: 4, lifeMax: 8,   // then it leaves
  leaveSpeed: 1.2, goneR: 2.6,
  gapMin: 0.3, gapMax: 1.2, // before the next fly arrives
  // rewards
  catchReward: 1.0,
  flickPenalty: [0, -0.02, -0.05, -0.05, -0.05], // per lesson (the curriculum's flick_penalty)
  nearMissReward: 0.25,     // a miss still earns this much when the tip passes right by a fly...
  nearMissRange: 0.3,       // ...fading to nothing this far away
  actionChangePenalty: 0.001,
};

function rng(seed) {
  let s = seed >>> 0 || 1;
  return () => { s ^= s << 13; s >>>= 0; s ^= s >> 17; s ^= s << 5; s >>>= 0; return s / 4294967296; };
}
const lerp = (a, b, t) => a + (b - a) * t;
const clamp = (v, a, b) => Math.max(a, Math.min(b, v));
function wrap(a) { while (a > Math.PI) a -= 2 * Math.PI; while (a < -Math.PI) a += 2 * Math.PI; return a; }
const flyCount = d => 1 + Math.floor(d * 2 + 1e-6); // 1, 1, 2, 2, 3
const dirOf = (h, p) => [Math.sin(h) * Math.cos(p), Math.sin(p), Math.cos(h) * Math.cos(p)];

const catchRadius = d => lerp(C.catchRadiusEasy, C.catchRadiusHard, Math.min(1, d * 2));
const flickPenalty = d => C.flickPenalty[Math.round(d * 4)];

class World {
  constructor(difficulty, seed) {
    this.d = difficulty; this.r = rng(seed);
    this.h = (this.r() * 2 - 1) * Math.PI; this.p = 15 * Math.PI / 180;
    this.tongue = { phase: 'ready', t: 0, len: 0, dir: null, fly: null };
    this.flies = [];
    for (let i = 0; i < flyCount(difficulty); i++)
      this.flies.push({ state: 'away', timer: i === 0 ? 0.2 : lerp(0.5, 2, this.r()), pos: [0, 0, 0], vel: [0, 0, 0], want: [0, 0, 0], turn: 0, life: 0, speed: 1 });
    this.step = 0; this.reward = 0; this.catches = 0; this.flicks = 0;
    this.last = [0, 0];
  }
  mouth() { const d = dirOf(this.h, this.p); return [d[0] * C.mouthAhead, C.headHeight + d[1] * C.mouthAhead, d[2] * C.mouthAhead]; }

  spawn(f) {
    const d = this.d, r = this.r;
    const cone = lerp(C.coneEasy, C.coneHard, d);
    const a = this.h + (r() * 2 - 1) * cone;
    const rad = lerp(C.minR, lerp(C.maxREasy, C.maxRHard, d), r());
    f.pos = [Math.sin(a) * rad, lerp(C.minY, C.maxY, r()), Math.cos(a) * rad];
    f.vel = [0, 0, 0]; f.want = [0, 0, 0]; f.turn = 0;
    f.life = lerp(C.lifeMin, C.lifeMax, r()); f.speed = lerp(0.7, 1.2, r());
    f.state = 'buzz';
  }

  moveFly(f, dt) {
    const d = this.d, r = this.r;
    if (f.state === 'away') { if ((f.timer -= dt) <= 0) this.spawn(f); return; }
    if (f.state === 'caught') return;
    if (f.state === 'buzz') {
      f.life -= dt;
      if (f.life <= 0) {
        f.state = 'leave';
        const hr = Math.hypot(f.pos[0], f.pos[2]) || 1;
        f.want = [f.pos[0] / hr, 0.6, f.pos[2] / hr];
      } else {
        if ((f.turn -= dt) <= 0) {
          const th = r() * 2 * Math.PI, y = (r() * 2 - 1) * 0.5;
          f.want = [Math.cos(th), y, Math.sin(th)];
          f.turn = lerp(0.5, 1.5, r()) * lerp(1.6, 0.5, d);
        }
        // keep inside the zone
        const hr = Math.hypot(f.pos[0], f.pos[2]) || 1, ux = f.pos[0] / hr, uz = f.pos[2] / hr;
        const maxR = lerp(C.maxREasy, C.maxRHard, d);
        let w = f.want.slice();
        if (hr < C.minR) { w[0] += ux * 2; w[2] += uz * 2; }
        if (hr > maxR) { w[0] -= ux * 2; w[2] -= uz * 2; }
        if (f.pos[1] < C.minY) w[1] += 2;
        if (f.pos[1] > C.maxY) w[1] -= 2;
        f.want = w;
      }
    }
    const speed = f.state === 'leave' ? C.leaveSpeed : C.maxFlySpeed * d * f.speed;
    const wl = Math.hypot(...f.want) || 1;
    const accel = 3 + 6 * d;
    for (let k = 0; k < 3; k++) {
      const target = f.want[k] / wl * speed;
      const dv = target - f.vel[k];
      f.vel[k] += clamp(dv, -accel * dt, accel * dt);
      f.pos[k] += f.vel[k] * dt;
    }
    f.pos[1] = Math.max(0.06, f.pos[1]);
    if (f.state === 'leave' && (Math.hypot(f.pos[0], f.pos[2]) > C.goneR || f.pos[1] > 2)) {
      f.state = 'away'; f.timer = lerp(C.gapMin, C.gapMax, r());
    }
  }

  // a = [yawRate, pitchRate] in -1..1, flick = 0/1 (only read on decision steps)
  act(a, flick, decision) {
    const dt = C.dt, t = this.tongue;
    let reward = 0;
    if (decision) {
      reward -= C.actionChangePenalty * (Math.abs(a[0] - this.last[0]) + Math.abs(a[1] - this.last[1]));
      this.last = [a[0], a[1]];
      if (flick && t.phase === 'ready') {
        t.phase = 'windup'; t.t = 0; t.len = 0; t.dir = dirOf(this.h, this.p); t.closest = Infinity;
        reward += flickPenalty(this.d); this.flicks++;
      }
    }
    if (t.phase === 'ready') { // the head is frozen while the tongue is out
      this.h = wrap(this.h + clamp(a[0], -1, 1) * C.maxYawRate * dt);
      this.p = clamp(this.p + clamp(a[1], -1, 1) * C.maxPitchRate * dt, C.minPitch, C.maxPitch);
    }
    for (const f of this.flies) this.moveFly(f, dt);

    const m = this.mouth();
    if (t.phase === 'windup') { if ((t.t += dt) >= C.windup) t.phase = 'extend'; }
    else if (t.phase === 'extend') {
      const prev = t.len; t.len = Math.min(C.reach, t.len + C.extendSpeed * dt);
      const A = m.map((v, k) => v + t.dir[k] * prev), B = m.map((v, k) => v + t.dir[k] * t.len);
      for (const f of this.flies) {
        if (f.state !== 'buzz' && f.state !== 'leave') continue;
        const dist = segDist(f.pos, A, B);
        t.closest = Math.min(t.closest, dist);
        if (dist < catchRadius(this.d)) { f.state = 'caught'; t.fly = f; reward += C.catchReward; this.catches++; break; }
      }
      if (t.fly || t.len >= C.reach) {
        t.phase = 'retract';
        if (!t.fly) reward += C.nearMissReward * Math.max(0, 1 - t.closest / C.nearMissRange);
      }
    } else if (t.phase === 'retract') {
      t.len = Math.max(0, t.len - C.retractSpeed * dt);
      if (t.fly) t.fly.pos = m.map((v, k) => v + t.dir[k] * t.len);
      if (t.len <= 0) {
        if (t.fly) { t.fly.state = 'away'; t.fly.timer = lerp(C.gapMin, C.gapMax, this.r()); t.fly = null; }
        t.phase = 'ready';
      }
    }
    this.step++; this.reward += reward;
    return reward;
  }
  done() { return this.step >= C.maxStep; }
}

function segDist(P, A, B) {
  const ab = [B[0] - A[0], B[1] - A[1], B[2] - A[2]], ap = [P[0] - A[0], P[1] - A[1], P[2] - A[2]];
  const L = ab[0] ** 2 + ab[1] ** 2 + ab[2] ** 2;
  const s = L > 0 ? clamp((ap[0] * ab[0] + ap[1] * ab[1] + ap[2] * ab[2]) / L, 0, 1) : 0;
  return Math.hypot(ap[0] - ab[0] * s, ap[1] - ab[1] * s, ap[2] - ab[2] * s);
}

// Scripted aimer that cheats (reads fly positions and velocities): an upper bound on the score,
// and the same logic as FrogAgent's Autopilot. lead=false aims at where the fly is now.
function autopilot(w, lead = true) {
  const m = w.mouth();
  let best = null, bestCost = 1e9, aim = null;
  for (const f of w.flies) {
    if (f.state !== 'buzz') continue;
    let p = f.pos;
    if (lead) for (let it = 0; it < 3; it++) {
      const dist = Math.hypot(p[0] - m[0], p[1] - m[1], p[2] - m[2]);
      const tt = C.windup + dist / C.extendSpeed;
      p = f.pos.map((v, k) => v + f.vel[k] * tt);
    }
    const dx = p[0] - m[0], dy = p[1] - m[1], dz = p[2] - m[2];
    const dist = Math.hypot(dx, dy, dz);
    if (dist > C.reach * 0.97) continue;
    const yaw = Math.atan2(dx, dz), pitch = Math.atan2(dy, Math.hypot(dx, dz));
    const cost = Math.abs(wrap(yaw - w.h)) + Math.abs(pitch - w.p);
    if (cost < bestCost) { bestCost = cost; best = f; aim = { yaw, pitch, dist }; }
  }
  if (!best) return { a: [0.5, (15 * Math.PI / 180 - w.p) * 2], flick: 0 }; // look around
  const ey = wrap(aim.yaw - w.h), ep = aim.pitch - w.p;
  const a = [clamp(ey * 6, -1, 1), clamp(ep * 6, -1, 1)];
  const tol = Math.atan2(catchRadius(w.d) * 0.7, aim.dist);
  return { a, flick: Math.abs(ey) < tol && Math.abs(ep) < tol ? 1 : 0 };
}

module.exports = { C, World, autopilot, flyCount, dirOf, catchRadius, flickPenalty };
