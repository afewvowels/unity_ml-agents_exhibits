// Flies a scripted "bank and yank" autopilot through random ring courses at every difficulty,
// to check the courses are flyable with the flight model and to estimate episode rewards.
//   node pilot_test.js [episodes per difficulty]
// Pilot knobs (environment variables): LOOK (m along the path, 22), PG / RG (degrees of pitch / roll
// error for full stick, 15 / 40), SPD (target speed, 30). BiplaneAgent's Autopilot uses the defaults.
"use strict";
const B = require("./biplane_core.js");
const { v3, quat, clamp, DEG } = B;

const DT = 0.02, DECISION = 5, MAX_STEP = 3000;
const EPISODES = +(process.argv[2] || 200);

// Same rewards as BiplaneAgent.cs
const R = { ring: 1, centre: 0.5, miss: -1, crash: -1, step: -0.0005, approach: 0.5 };

// A smooth Hermite path through the rings; the pilot chases a point a little way along it.
function hermite(p0, t0, p1, t1, u) {
  const u2 = u * u, u3 = u2 * u;
  const a = 2 * u3 - 3 * u2 + 1, b = u3 - 2 * u2 + u, c = -2 * u3 + 3 * u2, d = u3 - u2;
  return [0, 1, 2].map((k) => a * p0[k] + b * t0[k] + c * p1[k] + d * t1[k]);
}
function pathPoints(from, course) {
  const pts = [];
  let a = from;
  for (const r of course.rings) {
    const L = v3.len(v3.sub(r.pos, a.pos));
    for (let i = 0; i < 24; i++)
      pts.push(hermite(a.pos, v3.scale(a.normal, L), r.pos, v3.scale(r.normal, L), i / 24));
    a = r;
  }
  pts.push(a.pos);
  return pts;
}

function pilot(plane, course, ps) {
  if (!ps.path || ps.passed !== course.passed) {
    // Re-plan from where the plane is now, so a bad start or a wide exit still gets a smooth line.
    ps.path = pathPoints({ pos: plane.pos, normal: quat.rotate(plane.rot, [0, 0, 1]) }, course);
    ps.passed = course.passed;
    ps.i = 0;
  }
  const path = ps.path;
  let best = ps.i, bestD = Infinity;
  for (let i = ps.i; i < Math.min(path.length, ps.i + 40); i++) {
    const d = v3.len(v3.sub(path[i], plane.pos));
    if (d < bestD) { bestD = d; best = i; }
  }
  ps.i = best;
  // Look ahead ~ps.look metres along the path.
  let j = best, acc = 0;
  while (j < path.length - 1 && acc < ps.look) { acc += v3.len(v3.sub(path[j + 1], path[j])); j++; }
  const target = path[j];

  const inv = quat.conj(plane.rot);
  const l = quat.rotate(inv, v3.sub(target, plane.pos));
  const upL = quat.rotate(inv, [0, 1, 0]);
  const off = Math.atan2(Math.hypot(l[0], l[1]), l[2]) / DEG; // degrees off the nose
  const bankToTarget = Math.atan2(l[0], l[1]) / DEG;          // roll needed to put it overhead
  const levelWings = Math.atan2(upL[0], upL[1]) / DEG;
  const w = clamp((off - 2) / 8, 0, 1);                        // near the nose: fly wings level
  const rollErr = w * bankToTarget + (1 - w) * levelWings;
  const pitchErr = Math.atan2(l[1], l[2]) / DEG;
  return [clamp(pitchErr / ps.pg, -1, 1), clamp(rollErr / ps.rg, -1, 1), clamp((ps.speed - plane.speed) * 0.3, -1, 1)];
}

function episode(difficulty, seed) {
  const rng = B.makeRng(seed);
  const S = B.courseSettings(difficulty);
  const heading = rng.range(0, 360);
  const rot = quat.mul(
    quat.fromHeadingPitch(heading, rng.range(-S.startPitchJitter, S.startPitchJitter)),
    quat.angleAxis(rng.range(-S.startRollJitter, S.startRollJitter), [0, 0, 1]));
  const plane = B.makePlane([0, 100, 0], rot,
    B.FLIGHT.cruiseSpeed + rng.range(-S.startSpeedJitter, S.startSpeedJitter), 0.55);
  const course = B.makeCourse(difficulty, rng);
  B.startCourse(course, plane);

  const ps = { look: +(process.env.LOOK || 22), pg: +(process.env.PG || 15), rg: +(process.env.RG || 40), speed: +(process.env.SPD || 30) };
  let reward = 0, act = [0, 0, 0], end = "time", minAlt = 1e9, maxSpeed = 0, offsets = [];
  let dist = v3.len(v3.sub(course.rings[0].pos, plane.pos));
  for (let step = 0; step < MAX_STEP; step++) {
    if (step % DECISION === 0) act = pilot(plane, course, ps);
    B.flightStep(plane, act[0], act[1], act[2], DT);
    course.ringTime += DT;
    reward += R.step;
    minAlt = Math.min(minAlt, plane.pos[1]);
    maxSpeed = Math.max(maxSpeed, plane.speed);

    const d = v3.len(v3.sub(course.rings[0].pos, plane.pos));
    reward += R.approach * (dist - d) / course.rings[0].spacing;
    dist = d;

    if (plane.pos[1] < 1) { reward += R.crash; end = "crash"; break; }
    const hit = B.checkRing(course, plane);
    if (hit && hit.pass) {
      const r = course.rings[0];
      reward += R.ring + R.centre * (1 - Math.min(hit.offset / r.radius, 1));
      offsets.push(hit.offset / r.radius);
      B.advanceCourse(course);
      dist = v3.len(v3.sub(course.rings[0].pos, plane.pos));
    } else if (hit || course.ringTime > B.ringTimeout(course)) {
      reward += R.miss; end = hit ? "missed" : "timeout"; break;
    }
  }
  return { reward, rings: course.passed, end, minAlt, maxSpeed, offsets };
}

console.log("difficulty  rings/ep  missed  timeout  crash  reward/ep   centre-offset  min-alt  top-speed");
for (const diff of [0, 0.25, 0.5, 0.75, 1]) {
  let rings = 0, reward = 0, ends = { time: 0, missed: 0, timeout: 0, crash: 0 }, off = [], minAlt = 1e9, top = 0;
  for (let i = 0; i < EPISODES; i++) {
    const e = episode(diff, 1000 * diff + i * 7919 + 1);
    rings += e.rings; reward += e.reward; ends[e.end]++; off.push(...e.offsets);
    minAlt = Math.min(minAlt, e.minAlt); top = Math.max(top, e.maxSpeed);
  }
  const meanOff = off.reduce((a, b) => a + b, 0) / Math.max(off.length, 1);
  console.log(
    `${diff.toFixed(2).padStart(10)}  ${(rings / EPISODES).toFixed(1).padStart(8)}  ${String(ends.missed).padStart(6)}  ` +
    `${String(ends.timeout).padStart(7)}  ${String(ends.crash).padStart(5)}  ${(reward / EPISODES).toFixed(2).padStart(9)}   ` +
    `${meanOff.toFixed(2).padStart(13)}  ${minAlt.toFixed(0).padStart(7)}  ${top.toFixed(1).padStart(9)}`);
}
