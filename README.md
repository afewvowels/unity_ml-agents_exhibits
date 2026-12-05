# unity_ml-agents_exhibits

Small Unity ML-Agents experiments, trained at home and shown as interactive exhibits in the
AI Playground on [keithbsmith.com](https://keithbsmith.com/galleries/ai-playground).

| Exhibit | Status | Idea |
|---|---|---|
| Chameleon | live | Seven body parts start out different colours and nudge their RGB until the whole animal matches a swatch, then hold still |
| Cube Guy | live | A green cube drives, turns and strafes to push a ball into a goal on a 4 x 4 grid (rebuilt from `unity_00_07_ml-agents_warehouse`, 2019) |
| Doom Clone | live | Clears 1–3 procedural rooms of enemies, then walks out through an exit that stays locked until the last one falls (rebuilt from `unity_00_11_ml-agents_doom_clone`, 2019) |
| Infinite Road | live | Drives a car down random roads that get longer, twistier, hillier and narrower (rebuilt from `unity_00_15_ml-agents_infinite_road`, 2019) |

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
