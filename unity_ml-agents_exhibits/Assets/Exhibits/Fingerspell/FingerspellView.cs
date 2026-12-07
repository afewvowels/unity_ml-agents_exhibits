using UnityEngine;

/// <summary>
/// Draws the hand as a wooden artist's mannequin: a tapered forearm, a palm block, a pad at the thumb's base,
/// and a capsule per finger segment with darker ball joints between them. Purely visual: the hand is just
/// math (FingerspellHand), so there are no colliders. Put it on the agent's root; poses are relative to it
/// (the elbow is at its origin).
///
/// Build() makes the pieces (FingerspellSetup calls it, so they're saved in the prefab). Show() places them.
/// Optional ghost: small dots at the target letter's fingertips and middle joints.
/// </summary>
[ExecuteAlways]
public class FingerspellView : MonoBehaviour
{
    public Material wood;
    public Material joint;
    public Material ghost;
    public bool showGhost;

    [SerializeField, HideInInspector] Transform forearm, wristBall, palm, thumbPad;
    [SerializeField, HideInInspector] Transform[] segments, balls, ghosts;

    public bool IsBuilt => segments != null && segments.Length == 15 && forearm;

    public void Build()
    {
        var old = transform.Find("Mannequin");
        if (old) DestroyImmediate(old.gameObject);
        var root = new GameObject("Mannequin").transform;
        root.SetParent(transform, false);

        forearm = Piece(PrimitiveType.Capsule, "Forearm", root, wood);
        wristBall = Piece(PrimitiveType.Sphere, "WristBall", root, joint);
        palm = Piece(PrimitiveType.Cube, "Palm", root, wood);
        thumbPad = Piece(PrimitiveType.Sphere, "ThumbPad", root, wood);
        segments = new Transform[15];
        balls = new Transform[15];
        for (int i = 0; i < 15; i++)
        {
            segments[i] = Piece(PrimitiveType.Capsule, "Segment" + i, root, wood);
            balls[i] = Piece(PrimitiveType.Sphere, "Ball" + i, root, joint);
        }
        ghosts = new Transform[FingerspellHand.KeypointCount];
        for (int i = 0; i < ghosts.Length; i++)
        {
            ghosts[i] = Piece(PrimitiveType.Sphere, "Ghost" + i, root, ghost);
            ghosts[i].localScale = Vector3.one * (i < 5 ? 0.012f : 0.008f);
        }

        var rest = new float[FingerspellHand.JointCount];
        var pose = FingerspellHand.Pose.Make();
        FingerspellHand.Solve(rest, ref pose);
        Show(pose, pose);
    }

    static Transform Piece(PrimitiveType type, string name, Transform parent, Material mat)
    {
        var go = GameObject.CreatePrimitive(type);
        go.name = name;
        var col = go.GetComponent<Collider>();
        if (col) DestroyImmediate(col);
        go.transform.SetParent(parent, false);
        var mr = go.GetComponent<MeshRenderer>();
        if (mat) mr.sharedMaterial = mat;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
        return go.transform;
    }

    public void Show(in FingerspellHand.Pose p, in FingerspellHand.Pose target)
    {
        if (!IsBuilt || p.segA == null) return;

        Stretch(forearm, p.elbow + (p.wrist - p.elbow) * 0.08f, p.wrist, FingerspellHand.ArmRadius, 0.85f);
        wristBall.localPosition = p.wrist;
        wristBall.localScale = Vector3.one * 0.036f;

        palm.localPosition = p.wrist + p.palm * new Vector3(0f, 0.052f, 0.001f);
        palm.localRotation = p.palm;
        palm.localScale = new Vector3(0.078f, 0.084f, 0.026f);

        thumbPad.localPosition = p.wrist + p.palm * new Vector3(0.020f, 0.030f, -0.006f);
        thumbPad.localRotation = p.palm * Quaternion.Euler(0f, 0f, -35f);
        thumbPad.localScale = new Vector3(0.030f, 0.048f, 0.026f);

        for (int i = 0; i < 15; i++)
        {
            float r = p.segR[i];
            Stretch(segments[i], p.segA[i], p.segB[i], r, 0.88f);
            balls[i].localPosition = p.segA[i];
            balls[i].localScale = Vector3.one * (r * 2f * 0.97f);
        }

        bool g = showGhost && target.keypoints != null;
        for (int i = 0; i < ghosts.Length; i++)
        {
            if (ghosts[i].gameObject.activeSelf != g) ghosts[i].gameObject.SetActive(g);
            if (g) ghosts[i].localPosition = target.keypoints[i];
        }
    }

    /// <summary>Lay a capsule from a to b. thin scales its width so the joint balls show at the ends.</summary>
    static void Stretch(Transform t, Vector3 a, Vector3 b, float radius, float thin)
    {
        Vector3 d = b - a;
        float len = d.magnitude;
        t.localPosition = (a + b) * 0.5f;
        t.localRotation = len > 1e-6f ? Quaternion.FromToRotation(Vector3.up, d / len) : Quaternion.identity;
        float w = radius * 2f * thin;
        // Unity's capsule is 1 wide and 2 tall; its rounded ends should reach the joints
        t.localScale = new Vector3(w, (len + w) * 0.5f, w);
    }
}
