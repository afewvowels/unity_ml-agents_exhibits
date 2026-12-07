using UnityEngine;
using Unity.MLAgents.Sensors;

/// <summary>
/// What the Painter sees: a 17-channel, 64-high x 36-wide picture, written straight from its arrays
/// (no camera, so it trains headless).
///   channels 0-7   the target, one channel per slot (1 where the target uses that slot)
///   channels 8-15  its canvas, the same way (all 0 where it's still unpainted)
///   channel 16     1 where the canvas doesn't match the target yet ("what's still wrong")
/// Row 0 is the top of the picture. A web version must build the same tensor (C, H, W).
/// Add to the agent alongside PainterAgent; it finds the agent on the same GameObject.
/// </summary>
public class PainterSensorComponent : SensorComponent
{
    public override ISensor[] CreateSensors()
    {
        var agent = GetComponent<PainterAgent>();
        if (!agent) Debug.LogError("[Painter] PainterSensorComponent needs a PainterAgent on the same object.", this);
        return new ISensor[] { new PainterSensor(agent) };
    }
}

public class PainterSensor : ISensor
{
    public const int Channels = PainterScenes.Slots * 2 + 1;
    readonly PainterAgent agent;
    readonly ObservationSpec spec = ObservationSpec.Visual(Channels, PainterScenes.H, PainterScenes.W);

    public PainterSensor(PainterAgent agent) { this.agent = agent; }

    public ObservationSpec GetObservationSpec() => spec;

    public int Write(ObservationWriter writer)
    {
        const int W = PainterScenes.W, H = PainterScenes.H, K = PainterScenes.Slots;
        int[] tgt = agent.Target, cv = agent.Canvas;
        for (int y = 0; y < H; y++)
        for (int x = 0; x < W; x++)
        {
            int i = y * W + x, t = tgt[i], c = cv[i];
            for (int k = 0; k < K; k++)
            {
                writer[k, y, x] = t == k ? 1f : 0f;
                writer[K + k, y, x] = c == k ? 1f : 0f;
            }
            writer[2 * K, y, x] = c != t ? 1f : 0f;
        }
        return Channels * H * W;
    }

    public byte[] GetCompressedObservation() => null;
    public CompressionSpec GetCompressionSpec() => CompressionSpec.Default();
    public void Update() { }
    public void Reset() { }
    public string GetName() => "PainterSensor";
}
