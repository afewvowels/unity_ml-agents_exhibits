using UnityEngine;
using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Policies;
using Unity.MLAgents.Sensors;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// SoccerTwos: a rebuild of the ML-Agents "SoccerTwos" example. Two teams of two, one shared brain,
/// trained with MA-POCA (each team is a SimpleMultiAgentGroup) and self-play (the team learns against
/// older copies of itself). The world is SoccerWorld (plain math), stepped and drawn by SoccerField.
/// sim/soccer/soccer_core.js is the reference copy.
///
/// What it sees, like the original's two ray sensors, plus the ball's height and a ball compass
/// (121 per frame, 3 stacked = 363):
///   11 rays over +-60 degrees ahead and 3 over +-45 degrees behind, 20 m long, 0.5 m thick.
///   Each ray: which of 6 things it hit (ball, own goal, opponent goal, wall, teammate, opponent),
///   "hit nothing", and the distance as a fraction of 20 m.
/// Change from the original: the tags are relative to the agent's team (own/opponent goal, teammate/
/// opponent) instead of colours, so one brain plays either side without guessing which colour it is.
/// The rays are flat, so two more numbers say how high the ball is and how fast it's rising or falling.
/// The ball compass (7): direction and distance to the ball, the ball's velocity and the player's own,
/// all in the player's frame. The rays are 12 degrees apart, so without it a far ball slips between them
/// and the players lose it (soccer-03 charged at kickoff, then danced about until the ball came close).
///
/// Actions: the original's 3 discrete branches of 3: forward (none, forward, back), sideways (none, right,
/// left), turn (none, left, right), plus a 4th of 2, kick style: ground or chip. Running into the ball while
/// moving forward kicks it: a ground kick shoots it along the grass, a chip lofts it over players' heads.
///
/// Rewards (group, in SoccerField): goal for = +1, goal against = -1, and stalling costs both teams up to
/// 0.5 over a full game (stall_penalty), so a 0-0 is worse than a fair scramble, and more while the
/// ball sits untouched for over 3 s (idle_penalty), so somebody goes for a loose ball. Time up = draw
/// (interrupted). Players can't go behind their own goal line. While training, two "training wheels" fade out over the first
/// few million steps (see SoccerField): ball_progress (zero-sum, for moving the ball toward the other goal)
/// and ball_touch (0.2 x ball_touch per counted touch, as in the original).
///
/// Behavior Parameters: Behavior Name SoccerTwos, Space Size 121, Stacked Vectors 3,
/// Discrete Branches 4 (3, 3, 3, 2), Team Id 0 for blue and 1 for purple.
/// Decision Requester: Decision Period 5, Take Actions Between Decisions ticked. Max Step 0.
///
/// Heuristic: with Keyboard ticked, W/S forward/back, Q/E sideways, A/D turn (arrows work too),
/// hold Shift to chip.
/// Otherwise a scripted player (Autopilot), so pressing Play with no brain shows a scripted match.
/// </summary>
public class SoccerTwosAgent : Agent
{
    public SoccerField field;
    [Tooltip("0, 1 = blue; 2, 3 = purple. Set by the setup menu.")]
    public int index;

    [Header("Heuristic")]
    [Tooltip("Drive this one with the keyboard (only tick one player).")]
    public bool keyboard = false;
    [Tooltip("Without the keyboard, play with the scripted player (else stand still).")]
    public bool autopilot = true;

    readonly float[] obs = new float[SoccerWorld.ObsSize];

    public int Team => index < 2 ? 0 : 1;

    public override void Initialize()
    {
        if (!field) field = GetComponentInParent<SoccerField>();
        if (!field) Debug.LogError("[SoccerTwos] Put the agent under a SoccerField.", this);
        var bp = GetComponent<BehaviorParameters>();
        if (bp)
        {
            if (bp.BrainParameters.VectorObservationSize != SoccerWorld.ObsSize)
                Debug.LogError($"[SoccerTwos] Vector Observation Space Size should be {SoccerWorld.ObsSize}.", this);
            var spec = bp.BrainParameters.ActionSpec;
            if (spec.NumContinuousActions != 0 || spec.BranchSizes == null || spec.BranchSizes.Length != 4 ||
                spec.BranchSizes[3] != 2)
                Debug.LogError("[SoccerTwos] Actions should be 4 discrete branches (3, 3, 3, 2) and no continuous.", this);
            if (bp.TeamId != Team)
                Debug.LogError($"[SoccerTwos] {name} plays for team {Team} but its Team Id is {bp.TeamId}. Self-play needs them to match.", this);
        }
    }

    // The field resets the pitch for the whole group; nothing to do per agent.
    public override void OnEpisodeBegin() { }

    public override void CollectObservations(VectorSensor sensor)
    {
        field.World.Observe(index, obs);
        for (int i = 0; i < obs.Length; i++) sensor.AddObservation(obs[i]);
    }

    public override void OnActionReceived(ActionBuffers actions)
    {
        var d = actions.DiscreteActions;
        field.World.SetAction(index, d[0], d[1], d[2], d[3]);
    }

    public override void Heuristic(in ActionBuffers actionsOut)
    {
        var a = actionsOut.DiscreteActions;
        int fwd = 0, lat = 0, turn = 0, kick = 0;
        if (keyboard)
        {
#if ENABLE_INPUT_SYSTEM
            var k = Keyboard.current;
            if (k != null)
            {
                if (k.wKey.isPressed || k.upArrowKey.isPressed) fwd = 1;
                else if (k.sKey.isPressed || k.downArrowKey.isPressed) fwd = 2;
                if (k.eKey.isPressed) lat = 1;
                else if (k.qKey.isPressed) lat = 2;
                if (k.aKey.isPressed || k.leftArrowKey.isPressed) turn = 1;
                else if (k.dKey.isPressed || k.rightArrowKey.isPressed) turn = 2;
                if (k.leftShiftKey.isPressed || k.rightShiftKey.isPressed) kick = 1;
            }
#else
            float v = Input.GetAxisRaw("Vertical"), h = Input.GetAxisRaw("Horizontal");
            fwd = v > 0.1f ? 1 : v < -0.1f ? 2 : 0;
            turn = h < -0.1f ? 1 : h > 0.1f ? 2 : 0;
            lat = Input.GetKey(KeyCode.E) ? 1 : Input.GetKey(KeyCode.Q) ? 2 : 0;
            kick = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift) ? 1 : 0;
#endif
        }
        else if (autopilot && field)
        {
            field.World.Autopilot(index, out fwd, out lat, out turn, out kick);
        }
        a[0] = fwd; a[1] = lat; a[2] = turn; a[3] = kick;
    }
}
