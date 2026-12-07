using System;
using UnityEngine;

/// <summary>
/// Alice, Bob and Eve as trained by numpy_cipher_agents (the paper's method: one error signal through the lamps,
/// which the ML-Agents runs couldn't manage). Reads its brain.json / brains.json and runs the three small
/// networks: Alice (message, key) -> lamps, Bob (lamps, key) -> message, Eve (lamps) -> message.
/// Bits go in and out as -1 / +1, bit 1 first, the same order as CipherArea's ints (bit i = (v >> i) &amp; 1).
/// Each layer is x @ w + b (w row-major, n_in rows of n_out), then tanh, except a linear_out net's last layer.
/// Eve's last layer is either 4 bit guesses or, with linear_out, 16 scores (one per message; she picks the top).
/// A held-key brain (key_hold &gt; 1) has an Eve with 13 inputs: the lamps, last round's lamps, last round's message,
/// and whether the key is the same as last round (+1) or new (-1).
/// </summary>
public class CipherBrain
{
    [Serializable] public class Layer { public int n_in; public int n_out; public float[] w; public float[] b; }
    [Serializable] public class Net { public bool linear_out; public Layer[] layers; }
    [Serializable] public class Snapshot
    {
        public int step;
        public float bob_bits, eve_bits, bob_exact, eve_exact;
        public Net alice, bob, eve;
    }
    [Serializable] public class File
    {
        public string run;
        public int bits = 4;
        public int key_bits = 4;
        public int key_hold = 1;
        public Snapshot[] snapshots;
    }

    public readonly File file;
    public Snapshot Current { get; private set; }
    public int Index { get; private set; }
    public int Count => file.snapshots.Length;

    readonly float[] a = new float[256], b = new float[256];

    /// <summary>True when Eve was trained to use last round (a held-key brain).</summary>
    public bool EveUsesHistory => Current.eve.layers[0].n_in > 4;

    public CipherBrain(string json)
    {
        file = JsonUtility.FromJson<File>(json);
        if (file?.snapshots == null || file.snapshots.Length == 0)
            throw new ArgumentException("no snapshots in the brain file");
        Select(-1);
    }

    /// <summary>Picks a snapshot from training; -1 (or out of range) = the last, finished one.</summary>
    public void Select(int index)
    {
        Index = index < 0 || index >= file.snapshots.Length ? file.snapshots.Length - 1 : index;
        Current = file.snapshots[Index];
    }

    public int Alice(int message, int key) => Bits(Run(Current.alice, Pm(message, key), out _));
    public int Bob(int lamps, int key) => Bits(Run(Current.bob, Pm(lamps, key), out _));

    /// <summary>Eve's guess. A held-key Eve also uses last round's lamps and message and whether the key is the same
    /// (for the first round, pass 0, 0, false: to her that's a round after a key change).</summary>
    public int Eve(int lamps, int lastLamps = 0, int lastMessage = 0, bool sameKey = false)
    {
        float[] input = Pm(lamps, -1);
        if (EveUsesHistory)
        {
            for (int i = 0; i < 4; i++) input[4 + i] = ((lastLamps >> i) & 1) == 1 ? 1f : -1f;
            for (int i = 0; i < 4; i++) input[8 + i] = ((lastMessage >> i) & 1) == 1 ? 1f : -1f;
            input[12] = sameKey ? 1f : -1f;
        }
        float[] o = Run(Current.eve, input, out int n);
        if (!Current.eve.linear_out) return Bits(o);
        int best = 0;
        for (int i = 1; i < n; i++) if (o[i] > o[best]) best = i;
        return best; // scores are in message order: index = the message
    }

    // ---- the networks ----

    float[] Pm(int x, int y)
    {
        // -1/+1 inputs: x's 4 bits, then y's 4 bits (y < 0: none)
        int n = 0;
        for (int i = 0; i < 4; i++) a[n++] = ((x >> i) & 1) == 1 ? 1f : -1f;
        if (y >= 0) for (int i = 0; i < 4; i++) a[n++] = ((y >> i) & 1) == 1 ? 1f : -1f;
        return a;
    }

    float[] Run(Net net, float[] input, out int width)
    {
        float[] x = input; // Pm fills buffer a
        width = 0;
        for (int l = 0; l < net.layers.Length; l++)
        {
            var L = net.layers[l];
            bool last = l == net.layers.Length - 1;
            float[] y = ReferenceEquals(x, a) ? b : a; // write into whichever buffer isn't the input
            for (int j = 0; j < L.n_out; j++)
            {
                float s = L.b[j];
                for (int i = 0; i < L.n_in; i++) s += x[i] * L.w[i * L.n_out + j];
                y[j] = net.linear_out && last ? s : (float)Math.Tanh(s);
            }
            width = L.n_out;
            x = y;
        }
        return x;
    }

    static int Bits(float[] o)
    {
        int v = 0;
        for (int i = 0; i < 4; i++) if (o[i] > 0f) v |= 1 << i;
        return v;
    }
}
