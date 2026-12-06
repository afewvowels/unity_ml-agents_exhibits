// Biplane ring course: the flight model, ring course and observations in plain JS.
//
// This is the reference copy. The Unity scripts (BiplaneFlight.cs, RingCourse.cs, BiplaneAgent.cs)
// follow it line for line, and the web exhibit will run this file with the trained network.
// Coordinates match Unity: y up, the plane's nose is +z, its right wing is +x.
// Quaternions are [x, y, z, w] and rotate vectors the same way Unity's do.
"use strict";

// ---------- small maths ----------
const DEG = Math.PI / 180;
const clamp = (v, a, b) => (v < a ? a : v > b ? b : v);
const lerp = (a, b, t) => a + (b - a) * t;
const moveTowards = (cur, target, maxDelta) =>
  Math.abs(target - cur) <= maxDelta ? target : cur + Math.sign(target - cur) * maxDelta;

const v3 = {
  add: (a, b) => [a[0] + b[0], a[1] + b[1], a[2] + b[2]],
  sub: (a, b) => [a[0] - b[0], a[1] - b[1], a[2] - b[2]],
  scale: (a, s) => [a[0] * s, a[1] * s, a[2] * s],
  dot: (a, b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2],
  len: (a) => Math.hypot(a[0], a[1], a[2]),
  lerp: (a, b, t) => [a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t, a[2] + (b[2] - a[2]) * t],
  norm: (a) => { const l = Math.hypot(a[0], a[1], a[2]) || 1; return [a[0] / l, a[1] / l, a[2] / l]; },
};

const quat = {
  identity: () => [0, 0, 0, 1],
  mul(a, b) {
    return [
      a[3] * b[0] + a[0] * b[3] + a[1] * b[2] - a[2] * b[1],
      a[3] * b[1] + a[1] * b[3] + a[2] * b[0] - a[0] * b[2],
      a[3] * b[2] + a[2] * b[3] + a[0] * b[1] - a[1] * b[0],
      a[3] * b[3] - a[0] * b[0] - a[1] * b[1] - a[2] * b[2],
    ];
  },
  // Same as Unity's Quaternion.AngleAxis(degrees, axis) for a unit axis.
  angleAxis(deg, ax) {
    const h = deg * DEG * 0.5, s = Math.sin(h);
    return [ax[0] * s, ax[1] * s, ax[2] * s, Math.cos(h)];
  },
  conj: (q) => [-q[0], -q[1], -q[2], q[3]],
  normalize(q) { const l = Math.hypot(q[0], q[1], q[2], q[3]) || 1; return [q[0] / l, q[1] / l, q[2] / l, q[3] / l]; },
  rotate(q, v) {
    // v' = v + 2w(u x v) + 2 u x (u x v)
    const ux = q[0], uy = q[1], uz = q[2], w = q[3];
    const tx = 2 * (uy * v[2] - uz * v[1]);
    const ty = 2 * (uz * v[0] - ux * v[2]);
    const tz = 2 * (ux * v[1] - uy * v[0]);
    return [
      v[0] + w * tx + (uy * tz - uz * ty),
      v[1] + w * ty + (uz * tx - ux * tz),
      v[2] + w * tz + (ux * ty - uy * tx),
    ];
  },
  // Heading (degrees, 0 = +z, + = right) and pitch (degrees, + = nose up), no roll.
  fromHeadingPitch(headingDeg, pitchDeg) {
    return quat.mul(quat.angleAxis(headingDeg, [0, 1, 0]), quat.angleAxis(-pitchDeg, [1, 0, 0]));
  },
};

const RIGHT = [1, 0, 0], UP = [0, 1, 0], FORWARD = [0, 0, 1];
// A unit direction from heading and elevation (degrees).
const dirFrom = (headingDeg, elevDeg) => {
  const h = headingDeg * DEG, e = elevDeg * DEG;
  return [Math.sin(h) * Math.cos(e), Math.sin(e), Math.cos(h) * Math.cos(e)];
};
const headingOf = (d) => Math.atan2(d[0], d[2]) / DEG;
const elevationOf = (d) => Math.asin(clamp(d[1], -1, 1)) / DEG;

// Seeded random numbers (mulberry32), so a course can be replayed.
function makeRng(seed) {
  let a = seed >>> 0;
  const next = () => {
    a = (a + 0x6d2b79f5) >>> 0;
    let t = a;
    t = Math.imul(t ^ (t >>> 15), t | 1);
    t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
  return { next, range: (lo, hi) => lo + (hi - lo) * next() };
}

// ---------- flight model ----------
// Arcade flight: the plane always flies where its nose points. Pitch and roll rates come straight
// from the stick (scaled by airspeed), banking turns the plane, climbing bleeds speed and diving adds it.
const FLIGHT = {
  minSpeed: 15,        // m/s, never slower (no stalls in v1)
  maxSpeed: 55,
  cruiseSpeed: 30,     // control authority is 100% here
  thrustAccel: 12,     // m/s^2 at full throttle
  dragK: 0.0075,       // drag = dragK * v^2  (full throttle levels out at 40 m/s, half at 28)
  gravity: 9.81,
  maxPitchRate: 80,    // deg/s at cruise
  maxRollRate: 180,    // deg/s at cruise
  controlRate: 4,      // stick travel per second (-1 to 1 takes half a second)
  throttleRate: 1,     // throttle travel per second (0 to 1 takes a second)
  turnFactor: 1,       // 1 = a banked plane turns like a coordinated real one
};

function makePlane(pos, rot, speed, throttle) {
  return { pos, prevPos: pos.slice(), rot, speed, throttle, elevator: 0, aileron: 0 };
}

// One physics step. Actions are -1..1: pitch (+ = nose up), roll (+ = right wing down), throttle.
function flightStep(p, aPitch, aRoll, aThrottle, dt, F = FLIGHT) {
  p.elevator = moveTowards(p.elevator, clamp(aPitch, -1, 1), F.controlRate * dt);
  p.aileron = moveTowards(p.aileron, clamp(aRoll, -1, 1), F.controlRate * dt);
  p.throttle = moveTowards(p.throttle, (clamp(aThrottle, -1, 1) + 1) * 0.5, F.throttleRate * dt);

  const authority = clamp(p.speed / F.cruiseSpeed, 0.5, 1.3);
  const pitchDeg = p.elevator * F.maxPitchRate * authority * dt;
  const rollDeg = p.aileron * F.maxRollRate * authority * dt;
  // Nose up is a negative turn about +x; right wing down is a negative turn about +z (Unity's axes).
  let r = quat.mul(p.rot, quat.angleAxis(-pitchDeg, RIGHT));
  r = quat.mul(r, quat.angleAxis(-rollDeg, FORWARD));

  // Banking turns the plane about the world's up axis (the lift vector leaning over).
  const right = quat.rotate(r, RIGHT);
  const bankSin = -right[1];
  const yawRad = F.turnFactor * F.gravity * bankSin / Math.max(p.speed, 1) * dt;
  r = quat.mul(quat.angleAxis(yawRad / DEG, UP), r);
  p.rot = quat.normalize(r);

  const fwd = quat.rotate(p.rot, FORWARD);
  const accel = p.throttle * F.thrustAccel - F.dragK * p.speed * p.speed - F.gravity * fwd[1];
  p.speed = clamp(p.speed + accel * dt, F.minSpeed, F.maxSpeed);

  p.prevPos = p.pos;
  p.pos = v3.add(p.pos, v3.scale(fwd, p.speed * dt));
}

// ---------- ring course ----------
// Each ring is placed off the one before: the heading turns by up to maxTurn and the climb angle
// changes, and the ring faces the way a plane flying a smooth arc would arrive. So the rings always
// make a flyable line, and the plane leaves one ring already pointed roughly at the next.
function courseSettings(difficulty) {
  const d = clamp(difficulty, 0, 1);
  return {
    radius: lerp(9, 4.5, d),         // ring radius (m)
    spacing: lerp(70, 60, d),        // distance between rings (m)
    spacingJitter: lerp(0, 12, d),
    maxTurn: lerp(8, 70, d),         // heading change per ring (deg)
    maxElevation: lerp(0, 20, d),    // ring facing up or down by up to this (deg)
    minAltitude: 40,
    maxAltitude: 170,
    passMargin: 2,                   // a wing through the ring still counts
    startRollJitter: lerp(0, 35, d),
    startPitchJitter: lerp(0, 12, d),
    startSpeedJitter: lerp(0, 6, d),
  };
}

function nextRing(prevPos, prevNormal, S, rng) {
  const h0 = headingOf(prevNormal), e0 = elevationOf(prevNormal);
  const dh = rng.range(-S.maxTurn, S.maxTurn);
  let e1 = rng.range(-S.maxElevation, S.maxElevation);
  // Keep the course inside the altitude band: head back toward the middle near the edges.
  const band = 30;
  if (prevPos[1] < S.minAltitude + band) e1 = Math.abs(e1) + 0.5 * S.maxElevation;
  if (prevPos[1] > S.maxAltitude - band) e1 = -Math.abs(e1) - 0.5 * S.maxElevation;
  e1 = clamp(e1, -25, 25);

  const spacing = S.spacing + rng.range(-S.spacingJitter, S.spacingJitter);
  const chord = dirFrom(h0 + dh * 0.5, (e0 + e1) * 0.5);
  const pos = v3.add(prevPos, v3.scale(chord, spacing));
  pos[1] = clamp(pos[1], S.minAltitude, S.maxAltitude);
  return { pos, normal: dirFrom(h0 + dh, e1), radius: S.radius, spacing };
}

// A course that keeps `count` rings queued ahead of the plane.
function makeCourse(difficulty, rng, count = 4) {
  return { S: courseSettings(difficulty), rng, rings: [], count, passed: 0, ringTime: 0 };
}

// Start a course ahead of the plane: the first ring is placed as if the plane had just flown one.
function startCourse(c, plane) {
  c.rings.length = 0;
  c.ringTime = 0;
  const fwd = quat.rotate(plane.rot, FORWARD);
  let from = { pos: plane.pos, normal: v3.norm([fwd[0], 0, fwd[2]]) };
  while (c.rings.length < c.count) {
    const r = nextRing(from.pos, from.normal, c.S, c.rng);
    c.rings.push(r);
    from = r;
  }
}

function advanceCourse(c) {
  c.rings.shift();
  const last = c.rings[c.rings.length - 1];
  c.rings.push(nextRing(last.pos, last.normal, c.S, c.rng));
  c.passed++;
  c.ringTime = 0;
}

// Seconds the plane gets to reach the current ring before it counts as missed.
const ringTimeout = (c) => (c.rings[0].spacing * 2) / FLIGHT.minSpeed + 2;

// Did the step from prevPos to pos cross the current ring's plane? Returns
// null (not yet), { pass: true, offset } (through it) or { pass: false, offset } (beside it).
function checkRing(c, plane) {
  const ring = c.rings[0];
  const s0 = v3.dot(v3.sub(plane.prevPos, ring.pos), ring.normal);
  const s1 = v3.dot(v3.sub(plane.pos, ring.pos), ring.normal);
  if (!(s0 < 0 && s1 >= 0)) return null;
  const hit = v3.lerp(plane.prevPos, plane.pos, s0 / (s0 - s1));
  const offset = v3.len(v3.sub(hit, ring.pos));
  return { pass: offset <= ring.radius + c.S.passMargin, offset };
}

// ---------- observations (27) ----------
// Everything is in the plane's own frame, so the network never needs to know which way is north.
const LOOKAHEAD = 3;
const OBS_SIZE = 9 + 6 * LOOKAHEAD;

function observe(plane, c, F = FLIGHT) {
  const inv = quat.conj(plane.rot);
  const o = [];
  o.push(plane.speed / F.maxSpeed);
  o.push(plane.throttle * 2 - 1, plane.elevator, plane.aileron);
  o.push(...quat.rotate(inv, UP));
  o.push(plane.pos[1] / 100);
  o.push(c.rings[0].radius / 10);
  for (let i = 0; i < LOOKAHEAD; i++) {
    const r = c.rings[i];
    o.push(...v3.scale(quat.rotate(inv, v3.sub(r.pos, plane.pos)), 1 / 100));
    o.push(...quat.rotate(inv, r.normal));
  }
  return o;
}

const api = {
  DEG, clamp, lerp, moveTowards, v3, quat, dirFrom, headingOf, elevationOf, makeRng,
  FLIGHT, makePlane, flightStep,
  courseSettings, nextRing, makeCourse, startCourse, advanceCourse, ringTimeout, checkRing,
  LOOKAHEAD, OBS_SIZE, observe,
};
if (typeof module !== "undefined") module.exports = api;
else globalThis.BiplaneCore = api;
