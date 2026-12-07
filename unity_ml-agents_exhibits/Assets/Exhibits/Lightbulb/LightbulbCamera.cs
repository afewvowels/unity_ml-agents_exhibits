using UnityEngine;

/// <summary>
/// Looks down at both rooms of one Lightbulb area from the front, and shows its hit rate.
/// Press Tab in Play mode to hop to the next area (Space is the Speaker's switch when it's on keyboard).
/// </summary>
public class LightbulbCamera : MonoBehaviour
{
    public LightbulbArea target;
    public Vector3 offset = new Vector3(0f, 8.5f, -9f);
    public float smoothing = 4f;
    public bool showScore = true;

    LightbulbArea[] areas;

    void LateUpdate()
    {
#if ENABLE_INPUT_SYSTEM
        var k = UnityEngine.InputSystem.Keyboard.current;
        bool next = k != null && k.tabKey.wasPressedThisFrame;
#else
        bool next = Input.GetKeyDown(KeyCode.Tab);
#endif
        if (next)
        {
            if (areas == null)
            {
                areas = FindObjectsByType<LightbulbArea>();
                System.Array.Sort(areas, (a, b) => string.CompareOrdinal(a.name, b.name));
            }
            int i = System.Array.IndexOf(areas, target);
            if (areas.Length > 0) target = areas[(i + 1) % areas.Length];
        }
        if (!target) return;
        Vector3 focus = target.transform.position + new Vector3(0f, 0.8f, 0.4f);
        Vector3 pos = target.transform.position + offset;
        Quaternion rot = Quaternion.LookRotation(focus - pos);
        float s = 1f - Mathf.Exp(-smoothing * Time.deltaTime);
        transform.SetPositionAndRotation(Vector3.Lerp(transform.position, pos, s), Quaternion.Slerp(transform.rotation, rot, s));
    }

    void OnGUI()
    {
        if (!showScore || !target) return;
        GUI.Label(new Rect(12, 10, 600, 24),
            $"{target.name}   rounds {target.Rounds}   last 100: {target.RecentAccuracy:P0}   (chance 33%)");
    }
}
