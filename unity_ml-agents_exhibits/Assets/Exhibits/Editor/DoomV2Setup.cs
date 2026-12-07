using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Policies;

/// <summary>
/// Menu: Exhibits > Create Scene > Doom V2
/// Builds Assets/Scenes/DoomV2.unity from scratch: materials, the DoomV2Area prefab (DoomV2View on the
/// root, and the agent with Behavior Parameters, DoomV2Agent and Decision Requester), 12 copies for
/// training, and a camera that follows area 0's agent (Space hops to the next area).
/// Running it again overwrites the scene, prefab and materials. Level 1's Doom scene is untouched.
/// </summary>
public static class DoomV2Setup
{
    const string Dir = "Assets/Exhibits/DoomV2";
    const string MatDir = Dir + "/Materials";
    const string ScenePath = "Assets/Scenes/DoomV2.unity";
    const string PrefabPath = Dir + "/DoomV2Area.prefab";
    const int Areas = 12;
    const float Spacing = 100f;   // a level of 6 rooms can reach about 48 m from its first room, in any direction
    static readonly Color Sky = new Color(0.1f, 0.08f, 0.09f);

    [MenuItem("Exhibits/Create Scene/Doom V2")]
    static void Create()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        Directory.CreateDirectory(MatDir);
        Directory.CreateDirectory("Assets/Scenes");

        Material floorMat = MakeMaterial("Floor", new Color(0.42f, 0.4f, 0.38f), smooth: 0.1f);
        Material wallMat = MakeMaterial("Wall", new Color(0.55f, 0.35f, 0.25f), smooth: 0.15f);
        Material exitMat = MakeMaterial("Exit", new Color(0.3f, 1f, 0.45f), new Color(0.2f, 1f, 0.35f) * 1.5f);
        Material exitLockedMat = MakeMaterial("ExitLocked", new Color(0.25f, 0.25f, 0.28f));
        Material chaserMat = MakeMaterial("Chaser", new Color(0.85f, 0.15f, 0.12f), smooth: 0.4f);
        Material impMat = MakeMaterial("Imp", new Color(0.55f, 0.3f, 0.12f), smooth: 0.3f);
        Material fireballMat = MakeMaterial("Fireball", new Color(1f, 0.55f, 0.1f), new Color(1f, 0.45f, 0.05f) * 2f);
        Material rocketMat = MakeMaterial("Rocket", new Color(0.8f, 0.8f, 0.75f), smooth: 0.6f);
        Material explosionMat = MakeMaterial("Explosion", new Color(1f, 0.75f, 0.2f), new Color(1f, 0.5f, 0.1f) * 2.5f);
        Material healthMat = MakeMaterial("Health", new Color(0.95f, 0.95f, 0.95f), new Color(0.3f, 1f, 0.4f) * 0.6f);
        Material shotgunMat = MakeMaterial("Shotgun", new Color(0.35f, 0.25f, 0.15f), smooth: 0.5f);
        Material rocketPickupMat = MakeMaterial("RocketLauncher", new Color(0.3f, 0.4f, 0.3f), smooth: 0.5f);
        Material powerMat = MakeMaterial("Power", new Color(0.4f, 0.6f, 1f), new Color(0.3f, 0.5f, 1f) * 2f);
        Material shotMat = MakeMaterial("Shot", new Color(1f, 0.95f, 0.6f), new Color(1f, 0.9f, 0.5f) * 2f);
        Material bodyMat = MakeMaterial("Body", new Color(0.3f, 0.55f, 0.3f), smooth: 0.4f);
        Material visorMat = MakeMaterial("Visor", new Color(0.1f, 0.1f, 0.12f), smooth: 0.9f);

        var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);

        // ---- One area ----
        var areaGo = new GameObject("DoomV2Area");
        var view = areaGo.AddComponent<DoomV2View>();
        view.floorMaterial = floorMat; view.wallMaterial = wallMat;
        view.exitMaterial = exitMat; view.exitLockedMaterial = exitLockedMat;
        view.chaserMaterial = chaserMat; view.impMaterial = impMat;
        view.fireballMaterial = fireballMat; view.rocketMaterial = rocketMat; view.explosionMaterial = explosionMat;
        view.healthMaterial = healthMat; view.shotgunMaterial = shotgunMat; view.rocketPickupMaterial = rocketPickupMat;
        view.powerMaterial = powerMat; view.shotMaterial = shotMat;

        // The agent: a capsule with a visor (pivot at his feet), 0.7 m across like level 1's
        var agentGo = new GameObject("Agent");
        agentGo.transform.SetParent(areaGo.transform, false);
        Prim(PrimitiveType.Capsule, "Body", agentGo.transform, new Vector3(0f, 0.9f, 0f), new Vector3(0.7f, 0.9f, 0.7f), bodyMat);
        Prim(PrimitiveType.Cube, "Visor", agentGo.transform, new Vector3(0f, 1.35f, 0.3f), new Vector3(0.5f, 0.15f, 0.2f), visorMat);
        var glow = Prim(PrimitiveType.Sphere, "PowerGlow", agentGo.transform, new Vector3(0f, 0.9f, 0f), new Vector3(1.3f, 1.3f, 1.3f), powerMat);
        glow.SetActive(false);
        view.agent = agentGo.transform;
        view.powerGlow = glow;

        var bp = agentGo.AddComponent<BehaviorParameters>();
        bp.BehaviorName = "DoomV2";
        bp.BrainParameters.VectorObservationSize = DoomV2World.ObservationSize;
        bp.BrainParameters.NumStackedVectorObservations = 3;
        bp.BrainParameters.ActionSpec = ActionSpec.MakeDiscrete(3, 3, 3, 4);

        var agent = agentGo.AddComponent<DoomV2Agent>();
        agent.view = view;
        agent.MaxStep = 6000;

        var dr = agentGo.AddComponent<DecisionRequester>();
        dr.DecisionPeriod = 5;
        dr.TakeActionsBetweenDecisions = true;

        var prefab = PrefabUtility.SaveAsPrefabAsset(areaGo, PrefabPath);
        Object.DestroyImmediate(areaGo);

        // ---- Training copies in a 4 x 3 grid ----
        DoomV2Agent first = null;
        for (int i = 0; i < Areas; i++)
        {
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            inst.name = $"DoomV2Area ({i})";
            inst.transform.position = new Vector3((i % 4) * Spacing, 0f, (i / 4) * Spacing);
            if (i == 0) first = inst.GetComponentInChildren<DoomV2Agent>();
        }

        // ---- Camera, light ----
        var cam = Camera.main;
        if (cam)
        {
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Sky;
            var follow = cam.gameObject.AddComponent<DoomV2Camera>();
            follow.target = first;
        }
        var sun = Object.FindFirstObjectByType<Light>();
        if (sun)
        {
            sun.transform.rotation = Quaternion.Euler(60f, -35f, 0f);
            sun.shadows = LightShadows.Soft;
        }

        EditorSceneManager.SaveScene(scene, ScenePath);
        AssetDatabase.SaveAssets();
        Debug.Log($"[DoomV2] Created {ScenePath} with {Areas} areas. Test drive: select DoomV2Area (0)/Agent, set Behavior Type " +
                  "to Heuristic Only and press Play (W/S move, A/D turn, Q/E strafe, Space pistol, F shotgun, R rockets). " +
                  "Tab hops the camera to the next area.");
    }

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
