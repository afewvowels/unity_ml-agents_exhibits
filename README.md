# unity_ml-agents_exhibits

Small Unity ML-Agents experiments, trained at home and shown as interactive exhibits in the
AI Playground on [keithbsmith.com](https://keithbsmith.com/galleries/ai-playground).

| Exhibit | Status | Idea |
|---|---|---|
| Chameleon | live | Seven body parts start out different colours and nudge their RGB until the whole animal matches a swatch, then hold still |
| Cube Guy | live | A green cube drives, turns and strafes to push a ball into a goal on a 4 x 4 grid (rebuilt from `unity_00_07_ml-agents_warehouse`, 2019) |
| Doom Clone | live | Clears 1–3 procedural rooms of enemies, then walks out through an exit that stays locked until the last one falls (rebuilt from `unity_00_11_ml-agents_doom_clone`, 2019) |
| Doom Clone, level 2 | live (`doomv2-02`) | Bigger branching levels (4–6 rooms with dead ends), fireball-throwing imps as well as chasers, a pistol, shotgun and rocket launcher with ammo, and a 10-second power-up. Shown on the same page as level 1, with a level switch |
| Infinite Road | live | Drives a car down random roads that get longer, twistier, hillier and narrower (rebuilt from `unity_00_15_ml-agents_infinite_road`, 2019) |
| Parking Lot | training | Finds its spot in a procedural lot and parks in it, nose in or tail in, without bumping the parked cars (too much); plus a reckless "maniac" run (rebuilt from `unity_00_16_ml-agents_parking_lot`, 2019) |
| Biplane | web page ready | Pilots a biplane through an endless course of rings: big and straight ahead at first, then small, with turns, climbs and dives |
| Maze | ready to train | Finds its way out of a new random maze every time, with no breadcrumbs: wall rays, a compass, and its own memory of where it's been (rebuilt from `unity_00_10_ml-agents_maze_solver`, 2019) |
| Line Follower | ready to train | A two-wheeled rover follows black tape on a white floor using only a 64 x 48 grayscale camera: the first camera agent |
| Soccer Twos | ready to train | Two blue cubes against two purple cubes, one shared brain trained with MA-POCA and self-play: a rebuild of the ML-Agents SoccerTwos example as a hand-written 2.5D world, with a chip kick that lofts the ball over players' heads |
| Walker | ready to train | A 14-piece capsule mannequin on Unity physics learns to walk to a red marker at the speed it's asked for: the first exhibit that ships as a Unity web build |
| Fingerspell | ready to train | A wooden mannequin hand (25 joints) learns the ASL fingerspelling alphabet and spells whatever a visitor types: handshapes in time, J and Z traced, doubled letters bounced |
| Lightbulb | ready to train | Two agents in two rooms invent a language: the Speaker sees a secret item and blinks a light bulb three times, the Listener reads the blinks and picks the matching item from three shuffled pedestals |
| Frog | ready to train | A frog on a lily pad watches flies through an 84 x 84 grayscale camera and flicks its tongue to catch them; the tongue leaves after a short wind-up, so once the flies start moving it has to lead them |
| Cipher | brain trained (numpy) | Alice, Bob & Eve: Alice and Bob share a secret key and talk through 4 lamps over a hallway where Eve listens in. Alice is paid when Bob reads her and Eve can't, so they have to invent encryption (after Abadi & Andersen's 2016 adversarial neural cryptography) |
| Painter | ready to train | Copies a generated landscape onto a blank 9:16 canvas with a limited number of blocky strokes (rectangles, ellipses, triangles); visitors set the stroke budget, from a bold 3-stroke poster to a detailed 96. It paints in palette slots, so the finished painting can be recoloured with any palette and drawn at any size: phone wallpapers |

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

### Doom Clone, level 2
**Exhibits → Create Scene → Doom V2** builds `Assets/Scenes/DoomV2.unity` (12 areas) with everything
set; **Exhibits → Build Training Env → Doom V2** builds it for training. Behavior `DoomV2`,
`config/DoomV2.yaml`. Scripts in `Assets/Exhibits/DoomV2/`; level 1's files are untouched.

- **Levels** are 1–6 squares grown as a tree: a corridor of rooms plus dead ends, each slid along its
  parent by up to half a square, opening only into its parent and children. The exit is in the room
  with the longest walk from the start, and stays locked until every enemy is dead.
- **Chasers** run at him and hurt on contact (4 pistol shots). **Imps** keep 4.5–8 m away, strafe,
  and throw dodgeable fireballs (15 damage; 3 pistol shots).
- **Guns**, picked by the fire action itself (hold / pistol / shotgun / rocket launcher): the pistol
  never runs out (`ammo = -1`); the shotgun fires 5 pellets (one blast kills anything up close); the
  rocket launcher's splash (2.5 m) kills anything it touches, and hurts him too (up to 60). Shotgun
  and rocket ammo caps at 10: their pickups give 10, a health pack gives +30 health and +5 to each gun
  he has. Guns he hasn't got or has no ammo for are **masked** (`WriteDiscreteActionMask`).
- **Power-up** (in a dead end when there is one): 10 s of invulnerability, endless ammo and 1.5x speed.
  No self-splash while it lasts, so rockets point-blank are suddenly fine.
- **Senses**: 15 rays (distance + wall / chaser / imp / fireball / health / gun / power-up / exit),
  health, ammo, power-up time, velocity, and "next step + walking distance" toward the exit, the
  nearest enemy, the nearest gun, health pack and power-up: 165 numbers x 3 stacked frames.
- **Rewards**: as level 1 (+1 exit, +0.2 per kill, shaping toward the target, damage / death / time
  costs), plus +0.05 per pickup and -0.001 per shot.
- **Curriculum**: `OneOnOne` → `Rooms` → `Imps` → `Arsenal` → `FullGame`; the table is at the top of the
  config. If a lesson stalls, lower its `threshold`.
- `games-src/doom/test-v2.js` on the website checks the JS copy of the world (`core-v2.js`): level
  generation, random walks, the gun rules, and a scripted bot that wins every lesson (it sees
  everything, and still dies to chasers sometimes).
- **`doomv2-01`** (the brain on the website): the curriculum raced to `FullGame` by ~0.8M steps (the
  thresholds were set without counting the shaping reward, so they were easy to pass), and the reward
  levelled off at ~3.2 from ~2M; stopped at ~6M. In the JS world (500 full games, sampled like
  training) it clears 99% in ~15 s, mean reward 3.23 (TensorBoard said 3.2, so the port is faithful).
  It learned rocket safety (about 1.4 damage a game from its own splash) and fires ~25% of its rockets
  during the power-up; it still sprays the endless pistol (~30 shots a game) and grabs guns and health
  only about 30% of the time, since a kill pays the same with any gun.
- **`doomv2-02`** (on the website since): `doomv2-01` fine-tuned with `-InitFrom` and `shot_cost: 0.01`
  (a YAML setting now) for ~9M steps; flat at ~3.1–3.2 from ~5M. Over 1,000 JS full games: 99.4% cleared
  in ~13.5 s, ~14 pistol shots a game (was ~30), 3.3 shots per kill (was 6.5), guns grabbed ~44% of the
  time (was ~30%), power-up 65%, and 45% of its rockets fired during the power-up. Bolder with rockets:
  ~3 damage a game from its own splash, and 2 of its 6 deaths in 1,000 games were its own rockets. It still
  hoards ammo (8–9 of 10 left at the end): a well-aimed pistol is good enough.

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
In reckless mode the car's front is also a wedge: parked cars it hits ride up it and are launched (up and
over, carrying its speed and flipping end over end, or flung sideways and rolling if clipped off-centre),
stop being obstacles at once, and cost it 20% of its speed each, so it can plow straight through a row.
Walls still stop it. Its footprint stays the same rectangle, so a careful brain (`-InitFrom parking-08`)
still fits; the flights are only drawn (`ParkingView`), so they cost training nothing.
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

### Maze
**Exhibits → Create Scene → Maze** builds `Assets/Scenes/Maze.unity` (16 mazes in a 4 x 4 grid; Space
hops the camera between them). Behavior `Maze`, `config/Maze.yaml`. The 2019 version followed a trail of
breadcrumbs and never learned; this one gets none. 67 observations (`MazeWorld.Observe`; 64 before maze-03): 16 rays all round
(distance to the nearest wall, and whether that ray can see the goal), a compass (straight-line direction
and distance to the goal, not the way through), its memory (how often it has been in each of the 5 x 5
cells around it, log scale up to 15 visits, turned to the way it faces; the floor shows the same trail in blue), the frontier compass (maze-03 on), and the rest of its
heading and its spot in its cell. 2 discrete branches of 3 (move: stay/forward/back, turn: none/left/right),
Decision Period 5, Max Step 0: the agent keeps its own limit of 8 s + 0.6 s per cell and ends as "time's up".
`MazeWorld.cs` is plain math: a recursive-backtracker maze with 10% of dead ends knocked through
(`braid`, 25% in training) for loops, the goal at least 60% of the farthest maze distance from the start, a 0.44-cell
circle that slides along 0.12-thick walls at 3 cells/s and turns 240°/s, and grid rays.
Rewards: +1 at the goal; a hidden teacher pays +1 in total for closing the maze distance (BFS from the
goal; potential-based, so a dead end pays back exactly what it costs and it can't be farmed; the agent
never observes it); −0.5 in total for using all the time; a little per second touching a wall; −0.02 per
extra visit when it enters a cell for the 4th time or more (no laps). A clean solve
is about +1.9. One `size` parameter drives seven lessons (`Closet` 3 x 3 → `Minotaur` 12 x 12).
`sim/maze/maze_core.js` is the reference copy of the world, observations and rewards for the web exhibit;
`node sim/maze/maze_test.js` checks 300 mazes per lesson: no wall leaks, a solver that cheats with the
hidden distance wins 100% (≈ +1.90), a fair solver that only uses what the agent knows (visit memory and
compass, Trémaux-style) wins 95–100% (+1.90 on 3 x 3 down to +1.66 on 12 x 12), and random moves lose.
Tick **Autopilot** with Behavior Type *Heuristic Only* to watch the cheating solver in Unity.
**maze-01 → maze-02 (Dec 6):** maze-01 solved mazes but could get stuck lapping a loop right next to the
goal: its memory capped at 4 visits, so after four laps the loop and the way out looked the same, the
compass kept pulling it round, and with 10% braid it had rarely met loops. maze-02 has the log-scale
memory, the lap penalty and 25% braid. Same 64 observations, so it continues from maze-01:
`.\train.ps1 -RunId maze-02 -Behavior Maze -InitFrom maze-01`.

**maze-02 → maze-03 (Dec 6):** maze-02 got out of ~93% of 10 x 10 mazes on the web page, but could stop
dead in the corner of a maze it had nearly finished: everything within its 5 x 5 memory was well trodden,
the compass pulled it at a wall, and standing still was cheaper than walking into a cell it had visited
4+ times. maze-03 adds a **frontier compass** (3 more observations, 67 in all: the way to the best opening
it saw but never went through, found by a search over the cells it has visited, preferring openings
nearer the goal; (0, 0, −1) once there is nowhere new) and makes standing still cost 0.06 a second, more
than a revisit (now a flat 0.015). In `sim/maze/maze_test.js` a scripted explorer that follows the
frontier compass gets out of 99–100% of mazes up to 12 x 12 (visit counts alone: 92% at 12 x 12).
The observation size changed, so **rerun Exhibits → Create Scene → Maze** (or set Space Size to 67) and
train from scratch: `.\train.ps1 -RunId maze-03 -Behavior Maze`. The web page's `core.js` needs the same
change before it can run a maze-03 brain.


### Line Follower
**Exhibits → Create Scene → Line Follower** builds `Assets/Scenes/LineFollower.unity` (16 rovers in a
4 x 4 grid; Space hops the chase camera, Tab shows what the rover sees). Behavior `LineFollower`,
`config/LineFollower.yaml`. The first camera agent: a Camera Sensor on the rover's `Eye` (64 x 48
grayscale, 22 cm up, 12 cm ahead of the axle, pitched 50° down, 60° vertical FOV, so it sees from just
in front of its nose to about 60 cm ahead) plus 2 numbers, its own wheel speeds. 2 continuous actions
(left and right wheel, ±1 m/s, 30 cm apart: differential drive), Decision Period 2 (25 a second),
Max Step 3000 (a minute). The floor and tape are **unlit** pure white and black, so the view doesn't
depend on lighting or colour space and the web version can redraw it exactly.
**A camera agent sees nothing in a headless build: train with `-Graphics`** (and fewer copies, e.g.
`-NumEnvs 2`). `LineTrack.cs` makes a closed loop, r(θ) = R(1 + Σ aₖ sin(kθ + φₖ)), so it never
crosses itself, retried until no bend is tighter than the lesson allows; the rover starts on it facing
either way, a little off and turned. Rewards: 0.1 per metre along the line (scaled down the further
off-centre; backing up costs the full amount), a little for twitchy wheel changes, −1 for ending up
25 cm off the line, which ends the run. One `difficulty` parameter drives five lessons (`Oval` → `Pro`):
8 cm tape with gentle wobbles out to 4 cm tape with bends down to 30 cm radius.
`sim/line_follower/line_core.js` is the reference copy of the track, the rover, the camera view and
the rewards; `node sim/line_follower/line_test.js --ascii` prints a view and drives a scripted follower
that only reads the image (centre of the dark pixels per row): 0 losses at every difficulty, about
41–43 m a minute, scoring 4.2 → 3.8. Tick **Autopilot** (Heuristic Only) for a pure-pursuit follower
that reads the track instead, to check the scene.
Next steps planned: **Color Junction** (a hub of 3–4 coloured lines, only one reaches the exit; colour
camera plus memory) and a branching colour maze.

### Soccer Twos
**Exhibits → Create Scene → Soccer Twos** builds `Assets/Scenes/SoccerTwos.unity` (16 pitches in a 4 x 4
grid; Space hops the camera, which shows a scoreboard). Behavior `SoccerTwos`, `config/SoccerTwos.yaml`.
A rebuild of the ML-Agents **SoccerTwos** example, plus a chip kick: 2 v 2, every player runs the same
brain, trained with **MA-POCA** (each team is a `SimpleMultiAgentGroup` sharing the goal reward) and
**self-play** (the learning side plays snapshots of itself; the colours swap every 200k steps). Blue
players have Team Id 0, purple 1. Observations: the example's two ray sensors, 11 rays over ±60° ahead
and 3 over ±45° behind, 20 m long, 0.5 m thick, each a one-hot of 6 tags plus "hit nothing" and the
distance (112 numbers), then the ball's height and vertical speed, since the rays are flat, then a
**ball compass**: direction and distance to the ball, the ball's velocity and the player's own, all in the
player's frame (121, Stacked Vectors 3 = 363). The compass came after soccer-03: the forward rays are 12°
apart, so a far ball slips between them, and those players charged at kickoff and then danced about until
the ball came close again. The tags are relative (ball, own goal, opponent goal, wall, teammate, opponent)
instead of colours, so one brain plays either end without working out which colour it is.
Actions: the example's 3 discrete branches of 3 (forward/back, sideways, turn) plus a 4th of 2, kick
style (ground / chip). Running into the ball while moving forward kicks it: a ground kick adds 7 m/s
along the grass; a chip adds 3 m/s forward and 5.5 m/s up (apex ~1.5 m, ~9 m carry). Decision Period 5,
Max Step 0; the field ends each game.
Rewards (group): a goal for = +1, a goal against = −1, and every step of play costs both teams
`stall_penalty` / 5000 (0.5 over a full game, quiet in the last 10 steps so ELO still sees a timeout as a
draw); time up = draw (interrupted). Players can't go behind their own goal line (the net is for the
ball). The example shrinks the win with time but always takes a full 1 for a loss; that made soccer-04
timid: it wouldn't contest an opponent with the ball, and once all four parked in their own nets with
the ball by a goal, waiting out a 0–0. **Training wheels**, faded out by the curriculum: `ball_progress` (each step, the team the
ball moved toward the other goal gets that move in half-pitch lengths and the other team loses the same:
zero-sum and potential-based, so it can't be farmed; 1.0 → 0.4 at 3M → 0 at 6M) and `ball_touch`
(0.2 × it per counted touch, as in the original Soccer curriculum; a touch counts when contact begins and
someone else had the ball since, or 3 s have passed; 0.25 → 0.1 at 2M → 0 at 4M). Without them
(soccer-02), near-random players almost never scored on this pitch and self-play settled into a 0–0 truce:
every game a draw from 1.5M steps on, ELO frozen at ~1196.
`SoccerWorld.cs` is plain math, no Unity physics ("2.5D": the players stay on the grass, the ball can
fly): a 32 x 20 pitch with 2 m corner bevels and 6 m goals 2 m deep with the crossbar at 2.5 m, circle
players (0.5 m, 4 m/s forward, 3 back and sideways, ~170°/s turns, 0.9 m tall: a ball higher than that
sails over them), a 0.45 m ball with rolling and air drag, gravity and bounces, walls that are glass
boards up to 3 m, and glass above the crossbar (a ball too high for the mouth bounces back off the line).
`SoccerField` steps it once per Academy step (in `Academy.AgentPreStep`) with the actions the four chose,
so the order scripts run in doesn't matter, and draws the ball at its height with a shadow on the grass.
Watch **Self-play/ELO** in TensorBoard: mean reward sits near 0 by design. To watch a brain in
Unity, tick **Deterministic Inference** on the players: sampled actions look like dancing early on.
Runs: soccer-02 (no training wheels: a 0–0 truce), soccer-03 (training wheels, rays only: lost the
ball at range), soccer-04 (compass, `beta` 0.002: learned to play, but timid), soccer-05 (even stakes, stall penalty,
no hiding in the net; continued from soccer-04 with `config/SoccerTwosPure.yaml`, which keeps the
training wheels off: `.\train.ps1 -RunId soccer-05 -Behavior SoccerTwos -Config SoccerTwosPure -InitFrom soccer-04`;
braver, ELO ~1290, but a loose ball far from everyone could sit for 20–40 s while both sides held their
shape), soccer-06 (adds the **idle-ball tax**: once the ball has sat untouched for 3 s, both teams pay
`idle_penalty` (1.0 per 100 s) more until someone touches it; touching pays nothing, so it can't be farmed:
`.\train.ps1 -RunId soccer-06 -Behavior SoccerTwos -Config SoccerTwosPure -InitFrom soccer-05`).
`sim/soccer/soccer_core.js` is the reference copy for the web exhibit; `node sim/soccer/soccer_test.js`
checks the ray layout (own/opponent goal ahead/behind from both ends), the compass, that blue and
purple see exactly the same numbers in mirror-image spots, that nothing leaves the pitch,
fair sides, a scripted team beating random players ~197–1, and the chip: a goalie standing on the line
blocks every ground shot, a chip beats him from 3–7 m out, a chip from far out lands short, and a ball
above the bar bounces back; and the training wheels: ball progress is zero-sum and exact, can't be
farmed by carrying the ball back and forth, and dribbling can't farm touches; even stakes, the stall
penalty and its quiet end, and that players never get behind their goal line. Press Play with no brain to watch two scripted teams (one attacker who gets
behind the ball and runs through it, chipping when an opponent stands 2.5–7.5 m ahead in the lane, one
defender); tick **Keyboard** on a player to join in (W/S, Q/E, A/D, hold Shift to chip).

### Walker
**Exhibits → Create Scene → Walker** builds `Assets/Scenes/Walker.unity` (16 arenas in a 4 x 4 grid, 50 m
apart; Space hops the camera). Behavior `Walker`, `config/Walker.yaml`. A ragdoll on Unity's own physics
(PhysX), so unlike the other exhibits its world can't be copied into JavaScript: the web version is a Unity
WebGL build, **Exhibits → Build Web → Walker**.
The body (`WalkerSetup.cs`): a capsule mannequin about 1.75 m tall and 69 kg, 14 rigidbodies (hips, spine,
chest, head, thighs, shins, feet, upper arms, forearms; the hands are colliders on the forearms) on 13
ConfigurableJoints with slerp drives. Each joint's angular limits decide which axes are driven.
`WalkerBodyPart.cs` holds one piece: joint targets, strength, ground contact, reset.
37 continuous actions (a target per driven axis across its limits, plus a strength per joint), 223
observations in a level frame at the hips facing the target (centre-of-mass and goal velocity, hips and head
rotation, target position, then per piece: ground contact, velocity, spin, position from the hips, and for
jointed pieces their rotation from the parent and strength). Decision Period 5, Max Step 3000. Physics runs
at **75 Hz with 12 solver iterations**, set by `WalkerAgent` at runtime so the project's 50 Hz (which the
other exhibits' step counts assume) stays as it is.
Rewards: every physics step, matchSpeed × facing × upright, each 0..1 (so a perfect 40 s is about 3000), plus the step bonus below.
matchSpeed compares the centre of mass's velocity with the goal velocity; facing needs the head *and* the
hips to face the marker; upright is (chest up · world up)², so a 20° lean keeps 88% and 45° keeps half. Anything but a foot touching the floor ends the episode. Reaching the marker (hips
within 1.2 m) moves it 5–15 m away. The speed asked for is random per episode, `min_speed`–`max_speed`
(0.5–4 m/s), and the brain sees it as the goal velocity.
To check the body before training: Behavior Type *Heuristic Only*, Heuristic Mode **Stand** (holds the rest
pose at full strength: it should stand stiffly, then topple slowly) or **Flail** (sweeps every joint through
its limits: knees must only fold backward and elbows forward; if they're reversed, flip the X limits in
`WalkerSetup.cs` and rebuild).
**walker-01 (Dec 6)** used Unity's Walker reward, matchSpeed × head-facing only. By 13M steps it stayed
up ~26 s of 40 and reached ~3.4 markers an episode (reward ~1100), but shuffled sideways with its head
turned toward the marker and its back leaning far back: nothing rewarded the hips facing the way it went
or standing straight. Its 3M brain ran in the first Walker web build. **walker-02** adds the hips-facing
and upright terms and starts from it: `.\train.ps1 -RunId walker-02 -Behavior Walker -InitFrom walker-01`
(after **Build Training Env → Walker**).
**walker-02 → walker-03 (Dec 6):** walker-02 stood up straight and by ~20M steps stayed up ~35 s of 40,
reaching ~5 markers an episode (reward ~1240, flat from 20M), but planted its left foot and dragged itself
along by stepping with the right. Nothing asked the feet to take turns, and at the slowest speeds asked
for (0.5 m/s) dragging was quick enough. walker-03 adds a **step bonus**: when a foot lands after at least
0.15 s in the air (and, from walker-04, 25 cm further toward the marker) and it's the other foot from the
last such landing, 10 × (matchSpeed × facing × upright)
at that moment (`stepBonus`, `minAirTime` on the agent), so left-right-left pays and right-right-right or a
planted foot doesn't; stepping in place pays nothing because matchSpeed is 0. `min_speed` is up to 0.8 m/s
(the exhibit's Stroll). TensorBoard gets `Walker/Steps` (alternating steps an episode) next to
`Walker/TargetsReached`. Train after **Build Training Env → Walker**:
`.\train.ps1 -RunId walker-03 -Behavior Walker -InitFrom walker-02`.
**walker-03 → walker-04 (Dec 6):** walker-03 (from walker-02) took alternating steps, climbing to ~100 an
episode by 8M steps, but in ~33 s upright that's 3 a second: quick hitches that lifted the foot just over
0.15 s and put it down barely ahead, with the old drag underneath. A step now also has to land the foot at
least **25 cm further toward the marker** than where it lifted off (`minStride`). walker-04 trains **from
scratch**, since every earlier brain carries the drag: `.\train.ps1 -RunId walker-04 -Behavior Walker`.
**walker-04 → walker-05 (Dec 7):** walker-04 walks with real strides (30M steps: up ~30 s of 40, ~5 markers,
~71 strides an episode) and is the brain in the first web exhibit, but training only ever asked for one
speed an episode, so on the page it mostly ignored Stroll / Walk / Run, or fell over when the speed changed.
walker-05 (from walker-04) picks a new speed every 4–10 s (`speedChangeEvery`) and at each marker reached
(`newSpeedAtMarker`); TensorBoard gets `Walker/SpeedGap`, the average gap between its speed toward the marker
and the speed asked for (m/s). The exhibit's status shows its real speed against the asked one ("1.4 → 3.0
m/s"). `.\train.ps1 -RunId walker-05 -Behavior Walker -InitFrom walker-04` after **Build Training Env → Walker**.
`WalkerExhibit.cs` runs it on the web (or Play without a trainer): one arena, click or tap the floor to move
the marker, page buttons Stroll / Walk / Run (0.8 / 1.5 / 3 m/s) / Reset; it picks its own new marker
3 s after reaching one and gets up 2 s after a fall. `WalkerCamera.cs` follows from three-quarters behind.

### Fingerspell
**Exhibits → Create Scene → Fingerspell** builds `Assets/Scenes/Fingerspell.unity` (16 hands on mannequin
stands, 1.5 m apart) and `Assets/Scenes/FingerspellPoses.unity` (the pose tuner). Behavior `Fingerspell`,
`config/Fingerspell.yaml`. Fingerspelling only (letters, not full ASL signs, which need two hands, movement,
location and facial grammar), so the page should say "fingerspelling", not "sign language".
The hand (`FingerspellHand.cs`) is pure kinematics, like the Chameleon: a right hand facing the camera, elbow
fixed, 25 joints (forearm tilt/pitch/twist, wrist flex/side, thumb sweep/lift/mcp/ip, and spread/mcp/pip/dip
per finger), each heading for its target angle at up to its max speed with a little inertia. `sim/fingerspell/hand.py`
is the same math in Python; the web page's JavaScript copy must match too.
The letters live in `Assets/Exhibits/Fingerspell/Handshapes.json` (26 letters + `Rest`), shared with the website.
The first draft was made by eye from drawings (`python sim/fingerspell/render_shapes.py` draws a contact
sheet), so check them against a good ASL reference in the pose tuner scene: select PoseTuner, pick a letter,
drag the angles, **Save to Handshapes.json**. Retrain or fine-tune after changing shapes.
`FingerspellShapes.cs` turns a message into a timeline: each letter held for `hold_time`, spaces become a short
`Rest`, J and Z are traced (1.8× as long), a doubled letter gets a small bounce.
25 continuous actions (a target per joint across its limits), 270 observations (angles, speeds, then the hand's
10 keypoints and palm normal/up now, and the target's now, in 0.25 s and in 0.5 s, the target's joint angles now,
in 0.25 s and in 0.5 s, plus how settled the letter should be). Runs 01–05 had 195 (no target angles). Decision Period 2, Max Step 1500 (30 s).
Reward: 0.02 × grace × match × palm facing per step, where match is 0.2 exp(−error / 15 cm) + 0.4 exp(−error / 5 cm)
+ 0.4 exp(−error / 1 cm) of the mean keypoint error (02–04: half 5 cm, half 1 cm), with grace ramping up over each
letter's first 0.3 s; small costs for twitchy actions and for digits overlapping more than the target letter's
own (a tucked thumb in M, N, T is allowed). Curriculum: slow random letters → words at 1 s a letter → fluent
(0.75 s, with J, Z and doubles). `python sim/fingerspell/env.py` runs the same world with a perfect signer
(~26 / 23 / 20 on the three lessons; holding still in Rest ~3, flailing ~−2).
**fingerspell-01 (Dec 6)** used the 1 cm term alone and a 7× bigger twitch cost: an untrained hand ~5 cm off
earned almost nothing, so the mean reward sat near 0 for 4M steps. **fingerspell-02** starts fresh with the
coarse + fine match. 03 (from 02) reached Words; 04 (from 03) reached Fluent but forgot P and Q
and signs worse than 03 in the web test, so the website keeps 03. **fingerspell-05** starts from 03 with a wide
15 cm match term, G and H re-posed so they're no longer ~30 cm from every other letter, random letters leaning
to the hard ones (G H P Q X J Z), slow "rehearse" letters inside the word lessons, Fluent at 0.85 s and beta 5e-3. It
crashed within 0.3M steps (changing the reward under a trained brain wrecked its forearm letters) and was stopped.
**fingerspell-06** starts from scratch and also sees the target joint angles (the "textbook"), so it no longer has
to work out the angles from where the fingertips should be.
Before training, press Play in `Fingerspell.unity` with no trainer and no model: the agent's Heuristic is the
perfect signer, so you can type a message + Enter and check every letter and the timing. `FingerspellExhibit.cs`
(Play without a trainer): type + Enter to spell, ↑/↓ speed, Tab toggles the red target dots.

### Lightbulb
**Exhibits → Create Scene → Lightbulb** builds `Assets/Scenes/Lightbulb.unity` (16 areas, 4 x 4). Two behaviors,
one config: `LightbulbSpeaker` and `LightbulbListener` in `config/Lightbulb.yaml`, built and trained as
`.\train.ps1 -RunId lightbulb-01 -Behavior Lightbulb`.
Each area is two rooms split by a wall with a light bulb on top. The Speaker sees the secret item (red cube,
green ball or blue cylinder) and turns the bulb on or off once a tick for 3 ticks; three small lamps on the wall
keep the round's blinks so visitors can read the code. The Listener sees which item is on each of its three
shuffled pedestals plus the 3 blinks, and picks one. Both get +1 for a hit, 0 for a miss, so the reward is the
hit rate (chance 0.33). Nobody tells them what a blink means; the code they settle on is theirs (3 items, 8
possible blink patterns, so there's room for synonyms).
`LightbulbArea.cs` runs the round from `Academy.AgentPreStep`: one Speaker decision per tick, then one Listener
decision, no Decision Requesters, Max Step 0, one episode per round. Without a trainer it slows down to
0.6 s a tick so you can watch.
Observations: Speaker 6 (secret one-hot, tick one-hot); Listener 12 (item on each pedestal one-hot, the 3 blinks).
Actions: Speaker 1 branch of 2 (off/on); Listener 1 branch of 3 (pedestal).
Press Play with no trainer to test: both agents fall back to Autopilot heuristics that share a hand-made code
(secret + 1 in binary), so every round should go green. Untick Autopilot to play a side yourself (Speaker: hold
Space; Listener: 1/2/3). Tab hops the camera between areas; the top-left label shows the last-100 hit rate.

### Frog
**Exhibits → Create Scene → Frog** builds `Assets/Scenes/Frog.unity` (16 frogs, 4 x 4; N hops the chase camera,
Tab shows what the frog sees). Behavior `Frog`, `config/Frog.yaml`. The second camera agent: a Camera Sensor
on the frog's `Eye` (84 x 84 grayscale, 2 stacked frames so it can see motion, 60° FOV, sees
4 m) between its eyes, plus 3 numbers (head pitch, tongue out, tongue length).
Actions: 2 continuous (turn up to 200°/s, tilt up to 150°/s between −10° and +60°) and 1 branch of 2 (flick).
Decision Period 2 (25 a second), Max Step 1500 (30 s), and the run only ends on time.
**The tongue:** after an 0.08 s wind-up it shoots straight where the head pointed when it decided, at 9 m/s out
to 1 m, and comes back at 6 m/s; the head holds still till it's back. Its tip catches a fly within 9 cm at Hover, narrowing to
5.5 cm by Buzz; the fly rides the tongue home and is gulped. A full miss takes about 0.36 s.
**The flies** (`FrogPond.cs`, no physics): wander inside a zone around the frog (35 cm out to the lesson's limit,
12–85 cm up), pick a new heading every so often, stay 4–8 s, then fly away, and the next one turns up 0.3–1.2 s
later. Rewards: +1 a fly; a miss still earns up to +0.25 when the tip passes close by a fly (fading
to 0 at 30 cm), so aiming pays before it can hit; each flick costs 0 at Hover, 0.02 at Drift, 0.05 after; a
sliver for jerky head moves. (`frog-01` had a flat 0.05 a flick and no near-miss reward, and learned to stop
flicking altogether: random flicks hit about 1 in 200.)
One `difficulty` parameter drives five lessons (`Hover` → `Pro`): from one fly hanging still in front of it and in
reach, to three flies zipping at up to 1 m/s anywhere around it, some out of reach (so it must judge distance),
in front of more reeds. Everything the Eye can see (sky, water, reeds, lily pads, flies, tongue) is **unlit**,
so a JS web version can redraw it; the frog itself is lit. Grayscale is plenty: averaged, the flies are 0.08,
the darkest lookalikes (cattails, reeds) 0.24–0.26, water 0.36, lily pads 0.40, sky 0.82.
**Train with `-Graphics`** (it's a camera agent). `sim/frog/frog_core.js` is the reference copy of the frog,
tongue, flies and rewards; `node sim/frog/frog_test.js` plays each lesson with a scripted aimer that cheats
(reads the flies' positions and speeds): leading the fly it scores 20 / 18.5 / 28 / 20.5 / 16 (100% → 70% of
flicks hit), aiming where the fly is now drops to 24% hits at Buzz and 12% at Pro, and spamming the tongue at
random scores +0.3 at Hover and about −2.5 after. Tick **Autopilot** (Heuristic Only) for that aimer, to check the scene; untick it to play
(A/D turn, W/S tilt, Space flicks). TensorBoard gets `Frog/Catches`, `Frog/Flicks` and `Frog/HitRate`.

### Cipher
**Exhibits → Create Scene → Cipher** builds `Assets/Scenes/Cipher.unity` (16 areas, 4 x 4). Three behaviors, one
config: `CipherAlice`, `CipherBob` and `CipherEve` in `config/Cipher.yaml`, built and trained as
`.\train.ps1 -RunId cipher-01 -Behavior Cipher`. After Abadi & Andersen, *Learning to Protect Communications
with Adversarial Neural Cryptography* (Google Brain, 2016), shrunk from 16 bits to 4.
Each area is Alice's room, a hallway, and Bob's room, with 4 lamps on a beam over the hallway. Each round brings a
random 4-bit message and a 4-bit key. Alice sees both (on her board: white tiles the message, gold the key) and
lights the lamps. Bob sees the lamps and the key, Eve sees only the lamps, and both guess the message bit by bit
(their boards, with a green or red pip over each bit). Rewards, with b and e the bits Bob and Eve got right: Bob
b/4, Eve e/4, Alice b/4 − eve_weight × (e − 2)/2. Alice is paid for Bob reading her and loses whatever Eve reads
beyond a coin flip. The paper squared Eve's distance from chance, but `sim/cipher/cipher_sim.py` (a tabular
stand-in) found that too flat near chance: Eve sat at 57%. With the zero-sum version she sits at 50%.
With a fresh 4-bit key every round a perfect cipher exists (the one-time pad, lamps = message XOR key, or any other
code that shuffles the 16 messages differently for each key), so the question for the placard is whether they find
XOR or something stranger.
`CipherArea.cs` runs the round from `Academy.AgentPreStep`: Alice decides, then Bob and Eve together, then it's
judged. No Decision Requesters, Max Step 0, one episode per round. Without a trainer it slows down to watch.
Observations: Alice 8 (message, key); Bob 8 (lamps, key); Eve 13 (lamps, last round's lamps and message, and
whether the key is the same as last round). Actions: 4 branches of 2 each (lamps / guessed bits).
Environment parameters: `eve_weight` (a Chatter lesson at 0, then 1.0; at 0.5, `cipher-01` and `cipher-keyhold-01`
stalled in plaintext, because the first step toward encrypting cost Alice as much through Bob as it won from Eve), `key_bits` (4; fewer = a key shorter than
the message), `key_hold` (1; rounds a key is reused). Variant configs: `CipherShortKey` (2-bit key: Shannon says
something must leak), `CipherNoKey` (Eve reads whatever Bob can; keeps eve_weight 0.5, since at 1.0 Alice just goes quiet), `CipherKeyHold` (same key for 8 rounds: Eve can
learn a known-plaintext attack from last round's lamps and message). Run them with `-Config CipherShortKey` etc.;
the area's Key Bits / Key Hold Override fields set the same rules by hand for the exhibit.
TensorBoard: `Cipher/Bob Bits` and `Cipher/Eve Bits` (chance 0.5 each), `Cipher/Bob Exact` and `Cipher/Eve Exact`
(chance 1/16). Alice's reward is ~1.0 for a working cipher and ~0.5 for plaintext that Eve reads.
The honest test after training: freeze Alice and Bob and train a fresh Eve against them; under ~55% means the
cipher holds.
**The trained brain comes from [`numpy_cipher_agents`](../numpy_cipher_agents), not ML-Agents.** The PPO runs
(`cipher-01` and `cipher-keyhold-01` at eve_weight 0.5, `cipher-02` and `cipher-keyhold-02` at 1.0) never got past
plain text or silence: with rewards alone, Alice and Bob have to start using the key at the same moment, and every
half-step toward that scores worse than plain text or saying nothing. `sim/cipher/cipher_mlp.py` (small networks,
policy gradient) reproduces both stalls; even fading "training wheels" on the wire didn't get through. The paper
trained with one error signal through the lamps instead, and that's what `numpy_cipher_agents` does. Its
`cipher-01`: Bob reads 98% of bits (92% of messages), a brand-new Eve trained afterwards 53% (11% of messages; chance
is 50% and 6.25%), and the best any Eve could do knowing Alice's whole code is 55% (11%). Not the one-time pad: every
lamp depends on every message and key bit.
To watch it: drop `Assets/Exhibits/Cipher/Brains/cipher-01.json` (the finished brain) or `cipher-01-run.json` (24
snapshots from step 50 to 40,000) on a Cipher area's **Brain File**. **Brain Snapshot** picks a point in training
(-1 = finished; you can change it in Play mode, and it switches at the next round). With a brain loaded, each
agent's Autopilot runs the trained network (`CipherBrain.cs`). The camera label shows the run and step.
A held-key brain (`train.py --key-hold 8`) sets the area's key hold from the file (unless Key Hold Override is set),
and its Eve also gets last round's lamps and message and whether the key is the same, as the ML-Agents Eve did.
Press Play with no trainer to test: all three fall back to Autopilot heuristics. Alice and Bob use the one-time pad,
so Bob's pips all go green and Eve's hover around 50%. Eve's autopilot also cracks a held key from its second
round on. Untick Autopilot on any of them to play that part (1–4 toggle bits; the round waits a few extra seconds
for you). Tab hops the camera between areas; the top-left label shows Bob's and Eve's last-100 scores.

### Painter
**Exhibits → Create Scene → Painter** builds `Assets/Scenes/Painter.unity` (16 areas, 4 x 4: each shows the target on
the left and the agent's canvas on the right). Behavior `Painter`, `config/Painter.yaml`, trained headless:
`.\train.ps1 -RunId painter-03 -Behavior Painter`. No physics and no camera: the world is two 36 x 64 arrays.
**Slots, not colours.** A scene is a stack of shapes from `PainterScenes.cs`, each painted with one of 8 palette slots
(sky, glow, sun, peaks, hills, ground, leaves, dark), and the agent paints with slots too. Colours only come in when
a page draws the result, so the exhibit can recolour a finished painting with any palette, and because strokes are
shapes it can draw them at 1080 x 1920 for a wallpaper. (A "Paint it wild" variant, where the agent is handed a
palette that doesn't match and has to choose stand-ins by lightness, is an idea for later.)
**Observations:** `PainterSensorComponent`, a 17 x 64 x 36 picture written straight from the arrays (8 one-hot channels
for the target's slots, 8 for the canvas's, 1 for "still wrong"; row 0 at the top), read by the ResNet encoder, plus
804 numbers: strokes left / budget, strokes left / 96, budget / 96, complexity, and the "still needed" profiles (per
slot, per row then per column, the share of pixels where the target has that slot and the canvas doesn't yet;
they line up one-to-one with the row and column picks). `painter-02` (picture only, "simple" CNN) passed Blocks
and levelled off at 0.67 on Glow, exactly the sky-and-ground-only score: the CNN shrinks the picture to ~6 x 3,
too coarse to place a thin glow band or a small sun. **Actions:** 6 discrete branches: shape (3: rectangle, ellipse,
upward triangle), slot (8), and the box on a 2-pixel grid: two columns (18 each) and two rows (32 each), in any order,
at least one cell. The slot branch is masked to slots some pixel still needs, so a finished paint is put away.
A pixel is painted when its centre is inside the shape. (`painter-01` had continuous box edges and no mask, and
stuck at 0.52 on Blocks, exactly the score for painting everything sky: its box outputs ran off past the clip,
so every stroke covered the whole canvas and any other slot wiped out the sky.)
**Reward:** the change in score after each stroke. Half of each picture's worth is spread over its pixels and half over
the slots it uses, so a small sun or a tree counts as much as the sky's share. A perfect painting totals 1.0;
painting over a right pixel with a wrong one costs it back. The episode ends when the budget's spent.
**The stroke budget** is a slider for visitors: few strokes give a bold poster of the big shapes, lots give the
trees and houses. So training samples it every painting (0.35x to 2x the lesson's typical budget, even in log
space, clamped to 3..96), and the agent sees both how many strokes it has left and what fraction. Budget
Override on the agent fixes it by hand; in Play, Up / Down doubles or halves it from the next painting.
No Decision Requester: the agent asks for a decision every physics step while a trainer is connected, and slows to a
stroke every 0.15 s (holding the finished painting 2 s) when it isn't.
One `complexity` parameter drives five lessons, `Blocks` (sky and ground, maybe a sun, 8 strokes) → `Glow` (+ horizon
band, sun, clouds, 18) → `Peaks` (+ mountains, 28) → `Hills` (+ hills and a lake, 38) → `Village` (+ trees and houses,
48). `sim/painter/painter_core.py` is the reference copy of the generator, brush and reward;
`python sim/painter/painter_test.py 15 sheet.png` scores each lesson with sampled budgets, sweeps the budget on
Village scenes and writes a contact sheet (target, then greedy's painting at 3 / 6 / 12 / 24 / 48 / 96 strokes).
On the grid, a greedy painter that tries 300 strokes a turn and keeps the best scores 0.996 / 0.974 / 0.974 /
0.969 / 0.937 across the lessons; random scribbles 0.22 / 0.18 / 0.16 / 0.14 / 0.11; sky only 0.54 / 0.36 / 0.34 /
0.32 / 0.27. On Village, greedy goes 0.60 / 0.75 / 0.85 / 0.90 / 0.94 / 0.97 across the sweep.
Press Play with no trainer to test: **Autopilot** replays the generator's strokes snapped to the grid, so every
canvas should end up a close, blocky match of its target. Untick it for random scribbles. P picks a new palette. TensorBoard gets `Painter/Score`, `Painter/Match`,
`Painter/Wasted Strokes` and `Painter/Budget`.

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
.\train.ps1 -RunId doomv2-01 -Behavior DoomV2                          # level 2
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
python games-src/doom/build.py ../unity_ml-agents_exhibits/results/doom-02/Doom.onnx ../unity_ml-agents_exhibits/results/doomv2-02/DoomV2.onnx public/games/doom/index.html
python games-src/road/build.py ../unity_ml-agents_exhibits/unity_ml-agents_exhibits/Assets/Exhibits/InfiniteRoad/Models/InfiniteRoad.onnx public/games/road/index.html
node games-src/road/test.js public/games/road/index.html
```

**If you change `CubeGuyWorld.cs`, `DoomWorld.cs`, `DoomV2World.cs` (→ `games-src/doom/src/core-v2.js`), `RoadBuilder.cs` or `CarAgent.cs`, change the JavaScript copy to match**
(`games-src/cubeguy/src/template.html`, `games-src/doom/src/core.js`, `games-src/road/src/core.js`), or the brain will be playing a
slightly different game from the one it learned.

The pages are 140–400 KB. The Chameleon is drawn from its `.glb` mesh; Cube Guy and the Doom Clone
draw their worlds with plain WebGL and Canvas.

### Unity web builds (WebGL 2)

For an exhibit that can't be copied into JavaScript (physics ragdolls like the Walker, camera agents),
**Exhibits → Build Web → \<exhibit\>** builds a Unity WebGL 2 player with the museum page template in
`Assets/WebGLTemplates/Museum`. It needs the **Web Build Support** module. Builds go to
`Builds/Web/<id>/` (git-ignored); try one with

```
py -m http.server 8000 -d Builds\Web\web-smoke-test
```

and open http://localhost:8000. Brotli with the decompression fallback means any static server (and
Vercel) works with no special headers.

**Start with Build Web → Smoke Test**: it makes `Assets/Scenes/WebSmokeTest.unity` (a pile of PhysX
bodies and a chain of capsules on ConfigurableJoints with slerp drives, no ML-Agents) and builds it, so
the toolchain is proven on its own. Then **Build Web → Chameleon** adds ML-Agents inference.

Each exhibit's page (hint, buttons, which GameObject they `SendMessage` to) is a `PageConfig` in
`Editor/WebBuilds.cs`, written into the built `index.html` between `/*EXHIBIT*/` and `/*END*/`.
Exhibits report status to the page through `Plugins/WebGL/ExhibitBridge.jslib`.

Why earlier web builds failed on Unity 6.6 (`undefined symbol: _emval_take_value`): the Inference
Engine depends on App UI (`com.unity.dt.app-ui` 2.3.3), which ships a native web library,
`libAppUITextMateLib.a`, with no define gate, so it was linked into every web build even with
`APP_UI_EDITOR_ONLY` set. It was compiled with an older Emscripten and calls an embind function this
toolchain no longer has, so `-lembind` couldn't help. `Editor/WebBuildFixes.cs` now leaves it out of
builds (`PluginImporter.SetIncludeInBuildDelegate`, since the package cache is read-only) and
`Plugins/WebGL/AppUITextMateStub.jslib` supplies empty versions of its 30 functions. Nothing calls
them. If App UI fixes the library, delete both.

The first web builds ran (physics, page bridge, even the Walker's brain) but drew only the background:
every object went into the shadow map, then the main colour pass never ran. Unity's log
(`unity_ml-agents_exhibits/Logs/Editor.log`) shows why: Lit's **ForwardLit** pass had **0** variants left
"after scriptable stripping" in every web build made right after a Windows build, and 8 in one made right
after another web build. URP's `ShaderBuildPreprocessor` decides what to keep from the editor's *active*
platform (`EditorUserBuildSettings.activeBuildTarget`), not the one being built, so building for the web
while Windows was active stripped it with Windows' rules. Both build menus now switch the active platform
first (WebBuilds to Web, TrainingBuilds back to Windows); the first switch each way reimports textures
for a few minutes. Web builds also turn on **Strict Shader Variant Matching**, so a genuinely missing
variant shows magenta and is named in the browser console. To check a build, search the Editor log for
`Compiling shader "Universal Render Pipeline/Lit"`: ForwardLit should keep more than 0.
(PC_Renderer was also switched from Forward+ to Forward along the way; every exhibit has one light, so
it changes nothing either way.)

Engine code stripping also removes native components that no scene in the build uses, so colliders
made only at runtime vanished ("class 'CapsuleCollider' doesn't exist!"). `link.xml` keeps the
colliders and ConfigurableJoint.

Other settings the build applies: WebGL 2 only (no WebGPU), data caching off (with the decompression
fallback on it breaks loading in some Unity 6 versions), and **Medium** managed stripping plus
`Assets/Exhibits/link.xml` (keeps ML-Agents and the Inference Engine whole). The first Chameleon build
used Minimal stripping and came out around 20 MB, 13.6 MB of it IL2CPP metadata for libraries
nothing used. Burst writes the web build's compiled jobs to `unity_ml-agents_exhibits/Data/`
(git-ignored).
