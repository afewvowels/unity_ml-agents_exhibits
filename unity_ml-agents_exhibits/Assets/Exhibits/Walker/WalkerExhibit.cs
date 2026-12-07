using System.Runtime.InteropServices;
using UnityEngine;
using Unity.MLAgents;
using Unity.MLAgents.Policies;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// Runs the Walker as a museum exhibit (the web build, or Play without a trainer).
/// When a trainer is connected it does nothing. Otherwise it hides every WalkerArea but the first,
/// puts that walker in exhibit mode and points the camera at it.
///
/// Visitors click (or tap) the floor to put the target there. The page's buttons call, by SendMessage:
///   Stroll (0.8 m/s), Walk (1.5), Run (3.0), ResetWalker
/// Left alone it picks a new target a few seconds after reaching one. After a fall it lies there for a
/// moment, then gets up (a new episode).
/// In the editor: 1/2/3 = stroll/walk/run, R = reset, click = target.
/// To show a different checkpoint, copy its .onnx over Assets/Exhibits/Walker/Models/Walker.onnx.
/// </summary>
public class WalkerExhibit : MonoBehaviour
{
    [Tooltip("The walker to show. Empty = the first WalkerAgent in the scene.")]
    public WalkerAgent agent;
    public WalkerCamera cam;
    [Tooltip("The trained brain to show (an .onnx from results/<run>/Walker). WalkerSetup fills it from " +
             "Assets/Exhibits/Walker/Models/Walker.onnx if that exists. Empty = whatever the agent already has.")]
    public Unity.InferenceEngine.ModelAsset model;
    public float startSpeed = 1.5f;
    [Tooltip("Seconds after reaching a target before it picks another itself.")]
    public float idleRetarget = 3f;
    [Tooltip("Seconds lying down after a fall before it starts again.")]
    public float getUpDelay = 2f;

#if UNITY_WEBGL && !UNITY_EDITOR
    [DllImport("__Internal")] static extern void ExhibitStatus(string status);
#else
    static void ExhibitStatus(string status) { }
#endif

    float idle, down, statusTimer;
    string lastStatus;

    void Awake()
    {
        gameObject.name = "WalkerExhibit";
        if (Academy.Instance.IsCommunicatorOn) { enabled = false; return; }

        var all = FindObjectsByType<WalkerAgent>(FindObjectsSortMode.InstanceID);
        if (!agent && all.Length > 0) agent = all[0];
        if (!agent) { enabled = false; return; }
        foreach (var other in all)
        {
            if (other == agent) continue;
            // Hide the whole training area (WalkerArea is the agent's parent).
            var area = other.transform.parent ? other.transform.parent.gameObject : other.gameObject;
            area.SetActive(false);
        }
        if (model) agent.SetModel("Walker", model, InferenceDevice.Default);
        agent.exhibitMode = true;
        agent.MaxStep = 0;
        agent.SetSpeed(startSpeed);
        if (!cam) cam = FindFirstObjectByType<WalkerCamera>();
        if (cam) { cam.agent = agent; cam.allowHop = false; }
    }

    public void Stroll() => agent.SetSpeed(0.8f);
    public void Walk() => agent.SetSpeed(1.5f);
    public void Run() => agent.SetSpeed(3f);
    public void ResetWalker() { down = 0f; agent.EndEpisode(); }

    void Update()
    {
        HandleInput();

        if (agent.Fallen)
        {
            down += Time.deltaTime;
            if (down > getUpDelay) { down = 0f; agent.EndEpisode(); }
        }

        if (!agent.target.gameObject.activeSelf)
        {
            idle += Time.deltaTime;
            if (idle > idleRetarget) { idle = 0f; agent.MoveTarget(); }
        }
        else idle = 0f;

        // Its real speed, then the one asked for ("1.4 → 3.0 m/s"), four times a second
        if ((statusTimer -= Time.deltaTime) > 0f) return;
        statusTimer = 0.25f;
        string s = agent.Fallen ? " · down!" :
            $" · {agent.ActualSpeed:0.0} → {agent.TargetSpeed:0.0} m/s · {agent.Reached} reached · {agent.Falls} {(agent.Falls == 1 ? "fall" : "falls")}";
        if (s != lastStatus) { ExhibitStatus(s); lastStatus = s; }
    }

    void HandleInput()
    {
        Vector2? click = null;
#if ENABLE_INPUT_SYSTEM
        var mouse = Mouse.current;
        if (mouse != null && mouse.leftButton.wasPressedThisFrame) click = mouse.position.ReadValue();
        var touch = Touchscreen.current;
        if (touch != null && touch.primaryTouch.press.wasPressedThisFrame) click = touch.primaryTouch.position.ReadValue();
        var k = Keyboard.current;
        if (k != null)
        {
            if (k.digit1Key.wasPressedThisFrame) Stroll();
            if (k.digit2Key.wasPressedThisFrame) Walk();
            if (k.digit3Key.wasPressedThisFrame) Run();
            if (k.rKey.wasPressedThisFrame) ResetWalker();
        }
#else
        if (Input.GetMouseButtonDown(0)) click = Input.mousePosition;
        if (Input.GetKeyDown(KeyCode.Alpha1)) Stroll();
        if (Input.GetKeyDown(KeyCode.Alpha2)) Walk();
        if (Input.GetKeyDown(KeyCode.Alpha3)) Run();
        if (Input.GetKeyDown(KeyCode.R)) ResetWalker();
#endif
        if (click == null) return;
        var c = cam ? cam.GetComponent<Camera>() : Camera.main;
        if (!c) return;
        Ray ray = c.ScreenPointToRay(click.Value);
        // The floor is flat at the walker's start height: intersect that plane (no collider lookup needed).
        var floor = new Plane(Vector3.up, new Vector3(0f, agent.transform.position.y, 0f));
        if (floor.Raycast(ray, out float d)) agent.PlaceTarget(ray.GetPoint(d));
    }
}
