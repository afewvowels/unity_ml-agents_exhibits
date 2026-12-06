# unity_ml-agents_exhibits

Small Unity ML-Agents experiments, trained at home and shown as interactive exhibits in the
AI Playground on [keithbsmith.com](https://keithbsmith.com/galleries/ai-playground).

| Exhibit | Status | Idea |
|---|---|---|
| Chameleon | live | Seven body parts start out different colours and nudge their RGB until the whole animal matches a swatch, then hold still |
| Cube Guy | live | A green cube drives, turns and strafes to push a ball into a goal on a 4 x 4 grid (rebuilt from `unity_00_07_ml-agents_warehouse`, 2019) |
| Doom Clone | live | Clears 1–3 procedural rooms of enemies, then walks out through an exit that stays locked until the last one falls (rebuilt from `unity_00_11_ml-agents_doom_clone`, 2019) |
| Infinite Road | live | Drives a car down random roads that get longer, twistier, hillier and narrower (rebuilt from `unity_00_15_ml-agents_infinite_road`, 2019) |
| Parking Lot | training | Finds its spot in a procedural lot and parks in it, nose in or tail in, without bumping the parked cars (too much); plus a reckless "maniac" run (rebuilt from `unity_00_16_ml-agents_parking_lot`, 2019) |
| Biplane | web page ready | Pilots a biplane through an endless course of rings: big and straight ahead at first, then small, with turns, climbs and dives |

## The exhibits

| | Chameleon | Cube Guy | Doom Clone | Infinite Road |
|---|---|---|---|---|
| Behavior / config | `Chameleon` · `config/Chameleon.yaml` | `CubeGuy` · `config/CubeGuy.yaml` | `Doom` · `config/Doom.yaml` | `InfiniteRoad` · `config/InfiniteRoad.yaml` |
| Scene | `Assets/Scenes/Chameleon.unity` | `Assets/Scenes/CubeGuy.unity` | `Assets/Scenes/Doom.unity` | `Assets/Scenes/InfiniteRoad.unity` (made by **Exhibits → Create Scene → Infinite Road**) |
| Observations | 24 (swatch RGB + 7 parts' RGB) | 14 (ball, goal, velocities, walls, heading, all in his frame) | 90 x 3 stacked (15 rays + health, gun ready, velocity, waypoint, exit, door, enemies left, nearest enemy) | 17 (speed, steer, offset from centre, heading error, road width, 6 centreline points 4–45 m ahead in its frame) |
| Actions | 21 branches of 3 (each part's R, G, B) | 3 branches of 3 (move, turn, strafe) | 4 branches: 3, 3, 3, 2 (move, turn, strafe, fire) | 2 continuous (steer, throttle) |
| Decision Period | 1 | 5, actions between decisions | 5, actions between decisions | 5, actions between decisions |
| Max Step | 1500 | 1000 | 3000 | 3000 |
| Physics | none (colours) | `CubeGuyWorld.cs`, hand-written 2D | `DoomWorld.cs`, hand-written 2D, procedural levels | `CarAgent.cs` (arcade bicycle model) + `RoadBuilder.cs` (spline road), no physics |
| Trained brain | `chameleon-04` | `cubeguy-05` | `doom-02` | `road-01` (the 1.0M-step checkpoint) |

### Chameleon
Rewards progress toward the swatch, a curved bonus for parts that are matched and still, and a small
cost per moving channel. In deterministic mode this brain settles for "6 of 7 parts close enough", so
the exhibit keeps ML-Agents' default sampling. `ChameleonAgent` has display smoothing for the web.

### Cube Guy
+1 for a goal, shaping for the ball moving toward the goal and for Cube Guy approaching the ball, and
a small time cost. Bevelled corners keep the ball from wedging; the goal radius is 1.5. Strafing and a
Decision Period of 5 are what made him good: 400/400 goals in simulation, about 2.4 s each.

### Doom Clone
Levels are 1–3 squares (8 x 8) in a line or an L, each slid along its neighbour by up to half a
square, with the whole shared edge open. Each square is split 3 x 3; things spawn on the corner cells
and the centre. The exit is locked until every enemy is dead. Enemies chase on sight and hurt on
contact; the hitscan pistol needs two hits. Rewards: +1 for the exit, +0.2 per kill, shaping toward the
nearest enemy (then toward the exit once it opens, measured as walking distance through the openings),
and costs for damage, death and time. A three-lesson curriculum (`OneOnOne` → `TwoRooms` → `FullGame`)
steps up rooms, enemies and enemy speed. `doom-02` reached the full game by ~0.8M steps and cleared
300/300 levels in simulation, about 4.7 s each. He fires constantly, because shots are free.

`doom-01` (no locked exit) learned to outrun the enemies instead of fighting them.

### Parking Lot
**Exhibits → Create Scene → Parking Lot** builds `Assets/Scenes/ParkingLot.unity` (16 lots).
Behavior `ParkingLot`, `config/ParkingLot.yaml` (careful) or `config/ParkingLotReckless.yaml` (maniac).
31 observations (speed, steer; the next two route points, the spot's centre and its "in" direction in
the car's frame; route distance, corners inside the spot, squareness, bumps used, touching; 16 rays all
round), 2 continuous actions, Decision Period 5, Max Step 3000. `ParkingWorld.cs` (lot, collisions,
rays, route) and `ParkingAgent.cs` (car, rewards) are plain math, no physics.

The 2019 version saw only four "is this corner over the goal?" flags and short rays, so the spot was
invisible from most of the lot; it pushed a Rigidbody around with forces and a torque that didn't flip
in reverse, and was only rewarded once it was fully parked. The rebuild gives it the route and the spot
in its own frame, uses the Infinite Road car turning about its rear axle (so it swings like a real car
and reverses properly), and stops it dead when it hits something. The lot is roomy on purpose: spots
3.4 → 2.7 m wide for a 1.8 m car (it fills about 2/3), 6 m deep, aisles 9 → 8 m.
Rewards: potential-based shaping for driving distance to the spot only (0.015 per metre, a fixed rate so
that backing up to set up an approach is nearly free, handed back for backing away); +1 for stopping inside the spot
within 25° → 12° of square, plus up to +0.5 for being quick; −0.1 to −0.4 per bump (more if fast),
a small cost while touching, and the third bump ends it (−0.5). Sitting still for 20 s: −1, about the same as a crash, so trying something always beats freezing
(`parking-05` froze in ~42% of BusyRow episodes at −0.3, rather than risk bumping a neighbour; squareness
and corners-inside bonuses were dropped from the shaping for the same reason: they made backing out of a
crooked half-park cost extra).
Partial parks: once it has moved, stopping for 0.5 s with any of the car on the spot also ends it, for
(fraction of the car inside)² × 0.5 at difficulty 0, down to × 0.1 at difficulty 1, with no quick bonus.
The first version paid the whole park reward × coverage², which made a crooked or slightly short stop worth
nearly as much as a clean park, and `parking-03` settled for that about 5% of the time. Partial parks
also only end the episode below difficulty 0.35 now: `parking-04` used them as an escape hatch (21% of
episodes on AcrossTheLot, with only 36% of the car in the spot), and froze in another ~20% (stuck),
mostly in starts that needed reversing, because the shaping was spread over the start distance and made
backing up from a close start cost ~0.5. Now a driver that
always stops short averages 0.4–0.7 against 2.0 for a clean park, so sloppy stops still point a new brain
at the box but are never worth settling for.
One `difficulty` parameter drives seven lessons (`PullIn` → `Packed`): more bays and spots, more parked
cars (up to 85% full), narrower spots, tighter tolerance, and starts further away. Below difficulty 0.3
some starts are lined up in front of the spot pointing in (all of them at 0), because `parking-01/02`
started side-on in the aisle, never parked once by chance, and sat on the first lesson at about −0.35
(it only learned to stop crashing). From a lined-up start a random driver parks about 2/3 of the time. 40% of those lined-up starts face
away from the spot, so it learns to back straight in from the first lesson; reverse pulls away as briskly
as forward (top speed still half), since at half the acceleration random driving drifted forward and never
once reversed into a spot (29% with it).
From difficulty 0.35 some starts are tight (8%, ramping up to 30% at the hardest; all 30% at once kept
`parking-07` frozen on FromTheAisle for 10M steps; they also start 2–7 m past the spot at first, with
room to reverse in, tightening to −1–4 m): hugging the spot's side of its aisle, beside or just past
it. No single forward swing parks from there (0 of 200 in the Python copy), so it has to back up, make a
three-point turn or reverse in, which the roomy lot otherwise never asks of it.
In a Python copy of the world, a scripted far-side-then-swing-in manoeuvre parked 300/300 times in the
hardest lots with no bumps.

Starts across the lot (`parking-07` cleaned only ~35% of them on BusyRow, against 87% from the same aisle
and 0% from tight starts): about half faced away from the end lane the route used, and turning round in an
8 m aisle takes a three-point turn. The route now charges 12 m for a way that starts behind the car, so it
heads for the lane in front, and such starts mostly face along their route (10% wrong-way at first, 30% at
the hardest). No start has less than 6 m clear ahead of the bumper. `gamma` is 0.995 (~20 s ahead).

`reckless: 1` (the maniac config) makes bumps free and unlimited and the hurry bonus up to +2.
Checkpoints are saved every 100k steps and all kept, so an early one can be the student driver.

### Infinite Road
The 2019 version pushed a Rigidbody around with discrete forces and torque, saw only the straight-line
distance to the goal and one forward ray, and trained with a learning rate of 1e-5. It never learned.
The rebuild uses an arcade car in plain math: smoothed steering, throttle, brake and reverse, rolling
drag, and a grip limit that makes it brake for tight bends. Roads are a Catmull-Rom spline through random
control points whose heading stays within ±80°, so they can never cross themselves. Rewards: progress
along the road every step (a whole road is worth 1), a finish bonus of 1–2 (more if fast), small costs
for time and for distance from the centre, −1 for leaving the road and −0.5 for getting stuck. One
`difficulty` parameter (0 → 1) drives a five-lesson curriculum (`Straight` → `FullSend`). A scripted
driver in a Python copy of the world finished 100/100 roads across all difficulties.
`road-01` reached the last lesson by ~0.5M steps. Its 1.0M checkpoint finished 500/500 of the hardest
roads in the JavaScript copy, at about 18 s each; later checkpoints drive ~10% faster but leave the road
on 0.4–2% of them, so the exhibit uses the 1.0M brain (`Assets/Exhibits/InfiniteRoad/Models/InfiniteRoad.onnx`).

### Biplane
**Exhibits → Create Scene → Biplane** builds `Assets/Scenes/Biplane.unity` (16 areas, all in the same
sky: nothing collides, so they can't affect each other; untick 1–15 for a test flight). Behavior
`Biplane`, `config/Biplane.yaml`. 27 observations, all in the plane's frame (speed, throttle, elevator,
aileron, world up, altitude, ring radius, then the position and facing of the next three rings),
3 continuous actions (pitch, roll, throttle), Decision Period 5, Max Step 3000 (a minute; running out is
"time's up", not a failure). `BiplaneFlight.cs` is an arcade flight model in plain math: the plane flies
where its nose points, stick sets pitch and roll rates (scaled by airspeed), banking turns it, climbing
bleeds speed and diving adds it, 15–55 m/s, no stalls. `RingCourse.cs` keeps four rings queued: each one
turns the heading by up to ±maxTurn and the climb angle by up to ±maxElevation from the one before, and
faces the way a plane flying a smooth arc would arrive, so the course is always flyable and endless.
Rings have no colliders: crossing a ring's plane within radius + 2 m counts, so a wing through still scores.
Rewards: +1 per ring plus up to +0.5 for the middle, about +0.5 per ring for closing on it, a small cost
per step and for stick movement (so it flies smoothly), −1 for a miss, a timeout or the ground.
One `difficulty` parameter drives five lessons (`Straight` → `Barnstormer`): 9 m rings with turns of up
to 8° and no climbs, out to 4.5 m rings with turns up to 70° and climbs and dives up to 20°.
`sim/biplane/biplane_core.js` is the reference copy of the flight model, course and observations, for
the web exhibit; `node sim/biplane/pilot_test.js` flies a scripted pilot (a smooth path through the rings,
bank and pull toward a point 22 m along it) through 300 courses per lesson: 0 misses at every difficulty,
about 25–29 rings a minute. At the hardest it passes 41% of the way out from the middle on average; with
turns up to 85° it starts missing (3%; 12% at 100°), so 70° leaves some room. Tick **Autopilot** on the agent with
Behavior Type *Heuristic Only* to watch the same pilot fly in Unity.
`biplane-02` (10M steps) reached the last lesson early and averaged about 68 there, above the
scripted pilot's ~50: nothing rewards a gentle pace, so it found full throttle and flies at ~40 m/s,
about 38 rings a minute. In the JavaScript copy its plain (mean) actions flew 300 minutes of the hardest
course, 11,451 rings, with no misses, passing on average 19% of the way out from the middle; sampled the
way Unity's default inference does it scores the same 68 and misses about one ring in 5,700. The web
exhibit uses the mean (`Assets/Exhibits/Biplane/Models/Biplane.onnx`, baked by
`nextjs_keithbsmithcom/games-src/biplane/build.py`).

## Layout

```
config/                     training configs (one YAML per behavior)
train.ps1                   headless training with several copies of a build
unity_ml-agents_exhibits/   the Unity project (Unity 6)
  Assets/Exhibits/<Name>/   scripts, prefabs, textures and trained .onnx per exhibit
  Assets/Exhibits/Editor/   Build Training Env and Build Web menus
  Assets/Scenes/            one scene per exhibit
results/                    training output (git-ignored)
Builds/                     training builds (git-ignored)
```

## Setup

1. **Unity:** install Unity 6 through Unity Hub and open the `unity_ml-agents_exhibits/` folder.
2. **ML-Agents package:** Window → Package Manager → `+` → *Install package by name…* → `com.unity.ml-agents`.
3. **Python trainer** (repo root). The trainer needs Python 3.10; 3.10.11 is the last with a Windows installer.
   ```
   py -3.10 -m venv .venv
   .venv\Scripts\activate
   python -m pip install mlagents==1.1.0 "torch~=2.2.1" "setuptools<60"
   ```
   The old setuptools avoids the `'StrictVersion' object has no attribute 'version'` crash, and
   torch 2.2 avoids the newer ONNX exporter (`No module named 'onnxscript'`).

## Training (headless, recommended)

1. In Unity: **Exhibits → Build Training Env → \<exhibit\>** (agents' Behavior Type on *Default*).
   This builds `Builds/<Name>/<Name>.exe`, which keeps running in the background.
2. From the repo root in PowerShell (run `Set-ExecutionPolicy -Scope CurrentUser RemoteSigned` once):

```
.\train.ps1 -RunId doom-03 -Behavior Doom                              # a new run
.\train.ps1 -RunId cubeguy-06 -Behavior CubeGuy -InitFrom cubeguy-05   # start from an old brain
.\train.ps1 -RunId doom-03 -Behavior Doom -Resume                      # continue a run
.\train.ps1 -RunId doom-03 -Behavior Doom -NumEnvs 2 -Graphics         # fewer copies, with windows
```

Rebuild the env after changing scripts, prefabs or the scene. `-InitFrom` only works when the
observations and actions are unchanged. Watch with `tensorboard --logdir results`.

If a run is stopped hard, check Task Manager for leftover `<Name>.exe` copies: they keep running and
writing to `results/<run>/run_logs`.

## Training (in the editor)

```
mlagents-learn config/Chameleon.yaml --run-id=chameleon-01
```

Press Play when it says it's listening. Set **Edit → Preferences → General → Interaction Mode** to
*No Throttling*, and don't click inside the trainer's console window (Windows pauses it).

## Putting an exhibit on keithbsmith.com

The web versions don't use Unity at all. Each exhibit's world is copied into JavaScript, and the
trained `.onnx` weights are baked into one self-contained page by a build script in the website repo:

```
cd ../nextjs_keithbsmithcom
python games-src/chameleon/build.py ../unity_ml-agents_exhibits/unity_ml-agents_exhibits/Assets/Exhibits/Chameleon/Models/Chameleon-04.onnx ../unity_ml-agents_exhibits/unity_ml-agents_exhibits/Assets/Meshes/Chemeleon.glb public/games/chameleon/index.html
python games-src/cubeguy/build.py ../unity_ml-agents_exhibits/results/cubeguy-05/CubeGuy.onnx ../unity_ml-agents_exhibits/unity_ml-agents_exhibits/Assets/Exhibits/CubeGuy/Textures/cubeface.png public/games/cubeguy/index.html
python games-src/doom/build.py ../unity_ml-agents_exhibits/results/doom-02/Doom.onnx public/games/doom/index.html
python games-src/road/build.py ../unity_ml-agents_exhibits/unity_ml-agents_exhibits/Assets/Exhibits/InfiniteRoad/Models/InfiniteRoad.onnx public/games/road/index.html
node games-src/road/test.js public/games/road/index.html
```

**If you change `CubeGuyWorld.cs`, `DoomWorld.cs`, `RoadBuilder.cs` or `CarAgent.cs`, change the JavaScript copy to match**
(`games-src/cubeguy/src/template.html`, `games-src/doom/src/core.js`, `games-src/road/src/core.js`), or the brain will be playing a
slightly different game from the one it learned.

The pages are 140–400 KB. The Chameleon is drawn from its `.glb` mesh; Cube Guy and the Doom Clone
draw their worlds with plain WebGL and Canvas.

### Unity web builds (experimental)

For an exhibit that can't be copied into JavaScript (for example one that learns from camera pixels),
**Exhibits → Build Web → Chameleon** builds a WebGL player into the website with the page template in
`Assets/WebGLTemplates/Museum`, controlled by `ChameleonExhibit` through `SendMessage`. It needs the
**Web Build Support** module. On Unity 6.6 the link step failed on embind symbols
(`_emval_take_value`); `WebBuilds.cs` now adds `-lembind` and forces WebGL 2, but that fix is untested.
