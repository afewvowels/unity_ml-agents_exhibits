using UnityEngine;

/// <summary>
/// Looks at all three rooms of one Cipher area from the front, and shows how Bob and Eve are doing.
/// Press Tab in Play mode to hop to the next area (1-4 are for playing an agent yourself).
/// </summary>
public class CipherCamera : MonoBehaviour
{
    public CipherArea target;
    public Vector3 offset = new Vector3(0f, 9f, -11f);
    public float smoothing = 4f;
    public bool showScore = true;

    CipherArea[] areas;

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
                areas = FindObjectsByType<CipherArea>();
                System.Array.Sort(areas, (a, b) => string.CompareOrdinal(a.name, b.name));
            }
            int i = System.Array.IndexOf(areas, target);
            if (areas.Length > 0) target = areas[(i + 1) % areas.Length];
        }
        if (!target) return;
        Vector3 focus = target.transform.position + new Vector3(0f, 1.1f, 0.6f);
        Vector3 pos = target.transform.position + offset;
        Quaternion rot = Quaternion.LookRotation(focus - pos);
        float s = 1f - Mathf.Exp(-smoothing * Time.deltaTime);
        transform.SetPositionAndRotation(Vector3.Lerp(transform.position, pos, s), Quaternion.Slerp(transform.rotation, rot, s));
    }

    void OnGUI()
    {
        if (!showScore || !target) return;
        string key = target.KeyBits == CipherArea.Bits ? "4-bit key" : $"{target.KeyBits}-bit key";
        string hold = target.KeyHold == 1 ? "fresh every round" : $"kept for {target.KeyHold} rounds";
        var brain = target.Brain;
        string who = brain != null ? $"   brain: {brain.file.run} step {brain.Current.step} ({brain.Index + 1}/{brain.Count})" : "";
        GUI.Label(new Rect(12, 10, 1200, 24),
            $"{target.name}   rounds {target.Rounds}   last 100: Bob {target.RecentBob:P0} of bits, " +
            $"Eve {target.RecentEve:P0} (a coin flip is 50%)   {key}, {hold}{who}");
    }
}
