/// <summary>
/// Cipher Eve: sees the lamps (and last round's lamps and message, and whether the key is the same as last
/// round) but not the key, and guesses the message. See CipherArea.
/// Behavior Parameters: Behavior Name CipherEve, Space Size 13, Stacked Vectors 1, Discrete Branches 4 (2, 2, 2, 2).
/// Autopilot: reads the lamps as the message, or cracks a reused key from last round's lamps and message.
/// </summary>
public class EveAgent : CipherAgent
{
    protected override int ObsSize => CipherArea.EveObs;
    protected override void Observe(float[] o) => area.EveObservations(o);
    protected override void Act(int bits) => area.Guess(this, bits);
    protected override int Autopilot() => area.AutopilotEve();
}
