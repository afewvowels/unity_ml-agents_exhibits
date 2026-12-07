// node sim/line_follower/line_test.js [--ascii]
// Checks the line follower world: tracks are drivable, and a simple scripted follower that only looks
// at the camera image (where the dark pixels are in each row) can drive every difficulty. That shows the
// 64 x 48 view holds enough to follow the line. Also prints one view as ASCII with --ascii.
'use strict';
const { P, settings, Track, Robot, renderView, runEpisode, mulberry32, wrap } = require('./line_core');

const rand = mulberry32(42);

if (process.argv.includes('--ascii')) {
  const tr = new Track(0.6, rand), r = new Robot();
  const i = 100, j = 101;
  r.x = tr.xs[i]; r.y = tr.ys[i];
  r.h = Math.atan2(tr.xs[j] - tr.xs[i], tr.ys[j] - tr.ys[i]) + 0.25;
  const v = renderView(tr, r);
  for (let y = 0; y < P.height; y += 2) {
    let s = '';
    for (let x = 0; x < P.width; x++) s += v[y * P.width + x] < 0.5 ? '#' : '.';
    console.log(s);
  }
}

// Pixel follower: per row, the centre of the dark pixels; steer toward their weighted average.
function pixelPilot() {
  let lastSide = 1;
  return (view) => {
    const W = P.width, H = P.height;
    let sum = 0, wsum = 0, rowsSeen = 0;
    for (let y = Math.floor(H * 0.2); y < H; y++) {
      let c = 0, k = 0;
      for (let x = 0; x < W; x++) if (view[y * W + x] < 0.5) { c += x; k++; }
      if (!k) continue;
      const e = (c / k - (W - 1) / 2) / (W / 2);    // -1 left .. 1 right
      const w = 1 + (H - y) / H;                      // look ahead a little more
      sum += e * w; wsum += w; rowsSeen++;
    }
    if (!rowsSeen) return lastSide > 0 ? [0.5, -0.5] : [-0.5, 0.5]; // lost it: spin toward where it was
    const e = sum / wsum;
    lastSide = e >= 0 ? 1 : -1;
    const base = 0.75 * (1 - Math.min(0.7, Math.abs(e)));
    const steer = 0.9 * e;
    return [base + steer, base - steer];
  };
}

console.log('difficulty  line  bend  pilot m/min  laps/min  lost  reward | still lost  reward');
for (const d of [0, 0.25, 0.5, 0.75, 1]) {
  const s = settings(d);
  let m = 0, laps = 0, lost = 0, rew = 0, bend = Infinity, sl = 0, sr = 0;
  const E = 20;
  for (let e = 0; e < E; e++) {
    const r = runEpisode(d, rand, pixelPilot());
    m += r.metres; laps += r.laps; lost += r.lost ? 1 : 0; rew += r.reward;
    const q = runEpisode(d, rand, () => [0, 0], { timeLimit: 5 });
    sl += q.lost ? 1 : 0; sr += q.reward;
  }
  console.log(`${d.toFixed(2).padStart(10)}  ${(s.lineWidth * 100).toFixed(0).padStart(2)}cm  ${s.minBend.toFixed(2)}  ${(m / E).toFixed(1).padStart(11)}  ${(laps / E).toFixed(2).padStart(8)}  ${String(lost).padStart(4)}  ${(rew / E).toFixed(2).padStart(6)} | ${String(sl).padStart(10)}  ${(sr / E).toFixed(2).padStart(6)}`);
}
