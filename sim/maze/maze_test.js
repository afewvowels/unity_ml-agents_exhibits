// node sim/maze/maze_test.js
// Checks the maze world: every maze is solvable, the scripted pilot (which cheats with the hidden
// maze distance) wins every time without passing through walls, and shows the reward scale per lesson.
// Also runs a random policy as the floor.
'use strict';
const { MazeWorld, OBS_SIZE, runEpisode, autopilot, mulberry32, wrap, N, E, S, W } = require('./maze_core');

const SIZES = [3, 4, 5, 6, 8, 10, 12];
const EPISODES = 300;
const w = new MazeWorld(mulberry32(1234));

// Wrap step() to catch moves through closed walls.
let leaks = 0;
const step = w.step.bind(w);
w.step = (m, t, dt) => {
  const before = w.cell;
  const r = step(m, t, dt);
  if (w.cell !== before) {
    const n = w.size, bx = before % n, by = (before / n) | 0, ax = w.cell % n, ay = (w.cell / n) | 0;
    const dx = ax - bx, dy = ay - by;
    const bx1 = dx === 1 ? E : W, by1 = dy === 1 ? N : S;
    const ok = (c, bit) => (w.open[c] & bit) !== 0;
    let legal;
    if (Math.abs(dx) + Math.abs(dy) === 1) legal = ok(before, dx ? bx1 : by1);
    else if (Math.abs(dx) === 1 && Math.abs(dy) === 1) // across a corner: fine if either way round is open
      legal = (ok(before, bx1) && ok(by * n + ax, by1)) || (ok(before, by1) && ok(ay * n + bx, bx1));
    else legal = false;
    if (!legal) leaks++;
  }
  if (w.x < 0 || w.y < 0 || w.x > w.size || w.y > w.size) leaks++;
  return r;
};

console.log(`observations: ${OBS_SIZE}`);
console.log('size  pilot win  reward  secs  limit | random win  reward');
for (const size of SIZES) {
  let wins = 0, rew = 0, secs = 0, rw = 0, rr = 0;
  for (let e = 0; e < EPISODES; e++) {
    const r = runEpisode(w, size, autopilot);
    if (r.win) wins++;
    rew += r.reward; secs += r.t;
    const obs = w.observe();
    if (obs.length !== OBS_SIZE || obs.some(v => !Number.isFinite(v) || v < -1.0001 || v > 1.0001))
      throw new Error('bad observation ' + JSON.stringify(obs));
  }
  for (let e = 0; e < 100; e++) {
    const r = runEpisode(w, size, () => [Math.floor(w.rand() * 3), Math.floor(w.rand() * 3)]);
    if (r.win) rw++;
    rr += r.reward;
  }
  console.log(`${String(size).padStart(4)}  ${(wins / EPISODES * 100).toFixed(0).padStart(8)}%  ${(rew / EPISODES).toFixed(2).padStart(6)}  ${(secs / EPISODES).toFixed(1).padStart(4)}  ${w.timeLimit().toFixed(0).padStart(5)} | ${String(rw).padStart(9)}%  ${(rr / 100).toFixed(2).padStart(6)}`);
}
console.log(`wall leaks: ${leaks}`);
if (leaks) process.exit(1);

// A fair pilot: no hidden maze distance, only what the agent can know (the open sides of the cell it
// is in, its own visit counts and the compass). At each new cell it heads for the open neighbour it has
// visited least, breaking ties toward the goal. Shows the observations are enough to solve mazes
// without breadcrumbs, and how much time that needs against the limit.
const DIRS_PUBLIC = [[N, 0, 1], [E, 1, 0], [S, 0, -1], [W, -1, 0]];
function fairPilot(_obs, w) {
  const n = w.size, cx = w.cell % n, cy = (w.cell / n) | 0;
  if (w.fairCell !== w.cell || w.fairTarget == null) {
    w.fairCell = w.cell;
    const [gx, gy] = w.goalCentre();
    let best = null, bestScore = Infinity;
    for (const d of DIRS_PUBLIC) if (w.open[w.cell] & d[0]) {
      const nc = (cy + d[2]) * n + cx + d[1];
      const tx = cx + 0.5 + d[1], ty = cy + 0.5 + d[2];
      const score = w.visits[nc] * 100 + Math.hypot(gx - tx, gy - ty);
      if (score < bestScore) { bestScore = score; best = [tx, ty, d]; }
    }
    w.fairTarget = w.cell === w.goal ? w.goalCentre() : best;
  }
  let [tx, ty, d] = w.fairTarget;
  if (d) {
    const doorX = cx + 0.5 + d[1] * 0.5, doorY = cy + 0.5 + d[2] * 0.5;
    const lateral = d[1] ? Math.abs(w.y - doorY) : Math.abs(w.x - doorX);
    if (lateral > 0.15 && Math.hypot(doorX - w.x, doorY - w.y) > 0.3) { tx = doorX; ty = doorY; }
  }
  const err = wrap(Math.atan2(tx - w.x, ty - w.y) - w.h);
  return [Math.abs(err) < 0.9 ? 1 : 0, err > 0.2 ? 2 : err < -0.2 ? 1 : 0];
}
console.log('\nfair pilot (memory + compass, no hidden distance):');
console.log('size  win   reward  secs  limit');
for (const size of SIZES) {
  let wins = 0, rew = 0, secs = 0;
  for (let e = 0; e < EPISODES; e++) {
    w.fairTarget = null; w.fairCell = -1;
    const r = runEpisode(w, size, fairPilot);
    if (r.win) wins++; rew += r.reward; secs += r.t;
  }
  console.log(`${String(size).padStart(4)}  ${(wins / EPISODES * 100).toFixed(0).padStart(3)}%  ${(rew / EPISODES).toFixed(2).padStart(6)}  ${(secs / EPISODES).toFixed(1).padStart(4)}  ${w.timeLimit().toFixed(0).padStart(5)}`);
}

// A frontier pilot: no hidden distance. It heads for the gem when a ray can see it, and otherwise follows
// the frontier compass (the way to the best opening it hasn't been through). Shows the new observation
// makes a much better explorer than visit counts alone.
function frontierPilot(obs, w) {
  const n = w.size;
  let tx, ty;
  const seesGoal = [...Array(16)].some((_, r) => obs[2 * r + 1] > 0);
  const fr = w.frontier();
  if (seesGoal || !fr) [tx, ty] = w.goalCentre();
  else {
    const cx = w.cell % n, cy = (w.cell / n) | 0, nx = fr.next % n, ny = (fr.next / n) | 0;
    const doorX = (cx + nx) / 2 + 0.5, doorY = (cy + ny) / 2 + 0.5;
    const lateral = nx !== cx ? Math.abs(w.y - doorY) : Math.abs(w.x - doorX);
    if (lateral > 0.15 && Math.hypot(doorX - w.x, doorY - w.y) > 0.3) { tx = doorX; ty = doorY; }
    else { tx = nx + 0.5; ty = ny + 0.5; }
  }
  const err = wrap(Math.atan2(tx - w.x, ty - w.y) - w.h);
  return [Math.abs(err) < 0.9 ? 1 : 0, err > 0.2 ? 2 : err < -0.2 ? 1 : 0];
}
console.log('\nfrontier pilot (frontier compass + rays, no hidden distance):');
console.log('size  win   reward  secs  s/cell');
for (const size of SIZES) {
  let wins = 0, rew = 0, secs = 0, spc = 0;
  for (let e = 0; e < EPISODES; e++) {
    const r = runEpisode(w, size, frontierPilot);
    if (r.win) { wins++; spc += r.t / r.startD; }
    rew += r.reward; secs += r.t;
  }
  console.log(`${String(size).padStart(4)}  ${(wins / EPISODES * 100).toFixed(0).padStart(3)}%  ${(rew / EPISODES).toFixed(2).padStart(6)}  ${(secs / EPISODES).toFixed(1).padStart(4)}  ${(spc / Math.max(1, wins)).toFixed(2)}`);
}
