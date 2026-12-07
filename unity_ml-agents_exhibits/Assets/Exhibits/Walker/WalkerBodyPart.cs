using UnityEngine;

/// <summary>
/// One rigid piece of the Walker ragdoll: its Rigidbody, the ConfigurableJoint that hangs it from its
/// parent piece (none on the hips), ground contact, and its starting pose.
///
/// The joint's angular limits say which axes the brain drives: an axis with low == high limits is locked,
/// any other axis gets one action, mapped across the limit range. One more action sets the joint's
/// strength (the slerp drive's maximum force). The joint's axis is the piece's local X (bend), secondary
/// axis local Y (twist, along a limb), so Z is the sideways swing.
///
/// Built by Exhibits > Create Scene > Walker (WalkerSetup.cs); WalkerAgent runs all the pieces.
/// </summary>
[RequireComponent(typeof(Rigidbody))]
public class WalkerBodyPart : MonoBehaviour
{
    [Tooltip("The piece this one hangs from (none for the hips).")]
    public WalkerBodyPart parent;
    [Tooltip("Feet may touch the ground. Anything else touching it ends the episode.")]
    public bool mayTouchGround;

    [HideInInspector] public Rigidbody rb;
    [HideInInspector] public ConfigurableJoint joint;

    /// <summary>True while touching the arena floor.</summary>
    public bool TouchingGround { get; private set; }
    /// <summary>Strength last set, 0..1.</summary>
    public float Strength { get; private set; }

    public bool DriveX { get; private set; }
    public bool DriveY { get; private set; }
    public bool DriveZ { get; private set; }

    /// <summary>Actions this piece takes: one per driven axis, plus strength. 0 for the hips.</summary>
    public int ActionCount => joint ? (DriveX ? 1 : 0) + (DriveY ? 1 : 0) + (DriveZ ? 1 : 0) + 1 : 0;

    Collider ground;
    Vector3 startLocalPos;
    Quaternion startLocalRot;
    float maxSpring, damper, maxForce;

    public void Init(Collider groundCollider, float spring, float damping, float force, int solverIterations)
    {
        rb = GetComponent<Rigidbody>();
        joint = GetComponent<ConfigurableJoint>();
        ground = groundCollider;
        maxSpring = spring;
        damper = damping;
        maxForce = force;
        startLocalPos = transform.localPosition;
        startLocalRot = transform.localRotation;
        rb.solverIterations = solverIterations;
        rb.solverVelocityIterations = solverIterations;
        rb.maxAngularVelocity = 50f;
        if (joint)
        {
            DriveX = joint.angularXMotion != ConfigurableJointMotion.Locked;
            DriveY = joint.angularYMotion != ConfigurableJointMotion.Locked;
            DriveZ = joint.angularZMotion != ConfigurableJointMotion.Locked;
            joint.rotationDriveMode = RotationDriveMode.Slerp;
        }
        SetStrength(1f);
    }

    /// <summary>Back to the starting pose (relative to the walker's root), at rest.</summary>
    public void ResetPose()
    {
        transform.localPosition = startLocalPos;
        transform.localRotation = startLocalRot;
        rb.position = transform.position;
        rb.rotation = transform.rotation;
        rb.linearVelocity = Vector3.zero;
        rb.angularVelocity = Vector3.zero;
        TouchingGround = false;
        if (joint) joint.targetRotation = Quaternion.identity;
        SetStrength(1f);
    }

    /// <summary>Targets for the driven axes, each -1..1 across that axis's limits.</summary>
    public void SetTargets(float x, float y, float z)
    {
        if (!joint) return;
        float ax = DriveX ? Mathf.Lerp(joint.lowAngularXLimit.limit, joint.highAngularXLimit.limit, (Mathf.Clamp(x, -1f, 1f) + 1f) * 0.5f) : 0f;
        float ay = DriveY ? joint.angularYLimit.limit * Mathf.Clamp(y, -1f, 1f) : 0f;
        float az = DriveZ ? joint.angularZLimit.limit * Mathf.Clamp(z, -1f, 1f) : 0f;
        joint.targetRotation = Quaternion.Euler(ax, ay, az);
    }

    /// <summary>The action (-1..1) that asks for an axis's rest angle (0°), for the Stand heuristic.</summary>
    public float RestAction(int axis)
    {
        if (!joint) return 0f;
        if (axis == 0)
        {
            float lo = joint.lowAngularXLimit.limit, hi = joint.highAngularXLimit.limit;
            return hi > lo ? Mathf.Clamp((0f - lo) / (hi - lo) * 2f - 1f, -1f, 1f) : 0f;
        }
        return 0f; // Y and Z limits are symmetric
    }

    /// <summary>Strength from an action -1..1 (0..1 of the maximum force).</summary>
    public void SetStrengthAction(float a) => SetStrength((Mathf.Clamp(a, -1f, 1f) + 1f) * 0.5f);

    public void SetStrength(float s)
    {
        Strength = Mathf.Clamp01(s);
        if (!joint) return;
        joint.slerpDrive = new JointDrive
        {
            positionSpring = maxSpring,
            positionDamper = damper,
            maximumForce = Mathf.Max(1f, Strength * maxForce),
        };
    }

    /// <summary>This piece's rotation relative to its parent piece.</summary>
    public Quaternion LocalRotation => parent ? Quaternion.Inverse(parent.transform.rotation) * transform.rotation : transform.rotation;

    void OnCollisionEnter(Collision c) { if (c.collider == ground) TouchingGround = true; }
    void OnCollisionStay(Collision c) { if (c.collider == ground) TouchingGround = true; }
    void OnCollisionExit(Collision c) { if (c.collider == ground) TouchingGround = false; }
}
