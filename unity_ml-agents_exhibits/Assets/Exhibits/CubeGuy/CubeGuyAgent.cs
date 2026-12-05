using UnityEngine;
using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Policies;
using Unity.MLAgents.Sensors;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// Cube Guy: pushes a ball into a goal. The physics is CubeGuyWorld (hand-written, no
/// Rigidbodies); this script runs it, rewards him, and moves the visuals to match.
///
/// Put this on the area's root object (CubeGuyArea). Right-click the component >
/// "Build Arena" makes the floor and walls at the right size.
///
/// Behavior Parameters:
///   Behavior Name: CubeGuy
///   Vector Observation > Space Size: 14
///   Actions > Discrete Branches: 3, Branch 0 Size 3 (none / forward / back),
///                                    Branch 1 Size 3 (none / turn left / turn right),
///                                    Branch 2 Size 3 (none / slide left / slide right)
/// Add a Decision Requester: Decision Period 5, "Take Actions Between Decisions" ticked
/// (he decides 10 times a second; the physics still runs 50 times a second).
/// Set Max Step to 1000 (20 seconds; it counts physics steps, not decisions).
/// Heuristic: W/S to drive, A/D to turn, Q/E to strafe.
/// </summary>
public class CubeGuyAgent : Agent
{
    [Header("Visuals (children of this area)")]
    public Transform cubeGuy;
    public Transform ball;
    public Transform goal;

    [Header("Rewards")]
    [Tooltip("Reward per unit the ball moves toward the goal.")]
    public float ballProgressReward = 0.1f;
    [Tooltip("Reward per unit Cube Guy moves toward the ball.")]
    public float approachReward = 0.03f;
    public float goalReward = 1f;

    [Header("Arena builder (right-click the component > Build Arena)")]
    public Material floorMaterial;
    public Material wallMaterial;

    public CubeGuyWorld World { get; } = new CubeGuyWorld();
    public int Goals { get; private set; }

    readonly float[] obs = new float[CubeGuyWorld.ObservationSize];
    float lastBallGoal, lastAgentBall;
    Quaternion ballSpin = Quaternion.identity;

    // A 4 x 4 grid of spawn spots, like the original warehouse
    static readonly float[] Grid = { -3.75f, -1.25f, 1.25f, 3.75f };

    public override void Initialize()
    {
        var bp = GetComponent<BehaviorParameters>();
        if (bp && bp.BrainParameters.VectorObservationSize != CubeGuyWorld.ObservationSize)
            Debug.LogError($"[CubeGuy] Vector Observation Space Size should be {CubeGuyWorld.ObservationSize}.", this);
        if (bp && bp.BrainParameters.ActionSpec.NumDiscreteActions != 3)
            Debug.LogError("[CubeGuy] Set Discrete Branches to 3 (move, turn, strafe), each of size 3.", this);
        if (MaxStep <= 0)
            Debug.LogWarning("[CubeGuy] Max Step is 0, so episodes only end on a goal. Set it to ~1000.", this);
    }

    public override void OnEpisodeBegin()
    {
        // Three different spots on the 4 x 4 grid
        Vector2 Spot() => new Vector2(Grid[Random.Range(0, 4)], Grid[Random.Range(0, 4)]);
        Vector2 ballPos = Spot(), agentPos, goalPos;
        do agentPos = Spot(); while (agentPos == ballPos);
        do goalPos = Spot(); while (goalPos == ballPos || goalPos == agentPos);

        World.Reset(agentPos, Random.Range(-Mathf.PI, Mathf.PI), ballPos, goalPos);
        lastBallGoal = Vector2.Distance(World.ballPos, World.goalPos);
        lastAgentBall = Vector2.Distance(World.agentPos, World.ballPos);
        ballSpin = Quaternion.identity;
        Sync(true);
    }

    public override void CollectObservations(VectorSensor sensor)
    {
        World.Observe(obs);
        foreach (var v in obs) sensor.AddObservation(v);
    }

    public override void OnActionReceived(ActionBuffers actions)
    {
        var a = actions.DiscreteActions;
        Vector2 ballBefore = World.ballPos;
        World.Step(a[0], a[1], a.Length > 2 ? a[2] : 0);

        // Shaping: the ball getting closer to the goal, and Cube Guy getting closer to the ball
        float ballGoal = Vector2.Distance(World.ballPos, World.goalPos);
        float agentBall = Vector2.Distance(World.agentPos, World.ballPos);
        AddReward(ballProgressReward * (lastBallGoal - ballGoal));
        AddReward(approachReward * (lastAgentBall - agentBall));
        lastBallGoal = ballGoal;
        lastAgentBall = agentBall;
        if (MaxStep > 0) AddReward(-1f / MaxStep);

        // Roll the ball's visual by the distance it travelled
        Vector2 moved = World.ballPos - ballBefore;
        float dist = moved.magnitude;
        if (dist > 1e-5f)
        {
            Vector3 axis = Vector3.Cross(Vector3.up, new Vector3(moved.x, 0f, moved.y) / dist);
            ballSpin = Quaternion.AngleAxis(dist / CubeGuyWorld.BallRadius * Mathf.Rad2Deg, axis) * ballSpin;
        }

        Sync(false);

        if (World.scored)
        {
            Goals++;
            AddReward(goalReward);
            EndEpisode();
        }
    }

    public override void Heuristic(in ActionBuffers actionsOut)
    {
        var a = actionsOut.DiscreteActions;
        for (int i = 0; i < a.Length; i++) a[i] = 0;
        int strafe = 0;
#if ENABLE_INPUT_SYSTEM
        var kb = Keyboard.current;
        if (kb == null) return;
        if (kb.wKey.isPressed) a[0] = 1; else if (kb.sKey.isPressed) a[0] = 2;
        if (kb.aKey.isPressed) a[1] = 1; else if (kb.dKey.isPressed) a[1] = 2;
        if (kb.qKey.isPressed) strafe = 1; else if (kb.eKey.isPressed) strafe = 2;
#else
        if (Input.GetKey(KeyCode.W)) a[0] = 1; else if (Input.GetKey(KeyCode.S)) a[0] = 2;
        if (Input.GetKey(KeyCode.A)) a[1] = 1; else if (Input.GetKey(KeyCode.D)) a[1] = 2;
        if (Input.GetKey(KeyCode.Q)) strafe = 1; else if (Input.GetKey(KeyCode.E)) strafe = 2;
#endif
        if (a.Length > 2) a[2] = strafe;
    }

    /// <summary>Move the visuals to the simulation's state (positions are local to this area).</summary>
    void Sync(bool snap)
    {
        if (cubeGuy)
        {
            cubeGuy.localPosition = new Vector3(World.agentPos.x, CubeGuyWorld.AgentRadius, World.agentPos.y);
            cubeGuy.localRotation = Quaternion.Euler(0f, World.heading * Mathf.Rad2Deg, 0f);
        }
        if (ball)
        {
            ball.localPosition = new Vector3(World.ballPos.x, CubeGuyWorld.BallRadius, World.ballPos.y);
            ball.localRotation = ballSpin;
        }
        if (goal)
        {
            goal.localPosition = new Vector3(World.goalPos.x, 0.01f, World.goalPos.y);
            // keep the drawn goal the same size as the physics goal
            goal.localScale = new Vector3(CubeGuyWorld.GoalRadius * 2f, goal.localScale.y, CubeGuyWorld.GoalRadius * 2f);
        }
    }

    [ContextMenu("Build Arena")]
    void BuildArena()
    {
        var old = transform.Find("Arena");
        if (old) DestroyImmediate(old.gameObject);

        var arena = new GameObject("Arena").transform;
        arena.SetParent(transform, false);
        float h = CubeGuyWorld.ArenaHalf;

        var floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
        floor.name = "Floor";
        floor.transform.SetParent(arena, false);
        floor.transform.localScale = new Vector3(h * 2f / 10f, 1f, h * 2f / 10f);   // a Plane is 10 x 10
        DestroyImmediate(floor.GetComponent<Collider>());
        if (floorMaterial) floor.GetComponent<Renderer>().sharedMaterial = floorMaterial;

        const float thick = 0.3f, height = 1.2f;   // just looks: the physics walls are infinitely tall
        for (int i = 0; i < 4; i++)
        {
            var wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
            wall.name = "Wall " + (i + 1);
            wall.transform.SetParent(arena, false);
            bool alongX = i < 2;
            float side = (i % 2 == 0 ? -1f : 1f) * (h + thick / 2f);
            wall.transform.localPosition = alongX ? new Vector3(0f, height / 2f, side) : new Vector3(side, height / 2f, 0f);
            wall.transform.localScale = alongX ? new Vector3(h * 2f + thick * 2f, height, thick) : new Vector3(thick, height, h * 2f);
            DestroyImmediate(wall.GetComponent<Collider>());
            if (wallMaterial) wall.GetComponent<Renderer>().sharedMaterial = wallMaterial;
        }

        // The four bevels across the corners
        float b = CubeGuyWorld.Bevel;
        for (int i = 0; i < 4; i++)
        {
            float sx = i % 2 == 0 ? -1f : 1f, sz = i < 2 ? -1f : 1f;
            var n = new Vector3(sx, 0f, sz).normalized;
            var bevel = GameObject.CreatePrimitive(PrimitiveType.Cube);
            bevel.name = "Corner " + (i + 1);
            bevel.transform.SetParent(arena, false);
            // the inner face sits on the bevel line; the block extends outward into the corner
            Vector3 mid = new Vector3(sx * (h - b / 2f), height / 2f, sz * (h - b / 2f));
            bevel.transform.localPosition = mid + n * (thick / 2f);
            bevel.transform.localRotation = Quaternion.LookRotation(n);
            bevel.transform.localScale = new Vector3(b * Mathf.Sqrt(2f) + thick, height, thick);
            DestroyImmediate(bevel.GetComponent<Collider>());
            if (wallMaterial) bevel.GetComponent<Renderer>().sharedMaterial = wallMaterial;
        }

        // Make the three visuals too, if they aren't assigned yet
        if (!cubeGuy) cubeGuy = MakeVisual(PrimitiveType.Cube, "Cube Guy", Vector3.one * CubeGuyWorld.AgentRadius * 2f);
        if (!ball) ball = MakeVisual(PrimitiveType.Sphere, "Ball", Vector3.one * CubeGuyWorld.BallRadius * 2f);
        if (!goal) goal = MakeVisual(PrimitiveType.Cylinder, "Goal", new Vector3(CubeGuyWorld.GoalRadius * 2f, 0.01f, CubeGuyWorld.GoalRadius * 2f));
    }

    Transform MakeVisual(PrimitiveType type, string name, Vector3 scale)
    {
        var go = GameObject.CreatePrimitive(type);
        go.name = name;
        go.transform.SetParent(transform, false);
        go.transform.localScale = scale;
        DestroyImmediate(go.GetComponent<Collider>());
        return go.transform;
    }
}
