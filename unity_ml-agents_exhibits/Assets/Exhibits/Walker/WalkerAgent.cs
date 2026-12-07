using UnityEngine;
using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Policies;
using Unity.MLAgents.Sensors;

/// <summary>
/// Walker: a 14-piece capsule ragdoll on Unity physics (PhysX) that learns to walk to a target at the
/// speed it's asked for. Unlike the other exhibits, the physics can't be copied into JavaScript, so the
/// web version is a Unity WebGL build (Exhibits > Build Web > Walker).
///
/// Pieces (order of observations and actions): hips, spine, chest, head, thigh/shin/foot L, thigh/shin/foot R,
/// upper arm/forearm L, upper arm/forearm R (the hands are colliders on the forearms).
///
/// Actions (continuous, 37): for each jointed piece, one target per driven axis (-1..1 across the joint's
/// limits) and then its strength. spine 3+1, chest 3+1, head 2+1, thigh 2+1, shin 1+1, foot 2+1,
/// upper arm 2+1, forearm 1+1.
/// Observations (223), measured in a frame at the hips that faces the target (level, yaw only):
///   centre-of-mass velocity (3), goal velocity (3), the gap between them (1), hips and head rotation (4+4),
///   target position (3); then per piece: on the ground (1), velocity (3), spin (3), position from the hips (3),
///   and for the 13 jointed pieces their rotation from their parent (4) and strength (1).
///
/// Reward every physics step: matchSpeed × facing × upright, each 0..1.
///   matchSpeed = (1 − (|v − v_goal| / speed)²)²
///   facing     = head facing × hips facing, each (forward · target direction + 1) / 2 (hips flattened).
///                walker-01 was rewarded for the head alone, and learned to shuffle sideways with its
///                head turned round (neck and spine twist give it ~80°).
///   upright    = (chest up · world up, clamped 0..1) ^ uprightPower. walker-01 had no posture term and
///                walked leaning far back, which is stable and was free.
/// Plus a step bonus: when a foot lands after at least minAirTime in the air, at least minStride further
/// toward the target than where it lifted off, and it's the other foot from the last such landing,
/// stepBonus × (matchSpeed × facing × upright) at that moment. Left, right, left pays; walker-02 planted its
/// left foot and dragged itself along with the right (walker-03 added the bonus), and walker-03 then paid it
/// with quick 3-a-second hitches that barely moved the foot (walker-04 added minStride).
/// Anything but a foot touching the floor ends the episode (the lost future reward is the penalty).
/// Reaching the target (hips within reachDistance) moves it somewhere new.
///
/// Behavior Parameters: Behavior Name Walker, Space Size 223, Stacked 1, Continuous Actions 37.
/// Decision Requester: Decision Period 5, Take Actions Between Decisions ticked. Max Step 3000 (40 s at 75 Hz).
/// The Walker runs physics at 75 Hz with 12 solver iterations; it sets Time.fixedDeltaTime itself,
/// so the project's 50 Hz used by the other exhibits doesn't change.
///
/// Environment parameters (optional, config/Walker.yaml): min_speed, max_speed (m/s).
/// Speed changes (walker-05): in training the asked-for speed is picked again every speedChangeEvery
/// seconds and at each marker reached, so it learns to speed up and slow down on command (walker-04 only
/// ever had one speed an episode, and in the exhibit it mostly ignored the speed buttons or fell over).
/// Heuristic (Behavior Type: Heuristic Only): Stand holds the rest pose at full strength (it should stand
/// stiffly, then topple slowly), Limp goes slack, Flail sweeps every joint through its range (checks limits).
/// </summary>
public class WalkerAgent : Agent
{
    [Header("Body (set by WalkerSetup)")]
    public WalkerBodyPart hips, spine, chest, head;
    public WalkerBodyPart thighL, shinL, footL, thighR, shinR, footR;
    public WalkerBodyPart upperArmL, forearmL, upperArmR, forearmR;

    [Header("Arena")]
    public Transform target;
    public Collider ground;
    [Tooltip("Targets stay within this distance of the walker's start.")]
    public float arenaRadius = 18f;
    public float minTargetDistance = 5f;
    public float maxTargetDistance = 15f;
    [Tooltip("Hips this close (horizontally) to the target counts as reaching it.")]
    public float reachDistance = 1.2f;

    [Header("Speed (m/s)")]
    public float minSpeed = 0.5f;
    public float maxSpeed = 4f;
    [Tooltip("Exhibit mode: walk at this speed instead of a random one, and only move the target when told to.")]
    public bool exhibitMode;
    public float exhibitSpeed = 1.5f;
    [Tooltip("Training: pick a new speed every this many seconds (random in the range). (0, 0) = once an episode.")]
    public Vector2 speedChangeEvery = new Vector2(4f, 10f);
    [Tooltip("Training: pick a new speed at each marker reached, too.")]
    public bool newSpeedAtMarker = true;

    [Header("Joints")]
    public float maxJointSpring = 40000f;
    public float jointDamper = 5000f;
    public float maxJointForce = 20000f;

    [Header("Physics")]
    [Tooltip("Physics step. 75 Hz, like Unity's own Walker: ragdolls are steadier with small steps.")]
    public float physicsStep = 1f / 75f;
    public int solverIterations = 12;

    [Header("Reward")]
    [Tooltip("The hips must face the target as well as the head (walker-01 shuffled sideways, head turned).")]
    public bool hipsMustFace = true;
    [Tooltip("upright = (chest up · world up)^this. 2: a 20° lean keeps 88%, 45° keeps 50%, 60° keeps 25%. 0 = off.")]
    public float uprightPower = 2f;
    [Tooltip("Bonus for each landing that alternates feet after at least minAirTime in the air, scaled by how well " +
             "it's moving then (0..1). A walking step every ~0.4 s at 10 adds about a third to perfect walking. 0 = off.")]
    public float stepBonus = 10f;
    public float minAirTime = 0.15f;
    [Tooltip("A step only counts if the foot lands at least this far (m) further toward the target than where it lifted off.")]
    public float minStride = 0.25f;

    public enum HeuristicMode { Stand, Limp, Flail }
    [Header("Heuristic")]
    public HeuristicMode heuristicMode = HeuristicMode.Stand;

    public const int PartCount = 14;
    public const int ObsSize = 18 + PartCount * 10 + (PartCount - 1) * 5; // 223
    public const int ActionSize = 37;

    WalkerBodyPart[] parts;
    Vector3 home;
    float speed;
    float totalMass;
    float speedTimer;
    float gapSum;
    int gapCount;
    float airL, airR;
    Vector3 liftL, liftR;
    bool downL, downR;
    int lastFoot; // 0 none yet, 1 left, 2 right (last landing that counted)

    /// <summary>Speed asked for this episode (m/s).</summary>
    public float TargetSpeed => speed;
    /// <summary>How fast the body is actually moving over the ground (m/s), smoothed over about half a second.</summary>
    public float ActualSpeed { get; private set; }
    public int Reached { get; private set; }
    /// <summary>Alternating steps this episode (the ones that earned the step bonus).</summary>
    public int Steps { get; private set; }
    public int Falls { get; private set; }
    public bool Fallen { get; private set; }
    public Vector3 CenterOfMass { get; private set; }

    public override void Initialize()
    {
        Time.fixedDeltaTime = physicsStep;
        parts = new[] { hips, spine, chest, head, thighL, shinL, footL, thighR, shinR, footR, upperArmL, forearmL, upperArmR, forearmR };
        home = transform.position;
        totalMass = 0f;
        int actions = 0;
        foreach (var p in parts)
        {
            if (!p) { Debug.LogError("[Walker] A body piece is missing; rebuild with Exhibits > Create Scene > Walker.", this); return; }
            p.Init(ground, maxJointSpring, jointDamper, maxJointForce, solverIterations);
            totalMass += p.rb.mass;
            actions += p.ActionCount;
        }
        if (actions != ActionSize) Debug.LogError($"[Walker] Joints give {actions} actions, expected {ActionSize}.", this);

        var bp = GetComponent<BehaviorParameters>();
        if (bp)
        {
            if (bp.BrainParameters.VectorObservationSize != ObsSize)
                Debug.LogError($"[Walker] Vector Observation Space Size should be {ObsSize}.", this);
            if (bp.BrainParameters.ActionSpec.NumContinuousActions != ActionSize)
                Debug.LogError($"[Walker] Continuous Actions should be {ActionSize}.", this);
        }
    }

    public override void OnEpisodeBegin()
    {
        if (CompletedEpisodes > 0)
        {
            Academy.Instance.StatsRecorder.Add("Walker/TargetsReached", Reached);
            Academy.Instance.StatsRecorder.Add("Walker/Steps", Steps);
            if (gapCount > 0) Academy.Instance.StatsRecorder.Add("Walker/SpeedGap", gapSum / gapCount);
        }
        gapSum = 0f;
        gapCount = 0;
        ActualSpeed = 0f;
        Reached = 0;
        Steps = 0;
        airL = airR = 0f;
        liftL = footL.transform.position;
        liftR = footR.transform.position;
        downL = downR = true;
        lastFoot = 0;

        // Face a random way, then put every piece back in its starting pose.
        transform.rotation = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f);
        foreach (var p in parts) p.ResetPose();
        Physics.SyncTransforms();
        Fallen = false;

        PickSpeed();
        if (!exhibitMode || !target.gameObject.activeSelf) MoveTarget();
        CenterOfMass = ComputeCenterOfMass(out _);
    }

    /// <summary>The speed to ask for: the exhibit's, or (training) a random one, and when to change it next.</summary>
    void PickSpeed()
    {
        if (exhibitMode) { speed = exhibitSpeed; return; }
        var env = Academy.Instance.EnvironmentParameters;
        float lo = env.GetWithDefault("min_speed", minSpeed);
        float hi = env.GetWithDefault("max_speed", maxSpeed);
        speed = Random.Range(lo, Mathf.Max(lo, hi));
        speedTimer = speedChangeEvery.y > 0f ? Random.Range(speedChangeEvery.x, speedChangeEvery.y) : float.PositiveInfinity;
    }

    /// <summary>A level frame at the hips, facing the target.</summary>
    Quaternion Frame(out Vector3 forward)
    {
        Vector3 d = target.position - hips.transform.position;
        d.y = 0f;
        if (d.sqrMagnitude < 1e-4f) { d = hips.transform.forward; d.y = 0f; }
        if (d.sqrMagnitude < 1e-6f) d = Vector3.forward;
        forward = d.normalized;
        return Quaternion.LookRotation(forward, Vector3.up);
    }

    Vector3 ComputeCenterOfMass(out Vector3 velocity)
    {
        Vector3 pos = Vector3.zero, vel = Vector3.zero;
        foreach (var p in parts)
        {
            pos += p.rb.worldCenterOfMass * p.rb.mass;
            vel += p.rb.linearVelocity * p.rb.mass;
        }
        velocity = vel / totalMass;
        return pos / totalMass;
    }

    public override void CollectObservations(VectorSensor sensor)
    {
        Quaternion frame = Frame(out Vector3 forward);
        Quaternion inv = Quaternion.Inverse(frame);
        CenterOfMass = ComputeCenterOfMass(out Vector3 comVel);
        Vector3 goalVel = forward * speed;

        sensor.AddObservation(inv * comVel);
        sensor.AddObservation(inv * goalVel);
        sensor.AddObservation(Vector3.Distance(comVel, goalVel));
        sensor.AddObservation(inv * hips.transform.rotation);
        sensor.AddObservation(inv * head.transform.rotation);
        sensor.AddObservation(inv * (target.position - hips.transform.position) / 10f);

        Vector3 hipsPos = hips.transform.position;
        foreach (var p in parts)
        {
            sensor.AddObservation(p.TouchingGround ? 1f : 0f);
            sensor.AddObservation(inv * p.rb.linearVelocity);
            sensor.AddObservation(inv * p.rb.angularVelocity);
            sensor.AddObservation(inv * (p.rb.worldCenterOfMass - hipsPos));
            if (p.joint)
            {
                sensor.AddObservation(p.LocalRotation);
                sensor.AddObservation(p.Strength);
            }
        }
    }

    public override void OnActionReceived(ActionBuffers actions)
    {
        var a = actions.ContinuousActions;
        int i = 0;
        foreach (var p in parts)
        {
            if (!p.joint) continue;
            float x = p.DriveX ? a[i++] : 0f;
            float y = p.DriveY ? a[i++] : 0f;
            float z = p.DriveZ ? a[i++] : 0f;
            p.SetTargets(x, y, z);
            p.SetStrengthAction(a[i++]);
        }

        // Fell over: anything but a foot on the floor, or off the edge of the arena.
        bool fell = hips.transform.position.y < -1f;
        foreach (var p in parts)
            if (p.TouchingGround && !p.mayTouchGround) { fell = true; break; }
        if (fell && !Fallen)
        {
            Falls++;
            Fallen = true;
            // Training: the episode ends at once. Exhibit: it stays down for a moment (WalkerExhibit restarts it).
            if (!exhibitMode) { EndEpisode(); return; }
        }
        if (Fallen) return;

        Frame(out Vector3 forward);
        ComputeCenterOfMass(out Vector3 comVel);
        float dt = Time.fixedDeltaTime;
        ActualSpeed = Mathf.Lerp(ActualSpeed, new Vector2(comVel.x, comVel.z).magnitude, 1f - Mathf.Exp(-dt / 0.5f));
        gapSum += Mathf.Abs(Vector3.Dot(comVel, forward) - speed);
        gapCount++;
        if (!exhibitMode && (speedTimer -= dt) <= 0f) PickSpeed();
        Vector3 goalVel = forward * speed;
        float gap = Mathf.Clamp(Vector3.Distance(comVel, goalVel), 0f, speed);
        float off = gap / speed;
        float matchSpeed = (1f - off * off) * (1f - off * off);
        float facing = (Vector3.Dot(forward, head.transform.forward) + 1f) * 0.5f;
        if (hipsMustFace)
        {
            Vector3 hipsFwd = hips.transform.forward;
            hipsFwd.y = 0f;
            facing *= hipsFwd.sqrMagnitude > 1e-6f ? (Vector3.Dot(forward, hipsFwd.normalized) + 1f) * 0.5f : 0.5f;
        }
        float upright = uprightPower > 0f ? Mathf.Pow(Mathf.Clamp01(Vector3.Dot(chest.transform.up, Vector3.up)), uprightPower) : 1f;
        float quality = matchSpeed * facing * upright;
        AddReward(quality);
        if (stepBonus > 0f)
        {
            Footfall(footL, 1, ref airL, ref downL, ref liftL, forward, quality);
            Footfall(footR, 2, ref airR, ref downR, ref liftR, forward, quality);
        }

        Vector3 toTarget = target.position - hips.transform.position;
        toTarget.y = 0f;
        if (target.gameObject.activeSelf && toTarget.magnitude < reachDistance)
        {
            Reached++;
            if (!exhibitMode)
            {
                MoveTarget();
                if (newSpeedAtMarker) PickSpeed();
            }
            else target.gameObject.SetActive(false); // the exhibit waits for a visitor (or itself) to place a new one
        }
    }

    /// <summary>Tracks one foot's time in the air and where it lifted off; pays the step bonus on an
    /// alternating landing that's a real stride toward the target.</summary>
    void Footfall(WalkerBodyPart foot, int id, ref float air, ref bool wasDown, ref Vector3 lift, Vector3 forward, float quality)
    {
        bool down = foot.TouchingGround;
        Vector3 pos = foot.transform.position;
        if (!down && wasDown) lift = pos;
        if (down && !wasDown && air >= minAirTime && Vector3.Dot(pos - lift, forward) >= minStride)
        {
            if (lastFoot != id)
            {
                AddReward(stepBonus * quality);
                Steps++;
            }
            lastFoot = id;
        }
        air = down ? 0f : air + Time.fixedDeltaTime;
        wasDown = down;
    }

    public override void Heuristic(in ActionBuffers actionsOut)
    {
        var a = actionsOut.ContinuousActions;
        int i = 0;
        float t = Time.time;
        int joint = 0;
        foreach (var p in parts)
        {
            if (!p.joint) continue;
            for (int axis = 0; axis < 3; axis++)
            {
                bool driven = axis == 0 ? p.DriveX : axis == 1 ? p.DriveY : p.DriveZ;
                if (!driven) continue;
                a[i++] = heuristicMode switch
                {
                    HeuristicMode.Stand => p.RestAction(axis),
                    HeuristicMode.Flail => Mathf.Sin(t * 1.5f + joint * 0.9f + axis * 2.1f),
                    _ => p.RestAction(axis),
                };
            }
            a[i++] = heuristicMode == HeuristicMode.Limp ? -1f : 1f;
            joint++;
        }
    }

    // ---------- Target ----------

    /// <summary>Puts the target at a random spot ahead-ish, within the arena.</summary>
    public void MoveTarget()
    {
        Vector3 from = hips ? hips.transform.position : home;
        Vector3 p = home;
        for (int tries = 0; tries < 20; tries++)
        {
            float ang = Random.Range(0f, Mathf.PI * 2f);
            float dist = Random.Range(minTargetDistance, maxTargetDistance);
            p = new Vector3(from.x + Mathf.Cos(ang) * dist, home.y, from.z + Mathf.Sin(ang) * dist);
            Vector3 fromHome = p - home;
            fromHome.y = 0f;
            if (fromHome.magnitude <= arenaRadius) break;
        }
        PlaceTarget(p);
    }

    /// <summary>Puts the target at a point on the floor (clamped to the arena).</summary>
    public void PlaceTarget(Vector3 world)
    {
        Vector3 d = world - home;
        d.y = 0f;
        if (d.magnitude > arenaRadius) d = d.normalized * arenaRadius;
        target.position = home + d;
        target.gameObject.SetActive(true);
    }

    public void SetSpeed(float metresPerSecond)
    {
        exhibitSpeed = metresPerSecond;
        if (exhibitMode) speed = metresPerSecond;
    }
}
