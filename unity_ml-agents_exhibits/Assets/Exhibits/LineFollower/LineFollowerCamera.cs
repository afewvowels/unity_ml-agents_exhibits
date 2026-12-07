using UnityEngine;

/// <summary>
/// Follows one rover from above and behind. Space hops to the next rover. Tab toggles a picture-in-picture
/// of what the rover's own camera sees (rendered at the agent's 64 x 48, enlarged and pixelated).
/// </summary>
public class LineFollowerCamera : MonoBehaviour
{
    public LineFollowerAgent target;
    public float distance = 1.6f;
    public float height = 1.3f;
    public float smoothing = 5f;
    public bool showEyeView = true;
    [Tooltip("Size of the eye view on screen, as a fraction of the screen height.")]
    public float eyeViewSize = 0.3f;

    LineFollowerAgent[] agents;
    RenderTexture eyeRT;
    Camera eyeCam;

    void LateUpdate()
    {
#if ENABLE_INPUT_SYSTEM
        var k = UnityEngine.InputSystem.Keyboard.current;
        bool next = k != null && k.spaceKey.wasPressedThisFrame;
        bool toggle = k != null && k.tabKey.wasPressedThisFrame;
#else
        bool next = Input.GetKeyDown(KeyCode.Space);
        bool toggle = Input.GetKeyDown(KeyCode.Tab);
#endif
        if (toggle) showEyeView = !showEyeView;
        if (next)
        {
            if (agents == null)
            {
                agents = FindObjectsByType<LineFollowerAgent>();
                System.Array.Sort(agents, (a, b) => string.CompareOrdinal(a.transform.parent.name, b.transform.parent.name));
            }
            int i = System.Array.IndexOf(agents, target);
            if (agents.Length > 0) target = agents[(i + 1) % agents.Length];
            eyeCam = null;
        }
        if (!target) return;

        Transform t = target.transform;
        Vector3 flatFwd = Vector3.ProjectOnPlane(t.forward, Vector3.up).normalized;
        Vector3 pos = t.position - flatFwd * distance + Vector3.up * height;
        Quaternion rot = Quaternion.LookRotation(t.position + flatFwd * 0.6f - pos, Vector3.up);
        float s = 1f - Mathf.Exp(-smoothing * Time.deltaTime);
        transform.SetPositionAndRotation(Vector3.Lerp(transform.position, pos, s), Quaternion.Slerp(transform.rotation, rot, s));

        if (showEyeView)
        {
            if (!eyeCam)
            {
                var sensor = target.GetComponent<Unity.MLAgents.Sensors.CameraSensorComponent>();
                eyeCam = sensor ? sensor.Camera : null;
            }
            if (eyeCam)
            {
                if (!eyeRT) eyeRT = new RenderTexture(64, 48, 16) { filterMode = FilterMode.Point };
                var old = eyeCam.targetTexture;
                eyeCam.targetTexture = eyeRT;
                eyeCam.Render();
                eyeCam.targetTexture = old;
            }
        }
    }

    void OnGUI()
    {
        if (!showEyeView || !eyeRT) return;
        float hgt = Screen.height * eyeViewSize, wid = hgt * 64f / 48f;
        var r = new Rect(Screen.width - wid - 12f, 12f, wid, hgt);
        GUI.DrawTexture(r, eyeRT, ScaleMode.StretchToFill, false);
        GUI.Label(new Rect(r.x, r.yMax + 2f, wid, 20f), "What it sees: 64 x 48  ·  Tab hides");
    }

    void OnDestroy()
    {
        if (eyeRT) eyeRT.Release();
    }
}
