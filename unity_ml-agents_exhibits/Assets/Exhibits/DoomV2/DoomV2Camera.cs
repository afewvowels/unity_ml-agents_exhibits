using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// Follows one Doom V2 agent from above and behind, so you can watch it play.
/// Tab hops to the next area's agent (Space is the pistol in Heuristic mode).
/// </summary>
public class DoomV2Camera : MonoBehaviour
{
    public DoomV2Agent target;
    public float height = 16f, back = 9f, smoothing = 4f;

    DoomV2Agent[] all;
    int index;

    void Start()
    {
        all = FindObjectsByType<DoomV2Agent>(FindObjectsSortMode.None);
        System.Array.Sort(all, (a, b) => string.CompareOrdinal(a.transform.parent.name, b.transform.parent.name));
        index = Mathf.Max(0, System.Array.IndexOf(all, target));
        if (!target && all.Length > 0) target = all[0];
        Snap();
    }

    void LateUpdate()
    {
#if ENABLE_INPUT_SYSTEM
        bool hop = Keyboard.current != null && Keyboard.current.tabKey.wasPressedThisFrame;
#else
        bool hop = Input.GetKeyDown(KeyCode.Tab);
#endif
        if (hop && all.Length > 0) { index = (index + 1) % all.Length; target = all[index]; Snap(); }
        if (!target) return;
        Vector3 want = Want();
        float k = 1f - Mathf.Exp(-smoothing * Time.deltaTime);
        transform.position = Vector3.Lerp(transform.position, want, k);
        transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(target.transform.position - want), k);
    }

    Vector3 Want() => target.transform.position + new Vector3(0f, height, -back);

    void Snap()
    {
        if (!target) return;
        transform.position = Want();
        transform.rotation = Quaternion.LookRotation(target.transform.position - transform.position);
    }
}
