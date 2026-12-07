using UnityEngine;
using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Policies;
using Unity.MLAgents.Sensors;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// Maze: finds its way out of a new random maze every episode, with no breadcrumbs.
/// The world is MazeWorld (plain math), drawn by MazeArea. sim/maze/maze_core.js is the reference copy.
///
/// What it knows (67 observations, see MazeWorld.Observe):
///   16 rays all round: distance to the nearest wall, and whether that ray can see the goal (32)
///   a compass: straight-line direction and distance to the goal, not the way through (3)
///   its memory: how often it has been in each of the 5 x 5 cells around it, log scale up to 15 visits (25)
///   the rest of its heading and its spot inside its cell (4)
///   a frontier compass: the way to the best opening it saw but hasn't been through, from its own memory (3)
/// It never sees the solution. While training, a hidden teacher pays it for getting closer by maze
/// distance (potential-based shaping: going into a dead end pays exactly what coming back costs).
///
/// Actions: 2 discrete branches of 3: move (stay, forward, back), turn (none, left, right).
/// Behavior Parameters: Behavior Name Maze, Space Size 67, Stacked Vectors 1, Discrete Branches 2 (3, 3).
/// Decision Requester: Decision Period 5, Take Actions Between Decisions ticked.
/// Max Step: 0. The agent keeps its own time limit (8 s + 0.6 s per cell), which ends as "time's up".
///
/// Heuristic: W/S or Up/Down move, A/D or Left/Right turn. Tick Autopilot to watch a scripted solver
/// that cheats with the hidden distance (it checks the scene works, it isn't the agent).
///
/// Curriculum (config/Maze.yaml) sets: size (cells per side), braid, shaping.
/// Exhibits > Create Scene > Maze builds the whole scene and prefab.
/// </summary>
public class MazeAgent : Agent
{
    public MazeArea area;

    [Header("Episode (used without a trainer; the curriculum overrides them)")]
    [Range(2, 16)] public int defaultSize = 8;
    [Range(0f, 1f)] public float defaultBraid = 0.25f;
    [Tooltip("Turn off to make it solve without the compass (retrain if you change this).")]
    public bool useCompass = true;

    [Header("Rewards")]
    public float goalReward = 1f;
    [Tooltip("Total paid for closing the whole maze distance from start to goal (hidden teacher).")]
    public float defaultShaping = 1f;
    [Tooltip("Total cost of using the whole time limit.")]
    public float timePenalty = 0.5f;
    [Tooltip("Per second touching a wall.")]
    public float contactPenalty = 0.05f;
    [Tooltip("Entering a cell for the 4th time or more. Flat, so moving on is never dearer than standing still. " +
             "Exploring and backing out of a dead end needs at most 2-3 visits; anything past that is running laps.")]
    public float revisitPenalty = 0.015f;
    [Tooltip("Per second with no forward or back (turning on the spot counts). More than a revisit, so sulking never pays.")]
    public float stillPenalty = 0.06f;

    [Header("Heuristic")]
    public bool autopilot = false;

    [Header("Look")]
    [Tooltip("Metres the body floats above the floor.")]
    public float bodyHeight = 0f;

    readonly float[] obs = new float[MazeWorld.ObsSize];
    float shaping, startD, prevD, time;
    int size;

    public MazeWorld World => area.World;
    public int Wins { get; private set; }
    public int Timeouts { get; private set; }

    public override void Initialize()
    {
        if (!area) area = GetComponentInParent<MazeArea>();
        if (!area) Debug.LogError("[Maze] Put the agent under a MazeArea (or assign Area).", this);
        var bp = GetComponent<BehaviorParameters>();
        if (bp)
        {
            if (bp.BrainParameters.VectorObservationSize != MazeWorld.ObsSize)
                Debug.LogError($"[Maze] Vector Observation Space Size should be {MazeWorld.ObsSize}.", this);
            var spec = bp.BrainParameters.ActionSpec;
            if (spec.NumContinuousActions != 0 || spec.BranchSizes == null || spec.BranchSizes.Length != 2 ||
                spec.BranchSizes[0] != 3 || spec.BranchSizes[1] != 3)
                Debug.LogError("[Maze] Actions should be 2 discrete branches of 3 (move, turn) and no continuous.", this);
        }
    }

    public override void OnEpisodeBegin()
    {
        var p = Academy.Instance.EnvironmentParameters;
        size = Mathf.RoundToInt(p.GetWithDefault("size", defaultSize));
        float braid = p.GetWithDefault("braid", defaultBraid);
        shaping = p.GetWithDefault("shaping", defaultShaping);

        area.NewMaze(size, braid);
        // face a random compass point, a little off
        World.Place(Mathf.Floor(World.Rand() * 4f) * Mathf.PI / 2f + (World.Rand() - 0.5f) * 0.6f);
        startD = Mathf.Max(1, World.Dist[World.Cell]);
        prevD = World.Dist[World.Cell];
        time = 0f;
        area.MarkVisit(World.Cell);
        ApplyTransform();
    }

    public override void CollectObservations(VectorSensor sensor)
    {
        World.Observe(obs, useCompass);
        for (int i = 0; i < obs.Length; i++) sensor.AddObservation(obs[i]);
    }

    public override void OnActionReceived(ActionBuffers actions)
    {
        var d = actions.DiscreteActions;
        float dt = Time.fixedDeltaTime;
        bool touching = World.Step(d[0], d[1], dt);
        time += dt;
        float limit = World.TimeLimit;

        AddReward(-timePenalty * dt / limit);
        if (touching) AddReward(-contactPenalty * dt);
        if (d[0] == 0) AddReward(-stillPenalty * dt);

        // Hidden teacher: closer by maze distance pays, farther costs the same.
        float dist = World.Dist[World.Cell];
        AddReward(shaping * (prevD - dist) / startD);
        prevD = dist;

        if (World.Entered)
        {
            area.MarkVisit(World.Cell);
            if (World.Visits[World.Cell] >= 4) AddReward(-revisitPenalty);
        }
        ApplyTransform();

        if (World.AtGoal())
        {
            Wins++;
            AddReward(goalReward);
            var stats = Academy.Instance.StatsRecorder;
            stats.Add("Maze/Solved", 1f);
            stats.Add("Maze/Seconds per cell", time / startD);
            EndEpisode();
        }
        else if (time >= limit)
        {
            Timeouts++;
            Academy.Instance.StatsRecorder.Add("Maze/Solved", 0f);
            EpisodeInterrupted(); // time's up, not a failure state
        }
    }

    public override void Heuristic(in ActionBuffers actionsOut)
    {
        var a = actionsOut.DiscreteActions;
        if (autopilot)
        {
            World.Autopilot(out int m, out int t);
            a[0] = m; a[1] = t;
            return;
        }
        int move = 0, turn = 0;
#if ENABLE_INPUT_SYSTEM
        var k = Keyboard.current;
        if (k != null)
        {
            if (k.wKey.isPressed || k.upArrowKey.isPressed) move = 1;
            else if (k.sKey.isPressed || k.downArrowKey.isPressed) move = 2;
            if (k.aKey.isPressed || k.leftArrowKey.isPressed) turn = 1;
            else if (k.dKey.isPressed || k.rightArrowKey.isPressed) turn = 2;
        }
#else
        float v = Input.GetAxisRaw("Vertical"), h = Input.GetAxisRaw("Horizontal");
        move = v > 0.1f ? 1 : v < -0.1f ? 2 : 0;
        turn = h < -0.1f ? 1 : h > 0.1f ? 2 : 0;
#endif
        a[0] = move;
        a[1] = turn;
    }

    void ApplyTransform()
    {
        transform.localPosition = area.ToLocal(World.X, World.Y) + Vector3.up * bodyHeight;
        transform.localRotation = Quaternion.Euler(0f, World.H * Mathf.Rad2Deg, 0f);
    }
}
