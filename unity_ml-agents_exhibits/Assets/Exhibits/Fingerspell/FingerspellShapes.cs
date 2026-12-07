using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>One finger's angles (deg).</summary>
[Serializable]
public class FingerAngles
{
    public float spread, mcp, pip, dip;
}

/// <summary>
/// One handshape from Handshapes.json: the 26 ASL fingerspelling letters plus "Rest" (relaxed, used between
/// words). The JSON is the source of truth for Unity, the web page and sim/fingerspell; tune it with the pose
/// tuner scene (Exhibits → Create Scene → Fingerspell builds it).
/// </summary>
[Serializable]
public class Handshape
{
    public string letter;
    public float armTilt, armPitch, armTwist, wristFlex, wristSide;
    public float thumbSweep, thumbLift, thumbMcp, thumbIp;
    public FingerAngles index = new FingerAngles(), middle = new FingerAngles(),
                        ring = new FingerAngles(), pinky = new FingerAngles();

    public void ToAngles(float[] q)
    {
        q[0] = armTilt; q[1] = armPitch; q[2] = armTwist; q[3] = wristFlex; q[4] = wristSide;
        q[5] = thumbSweep; q[6] = thumbLift; q[7] = thumbMcp; q[8] = thumbIp;
        Put(q, 9, index); Put(q, 13, middle); Put(q, 17, ring); Put(q, 21, pinky);
    }

    public void FromAngles(float[] q)
    {
        armTilt = q[0]; armPitch = q[1]; armTwist = q[2]; wristFlex = q[3]; wristSide = q[4];
        thumbSweep = q[5]; thumbLift = q[6]; thumbMcp = q[7]; thumbIp = q[8];
        Get(q, 9, index); Get(q, 13, middle); Get(q, 17, ring); Get(q, 21, pinky);
    }

    static void Put(float[] q, int i, FingerAngles f) { q[i] = f.spread; q[i + 1] = f.mcp; q[i + 2] = f.pip; q[i + 3] = f.dip; }
    static void Get(float[] q, int i, FingerAngles f) { f.spread = q[i]; f.mcp = q[i + 1]; f.pip = q[i + 2]; f.dip = q[i + 3]; }
}

[Serializable]
public class HandshapeSet
{
    public List<Handshape> shapes = new List<Handshape>();

    [NonSerialized] public float[][] angles;   // per shape, 25 angles
    [NonSerialized] public float[] overlap;    // per shape, how much its own capsules overlap (m), e.g. M's tucked thumb

    public static HandshapeSet Parse(string json)
    {
        var set = JsonUtility.FromJson<HandshapeSet>(json);
        set.Prepare();
        return set;
    }

    public void Prepare()
    {
        angles = new float[shapes.Count][];
        overlap = new float[shapes.Count];
        var pose = FingerspellHand.Pose.Make();
        for (int i = 0; i < shapes.Count; i++)
        {
            angles[i] = new float[FingerspellHand.JointCount];
            shapes[i].ToAngles(angles[i]);
            FingerspellHand.Solve(angles[i], ref pose);
            overlap[i] = FingerspellHand.Overlap(pose);
        }
    }

    public int IndexOf(string letter)
    {
        for (int i = 0; i < shapes.Count; i++)
            if (string.Equals(shapes[i].letter, letter, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    public string ToJson() => JsonUtility.ToJson(this, true);
}

/// <summary>
/// What the hand is asked to sign, over time: a list of handshapes, each held for a while, some with a motion
/// on top (J and Z are traced; a doubled letter gets a small bounce). The agent sees the target now and a
/// little ahead, so it can get ready for the next letter.
/// </summary>
public class FingerspellTimeline
{
    public enum Motion { None, J, Z, Bounce }

    public struct Entry
    {
        public int shape;
        public char letter;   // ' ' for the Rest pose between words
        public float start, duration;
        public Motion motion;
    }

    public readonly List<Entry> entries = new List<Entry>();
    public float End => entries.Count == 0 ? 0f : entries[entries.Count - 1].start + entries[entries.Count - 1].duration;

    public void Clear() => entries.Clear();

    public void Add(int shape, char letter, float duration, Motion motion = Motion.None)
    {
        entries.Add(new Entry { shape = shape, letter = letter, start = End, duration = duration, motion = motion });
    }

    /// <summary>The entry being signed at time t (the last one once it's over), or −1 if empty.</summary>
    public int IndexAt(float t)
    {
        if (entries.Count == 0) return -1;
        for (int i = entries.Count - 1; i >= 0; i--)
            if (t >= entries[i].start) return i;
        return 0;
    }

    /// <summary>The 25 target angles at time t.</summary>
    public void TargetAt(HandshapeSet set, float t, float[] q)
    {
        int i = IndexAt(t);
        if (i < 0) return;
        var e = entries[i];
        Array.Copy(set.angles[e.shape], q, FingerspellHand.JointCount);
        float u = Mathf.Clamp01((t - e.start) / Mathf.Max(e.duration, 1e-3f));
        switch (e.motion)
        {
            case Motion.J:
            {
                // I handshape; the pinky draws a J: the palm turns away while the hand dips and hooks.
                float s = Smooth(Mathf.InverseLerp(0.1f, 0.75f, u));
                q[2] += -90f * s;                     // twist
                q[4] += -15f * s;                     // toward the pinky
                q[1] += 12f * Mathf.Sin(Mathf.PI * s); // dip
                break;
            }
            case Motion.Z:
            {
                // Index traces a Z, as the signer would write it: across the top, diagonal, across the bottom.
                float s = Mathf.InverseLerp(0.05f, 0.85f, u) * 3f; // three strokes
                float x, y;                                       // −1..1, signer's view (x + = signer's right)
                if (s < 1f) { x = Mathf.Lerp(-1f, 1f, Smooth(s)); y = 1f; }
                else if (s < 2f) { float k = Smooth(s - 1f); x = Mathf.Lerp(1f, -1f, k); y = Mathf.Lerp(1f, -1f, k); }
                else { x = Mathf.Lerp(-1f, 1f, Smooth(Mathf.Min(s - 2f, 1f))); y = -1f; }
                q[0] += -9f * x;          // the signer's right is the viewer's left (−X)
                q[1] += 9f * (1f - y);    // lower = tipped toward the camera
                q[3] += -6f * (1f - y);   // and the wrist bent back a little so the index stays up
                break;
            }
            case Motion.Bounce:
                q[1] += 10f * Mathf.Sin(Mathf.PI * Mathf.Clamp01(Mathf.InverseLerp(0.15f, 0.55f, u)));
                break;
        }
        for (int j = 0; j < FingerspellHand.JointCount; j++)
            q[j] = Mathf.Clamp(q[j], FingerspellHand.Low[j], FingerspellHand.High[j]);
    }

    static float Smooth(float x) => x * x * (3f - 2f * x);

    /// <summary>
    /// Fill with a message. Letters A–Z are signed, spaces become a short Rest, anything else is skipped.
    /// A doubled letter bounces; J and Z take longer because they're traced.
    /// </summary>
    public void Spell(HandshapeSet set, string message, float holdTime, bool leadInRest = true)
    {
        Clear();
        int rest = set.IndexOf("Rest");
        if (leadInRest && rest >= 0) Add(rest, ' ', 0.4f);
        char prev = '\0';
        foreach (char raw in message.ToUpperInvariant())
        {
            if (raw == ' ' || raw == '\n')
            {
                if (prev != ' ' && rest >= 0) Add(rest, ' ', holdTime * 0.8f);
                prev = ' ';
                continue;
            }
            if (raw < 'A' || raw > 'Z') continue;
            int s = set.IndexOf(raw == 'J' ? "J" : raw.ToString());
            if (s < 0) continue;
            Motion m = raw == 'J' ? Motion.J : raw == 'Z' ? Motion.Z : raw == prev ? Motion.Bounce : Motion.None;
            float d = m == Motion.J || m == Motion.Z ? holdTime * 1.8f : holdTime;
            Add(s, raw, d, m);
            prev = raw;
        }
        if (rest >= 0) Add(rest, ' ', 1f);
    }
}
