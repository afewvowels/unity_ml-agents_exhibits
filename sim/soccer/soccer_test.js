// node sim/soccer/soccer_test.js : sanity checks for the soccer world (no ML involved).
'use strict';
const { P, TAGS, OBS_SIZE, RAY_OBS, SoccerWorld } = require('./soccer_core.js');

const rnd = require('./soccer_core.js').mulberry32(9);
const randomAct = () => [Math.floor(rnd() * 3), Math.floor(rnd() * 3), Math.floor(rnd() * 3), Math.floor(rnd() * 2)];
let fail = 0;
const check = (ok, msg) => { console.log((ok ? 'ok   ' : 'FAIL ') + msg); if (!ok) fail++; };

// 1. Observation layout
{
  const w = new SoccerWorld(3);
  const o = new Float32Array(OBS_SIZE);
  check(RAY_OBS === 112 && OBS_SIZE === 121, `observation size ${OBS_SIZE}: 112 from rays + ball height, vertical speed + 7 compass (x3 stacked = ${OBS_SIZE * 3})`);
  // blue agent on the centre line facing +x with nothing in between sees the opponent goal straight ahead
  for (const a of w.agents) { a.x = 0; a.y = 9; }
  w.ball.x = 0; w.ball.y = -9;
  const a = w.agents[0]; a.x = 0; a.y = 0; a.h = Math.PI / 2;
  w.observe(0, o);
  const tag0 = o.slice(0, 6).indexOf(1);
  check(TAGS[tag0] === 'opponentGoal', `blue facing +x sees ${TAGS[tag0]} straight ahead at ${(o[7] * P.rayLength).toFixed(2)} m`);
  const back0 = 11 * 8;
  const tagB = o.slice(back0, back0 + 6).indexOf(1);
  check(TAGS[tagB] === 'ownGoal', `and its back ray sees ${TAGS[tagB]}`);
  // purple in the same spot facing -x: its own goal is behind it, the other goal ahead
  const p = w.agents[2]; a.x = 0; a.y = 9; p.x = 0; p.y = 0; p.h = -Math.PI / 2;
  w.observe(2, o);
  check(TAGS[o.slice(0, 6).indexOf(1)] === 'opponentGoal', 'purple facing -x sees the opponent goal ahead');
  // ball right in front
  w.ball.x = -2; w.ball.y = 0;
  w.observe(2, o);
  check(TAGS[o.slice(0, 6).indexOf(1)] === 'ball' && o[7] < 0.06, `purple sees the ball ahead (frac ${o[7].toFixed(3)})`);
  // compass: purple at the centre facing -x, ball 2 m ahead
  {
    const c = o.slice(114);
    check(Math.abs(c[0]) < 1e-6 && Math.abs(c[1] - 1) < 1e-6 && Math.abs(c[2] - 2 / 40) < 1e-6, `compass: ball dead ahead at 2 m -> [${c.slice(0, 3).map(v => v.toFixed(3))}]`);
    w.ball.x = 0; w.ball.y = 3; w.observe(2, o); // facing -x, +y is on its right
    check(o[114] > 0.99 && Math.abs(o[115]) < 1e-6, `compass: ball off to its right -> [${o[114].toFixed(3)}, ${o[115].toFixed(3)}]`);
    w.ball.x = -2; w.ball.y = 0;
  }
  let ones = true;
  for (let r = 0; r < 14; r++) { let s = 0; for (let t = 0; t < 7; t++) s += o[r * 8 + t]; if (s !== 1) ones = false; }
  check(ones, 'every ray is exactly one of: a tag, or a miss');
}

// 1b. Symmetry: a purple player sees exactly what a blue player sees in the mirror-image spot
{
  const w = new SoccerWorld(8);
  let worst = 0;
  for (let trial = 0; trial < 200; trial++) {
    w.reset();
    for (let s = 0; s < 40 + trial * 7; s++) { if (s % 5 === 0) for (let i = 0; i < 4; i++) w.setAction(i, ...randomAct()); w.step(); }
    const m = new SoccerWorld(8);
    const flip = (src, dst) => { dst.x = -src.x; dst.y = -src.y; dst.vx = -src.vx; dst.vy = -src.vy; };
    const swap = [2, 3, 0, 1]; // blue A <-> purple A, blue B <-> purple B
    for (let i = 0; i < 4; i++) {
      const s = w.agents[i], d = m.agents[swap[i]];
      flip(s, d); d.h = s.h + Math.PI;
    }
    flip(w.ball, m.ball); m.ball.z = w.ball.z; m.ball.vz = w.ball.vz;
    const a = new Float32Array(OBS_SIZE), b = new Float32Array(OBS_SIZE);
    for (let i = 0; i < 4; i++) {
      w.observe(i, a); m.observe(swap[i], b);
      for (let k = 0; k < OBS_SIZE; k++) worst = Math.max(worst, Math.abs(a[k] - b[k]));
    }
  }
  check(worst < 1e-4, `blue and purple see the same in mirrored spots (largest difference ${worst.toExponential(1)})`);
}

// 2. Games between scripted teams, and scripted vs random
function play(games, policy, seed) {
  const w = new SoccerWorld(seed);
  let goals = [0, 0], timeouts = 0, steps = 0, escaped = 0, stuck = 0, maxStill = 0, airborne = 0;
  for (let g = 0; g < games; g++) {
    w.reset();
    let still = 0;
    for (;;) {
      if (w.steps % 5 === 0) for (let i = 0; i < 4; i++) w.setAction(i, ...policy(w, i));
      const s = w.step();
      const b = w.ball;
      if (Math.abs(b.y) > P.halfW || Math.abs(b.x) > P.halfL + P.goalDepth || b.z < 0) escaped++;
      if (b.z > 0.05) airborne++;
      for (const a of w.agents) if (Math.abs(a.y) > P.halfW || Math.abs(a.x) > P.halfL + P.goalDepth) escaped++;
      still = Math.hypot(b.vx, b.vy) < 0.05 ? still + 1 : 0;
      maxStill = Math.max(maxStill, still);
      if (still === 500) stuck++;
      if (s >= 0) { goals[s]++; steps += w.steps; break; }
      if (w.timeUp()) { timeouts++; steps += w.steps; break; }
    }
  }
  return { goals, timeouts, avgSec: steps / games * P.dt, escaped, stuck, maxStill, airborneShare: +(airborne / steps).toFixed(3) };
}

{
  const r = play(200, (w, i) => w.autopilot(i), 11);
  console.log('scripted vs scripted:', r);
  check(r.escaped === 0, 'nothing ever leaves the pitch');
  check(r.timeouts < 100, `games usually end in a goal (${200 - r.timeouts}/200, ${r.avgSec.toFixed(1)} s on average)`);
  check(Math.abs(r.goals[0] - r.goals[1]) < 40, `the sides are fair: ${r.goals[0]} - ${r.goals[1]}`);
}
{
  const r = play(200, (w, i) => (w.agents[i].team === 0 ? w.autopilot(i) : randomAct()), 12);
  console.log('scripted blue vs random purple:', r);
  check(r.goals[0] > 5 * Math.max(1, r.goals[1]), `scripted beats random ${r.goals[0]} - ${r.goals[1]}`);
}
{
  const r = play(200, () => randomAct(), 13);
  console.log('random vs random:', r);
  check(r.escaped === 0, 'nothing leaves the pitch under random play');
}

// 3. The chip: a goalie standing on the line blocks a ground shot, but can be lobbed
function shot(x0, kick) {
  const w = new SoccerWorld(1);
  const [A, B, G, D] = w.agents;
  w.ball.x = x0; w.ball.y = 0;
  A.x = x0 - 3; A.y = 0; A.h = Math.PI / 2;
  B.x = -14; B.y = 9; D.x = -14; D.y = -9;
  G.x = P.halfL - 0.7; G.y = 0; G.h = -Math.PI / 2;
  let kicked = -1;
  for (let s = 0; s < 400; s++) {
    if (kicked < 0) { if (s % 5 === 0) { const a = w.autopilot(0); a[3] = kick; w.setAction(0, ...a); } }
    else w.setAction(0, 0, 0, 0, 0);
    if (w.step() >= 0) return true;
    if (kicked < 0 && A.cool > 0) kicked = s;
    if (kicked >= 0 && s - kicked > 150) break;
  }
  return false;
}
{
  const xs = [1, 3, 5, 7, 8, 9, 10, 11, 12];
  const ground = xs.map(x => shot(x, 0)), chip = xs.map(x => shot(x, 1));
  console.log('ball at x =', xs.join(' '), '\n  ground:', ground.map(g => g ? 'G' : '.').join(' '), '\n  chip:  ', chip.map(g => g ? 'G' : '.').join(' '));
  check(ground.every(g => !g), 'a goalie on the line blocks every ground shot');
  check(chip.filter(g => g).length >= 3, 'a chip beats the goalie from mid range');
  check(!chip[0] && !chip[1], 'a chip from far out lands short');
}
{
  // a ball too high for the goal mouth bounces back off the line
  const w = new SoccerWorld(1);
  for (const a of w.agents) { a.x = -10; a.y = (a.team ? 1 : -1) * 5; }
  w.ball.x = P.halfL - 1; w.ball.y = 0; w.ball.z = 2.2; w.ball.vz = 0; w.ball.vx = 6; w.ball.vy = 0;
  let scored = false;
  for (let s = 0; s < 100; s++) if (w.step() >= 0) scored = true;
  check(!scored && w.ball.x < P.halfL, `over the bar: no goal (ball came back to x = ${w.ball.x.toFixed(1)})`);
  w.ball.x = P.halfL - 1; w.ball.y = 0; w.ball.z = 1.2; w.ball.vz = 0; w.ball.vx = 6;
  let in2 = false;
  for (let s = 0; s < 100 && !in2; s++) if (w.step() === 0) in2 = true;
  check(in2, 'under the bar: goal');
}

// 4. Training wheels
{
  // ball progress is zero-sum and potential-based; scripted attackers earn it against random players
  const w = new SoccerWorld(21);
  let total = [0, 0], games = 0, sumSteps = 0, touches = 0, contactSteps = 0, exact = true;
  for (let g = 0; g < 50; g++) {
    w.reset();
    const start = w.progress(); let prev = start, game0 = 0;
    for (;;) {
      if (w.steps % 5 === 0) for (let i = 0; i < 4; i++) w.setAction(i, ...(i < 2 ? w.autopilot(i) : randomAct()));
      const s = w.step();
      const ph = w.progress(), d = ph - prev; prev = ph;
      total[0] += d; total[1] -= d; game0 += d;
      for (const a of w.agents) { if (a.newTouch) touches++; if (a.touched) contactSteps++; }
      if (s >= 0 || w.timeUp()) break;
    }
    if (Math.abs(game0 - (prev - start)) > 1e-9) exact = false;
    games++; sumSteps += w.steps;
  }
  check(Math.abs(total[0] + total[1]) < 1e-9, 'ball progress is zero-sum');
  check(exact, "a game's ball progress is exactly where the ball ended minus where it started");
  check(total[0] / games > 0.8, `scripted blue vs random purple earns ${(total[0] / games).toFixed(2)} ball progress a game (purple ${(total[1] / games).toFixed(2)})`);
  const perMin = touches / (sumSteps * P.dt / 60) / 4;
  check(perMin < 6, `touches can't be farmed by dribbling: ${touches} paid over ${contactSteps} steps in contact (${perMin.toFixed(1)} a minute per player)`);
}
{
  // dribbling the ball up and back pays nothing in total
  const w = new SoccerWorld(5);
  w.ball.x = 0; let prev = w.progress(), sum = 0;
  for (let k = 0; k < 400; k++) { w.ball.x = 8 * Math.sin(k / 30); const ph = w.progress(); sum += ph - prev; prev = ph; }
  w.ball.x = 0; sum += w.progress() - prev;
  check(Math.abs(sum) < 1e-9, 'back and forth: no farming');
}

// 4b. The idle-ball tax
{
  const w = new SoccerWorld(41);
  for (const a of w.agents) { a.x = -12; a.y = (a.team ? 8 : -8); }
  w.agents[1].x = 12; w.agents[3].x = 12;
  w.ball.x = 0; w.ball.y = 0;
  let firstTaxed = -1;
  for (let s = 0; s < 400; s++) { w.step(); if (firstTaxed < 0 && w.idleShare() > 0) firstTaxed = w.steps; }
  check(firstTaxed === P.idleAfter + 1, `a ball nobody touches starts costing both teams after ${((firstTaxed - 1) * P.dt).toFixed(1)} s`);
  // someone touches it: the bill stops
  const a = w.agents[0]; a.x = w.ball.x - 0.94; a.y = w.ball.y; a.h = Math.PI / 2; w.setAction(0, 1, 0, 0, 0);
  w.step();
  check(w.idleShare() === 0, 'a touch stops the idle-ball tax');
  // and play that keeps touching the ball rarely pays it
  const g = new SoccerWorld(42); let taxed = 0, steps = 0;
  for (let k = 0; k < 20; k++) {
    g.reset();
    for (;;) { if (g.steps % 5 === 0) for (let i = 0; i < 4; i++) g.setAction(i, ...g.autopilot(i)); const s = g.step(); steps++; if (g.idleShare() > 0) taxed++; if (s >= 0 || g.timeUp()) break; }
  }
  check(taxed / steps < 0.2, `scripted players chasing the ball pay it ${(taxed / steps * 100).toFixed(1)}% of the time`);
}

// 5. Rewards
{
  const w = new SoccerWorld(1);
  w.steps = 4000;
  const r = w.goalRewards(1);
  check(r[1] === 1 && r[0] === -1, `goal at 80 s: scorers ${r[1]}, conceders ${r[0]} (even stakes, any time)`);
  let total = 0, last = 0;
  for (w.steps = 1; w.steps <= P.maxSteps; w.steps++) { const s = w.stallShare() * P.stallPenalty; total += s; if (w.steps > P.maxSteps - 10) last += s; }
  check(Math.abs(total - P.stallPenalty * (1 - P.stallQuiet / P.maxSteps)) < 1e-9 && last === 0,
    `a full 0-0 costs each team ${total.toFixed(4)}, and the last 10 steps are quiet so ELO sees a draw`);
}
{
  // players never get behind their goal line, under scripted or random play
  const w = new SoccerWorld(31);
  let deepest = 0;
  for (let g = 0; g < 60; g++) {
    w.reset();
    for (;;) {
      if (w.steps % 5 === 0) for (let i = 0; i < 4; i++) w.setAction(i, ...(g % 2 ? w.autopilot(i) : randomAct()));
      const s = w.step();
      for (const a of w.agents) deepest = Math.max(deepest, Math.abs(a.x));
      if (s >= 0 || w.timeUp()) break;
    }
  }
  check(deepest <= P.halfL - P.agentR + 1e-6, `players stay in front of the goal line (deepest |x| = ${deepest.toFixed(3)})`);
  // a player at the line can still reach a ball sitting on it
  w.reset();
  for (const a of w.agents) { a.x = -8; a.y = 8; }
  const g = w.agents[2]; g.x = P.halfL - 3; g.y = 1; g.h = Math.PI / 2; // purple, at its own goal
  w.ball.x = P.halfL - 0.1; w.ball.y = 1;
  let scored = -1;
  for (let s = 0; s < 150 && scored < 0; s++) { w.setAction(2, 1, 0, 0, 0); scored = w.step(); }
  check(scored === 0, 'a ball sitting on the line can still be pushed over it (purple bundles it into its own net)');
}

console.log(fail ? `${fail} FAILED` : 'all passed');
process.exit(fail ? 1 : 0);
