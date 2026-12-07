// node sim/frog/frog_test.js
// Plays 30-second episodes at each lesson with the scripted aimer (leading the fly, and not leading it)
// and a random flicker, and prints the scores. Use it to set lesson thresholds in config/Frog.yaml.
'use strict';
const { C, World, autopilot } = require('./frog_core');

const lessons = [['Hover', 0], ['Drift', 0.25], ['Buzz', 0.5], ['Zippy', 0.75], ['Pro', 1]];
const N = 60;

function run(d, policy, seed) {
  const w = new World(d, seed);
  let act = { a: [0, 0], flick: 0 };
  while (!w.done()) {
    const decision = w.step % C.decisionPeriod === 0;
    if (decision) act = policy(w);
    w.act(act.a, act.flick, decision);
  }
  return w;
}

const policies = {
  'aim+lead': w => autopilot(w, true),
  'aim, no lead': w => autopilot(w, false),
  'random': w => ({ a: [Math.random() * 2 - 1, Math.random() * 2 - 1], flick: Math.random() < 0.15 ? 1 : 0 }),
  'never flick': w => ({ a: [0, 0], flick: 0 }),
  // a frog that has only learned to turn toward the fly, and flicks a lot while it does
  'turn + spam': w => { const p = autopilot(w, false);
    return { a: p.a, flick: w.tongue.phase === 'ready' && w.flies.some(f => f.state === 'buzz') && Math.random() < 0.3 ? 1 : 0,
           }; },
};

console.log('lesson   d     policy         reward   catches  flicks  hit%');
for (const [name, d] of lessons) {
  for (const [pn, pol] of Object.entries(policies)) {
    let R = 0, c = 0, f = 0;
    for (let i = 0; i < N; i++) { const w = run(d, pol, 1000 + i * 7919); R += w.reward; c += w.catches; f += w.flicks; }
    console.log(`${name.padEnd(8)} ${d.toFixed(2)}  ${pn.padEnd(14)} ${(R / N).toFixed(2).padStart(6)}  ${(c / N).toFixed(1).padStart(7)}  ${(f / N).toFixed(1).padStart(6)}  ${(100 * c / Math.max(1, f)).toFixed(0).padStart(4)}`);
  }
}
