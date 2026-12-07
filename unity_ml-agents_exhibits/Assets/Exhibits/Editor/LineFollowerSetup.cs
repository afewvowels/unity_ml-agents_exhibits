using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Policies;
using Unity.MLAgents.Sensors;

/// <summary>
/// Menu: Exhibits > Create Scene > Line Follower
/// Builds Assets/Scenes/LineFollower.unity from scratch: unlit white floor and black tape (so what the
/// camera sees doesn't depend on lighting, and the web version can redraw it exactly), a primitive
/// two-wheeled rover with the Eye camera, Camera Sensor, Behavior Parameters and Decision Requester,
/// 16 copies in a 4 x 4 grid, and a chase camera with a picture-in-picture of the rover's view.
/// Running it again overwrites the scene, prefab and materials.
/// </summary>
public static class LineFollowerSetup
{
    const string Dir = "Assets/Exhibits/LineFollower";
    const string MatDir = Dir + "/Materials";
    const string ScenePath = "Assets/Scenes/LineFollower.unity";
    const string PrefabPath = Dir + "/LineFollowerArea.prefab";
    const int Areas = 16;
    const float Spacing = 16f; // the biggest loop is about 11.5 m across
    static readonly Color Room = new Color(0.93f, 0.94f, 0.96f);

    // Camera geometry: keep in step with sim/line_follower/line_core.js
    const float CamAhead = 0.12f, CamHeight = 0.22f, CamPitch = 50f, VFov = 60f;
    const int ViewW = 64, ViewH = 48;

    [MenuItem("Exhibits/Create Scene/Line Follower")]
    static void Create()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        Directory.CreateDirectory(MatDir);
        Directory.CreateDirectory("Assets/Scenes");

        Material floorMat = MakeUnlit("Floor", Color.white);
        Material tapeMat = MakeUnlit("Tape", Color.black);
        Material shellMat = MakeLit("Shell", new Color(0.95f, 0.42f, 0.18f), 0.5f);
        Material darkMat = MakeLit("Dark", new Color(0.12f, 0.12f, 0.14f), 0.3f);
        Material lensMat = MakeLit("Lens", new Color(0.2f, 0.55f, 1f), 0.9f, new Color(0.1f, 0.35f, 0.9f));

        var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);

        // ---- One area ----
        var area = new GameObject("LineFollowerArea");

        var floor = GameObject.CreatePrimitive(PrimitiveType.Quad);
        floor.name = "Floor";
        Object.DestroyImmediate(floor.GetComponent<Collider>());
        floor.transform.SetParent(area.transform, false);
        floor.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        floor.transform.localScale = new Vector3(Spacing - 1f, Spacing - 1f, 1f);
        var fr = floor.GetComponent<MeshRenderer>();
        fr.sharedMaterial = floorMat;
        fr.shadowCastingMode = ShadowCastingMode.Off;

        var trackGo = new GameObject("Track");
        trackGo.transform.SetParent(area.transform, false);
        var track = trackGo.AddComponent<LineTrack>();
        var tr = trackGo.GetComponent<MeshRenderer>();
        tr.sharedMaterial = tapeMat;
        tr.shadowCastingMode = ShadowCastingMode.Off;

        // The rover: pivot on the floor between the wheels (the axle), nose +Z.
        var rover = new GameObject("Rover");
        rover.transform.SetParent(area.transform, false);
        Box("Chassis", rover.transform, new Vector3(0f, 0.065f, -0.03f), new Vector3(0.22f, 0.05f, 0.26f), shellMat);
        Box("Deck", rover.transform, new Vector3(0f, 0.095f, -0.05f), new Vector3(0.16f, 0.015f, 0.16f), darkMat);
        Box("Mast", rover.transform, new Vector3(0f, 0.155f, 0.105f), new Vector3(0.02f, 0.13f, 0.02f), darkMat);
        var head = Box("Head", rover.transform, new Vector3(0f, CamHeight, CamAhead - 0.01f), new Vector3(0.06f, 0.04f, 0.05f), darkMat);
        Box("Lens", head.transform, new Vector3(0f, -0.1f, 0.5f), new Vector3(0.55f, 0.55f, 0.2f), lensMat);
        var caster = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        caster.name = "Caster";
        Object.DestroyImmediate(caster.GetComponent<Collider>());
        caster.transform.SetParent(rover.transform, false);
        caster.transform.localPosition = new Vector3(0f, 0.02f, -0.13f);
        caster.transform.localScale = Vector3.one * 0.04f;
        caster.GetComponent<MeshRenderer>().sharedMaterial = darkMat;
        Transform wl = Wheel("WheelL", rover.transform, -0.15f, darkMat);
        Transform wr = Wheel("WheelR", rover.transform, 0.15f, darkMat);

        // The Eye: disabled so it never draws to the screen; the Camera Sensor renders it on demand.
        var eyeGo = new GameObject("Eye");
        eyeGo.transform.SetParent(rover.transform, false);
        eyeGo.transform.localPosition = new Vector3(0f, CamHeight, CamAhead);
        eyeGo.transform.localRotation = Quaternion.Euler(CamPitch, 0f, 0f);
        var eye = eyeGo.AddComponent<Camera>();
        eye.fieldOfView = VFov;
        eye.nearClipPlane = 0.01f;
        eye.farClipPlane = 3f;
        eye.clearFlags = CameraClearFlags.SolidColor;
        eye.backgroundColor = Color.white;
        eye.allowMSAA = false;
        eye.enabled = false;

        var bp = rover.AddComponent<BehaviorParameters>();
        bp.BehaviorName = "LineFollower";
        bp.BrainParameters.VectorObservationSize = LineFollowerAgent.ObsSize;
        bp.BrainParameters.NumStackedVectorObservations = 1;
        bp.BrainParameters.ActionSpec = ActionSpec.MakeContinuous(2);

        var cs = rover.AddComponent<CameraSensorComponent>();
        cs.Camera = eye;
        cs.SensorName = "Eye";
        cs.Width = ViewW;
        cs.Height = ViewH;
        cs.Grayscale = true;
        cs.ObservationStacks = 1;

        var agent = rover.AddComponent<LineFollowerAgent>();
        agent.track = track;
        agent.leftWheel = wl;
        agent.rightWheel = wr;
        agent.MaxStep = 3000;

        var dr = rover.AddComponent<DecisionRequester>();
        dr.DecisionPeriod = 2;
        dr.TakeActionsBetweenDecisions = true;

        var prefab = PrefabUtility.SaveAsPrefabAsset(area, PrefabPath);
        Object.DestroyImmediate(area);

        // ---- Training copies ----
        LineFollowerAgent first = null;
        for (int i = 0; i < Areas; i++)
        {
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            inst.name = $"LineFollowerArea ({i})";
            inst.transform.position = new Vector3((i % 4) * Spacing, 0f, (i / 4) * Spacing);
            if (i == 0) first = inst.GetComponentInChildren<LineFollowerAgent>();
        }

        // ---- Camera, light ----
        var cam = Camera.main;
        if (cam)
        {
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Room;
            cam.nearClipPlane = 0.05f;
            cam.transform.SetPositionAndRotation(new Vector3(0f, 1.3f, -1.6f), Quaternion.Euler(35f, 0f, 0f));
            var chase = cam.gameObject.AddComponent<LineFollowerCamera>();
            chase.target = first;
        }
        var sun = Object.FindFirstObjectByType<Light>();
        if (sun) sun.transform.rotation = Quaternion.Euler(60f, -30f, 0f);

        EditorSceneManager.SaveScene(scene, ScenePath);
        AssetDatabase.SaveAssets();
        Debug.Log($"[LineFollower] Created {ScenePath} with {Areas} rovers. Test drive: select LineFollowerArea (0)/Rover, set Behavior Type " +
                  "to Heuristic Only (WASD, or tick Autopilot) and press Play. Space hops rovers, Tab toggles the rover's-eye view. " +
                  "Train with graphics on: .\\train.ps1 -RunId linefollower-01 -Behavior LineFollower -Graphics");
    }

    static Transform Wheel(string name, Transform parent, float x, Material mat)
    {
        var pivot = new GameObject(name).transform; // spins about its local X (the axle)
        pivot.SetParent(parent, false);
        pivot.localPosition = new Vector3(x, 0.045f, 0f);
        var w = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        w.name = "Tyre";
        Object.DestroyImmediate(w.GetComponent<Collider>());
        w.transform.SetParent(pivot, false);
        w.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
        w.transform.localScale = new Vector3(0.09f, 0.012f, 0.09f);
        w.GetComponent<MeshRenderer>().sharedMaterial = mat;
        // a hub mark so you can see it turn
        var hub = GameObject.CreatePrimitive(PrimitiveType.Cube);
        hub.name = "Spoke";
        Object.DestroyImmediate(hub.GetComponent<Collider>());
        hub.transform.SetParent(pivot, false);
        hub.transform.localPosition = new Vector3(x > 0 ? 0.013f : -0.013f, 0f, 0f);
        hub.transform.localScale = new Vector3(0.004f, 0.07f, 0.012f);
        hub.GetComponent<MeshRenderer>().sharedMaterial = MakeLit("Spoke", new Color(0.85f, 0.85f, 0.85f), 0.4f);
        return pivot;
    }

    static GameObject Box(string name, Transform parent, Vector3 pos, Vector3 scale, Material mat)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        Object.DestroyImmediate(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        go.transform.localPosition = pos;
        go.transform.localScale = scale;
        go.GetComponent<MeshRenderer>().sharedMaterial = mat;
        return go;
    }

    static Material MakeUnlit(string name, Color color)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (!shader) shader = Shader.Find("Unlit/Color");
        var mat = LoadOrCreate(name, shader);
        mat.shader = shader;
        mat.color = color;
        EditorUtility.SetDirty(mat);
        return mat;
    }

    static Material MakeLit(string name, Color color, float smooth, Color? emission = null)
    {
        var rp = GraphicsSettings.currentRenderPipeline;
        Shader shader = rp != null && rp.defaultShader != null ? rp.defaultShader : Shader.Find("Standard");
        var mat = LoadOrCreate(name, shader);
        mat.color = color;
        if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smooth);
        if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", smooth);
        if (emission.HasValue && mat.HasProperty("_EmissionColor"))
        {
            mat.EnableKeyword("_EMISSION");
            mat.SetColor("_EmissionColor", emission.Value);
            mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        }
        EditorUtility.SetDirty(mat);
        return mat;
    }

    static Material LoadOrCreate(string name, Shader shader)
    {
        string path = $"{MatDir}/{name}.mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (!mat)
        {
            mat = new Material(shader);
            AssetDatabase.CreateAsset(mat, path);
        }
        return mat;
    }
}
