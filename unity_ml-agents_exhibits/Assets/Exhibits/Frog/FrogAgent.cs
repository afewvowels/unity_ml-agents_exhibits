using UnityEngine;
using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Policies;
using Unity.MLAgents.Sensors;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// Frog: sits on a lily pad, turns and tilts its head to watch flies with a camera between its eyes,
/// and flicks its tongue to catch them. The tongue leaves after a short wind-up and flies straight
/// where the head was pointing when it decided, so a moving fly has to be led.
/// Frog, tongue and rewards match sim/frog/frog_core.js (keep them in step).
///
/// Observations: the Eye camera (Camera Sensor, 84 x 84 grayscale, 2 stacked frames so it can see motion)
/// plus 3 numbers: head pitch (-1..1 across its range), tongue out (0/1), tongue length / reach.
/// Rewards: +1 a fly; a miss earns up to +0.25 if the tip passed close by a fly (so aiming pays before it
/// can hit); each flick costs 0 at Hover, 0.02 at Drift, 0.05 after (so it doesn't learn to stop trying).
/// Actions: 2 continuous (turn left/right, tilt up/down, as rates, -1..1) and 1 discrete branch of 2
/// (0 = wait, 1 = flick). The head holds still while the tongue is out.
///
/// Behavior Parameters: Behavior Name Frog, Space Size 3, Stacked Vectors 1,
///   Continuous Actions 2, Discrete Branches 1, Branch 0 Size 2.
/// Camera Sensor: the Eye camera, Width 84, Height 84, Grayscale ticked, Observation Stacks 2.
/// (Grayscale is plenty: the flies are near-black, darker than anything else in the pond.)
/// Decision Requester: Decision Period 2 (25 decisions a second), Take Actions Between Decisions ticked.
/// Max Step: 1500 (30 s). The run only ever ends on time.
///
/// IMPORTANT: a camera agent sees nothing in a headless build. Train with: .\train.ps1 ... -Graphics
///
/// Heuristic: A/D turn, W/S tilt, Space flicks. Tick Autopilot for a scripted frog that cheats (reads
/// the flies' positions and speeds, and leads them) to check the scene.
/// Curriculum (config/Frog.yaml) sets: difficulty. Without a trainer it uses Default Difficulty.
/// Exhibits > Create Scene > Frog builds the whole scene and prefab.
/// </summary>
public class FrogAgent : Agent
{
    public FrogPond pond;
    [Tooltip("Pivot that tilts (pitch). The frog's own transform turns (yaw).")]
    public Transform head;
    [Tooltip("Child of the head at the mouth; scaled along Z to the tongue's length.")]
    public Transform tongue;
    [Tooltip("Sticky blob at the tongue's tip.")]
    public Transform tongueTip;

    [Header("Frog (keep in step with frog_core.js)")]
    public float headHeight = 0.12f;
    public float mouthAhead = 0.09f;
    public float maxYawRate = 200f;   // degrees a second
    public float maxPitchRate = 150f;
    public float minPitch = -10f, maxPitch = 60f;

    [Header("Tongue")]
    [Tooltip("Seconds between deciding to flick and the tongue leaving the mouth.")]
    public float windup = 0.08f;
    public float reach = 1f;
    public float extendSpeed = 9f;
    public float retractSpeed = 6f;
    [Tooltip("How close the tip must pass to a fly at Hover; shrinks to Catch Radius Hard by Buzz.")]
    public float catchRadiusEasy = 0.09f;
    public float catchRadiusHard = 0.055f;

    [Header("Episode")]
    [Range(0f, 1f)] public float defaultDifficulty = 1f;

    [Header("Rewards")]
    public float catchReward = 1f;
    [Tooltip("Per flick at Hover (free, so it keeps trying), Drift, and Buzz on.")]
    public float flickPenaltyHover = 0f, flickPenaltyDrift = -0.02f, flickPenalty = -0.05f;
    [Tooltip("A miss still earns up to this when the tip passes right by a fly, fading to 0 at Near Miss Range.")]
    public float nearMissReward = 0.25f;
    public float nearMissRange = 0.3f;
    [Tooltip("Per unit of turn/tilt command change between decisions. Keeps the head smooth.")]
    public float actionChangePenalty = 0.001f;

    [Header("Heuristic")]
    public bool autopilot = false;

    public const int ObsSize = 3;
    enum Tongue { Ready, Windup, Extend, Retract }

    float yaw, pitch; // radians; pitch up is positive
    Tongue phase;
    float phaseTime, length, closest, difficulty;
    Vector3 shotDir;
    FrogPond.Fly held;
    readonly float[] lastAction = new float[2];
    bool spaceLatch;
    System.Random rand;

    public int Catches { get; private set; }
    public int Flicks { get; private set; }
    public int TotalCatches { get; private set; }
    public int TotalFlicks { get; private set; }

    public override void Initialize()
    {
        if (!pond) Debug.LogError("[Frog] Assign the Pond.", this);
        if (!head) Debug.LogError("[Frog] Assign the Head pivot.", this);
        var bp = GetComponent<BehaviorParameters>();
        if (bp)
        {
            if (bp.BrainParameters.VectorObservationSize != ObsSize)
                Debug.LogError($"[Frog] Vector Observation Space Size should be {ObsSize}.", this);
            var spec = bp.BrainParameters.ActionSpec;
            if (spec.NumContinuousActions != 2 || spec.NumDiscreteActions != 1 || spec.BranchSizes[0] != 2)
                Debug.LogError("[Frog] Actions should be 2 continuous (turn, tilt) and 1 discrete branch of size 2 (flick).", this);
        }
        if (!GetComponent<CameraSensorComponent>())
            Debug.LogError("[Frog] Add a Camera Sensor using the Eye camera (84 x 84, grayscale, 2 stacks).", this);
        rand = new System.Random(Random.Range(1, int.MaxValue));
    }

    public override void OnEpisodeBegin()
    {
        difficulty = Academy.Instance.EnvironmentParameters.GetWithDefault("difficulty", defaultDifficulty);
        yaw = (float)(rand.NextDouble() * 2 - 1) * Mathf.PI;
        pitch = 15f * Mathf.Deg2Rad;
        phase = Tongue.Ready;
        length = 0f;
        held = null;
        Catches = Flicks = 0;
        System.Array.Clear(lastAction, 0, 2);
        pond.ResetPond(difficulty, yaw, rand);
        Pose();
        pond.Sync();
    }

    void RecordStats()
    {
        var stats = Academy.Instance.StatsRecorder;
        stats.Add("Frog/Catches", Catches);
        stats.Add("Frog/Flicks", Flicks);
        if (Flicks > 0) stats.Add("Frog/HitRate", (float)Catches / Flicks);
    }

    public override void CollectObservations(VectorSensor sensor)
    {
        float mid = (minPitch + maxPitch) * 0.5f, half = (maxPitch - minPitch) * 0.5f;
        sensor.AddObservation((pitch * Mathf.Rad2Deg - mid) / half);
        sensor.AddObservation(phase == Tongue.Ready ? 0f : 1f);
        sensor.AddObservation(length / reach);
    }

    Vector3 Dir(float h, float p) =>
        new Vector3(Mathf.Sin(h) * Mathf.Cos(p), Mathf.Sin(p), Mathf.Cos(h) * Mathf.Cos(p));

    float CatchRadius => Mathf.Lerp(catchRadiusEasy, catchRadiusHard, Mathf.Min(1f, difficulty * 2f));

    /// <summary>The mouth, in the pond's frame.</summary>
    public Vector3 Mouth => new Vector3(0f, headHeight, 0f) + Dir(yaw, pitch) * mouthAhead;

    public override void OnActionReceived(ActionBuffers actions)
    {
        float dt = Time.fixedDeltaTime;
        var c = actions.ContinuousActions;
        float turn = Mathf.Clamp(c[0], -1f, 1f), tilt = Mathf.Clamp(c[1], -1f, 1f);
        // zero between decisions, when the action repeats
        AddReward(-actionChangePenalty * (Mathf.Abs(turn - lastAction[0]) + Mathf.Abs(tilt - lastAction[1])));
        lastAction[0] = turn; lastAction[1] = tilt;

        // Between decisions the discrete action repeats, but the tongue is busy by then, so it can't double-flick.
        if (actions.DiscreteActions[0] == 1 && phase == Tongue.Ready)
        {
            phase = Tongue.Windup;
            phaseTime = 0f;
            length = 0f;
            shotDir = Dir(yaw, pitch);
            closest = float.PositiveInfinity;
            Flicks++; TotalFlicks++;
            AddReward(difficulty < 0.125f ? flickPenaltyHover : difficulty < 0.375f ? flickPenaltyDrift : flickPenalty);
        }

        if (phase == Tongue.Ready) // the head holds still while the tongue is out
        {
            yaw = Wrap(yaw + turn * maxYawRate * Mathf.Deg2Rad * dt);
            pitch = Mathf.Clamp(pitch + tilt * maxPitchRate * Mathf.Deg2Rad * dt,
                minPitch * Mathf.Deg2Rad, maxPitch * Mathf.Deg2Rad);
        }

        pond.Step(dt, yaw);

        Vector3 m = Mouth;
        switch (phase)
        {
            case Tongue.Windup:
                phaseTime += dt;
                if (phaseTime >= windup) phase = Tongue.Extend;
                break;
            case Tongue.Extend:
            {
                float prev = length;
                length = Mathf.Min(reach, length + extendSpeed * dt);
                var fly = pond.Touch(m + shotDir * prev, m + shotDir * length, CatchRadius, out float near);
                closest = Mathf.Min(closest, near);
                if (fly != null)
                {
                    fly.state = FrogPond.FlyState.Caught;
                    held = fly;
                    Catches++; TotalCatches++;
                    AddReward(catchReward);
                }
                if (held != null || length >= reach)
                {
                    phase = Tongue.Retract;
                    if (held == null) AddReward(nearMissReward * Mathf.Max(0f, 1f - closest / nearMissRange));
                }
                break;
            }
            case Tongue.Retract:
                length = Mathf.Max(0f, length - retractSpeed * dt);
                if (held != null) held.pos = m + shotDir * length;
                if (length <= 0f)
                {
                    if (held != null) { pond.Gone(held); held = null; } // gulp
                    phase = Tongue.Ready;
                }
                break;
        }

        Pose();
        pond.Sync();
        if (MaxStep > 0 && StepCount >= MaxStep - 1) RecordStats();
    }

    /// <summary>Moves the models to match. Done every step, since the camera renders between steps.</summary>
    void Pose()
    {
        transform.localRotation = Quaternion.Euler(0f, yaw * Mathf.Rad2Deg, 0f);
        if (head) head.localRotation = Quaternion.Euler(-pitch * Mathf.Rad2Deg, 0f, 0f);
        bool out_ = phase != Tongue.Ready;
        if (tongue)
        {
            tongue.gameObject.SetActive(out_ && length > 0.005f);
            // The tongue goes where the head was pointing when it flicked, and the head holds still
            // till it's back, so the head's own forward is the shot direction.
            tongue.localScale = new Vector3(1f, 1f, Mathf.Max(0.001f, length));
        }
        if (tongueTip)
        {
            tongueTip.gameObject.SetActive(out_);
            tongueTip.localPosition = new Vector3(0f, 0f, length);
        }
    }

    public override void Heuristic(in ActionBuffers actionsOut)
    {
        var c = actionsOut.ContinuousActions;
        var d = actionsOut.DiscreteActions;
        if (autopilot)
        {
            Autopilot(out float t, out float p, out bool f);
            c[0] = t; c[1] = p; d[0] = f ? 1 : 0;
            return;
        }
        float turn = 0f, tilt = 0f; bool flick = false;
#if ENABLE_INPUT_SYSTEM
        var kb = Keyboard.current;
        if (kb != null)
        {
            if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) turn -= 0.6f;
            if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) turn += 0.6f;
            if (kb.wKey.isPressed || kb.upArrowKey.isPressed) tilt += 0.6f;
            if (kb.sKey.isPressed || kb.downArrowKey.isPressed) tilt -= 0.6f;
            flick = kb.spaceKey.isPressed;
        }
#else
        turn = Input.GetAxisRaw("Horizontal") * 0.6f;
        tilt = Input.GetAxisRaw("Vertical") * 0.6f;
        flick = Input.GetKey(KeyCode.Space);
#endif
        // one flick per press
        bool fire = flick && !spaceLatch;
        spaceLatch = flick;
        c[0] = turn; c[1] = tilt; d[0] = fire ? 1 : 0;
    }

    /// <summary>Cheats: aims at where the nearest reachable fly will be when the tongue gets there.</summary>
    void Autopilot(out float turn, out float tilt, out bool flick)
    {
        Vector3 m = Mouth;
        float bestCost = float.MaxValue, aimYaw = 0f, aimPitch = 0f, aimDist = 0f;
        bool found = false;
        foreach (var f in pond.Flies)
        {
            if (f.state != FrogPond.FlyState.Buzz) continue;
            Vector3 p = f.pos;
            for (int it = 0; it < 3; it++)
            {
                float tt = windup + (p - m).magnitude / extendSpeed;
                p = f.pos + f.vel * tt;
            }
            Vector3 v = p - m;
            float dist = v.magnitude;
            if (dist > reach * 0.97f) continue;
            float y = Mathf.Atan2(v.x, v.z), pt = Mathf.Atan2(v.y, new Vector2(v.x, v.z).magnitude);
            float cost = Mathf.Abs(Wrap(y - yaw)) + Mathf.Abs(pt - pitch);
            if (cost < bestCost) { bestCost = cost; aimYaw = y; aimPitch = pt; aimDist = dist; found = true; }
        }
        if (!found)
        {
            turn = 0.5f; tilt = Mathf.Clamp((15f * Mathf.Deg2Rad - pitch) * 2f, -1f, 1f); flick = false;
            return;
        }
        float ey = Wrap(aimYaw - yaw), ep = aimPitch - pitch;
        turn = Mathf.Clamp(ey * 6f, -1f, 1f);
        tilt = Mathf.Clamp(ep * 6f, -1f, 1f);
        float tol = Mathf.Atan2(CatchRadius * 0.7f, aimDist);
        flick = Mathf.Abs(ey) < tol && Mathf.Abs(ep) < tol;
    }

    static float Wrap(float a)
    {
        while (a > Mathf.PI) a -= 2f * Mathf.PI;
        while (a < -Mathf.PI) a += 2f * Mathf.PI;
        return a;
    }
}
