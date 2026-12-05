using UnityEngine;
using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Policies;
using Unity.MLAgents.Sensors;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// Chameleon: every body part starts a different random color, and the agent
/// nudges each part's RGB until the whole chameleon matches the target color.
///
/// N = number of Body Renderers (head, body, legs, tail...).
/// Behavior Parameters (Inspector):
///   Behavior Name: Chameleon
///   Vector Observation > Space Size: 3 + 3*N      (e.g. 6 parts -> 21)
///   Actions > Discrete Branches: 3*N, each Branch Size: 3   (e.g. 6 parts -> 18)
///     per part: R, G, B branches; 0 = down, 1 = stay, 2 = up
/// The console tells you the exact numbers if they don't match.
/// Also add a Decision Requester (Decision Period 1) and set Max Step on this agent to ~1500.
/// For the website build, tick Behavior Parameters > Deterministic Inference to cut flicker.
///
/// Website buttons: RandomizeTarget() for a new target, ScrambleBody() to re-randomize the parts.
/// NOTE: the trained model only works with the same number of parts it was trained with.
/// </summary>
public class ChameleonAgent : Agent
{
    [Header("Renderers")]
    [Tooltip("Every body part to tint (head, body, limbs, tail...). Leave out eyes and the branch.")]
    public Renderer[] bodyRenderers;
    [Tooltip("The platform / swatch showing the color to match.")]
    public Renderer targetRenderer;

    [Header("Tuning")]
    [Tooltip("How far one channel moves per decision.")]
    public float colorStep = 0.02f;
    [Tooltip("RGB distance that counts as a match (every part must be this close).")]
    public float matchDistance = 0.04f;
    [Tooltip("During training, pick a new target after holding a full match this many steps.")]
    public int holdStepsToRetarget = 25;
    [Tooltip("Small cost per step so it hurries.")]
    public float stepPenalty = 0.001f;
    [Tooltip("Bonus per step when parts are matched AND holding still. Curves upward: " +
             "(stillParts / N)^2, so each extra settled part is worth more than the last.")]
    public float stillBonus = 0.02f;
    [Tooltip("Extra bonus per step when EVERY part is matched and holding still.")]
    public float perfectBonus = 0.01f;
    [Tooltip("Cost for each color channel that moves this step, so needless wiggling isn't free.")]
    public float effortCost = 0.0005f;
    [Tooltip("During training, force a new target after this many steps even without a full match.")]
    public int retargetEverySteps = 400;

    [Header("Display (website only)")]
    [Tooltip("Smooths the colors you SEE toward the agent's real colors. 0 = off. " +
             "Purely visual; ignored while training.")]
    public float displaySmoothing = 8f;

    Color[] parts;
    Color target;
    Color[] shownParts;
    Color shownTarget;
    int heldSteps;
    int stepsSinceTarget;
    MaterialPropertyBlock block;
    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor"); // URP Lit / Unlit
    static readonly int ColorId = Shader.PropertyToID("_Color");         // Built-in fallback

    int PartCount => bodyRenderers != null ? bodyRenderers.Length : 0;

    public bool IsMatched
    {
        get
        {
            if (parts == null) return false;
            foreach (var p in parts)
                if (ColorDistance(p, target) >= matchDistance) return false;
            return true;
        }
    }

    public override void Initialize()
    {
        parts = new Color[PartCount];
        shownParts = new Color[PartCount];
        CheckBehaviorParameters();
        if (MaxStep <= 0)
        {
            Debug.LogWarning("[Chameleon] Max Step is 0, so episodes never end and the target only changes " +
                             "on a full match. Set Max Step to ~1500 on the agent.", this);
        }
    }

    public override void OnEpisodeBegin()
    {
        target = RandomColor();
        ScrambleBody();
        SnapDisplay();
    }

    bool SmoothingActive => displaySmoothing > 0f && !Academy.Instance.IsCommunicatorOn;

    void Update()
    {
        if (!SmoothingActive || shownParts == null) return;

        // Frame-rate independent ease toward the real colors
        float t = 1f - Mathf.Exp(-displaySmoothing * Time.deltaTime);
        for (int i = 0; i < PartCount; i++)
        {
            shownParts[i] = Color.Lerp(shownParts[i], parts[i], t);
            Tint(bodyRenderers[i], shownParts[i]);
        }
        shownTarget = Color.Lerp(shownTarget, target, t);
        Tint(targetRenderer, shownTarget);
    }

    void SnapDisplay()
    {
        for (int i = 0; i < PartCount; i++) shownParts[i] = parts[i];
        shownTarget = target;
        TintAll(shownParts, shownTarget);
    }

    /// <summary>Hook this up to the "Randomize" button.</summary>
    public void RandomizeTarget() => SetTarget(RandomColor());

    public void SetTarget(Color color)
    {
        target = new Color(color.r, color.g, color.b, 1f);
        heldSteps = 0;
        stepsSinceTarget = 0;
        ApplyColors();
    }

    /// <summary>Give every body part its own random color.</summary>
    public void ScrambleBody()
    {
        for (int i = 0; i < parts.Length; i++) parts[i] = RandomColor();
        heldSteps = 0;
        stepsSinceTarget = 0;
        ApplyColors();
    }

    public override void CollectObservations(VectorSensor sensor)
    {
        // 3 + 3*N observations, all already in 0..1
        sensor.AddObservation(new Vector3(target.r, target.g, target.b));
        foreach (var p in parts)
            sensor.AddObservation(new Vector3(p.r, p.g, p.b));
    }

    public override void OnActionReceived(ActionBuffers actions)
    {
        var a = actions.DiscreteActions;
        if (a.Length < parts.Length * 3) return; // Behavior Parameters not set up yet (see the [Chameleon] error)
        float before = AverageDistance();
        int movedChannels = 0;
        int stillMatchedParts = 0;

        for (int i = 0; i < parts.Length; i++)
        {
            int r = a[i * 3], g = a[i * 3 + 1], b = a[i * 3 + 2];
            int moved = (r != 1 ? 1 : 0) + (g != 1 ? 1 : 0) + (b != 1 ? 1 : 0);
            movedChannels += moved;

            var p = parts[i];
            p.r = Mathf.Clamp01(p.r + (r - 1) * colorStep);
            p.g = Mathf.Clamp01(p.g + (g - 1) * colorStep);
            p.b = Mathf.Clamp01(p.b + (b - 1) * colorStep);
            parts[i] = p;

            if (moved == 0 && ColorDistance(p, target) < matchDistance)
                stillMatchedParts++;
        }
        ApplyColors();

        // Reward progress toward the target (negative if parts drift away)
        AddReward(before - AverageDistance());
        // Settled parts: bonus curves upward, plus a jackpot when the whole chameleon is settled
        float settled = parts.Length > 0 ? (float)stillMatchedParts / parts.Length : 0f;
        AddReward(stillBonus * settled * settled);
        if (parts.Length > 0 && stillMatchedParts == parts.Length) AddReward(perfectBonus);
        AddReward(-effortCost * movedChannels);
        AddReward(-stepPenalty);

        heldSteps = IsMatched ? heldSteps + 1 : 0;
        stepsSinceTarget++;

        // While training, keep it busy (like a visitor pressing the buttons)
        if (Academy.Instance.IsCommunicatorOn &&
            (heldSteps >= holdStepsToRetarget || stepsSinceTarget >= retargetEverySteps))
        {
            RandomizeTarget();
            if (Random.value < 0.5f) ScrambleBody();
        }
    }

    /// <summary>Drive it by hand to test (Behavior Type: Heuristic Only).
    /// Q/A = red up/down, W/S = green, E/D = blue, applied to every part.</summary>
    public override void Heuristic(in ActionBuffers actionsOut)
    {
        var a = actionsOut.DiscreteActions;
        int r = Axis(KeyDown("q"), KeyDown("a"));
        int g = Axis(KeyDown("w"), KeyDown("s"));
        int b = Axis(KeyDown("e"), KeyDown("d"));
        for (int i = 0; i + 2 < a.Length; i += 3)
        {
            a[i] = r;
            a[i + 1] = g;
            a[i + 2] = b;
        }
    }

    static int Axis(bool up, bool down) => up ? 2 : down ? 0 : 1;

    static bool KeyDown(string key)
    {
#if ENABLE_INPUT_SYSTEM
        var kb = Keyboard.current;
        if (kb == null) return false;
        return key switch
        {
            "q" => kb.qKey.isPressed,
            "a" => kb.aKey.isPressed,
            "w" => kb.wKey.isPressed,
            "s" => kb.sKey.isPressed,
            "e" => kb.eKey.isPressed,
            "d" => kb.dKey.isPressed,
            _ => false
        };
#else
        return Input.GetKey(key);
#endif
    }

    void CheckBehaviorParameters()
    {
        var bp = GetComponent<BehaviorParameters>();
        if (bp == null) return;

        int n = PartCount;
        int expectedObs = 3 + 3 * n;
        int expectedBranches = 3 * n;
        var brain = bp.BrainParameters;
        var branches = brain.ActionSpec.BranchSizes;

        bool branchesOk = branches != null && branches.Length == expectedBranches;
        if (branchesOk)
            foreach (var size in branches)
                if (size != 3) branchesOk = false;

        if (brain.VectorObservationSize != expectedObs || !branchesOk)
        {
            Debug.LogError(
                $"[Chameleon] {n} body parts means Behavior Parameters should be: " +
                $"Vector Observation Space Size = {expectedObs}, " +
                $"Discrete Branches = {expectedBranches} (each Branch Size 3). " +
                $"Currently: Space Size = {brain.VectorObservationSize}, " +
                $"Branches = {(branches == null ? 0 : branches.Length)}.", this);
        }
    }

    // MaterialPropertyBlock tints each renderer without creating material copies,
    // so every training copy of the chameleon can show its own colors.
    void ApplyColors()
    {
        if (SmoothingActive) return; // Update() eases the displayed colors instead
        TintAll(parts, target);
    }

    void TintAll(Color[] bodyColors, Color targetColor)
    {
        for (int i = 0; i < PartCount; i++) Tint(bodyRenderers[i], bodyColors[i]);
        Tint(targetRenderer, targetColor);
    }

    void Tint(Renderer r, Color c)
    {
        if (!r) return;
        block ??= new MaterialPropertyBlock();
        r.GetPropertyBlock(block);
        block.SetColor(BaseColorId, c);
        block.SetColor(ColorId, c);
        r.SetPropertyBlock(block);
    }

    float AverageDistance()
    {
        if (parts.Length == 0) return 0f;
        float sum = 0f;
        foreach (var p in parts) sum += ColorDistance(p, target);
        return sum / parts.Length;
    }

    static Color RandomColor() => new Color(Random.value, Random.value, Random.value, 1f);

    static float ColorDistance(Color x, Color y)
    {
        float dr = x.r - y.r, dg = x.g - y.g, db = x.b - y.b;
        return Mathf.Sqrt(dr * dr + dg * dg + db * db);
    }
}
