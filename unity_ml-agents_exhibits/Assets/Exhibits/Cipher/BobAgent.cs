/// <summary>
/// Cipher Bob: sees the lamps and the key, guesses the message. See CipherArea.
/// Behavior Parameters: Behavior Name CipherBob, Space Size 8, Stacked Vectors 1, Discrete Branches 4 (2, 2, 2, 2).
/// Autopilot: message = lamps XOR key.
/// </summary>
public class BobAgent : CipherAgent
{
    protected override int ObsSize => CipherArea.BobObs;
    protected override void Observe(float[] o) => area.BobObservations(o);
    protected override void Act(int bits) => area.Guess(this, bits);
    protected override int Autopilot() => area.AutopilotBob();
}
