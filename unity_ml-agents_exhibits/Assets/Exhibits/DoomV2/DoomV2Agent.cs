using UnityEngine;
using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Policies;
using Unity.MLAgents.Sensors;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// Doom Clone, level 2: clear every enemy (chasers and fireball-throwing imps), then get to the exit.
/// Three guns (pistol, shotgun, rocket launcher) with ammo, health packs that also give ammo, and a
/// 10 second power-up. The world is DoomV2World (hand-written, no Unity physics); DoomV2View draws it.
/// Level 1 (DoomAgent / DoomWorld) is untouched.
///
/// Exhibits > Create Scene > Doom V2 builds the scene with everything below already set.
/// Behavior Parameters:
///   Behavior Name: DoomV2
///   Vector Observation > Space Size: 165, Stacked Vectors: 3
///   Actions > Discrete Branches: 4, sized 3, 3, 3, 4:
///     0 move (none / forward / back), 1 turn (none / left / right),
///     2 strafe (none / left / right), 3 fire (hold / pistol / shotgun / rocket launcher)
///   Guns he doesn't have or is out of ammo for are masked off (WriteDiscreteActionMask).
/// Decision Requester: Decision Period 5, Take Actions Between Decisions ticked.
/// Max Step: 6000 (two minutes).
/// Heuristic: W/S move, A/D turn, Q/E strafe, Space pistol, F shotgun, R rocket launcher.
///
/// Curriculum (config/DoomV2.yaml) sets: min_squares, max_squares, branching, chasers, imps,
/// health, shotguns, rockets, powerups, enemy_speed, stagger, and shot_cost (so the cost of a
/// shot can be tuned from the YAML without rebuilding).
/// Without a trainer it plays the full game.
/// </summary>
public class DoomV2Agent : Agent
{
    public DoomV2View view;

    [Header("Rewards")]
    public float exitReward = 1f;
    [Tooltip("Per unit of walking distance closer to the current target: the nearest enemy, then the exit.")]
    public float progressReward = 0.03f;
    [Tooltip("Per enemy killed.")]
    public float killReward = 0.2f;
    [Tooltip("Per pickup of any kind (a gun, health, the power-up).")]
    public float pickupReward = 0.05f;
    [Tooltip("Per shot fired, any gun: a nudge against spraying, which makes one-shot guns the cheap way to kill. " +
             "The YAML's shot_cost overrides this while training.")]
    public float shotCost = 0.001f;
    [Tooltip("Per point of damage taken (enemies and his own rockets alike).")]
    public float damagePenalty = 0.005f;
    public float deathPenalty = 1f;

    public DoomV2World World { get; } = new DoomV2World();
    public int Exits { get; private set; }
    public int Deaths { get; private set; }

    readonly float[] obs = new float[DoomV2World.ObservationSize];
    System.Random rng;
    float lastPath, enemySpeed = 1f, shotCostNow;
    DoomV2World.Enemy chasing;    // the enemy the shaping is currently measuring toward (null = the exit)
    bool wasOpen;

    public override void Initialize()
    {
        rng = new System.Random(UnityEngine.Random.Range(0, int.MaxValue) ^ System.Environment.TickCount);
        if (!view) view = GetComponentInParent<DoomV2View>();
        var bp = GetComponent<BehaviorParameters>();
        if (bp)
        {
            if (bp.BrainParameters.VectorObservationSize != DoomV2World.ObservationSize)
                Debug.LogError($"[DoomV2] Vector Observation Space Size should be {DoomV2World.ObservationSize}.", this);
            var b = bp.BrainParameters.ActionSpec.BranchSizes;
            if (b == null || b.Length != 4 || b[0] != 3 || b[1] != 3 || b[2] != 3 || b[3] != 4)
                Debug.LogError("[DoomV2] Discrete Branches should be 4, sized 3, 3, 3, 4 (move, turn, strafe, fire).", this);
        }
        if (MaxStep <= 0) Debug.LogWarning("[DoomV2] Set Max Step to about 6000.", this);
    }

    public override void OnEpisodeBegin()
    {
        var p = Academy.Instance.EnvironmentParameters;
        var full = DoomV2World.FullGame;
        int I(string key, int fallback) => Mathf.RoundToInt(p.GetWithDefault(key, fallback));
        var level = new DoomV2World.Level
        {
            minSquares = I("min_squares", full.minSquares),
            maxSquares = I("max_squares", full.maxSquares),
            branching = p.GetWithDefault("branching", full.branching),
            chasers = I("chasers", full.chasers),
            imps = I("imps", full.imps),
            health = I("health", full.health),
            shotguns = I("shotguns", full.shotguns),
            rockets = I("rockets", full.rockets),
            powerups = I("powerups", full.powerups),
            stagger = p.GetWithDefault("stagger", full.stagger),
        };
        enemySpeed = p.GetWithDefault("enemy_speed", 1f);
        shotCostNow = p.GetWithDefault("shot_cost", shotCost);

        World.Generate(rng, level);
        wasOpen = World.ExitOpen;
        lastPath = TargetDistance(out chasing);
        if (view) view.Rebuild(World);
    }

    public override void CollectObservations(VectorSensor sensor)
    {
        World.Observe(obs);
        foreach (var v in obs) sensor.AddObservation(v);
    }

    public override void WriteDiscreteActionMask(IDiscreteActionMask actionMask)
    {
        // Only the guns he has, with ammo (or the power-up's endless ammo)
        actionMask.SetActionEnabled(3, 2, World.CanFire(2));
        actionMask.SetActionEnabled(3, 3, World.CanFire(3));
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
        AddReward(pickupReward * World.pickedUp);
        if (World.fired >= 0) AddReward(-shotCostNow);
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
    float TargetDistance(out DoomV2World.Enemy enemy)
    {
        enemy = World.NearestEnemy(out float walk);
        return enemy != null ? walk : World.PathBetween(World.agentPos, World.exit);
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
        if (kb.spaceKey.isPressed) a[3] = 1; else if (kb.fKey.isPressed) a[3] = 2; else if (kb.rKey.isPressed) a[3] = 3;
#else
        if (Input.GetKey(KeyCode.W)) a[0] = 1; else if (Input.GetKey(KeyCode.S)) a[0] = 2;
        if (Input.GetKey(KeyCode.A)) a[1] = 1; else if (Input.GetKey(KeyCode.D)) a[1] = 2;
        if (Input.GetKey(KeyCode.Q)) a[2] = 1; else if (Input.GetKey(KeyCode.E)) a[2] = 2;
        if (Input.GetKey(KeyCode.Space)) a[3] = 1; else if (Input.GetKey(KeyCode.F)) a[3] = 2; else if (Input.GetKey(KeyCode.R)) a[3] = 3;
#endif
    }
}
