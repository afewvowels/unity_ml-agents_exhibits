using UnityEngine;
using Unity.MLAgents;

/// <summary>
/// One pitch: owns the SoccerWorld, the two team groups (MA-POCA trains each team as a group), the
/// referee (goals, time limit) and the drawing. Like SoccerEnvController in the ML-Agents example.
///
/// The world steps once per Academy step, in Academy.AgentPreStep, with the actions the four agents
/// chose last step; then the Academy collects observations and asks for new actions. So the agents
/// only store their actions, and nothing here depends on script execution order.
///
/// Goal: the scorers' group gets +1, the other group -1, and both groups end their episode. Every step of
/// play costs both groups stall_penalty / 5000 (0.5 over a full game by default, quiet in the last 10 steps),
/// so a 0-0 is worse than a fair scramble. And once the ball has sat untouched for 3 s, both pay
/// idle_penalty / 5000 more per step until someone touches it (1.0 by default). Time up: both groups are
/// interrupted (a draw).
///
/// Training wheels (environment parameters, 0 = off, faded out by the curriculum in config/SoccerTwos.yaml):
///   ball_progress: each step, the team the ball moved toward the other goal gets ball_progress x the
///     move (in half-pitch lengths) and the other team loses the same. Zero-sum and potential-based.
///   ball_touch: 0.2 x ball_touch to a player for each counted touch (see SoccerWorld.Step).
/// Without them, near-random players almost never score here, and self-play settles into a 0-0 truce.
/// </summary>
public class SoccerField : MonoBehaviour
{
    [Tooltip("Blue 0, Blue 1, Purple 0, Purple 1 (the setup menu fills these in).")]
    public SoccerTwosAgent[] agents = new SoccerTwosAgent[4];
    public Transform ball;
    [Tooltip("A dark disc on the grass under the ball; it shrinks and fades as the ball climbs.")]
    public Transform ballShadow;
    [Tooltip("Optional: flashes when a goal goes in.")]
    public Renderer[] goalLights = new Renderer[2];
    public int seed = 0;

    public SoccerWorld World { get; private set; }
    public int BlueScore { get; private set; }
    public int PurpleScore { get; private set; }
    public int Draws { get; private set; }
    public float Clock => World != null ? World.Steps * SoccerWorld.Dt : 0f;

    SimpleMultiAgentGroup blueGroup, purpleGroup;
    float ballTouch, ballProgress, lastProgress, stallPenalty, idlePenalty;
    float flash; int flashSide = -1;
    Color[] lightBase;

    void Awake()
    {
        World = new SoccerWorld(seed != 0 ? seed : Random.Range(1, int.MaxValue));
        for (int i = 0; i < agents.Length; i++)
            if (agents[i]) { agents[i].field = this; agents[i].index = i; }
        lightBase = new Color[goalLights.Length];
        for (int g = 0; g < goalLights.Length; g++)
            if (goalLights[g]) lightBase[g] = goalLights[g].sharedMaterial.color;
    }

    void OnEnable() => Academy.Instance.AgentPreStep += Tick;

    void OnDisable()
    {
        if (Academy.IsInitialized) Academy.Instance.AgentPreStep -= Tick;
    }

    void Start()
    {
        blueGroup = new SimpleMultiAgentGroup();
        purpleGroup = new SimpleMultiAgentGroup();
        for (int i = 0; i < 4; i++)
        {
            if (!agents[i]) { Debug.LogError($"[SoccerTwos] {name}: agent slot {i} is empty.", this); continue; }
            (i < 2 ? blueGroup : purpleGroup).RegisterAgent(agents[i]);
        }
        NewGame();
    }

    void NewGame()
    {
        var env = Academy.Instance.EnvironmentParameters;
        ballTouch = env.GetWithDefault("ball_touch", 0f);
        ballProgress = env.GetWithDefault("ball_progress", 0f);
        stallPenalty = env.GetWithDefault("stall_penalty", 0.5f);
        idlePenalty = env.GetWithDefault("idle_penalty", 1f);
        World.Reset();
        lastProgress = World.Progress;
        Draw();
    }

    void Tick(int academyStep)
    {
        if (blueGroup == null) return;
        int scorer = World.Step();

        if (ballTouch > 0f)
            for (int i = 0; i < 4; i++)
                if (World.Agents[i].newTouch) agents[i].AddReward(0.2f * ballTouch);
        if (ballProgress > 0f)
        {
            float p = World.Progress, d = (p - lastProgress) * ballProgress;
            lastProgress = p;
            blueGroup.AddGroupReward(d);
            purpleGroup.AddGroupReward(-d);
        }

        if (stallPenalty > 0f || idlePenalty > 0f)
        {
            float stall = -stallPenalty * World.StallShare - idlePenalty * World.IdleShare;
            blueGroup.AddGroupReward(stall);
            purpleGroup.AddGroupReward(stall);
        }

        if (scorer >= 0)
        {
            (scorer == 0 ? blueGroup : purpleGroup).AddGroupReward(SoccerWorld.GoalReward);
            (scorer == 0 ? purpleGroup : blueGroup).AddGroupReward(-SoccerWorld.GoalReward);
            if (scorer == 0) BlueScore++; else PurpleScore++;
            var stats = Academy.Instance.StatsRecorder;
            stats.Add("Soccer/Seconds to goal", Clock);
            stats.Add("Soccer/Draw", 0f);
            flash = 1f; flashSide = scorer == 0 ? 1 : 0; // light up the goal the ball went into
            blueGroup.EndGroupEpisode();
            purpleGroup.EndGroupEpisode();
            NewGame();
        }
        else if (World.TimeUp)
        {
            Draws++;
            Academy.Instance.StatsRecorder.Add("Soccer/Draw", 1f);
            blueGroup.GroupEpisodeInterrupted();
            purpleGroup.GroupEpisodeInterrupted();
            NewGame();
        }
        else Draw();
    }

    void Update()
    {
        if (flash <= 0f) return;
        flash = Mathf.Max(0f, flash - Time.deltaTime * 1.5f);
        for (int g = 0; g < goalLights.Length; g++)
        {
            if (!goalLights[g]) continue;
            var block = new MaterialPropertyBlock();
            Color c = g == flashSide ? Color.Lerp(lightBase[g], Color.white, flash) : lightBase[g];
            block.SetColor("_BaseColor", c);
            block.SetColor("_Color", c);
            goalLights[g].SetPropertyBlock(block);
        }
    }

    void Draw()
    {
        for (int i = 0; i < 4; i++)
        {
            if (!agents[i]) continue;
            var a = World.Agents[i];
            agents[i].transform.SetLocalPositionAndRotation(ToLocal(a.x, a.y), Quaternion.Euler(0f, a.h * Mathf.Rad2Deg, 0f));
        }
        if (ball)
        {
            var b = World.Ball;
            Vector3 p = ToLocal(b.x, b.y) + Vector3.up * (SoccerWorld.BallR + b.z);
            Vector3 v = new Vector3(b.vx, 0f, b.vy);
            // roll it: rotate about the axis across the direction of travel
            if (v.sqrMagnitude > 1e-6f)
            {
                Vector3 axis = Vector3.Cross(Vector3.up, v.normalized);
                float deg = v.magnitude * SoccerWorld.Dt / SoccerWorld.BallR * Mathf.Rad2Deg;
                ball.localRotation = Quaternion.AngleAxis(deg, axis) * ball.localRotation;
            }
            ball.localPosition = p;
            if (ballShadow)
            {
                float k = Mathf.Clamp01(1f - b.z / 4f);
                ballShadow.localPosition = ToLocal(b.x, b.y) + Vector3.up * 0.012f;
                float d = 2f * SoccerWorld.BallR * Mathf.Lerp(0.55f, 1.05f, k);
                ballShadow.localScale = new Vector3(d, 0.001f, d);
            }
        }
    }

    public Vector3 ToLocal(float x, float y) => new Vector3(x, 0f, y);
}
