using UnityEngine;
using Unity.MLAgents;
using Unity.MLAgents.Policies;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// Runs Fingerspell as an exhibit when you press Play without a trainer (the website version is a JavaScript
/// page; this is for trying a brain in the editor). When a trainer is connected it does nothing.
/// Otherwise it hides every area but the first and puts that hand in exhibit mode.
///
/// Type a message and press Enter: the hand spells it. Up/Down change the speed, Tab shows the target dots
/// (the ghost), Escape clears what you've typed.
/// To show a different checkpoint, copy its .onnx over Assets/Exhibits/Fingerspell/Models/Fingerspell.onnx
/// and run Create Scene again (or drag it into Model here).
/// </summary>
public class FingerspellExhibit : MonoBehaviour
{
    [Tooltip("The hand to show. Empty = the one the main camera is looking at.")]
    public FingerspellAgent agent;
    [Tooltip("The trained brain to show. Empty = whatever the agent already has (Heuristic = a perfect signer).")]
    public Unity.InferenceEngine.ModelAsset model;
    public string startMessage = "HELLO WORLD";
    [Tooltip("Seconds per letter.")]
    public float holdTime = 0.8f;

    string typed = "";
    string message = "";
    GUIStyle big, small;

    void Awake()
    {
        if (Academy.Instance.IsCommunicatorOn) { enabled = false; return; }

        var all = FindObjectsByType<FingerspellAgent>(FindObjectsSortMode.None);
        if (!agent) agent = NearestToCamera(all);
        if (!agent) { enabled = false; return; }
        foreach (var other in all)
        {
            if (other == agent) continue;
            var area = other.transform.parent ? other.transform.parent.gameObject : other.gameObject;
            area.SetActive(false);
        }
        // Use the brain's best guess, not the noisy samples it explores with in training (that's the jitter)
        var bp = agent.GetComponent<BehaviorParameters>();
        if (bp) bp.DeterministicInference = true;
        if (model) agent.SetModel("Fingerspell", model, InferenceDevice.Default);
        agent.exhibitMode = true;
        agent.MaxStep = 0;
    }

    /// <summary>The hand the main camera is looking at (the one it frames), else the first.</summary>
    static FingerspellAgent NearestToCamera(FingerspellAgent[] all)
    {
        if (all.Length == 0) return null;
        var cam = Camera.main;
        if (!cam) return all[0];
        FingerspellAgent best = null;
        float bestDist = float.MaxValue;
        foreach (var a in all)
        {
            // distance from the camera's line of sight
            Vector3 d = a.transform.position + Vector3.up * 0.3f - cam.transform.position;
            float off = Vector3.Cross(cam.transform.forward, d).magnitude;
            if (Vector3.Dot(d, cam.transform.forward) > 0f && off < bestDist) { bestDist = off; best = a; }
        }
        return best ? best : all[0];
    }

    void Start()
    {
        if (!agent) return;
        agent.LoadShapes();
        var rest = agent.Shapes.IndexOf("Rest");
        if (rest >= 0) agent.hand.SetPose(agent.Shapes.angles[rest]);
        Spell(startMessage);
    }

#if ENABLE_INPUT_SYSTEM
    void OnEnable() { if (Keyboard.current != null) Keyboard.current.onTextInput += OnText; }
    void OnDisable() { if (Keyboard.current != null) Keyboard.current.onTextInput -= OnText; }

    void OnText(char c)
    {
        if (char.IsLetter(c) || c == ' ') typed += char.ToUpperInvariant(c);
    }
#endif

    /// <summary>Spell a message (also callable from a web page by SendMessage).</summary>
    public void Spell(string text)
    {
        message = text.ToUpperInvariant();
        agent.Spell(message, holdTime);
    }

    public void SetHoldTime(float seconds) => holdTime = Mathf.Clamp(seconds, 0.3f, 2f);

    void Update()
    {
#if ENABLE_INPUT_SYSTEM
        var k = Keyboard.current;
        if (k == null) return;
        if (k.enterKey.wasPressedThisFrame || k.numpadEnterKey.wasPressedThisFrame)
        {
            if (typed.Trim().Length > 0) Spell(typed.Trim());
            typed = "";
        }
        if (k.backspaceKey.wasPressedThisFrame && typed.Length > 0) typed = typed.Substring(0, typed.Length - 1);
        if (k.escapeKey.wasPressedThisFrame) typed = "";
        if (k.upArrowKey.wasPressedThisFrame) SetHoldTime(holdTime - 0.1f);
        if (k.downArrowKey.wasPressedThisFrame) SetHoldTime(holdTime + 0.1f);
        if (k.tabKey.wasPressedThisFrame && agent.view) agent.view.showGhost = !agent.view.showGhost;
#endif
    }

    void OnGUI()
    {
        if (!agent || agent.Timeline.entries.Count == 0) return;
        big ??= new GUIStyle(GUI.skin.label) { fontSize = 96, fontStyle = FontStyle.Bold, alignment = TextAnchor.UpperRight };
        small ??= new GUIStyle(GUI.skin.label) { fontSize = 20, richText = true };

        int i = agent.Timeline.IndexAt(agent.Clock);
        char now = agent.Timeline.entries[i].letter;
        GUI.Label(new Rect(Screen.width - 220, 20, 200, 120), now == ' ' ? "" : now.ToString(), big);

        // The message with the current letter highlighted
        int letterIndex = 0;
        for (int e = 0; e < i; e++) if (agent.Timeline.entries[e].letter != ' ') letterIndex++;
        var sb = new System.Text.StringBuilder();
        int seen = 0;
        foreach (char c in message)
        {
            bool isLetter = c >= 'A' && c <= 'Z';
            if (isLetter && seen == letterIndex && now != ' ') sb.Append("<color=#d9822b><b>").Append(c).Append("</b></color>");
            else sb.Append(c);
            if (isLetter) seen++;
        }
        GUI.Label(new Rect(20, 20, Screen.width - 260, 40), sb.ToString(), small);
        GUI.Label(new Rect(20, 52, Screen.width - 260, 30),
            $"<size=14>type + Enter to spell: <b>{typed}</b>_   ·   {holdTime:0.0} s/letter (↑↓)   ·   match {agent.LastMatch:0%}   ·   Tab ghost</size>", small);
    }
}
