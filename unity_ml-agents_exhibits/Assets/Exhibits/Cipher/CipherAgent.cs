using UnityEngine;
using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Policies;
using Unity.MLAgents.Sensors;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// What Alice, Bob and Eve have in common: 4 on/off action branches (one per lamp or message bit), no
/// Decision Requester (CipherArea asks for decisions), Max Step 0, and a Heuristic that is either an
/// Autopilot (the one-time pad, see CipherArea) or you: untick Autopilot and press 1-4 to toggle the bits
/// before it's this agent's turn (the area waits a few extra seconds for you).
/// </summary>
public abstract class CipherAgent : Agent
{
    public CipherArea area;
    public bool autopilot = true;

    /// <summary>The bits you've keyed in with 1-4 (when Autopilot is off).</summary>
    public int Keyed { get; private set; }

    BehaviorParameters bp;
    float[] obs;

    protected abstract int ObsSize { get; }
    protected abstract void Observe(float[] o);
    protected abstract void Act(int bits);
    protected abstract int Autopilot();

    /// <summary>True when this agent is waiting on your keyboard rather than a brain or the autopilot.</summary>
    public bool Manual
    {
        get
        {
            if (autopilot || !bp) return false;
            if (bp.BehaviorType == BehaviorType.HeuristicOnly) return true;
            bool training = Academy.IsInitialized && Academy.Instance.IsCommunicatorOn;
            return bp.BehaviorType == BehaviorType.Default && bp.Model == null && !training;
        }
    }

    public override void Initialize()
    {
        if (!area) area = GetComponentInParent<CipherArea>();
        bp = GetComponent<BehaviorParameters>();
        obs = new float[ObsSize];
        if (bp && bp.BrainParameters.VectorObservationSize != ObsSize)
            Debug.LogError($"[Cipher] {name} Space Size should be {ObsSize}.", this);
    }

    public override void CollectObservations(VectorSensor sensor)
    {
        System.Array.Clear(obs, 0, obs.Length);
        Observe(obs);
        sensor.AddObservation(obs);
    }

    public override void OnActionReceived(ActionBuffers actions)
    {
        var d = actions.DiscreteActions;
        int bits = 0;
        for (int i = 0; i < CipherArea.Bits; i++) if (d[i] == 1) bits |= 1 << i;
        Act(bits);
    }

    public override void Heuristic(in ActionBuffers actionsOut)
    {
        int bits = autopilot ? Autopilot() : Keyed;
        var d = actionsOut.DiscreteActions;
        for (int i = 0; i < CipherArea.Bits; i++) d[i] = (bits >> i) & 1;
    }

    void Update()
    {
        if (autopilot) return;
#if ENABLE_INPUT_SYSTEM
        var k = Keyboard.current;
        if (k == null) return;
        if (k.digit1Key.wasPressedThisFrame) Keyed ^= 1;
        if (k.digit2Key.wasPressedThisFrame) Keyed ^= 2;
        if (k.digit3Key.wasPressedThisFrame) Keyed ^= 4;
        if (k.digit4Key.wasPressedThisFrame) Keyed ^= 8;
#else
        if (Input.GetKeyDown(KeyCode.Alpha1)) Keyed ^= 1;
        if (Input.GetKeyDown(KeyCode.Alpha2)) Keyed ^= 2;
        if (Input.GetKeyDown(KeyCode.Alpha3)) Keyed ^= 4;
        if (Input.GetKeyDown(KeyCode.Alpha4)) Keyed ^= 8;
#endif
    }
}
