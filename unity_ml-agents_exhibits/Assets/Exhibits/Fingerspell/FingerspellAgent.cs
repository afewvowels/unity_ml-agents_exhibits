using UnityEngine;
using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Sensors;

/// <summary>
/// Fingerspell: a wooden mannequin hand learns the ASL fingerspelling alphabet. It's shown a stream of
/// handshapes (random letters, then real words, then J and Z, which are traced in the air) and has to make
/// each one with its 25 joints, in time, without its fingers passing through each other.
///
/// The hand (FingerspellHand.cs) is pure kinematics, so the web page copies it into JavaScript.
///
/// Actions (continuous, 25): a target per joint, −1..1 across its limits. The joint heads there at up to its
///   max speed with a little inertia, so getting from one letter to the next takes planning.
/// Observations (270), positions relative to a point just above the wrist, in units of 15 cm:
///   joint angles (25, −1..1), joint speeds (25, ÷ max speed),
///   the hand now: 10 keypoints (5 fingertips, 5 middle joints) and the palm's normal and up (36),
///   the target now, in 0.25 s and in 0.5 s, the same 36 each (108), so it sees the next letter coming,
///   the target's joint angles now, in 0.25 s and in 0.5 s (75, −1..1, the same scale as its own angles),
///   and how settled the current letter is meant to be (1).
///   The target angles are the "textbook" (from fingerspell-06): 01–05 had only the target keypoints (195
///   observations) and had to work out the joint angles themselves; they never found G and H, and kept
///   losing the forearm letters (P, Q, C, O) when the lessons or the reward changed.
///
/// Reward every step (50 a second):
///   0.02 × grace × match × facing, where match = 0.2 exp(−error / 15 cm) + 0.4 exp(−error / 5 cm)
///   + 0.4 exp(−error / 1 cm) (error = mean keypoint distance) and facing compares the palm's normal and up
///   with the target's. The 15 cm term says "warmer" even from far away (G and H, where the forearm swings,
///   were ~30 cm from everything else and never found until 05); the 5 cm term pays for getting roughly there;
///   the 1 cm term pays for crisp letters. (fingerspell-01 used the 1 cm term alone and learned nothing.) grace ramps 0 → 1 over the first 0.3 s of each letter, so moving
///   between letters isn't punished, only arriving late or sloppy. A perfect 30 s episode is about 25.
///   −smoothCost × mean squared change in actions (no twitching)
///   −collisionCost when two digits overlap more than the target letters themselves do (+3 mm slack)
///
/// Behavior Parameters: Behavior Name Fingerspell, Space Size 270, Stacked 1, Continuous Actions 25
/// (FingerspellSetup sets it from ObsSize: run Create Scene again after changing it).
/// Decision Requester: Decision Period 2, Take Actions Between Decisions ticked. Max Step 1500 (30 s).
///
/// Environment parameters (config/Fingerspell.yaml curriculum):
///   hold_time (s per letter), words (0 = random letters, 1 = real words with Rests between),
///   motion (0 = no J/Z/bounces, 1 = include them), smooth_cost (the twitch cost: tiny while it learns the
///   shapes, larger once it can make them, so the finished hand doesn't jitter), rehearse (in the word lessons,
///   the chance that a random letter is held slowly, so old letters aren't forgotten: 04 lost P and Q).
/// Random letters lean toward the hard ones (G H P Q X, and J Z with motion): about a third come from them.
/// </summary>
public class FingerspellAgent : Agent
{
    public const int ObsSize = 2 * FingerspellHand.JointCount + 4 * Block + 3 * FingerspellHand.JointCount + 1;
    public const int ActionSize = FingerspellHand.JointCount;
    const int Block = FingerspellHand.KeypointCount * 3 + 6;

    [Header("Set up by FingerspellSetup")]
    public TextAsset handshapesJson;
    public FingerspellView view;

    public FingerspellHand hand = new FingerspellHand();

    [Header("Reward")]
    [Tooltip("Wide match (weight 0.2): mean keypoint error (m) at which this term drops to 37%.")]
    public float wideScale = 0.15f;
    [Tooltip("Coarse match (weight 0.4): mean keypoint error (m) at which this term drops to 37%.")]
    public float coarseScale = 0.05f;
    [Tooltip("Fine match (weight 0.4): mean keypoint error (m) at which this term drops to 37%.")]
    public float matchScale = 0.01f;
    [Tooltip("Seconds after a new letter before it counts.")]
    public float grace = 0.3f;
    public float smoothCost = 0.0003f;
    public float collisionCost = 0.01f;
    [Tooltip("Overlap (m) beyond the target letters' own that costs the full collisionCost.")]
    public float collisionScale = 0.01f;

    [Header("Training (overridden by environment parameters)")]
    public float holdTime = 1.6f;
    public bool useWords;
    public bool useMotion;
    [Range(0f, 1f)] public float rehearse;
    [Tooltip("Share of random letters drawn from the hard ones.")]
    [Range(0f, 1f)] public float hardLetterShare = 0.35f;
    const string HardLetters = "GHPQX", HardMotionLetters = "JZ";

    [Header("Exhibit")]
    [Tooltip("Exhibit mode: no episodes, no random letters; FingerspellExhibit says what to spell.")]
    public bool exhibitMode;

    public HandshapeSet Shapes { get; private set; }
    public FingerspellTimeline Timeline { get; } = new FingerspellTimeline();
    /// <summary>Seconds since the timeline started.</summary>
    public float Clock { get; private set; }
    public FingerspellHand.Pose CurrentPose => pose;
    public FingerspellHand.Pose TargetPose => targetPoses[0];

    static readonly float[] Lookahead = { 0f, 0.25f, 0.5f };
    static readonly Vector3 Centre = new Vector3(0f, 0.33f, 0f);
    const float Unit = 0.15f;

    FingerspellHand.Pose pose;
    readonly FingerspellHand.Pose[] targetPoses = new FingerspellHand.Pose[3];
    readonly float[][] targetAngles = { new float[FingerspellHand.JointCount], new float[FingerspellHand.JointCount], new float[FingerspellHand.JointCount] };
    readonly float[] q = new float[FingerspellHand.JointCount];
    readonly float[] actions = new float[ActionSize];
    readonly float[] lastActions = new float[ActionSize];

    static readonly string[] Words =
    {
        "THE", "AND", "YOU", "THAT", "WAS", "FOR", "ARE", "WITH", "HIS", "THEY", "HAVE", "THIS", "FROM", "WORD",
        "WHAT", "SOME", "WERE", "WHEN", "YOUR", "CAN", "SAID", "EACH", "WHICH", "THEIR", "TIME", "WILL", "WAY",
        "ABOUT", "MANY", "THEN", "THEM", "WRITE", "WOULD", "LIKE", "LONG", "MAKE", "THING", "SEE", "HIM", "TWO",
        "LOOK", "MORE", "DAY", "COULD", "COME", "NUMBER", "SOUND", "MOST", "PEOPLE", "WATER", "CALL", "FIRST",
        "WHO", "MAY", "DOWN", "SIDE", "BEEN", "NOW", "FIND", "HELLO", "THANKS", "PLEASE", "SORRY", "FRIEND",
        "FAMILY", "HOUSE", "SCHOOL", "WORK", "HAPPY", "COFFEE", "PIZZA", "MUSIC", "QUIET", "QUICK", "JUMP",
        "JAZZ", "ZOO", "ZERO", "JOKE", "JUICE", "BOOK", "LETTER", "BALL", "BEE", "GOOD", "FOOD", "KEEP",
        "GREEN", "YELLOW", "PURPLE", "BLACK", "WHITE", "ROBOT", "HAND", "SIGN", "SPELL", "LEARN", "TRAIN",
        "AGENT", "UNITY", "MUSEUM", "WOOD", "MAZE", "FOX", "BOX", "SKY", "VIEW", "WAVE", "EXHIBIT", "KEITH",
        "PITTSBURGH", "FACTORIO", "BIPLANE", "SOCCER", "WALKER", "PARKING", "CHAMELEON",
    };

    public override void Initialize()
    {
        pose = FingerspellHand.Pose.Make();
        for (int i = 0; i < targetPoses.Length; i++) targetPoses[i] = FingerspellHand.Pose.Make();
        LoadShapes();
    }

    public void LoadShapes()
    {
        if (!handshapesJson)
        {
            Debug.LogError("[Fingerspell] No Handshapes.json on the agent.", this);
            return;
        }
        Shapes = HandshapeSet.Parse(handshapesJson.text);
    }

    public override void OnEpisodeBegin()
    {
        if (Shapes == null) return;
        if (!exhibitMode)
        {
            var env = Academy.Instance.EnvironmentParameters;
            holdTime = env.GetWithDefault("hold_time", holdTime);
            useWords = env.GetWithDefault("words", useWords ? 1f : 0f) > 0.5f;
            useMotion = env.GetWithDefault("motion", useMotion ? 1f : 0f) > 0.5f;
            smoothCost = env.GetWithDefault("smooth_cost", smoothCost);
            rehearse = env.GetWithDefault("rehearse", rehearse);
            RandomTimeline();
            // Start from a random pose so it learns to get anywhere from anywhere
            for (int i = 0; i < q.Length; i++)
                q[i] = Mathf.Lerp(FingerspellHand.Low[i], FingerspellHand.High[i], Random.Range(0.15f, 0.85f));
            if (Random.value < 0.5f) Shapes.angles[Shapes.IndexOf("Rest")].CopyTo(q, 0);
            hand.SetPose(q);
        }
        Clock = 0f;
        for (int i = 0; i < ActionSize; i++)
            lastActions[i] = FingerspellHand.Normalize(i, hand.angle[i]);
        Refresh();
    }

    /// <summary>Exhibit: spell a message from now on (the hand carries on from wherever it is).</summary>
    public void Spell(string message, float hold)
    {
        if (Shapes == null) LoadShapes();
        Timeline.Spell(Shapes, message, hold);
        Clock = 0f;
    }

    void RandomTimeline()
    {
        Timeline.Clear();
        int rest = Shapes.IndexOf("Rest");
        float total = 32f;
        while (Timeline.End < total)
        {
            if (useWords && Random.value < 0.7f)
            {
                string word = Words[Random.Range(0, Words.Length)];
                if (!useMotion && (word.Contains("J") || word.Contains("Z") || HasDouble(word))) continue;
                AppendWord(word);
                if (rest >= 0) Timeline.Add(rest, ' ', holdTime * Random.Range(0.5f, 1f));
            }
            else
            {
                char c = PickLetter();
                var motion = c == 'J' ? FingerspellTimeline.Motion.J : c == 'Z' ? FingerspellTimeline.Motion.Z : FingerspellTimeline.Motion.None;
                // In the word lessons, some letters are held slowly, as in the first lesson, so it keeps them
                float hold = useWords && Random.value < rehearse ? Mathf.Max(holdTime * 1.6f, 1.4f) : holdTime;
                float d = hold * Random.Range(0.75f, 1.25f) * (motion == FingerspellTimeline.Motion.None ? 1f : 1.8f);
                Timeline.Add(Shapes.IndexOf(c.ToString()), c, d, motion);
            }
        }
    }

    /// <summary>A random letter, about a third of the time one of the hard ones.</summary>
    char PickLetter()
    {
        string hard = useMotion ? HardLetters + HardMotionLetters : HardLetters;
        if (Random.value < hardLetterShare) return hard[Random.Range(0, hard.Length)];
        char c;
        do c = (char)('A' + Random.Range(0, 26));
        while (!useMotion && (c == 'J' || c == 'Z'));
        return c;
    }

    void AppendWord(string word)
    {
        char prev = '\0';
        foreach (char c in word)
        {
            var m = c == 'J' ? FingerspellTimeline.Motion.J : c == 'Z' ? FingerspellTimeline.Motion.Z
                  : c == prev ? FingerspellTimeline.Motion.Bounce : FingerspellTimeline.Motion.None;
            float d = holdTime * Random.Range(0.8f, 1.2f) * (m == FingerspellTimeline.Motion.J || m == FingerspellTimeline.Motion.Z ? 1.8f : 1f);
            Timeline.Add(Shapes.IndexOf(c.ToString()), c, d, m);
            prev = c;
        }
    }

    static bool HasDouble(string w)
    {
        for (int i = 1; i < w.Length; i++) if (w[i] == w[i - 1]) return true;
        return false;
    }

    /// <summary>Recompute the hand's pose and the target poses (now and ahead) for the current clock.</summary>
    void Refresh()
    {
        FingerspellHand.Solve(hand.angle, ref pose);
        for (int k = 0; k < Lookahead.Length; k++)
        {
            Timeline.TargetAt(Shapes, Clock + Lookahead[k], q);
            q.CopyTo(targetAngles[k], 0);
            FingerspellHand.Solve(q, ref targetPoses[k]);
        }
    }

    /// <summary>0 at the start of a letter, 1 once it's meant to be formed.</summary>
    public float Settled
    {
        get
        {
            int i = Timeline.IndexAt(Clock);
            if (i < 0) return 0f;
            return Mathf.Clamp01((Clock - Timeline.entries[i].start) / grace);
        }
    }

    public override void CollectObservations(VectorSensor sensor)
    {
        if (Shapes == null) { sensor.AddObservation(new float[ObsSize]); return; }
        for (int i = 0; i < FingerspellHand.JointCount; i++)
            sensor.AddObservation(FingerspellHand.Normalize(i, hand.angle[i]));
        for (int i = 0; i < FingerspellHand.JointCount; i++)
            sensor.AddObservation(hand.speed[i] / FingerspellHand.MaxSpeed[i]);
        AddPose(sensor, pose);
        foreach (var t in targetPoses) AddPose(sensor, t);
        foreach (var t in targetAngles)
            for (int i = 0; i < FingerspellHand.JointCount; i++)
                sensor.AddObservation(FingerspellHand.Normalize(i, t[i]));
        sensor.AddObservation(Settled);
    }

    static void AddPose(VectorSensor sensor, in FingerspellHand.Pose p)
    {
        foreach (var k in p.keypoints) sensor.AddObservation((k - Centre) / Unit);
        sensor.AddObservation(p.palmNormal);
        sensor.AddObservation(p.palmUp);
    }

    public override void OnActionReceived(ActionBuffers actionBuffers)
    {
        if (Shapes == null) return;
        var a = actionBuffers.ContinuousActions;
        if (a.Length < ActionSize) return;
        float change = 0f;
        for (int i = 0; i < ActionSize; i++)
        {
            actions[i] = Mathf.Clamp(a[i], -1f, 1f);
            float d = actions[i] - lastActions[i];
            change += d * d;
            lastActions[i] = actions[i];
        }
        hand.SetTargets(actions);
        float dt = Time.fixedDeltaTime;
        hand.Step(dt);
        Clock += dt;
        Refresh();

        // ---- Reward ----
        var target = targetPoses[0];
        float err = 0f;
        for (int k = 0; k < FingerspellHand.KeypointCount; k++)
            err += (pose.keypoints[k] - target.keypoints[k]).magnitude;
        err /= FingerspellHand.KeypointCount;
        float match = 0.2f * Mathf.Exp(-err / wideScale) + 0.4f * Mathf.Exp(-err / coarseScale) + 0.4f * Mathf.Exp(-err / matchScale);
        float facing = Mathf.Pow((Vector3.Dot(pose.palmNormal, target.palmNormal) + 1f) * 0.5f, 2f)
                     * (Vector3.Dot(pose.palmUp, target.palmUp) + 1f) * 0.5f;
        float settled = Settled;
        AddReward(0.02f * settled * match * facing);
        AddReward(-smoothCost * change / ActionSize);

        float allowed = AllowedOverlap() + 0.003f;
        float over = FingerspellHand.Overlap(pose) - allowed;
        if (over > 0f) AddReward(-collisionCost * Mathf.Clamp01(over / collisionScale));

        LastMatch = match * facing;
    }

    /// <summary>match × facing on the last step, 0..1 (for the exhibit's readout).</summary>
    public float LastMatch { get; private set; }

    float AllowedOverlap()
    {
        int i = Timeline.IndexAt(Clock);
        if (i < 0) return 0f;
        float a = Shapes.overlap[Timeline.entries[i].shape];
        if (i > 0) a = Mathf.Max(a, Shapes.overlap[Timeline.entries[i - 1].shape]);
        return a;
    }

    void LateUpdate()
    {
        if (view) view.Show(pose, targetPoses[0]);
    }

    /// <summary>
    /// Heuristic (Behavior Type: Heuristic Only): asks for exactly the target 0.1 s ahead, which is what a
    /// perfect signer would do. Use it to check the handshapes and timing before training. The reward it gets
    /// is about the best a brain can do.
    /// </summary>
    public override void Heuristic(in ActionBuffers actionsOut)
    {
        var a = actionsOut.ContinuousActions;
        if (Shapes == null) return;
        Timeline.TargetAt(Shapes, Clock + 0.1f, q);
        for (int i = 0; i < ActionSize && i < a.Length; i++)
            a[i] = FingerspellHand.Normalize(i, q[i]);
    }
}
