using UnityEngine;
using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Policies;
using Unity.MLAgents.Sensors;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// The doom clone agent: clear every enemy, then get to the exit (it's locked until then).
/// The world is DoomWorld (hand-written, no Unity physics); DoomView draws it.
///
/// Put this and a DoomView on the area's root object (DoomArea).
/// Behavior Parameters:
///   Behavior Name: Doom
///   Vector Observation > Space Size: 90, Stacked Vectors: 3 (so he can tell which way enemies move)
///   Actions > Discrete Branches: 4, all Size 3 except the last:
///     0 move (none / forward / back), 1 turn (none / left / right),
///     2 strafe (none / left / right), 3 fire (no / yes) -> Size 2
/// Decision Requester: Decision Period 5, Take Actions Between Decisions ticked.
/// Max Step: 3000 (a minute).
/// Heuristic: W/S move, A/D turn, Q/E strafe, Space fire.
///
/// Curriculum (config/Doom.yaml) sets: squares, enemies, enemy_speed, pickups, stagger.
/// Without a trainer it plays the full game: 3 squares, 3 enemies.
/// </summary>
public class DoomAgent : Agent
{
    public DoomView view;

    [Header("Rewards")]
    public float exitReward = 1f;
    [Tooltip("Per unit of walking distance closer to the current target: the nearest enemy, then the exit.")]
    public float progressReward = 0.03f;
    [Tooltip("Per enemy killed.")]
    public float killReward = 0.2f;
    [Tooltip("Per point of damage taken.")]
    public float damagePenalty = 0.005f;
    public float deathPenalty = 1f;

    [Header("Without a trainer (testing, exhibit)")]
    public int defaultSquares = 3;
    public int defaultEnemies = 3;
    public int defaultPickups = 1;

    public DoomWorld World { get; } = new DoomWorld();
    public int Exits { get; private set; }
    public int Deaths { get; private set; }

    readonly float[] obs = new float[DoomWorld.ObservationSize];
    System.Random rng;
    float lastPath, enemySpeed = 1f;
    DoomWorld.Enemy chasing;      // the enemy the shaping is currently measuring toward (null = the exit)
    bool wasOpen;

    public override void Initialize()
    {
        rng = new System.Random(UnityEngine.Random.Range(0, int.MaxValue) ^ System.Environment.TickCount);
        if (!view) view = GetComponent<DoomView>();
        var bp = GetComponent<BehaviorParameters>();
        if (bp)
        {
            if (bp.BrainParameters.VectorObservationSize != DoomWorld.ObservationSize)
                Debug.LogError($"[Doom] Vector Observation Space Size should be {DoomWorld.ObservationSize}.", this);
            var b = bp.BrainParameters.ActionSpec.BranchSizes;
            if (b == null || b.Length != 4 || b[0] != 3 || b[1] != 3 || b[2] != 3 || b[3] != 2)
                Debug.LogError("[Doom] Discrete Branches should be 4, sized 3, 3, 3, 2 (move, turn, strafe, fire).", this);
        }
        if (MaxStep <= 0) Debug.LogWarning("[Doom] Set Max Step to about 3000.", this);
    }

    public override void OnEpisodeBegin()
    {
        var p = Academy.Instance.EnvironmentParameters;
        int squares = Mathf.RoundToInt(p.GetWithDefault("squares", defaultSquares));
        int enemies = Mathf.RoundToInt(p.GetWithDefault("enemies", defaultEnemies));
        int pickups = Mathf.RoundToInt(p.GetWithDefault("pickups", defaultPickups));
        float stagger = p.GetWithDefault("stagger", 1f);
        enemySpeed = p.GetWithDefault("enemy_speed", 1f);

        World.Generate(rng, squares, enemies, pickups, stagger);
        wasOpen = World.ExitOpen;
        lastPath = TargetDistance(out chasing);
        if (view) view.Rebuild(World);
    }

    public override void CollectObservations(VectorSensor sensor)
    {
        World.Observe(obs);
        foreach (var v in obs) sensor.AddObservation(v);
    }

    public override void OnActionReceived(ActionBuffers actions)
    {
        var a = actions.DiscreteActions;
        if (a.Length < 4) return;
        World.Step(a[0], a[1], a[2], a[3], enemySpeed);

        // Shaping toward the current target. When the target changes (a kill, a new nearest enemy,
        // the door unlocking) the measurement restarts, so switching targets is never a free reward.
        float path = TargetDistance(out var target);
        if (target == chasing && World.ExitOpen == wasOpen) AddReward(progressReward * (lastPath - path));
        chasing = target; wasOpen = World.ExitOpen;
        lastPath = path;
        AddReward(killReward * World.kills);
        AddReward(-damagePenalty * World.damageTaken);
        if (MaxStep > 0) AddReward(-1f / MaxStep);

        if (view) view.Sync(World);

        if (World.reachedExit)
        {
            Exits++;
            AddReward(exitReward);
            EndEpisode();
        }
        else if (World.died)
        {
            Deaths++;
            AddReward(-deathPenalty);
            EndEpisode();
        }
    }

    /// <summary>Walking distance to the nearest enemy while any are alive, then to the exit.</summary>
    float TargetDistance(out DoomWorld.Enemy enemy)
    {
        enemy = World.NearestEnemy(out float walk);
        return enemy != null ? walk : World.PathDistance(World.agentPos);
    }

    public override void Heuristic(in ActionBuffers actionsOut)
    {
        var a = actionsOut.DiscreteActions;
        for (int i = 0; i < a.Length; i++) a[i] = 0;
        if (a.Length < 4) return;
#if ENABLE_INPUT_SYSTEM
        var kb = Keyboard.current;
        if (kb == null) return;
        if (kb.wKey.isPressed || kb.upArrowKey.isPressed) a[0] = 1; else if (kb.sKey.isPressed || kb.downArrowKey.isPressed) a[0] = 2;
        if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) a[1] = 1; else if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) a[1] = 2;
        if (kb.qKey.isPressed) a[2] = 1; else if (kb.eKey.isPressed) a[2] = 2;
        if (kb.spaceKey.isPressed) a[3] = 1;
#else
        if (Input.GetKey(KeyCode.W)) a[0] = 1; else if (Input.GetKey(KeyCode.S)) a[0] = 2;
        if (Input.GetKey(KeyCode.A)) a[1] = 1; else if (Input.GetKey(KeyCode.D)) a[1] = 2;
        if (Input.GetKey(KeyCode.Q)) a[2] = 1; else if (Input.GetKey(KeyCode.E)) a[2] = 2;
        if (Input.GetKey(KeyCode.Space)) a[3] = 1;
#endif
    }
}
