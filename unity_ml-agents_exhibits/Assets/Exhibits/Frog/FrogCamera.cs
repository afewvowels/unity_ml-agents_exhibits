using UnityEngine;

/// <summary>
/// Watches one frog from behind and above, turning with it. N hops to the next frog. Tab toggles a
/// picture-in-picture of what the frog's own camera sees: the agent's 84 x 84, enlarged and pixelated, and
/// in grayscale when its Camera Sensor has Grayscale ticked, converted the way ML-Agents does it (R+G+B)/3,
/// so it's exactly what the brain gets.
/// The label shows its catches and hit rate since Play.
/// </summary>
public class FrogCamera : MonoBehaviour
{
    public FrogAgent target;
    public float distance = 0.9f;
    public float height = 0.55f;
    public float smoothing = 4f;
    public bool showEyeView = true;
    [Tooltip("Size of the eye view on screen, as a fraction of the screen height.")]
    public float eyeViewSize = 0.32f;

    FrogAgent[] agents;
    RenderTexture eyeRT;
    Texture2D eyeTex;
    Color32[] pixels;
    Camera eyeCam;
    bool grayscale;
    const int ViewSize = 84;

    void LateUpdate()
    {
#if ENABLE_INPUT_SYSTEM
        var k = UnityEngine.InputSystem.Keyboard.current;
        bool next = k != null && k.nKey.wasPressedThisFrame;
        bool toggle = k != null && k.tabKey.wasPressedThisFrame;
#else
        bool next = Input.GetKeyDown(KeyCode.N);
        bool toggle = Input.GetKeyDown(KeyCode.Tab);
#endif
        if (toggle) showEyeView = !showEyeView;
        if (next)
        {
            if (agents == null)
            {
                agents = FindObjectsByType<FrogAgent>();
                System.Array.Sort(agents, (a, b) => string.CompareOrdinal(a.transform.parent.name, b.transform.parent.name));
            }
            int i = System.Array.IndexOf(agents, target);
            if (agents.Length > 0) target = agents[(i + 1) % agents.Length];
            eyeCam = null;
        }
        if (!target) return;

        Transform t = target.transform;
        Vector3 fwd = t.forward;
        Vector3 pos = t.position - fwd * distance + Vector3.up * height;
        Quaternion rot = Quaternion.LookRotation(t.position + fwd * 0.55f + Vector3.up * 0.25f - pos, Vector3.up);
        float s = 1f - Mathf.Exp(-smoothing * Time.deltaTime);
        transform.SetPositionAndRotation(Vector3.Lerp(transform.position, pos, s), Quaternion.Slerp(transform.rotation, rot, s));

        if (showEyeView)
        {
            if (!eyeCam)
            {
                var sensor = target.GetComponent<Unity.MLAgents.Sensors.CameraSensorComponent>();
                eyeCam = sensor ? sensor.Camera : null;
                grayscale = sensor && sensor.Grayscale;
            }
            if (eyeCam)
            {
                // Same formats as ML-Agents' camera sensor, so the colours (and the gray) match.
                if (!eyeRT) eyeRT = new RenderTexture(ViewSize, ViewSize, 24, RenderTextureFormat.Default, RenderTextureReadWrite.Default);
                if (!eyeTex) eyeTex = new Texture2D(ViewSize, ViewSize, TextureFormat.RGB24, false) { filterMode = FilterMode.Point };
                var old = eyeCam.targetTexture;
                eyeCam.targetTexture = eyeRT;
                eyeCam.Render();
                eyeCam.targetTexture = old;

                var prevActive = RenderTexture.active;
                RenderTexture.active = eyeRT;
                eyeTex.ReadPixels(new Rect(0, 0, ViewSize, ViewSize), 0, 0);
                RenderTexture.active = prevActive;
                if (grayscale)
                {
                    pixels = eyeTex.GetPixels32();
                    for (int i = 0; i < pixels.Length; i++)
                    {
                        var c = pixels[i];
                        byte g = (byte)((c.r + c.g + c.b) / 3);
                        pixels[i] = new Color32(g, g, g, 255);
                    }
                    eyeTex.SetPixels32(pixels);
                }
                eyeTex.Apply(false);
            }
        }
    }

    void OnGUI()
    {
        if (target)
        {
            int c = target.TotalCatches, f = target.TotalFlicks;
            string rate = f > 0 ? $"{100f * c / f:0}%" : "–";
            GUI.Label(new Rect(12f, 12f, 500f, 22f), $"{target.transform.parent.name}   flies caught {c}   tongue flicks {f}   hit rate {rate}");
            GUI.Label(new Rect(12f, 32f, 500f, 22f), "N: next frog   Tab: frog's-eye view");
        }
        if (!showEyeView || !eyeTex) return;
        float size = Screen.height * eyeViewSize;
        var r = new Rect(Screen.width - size - 12f, 12f, size, size);
        GUI.DrawTexture(r, eyeTex, ScaleMode.StretchToFill, false);
        GUI.Label(new Rect(r.x, r.yMax + 2f, size, 20f), grayscale ? "What it sees: 84 x 84 grayscale" : "What it sees: 84 x 84");
    }

    void OnDestroy()
    {
        if (eyeRT) eyeRT.Release();
        if (eyeTex) Destroy(eyeTex);
    }
}
