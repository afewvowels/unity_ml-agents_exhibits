using UnityEngine;

/// <summary>
/// Looks down on one maze at a slant, framing the whole maze whatever its size.
/// Press Space in Play mode to hop to the next maze in the scene.
/// </summary>
public class MazeCamera : MonoBehaviour
{
    public MazeArea target;
    [Range(30f, 90f)] public float pitch = 62f;
    [Tooltip("Extra room around the maze.")]
    public float margin = 1.15f;
    public float smoothing = 4f;

    MazeArea[] areas;

    void LateUpdate()
    {
#if ENABLE_INPUT_SYSTEM
        var k = UnityEngine.InputSystem.Keyboard.current;
        bool next = k != null && k.spaceKey.wasPressedThisFrame;
#else
        bool next = Input.GetKeyDown(KeyCode.Space);
#endif
        if (next)
        {
            if (areas == null)
            {
                areas = FindObjectsByType<MazeArea>();
                System.Array.Sort(areas, (a, b) => string.CompareOrdinal(a.name, b.name));
            }
            int i = System.Array.IndexOf(areas, target);
            if (areas.Length > 0) target = areas[(i + 1) % areas.Length];
        }
        if (!target) return;

        var cam = GetComponent<Camera>();
        float extent = target.World.Size > 0 ? target.World.Size * target.cellSize : 16f;
        float fov = cam ? cam.fieldOfView : 60f;
        float dist = extent * 0.5f * margin / Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad) + 2f;

        Quaternion rot = Quaternion.Euler(pitch, 0f, 0f);
        Vector3 pos = target.transform.position - rot * Vector3.forward * dist;
        float s = 1f - Mathf.Exp(-smoothing * Time.deltaTime);
        transform.SetPositionAndRotation(Vector3.Lerp(transform.position, pos, s), Quaternion.Slerp(transform.rotation, rot, s));
    }
}
