using UnityEngine;

/// <summary>
/// Frames one pitch from the touchline stand, with a scoreboard. Space hops to the next pitch.
/// </summary>
public class SoccerCamera : MonoBehaviour
{
    public SoccerField target;
    [Range(20f, 89f)] public float pitch = 52f;
    public float distance = 30f;
    public float smoothing = 4f;
    public bool scoreboard = true;

    SoccerField[] fields;
    GUIStyle style;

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
            if (fields == null) fields = FindObjectsByType<SoccerField>(FindObjectsSortMode.InstanceID);
            int i = System.Array.IndexOf(fields, target);
            if (fields.Length > 0) target = fields[(i + 1) % fields.Length];
        }
        if (!target) return;

        Quaternion rot = Quaternion.Euler(pitch, 0f, 0f);
        Vector3 pos = target.transform.position - rot * Vector3.forward * distance;
        float s = 1f - Mathf.Exp(-smoothing * Time.deltaTime);
        transform.SetPositionAndRotation(Vector3.Lerp(transform.position, pos, s), Quaternion.Slerp(transform.rotation, rot, s));
    }

    void OnGUI()
    {
        if (!scoreboard || !target || target.World == null) return;
        if (style == null)
        {
            style = new GUIStyle(GUI.skin.label) { fontSize = 22, fontStyle = FontStyle.Bold, alignment = TextAnchor.UpperCenter };
            style.normal.textColor = Color.white;
            style.richText = true;
        }
        float t = target.Clock;
        string text = $"<color=#5aa9ff>BLUE {target.BlueScore}</color>   {(int)t / 60}:{(int)t % 60:00}   " +
                      $"<color=#c77dff>{target.PurpleScore} PURPLE</color>\n<size=13>{target.name} · draws {target.Draws} · Space: next pitch</size>";
        GUI.Label(new Rect(0, 10, Screen.width, 60), text, style);
    }
}
