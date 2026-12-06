using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Policies;

/// <summary>
/// Menu: Exhibits > Create Scene > Parking Lot
/// Builds Assets/Scenes/ParkingLot.unity from scratch: materials, a primitive car (the agent, in
/// Infinite Road orange) and a parked-car template with six paints, the ParkingArea prefab and
/// 16 copies of it for training. Running it again overwrites the scene, prefab and materials.
/// </summary>
public static class ParkingLotSetup
{
    const string Dir = "Assets/Exhibits/ParkingLot";
    const string MatDir = Dir + "/Materials";
    const string ScenePath = "Assets/Scenes/ParkingLot.unity";
    const string PrefabPath = Dir + "/ParkingArea.prefab";
    const int Areas = 16;
    const float AreaSpacing = 100f; // the biggest lot is about 59 x 72 m

    [MenuItem("Exhibits/Create Scene/Parking Lot")]
    static void Create()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        Directory.CreateDirectory(MatDir);

        Material asphalt = MakeMaterial("Asphalt", new Color(0.24f, 0.24f, 0.26f));
        Material paintLine = MakeMaterial("Lines", new Color(0.95f, 0.95f, 0.92f));
        Material target = MakeMaterial("Target", new Color(0.3f, 0.85f, 0.45f));
        Material curb = MakeMaterial("Curb", new Color(0.75f, 0.74f, 0.7f));
        Material bump = MakeMaterial("Bump", new Color(1f, 0.2f, 0.15f));
        Material agentBody = MakeMaterial("AgentBody", new Color(0.95f, 0.45f, 0.1f));
        Material cabin = MakeMaterial("Cabin", new Color(0.15f, 0.18f, 0.22f));
        Material tyre = MakeMaterial("Tyre", new Color(0.08f, 0.08f, 0.08f));
        Material headlight = MakeMaterial("Headlight", new Color(1f, 0.96f, 0.8f), new Color(1f, 0.92f, 0.7f) * 1.5f);
        Material taillight = MakeMaterial("Taillight", new Color(0.85f, 0.05f, 0.05f), new Color(1f, 0.05f, 0.03f) * 1.2f);
        Material[] paints =
        {
            MakeMaterial("PaintWhite", new Color(0.92f, 0.92f, 0.9f)),
            MakeMaterial("PaintSilver", new Color(0.62f, 0.64f, 0.67f)),
            MakeMaterial("PaintBlack", new Color(0.12f, 0.12f, 0.13f)),
            MakeMaterial("PaintRed", new Color(0.7f, 0.12f, 0.12f)),
            MakeMaterial("PaintBlue", new Color(0.16f, 0.3f, 0.62f)),
            MakeMaterial("PaintGreen", new Color(0.2f, 0.42f, 0.35f)),
        };

        var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);

        // ---- One area ----
        var area = new GameObject("ParkingArea");
        var lot = new GameObject("Lot");
        lot.transform.SetParent(area.transform, false);
        var world = lot.AddComponent<ParkingWorld>();
        var view = lot.AddComponent<ParkingView>();
        view.world = world;
        view.paints = paints;

        view.ground = Box("Ground", lot.transform, Vector3.zero, Vector3.one, asphalt).transform;

        var lines = new GameObject("Lines", typeof(MeshFilter), typeof(MeshRenderer));
        lines.transform.SetParent(lot.transform, false);
        lines.GetComponent<MeshRenderer>().sharedMaterial = paintLine;
        lines.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
        view.lines = lines.GetComponent<MeshFilter>();

        var targetGo = Box("Target", lot.transform, Vector3.zero, Vector3.one, target);
        targetGo.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
        view.target = targetGo.transform;

        for (int i = 0; i < 4; i++)
            view.curbs[i] = Box("Curb" + i, lot.transform, Vector3.zero, Vector3.one, curb).transform;

        var template = CarModel("ParkedCarTemplate", lot.transform, paints[0], cabin, tyre, headlight, taillight, out _, out _);
        template.SetActive(false);
        view.carTemplate = template;

        var marker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        marker.name = "BumpMarker";
        Object.DestroyImmediate(marker.GetComponent<Collider>());
        marker.transform.SetParent(lot.transform, false);
        marker.transform.localScale = Vector3.one * 0.6f;
        marker.GetComponent<MeshRenderer>().sharedMaterial = bump;
        marker.SetActive(false);
        view.bumpMarker = marker.transform;

        var car = CarModel("Car", area.transform, agentBody, cabin, tyre, headlight, taillight, out var fl, out var fr);

        var bp = car.AddComponent<BehaviorParameters>();
        bp.BehaviorName = "ParkingLot";
        bp.BrainParameters.VectorObservationSize = ParkingAgent.ObservationSize + 16;
        bp.BrainParameters.NumStackedVectorObservations = 1;
        bp.BrainParameters.ActionSpec = ActionSpec.MakeContinuous(2);

        var agent = car.AddComponent<ParkingAgent>();
        agent.world = world;
        agent.view = view;
        agent.frontWheels = new[] { fl, fr };
        agent.MaxStep = 3000;

        var dr = car.AddComponent<DecisionRequester>();
        dr.DecisionPeriod = 5;
        dr.TakeActionsBetweenDecisions = true;

        var prefab = PrefabUtility.SaveAsPrefabAsset(area, PrefabPath);
        Object.DestroyImmediate(area);

        // ---- Training copies ----
        ParkingAgent firstAgent = null;
        for (int i = 0; i < Areas; i++)
        {
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            inst.name = $"ParkingArea ({i})";
            inst.transform.position = new Vector3((i % 4) * AreaSpacing, 0f, (i / 4) * AreaSpacing);
            if (i == 0) firstAgent = inst.GetComponentInChildren<ParkingAgent>();
        }

        // ---- Camera, light, sky ----
        var cam = Camera.main;
        if (cam)
        {
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.55f, 0.75f, 0.95f);
            cam.farClipPlane = 600f;
            cam.transform.position = new Vector3(20f, 40f, -20f);
            var pc = cam.gameObject.AddComponent<ParkingCamera>();
            pc.agent = firstAgent;
        }
        var sun = Object.FindFirstObjectByType<Light>();
        if (sun) sun.transform.rotation = Quaternion.Euler(55f, -30f, 0f);

        EditorSceneManager.SaveScene(scene, ScenePath);
        AssetDatabase.SaveAssets();
        Debug.Log($"[ParkingLot] Created {ScenePath} with {Areas} areas. " +
                  "Test drive: select ParkingArea (0)/Car, set Behavior Type to Heuristic Only and press Play (C toggles the camera).");
    }

    /// <summary>
    /// The Infinite Road car: 1.8 x 4 m, wheels 2.6 m apart, pivot in the middle on the ground,
    /// with round headlights on the front and red taillights on the back so you can tell which way it faces.
    /// </summary>
    static GameObject CarModel(string name, Transform parent, Material body, Material cabin, Material tyre,
                               Material headlight, Material taillight,
                               out Transform frontLeft, out Transform frontRight)
    {
        var car = new GameObject(name);
        car.transform.SetParent(parent, false);
        Box("Body", car.transform, new Vector3(0f, 0.55f, 0f), new Vector3(1.8f, 0.6f, 4f), body);
        Box("Cabin", car.transform, new Vector3(0f, 1.05f, -0.3f), new Vector3(1.5f, 0.5f, 2f), cabin);
        Wheel("WheelRL", car.transform, new Vector3(-0.9f, 0.35f, -1.3f), tyre);
        Wheel("WheelRR", car.transform, new Vector3(0.9f, 0.35f, -1.3f), tyre);
        frontLeft = Wheel("WheelFL", car.transform, new Vector3(-0.9f, 0.35f, 1.3f), tyre);
        frontRight = Wheel("WheelFR", car.transform, new Vector3(0.9f, 0.35f, 1.3f), tyre);
        Lamp("HeadlightL", car.transform, new Vector3(-0.55f, 0.62f, 2f), 0.34f, headlight);
        Lamp("HeadlightR", car.transform, new Vector3(0.55f, 0.62f, 2f), 0.34f, headlight);
        Lamp("TaillightL", car.transform, new Vector3(-0.6f, 0.65f, -2f), 0.26f, taillight);
        Lamp("TaillightR", car.transform, new Vector3(0.6f, 0.65f, -2f), 0.26f, taillight);
        return car;
    }

    /// <summary>A squashed cylinder facing out along Z, half sunk into the body so it sits flush.</summary>
    static void Lamp(string name, Transform parent, Vector3 pos, float diameter, Material mat)
    {
        var lamp = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        lamp.name = name;
        Object.DestroyImmediate(lamp.GetComponent<Collider>());
        lamp.transform.SetParent(parent, false);
        lamp.transform.localPosition = pos;
        lamp.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);       // cylinder axis (Y) -> Z
        lamp.transform.localScale = new Vector3(diameter, 0.03f, diameter); // 6 cm thick: 3 cm proud of the body
        var r = lamp.GetComponent<MeshRenderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = ShadowCastingMode.Off;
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

    static Transform Wheel(string name, Transform parent, Vector3 pos, Material mat)
    {
        var pivot = new GameObject(name).transform;
        pivot.SetParent(parent, false);
        pivot.localPosition = pos;
        var t = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        t.name = "Tyre";
        Object.DestroyImmediate(t.GetComponent<Collider>());
        t.transform.SetParent(pivot, false);
        t.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
        t.transform.localScale = new Vector3(0.7f, 0.15f, 0.7f);
        t.GetComponent<MeshRenderer>().sharedMaterial = mat;
        return pivot;
    }

    static Material MakeMaterial(string name, Color color, Color? emission = null)
    {
        string path = $"{MatDir}/{name}.mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (!mat)
        {
            var rp = GraphicsSettings.currentRenderPipeline;
            Shader shader = rp != null && rp.defaultShader != null ? rp.defaultShader : Shader.Find("Standard");
            mat = new Material(shader);
            AssetDatabase.CreateAsset(mat, path);
        }
        mat.color = color;
        if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.25f);
        if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", 0.25f);
        if (emission.HasValue && mat.HasProperty("_EmissionColor"))
        {
            mat.EnableKeyword("_EMISSION");
            mat.SetColor("_EmissionColor", emission.Value);
            mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        }
        EditorUtility.SetDirty(mat);
        return mat;
    }
}
