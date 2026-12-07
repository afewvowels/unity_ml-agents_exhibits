using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Policies;

/// <summary>
/// Menu: Exhibits > Create Scene > Fingerspell
/// Builds two scenes from scratch (running it again overwrites them, the prefab and the materials):
///   Assets/Scenes/FingerspellPoses.unity  the pose tuner: one hand, edit Handshapes.json letter by letter
///   Assets/Scenes/Fingerspell.unity       training and the in-editor exhibit: 16 hands on stands in a
///                                         4 x 4 grid (1.5 m apart), a camera on the first, the exhibit
/// Materials: a pale birch with a procedural grain, a darker wood for the joint balls and the stand, and
/// red for the ghost dots.
/// </summary>
public static class FingerspellSetup
{
    const string Dir = "Assets/Exhibits/Fingerspell";
    const string MatDir = Dir + "/Materials";
    const string ScenePath = "Assets/Scenes/Fingerspell.unity";
    const string PosesPath = "Assets/Scenes/FingerspellPoses.unity";
    const string PrefabPath = Dir + "/FingerspellArea.prefab";
    const string JsonPath = Dir + "/Handshapes.json";
    const int Grid = 4;
    const float Spacing = 1.5f;
    static readonly Color Backdrop = new Color(0.20f, 0.21f, 0.23f);

    [MenuItem("Exhibits/Create Scene/Fingerspell")]
    static void Create()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        var json = AssetDatabase.LoadAssetAtPath<TextAsset>(JsonPath);
        if (!json)
        {
            Debug.LogError($"[Fingerspell] {JsonPath} is missing (it ships with the exhibit).");
            return;
        }
        Directory.CreateDirectory(MatDir);
        Directory.CreateDirectory("Assets/Scenes");

        Material wood = MakeMaterial("Wood", Color.white, 0.35f);
        wood.mainTexture = GrainTexture();
        EditorUtility.SetDirty(wood);
        Material dark = MakeMaterial("WoodDark", new Color(0.55f, 0.38f, 0.24f), 0.45f);
        Material ghost = MakeMaterial("Ghost", new Color(0.9f, 0.15f, 0.12f), 0.2f, new Color(0.9f, 0.15f, 0.12f) * 0.8f);

        // ---------- The pose tuner scene ----------
        var poses = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
        var tunerGo = new GameObject("PoseTuner");
        Stand(tunerGo.transform, dark);
        var tunerView = tunerGo.AddComponent<FingerspellView>();
        tunerView.wood = wood; tunerView.joint = dark; tunerView.ghost = ghost;
        tunerView.Build();
        var tuner = tunerGo.AddComponent<FingerspellPoseTuner>();
        tuner.handshapesJson = json;
        tuner.view = tunerView;
        tuner.Reload();
        Frame(Camera.main, tunerGo.transform.position);
        SetupLight();
        Selection.activeGameObject = tunerGo;
        EditorSceneManager.SaveScene(poses, PosesPath);

        // ---------- One area ----------
        var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
        var area = new GameObject("FingerspellArea");
        var handGo = new GameObject("Hand");
        handGo.transform.SetParent(area.transform, false);
        Stand(area.transform, dark);

        var bp = handGo.AddComponent<BehaviorParameters>();
        bp.BehaviorName = "Fingerspell";
        bp.BrainParameters.VectorObservationSize = FingerspellAgent.ObsSize;
        bp.BrainParameters.NumStackedVectorObservations = 1;
        bp.BrainParameters.ActionSpec = ActionSpec.MakeContinuous(FingerspellAgent.ActionSize);
        var view = handGo.AddComponent<FingerspellView>();
        view.wood = wood; view.joint = dark; view.ghost = ghost;
        view.Build();
        var agent = handGo.AddComponent<FingerspellAgent>();
        agent.handshapesJson = json;
        agent.view = view;
        agent.MaxStep = 1500;
        var dr = handGo.AddComponent<DecisionRequester>();
        dr.DecisionPeriod = 2;
        dr.TakeActionsBetweenDecisions = true;

        var prefab = PrefabUtility.SaveAsPrefabAsset(area, PrefabPath);
        Object.DestroyImmediate(area);

        Vector3 first = Vector3.zero;
        for (int i = 0; i < Grid * Grid; i++)
        {
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            inst.name = $"FingerspellArea ({i})";
            inst.transform.position = new Vector3((i % Grid) * Spacing, 0f, (i / Grid) * Spacing);
            if (i == 0) first = inst.transform.position;
        }

        Frame(Camera.main, first);
        SetupLight();
        var exhibit = new GameObject("FingerspellExhibit").AddComponent<FingerspellExhibit>();
        exhibit.model = AssetDatabase.LoadAssetAtPath<Unity.InferenceEngine.ModelAsset>(Dir + "/Models/Fingerspell.onnx");

        EditorSceneManager.SaveScene(scene, ScenePath);
        AssetDatabase.SaveAssets();
        Debug.Log($"[Fingerspell] Created {ScenePath} ({Grid * Grid} hands) and {PosesPath} (the pose tuner). " +
                  "Before training: press Play here with no trainer and no model; the hand spells with the Heuristic " +
                  "(a perfect signer), so you can check every letter and the timing. Type a message + Enter.");
    }

    /// <summary>A mannequin stand: a round base and a post up to the elbow (the hand's origin).</summary>
    static void Stand(Transform parent, Material mat)
    {
        var stand = new GameObject("Stand").transform;
        stand.SetParent(parent, false);
        Visual(PrimitiveType.Cylinder, "Base", stand, new Vector3(0f, -0.20f, 0f), new Vector3(0.16f, 0.012f, 0.16f), mat);
        Visual(PrimitiveType.Cylinder, "Post", stand, new Vector3(0f, -0.10f, 0f), new Vector3(0.014f, 0.10f, 0.014f), mat);
        Visual(PrimitiveType.Sphere, "Elbow", stand, Vector3.zero, Vector3.one * 0.05f, mat);
    }

    static void Frame(Camera cam, Vector3 handOrigin)
    {
        if (!cam) return;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = Backdrop;
        cam.fieldOfView = 35f;
        cam.nearClipPlane = 0.05f;
        cam.farClipPlane = 50f;
        cam.transform.position = handOrigin + new Vector3(0.04f, 0.30f, -0.80f);
        cam.transform.LookAt(handOrigin + new Vector3(0.04f, 0.27f, 0f));
    }

    static void SetupLight()
    {
        var sun = Object.FindFirstObjectByType<Light>();
        if (!sun) return;
        // From above, front-left (the camera's side), so the palm is lit and the fingers cast soft shadows
        sun.transform.rotation = Quaternion.Euler(35f, 25f, 0f);
        sun.intensity = 1.2f;
        sun.shadows = LightShadows.Soft;
        RenderSettings.ambientMode = AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.38f, 0.37f, 0.36f);
    }

    static GameObject Visual(PrimitiveType type, string name, Transform parent, Vector3 pos, Vector3 scale, Material mat)
    {
        var go = GameObject.CreatePrimitive(type);
        go.name = name;
        Object.DestroyImmediate(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        go.transform.localPosition = pos;
        go.transform.localScale = scale;
        go.GetComponent<MeshRenderer>().sharedMaterial = mat;
        return go;
    }

    /// <summary>Pale birch with soft, slightly wavy grain running along each piece (the capsules' long axis is V).</summary>
    static Texture2D GrainTexture()
    {
        string path = MatDir + "/WoodGrain.png";
        if (!File.Exists(path))
        {
            const int n = 256;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false);
            var light = new Color(0.86f, 0.72f, 0.53f);
            var darkLine = new Color(0.70f, 0.53f, 0.34f);
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float u = x / (float)n, v = y / (float)n;
                    // Lines along V, wobbling with low-frequency noise; tileable in U by using whole periods
                    float wobble = (Mathf.PerlinNoise(u * 3f, v * 2f) - 0.5f) * 0.25f;
                    float rings = Mathf.Sin((u + wobble) * Mathf.PI * 2f * 14f) * 0.5f + 0.5f;
                    rings = Mathf.Pow(rings, 6f);
                    float fleck = (Mathf.PerlinNoise(u * 40f, v * 6f) - 0.5f) * 0.08f;
                    var c = Color.Lerp(light, darkLine, rings * 0.55f);
                    tex.SetPixel(x, y, new Color(c.r + fleck, c.g + fleck, c.b + fleck, 1f));
                }
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(path);
            var imp = (TextureImporter)AssetImporter.GetAtPath(path);
            imp.wrapMode = TextureWrapMode.Repeat;
            imp.anisoLevel = 4;
            imp.SaveAndReimport();
        }
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    static Material MakeMaterial(string name, Color color, float smoothness, Color? emission = null)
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
        if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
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
