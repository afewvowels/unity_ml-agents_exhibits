using UnityEngine;

/// <summary>
/// Chase cam for the Biplane. Sits behind and above the plane and leans a little with its bank,
/// so turns read clearly without the horizon spinning. Snaps when the target teleports (new episode).
/// </summary>
public class BiplaneChaseCamera : MonoBehaviour
{
    public Transform target;
    public float distance = 14f;
    public float height = 3.5f;
    [Tooltip("Look this far ahead of the plane, so the next ring stays in view.")]
    public float lookAhead = 12f;
    [Range(0f, 1f)] [Tooltip("How much the camera rolls with the plane (0 = horizon stays level).")]
    public float bankFollow = 0.35f;
    public float followSharpness = 5f;
    public float rotationSharpness = 3f;
    public float snapDistance = 60f;

    Vector3 up = Vector3.up;
    Vector3 forward = Vector3.forward;

    void LateUpdate()
    {
        if (target == null) return;
        float k = 1f - Mathf.Exp(-rotationSharpness * Time.deltaTime);
        Vector3 wantUp = Vector3.Slerp(Vector3.up, target.up, bankFollow);
        up = Vector3.Slerp(up, wantUp, k).normalized;
        forward = Vector3.Slerp(forward, target.forward, k).normalized;

        Vector3 want = target.position - forward * distance + up * height;
        if (Vector3.Distance(transform.position, want) > snapDistance)
        {
            up = wantUp;
            forward = target.forward;
            want = target.position - forward * distance + up * height;
            transform.position = want;
        }
        else
        {
            transform.position = Vector3.Lerp(transform.position, want, 1f - Mathf.Exp(-followSharpness * Time.deltaTime));
        }
        transform.rotation = Quaternion.LookRotation(target.position + target.forward * lookAhead - transform.position, up);
    }
}
