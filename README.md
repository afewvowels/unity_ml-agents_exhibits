# unity_ml-agents_exhibits

Small Unity ML-Agents experiments, trained at home and shown as interactive exhibits on [keithbsmith.com](https://keithbsmith.com).

| Exhibit | Status | Idea |
|---|---|---|
| Chameleon | in progress | Press "Randomize" and the agent shifts its color to match the target |
| Cube Guy | planned | Little green cube pushes a ball into a goal on a randomized grid (rebuilt from `unity_00_07_ml-agents_warehouse`, 2019) |

## Layout

```
config/          training configs (one YAML per behavior)
unity_ml-agents_exhibits/   the Unity project (Unity 6)
  Assets/Exhibits/<Name>/   scripts, scenes, prefabs and trained .onnx per exhibit
results/         training output (git-ignored)
```

## Setup

1. **Unity:** install Unity 6 through Unity Hub and open the `unity_ml-agents_exhibits/`
   folder (Universal 3D template).
2. **ML-Agents package:** Window → Package Manager → `+` → *Install package by name…* → `com.unity.ml-agents`.
3. **Python trainer:** create a virtual environment in the repo root with the Python version the
   ML-Agents install docs ask for, then `pip install mlagents`.

## Training (headless, recommended)

1. In Unity: **Exhibits → Build Training Env → Chameleon** (agents' Behavior Type on *Default*).
   This builds `Builds/Chameleon/Chameleon.exe` (git-ignored).
2. From the repo root in PowerShell:

```
.\train.ps1 -RunId chameleon-04 -InitFrom chameleon-03   # new run starting from an old brain
.\train.ps1 -RunId chameleon-04 -Resume                  # continue a run
.\train.ps1 -RunId chameleon-04 -NumEnvs 6 -Graphics     # more copies, with windows
```

Rebuild the env after changing scripts or the scene.

## Putting an exhibit on keithbsmith.com

Exhibits share the training scene. An empty GameObject with the exhibit controller (`ChameleonExhibit`)
does nothing while a trainer is connected. Without one (Play in the editor, or the web build) it hides the
other training copies, moves the camera to an `ExhibitCameraPoint`, and runs the featured agent on the CPU
with deterministic actions. The web page calls it through `SendMessage`.

1. Unity Hub → Installs → ⚙ → Add modules → **Web Build Support** (once).
2. **Exhibits → Build Web → Chameleon** builds into `../nextjs_keithbsmithcom/public/games/chameleon/`
   using the page template in `Assets/WebGLTemplates/Museum`.
3. In the website repo: `npm run dev`, check `/galleries/ai-playground#chameleon`, then commit and push.

## Training (in the editor)

```
mlagents-learn config/Chameleon.yaml --run-id=chameleon-01
```

Press Play in the editor when it says it's listening. Watch progress with
`tensorboard --logdir results`. When it's done, copy `results/chameleon-01/Chameleon.onnx` into the
exhibit's folder in `Assets/` and set it as the agent's Model with Behavior Type *Inference Only*.
