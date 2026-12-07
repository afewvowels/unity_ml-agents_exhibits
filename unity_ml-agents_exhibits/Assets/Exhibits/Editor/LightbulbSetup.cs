using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Policies;

/// <summary>
/// Menu: Exhibits > Create Scene > Lightbulb
/// Builds Assets/Scenes/Lightbulb.unity from scratch: materials, the LightbulbArea prefab (two rooms split
/// by a wall with the bulb on top, the Speaker with its secret pedestal, the Listener with three
/// pedestals), 16 copies in a 4 x 4 grid for training, and a camera on area 0 (Tab hops to the next).
/// Running it again overwrites the scene, prefab and materials.
/// </summary>
public static class LightbulbSetup
{
    const string Dir = "Assets/Exhibits/Lightbulb";
    const string MatDir = Dir + "/Materials";
    const string ScenePath = "Assets/Scenes/Lightbulb.unity";
    const string PrefabPath = Dir + "/LightbulbArea.prefab";
    const int Areas = 16;
    static readonly Vector2 Spacing = new Vector2(16f, 11f);
    static readonly Color Sky = new Color(0.14f, 0.15f, 0.2f);

    const float RoomHalfX = 6f, RoomHalfZ = 3f, WallHeight = 2f;

    [MenuItem("Exhibits/Create Scene/Lightbulb")]
    static void Create()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        Directory.CreateDirectory(MatDir);
        Directory.CreateDirectory("Assets/Scenes");

        Material floorSpeak = MakeMaterial("FloorSpeaker", new Color(0.93f, 0.86f, 0.76f), smooth: 0.1f);
        Material floorListen = MakeMaterial("FloorListener", new Color(0.78f, 0.86f, 0.93f), smooth: 0.1f);
        Material wallMat = MakeMaterial("Wall", new Color(0.35f, 0.36f, 0.44f), smooth: 0.2f);
        Material pedestalMat = MakeMaterial("Pedestal", new Color(0.9f, 0.9f, 0.88f), smooth: 0.3f);
        Material botMat = MakeMaterial("Bot", new Color(0.98f, 0.62f, 0.78f), smooth: 0.4f);
        Material bot2Mat = MakeMaterial("Bot2", new Color(0.55f, 0.75f, 1f), smooth: 0.4f);
        Material eyeMat = MakeMaterial("Eye", new Color(0.08f, 0.08f, 0.1f), smooth: 0.8f);
        Material socketMat = MakeMaterial("Socket", new Color(0.6f, 0.55f, 0.45f), smooth: 0.7f);
        Material bulbOff = MakeMaterial("BulbOff", new Color(0.35f, 0.35f, 0.32f), smooth: 0.9f);
        Material bulbOn = MakeMaterial("BulbOn", new Color(1f, 0.92f, 0.55f), new Color(1f, 0.85f, 0.35f) * 2.5f, smooth: 0.9f);
        Material lampPending = MakeMaterial("LampPending", new Color(0.18f, 0.18f, 0.2f), smooth: 0.5f);
        Material padIdle = MakeMaterial("PadIdle", new Color(0.7f, 0.7f, 0.72f), smooth: 0.3f);
        Material padRight = MakeMaterial("PadRight", new Color(0.3f, 0.9f, 0.4f), new Color(0.2f, 0.8f, 0.3f) * 1.2f);
        Material padWrong = MakeMaterial("PadWrong", new Color(0.95f, 0.3f, 0.3f), new Color(0.9f, 0.2f, 0.2f) * 1.2f);
        Material[] itemMats =
        {
            MakeMaterial("ItemRed", new Color(0.92f, 0.22f, 0.25f), smooth: 0.5f),
            MakeMaterial("ItemGreen", new Color(0.25f, 0.8f, 0.35f), smooth: 0.5f),
            MakeMaterial("ItemBlue", new Color(0.25f, 0.45f, 0.95f), smooth: 0.5f),
        };

        var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);

        // ---- One area: Speaker room at -x, Listener room at +x, wall at x = 0 ----
        var areaGo = new GameObject("LightbulbArea");
        var area = areaGo.AddComponent<LightbulbArea>();
        area.bulbOn = bulbOn; area.bulbOff = bulbOff; area.lampPending = lampPending;
        area.padIdle = padIdle; area.padRight = padRight; area.padWrong = padWrong;

        Floor("FloorSpeaker", areaGo.transform, new Vector3(-RoomHalfX * 0.5f, 0f, 0f), floorSpeak);
        Floor("FloorListener", areaGo.transform, new Vector3(RoomHalfX * 0.5f, 0f, 0f), floorListen);
        Box("Divider", areaGo.transform, new Vector3(0f, WallHeight * 0.5f, 0f), new Vector3(0.3f, WallHeight, RoomHalfZ * 2f), wallMat);
        Box("BackWall", areaGo.transform, new Vector3(0f, WallHeight * 0.5f, RoomHalfZ + 0.15f), new Vector3(RoomHalfX * 2f + 0.3f, WallHeight, 0.3f), wallMat);

        // The bulb, on top of the divider where both rooms can see it
        var socket = Prim(PrimitiveType.Cylinder, "Socket", areaGo.transform, new Vector3(0f, WallHeight + 0.12f, 0f), new Vector3(0.28f, 0.12f, 0.28f), socketMat);
        var bulb = Prim(PrimitiveType.Sphere, "Bulb", areaGo.transform, new Vector3(0f, WallHeight + 0.5f, 0f), new Vector3(0.6f, 0.7f, 0.6f), bulbOff);
        area.bulb = bulb.GetComponent<Renderer>();
        var lightGo = new GameObject("BulbLight");
        lightGo.transform.SetParent(bulb.transform, false);
        var pl = lightGo.AddComponent<Light>();
        pl.type = LightType.Point;
        pl.color = new Color(1f, 0.85f, 0.5f);
        pl.range = 9f;
        pl.intensity = 3f;
        pl.shadows = LightShadows.None;
        pl.enabled = false;
        area.bulbLight = pl;
        _ = socket;

        // History lamps along the front of the wall top: this round's blinks, left to right
        area.historyLamps = new Renderer[LightbulbArea.Ticks];
        for (int t = 0; t < LightbulbArea.Ticks; t++)
        {
            float z = -RoomHalfZ + 0.5f + t * 0.45f;
            var lamp = Prim(PrimitiveType.Sphere, $"Lamp{t}", areaGo.transform, new Vector3(0f, WallHeight + 0.12f, z), Vector3.one * 0.26f, lampPending);
            area.historyLamps[t] = lamp.GetComponent<Renderer>();
        }

        // Speaker room: the secret pedestal and the Speaker
        var secretPed = Pedestal("SecretPedestal", areaGo.transform, new Vector3(-3.2f, 0f, 1.4f), pedestalMat, padIdle, out _);
        area.secretShapes = Shapes(secretPed, itemMats);

        var speakerGo = Bot("Speaker", areaGo.transform, new Vector3(-3.2f, 0f, -1.2f), botMat, eyeMat);
        area.speakerBot = speakerGo.transform;
        var sbp = speakerGo.AddComponent<BehaviorParameters>();
        sbp.BehaviorName = "LightbulbSpeaker";
        sbp.BrainParameters.VectorObservationSize = LightbulbArea.SpeakerObs;
        sbp.BrainParameters.NumStackedVectorObservations = 1;
        sbp.BrainParameters.ActionSpec = ActionSpec.MakeDiscrete(2);
        var speaker = speakerGo.AddComponent<SpeakerAgent>();
        speaker.area = area;
        speaker.MaxStep = 0;
        area.speaker = speaker;

        // Listener room: three pedestals and the Listener
        area.choiceShapes = new GameObject[LightbulbArea.Items * LightbulbArea.Items];
        area.choicePads = new Renderer[LightbulbArea.Items];
        area.listenerSpots = new Vector3[LightbulbArea.Items];
        for (int p = 0; p < LightbulbArea.Items; p++)
        {
            float x = 1.6f + p * 1.6f;
            var ped = Pedestal($"Pedestal{p + 1}", areaGo.transform, new Vector3(x, 0f, 1.4f), pedestalMat, padIdle, out var pad);
            area.choicePads[p] = pad;
            var shapes = Shapes(ped, itemMats);
            for (int k = 0; k < LightbulbArea.Items; k++) area.choiceShapes[p * LightbulbArea.Items + k] = shapes[k];
            area.listenerSpots[p] = new Vector3(x, 0f, 0.3f);
        }
        area.listenerHome = new Vector3(3.2f, 0f, -1.2f);

        var listenerGo = Bot("Listener", areaGo.transform, area.listenerHome, bot2Mat, eyeMat);
        area.listenerBot = listenerGo.transform;
        var lbp = listenerGo.AddComponent<BehaviorParameters>();
        lbp.BehaviorName = "LightbulbListener";
        lbp.BrainParameters.VectorObservationSize = LightbulbArea.ListenerObs;
        lbp.BrainParameters.NumStackedVectorObservations = 1;
        lbp.BrainParameters.ActionSpec = ActionSpec.MakeDiscrete(LightbulbArea.Items);
        var listener = listenerGo.AddComponent<ListenerAgent>();
        listener.area = area;
        listener.MaxStep = 0;
        area.listener = listener;

        var prefab = PrefabUtility.SaveAsPrefabAsset(areaGo, PrefabPath);
        Object.DestroyImmediate(areaGo);

        // ---- Training copies in a 4 x 4 grid ----
        LightbulbArea first = null;
        for (int i = 0; i < Areas; i++)
        {
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            inst.name = $"LightbulbArea ({i})";
            inst.transform.position = new Vector3((i % 4) * Spacing.x, 0f, (i / 4) * Spacing.y);
            if (i == 0) first = inst.GetComponent<LightbulbArea>();
        }

        // ---- Camera, light ----
        var cam = Camera.main;
        if (cam)
        {
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Sky;
            cam.transform.SetPositionAndRotation(new Vector3(0f, 8.5f, -9f), Quaternion.Euler(40f, 0f, 0f));
            cam.gameObject.AddComponent<LightbulbCamera>().target = first;
        }
        var sun = Object.FindFirstObjectByType<Light>();
        if (sun)
        {
            sun.transform.rotation = Quaternion.Euler(50f, -35f, 0f);
            sun.intensity = 0.8f; // a little dim so the bulb shows
            sun.shadows = LightShadows.Soft;
        }

        EditorSceneManager.SaveScene(scene, ScenePath);
        AssetDatabase.SaveAssets();
        Debug.Log($"[Lightbulb] Created {ScenePath} with {Areas} areas. Test drive: press Play (no trainer = both agents " +
                  "fall back to their autopilots, which use a hand-made code, so every round should go green). Untick " +
                  "Autopilot on the Speaker (hold Space for on) or the Listener (press 1/2/3) to play a side yourself. Tab hops areas.");
    }

    static GameObject[] Shapes(Transform pedestalTop, Material[] mats)
    {
        // red cube, green ball, blue cylinder: different shapes as well as colours
        var s = new GameObject[3];
        s[0] = Prim(PrimitiveType.Cube, "RedCube", pedestalTop, new Vector3(0f, 0.3f, 0f), Vector3.one * 0.45f, mats[0]);
        s[1] = Prim(PrimitiveType.Sphere, "GreenBall", pedestalTop, new Vector3(0f, 0.32f, 0f), Vector3.one * 0.55f, mats[1]);
        s[2] = Prim(PrimitiveType.Cylinder, "BlueCylinder", pedestalTop, new Vector3(0f, 0.32f, 0f), new Vector3(0.45f, 0.25f, 0.45f), mats[2]);
        for (int i = 1; i < 3; i++) s[i].SetActive(false);
        return s;
    }

    /// <summary>A pad on the floor and a column; returns the column's top (where items sit).</summary>
    static Transform Pedestal(string name, Transform parent, Vector3 pos, Material mat, Material padMat, out Renderer pad)
    {
        var root = new GameObject(name).transform;
        root.SetParent(parent, false);
        root.localPosition = pos;
        var padGo = Prim(PrimitiveType.Cylinder, "Pad", root, new Vector3(0f, 0.01f, 0f), new Vector3(1.2f, 0.01f, 1.2f), padMat);
        pad = padGo.GetComponent<Renderer>();
        Prim(PrimitiveType.Cylinder, "Column", root, new Vector3(0f, 0.4f, 0f), new Vector3(0.6f, 0.4f, 0.6f), mat);
        var top = new GameObject("Top").transform;
        top.SetParent(root, false);
        top.localPosition = new Vector3(0f, 0.8f, 0f);
        return top;
    }

    static GameObject Bot(string name, Transform parent, Vector3 pos, Material body, Material eye)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = pos;
        Box("Body", go.transform, new Vector3(0f, 0.4f, 0f), Vector3.one * 0.78f, body);
        Box("EyeL", go.transform, new Vector3(-0.17f, 0.55f, 0.39f), new Vector3(0.14f, 0.2f, 0.04f), eye);
        Box("EyeR", go.transform, new Vector3(0.17f, 0.55f, 0.39f), new Vector3(0.14f, 0.2f, 0.04f), eye);
        return go;
    }

    static void Floor(string name, Transform parent, Vector3 pos, Material mat)
    {
        var f = GameObject.CreatePrimitive(PrimitiveType.Quad);
        f.name = name;
        Object.DestroyImmediate(f.GetComponent<Collider>());
        f.transform.SetParent(parent, false);
        f.transform.localPosition = pos;
        f.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        f.transform.localScale = new Vector3(RoomHalfX, RoomHalfZ * 2f, 1f);
        f.GetComponent<MeshRenderer>().sharedMaterial = mat;
    }

    static GameObject Box(string name, Transform parent, Vector3 pos, Vector3 scale, Material mat) =>
        Prim(PrimitiveType.Cube, name, parent, pos, scale, mat);

    static GameObject Prim(PrimitiveType type, string name, Transform parent, Vector3 pos, Vector3 scale, Material mat)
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

    static Material MakeMaterial(string name, Color color, Color? emission = null, float smooth = 0.25f)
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
}
