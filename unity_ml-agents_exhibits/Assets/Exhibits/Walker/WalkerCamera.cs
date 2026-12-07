using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// Follows a Walker from three-quarters behind, swinging round lazily as it turns so the view doesn't
/// jitter with every step. Space hops to the next walker (training scene); WalkerExhibit pins it to one.
/// Snaps when the walker teleports (new episode).
/// </summary>
public class WalkerCamera : MonoBehaviour
{
    public WalkerAgent agent;
    public float distance = 5.5f;
    public float height = 2.2f;
    [Tooltip("Degrees off directly behind, so the legs read from the side as well.")]
    public float sideAngle = 35f;
    public float followSharpness = 3f;
    public float turnSharpness = 1.2f;
    public float snapDistance = 8f;
    public bool allowHop = true;

    float yaw;
    bool placed;

    void LateUpdate()
    {
#if ENABLE_INPUT_SYSTEM
        if (allowHop && Keyboard.current != null && Keyboard.current.spaceKey.wasPressedThisFrame) Hop();
#else
        if (allowHop && Input.GetKeyDown(KeyCode.Space)) Hop();
#endif
        if (!agent || !agent.hips) return;
        // The hips' transform (interpolated, so it moves smoothly between 75 Hz physics steps).
        Vector3 focus = agent.hips.transform.position;

        // Heading: toward the target if there is one, else the way the hips face.
        Vector3 fwd = agent.target && agent.target.gameObject.activeInHierarchy ? agent.target.position - focus : agent.hips.transform.forward;
        fwd.y = 0f;
        float wantYaw = fwd.sqrMagnitude > 1e-4f ? Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg + sideAngle : yaw;

        Vector3 Want(float y) => focus + Quaternion.Euler(0f, y, 0f) * new Vector3(0f, height, -distance);
        if (!placed || Vector3.Distance(transform.position, Want(yaw)) > snapDistance)
        {
            yaw = wantYaw;
            transform.position = Want(yaw);
            placed = true;
        }
        else
        {
            yaw = Mathf.LerpAngle(yaw, wantYaw, 1f - Mathf.Exp(-turnSharpness * Time.deltaTime));
            transform.position = Vector3.Lerp(transform.position, Want(yaw), 1f - Mathf.Exp(-followSharpness * Time.deltaTime));
        }
        transform.rotation = Quaternion.LookRotation(focus + Vector3.up * 0.2f - transform.position, Vector3.up);
    }

    void Hop()
    {
        var all = FindObjectsByType<WalkerAgent>(FindObjectsInactive.Exclude, FindObjectsSortMode.InstanceID);
        if (all.Length == 0) return;
        int i = System.Array.IndexOf(all, agent);
        agent = all[(i + 1) % all.Length];
        placed = false;
    }
}
