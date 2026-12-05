using UnityEngine;
using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Policies;
using Unity.MLAgents.Sensors;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// Infinite Road driver.
/// The car uses an arcade "bicycle" model in pure math (no Rigidbody), so it never
/// flips, slides like a hovercraft or spins out, and the same rules port to JS later.
///
/// Actions (continuous, 2):  [0] steer -1..1 (+ = right)   [1] throttle -1..1 (- = brake / reverse)
/// Observations (17):        speed, steer, lateral offset, heading error, road half width,
///                           6 look-ahead centreline points in the car's own frame (x, z each)
///
/// Behavior Parameters:
///   Behavior Name: InfiniteRoad
///   Vector Observation > Space Size: 17, Stacked Vectors: 1
///   Actions > Continuous Actions: 2, Discrete Branches: 0
/// Decision Requester: Decision Period 5, Take Actions Between Decisions ticked.
/// Max Step: 3000 (a minute).
/// Heuristic: W/S throttle and brake, A/D steer (arrow keys work too).
///
/// Curriculum (config/InfiniteRoad.yaml) sets: difficulty.
/// Without a trainer it drives roads at Default Difficulty.
/// Exhibits > Create Scene > Infinite Road builds the whole scene and prefab.
/// </summary>
public class CarAgent : Agent
{
    public RoadBuilder road;

    [Header("Car handling")]
    public float maxSpeed = 20f;          // m/s
    public float acceleration = 10f;      // m/s^2
    public float brakeDecel = 25f;        // m/s^2
    public float reverseMaxSpeed = 4f;    // m/s
    [Tooltip("Rolling resistance: fraction of speed lost per second when coasting.")]
    public float drag = 0.3f;
    public float maxSteerAngle = 30f;     // degrees at the front wheels
    [Tooltip("How fast the wheels turn toward the requested steer (full lock per second).")]
    public float steerRate = 3f;
    public float wheelBase = 2.6f;        // metres
    [Tooltip("Grip. Caps how hard the car can turn at speed, so it has to brake for tight bends.")]
    public float maxLateralAccel = 11f;   // m/s^2
    [Tooltip("Lift the visual mesh off the road surface if its pivot isn't at the bottom.")]
    public float rideHeight = 0f;
    [Tooltip("Optional: front wheel transforms to turn visually.")]
    public Transform[] frontWheels;

    [Header("Episode")]
    [Tooltip("Random start offset, as a fraction of the road half width.")]
    public float startLateralJitter = 0.3f;
    public float startHeadingJitter = 10f;
    [Tooltip("Distances ahead (metres) of the centreline points the agent can see.")]
    public float[] lookAhead = { 4f, 8f, 14f, 22f, 32f, 45f };
    [Tooltip("Difficulty used without a trainer (testing, exhibit). The curriculum overrides it while training.")]
    [Range(0f, 1f)] public float defaultDifficulty = 1f;

    [Header("Rewards")]
    [Tooltip("Base bonus for the finish line. Scaled up to 2x by how much of MaxStep is left.")]
    public float finishBonus = 1f;
    public float offRoadPenalty = -1f;
    public float stepPenalty = -0.0002f;
    [Tooltip("Per-step penalty at the very edge of the road (scales with distance from the centre).")]
    public float centrePenalty = 0.0005f;
    public float stuckPenalty = -0.5f;
    public int stuckCheckInterval = 150;
    public float stuckMinProgress = 3f;

    // State (road-local space)
    Vector3 pos;
    float heading;   // degrees, 0 = +Z, positive = turning right
    float speed;
    float steer;     // -1..1, smoothed
    int index;       // closest road sample
    float progress;  // metres along the road
    float lateral;   // metres right of the centreline
    int checkStep;
    float checkProgress;

    public float Speed => speed;
    public float Progress => progress;
    public int Finishes { get; private set; }
    public int Crashes { get; private set; }

    public override void Initialize()
    {
        if (!road) Debug.LogError("[InfiniteRoad] Assign the Road.", this);
        var bp = GetComponent<BehaviorParameters>();
        if (bp)
        {
            int obsSize = 5 + 2 * lookAhead.Length;
            if (bp.BrainParameters.VectorObservationSize != obsSize)
                Debug.LogError($"[InfiniteRoad] Vector Observation Space Size should be {obsSize}.", this);
            if (bp.BrainParameters.ActionSpec.NumContinuousActions != 2 || bp.BrainParameters.ActionSpec.NumDiscreteActions != 0)
                Debug.LogError("[InfiniteRoad] Actions should be 2 continuous (steer, throttle) and no discrete branches.", this);
        }
        if (MaxStep <= 0) Debug.LogWarning("[InfiniteRoad] Set Max Step to about 3000.", this);
    }

    public override void OnEpisodeBegin()
    {
        float difficulty = Academy.Instance.EnvironmentParameters.GetWithDefault("difficulty", defaultDifficulty);
        road.Generate(difficulty);

        index = Mathf.RoundToInt(3f / road.Spacing);
        Vector3 c = road.Point(index);
        Vector3 t = road.Tangent(index);
        pos = c + RoadBuilder.RightOf(t) * Random.Range(-startLateralJitter, startLateralJitter) * road.HalfWidth;
        heading = HeadingOf(t) + Random.Range(-startHeadingJitter, startHeadingJitter);
        speed = 0f;
        steer = 0f;

        UpdateTrack();
        checkStep = 0;
        checkProgress = progress;
        ApplyTransform();
    }

    public override void CollectObservations(VectorSensor sensor)
    {
        sensor.AddObservation(speed / maxSpeed);
        sensor.AddObservation(steer);
        sensor.AddObservation(Mathf.Clamp(lateral / road.HalfWidth, -1.5f, 1.5f));
        sensor.AddObservation(Mathf.DeltaAngle(heading, HeadingOf(road.Tangent(index))) / 180f);
        sensor.AddObservation(road.HalfWidth / 5f);

        Quaternion toCar = Quaternion.Euler(0f, -heading, 0f);
        foreach (float d in lookAhead)
        {
            Vector3 p = toCar * (road.PointAt(progress + d) - pos);
            sensor.AddObservation(p.x / 50f);
            sensor.AddObservation(p.z / 50f);
        }
    }

    public override void OnActionReceived(ActionBuffers actions)
    {
        var a = actions.ContinuousActions;
        Drive(Mathf.Clamp(a[0], -1f, 1f), Mathf.Clamp(a[1], -1f, 1f), Time.fixedDeltaTime);

        float before = progress;
        UpdateTrack();

        // Dense reward: progress along the road (a full run ~ +1), small time + centreline costs.
        AddReward((progress - before) / road.FinishDistance);
        AddReward(stepPenalty - centrePenalty * Mathf.Abs(lateral) / road.HalfWidth);

        if (Mathf.Abs(lateral) > road.HalfWidth)
        {
            Crashes++;
            AddReward(offRoadPenalty);
            EndEpisode();
            return;
        }

        if (progress >= road.FinishDistance)
        {
            float timeLeft = MaxStep > 0 ? 1f - StepCount / (float)MaxStep : 0f;
            Finishes++;
            AddReward(finishBonus * (1f + timeLeft));
            EndEpisode();
            return;
        }

        if (StepCount - checkStep >= stuckCheckInterval)
        {
            if (progress - checkProgress < stuckMinProgress)
            {
                AddReward(stuckPenalty);
                EndEpisode();
                return;
            }
            checkStep = StepCount;
            checkProgress = progress;
        }

        ApplyTransform();
    }

    public override void Heuristic(in ActionBuffers actionsOut)
    {
        var a = actionsOut.ContinuousActions;
        float s = 0f, th = 0f;
#if ENABLE_INPUT_SYSTEM
        var k = Keyboard.current;
        if (k != null)
        {
            if (k.aKey.isPressed || k.leftArrowKey.isPressed) s -= 1f;
            if (k.dKey.isPressed || k.rightArrowKey.isPressed) s += 1f;
            if (k.wKey.isPressed || k.upArrowKey.isPressed) th += 1f;
            if (k.sKey.isPressed || k.downArrowKey.isPressed) th -= 1f;
        }
#else
        s = Input.GetAxisRaw("Horizontal");
        th = Input.GetAxisRaw("Vertical");
#endif
        a[0] = s;
        a[1] = th;
    }

    // ---------- Car model ----------

    void Drive(float steerInput, float throttle, float dt)
    {
        steer = Mathf.MoveTowards(steer, steerInput, steerRate * dt);

        if (throttle >= 0f)
            speed += throttle * (speed < 0f ? brakeDecel : acceleration) * dt;
        else
            speed += throttle * (speed > 0f ? brakeDecel : acceleration * 0.5f) * dt;

        speed -= speed * drag * dt;
        speed = Mathf.Clamp(speed, -reverseMaxSpeed, maxSpeed);

        // Bicycle model, capped by grip: yawRate * speed can't exceed maxLateralAccel.
        float yawRate = speed * Mathf.Tan(steer * maxSteerAngle * Mathf.Deg2Rad) / wheelBase;
        float gripLimit = maxLateralAccel / Mathf.Max(Mathf.Abs(speed), 1f);
        yawRate = Mathf.Clamp(yawRate, -gripLimit, gripLimit);
        heading += yawRate * Mathf.Rad2Deg * dt;

        float h = heading * Mathf.Deg2Rad;
        pos += new Vector3(Mathf.Sin(h), 0f, Mathf.Cos(h)) * speed * dt;
    }

    void UpdateTrack()
    {
        index = road.ClosestIndex(pos, index);
        Vector3 c = road.Point(index);
        Vector3 t = road.Tangent(index);
        Vector3 forward = new Vector3(t.x, 0f, t.z).normalized;
        Vector3 delta = pos - c;
        delta.y = 0f;

        lateral = Vector3.Dot(delta, RoadBuilder.RightOf(t));
        progress = index * road.Spacing + Vector3.Dot(delta, forward);
        pos.y = c.y; // stick to the road surface
    }

    void ApplyTransform()
    {
        Vector3 t = road.Tangent(index);
        float slope = t.y / Mathf.Max(0.001f, new Vector2(t.x, t.z).magnitude);
        float h = heading * Mathf.Deg2Rad;
        Vector3 forward = new Vector3(Mathf.Sin(h), slope, Mathf.Cos(h));

        Transform rt = road.transform;
        transform.SetPositionAndRotation(
            rt.TransformPoint(pos + Vector3.up * rideHeight),
            rt.rotation * Quaternion.LookRotation(forward));

        if (frontWheels != null)
            foreach (var w in frontWheels)
                if (w != null) w.localRotation = Quaternion.Euler(0f, steer * maxSteerAngle, 0f);
    }

    static float HeadingOf(Vector3 t) => Mathf.Atan2(t.x, t.z) * Mathf.Rad2Deg;

    void OnDrawGizmosSelected()
    {
        if (road == null || road.Count == 0) return;
        Gizmos.color = Color.magenta;
        foreach (float d in lookAhead)
            Gizmos.DrawSphere(road.transform.TransformPoint(road.PointAt(progress + d)), 0.4f);
    }
}
