using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Policies;

/// <summary>
/// Menu: Exhibits > Create Scene > Maze
/// Builds Assets/Scenes/Maze.unity from scratch: materials, the MazeArea prefab (floor, walls, goal pad,
/// and the agent with Behavior Parameters and Decision Requester), 16 copies in a 4 x 4 grid for
/// training, and a camera that frames maze 0 (Space hops to the next). Running it again overwrites the
/// scene, prefab and materials.
/// </summary>
public static class MazeSetup
{
    const string Dir = "Assets/Exhibits/Maze";
    const string MatDir = Dir + "/Materials";
    const string ScenePath = "Assets/Scenes/Maze.unity";
    const string PrefabPath = Dir + "/MazeArea.prefab";
    const int Areas = 16;
    const float Spacing = 30f; // the biggest maze in the curriculum is 12 cells = 24 m
    static readonly Color Sky = new Color(0.16f, 0.18f, 0.24f);

    [MenuItem("Exhibits/Create Scene/Maze")]
    static void Create()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        Directory.CreateDirectory(MatDir);
        Directory.CreateDirectory("Assets/Scenes");

        Material floorMat = MakeMaterial("Floor", Color.white, smooth: 0.1f);
        Material wallMat = MakeMaterial("Wall", new Color(0.3f, 0.33f, 0.42f), smooth: 0.2f);
        Material bodyMat = MakeMaterial("Body", new Color(0.36f, 0.8f, 0.42f), smooth: 0.4f);
        Material eyeMat = MakeMaterial("Eye", new Color(0.08f, 0.08f, 0.1f), smooth: 0.8f);
        Material goalMat = MakeMaterial("Goal", new Color(1f, 0.8f, 0.25f), new Color(1f, 0.7f, 0.15f) * 1.2f);

        var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);

        // ---- One area ----
        var areaGo = new GameObject("MazeArea");
        var area = areaGo.AddComponent<MazeArea>();

        var floor = GameObject.CreatePrimitive(PrimitiveType.Quad);
        floor.name = "Floor";
        Object.DestroyImmediate(floor.GetComponent<Collider>());
        floor.transform.SetParent(areaGo.transform, false);
        floor.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        floor.transform.localScale = new Vector3(16f, 16f, 1f);
        floor.GetComponent<MeshRenderer>().sharedMaterial = floorMat;
        area.floor = floor.GetComponent<MeshRenderer>();

        var wallsGo = new GameObject("Walls");
        wallsGo.transform.SetParent(areaGo.transform, false);
        area.walls = wallsGo.AddComponent<MeshFilter>();
        var wr = wallsGo.AddComponent<MeshRenderer>();
        wr.sharedMaterial = wallMat;

        var goal = new GameObject("Goal").transform;
        goal.SetParent(areaGo.transform, false);
        var pad = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        pad.name = "Pad";
        Object.DestroyImmediate(pad.GetComponent<Collider>());
        pad.transform.SetParent(goal, false);
        pad.transform.localPosition = new Vector3(0f, 0.02f, 0f);
        pad.transform.localScale = new Vector3(1.2f, 0.02f, 1.2f);
        pad.GetComponent<MeshRenderer>().sharedMaterial = goalMat;
        var gem = Box("Gem", goal, new Vector3(0f, 0.9f, 0f), new Vector3(0.35f, 0.35f, 0.35f), goalMat);
        gem.transform.localRotation = Quaternion.Euler(45f, 0f, 45f);
        area.goalMarker = goal;
        area.goalGem = gem.transform;

        // The agent: a little green cube with eyes, 0.8 m across (its collision circle is 0.88 m).
        var agentGo = new GameObject("Agent");
        agentGo.transform.SetParent(areaGo.transform, false);
        Box("Body", agentGo.transform, new Vector3(0f, 0.4f, 0f), new Vector3(0.78f, 0.78f, 0.78f), bodyMat);
        Box("EyeL", agentGo.transform, new Vector3(-0.17f, 0.55f, 0.39f), new Vector3(0.14f, 0.2f, 0.04f), eyeMat);
        Box("EyeR", agentGo.transform, new Vector3(0.17f, 0.55f, 0.39f), new Vector3(0.14f, 0.2f, 0.04f), eyeMat);

        var bp = agentGo.AddComponent<BehaviorParameters>();
        bp.BehaviorName = "Maze";
        bp.BrainParameters.VectorObservationSize = MazeWorld.ObsSize;
        bp.BrainParameters.NumStackedVectorObservations = 1;
        bp.BrainParameters.ActionSpec = ActionSpec.MakeDiscrete(3, 3);

        var agent = agentGo.AddComponent<MazeAgent>();
        agent.area = area;
        agent.MaxStep = 0;

        var dr = agentGo.AddComponent<DecisionRequester>();
        dr.DecisionPeriod = 5;
        dr.TakeActionsBetweenDecisions = true;

        var prefab = PrefabUtility.SaveAsPrefabAsset(areaGo, PrefabPath);
        Object.DestroyImmediate(areaGo);

        // ---- Training copies in a 4 x 4 grid ----
        MazeArea first = null;
        for (int i = 0; i < Areas; i++)
        {
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            inst.name = $"MazeArea ({i})";
            inst.transform.position = new Vector3((i % 4) * Spacing, 0f, (i / 4) * Spacing);
            if (i == 0) first = inst.GetComponent<MazeArea>();
        }

        // ---- Camera, light ----
        var cam = Camera.main;
        if (cam)
        {
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Sky;
            cam.transform.SetPositionAndRotation(new Vector3(0f, 22f, -12f), Quaternion.Euler(62f, 0f, 0f));
            var mc = cam.gameObject.AddComponent<MazeCamera>();
            mc.target = first;
        }
        var sun = Object.FindFirstObjectByType<Light>();
        if (sun)
        {
            sun.transform.rotation = Quaternion.Euler(55f, -30f, 0f);
            sun.shadows = LightShadows.Soft;
        }

        EditorSceneManager.SaveScene(scene, ScenePath);
        AssetDatabase.SaveAssets();
        Debug.Log($"[Maze] Created {ScenePath} with {Areas} mazes. Test drive: select MazeArea (0)/Agent, set Behavior Type " +
                  "to Heuristic Only (WASD, or tick Autopilot to watch the cheating solver) and press Play. Space hops the camera between mazes.");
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
