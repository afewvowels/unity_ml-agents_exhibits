using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Policies;

/// <summary>
/// Menu: Exhibits > Create Scene > Infinite Road
/// Builds Assets/Scenes/InfiniteRoad.unity from scratch: road material + texture, a primitive car,
/// the RoadArea prefab (road, finish line, car agent with Behavior Parameters and Decision Requester)
/// and 16 copies of it for training. Running it again overwrites the scene, prefab and materials.
/// </summary>
public static class InfiniteRoadSetup
{
    const string Dir = "Assets/Exhibits/InfiniteRoad";
    const string MatDir = Dir + "/Materials";
    const string ScenePath = "Assets/Scenes/InfiniteRoad.unity";
    const string PrefabPath = Dir + "/RoadArea.prefab";
    const int Areas = 16;
    const float AreaSpacing = 800f; // roads wander up to ~350 m sideways; areas never interact anyway

    [MenuItem("Exhibits/Create Scene/Infinite Road")]
    static void Create()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        Directory.CreateDirectory(MatDir);

        Material road = MakeMaterial("Road", Color.white, RoadTexture());
        Material body = MakeMaterial("CarBody", new Color(0.95f, 0.45f, 0.1f));
        Material cabin = MakeMaterial("CarCabin", new Color(0.15f, 0.18f, 0.22f));
        Material tyre = MakeMaterial("Tyre", new Color(0.08f, 0.08f, 0.08f));
        Material finish = MakeMaterial("Finish", new Color(0.95f, 0.95f, 0.95f));

        var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);

        // ---- One area ----
        var area = new GameObject("RoadArea");

        var roadGo = new GameObject("Road", typeof(MeshFilter), typeof(MeshRenderer));
        roadGo.transform.SetParent(area.transform, false);
        roadGo.GetComponent<MeshRenderer>().sharedMaterial = road;
        var builder = roadGo.AddComponent<RoadBuilder>();

        var finishGo = Box("Finish", area.transform, Vector3.zero, new Vector3(12f, 0.05f, 1f), finish);
        builder.finishMarker = finishGo.transform;

        var car = new GameObject("Car");
        car.transform.SetParent(area.transform, false);
        Box("Body", car.transform, new Vector3(0f, 0.55f, 0f), new Vector3(1.8f, 0.6f, 4f), body);
        Box("Cabin", car.transform, new Vector3(0f, 1.05f, -0.3f), new Vector3(1.5f, 0.5f, 2f), cabin);
        Wheel("WheelRL", car.transform, new Vector3(-0.9f, 0.35f, -1.3f), tyre);
        Wheel("WheelRR", car.transform, new Vector3(0.9f, 0.35f, -1.3f), tyre);
        var fl = Wheel("WheelFL", car.transform, new Vector3(-0.9f, 0.35f, 1.3f), tyre);
        var fr = Wheel("WheelFR", car.transform, new Vector3(0.9f, 0.35f, 1.3f), tyre);

        var bp = car.GetComponent<BehaviorParameters>();
        if (!bp) bp = car.AddComponent<BehaviorParameters>();
        bp.BehaviorName = "InfiniteRoad";
        bp.BrainParameters.VectorObservationSize = 17;
        bp.BrainParameters.NumStackedVectorObservations = 1;
        bp.BrainParameters.ActionSpec = ActionSpec.MakeContinuous(2);

        var agent = car.AddComponent<CarAgent>();
        agent.road = builder;
        agent.frontWheels = new[] { fl, fr };
        agent.MaxStep = 3000;

        var dr = car.AddComponent<DecisionRequester>();
        dr.DecisionPeriod = 5;
        dr.TakeActionsBetweenDecisions = true;

        var prefab = PrefabUtility.SaveAsPrefabAsset(area, PrefabPath);
        Object.DestroyImmediate(area);

        // ---- Training copies ----
        GameObject firstCar = null;
        for (int i = 0; i < Areas; i++)
        {
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            inst.name = $"RoadArea ({i})";
            inst.transform.position = new Vector3(i * AreaSpacing, 0f, 0f);
            if (i == 0) firstCar = inst.transform.Find("Car").gameObject;
        }

        // ---- Camera, light, sky ----
        var cam = Camera.main;
        if (cam)
        {
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.55f, 0.75f, 0.95f);
            cam.farClipPlane = 1500f;
            cam.transform.position = new Vector3(0f, 6f, -10f);
            var chase = cam.gameObject.AddComponent<RoadChaseCamera>();
            chase.target = firstCar.transform;
        }
        var sun = Object.FindFirstObjectByType<Light>();
        if (sun) sun.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

        EditorSceneManager.SaveScene(scene, ScenePath);
        AssetDatabase.SaveAssets();
        Debug.Log($"[InfiniteRoad] Created {ScenePath} with {Areas} areas. " +
                  "Test drive: select RoadArea (0)/Car, set Behavior Type to Heuristic Only and press Play.");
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

    /// <summary>A pivot (turns for steering) with a sideways cylinder under it.</summary>
    static Transform Wheel(string name, Transform parent, Vector3 pos, Material mat)
    {
        var pivot = new GameObject(name).transform;
        pivot.SetParent(parent, false);
        pivot.localPosition = pos;

        var tyre = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        tyre.name = "Tyre";
        Object.DestroyImmediate(tyre.GetComponent<Collider>());
        tyre.transform.SetParent(pivot, false);
        tyre.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
        tyre.transform.localScale = new Vector3(0.7f, 0.15f, 0.7f);
        tyre.GetComponent<MeshRenderer>().sharedMaterial = mat;
        return pivot;
    }

    static Material MakeMaterial(string name, Color color, Texture2D tex = null)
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
        if (tex)
        {
            mat.mainTexture = tex;
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
        }
        if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.2f);
        if (mat.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", 0.2f);
        EditorUtility.SetDirty(mat);
        return mat;
    }

    /// <summary>Asphalt with white edge lines and a dashed yellow centre line. One tile = 8 m of road.</summary>
    static Texture2D RoadTexture()
    {
        string path = $"{MatDir}/RoadTexture.asset";
        var old = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        if (old) AssetDatabase.DeleteAsset(path);

        const int w = 128, h = 128;
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, true) { name = "RoadTexture" };
        var asphalt = new Color(0.22f, 0.22f, 0.24f);
        var white = new Color(0.92f, 0.92f, 0.92f);
        var yellow = new Color(0.95f, 0.78f, 0.15f);
        for (int y = 0; y < h; y++)
        {
            float v = y / (float)h;
            for (int x = 0; x < w; x++)
            {
                float u = (x + 0.5f) / w;
                float noise = (Mathf.PerlinNoise(x * 0.35f, y * 0.35f) - 0.5f) * 0.05f;
                Color c = asphalt + new Color(noise, noise, noise);
                if ((u > 0.035f && u < 0.06f) || (u > 0.94f && u < 0.965f)) c = white;
                else if (Mathf.Abs(u - 0.5f) < 0.012f && v < 0.375f) c = yellow; // 3 m dash, 5 m gap
                tex.SetPixel(x, y, c);
            }
        }
        tex.wrapMode = TextureWrapMode.Repeat;
        tex.filterMode = FilterMode.Trilinear;
        tex.anisoLevel = 8;
        tex.Apply(true);
        AssetDatabase.CreateAsset(tex, path);
        return tex;
    }
}
