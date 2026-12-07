/// <summary>
/// Cipher Alice: sees the message and the key, lights the 4 lamps. See CipherArea.
/// Behavior Parameters: Behavior Name CipherAlice, Space Size 8, Stacked Vectors 1, Discrete Branches 4 (2, 2, 2, 2).
/// Autopilot: lamps = message XOR key (the one-time pad).
/// </summary>
public class AliceAgent : CipherAgent
{
    protected override int ObsSize => CipherArea.AliceObs;
    protected override void Observe(float[] o) => area.AliceObservations(o);
    protected override void Act(int bits) => area.Send(bits);
    protected override int Autopilot() => area.AutopilotLamps();
}
