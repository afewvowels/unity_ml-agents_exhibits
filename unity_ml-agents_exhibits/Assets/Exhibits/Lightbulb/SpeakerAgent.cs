using UnityEngine;
using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Policies;
using Unity.MLAgents.Sensors;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// Lightbulb Speaker: sees the secret item and blinks the bulb, one on/off per tick. See LightbulbArea.
/// Behavior Parameters: Behavior Name LightbulbSpeaker, Space Size 6, Stacked Vectors 1, Discrete Branches 1 (2).
/// No Decision Requester (the area asks for decisions), Max Step 0.
/// Heuristic: Autopilot sends a hand-made code; otherwise hold Space to light the bulb.
/// </summary>
public class SpeakerAgent : Agent
{
    public LightbulbArea area;
    public bool autopilot = true;

    readonly float[] obs = new float[LightbulbArea.SpeakerObs];

    public override void Initialize()
    {
        if (!area) area = GetComponentInParent<LightbulbArea>();
        var bp = GetComponent<BehaviorParameters>();
        if (bp && bp.BrainParameters.VectorObservationSize != LightbulbArea.SpeakerObs)
            Debug.LogError($"[Lightbulb] Speaker Space Size should be {LightbulbArea.SpeakerObs}.", this);
    }

    public override void CollectObservations(VectorSensor sensor)
    {
        area.SpeakerObservations(obs);
        sensor.AddObservation(obs);
    }

    public override void OnActionReceived(ActionBuffers actions) => area.SendBit(actions.DiscreteActions[0]);

    public override void Heuristic(in ActionBuffers actionsOut)
    {
        var d = actionsOut.DiscreteActions;
        if (autopilot) { d[0] = area.AutopilotBit(); return; }
#if ENABLE_INPUT_SYSTEM
        d[0] = Keyboard.current != null && Keyboard.current.spaceKey.isPressed ? 1 : 0;
#else
        d[0] = Input.GetKey(KeyCode.Space) ? 1 : 0;
#endif
    }
}
