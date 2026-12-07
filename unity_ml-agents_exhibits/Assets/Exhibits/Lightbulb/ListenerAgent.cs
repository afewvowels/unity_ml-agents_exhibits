using UnityEngine;
using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Policies;
using Unity.MLAgents.Sensors;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// Lightbulb Listener: sees the three shuffled pedestals and the blinks, then picks one. See LightbulbArea.
/// Behavior Parameters: Behavior Name LightbulbListener, Space Size 12, Stacked Vectors 1, Discrete Branches 1 (3).
/// No Decision Requester (the area asks for decisions), Max Step 0.
/// Heuristic: Autopilot reads the hand-made code; otherwise press 1, 2 or 3 before it has to choose.
/// </summary>
public class ListenerAgent : Agent
{
    public LightbulbArea area;
    public bool autopilot = true;

    readonly float[] obs = new float[LightbulbArea.ListenerObs];
    int keyed;

    public override void Initialize()
    {
        if (!area) area = GetComponentInParent<LightbulbArea>();
        var bp = GetComponent<BehaviorParameters>();
        if (bp && bp.BrainParameters.VectorObservationSize != LightbulbArea.ListenerObs)
            Debug.LogError($"[Lightbulb] Listener Space Size should be {LightbulbArea.ListenerObs}.", this);
    }

    public override void CollectObservations(VectorSensor sensor)
    {
        area.ListenerObservations(obs);
        sensor.AddObservation(obs);
    }

    public override void OnActionReceived(ActionBuffers actions) => area.Judge(actions.DiscreteActions[0]);

    void Update()
    {
        if (autopilot) return;
#if ENABLE_INPUT_SYSTEM
        var k = Keyboard.current;
        if (k == null) return;
        if (k.digit1Key.wasPressedThisFrame) keyed = 0;
        if (k.digit2Key.wasPressedThisFrame) keyed = 1;
        if (k.digit3Key.wasPressedThisFrame) keyed = 2;
#else
        if (Input.GetKeyDown(KeyCode.Alpha1)) keyed = 0;
        if (Input.GetKeyDown(KeyCode.Alpha2)) keyed = 1;
        if (Input.GetKeyDown(KeyCode.Alpha3)) keyed = 2;
#endif
    }

    public override void Heuristic(in ActionBuffers actionsOut)
    {
        var d = actionsOut.DiscreteActions;
        d[0] = autopilot ? area.AutopilotChoice() : keyed;
    }
}
