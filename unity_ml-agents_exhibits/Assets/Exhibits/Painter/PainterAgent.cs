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
/// Painter: copies a generated landscape onto a blank 36 x 64 canvas, one blocky stroke at a time, with a
/// limited number of strokes. It paints in palette slots, so the finished painting can be shown in any
/// palette afterwards (and, because strokes are shapes, drawn at any size: a 1080 x 1920 wallpaper).
/// Rules match sim/painter/painter_core.py (keep them in step).
///
/// Observations: PainterSensorComponent (17 x 64 x 36: target slots, canvas slots, what's still wrong)
/// plus 804 numbers: strokes left / budget, strokes left / 96, budget / 96, the scene's complexity
/// (it needs the actual counts as well as the fraction: with 4 strokes it should block in the big shapes,
/// with 90 it can afford the trees), then the "still needed" profiles: for each slot, per row (64) then per
/// column (36), the fraction of that row's / column's pixels where the target has the slot and the canvas
/// doesn't yet. Boxes are axis-aligned, so the profiles line up one-to-one with the row and column picks.
/// (painter-02 had only the picture, through the "simple" CNN, which shrinks it to about 6 x 3: it learned
/// sky and ground but levelled off at 0.67 on Glow, exactly the sky-and-ground-only score, never placing
/// the thin glow band, clouds or sun.)
/// Actions: 6 discrete branches: shape (3: rectangle, ellipse, upward triangle), slot (8), and the box on a
/// 2-pixel grid: two columns (18 each) and two rows (32 each), in any order.
/// Slot mask: only slots some pixel still needs (the target has it there and the canvas doesn't) are allowed,
/// so a paint it's finished with is put away. (painter-01 had continuous box edges and no mask: its box
/// outputs ran off past the clip, every stroke covered the whole canvas, and it settled on painting
/// everything sky, 0.52, which is exactly the sky-only score.)
/// Reward: after each stroke, the change in score. Score = the summed worth of matching pixels; half the
/// worth is spread evenly over the pixels, half evenly over the slots in the target, so small things (a sun,
/// a tree) count. A perfect painting totals 1.0. Painting over a right pixel with a wrong one costs it back.
/// The episode ends when the budget's spent. The budget is the visitor's slider on the exhibit: in training
/// it's sampled each painting, 0.35x to 2x the lesson's typical budget (8 strokes at complexity 0 up to 48
/// at 1), clamped to 3..96, so the brain learns to plan for any of them. Budget Override fixes it by hand.
///
/// Behavior Parameters: Behavior Name Painter, Space Size 804, Stacked Vectors 1,
///   Continuous Actions 0, Discrete Branches 6: sizes 3, 8, 18, 18, 32, 32.
/// No Decision Requester: it asks for a decision itself every physics step while a trainer is connected,
/// and slows down to watchable strokes when it isn't. Max Step 0.
///
/// Heuristic: tick Autopilot to replay the generator's own strokes (a perfect painting, to check the
/// scene); untick it for random scribbles (about what an untrained brain scores). P = new palette,
/// Up / Down doubles or halves the budget from the next painting.
/// Curriculum (config/Painter.yaml) sets: complexity. Without a trainer it uses Default Complexity.
/// Exhibits > Create Scene > Painter builds the whole scene and prefab.
/// </summary>
public class PainterAgent : Agent
{
    [Header("Display (skipped in headless builds)")]
    public Renderer targetView;
    public Renderer canvasView;

    [Header("Episode")]
    [Range(0f, 1f)] public float defaultComplexity = 1f;
    [Tooltip("Strokes per painting, like the exhibit's slider (3..96). 0 = sample it the way training does.")]
    [Range(0, PainterScenes.MaxBudget)] public int budgetOverride = 0;
    [Tooltip("Seconds between strokes when no trainer is connected, and the pause on a finished painting.")]
    public float watchStroke = 0.15f, watchPause = 2f;

    [Header("Heuristic")]
    public bool autopilot = true;

    public const int ObsSize = 4 + PainterScenes.Slots * (PainterScenes.H + PainterScenes.W);

    // Read by PainterSensor; allocated here so they exist before the sensor is created.
    public readonly int[] Target = new int[PainterScenes.Pixels];
    public readonly int[] Canvas = new int[PainterScenes.Pixels];
    readonly double[] worth = new double[PainterScenes.Pixels];
    readonly bool[] present = new bool[PainterScenes.Slots];
    readonly List<PainterScenes.Stroke> scene = new List<PainterScenes.Stroke>();
    readonly int[] autoAction = new int[4];
    readonly bool[] need = new bool[PainterScenes.Slots];
    static readonly int[] Branches = { PainterScenes.Shapes, PainterScenes.Slots,
        PainterScenes.GX, PainterScenes.GX, PainterScenes.GY, PainterScenes.GY };

    public readonly List<PainterScenes.Stroke> Painted = new List<PainterScenes.Stroke>();
    public float Complexity { get; private set; }
    public int BudgetLeft { get; private set; }
    public double Score { get; private set; }
    int budget, wasted;
    public int Budget => budget;

    System.Random rand;
    Color[] palette;
    Texture2D targetTex, canvasTex;
    Color32[] buf;
    bool display;
    float timer;
    bool finished;

    public override void Initialize()
    {
        var bp = GetComponent<BehaviorParameters>();
        if (bp)
        {
            if (bp.BrainParameters.VectorObservationSize != ObsSize)
                Debug.LogError($"[Painter] Vector Observation Space Size should be {ObsSize}.", this);
            var spec = bp.BrainParameters.ActionSpec;
            bool ok = spec.NumContinuousActions == 0 && spec.NumDiscreteActions == Branches.Length;
            for (int i = 0; ok && i < Branches.Length; i++) ok = spec.BranchSizes[i] == Branches[i];
            if (!ok) Debug.LogError("[Painter] Actions should be 0 continuous and 6 discrete branches: 3, 8, 18, 18, 32, 32. " +
                                    "Rerun Exhibits > Create Scene > Painter.", this);
        }
        if (!GetComponent<PainterSensorComponent>())
            Debug.LogError("[Painter] Add a PainterSensorComponent.", this);
        if (GetComponent<DecisionRequester>())
            Debug.LogWarning("[Painter] Remove the Decision Requester: the agent asks for its own decisions.", this);

        rand = new System.Random(Random.Range(1, int.MaxValue));
        display = !Application.isBatchMode && (targetView || canvasView);
        if (display)
        {
            targetTex = MakeTex(); canvasTex = MakeTex();
            buf = new Color32[PainterScenes.Pixels];
            if (targetView) targetView.material.mainTexture = targetTex;
            if (canvasView) canvasView.material.mainTexture = canvasTex;
        }
    }

    static Texture2D MakeTex() => new Texture2D(PainterScenes.W, PainterScenes.H, TextureFormat.RGBA32, false)
    {
        filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp
    };

    public override void OnEpisodeBegin()
    {
        Complexity = Academy.Instance.EnvironmentParameters.GetWithDefault("complexity", defaultComplexity);
        PainterScenes.Make(Complexity, rand, scene);
        PainterScenes.Render(scene, Target);
        PainterScenes.Weights(Target, worth, present);
        System.Array.Fill(Canvas, PainterScenes.Unpainted);
        Painted.Clear();
        budget = BudgetLeft = budgetOverride > 0
            ? Mathf.Clamp(budgetOverride, PainterScenes.MinBudget, PainterScenes.MaxBudget)
            : PainterScenes.SampleBudget(Complexity, rand);
        Score = 0; wasted = 0;
        finished = false;
        palette = PainterScenes.Palette(rand);
        Redraw(true);
    }

    public override void CollectObservations(VectorSensor sensor)
    {
        sensor.AddObservation(BudgetLeft / (float)budget);
        sensor.AddObservation(BudgetLeft / (float)PainterScenes.MaxBudget);
        sensor.AddObservation(budget / (float)PainterScenes.MaxBudget);
        sensor.AddObservation(Complexity);

        // "Still needed" profiles, slot-major: rows then columns. Must match profiles() in painter_core.py.
        const int W = PainterScenes.W, H = PainterScenes.H;
        for (int k = 0; k < PainterScenes.Slots; k++)
        {
            System.Array.Clear(colCount, 0, W);
            for (int y = 0; y < H; y++)
            {
                int n = 0;
                for (int x = 0; x < W; x++)
                {
                    int i = y * W + x;
                    if (Target[i] == k && Canvas[i] != k) { n++; colCount[x]++; }
                }
                sensor.AddObservation(n / (float)W);
            }
            for (int x = 0; x < W; x++) sensor.AddObservation(colCount[x] / (float)H);
        }
    }
    readonly int[] colCount = new int[PainterScenes.W];

    public override void WriteDiscreteActionMask(IDiscreteActionMask mask)
    {
        int n = NeededSlots();
        for (int s = 0; s < PainterScenes.Slots; s++)
        {
            // Once the canvas is perfect nothing is needed; then allow the target's slots (any stroke scores <= 0).
            bool on = n > 0 ? need[s] : present[s];
            if (!on) mask.SetActionEnabled(1, s, false);
        }
    }

    /// <summary>Fills need[]: slots that some pixel still needs. Returns how many.</summary>
    int NeededSlots()
    {
        System.Array.Clear(need, 0, need.Length);
        int n = 0;
        for (int i = 0; i < PainterScenes.Pixels; i++)
        {
            int t = Target[i];
            if (Canvas[i] != t && !need[t]) { need[t] = true; n++; }
        }
        return n;
    }

    public override void OnActionReceived(ActionBuffers actions)
    {
        if (BudgetLeft <= 0) return;
        var d = actions.DiscreteActions;
        var st = PainterScenes.FromAction(d[2], d[3], d[4], d[5], d[0], d[1]);

        // Paint and score the change in one pass
        double delta = 0;
        for (int y = 0; y < PainterScenes.H; y++)
        {
            double cv = (y + 0.5) / PainterScenes.H;
            for (int x = 0; x < PainterScenes.W; x++)
            {
                if (!PainterScenes.Covers(st, (x + 0.5) / PainterScenes.W, cv)) continue;
                int i = y * PainterScenes.W + x;
                bool was = Canvas[i] == Target[i];
                Canvas[i] = st.slot;
                bool now = st.slot == Target[i];
                if (was != now) delta += now ? worth[i] : -worth[i];
            }
        }
        Score += delta;
        if (delta <= 1e-9) wasted++;
        AddReward((float)delta);
        Painted.Add(st);
        BudgetLeft--;
        Redraw(false);

        if (BudgetLeft <= 0)
        {
            int match = 0;
            for (int i = 0; i < PainterScenes.Pixels; i++) if (Canvas[i] == Target[i]) match++;
            var stats = Academy.Instance.StatsRecorder;
            stats.Add("Painter/Score", (float)Score);
            stats.Add("Painter/Match", match / (float)PainterScenes.Pixels);
            stats.Add("Painter/Wasted Strokes", wasted / (float)budget);
            stats.Add("Painter/Budget", budget);
            finished = true;
            if (Academy.Instance.IsCommunicatorOn) EndEpisode();
        }
    }

    void FixedUpdate()
    {
        if (Academy.Instance.IsCommunicatorOn)
        {
            RequestDecision();
            return;
        }
        // Watching (no trainer): a stroke every so often, then hold the finished painting a moment.
        timer += Time.fixedDeltaTime;
        if (finished)
        {
            if (timer >= watchPause) { timer = 0f; EndEpisode(); }
        }
        else if (timer >= watchStroke)
        {
            timer = 0f;
            RequestDecision();
        }
    }

    void Update()
    {
#if ENABLE_INPUT_SYSTEM
        var kb = Keyboard.current;
        bool p = kb != null && kb.pKey.wasPressedThisFrame;
        bool up = kb != null && kb.upArrowKey.wasPressedThisFrame;
        bool down = kb != null && kb.downArrowKey.wasPressedThisFrame;
#else
        bool p = Input.GetKeyDown(KeyCode.P);
        bool up = Input.GetKeyDown(KeyCode.UpArrow), down = Input.GetKeyDown(KeyCode.DownArrow);
#endif
        if (p && palette != null) { palette = PainterScenes.Palette(rand); Redraw(true); }
        // Up / Down: double or halve the budget, like the exhibit's slider (takes effect on the next painting)
        if (up || down)
        {
            int b = budgetOverride > 0 ? budgetOverride : budget;
            budgetOverride = Mathf.Clamp(up ? b * 2 : b / 2, PainterScenes.MinBudget, PainterScenes.MaxBudget);
            Debug.Log($"[Painter] Budget {budgetOverride} strokes from the next painting.");
        }
    }

    void Redraw(bool both)
    {
        if (!display) return;
        if (both && targetTex) Fill(targetTex, Target);
        if (canvasTex) Fill(canvasTex, Canvas);
    }

    void Fill(Texture2D tex, int[] img)
    {
        // Texture rows run bottom-up; ours run top-down.
        for (int y = 0; y < PainterScenes.H; y++)
        for (int x = 0; x < PainterScenes.W; x++)
        {
            int s = img[y * PainterScenes.W + x];
            buf[(PainterScenes.H - 1 - y) * PainterScenes.W + x] = s < 0 ? PainterScenes.Primed : palette[s];
        }
        tex.SetPixels32(buf);
        tex.Apply(false);
    }

    public override void Heuristic(in ActionBuffers actionsOut)
    {
        var d = actionsOut.DiscreteActions;
        int n = Painted.Count;
        if (autopilot && scene.Count > 0)
        {
            // Cheats: replays the generator's own strokes, back to front, snapped to the grid
            // (after the last one it repeats it, which scores 0)
            var st = scene[Mathf.Min(n, scene.Count - 1)];
            PainterScenes.ToAction(st, autoAction);
            d[0] = st.shape; d[1] = st.slot;
            for (int i = 0; i < 4; i++) d[2 + i] = autoAction[i];
            if (NeededSlots() > 0 && !need[st.slot]) d[1] = FirstNeeded(); // keep within the mask
            return;
        }
        // Random scribbles with a slot that's still needed (about what an untrained brain does)
        d[0] = rand.Next(PainterScenes.Shapes);
        d[1] = NeededSlots() > 0 ? RandomNeeded() : 0;
        d[2] = rand.Next(PainterScenes.GX); d[3] = rand.Next(PainterScenes.GX);
        d[4] = rand.Next(PainterScenes.GY); d[5] = rand.Next(PainterScenes.GY);
    }

    int FirstNeeded()
    {
        for (int s = 0; s < PainterScenes.Slots; s++) if (need[s]) return s;
        return 0;
    }

    int RandomNeeded()
    {
        int slot;
        do slot = rand.Next(PainterScenes.Slots); while (!need[slot]);
        return slot;
    }
}
