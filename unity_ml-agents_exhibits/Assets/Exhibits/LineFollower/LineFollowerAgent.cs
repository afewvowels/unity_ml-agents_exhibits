using UnityEngine;
using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Policies;
using Unity.MLAgents.Sensors;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// Line Follower: a two-wheeled rover that follows black tape on a white floor using only a camera.
/// Robot, track and rewards match sim/line_follower/line_core.js (keep them in step).
///
/// Observations: the Eye camera (Camera Sensor, 64 x 48 grayscale) plus 2 numbers: its own wheel
/// speeds -1..1 (what its motors are doing, the way a real robot knows).
/// Actions (continuous, 2): left wheel, right wheel, -1..1 (x 1 m/s). Both forward drives straight,
/// left faster turns right.
///
/// Behavior Parameters: Behavior Name LineFollower, Space Size 2, Stacked Vectors 1,
///   Continuous Actions 2, Discrete Branches 0.
/// Camera Sensor: the Eye camera, Width 64, Height 48, Grayscale ticked, Observation Stacks 1.
/// Decision Requester: Decision Period 2 (25 decisions a second), Take Actions Between Decisions ticked.
/// Max Step: 3000 (a minute). Running out is "time's up", not a failure.
///
/// IMPORTANT: a camera agent sees nothing in a headless build. Train with: .\train.ps1 ... -Graphics
///
/// Heuristic: W/S both wheels, A/D steer. Tick Autopilot for a scripted follower that cheats (it reads
/// the track, not the camera) to check the scene.
/// Curriculum (config/LineFollower.yaml) sets: difficulty. Without a trainer it uses Default Difficulty.
/// Exhibits > Create Scene > Line Follower builds the whole scene and prefab.
/// </summary>
public class LineFollowerAgent : Agent
{
    public LineTrack track;
    [Tooltip("Optional: spun by the wheel speeds.")]
    public Transform leftWheel, rightWheel;

    [Header("Robot")]
    public float wheelBase = 0.3f;
    public float maxSpeed = 1f;
    public float wheelRadius = 0.045f;

    [Header("Episode")]
    [Range(0f, 1f)] public float defaultDifficulty = 1f;
    [Tooltip("The robot's centre this far from the line ends the run.")]
    public float lostDistance = 0.25f;

    [Header("Rewards")]
    [Tooltip("Per metre along the line, scaled down the further it is from the line.")]
    public float progressReward = 0.1f;
    public float lostPenalty = -1f;
    [Tooltip("Per unit of wheel command change between decisions. Keeps it smooth instead of twitchy.")]
    public float actionChangePenalty = 0.002f;

    [Header("Heuristic")]
    public bool autopilot = false;
    public float autopilotLookAhead = 0.35f;

    public const int ObsSize = 2;

    float x, y, h, vl, vr;
    int hint, dir;
    float lastS;
    readonly float[] lastAction = new float[2];
    System.Random rand;

    public float Metres { get; private set; }
    public int Losses { get; private set; }

    public override void Initialize()
    {
        if (!track) Debug.LogError("[LineFollower] Assign the Track.", this);
        var bp = GetComponent<BehaviorParameters>();
        if (bp)
        {
            if (bp.BrainParameters.VectorObservationSize != ObsSize)
                Debug.LogError($"[LineFollower] Vector Observation Space Size should be {ObsSize}.", this);
            var spec = bp.BrainParameters.ActionSpec;
            if (spec.NumContinuousActions != 2 || spec.NumDiscreteActions != 0)
                Debug.LogError("[LineFollower] Actions should be 2 continuous (left, right wheel) and no discrete branches.", this);
        }
        if (!GetComponent<CameraSensorComponent>())
            Debug.LogError("[LineFollower] Add a Camera Sensor using the Eye camera (64 x 48, grayscale).", this);
        rand = new System.Random(Random.Range(1, int.MaxValue));
    }

    public override void OnEpisodeBegin()
    {
        float difficulty = Academy.Instance.EnvironmentParameters.GetWithDefault("difficulty", defaultDifficulty);
        track.Generate(difficulty, rand);
        var s = track.S;
        int n = LineTrack.Samples;

        // Start on the line, facing along it one way or the other, a little off and turned.
        dir = rand.NextDouble() < 0.5 ? 1 : -1;
        int i = rand.Next(n), j = (i + 1) % n;
        float tx = track.Xs[j] - track.Xs[i], ty = track.Ys[j] - track.Ys[i];
        float tl = Mathf.Sqrt(tx * tx + ty * ty);
        tx /= tl; ty /= tl;
        if (dir < 0) { tx = -tx; ty = -ty; }
        float side = (float)(rand.NextDouble() * 2 - 1) * s.startJitter;
        x = track.Xs[i] + ty * side;
        y = track.Ys[i] - tx * side;
        h = Wrap(Mathf.Atan2(tx, ty) + (float)(rand.NextDouble() * 2 - 1) * s.startAngle * Mathf.Deg2Rad);
        vl = vr = 0f;
        track.Nearest(x, y, i, out hint, out lastS, out _);
        Metres = 0f;
        System.Array.Clear(lastAction, 0, 2);
        ApplyTransform(0f);
    }

    public override void CollectObservations(VectorSensor sensor)
    {
        sensor.AddObservation(vl / maxSpeed);
        sensor.AddObservation(vr / maxSpeed);
    }

    public override void OnActionReceived(ActionBuffers actions)
    {
        var a = actions.ContinuousActions;
        float left = Mathf.Clamp(a[0], -1f, 1f), right = Mathf.Clamp(a[1], -1f, 1f);
        // zero between decisions, when the action repeats
        AddReward(-actionChangePenalty * (Mathf.Abs(left - lastAction[0]) + Mathf.Abs(right - lastAction[1])));
        lastAction[0] = left; lastAction[1] = right;

        float dt = Time.fixedDeltaTime;
        vl = left * maxSpeed;
        vr = right * maxSpeed;
        float v = (vl + vr) * 0.5f, w = (vl - vr) / wheelBase; // left faster turns right
        h = Wrap(h + w * dt);
        x += Mathf.Sin(h) * v * dt;
        y += Mathf.Cos(h) * v * dt;

        track.Nearest(x, y, hint, out hint, out float sNow, out float offset);
        float ds = sNow - lastS;
        if (ds > track.Length * 0.5f) ds -= track.Length;
        if (ds < -track.Length * 0.5f) ds += track.Length;
        ds *= dir;
        lastS = sNow;
        float centred = Mathf.Max(0f, 1f - offset / lostDistance);
        AddReward(progressReward * ds * (ds > 0f ? centred : 1f)); // backing up costs the full amount
        Metres += ds;

        ApplyTransform(dt);

        if (offset > lostDistance)
        {
            Losses++;
            AddReward(lostPenalty);
            Academy.Instance.StatsRecorder.Add("LineFollower/Metres", Metres);
            EndEpisode();
        }
        else if (StepCount >= MaxStep - 1 && MaxStep > 0)
        {
            Academy.Instance.StatsRecorder.Add("LineFollower/Metres", Metres);
        }
    }

    public override void Heuristic(in ActionBuffers actionsOut)
    {
        var a = actionsOut.ContinuousActions;
        if (autopilot)
        {
            // pure pursuit on a point a little way along the line (reads the track, not the camera)
            int ahead = Mathf.RoundToInt(autopilotLookAhead / (track.Length / LineTrack.Samples)) * dir;
            int k = ((hint + ahead) % LineTrack.Samples + LineTrack.Samples) % LineTrack.Samples;
            float want = Mathf.Atan2(track.Xs[k] - x, track.Ys[k] - y);
            float err = Wrap(want - h);
            float baseSpeed = 0.7f * (1f - Mathf.Min(0.7f, Mathf.Abs(err)));
            float steer = Mathf.Clamp(err * 1.2f, -1f, 1f);
            a[0] = baseSpeed + steer;
            a[1] = baseSpeed - steer;
            return;
        }
        float fwd = 0f, turn = 0f;
#if ENABLE_INPUT_SYSTEM
        var kb = Keyboard.current;
        if (kb != null)
        {
            if (kb.wKey.isPressed || kb.upArrowKey.isPressed) fwd += 0.8f;
            if (kb.sKey.isPressed || kb.downArrowKey.isPressed) fwd -= 0.5f;
            if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) turn -= 0.4f;
            if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) turn += 0.4f;
        }
#else
        fwd = Input.GetAxisRaw("Vertical") * 0.8f;
        turn = Input.GetAxisRaw("Horizontal") * 0.4f;
#endif
        a[0] = fwd + turn;
        a[1] = fwd - turn;
    }

    void ApplyTransform(float dt)
    {
        Transform tt = track.transform;
        transform.SetPositionAndRotation(tt.TransformPoint(new Vector3(x, 0f, y)),
            tt.rotation * Quaternion.Euler(0f, h * Mathf.Rad2Deg, 0f));
        float k = Mathf.Rad2Deg / wheelRadius * dt;
        if (leftWheel) leftWheel.Rotate(vl * k, 0f, 0f, Space.Self);
        if (rightWheel) rightWheel.Rotate(vr * k, 0f, 0f, Space.Self);
    }

    static float Wrap(float a)
    {
        while (a > Mathf.PI) a -= 2f * Mathf.PI;
        while (a < -Mathf.PI) a += 2f * Mathf.PI;
        return a;
    }
}
