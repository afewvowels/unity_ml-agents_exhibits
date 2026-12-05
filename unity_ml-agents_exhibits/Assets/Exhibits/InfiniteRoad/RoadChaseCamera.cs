using UnityEngine;

/// <summary>Chase cam for Infinite Road. Snaps instead of swooping when the target teleports (new episode).</summary>
public class RoadChaseCamera : MonoBehaviour
{
    public Transform target;
    public Vector3 offset = new Vector3(0f, 4f, -9f);
    public float followSharpness = 5f;
    public float lookHeight = 1.5f;
    public float snapDistance = 30f;

    void LateUpdate()
    {
        if (target == null) return;

        Quaternion yaw = Quaternion.Euler(0f, target.eulerAngles.y, 0f);
        Vector3 want = target.position + yaw * offset;

        if (Vector3.Distance(transform.position, want) > snapDistance)
            transform.position = want;
        else
            transform.position = Vector3.Lerp(transform.position, want, 1f - Mathf.Exp(-followSharpness * Time.deltaTime));

        transform.LookAt(target.position + Vector3.up * lookHeight);
    }
}
