using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Web Smoke Test: the smallest page that proves the Unity web toolchain works before an exhibit
/// depends on it. No ML-Agents: a pile of PhysX bodies and a hanging chain of capsules joined with
/// ConfigurableJoints and slerp drives (the same parts the Walker ragdoll uses), plus the page bridge.
///
/// Built and run by Exhibits > Build Web > Smoke Test, which makes the scene itself.
/// The page calls it with SendMessage("WebSmokeTest", "Drop" | "Kick"), and it reports
/// how many bodies are still moving and the frame rate back through ExhibitStatus.
///
/// Diagnostics (the first web build drew only the background): Diagnose logs the quality level,
/// pipeline asset, camera and the floor's material/shader to the browser console (also 1 s after
/// start); Unlit swaps every mesh to a URP Unlit material and back; Scale toggles the pipeline's
/// render scale between 1 and what it was.
/// </summary>
public class WebSmokeTest : MonoBehaviour
{
    [Tooltip("The pipeline's default material; tinted per body with a property block.")]
    public Material material;
    [Tooltip("A URP Unlit material, for the Unlit diagnostic toggle.")]
    public Material unlitMaterial;
    public int bodies = 60;
    public int chainLinks = 6;

#if UNITY_WEBGL && !UNITY_EDITOR
    [DllImport("__Internal")] static extern void ExhibitStatus(string status);
#else
    static void ExhibitStatus(string status) { Debug.Log("[WebSmokeTest] " + status); }
#endif

    static readonly Color[] Palette =
    {
        new Color(0.16f, 0.16f, 0.15f), new Color(0.84f, 0.22f, 0.16f), new Color(0.93f, 0.90f, 0.83f),
        new Color(0.80f, 0.58f, 0.20f), new Color(0.30f, 0.45f, 0.62f),
    };

    readonly List<GameObject> pile = new List<GameObject>();
    readonly List<Rigidbody> chain = new List<Rigidbody>();
    MaterialPropertyBlock block;
    float statusTimer, fps = 60f;

    void Awake()
    {
        gameObject.name = "WebSmokeTest";
        block = new MaterialPropertyBlock();
    }

    void Start()
    {
        BuildChain();
        Drop();
        Invoke(nameof(Diagnose), 1f);
    }

    // ---------- Diagnostics ----------

    bool unlitOn;
    float originalScale = -1f;

    public void Diagnose()
    {
        var rp = GraphicsSettings.currentRenderPipeline;
        var cam = Camera.main;
        string s = $"quality='{QualitySettings.names[QualitySettings.GetQualityLevel()]}' " +
                   $"pipeline='{(rp ? rp.name : "none (built-in)")}' " +
                   $"colorSpace={QualitySettings.activeColorSpace} " +
                   (rp is UniversalRenderPipelineAsset u ? $"renderScale={u.renderScale} hdr={u.supportsHDR} msaa={u.msaaSampleCount} " : "") +
                   $"screen={Screen.width}x{Screen.height}";
        if (cam)
            s += $"\n camera '{cam.name}' at {cam.transform.position} looking {cam.transform.forward} " +
                 $"near={cam.nearClipPlane} far={cam.farClipPlane} mask={cam.cullingMask} enabled={cam.enabled} " +
                 $"target={(cam.targetTexture ? cam.targetTexture.name : "screen")} rect={cam.rect}";
        else
            s += "\n no Camera.main!";
        var floor = GameObject.Find("Floor");
        if (floor)
        {
            var r = floor.GetComponent<Renderer>();
            var m = r ? r.sharedMaterial : null;
            s += $"\n floor renderer={(r ? "yes" : "MISSING")} enabled={(r && r.enabled)} visible={(r && r.isVisible)} " +
                 $"bounds={(r ? r.bounds.ToString() : "-")} layer={floor.layer} " +
                 $"material='{(m ? m.name : "NONE")}' shader='{(m ? m.shader.name : "-")}' " +
                 $"supported={(m && m.shader.isSupported)} passes={(m ? m.passCount : 0)}";
        }
        else s += "\n no Floor object!";
        if (unlitMaterial)
            s += $"\n unlit shader='{unlitMaterial.shader.name}' supported={unlitMaterial.shader.isSupported}";
        var sun = FindFirstObjectByType<Light>();
        s += $"\n light={(sun ? sun.type + " intensity " + sun.intensity : "none")}";
        Debug.Log("[WebSmokeTest] " + s);
        ExhibitStatus(" · see console (F12)");
        statusTimer = 3f;
    }

    public void Unlit()
    {
        if (!unlitMaterial) { Debug.LogWarning("[WebSmokeTest] No unlit material assigned."); return; }
        unlitOn = !unlitOn;
        foreach (var r in FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
            r.sharedMaterial = unlitOn ? unlitMaterial : material;
        Debug.Log($"[WebSmokeTest] Unlit {(unlitOn ? "on" : "off")}");
    }

    public void Scale()
    {
        if (!(GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset u))
        {
            Debug.LogWarning("[WebSmokeTest] Not running URP.");
            return;
        }
        if (originalScale < 0f) originalScale = u.renderScale;
        u.renderScale = u.renderScale < 0.999f ? 1f : originalScale;
        Debug.Log($"[WebSmokeTest] renderScale = {u.renderScale}");
    }

    void OnDestroy()
    {
        // Don't leave the pipeline asset changed (matters in the editor, where it's a real asset).
        if (originalScale >= 0f && GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset u)
            u.renderScale = originalScale;
    }

    /// <summary>Clears the pile and drops a fresh one.</summary>
    public void Drop()
    {
        foreach (var go in pile) Destroy(go);
        pile.Clear();
        for (int i = 0; i < bodies; i++)
        {
            var type = (i % 3) switch { 0 => PrimitiveType.Cube, 1 => PrimitiveType.Sphere, _ => PrimitiveType.Capsule };
            var go = GameObject.CreatePrimitive(type);
            go.name = "Body";
            float s = Random.Range(0.35f, 0.7f);
            go.transform.localScale = Vector3.one * s;
            go.transform.SetPositionAndRotation(
                new Vector3(Random.Range(-2.5f, 2.5f), 3f + i * 0.25f, Random.Range(-2.5f, 2.5f)), Random.rotation);
            Paint(go, Palette[i % Palette.Length]);
            var rb = go.AddComponent<Rigidbody>();
            rb.mass = s * s * s * 10f;
            pile.Add(go);
        }
    }

    /// <summary>Kicks the bottom of the chain sideways so the joints and drives get worked.</summary>
    public void Kick()
    {
        if (chain.Count == 0) return;
        chain[chain.Count - 1].AddForce(new Vector3(Random.value < 0.5f ? -1 : 1, 0.3f, Random.Range(-0.5f, 0.5f)) * 60f,
            ForceMode.Impulse);
    }

    void BuildChain()
    {
        var anchor = new GameObject("ChainAnchor").AddComponent<Rigidbody>();
        anchor.isKinematic = true;
        anchor.transform.position = new Vector3(4.5f, 4.5f, 0f);
        Rigidbody parent = anchor;
        for (int i = 0; i < chainLinks; i++)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            go.name = $"Link {i}";
            go.transform.localScale = new Vector3(0.3f, 0.3f, 0.3f); // 0.6 m long, 0.3 m wide
            go.transform.position = anchor.transform.position + Vector3.down * (0.3f + i * 0.6f);
            Paint(go, i % 2 == 0 ? Palette[1] : Palette[0]);
            var rb = go.AddComponent<Rigidbody>();
            rb.mass = 2f;

            var j = go.AddComponent<ConfigurableJoint>();
            j.connectedBody = parent;
            j.autoConfigureConnectedAnchor = false;
            j.anchor = new Vector3(0f, 1f, 0f); // top of the capsule, in its (scaled) local space
            j.connectedAnchor = parent == anchor ? Vector3.zero : new Vector3(0f, -1f, 0f);
            j.xMotion = j.yMotion = j.zMotion = ConfigurableJointMotion.Locked;
            j.angularXMotion = j.angularYMotion = j.angularZMotion = ConfigurableJointMotion.Limited;
            j.lowAngularXLimit = new SoftJointLimit { limit = -60f };
            j.highAngularXLimit = new SoftJointLimit { limit = 60f };
            j.angularYLimit = new SoftJointLimit { limit = 20f };
            j.angularZLimit = new SoftJointLimit { limit = 60f };
            j.rotationDriveMode = RotationDriveMode.Slerp;
            j.slerpDrive = new JointDrive { positionSpring = 400f, positionDamper = 20f, maximumForce = 2000f };

            chain.Add(rb);
            parent = rb;
        }
    }

    void Paint(GameObject go, Color c)
    {
        var r = go.GetComponent<MeshRenderer>();
        if (material) r.sharedMaterial = material;
        r.GetPropertyBlock(block);
        block.SetColor("_BaseColor", c);
        block.SetColor("_Color", c);
        r.SetPropertyBlock(block);
    }

    void Update()
    {
        fps = Mathf.Lerp(fps, 1f / Mathf.Max(Time.unscaledDeltaTime, 1e-4f), 0.05f);
        statusTimer -= Time.unscaledDeltaTime;
        if (statusTimer > 0f) return;
        statusTimer = 0.5f;
        int awake = 0;
        foreach (var go in pile) if (go && !go.GetComponent<Rigidbody>().IsSleeping()) awake++;
        ExhibitStatus($" · {pile.Count + chain.Count} bodies, {awake} moving · {Mathf.RoundToInt(fps)} fps");
    }
}
