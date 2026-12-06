using System.Collections.Generic;
using UnityEngine;
using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Policies;
using Unity.MLAgents.Sensors;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// Biplane: flies an endless course of rings.
/// The flight model is BiplaneFlight (plain math, no Rigidbody) and the course is RingCourse, so the
/// same rules port to JS for the web (sim/biplane/biplane_core.js is the reference copy).
///
/// Actions (continuous, 3):  [0] pitch -1..1 (+ = nose up)   [1] roll -1..1 (+ = right wing down)
///                           [2] throttle -1..1 (-1 idle, 0 half, 1 full)
/// Observations (27), all in the plane's own frame:
///   speed, throttle, elevator, aileron, world-up (3), altitude, ring radius,
///   then for the next 3 rings: position (3) and facing (3)
///
/// Behavior Parameters:
///   Behavior Name: Biplane
///   Vector Observation > Space Size: 27, Stacked Vectors: 1
///   Actions > Continuous Actions: 3, Discrete Branches: 0
/// Decision Requester: Decision Period 5, Take Actions Between Decisions ticked.
/// Max Step: 3000 (a minute at the default 0.02 s fixed timestep). Reaching it isn't a failure:
/// the trainer treats it as "time's up" and keeps valuing the rest of the flight.
///
/// Heuristic: S/Down pull up, W/Up push down, A/D (or Left/Right) roll, Left Shift full throttle,
/// Left Ctrl idle. Tick Autopilot to have a scripted pilot fly instead.
///
/// Curriculum (config/Biplane.yaml) sets: difficulty. Without a trainer it flies at Default Difficulty.
/// Exhibits > Create Scene > Biplane builds the whole scene and prefab.
/// </summary>
public class BiplaneAgent : Agent
{
    public RingCourse course;
    public BiplaneFlight flight = new BiplaneFlight();
    [Tooltip("Optional: spun by the throttle.")]
    public Transform propeller;

    [Header("Episode")]
    [Tooltip("Difficulty used without a trainer (testing, exhibit). The curriculum overrides it while training.")]
    [Range(0f, 1f)] public float defaultDifficulty = 1f;
    public float startAltitude = 100f;
    public float startThrottle = 0.55f;
    [Tooltip("Hitting the ground (y = 0 in the course's space) plus this ends the flight.")]
    public float crashHeight = 1f;

    [Header("Rewards")]
    public float ringReward = 1f;
    [Tooltip("Extra, up to this much, for going through the middle (0 at the rim).")]
    public float centreBonus = 0.5f;
    [Tooltip("Paid for closing on the current ring: this much per ring spacing flown toward it.")]
    public float approachReward = 0.5f;
    public float missPenalty = -1f;
    public float crashPenalty = -1f;
    public float stepPenalty = -0.0005f;
    [Tooltip("Per unit of stick movement between decisions. Keeps the flying smooth (no shimmer).")]
    public float actionChangePenalty = 0.003f;

    [Header("Heuristic")]
    [Tooltip("Heuristic Only flies with a scripted pilot instead of the keyboard (for testing the scene).")]
    public bool autopilot = false;
    public float autopilotLookAhead = 22f;
    public float autopilotPitchGain = 15f;  // degrees of error for full stick
    public float autopilotRollGain = 40f;
    public float autopilotSpeed = 30f;

    public const int Lookahead = 3;
    public const int ObsSize = 9 + 6 * Lookahead;

    float lastDist;
    readonly float[] lastAction = new float[3];

    public int Rings => course ? course.Passed : 0;
    public int Misses { get; private set; }
    public int Crashes { get; private set; }

    public override void Initialize()
    {
        if (!course) Debug.LogError("[Biplane] Assign the Course.", this);
        var bp = GetComponent<BehaviorParameters>();
        if (bp)
        {
            if (bp.BrainParameters.VectorObservationSize != ObsSize)
                Debug.LogError($"[Biplane] Vector Observation Space Size should be {ObsSize}.", this);
            if (bp.BrainParameters.ActionSpec.NumContinuousActions != 3 || bp.BrainParameters.ActionSpec.NumDiscreteActions != 0)
                Debug.LogError("[Biplane] Actions should be 3 continuous (pitch, roll, throttle) and no discrete branches.", this);
        }
        if (course && course.queued < Lookahead) course.queued = Lookahead;
        if (MaxStep <= 0) Debug.LogWarning("[Biplane] Set Max Step to about 3000.", this);
    }

    public override void OnEpisodeBegin()
    {
        float difficulty = Academy.Instance.EnvironmentParameters.GetWithDefault("difficulty", defaultDifficulty);
        var s = RingCourse.For(difficulty);

        // Start level-ish at a random heading, a little off (more so when harder), like after a missed ring.
        Quaternion rot =
            Quaternion.AngleAxis(Random.Range(0f, 360f), Vector3.up) *
            Quaternion.AngleAxis(-Random.Range(-s.startPitchJitter, s.startPitchJitter), Vector3.right) *
            Quaternion.AngleAxis(Random.Range(-s.startRollJitter, s.startRollJitter), Vector3.forward);
        flight.Reset(new Vector3(0f, startAltitude, 0f), rot,
            flight.cruiseSpeed + Random.Range(-s.startSpeedJitter, s.startSpeedJitter), startThrottle);

        course.Begin(difficulty, flight.pos, flight.Forward);
        lastDist = DistanceToRing();
        System.Array.Clear(lastAction, 0, lastAction.Length);
        pilotPath.Clear();
        ApplyTransform(0f);
    }

    public override void CollectObservations(VectorSensor sensor)
    {
        Quaternion inv = Quaternion.Inverse(flight.rot);
        sensor.AddObservation(flight.speed / flight.maxSpeed);
        sensor.AddObservation(flight.throttle * 2f - 1f);
        sensor.AddObservation(flight.elevator);
        sensor.AddObservation(flight.aileron);
        sensor.AddObservation(inv * Vector3.up);
        sensor.AddObservation(flight.pos.y / 100f);
        sensor.AddObservation(course.Current.radius / 10f);
        for (int i = 0; i < Lookahead; i++)
        {
            var r = course.Rings[i];
            sensor.AddObservation(inv * (r.pos - flight.pos) / 100f);
            sensor.AddObservation(inv * r.normal);
        }
    }

    public override void OnActionReceived(ActionBuffers actions)
    {
        var a = actions.ContinuousActions;
        float pitch = Mathf.Clamp(a[0], -1f, 1f), roll = Mathf.Clamp(a[1], -1f, 1f), thr = Mathf.Clamp(a[2], -1f, 1f);

        // Smoothness: stick movement costs a little (zero between decisions, when the action repeats).
        float change = Mathf.Abs(pitch - lastAction[0]) + Mathf.Abs(roll - lastAction[1]) + Mathf.Abs(thr - lastAction[2]);
        AddReward(-actionChangePenalty * change);
        lastAction[0] = pitch; lastAction[1] = roll; lastAction[2] = thr;

        float dt = Time.fixedDeltaTime;
        flight.Step(pitch, roll, thr, dt);
        course.RingTime += dt;
        AddReward(stepPenalty);

        // Dense reward for closing on the ring (about +0.5 per ring), so the first rings get found.
        float d = DistanceToRing();
        AddReward(approachReward * (lastDist - d) / course.Current.spacing);
        lastDist = d;

        if (flight.pos.y < crashHeight)
        {
            Crashes++;
            AddReward(crashPenalty);
            EndEpisode();
            return;
        }

        var crossing = course.Check(flight.prevPos, flight.pos, out float offset);
        if (crossing == RingCourse.Crossing.Pass)
        {
            AddReward(ringReward + centreBonus * (1f - Mathf.Min(offset / course.Current.radius, 1f)));
            course.Advance();
            lastDist = DistanceToRing();
        }
        else if (crossing == RingCourse.Crossing.Miss || course.RingTime > course.Timeout(flight.minSpeed))
        {
            Misses++;
            AddReward(missPenalty);
            EndEpisode();
            return;
        }

        ApplyTransform(dt);
    }

    public override void Heuristic(in ActionBuffers actionsOut)
    {
        var a = actionsOut.ContinuousActions;
        if (autopilot)
        {
            Autopilot(out float p, out float r, out float t);
            a[0] = p; a[1] = r; a[2] = t;
            return;
        }
        float pitch = 0f, roll = 0f, thr = 0f;
#if ENABLE_INPUT_SYSTEM
        var k = Keyboard.current;
        if (k != null)
        {
            if (k.sKey.isPressed || k.downArrowKey.isPressed) pitch += 1f;
            if (k.wKey.isPressed || k.upArrowKey.isPressed) pitch -= 1f;
            if (k.aKey.isPressed || k.leftArrowKey.isPressed) roll -= 1f;
            if (k.dKey.isPressed || k.rightArrowKey.isPressed) roll += 1f;
            if (k.leftShiftKey.isPressed) thr = 1f;
            if (k.leftCtrlKey.isPressed) thr = -1f;
        }
#else
        pitch = -Input.GetAxisRaw("Vertical");
        roll = Input.GetAxisRaw("Horizontal");
        if (Input.GetKey(KeyCode.LeftShift)) thr = 1f;
        if (Input.GetKey(KeyCode.LeftControl)) thr = -1f;
#endif
        a[0] = pitch;
        a[1] = roll;
        a[2] = thr;
    }

    float DistanceToRing() => (course.Current.pos - flight.pos).magnitude;

    void ApplyTransform(float dt)
    {
        Transform ct = course.transform;
        transform.SetPositionAndRotation(ct.TransformPoint(flight.pos), ct.rotation * flight.rot);
        if (propeller)
            propeller.localRotation *= Quaternion.AngleAxis((900f + 2400f * flight.throttle) * dt, Vector3.forward);
    }

    // ---------- Scripted pilot (Heuristic with Autopilot ticked) ----------
    // Follows a smooth Hermite path through the queued rings, chasing a point a little way along it:
    // roll to put that point overhead, pull toward it, wings level when it's near the nose.
    // Same as the pilot in sim/biplane/pilot_test.js, which clears every difficulty.

    readonly List<Vector3> pilotPath = new List<Vector3>();
    int pilotIndex, pilotPassed = -1;

    void Autopilot(out float pitch, out float roll, out float thr)
    {
        if (pilotPath.Count == 0 || pilotPassed != course.Passed)
        {
            pilotPath.Clear();
            Vector3 aPos = flight.pos, aNormal = flight.Forward;
            foreach (var r in course.Rings)
            {
                float L = (r.pos - aPos).magnitude;
                for (int i = 0; i < 24; i++)
                    pilotPath.Add(Hermite(aPos, aNormal * L, r.pos, r.normal * L, i / 24f));
                aPos = r.pos;
                aNormal = r.normal;
            }
            pilotPath.Add(aPos);
            pilotPassed = course.Passed;
            pilotIndex = 0;
        }

        int best = pilotIndex;
        float bestD = float.MaxValue;
        for (int i = pilotIndex; i < Mathf.Min(pilotPath.Count, pilotIndex + 40); i++)
        {
            float dd = (pilotPath[i] - flight.pos).magnitude;
            if (dd < bestD) { bestD = dd; best = i; }
        }
        pilotIndex = best;
        int j = best;
        float acc = 0f;
        while (j < pilotPath.Count - 1 && acc < autopilotLookAhead)
        {
            acc += (pilotPath[j + 1] - pilotPath[j]).magnitude;
            j++;
        }

        Quaternion inv = Quaternion.Inverse(flight.rot);
        Vector3 l = inv * (pilotPath[j] - flight.pos);
        Vector3 upL = inv * Vector3.up;
        float off = Mathf.Atan2(new Vector2(l.x, l.y).magnitude, l.z) * Mathf.Rad2Deg;
        float bankToTarget = Mathf.Atan2(l.x, l.y) * Mathf.Rad2Deg;
        float levelWings = Mathf.Atan2(upL.x, upL.y) * Mathf.Rad2Deg;
        float w = Mathf.Clamp01((off - 2f) / 8f);
        float rollErr = w * bankToTarget + (1f - w) * levelWings;
        float pitchErr = Mathf.Atan2(l.y, l.z) * Mathf.Rad2Deg;

        pitch = Mathf.Clamp(pitchErr / autopilotPitchGain, -1f, 1f);
        roll = Mathf.Clamp(rollErr / autopilotRollGain, -1f, 1f);
        thr = Mathf.Clamp((autopilotSpeed - flight.speed) * 0.3f, -1f, 1f);
    }

    static Vector3 Hermite(Vector3 p0, Vector3 t0, Vector3 p1, Vector3 t1, float u)
    {
        float u2 = u * u, u3 = u2 * u;
        return (2f * u3 - 3f * u2 + 1f) * p0 + (u3 - 2f * u2 + u) * t0 + (-2f * u3 + 3f * u2) * p1 + (u3 - u2) * t1;
    }
}
