using System.Runtime.InteropServices;
using UnityEngine;
using Unity.MLAgents;
using Unity.MLAgents.Policies;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// Runs the Chameleon as a museum exhibit (the web build).
/// Lives in the same scene as training. When a trainer is connected it does nothing.
/// Otherwise (Play without mlagents-learn, and the web build) it hides every other
/// ChameleonArea, moves the camera to the exhibit view, and runs the featured agent.
/// Put this on an empty GameObject in the scene. It renames itself
/// "ChameleonExhibit" so the web page can call it with SendMessage:
///   unityInstance.SendMessage("ChameleonExhibit", "Randomize");
///   unityInstance.SendMessage("ChameleonExhibit", "Scramble");
///   unityInstance.SendMessage("ChameleonExhibit", "SetTargetHex", "#3fa34d");
/// In the editor: R = Randomize, S = Scramble.
/// </summary>
public class ChameleonExhibit : MonoBehaviour
{
    [Tooltip("The chameleon to show. Leave empty to use the first ChameleonAgent in the scene.")]
    public ChameleonAgent agent;
    [Tooltip("Optional: where the camera sits for the exhibit (an empty GameObject you position and aim).")]
    public Transform exhibitCameraPoint;

    [Header("Attract mode")]
    [Tooltip("After a full match, wait this long, then pick a new colour by itself. 0 = never.")]
    public float idleRetargetSeconds = 6f;
    [Tooltip("After a visitor presses a button, don't auto-play for this long.")]
    public float visitorPauseSeconds = 20f;

#if UNITY_WEBGL && !UNITY_EDITOR
    [DllImport("__Internal")] static extern void ExhibitStatus(string status);
#else
    static void ExhibitStatus(string status) { }
#endif

    float matchedFor;
    float sinceVisitor = 999f;
    float sinceTarget;
    bool wasMatched;
    string lastStatus;

    void Awake()
    {
        gameObject.name = "ChameleonExhibit";

        // Training run? Stay out of the way and let all the chameleons learn.
        if (Academy.Instance.IsCommunicatorOn)
        {
            agent = null;
            enabled = false;
            return;
        }

        var all = FindObjectsByType<ChameleonAgent>(FindObjectsSortMode.InstanceID);
        if (!agent && all.Length > 0) agent = all[0];
        if (!agent)
        {
            Debug.LogError("[ChameleonExhibit] No ChameleonAgent in the scene.", this);
            enabled = false;
            return;
        }

        // Hide the other training copies (each ChameleonArea is a top-level object)
        var keep = agent.transform.root;
        foreach (var other in all)
        {
            var root = other.transform.root;
            if (root != keep && root != transform.root) root.gameObject.SetActive(false);
        }

        if (exhibitCameraPoint && Camera.main)
        {
            Camera.main.transform.SetPositionAndRotation(exhibitCameraPoint.position, exhibitCameraPoint.rotation);
        }

        // An exhibit never ends its episode: no surprise resets every 1500 steps
        agent.MaxStep = 0;

        var bp = agent.GetComponent<BehaviorParameters>();
        if (bp)
        {
            if (bp.Model == null)
                Debug.LogError("[ChameleonExhibit] The agent has no Model (.onnx) assigned.", agent);
            bp.BehaviorType = BehaviorType.InferenceOnly;
            bp.InferenceDevice = InferenceDevice.Burst;   // CPU; WebGL has no compute shaders
            // Keep sampling on: in deterministic mode this brain settles for "6 of 7 parts close
            // enough" and stops. Its small random choices carry the last parts home.
            bp.DeterministicInference = false;
        }
    }

    // ---- Called from the web page ----

    public void Randomize()
    {
        sinceVisitor = 0f;
        NewTarget();
    }

    public void Scramble()
    {
        sinceVisitor = 0f;
        agent.ScrambleBody();
        Restart();
    }

    public void SetTargetHex(string hex)
    {
        if (!ColorUtility.TryParseHtmlString(hex, out var c)) return;
        sinceVisitor = 0f;
        agent.SetTarget(c);
        Restart();
    }

    // ----

    void NewTarget()
    {
        agent.RandomizeTarget();
        Restart();
    }

    void Restart()
    {
        matchedFor = 0f;
        sinceTarget = 0f;
        wasMatched = false;
        Report("Matching…");
    }

    void Update()
    {
        if (!agent) return;
        sinceVisitor += Time.deltaTime;
        sinceTarget += Time.deltaTime;

#if ENABLE_INPUT_SYSTEM && UNITY_EDITOR
        var kb = Keyboard.current;
        if (kb != null)
        {
            if (kb.rKey.wasPressedThisFrame) Randomize();
            if (kb.sKey.wasPressedThisFrame) Scramble();
        }
#endif

        bool matched = agent.IsMatched;
        if (matched && !wasMatched)
            Report($"Matched in {sinceTarget:0.0} s");
        else if (!matched && wasMatched)
            Report("Matching…");
        wasMatched = matched;

        matchedFor = matched ? matchedFor + Time.deltaTime : 0f;

        // Attract mode: keep the exhibit alive when nobody is pressing buttons
        if (idleRetargetSeconds > 0f && matchedFor >= idleRetargetSeconds && sinceVisitor >= visitorPauseSeconds)
        {
            if (Random.value < 0.35f) agent.ScrambleBody();
            NewTarget();
        }
    }

    void Report(string status)
    {
        if (status == lastStatus) return;
        lastStatus = status;
        ExhibitStatus(status);
    }
}
