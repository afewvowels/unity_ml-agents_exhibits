using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// Parking Lot camera. Overview (default): looks down on the whole lot at an angle, re-framing
/// when a new lot is generated. Chase: follows the car from above and behind. C toggles.
/// </summary>
public class ParkingCamera : MonoBehaviour
{
    public ParkingAgent agent;
    public bool chase = false;
    [Range(20f, 89f)] public float overviewPitch = 60f;
    public float overviewPadding = 1.15f;
    public Vector3 chaseOffset = new Vector3(0f, 9f, -8f);
    public float sharpness = 4f;

    void LateUpdate()
    {
#if ENABLE_INPUT_SYSTEM
        if (Keyboard.current != null && Keyboard.current.cKey.wasPressedThisFrame) chase = !chase;
#else
        if (Input.GetKeyDown(KeyCode.C)) chase = !chase;
#endif
        if (!agent || !agent.world) return;
        var world = agent.world;
        Transform wt = world.transform;
        Vector3 want, look;

        if (chase)
        {
            Quaternion yaw = Quaternion.Euler(0f, agent.transform.eulerAngles.y, 0f);
            want = agent.transform.position + yaw * chaseOffset;
            look = agent.transform.position;
        }
        else
        {
            look = wt.TransformPoint(new Vector3(world.Width * 0.5f, 0f, world.Height * 0.5f));
            var cam = GetComponent<Camera>();
            float fov = cam ? cam.fieldOfView : 60f;
            float aspect = cam ? cam.aspect : 16f / 9f;
            float size = Mathf.Max(world.Height, world.Width / aspect) * overviewPadding;
            float dist = size * 0.5f / Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad);
            Quaternion rot = wt.rotation * Quaternion.Euler(overviewPitch, 0f, 0f);
            want = look - rot * Vector3.forward * dist;
        }

        float k = 1f - Mathf.Exp(-sharpness * Time.deltaTime);
        if ((transform.position - want).magnitude > 60f) transform.position = want;
        else transform.position = Vector3.Lerp(transform.position, want, k);
        transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(look - transform.position), k * 1.5f);
    }
}
