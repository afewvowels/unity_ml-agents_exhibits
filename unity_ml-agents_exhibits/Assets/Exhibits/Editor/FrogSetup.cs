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
/// Menu: Exhibits > Create Scene > Frog
/// Builds Assets/Scenes/Frog.unity from scratch: a frog on a lily pad in a pond, with an Eye camera
/// between its eyes, Camera Sensor, Behavior Parameters and Decision Requester; the pond's fly, reed and
/// lily pad templates; 16 copies in a 4 x 4 grid; and a chase camera with a picture-in-picture of the
/// frog's view. Everything the Eye can see (water, sky, reeds, pads, flies, tongue) is unlit, so the
/// view doesn't depend on lighting and a web version can redraw it. The frog itself is lit.
/// Running it again overwrites the scene, prefab and materials.
/// </summary>
public static class FrogSetup
{
    const string Dir = "Assets/Exhibits/Frog";
    const string MatDir = Dir + "/Materials";
    const string ScenePath = "Assets/Scenes/Frog.unity";
    const string PrefabPath = Dir + "/FrogArea.prefab";
    const int Areas = 16;
    const float Spacing = 10f; // the Eye sees 4 m, so neighbours stay out of view

    static readonly Color Sky = new Color(0.68f, 0.84f, 0.95f);

    // Head and Eye geometry: keep in step with FrogAgent (headHeight, mouthAhead) and frog_core.js
    const float HeadHeight = 0.12f, MouthAhead = 0.09f;
    const float EyeUp = 0.03f, EyeAhead = 0.11f, VFov = 60f;
    const int ViewSize = 84;

    [MenuItem("Exhibits/Create Scene/Frog")]
    static void Create()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        Directory.CreateDirectory(MatDir);
        Directory.CreateDirectory("Assets/Scenes");

        // seen by the Eye: unlit
        Material water = MakeUnlit("Water", new Color(0.24f, 0.44f, 0.40f));
        Material padMat = MakeUnlit("LilyPad", new Color(0.33f, 0.62f, 0.24f));
        Material homePad = MakeUnlit("HomePad", new Color(0.38f, 0.66f, 0.27f));
        Material reedMat = MakeUnlit("Reed", new Color(0.20f, 0.40f, 0.17f));
        Material cattail = MakeUnlit("Cattail", new Color(0.38f, 0.23f, 0.12f));
        Material flyBody = MakeUnlit("FlyBody", new Color(0.07f, 0.07f, 0.09f));
        Material flyEye = MakeUnlit("FlyEye", new Color(0.65f, 0.08f, 0.06f));
        Material flyWing = MakeUnlit("FlyWing", new Color(0.86f, 0.91f, 0.96f));
        Material tongueMat = MakeUnlit("Tongue", new Color(0.95f, 0.46f, 0.55f));
        Material tipMat = MakeUnlit("TongueTip", new Color(0.88f, 0.33f, 0.45f));
        // the frog: lit
        Material skin = MakeLit("FrogSkin", new Color(0.35f, 0.68f, 0.24f), 0.55f);
        Material belly = MakeLit("FrogBelly", new Color(0.86f, 0.88f, 0.62f), 0.4f);
        Material eyeWhite = MakeLit("FrogEye", new Color(0.97f, 0.95f, 0.85f), 0.8f);
        Material pupil = MakeLit("FrogPupil", new Color(0.04f, 0.04f, 0.04f), 0.9f);

        var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);

        // ---- One area ----
        var area = new GameObject("FrogArea");

        var w = Prim(PrimitiveType.Quad, "Water", area.transform, Vector3.zero, new Vector3(Spacing - 0.5f, Spacing - 0.5f, 1f), water);
        w.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        Prim(PrimitiveType.Cylinder, "HomePad", area.transform, new Vector3(0f, 0.006f, 0f), new Vector3(0.46f, 0.006f, 0.46f), homePad);

        // Pond and its templates (hidden at runtime, cloned as needed)
        var pondGo = new GameObject("Pond");
        pondGo.transform.SetParent(area.transform, false);
        var pond = pondGo.AddComponent<FrogPond>();

        var fly = new GameObject("FlyTemplate");
        fly.transform.SetParent(pondGo.transform, false);
        fly.transform.localPosition = new Vector3(0f, 0.4f, 0.6f);
        Prim(PrimitiveType.Sphere, "Body", fly.transform, new Vector3(0f, 0f, -0.006f), new Vector3(0.034f, 0.028f, 0.048f), flyBody);
        Prim(PrimitiveType.Sphere, "Head", fly.transform, new Vector3(0f, 0.002f, 0.022f), new Vector3(0.024f, 0.022f, 0.02f), flyBody);
        Prim(PrimitiveType.Sphere, "EyeL", fly.transform, new Vector3(-0.009f, 0.005f, 0.027f), Vector3.one * 0.013f, flyEye);
        Prim(PrimitiveType.Sphere, "EyeR", fly.transform, new Vector3(0.009f, 0.005f, 0.027f), Vector3.one * 0.013f, flyEye);
        Wing("WingL", fly.transform, -1f, flyWing);
        Wing("WingR", fly.transform, 1f, flyWing);

        var reed = new GameObject("ReedTemplate");
        reed.transform.SetParent(pondGo.transform, false);
        reed.transform.localPosition = new Vector3(0f, 0f, 2f);
        Prim(PrimitiveType.Cylinder, "Stem", reed.transform, new Vector3(0f, 0.5f, 0f), new Vector3(0.018f, 0.5f, 0.018f), reedMat);
        Prim(PrimitiveType.Capsule, "Cattail", reed.transform, new Vector3(0f, 0.86f, 0f), new Vector3(0.045f, 0.075f, 0.045f), cattail);
        var leaf = Prim(PrimitiveType.Cube, "Leaf", reed.transform, new Vector3(0.05f, 0.35f, 0f), new Vector3(0.025f, 0.7f, 0.004f), reedMat);
        leaf.transform.localRotation = Quaternion.Euler(0f, 0f, -12f);

        var pad = new GameObject("PadTemplate");
        pad.transform.SetParent(pondGo.transform, false);
        pad.transform.localPosition = new Vector3(1f, 0f, 1f);
        Prim(PrimitiveType.Cylinder, "Pad", pad.transform, new Vector3(0f, 0.004f, 0f), new Vector3(0.36f, 0.004f, 0.36f), padMat);

        pond.flyTemplate = fly;
        pond.reedTemplate = reed;
        pond.padTemplate = pad;

        // ---- The frog: pivot on the pad, nose +Z. The frog turns; the Head tilts. ----
        var frog = new GameObject("Frog");
        frog.transform.SetParent(area.transform, false);
        Prim(PrimitiveType.Sphere, "Body", frog.transform, new Vector3(0f, 0.07f, -0.03f), new Vector3(0.2f, 0.12f, 0.24f), skin);
        Prim(PrimitiveType.Sphere, "Belly", frog.transform, new Vector3(0f, 0.05f, 0f), new Vector3(0.16f, 0.08f, 0.17f), belly);
        foreach (float sx in new[] { -1f, 1f })
        {
            var thigh = Prim(PrimitiveType.Sphere, sx < 0 ? "ThighL" : "ThighR", frog.transform,
                new Vector3(0.095f * sx, 0.045f, -0.08f), new Vector3(0.08f, 0.065f, 0.14f), skin);
            thigh.transform.localRotation = Quaternion.Euler(0f, 18f * sx, 0f);
            Prim(PrimitiveType.Sphere, sx < 0 ? "FootL" : "FootR", frog.transform,
                new Vector3(0.12f * sx, 0.015f, 0.01f), new Vector3(0.06f, 0.02f, 0.09f), skin);
            Prim(PrimitiveType.Sphere, sx < 0 ? "HandL" : "HandR", frog.transform,
                new Vector3(0.06f * sx, 0.015f, 0.09f), new Vector3(0.04f, 0.02f, 0.05f), skin);
        }

        var head = new GameObject("Head").transform;
        head.SetParent(frog.transform, false);
        head.localPosition = new Vector3(0f, HeadHeight, 0f);
        Prim(PrimitiveType.Sphere, "Skull", head, new Vector3(0f, -0.005f, 0.025f), new Vector3(0.17f, 0.09f, 0.15f), skin);
        Prim(PrimitiveType.Sphere, "Chin", head, new Vector3(0f, -0.03f, 0.03f), new Vector3(0.14f, 0.05f, 0.12f), belly);
        foreach (float sx in new[] { -1f, 1f })
        {
            var e = Prim(PrimitiveType.Sphere, sx < 0 ? "EyeL" : "EyeR", head, new Vector3(0.055f * sx, 0.045f, 0.035f), Vector3.one * 0.058f, eyeWhite);
            Prim(PrimitiveType.Sphere, "Pupil", e.transform, new Vector3(0.18f * sx, 0.1f, 0.35f), new Vector3(0.5f, 0.55f, 0.4f), pupil);
        }

        // Mouth, tongue and tip. The Tongue is scaled along Z to its length; its cylinder is 1 m long at scale 1.
        var mouth = new GameObject("Mouth").transform;
        mouth.SetParent(head, false);
        mouth.localPosition = new Vector3(0f, 0f, MouthAhead);
        var tongue = new GameObject("Tongue").transform;
        tongue.SetParent(mouth, false);
        var strap = Prim(PrimitiveType.Cylinder, "Strap", tongue, new Vector3(0f, 0f, 0.5f), new Vector3(0.022f, 0.5f, 0.022f), tongueMat);
        strap.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        var tip = Prim(PrimitiveType.Sphere, "TongueTip", mouth, Vector3.zero, Vector3.one * 0.042f, tipMat);
        tongue.gameObject.SetActive(false);
        tip.SetActive(false);

        // The Eye: disabled so it never draws to the screen; the Camera Sensor renders it on demand.
        var eyeGo = new GameObject("Eye");
        eyeGo.transform.SetParent(head, false);
        eyeGo.transform.localPosition = new Vector3(0f, EyeUp, EyeAhead);
        var eye = eyeGo.AddComponent<Camera>();
        eye.fieldOfView = VFov;
        eye.nearClipPlane = 0.02f;
        eye.farClipPlane = 4f;
        eye.clearFlags = CameraClearFlags.SolidColor;
        eye.backgroundColor = Sky;
        eye.allowMSAA = false;
        eye.enabled = false;

        var bp = frog.AddComponent<BehaviorParameters>();
        bp.BehaviorName = "Frog";
        bp.BrainParameters.VectorObservationSize = FrogAgent.ObsSize;
        bp.BrainParameters.NumStackedVectorObservations = 1;
        bp.BrainParameters.ActionSpec = new ActionSpec(2, new[] { 2 });

        var cs = frog.AddComponent<CameraSensorComponent>();
        cs.Camera = eye;
        cs.SensorName = "Eye";
        cs.Width = ViewSize;
        cs.Height = ViewSize;
        cs.Grayscale = true;
        cs.ObservationStacks = 2;

        var agent = frog.AddComponent<FrogAgent>();
        agent.pond = pond;
        agent.head = head;
        agent.tongue = tongue;
        agent.tongueTip = tip.transform;
        agent.headHeight = HeadHeight;
        agent.mouthAhead = MouthAhead;
        agent.MaxStep = 1500;

        var dr = frog.AddComponent<DecisionRequester>();
        dr.DecisionPeriod = 2;
        dr.TakeActionsBetweenDecisions = true;

        var prefab = PrefabUtility.SaveAsPrefabAsset(area, PrefabPath);
        Object.DestroyImmediate(area);

        // ---- Training copies ----
        FrogAgent first = null;
        for (int i = 0; i < Areas; i++)
        {
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            inst.name = $"FrogArea ({i})";
            inst.transform.position = new Vector3((i % 4) * Spacing, 0f, (i / 4) * Spacing);
            if (i == 0) first = inst.GetComponentInChildren<FrogAgent>();
        }

        // ---- Camera, light ----
        var cam = Camera.main;
        if (cam)
        {
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Sky;
            cam.nearClipPlane = 0.03f;
            cam.farClipPlane = 30f;
            cam.transform.SetPositionAndRotation(new Vector3(0f, 0.55f, -0.9f), Quaternion.Euler(20f, 0f, 0f));
            var chase = cam.gameObject.AddComponent<FrogCamera>();
            chase.target = first;
        }
        var sun = Object.FindFirstObjectByType<Light>();
        if (sun) sun.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

        EditorSceneManager.SaveScene(scene, ScenePath);
        AssetDatabase.SaveAssets();
        Debug.Log($"[Frog] Created {ScenePath} with {Areas} frogs. Test: select FrogArea (0)/Frog, set Behavior Type to " +
                  "Heuristic Only (A/D turn, W/S tilt, Space flicks, or tick Autopilot) and press Play. N hops frogs, Tab toggles " +
                  "the frog's-eye view. Train with graphics on: .\\train.ps1 -RunId frog-01 -Behavior Frog -Graphics -NumEnvs 2");
    }

    static void Wing(string name, Transform fly, float side, Material mat)
    {
        // The pivot sits at the wing root; FrogPond flaps it about Z.
        var pivot = new GameObject(name).transform;
        pivot.SetParent(fly, false);
        pivot.localPosition = new Vector3(0.008f * side, 0.012f, -0.002f);
        Prim(PrimitiveType.Cube, "Blade", pivot, new Vector3(0.022f * side, 0f, -0.008f), new Vector3(0.044f, 0.002f, 0.024f), mat);
    }

    static GameObject Prim(PrimitiveType type, string name, Transform parent, Vector3 pos, Vector3 scale, Material mat)
    {
        var go = GameObject.CreatePrimitive(type);
        go.name = name;
        Object.DestroyImmediate(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        go.transform.localPosition = pos;
        go.transform.localScale = scale;
        var mr = go.GetComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        mr.shadowCastingMode = ShadowCastingMode.Off;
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

    static Material MakeLit(string name, Color color, float smooth)
    {
        var rp = GraphicsSettings.currentRenderPipeline;
        Shader shader = rp != null && rp.defaultShader != null ? rp.defaultShader : Shader.Find("Standard");
        var mat = LoadOrCreate(name, shader);
        mat.shader = shader;
        mat.color = color;
        if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smooth);
        if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", smooth);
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
