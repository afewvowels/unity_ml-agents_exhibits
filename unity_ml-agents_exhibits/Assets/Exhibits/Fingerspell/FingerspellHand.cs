using System;
using UnityEngine;

/// <summary>
/// The Fingerspell mannequin hand: 25 joints, no physics. Pure kinematics, so the web page can copy it into
/// JavaScript exactly (sim/fingerspell/hand.py is the same math in Python; keep all three in step).
///
/// Frame: metres and degrees, relative to the elbow, which is fixed at the hand's origin. The forearm points
/// up +Y. +X is the viewer's right and the camera looks along +Z, so this RIGHT hand faces its palm to the
/// camera (palm normal −Z): thumb on +X, pinky on −X.
///
/// Joints (this order everywhere: observations, actions, the JSON):
///   0 armTilt   + leans the forearm toward +X       5 thumbSweep + swings the thumb across the palm
///   1 armPitch  + tips the forearm toward the camera 6 thumbLift  + raises it off the palm, toward the camera
///   2 armTwist  + turns the palm toward −X           7 thumbMcp, 8 thumbIp  + curl it
///   3 wristFlex + bends the hand toward the palm     9.. index, middle, ring, pinky × (spread, mcp, pip, dip):
///   4 wristSide + bends it toward the thumb              spread + leans toward the thumb; mcp/pip/dip + curl
///
/// Each joint is position-controlled: an action picks a target angle across the joint's limits, and the joint
/// heads there at up to its max speed, with a little inertia (it can't change speed instantly).
/// </summary>
[Serializable]
public class FingerspellHand
{
    public const int JointCount = 25;
    public const int KeypointCount = 10; // 5 tips (thumb first), then the 5 middle joints

    public static readonly string[] JointNames =
    {
        "armTilt", "armPitch", "armTwist", "wristFlex", "wristSide",
        "thumbSweep", "thumbLift", "thumbMcp", "thumbIp",
        "indexSpread", "indexMcp", "indexPip", "indexDip",
        "middleSpread", "middleMcp", "middlePip", "middleDip",
        "ringSpread", "ringMcp", "ringPip", "ringDip",
        "pinkySpread", "pinkyMcp", "pinkyPip", "pinkyDip",
    };

    // Limits (deg) and max speed (deg/s), same order
    public static readonly float[] Low =
        { -30, -20, -100, -60, -25,   -30, -10, -10, -20,   -20, -20, 0, 0,  -20, -20, 0, 0,  -20, -20, 0, 0,  -20, -20, 0, 0 };
    public static readonly float[] High =
        { 90, 90, 100, 70, 30,   70, 90, 70, 90,   25, 100, 115, 85,  25, 100, 115, 85,  25, 100, 115, 85,  25, 100, 115, 85 };
    public static readonly float[] MaxSpeed =
        { 160, 160, 240, 300, 240,   400, 400, 500, 500,   300, 500, 600, 600,  300, 500, 600, 600,  300, 500, 600, 600,  300, 500, 600, 600 };

    // Body (metres). Palm frame: origin at the wrist, fingers up +Y, palm normal −Z.
    public const float Forearm = 0.26f;
    public static readonly Vector3[] Knuckle =
        { new Vector3(0.027f, 0.093f, 0f), new Vector3(0.008f, 0.097f, 0f), new Vector3(-0.011f, 0.093f, 0f), new Vector3(-0.028f, 0.083f, 0f) };
    public static readonly float[] Splay = { 4f, 0f, -4f, -9f };
    public static readonly float[,] Lengths =
        { { 0.042f, 0.025f, 0.019f }, { 0.046f, 0.029f, 0.020f }, { 0.043f, 0.027f, 0.019f }, { 0.034f, 0.020f, 0.018f } };
    public static readonly float[] Radii = { 0.0095f, 0.0088f, 0.0080f };
    public static readonly Vector3 ThumbBase = new Vector3(0.022f, 0.020f, -0.008f);
    public static readonly float[] ThumbLengths = { 0.042f, 0.031f, 0.026f };
    public static readonly float[] ThumbRadii = { 0.0125f, 0.0105f, 0.0095f };
    public const float ThumbSplay = 40f;  // at rest the thumb leans this far out toward +X
    public const float ThumbRoll = 60f;   // its curl axis is turned this far, minus 0.3 × lift
    public const float ArmRadius = 0.024f;

    [Tooltip("How quickly a joint heads for its target: speed = gap × this, up to its max speed (1/s).")]
    public float gain = 14f;
    [Tooltip("Seconds to go from still to full speed (inertia).")]
    public float spinUp = 0.06f;

    public readonly float[] angle = new float[JointCount];
    public readonly float[] speed = new float[JointCount];
    public readonly float[] target = new float[JointCount];

    // ---------- Pose results (filled by Solve) ----------

    /// <summary>15 digit segments: thumb 0–2, index 3–5, middle 6–8, ring 9–11, pinky 12–14.</summary>
    public struct Pose
    {
        public Vector3 elbow, wrist;
        public Quaternion forearm, palm;
        public Vector3[] segA, segB;
        public float[] segR;
        public Vector3[] keypoints;
        public Vector3 palmNormal, palmUp;

        public static Pose Make() => new Pose
        {
            segA = new Vector3[15], segB = new Vector3[15], segR = new float[15], keypoints = new Vector3[KeypointCount]
        };
    }

    static Quaternion Rx(float a) => Quaternion.AngleAxis(a, Vector3.right);
    static Quaternion Ry(float a) => Quaternion.AngleAxis(a, Vector3.up);
    static Quaternion Rz(float a) => Quaternion.AngleAxis(a, Vector3.forward);

    /// <summary>Forward kinematics for any set of 25 angles (deg), into pose (reused, no allocation).</summary>
    public static void Solve(float[] q, ref Pose pose)
    {
        Quaternion arm = Rz(-q[0]) * Rx(-q[1]) * Ry(q[2]);
        Vector3 wrist = arm * (Vector3.up * Forearm);
        Quaternion R = arm * Rx(-q[3]) * Rz(-q[4]);
        pose.elbow = Vector3.zero;
        pose.wrist = wrist;
        pose.forearm = arm;
        pose.palm = R;

        float lift = q[6];
        Quaternion Rt = R * Rz(-ThumbSplay) * Rz(q[5]) * Rx(-lift) * Ry(ThumbRoll - 0.3f * lift);
        Vector3 p0 = wrist + R * ThumbBase;
        Vector3 p1 = p0 + Rt * (Vector3.up * ThumbLengths[0]);
        Rt *= Rx(-q[7]);
        Vector3 p2 = p1 + Rt * (Vector3.up * ThumbLengths[1]);
        Rt *= Rx(-q[8]);
        Vector3 p3 = p2 + Rt * (Vector3.up * ThumbLengths[2]);
        Set(ref pose, 0, p0, p1, ThumbRadii[0]);
        Set(ref pose, 1, p1, p2, ThumbRadii[1]);
        Set(ref pose, 2, p2, p3, ThumbRadii[2]);
        pose.keypoints[0] = p3;
        pose.keypoints[5] = p2;

        for (int f = 0; f < 4; f++)
        {
            int j = 9 + f * 4;
            Quaternion Rf = R * Rz(-(Splay[f] + q[j])) * Rx(-q[j + 1]);
            Vector3 a = wrist + R * Knuckle[f];
            Vector3 b = a + Rf * (Vector3.up * Lengths[f, 0]);
            Rf *= Rx(-q[j + 2]);
            Vector3 c = b + Rf * (Vector3.up * Lengths[f, 1]);
            Rf *= Rx(-q[j + 3]);
            Vector3 d = c + Rf * (Vector3.up * Lengths[f, 2]);
            int s = 3 + f * 3;
            Set(ref pose, s, a, b, Radii[0]);
            Set(ref pose, s + 1, b, c, Radii[1]);
            Set(ref pose, s + 2, c, d, Radii[2]);
            pose.keypoints[1 + f] = d;
            pose.keypoints[6 + f] = b;
        }
        pose.palmNormal = R * Vector3.back;
        pose.palmUp = R * Vector3.up;
    }

    static void Set(ref Pose p, int i, Vector3 a, Vector3 b, float r)
    {
        p.segA[i] = a; p.segB[i] = b; p.segR[i] = r;
    }

    /// <summary>Deepest overlap (m) between capsules of different digits (0 if none).</summary>
    public static float Overlap(in Pose p)
    {
        float worst = 0f;
        for (int i = 0; i < 15; i++)
            for (int j = i + 1; j < 15; j++)
            {
                if (i / 3 == j / 3) continue; // same digit
                float d = SegmentDistance(p.segA[i], p.segB[i], p.segA[j], p.segB[j]);
                worst = Mathf.Max(worst, p.segR[i] + p.segR[j] - d);
            }
        return worst;
    }

    static float SegmentDistance(Vector3 p1, Vector3 q1, Vector3 p2, Vector3 q2)
    {
        Vector3 d1 = q1 - p1, d2 = q2 - p2, r = p1 - p2;
        float a = Vector3.Dot(d1, d1), e = Vector3.Dot(d2, d2), f = Vector3.Dot(d2, r);
        float c = Vector3.Dot(d1, r), b = Vector3.Dot(d1, d2);
        float denom = a * e - b * b;
        float s = denom > 1e-12f ? Mathf.Clamp01((b * f - c * e) / denom) : 0f;
        float t = (b * s + f) / e;
        if (t < 0f) { t = 0f; s = Mathf.Clamp01(-c / a); }
        else if (t > 1f) { t = 1f; s = Mathf.Clamp01((b - c) / a); }
        return ((p1 + d1 * s) - (p2 + d2 * t)).magnitude;
    }

    // ---------- Motion ----------

    /// <summary>Snap every joint to these angles, standing still.</summary>
    public void SetPose(float[] q)
    {
        for (int i = 0; i < JointCount; i++)
        {
            angle[i] = target[i] = Mathf.Clamp(q[i], Low[i], High[i]);
            speed[i] = 0f;
        }
    }

    /// <summary>Actions −1..1 pick each joint's target across its limits.</summary>
    public void SetTargets(float[] actions)
    {
        for (int i = 0; i < JointCount; i++)
            target[i] = Mathf.Lerp(Low[i], High[i], (Mathf.Clamp(actions[i], -1f, 1f) + 1f) * 0.5f);
    }

    /// <summary>Move every joint toward its target for dt seconds.</summary>
    public void Step(float dt)
    {
        for (int i = 0; i < JointCount; i++)
        {
            float want = Mathf.Clamp((target[i] - angle[i]) * gain, -MaxSpeed[i], MaxSpeed[i]);
            float maxChange = MaxSpeed[i] / spinUp * dt;
            speed[i] += Mathf.Clamp(want - speed[i], -maxChange, maxChange);
            angle[i] += speed[i] * dt;
            if (angle[i] < Low[i]) { angle[i] = Low[i]; speed[i] = 0f; }
            else if (angle[i] > High[i]) { angle[i] = High[i]; speed[i] = 0f; }
        }
    }

    public static float Normalize(int i, float deg) => (deg - Low[i]) / (High[i] - Low[i]) * 2f - 1f;
}
