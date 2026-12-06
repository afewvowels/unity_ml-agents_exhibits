using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Policies;

/// <summary>
/// Menu: Exhibits > Create Scene > Biplane
/// Builds Assets/Scenes/Biplane.unity from scratch: materials, a primitive biplane, the BiplaneArea
/// prefab (ring course + agent with Behavior Parameters and Decision Requester), 16 copies for
/// training, a big grass field and a hazy sky. Running it again overwrites the scene, prefab and materials.
///
/// All 16 areas share the same sky: nothing collides, so they can't affect each other. For a test
/// flight, untick areas 1-15 so only one set of rings shows.
/// </summary>
public static class BiplaneSetup
{
    const string Dir = "Assets/Exhibits/Biplane";
    const string MatDir = Dir + "/Materials";
    const string ScenePath = "Assets/Scenes/Biplane.unity";
    const string PrefabPath = Dir + "/BiplaneArea.prefab";
    const int Areas = 16;
    static readonly Color Sky = new Color(0.62f, 0.78f, 0.95f);

    [MenuItem("Exhibits/Create Scene/Biplane")]
    static void Create()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        Directory.CreateDirectory(MatDir);
        Directory.CreateDirectory("Assets/Scenes");

        Material body = MakeMaterial("PlaneBody", new Color(0.78f, 0.12f, 0.1f));
        Material wing = MakeMaterial("PlaneWing", new Color(0.93f, 0.88f, 0.74f));
        Material dark = MakeMaterial("PlaneDark", new Color(0.12f, 0.1f, 0.09f));
        Material ringNow = MakeMaterial("RingCurrent", new Color(1f, 0.78f, 0.15f), new Color(1f, 0.7f, 0.1f) * 0.8f);
        Material ringNext = MakeMaterial("RingUpcoming", new Color(0.95f, 0.95f, 0.98f), new Color(0.6f, 0.65f, 0.75f) * 0.25f);
        Material grass = MakeMaterial("Grass", new Color(0.33f, 0.55f, 0.24f));

        var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);

        // ---- One area ----
        var area = new GameObject("BiplaneArea");

        var courseGo = new GameObject("Course");
        courseGo.transform.SetParent(area.transform, false);
        var course = courseGo.AddComponent<RingCourse>();
        course.currentRingMaterial = ringNow;
        course.upcomingRingMaterial = ringNext;

        var plane = new GameObject("Biplane");
        plane.transform.SetParent(area.transform, false);
        Transform prop = BuildBiplane(plane.transform, body, wing, dark);

        var bp = plane.GetComponent<BehaviorParameters>();
        if (!bp) bp = plane.AddComponent<BehaviorParameters>();
        bp.BehaviorName = "Biplane";
        bp.BrainParameters.VectorObservationSize = BiplaneAgent.ObsSize;
        bp.BrainParameters.NumStackedVectorObservations = 1;
        bp.BrainParameters.ActionSpec = ActionSpec.MakeContinuous(3);

        var agent = plane.AddComponent<BiplaneAgent>();
        agent.course = course;
        agent.propeller = prop;
        agent.MaxStep = 3000;

        var dr = plane.AddComponent<DecisionRequester>();
        dr.DecisionPeriod = 5;
        dr.TakeActionsBetweenDecisions = true;

        var prefab = PrefabUtility.SaveAsPrefabAsset(area, PrefabPath);
        Object.DestroyImmediate(area);

        // ---- Training copies (same sky; they never interact) ----
        GameObject firstPlane = null;
        for (int i = 0; i < Areas; i++)
        {
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            inst.name = $"BiplaneArea ({i})";
            if (i == 0) firstPlane = inst.transform.Find("Biplane").gameObject;
        }

        // ---- Ground: a 6 km field. A minute of flying covers up to ~2 km. ----
        var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
        ground.name = "Ground";
        Object.DestroyImmediate(ground.GetComponent<Collider>());
        ground.transform.localScale = new Vector3(600f, 1f, 600f);
        ground.GetComponent<MeshRenderer>().sharedMaterial = grass;

        // ---- Camera, light, sky ----
        var cam = Camera.main;
        if (cam)
        {
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Sky;
            cam.farClipPlane = 4000f;
            cam.transform.position = new Vector3(0f, 104f, -14f);
            var chase = cam.gameObject.AddComponent<BiplaneChaseCamera>();
            chase.target = firstPlane.transform;
        }
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.Linear;
        RenderSettings.fogColor = Sky;
        RenderSettings.fogStartDistance = 250f;
        RenderSettings.fogEndDistance = 2500f;
        var sun = Object.FindFirstObjectByType<Light>();
        if (sun) sun.transform.rotation = Quaternion.Euler(45f, -35f, 0f);

        EditorSceneManager.SaveScene(scene, ScenePath);
        AssetDatabase.SaveAssets();
        Debug.Log($"[Biplane] Created {ScenePath} with {Areas} areas. Test flight: untick BiplaneArea (1)-(15), " +
                  "select BiplaneArea (0)/Biplane, set Behavior Type to Heuristic Only (tick Autopilot to watch it fly) and press Play.");
    }

    /// <summary>A primitive biplane, pivot at the centre, nose +Z, about 7.5 m long with an 8 m span. Returns the propeller.</summary>
    static Transform BuildBiplane(Transform root, Material body, Material wing, Material dark)
    {
        Box("Fuselage", root, new Vector3(0f, 0f, 0f), new Vector3(0.9f, 0.95f, 4.6f), body);
        Box("Cowl", root, new Vector3(0f, 0f, 2.5f), new Vector3(1.05f, 1.05f, 0.5f), dark);
        Box("Cockpit", root, new Vector3(0f, 0.55f, -0.3f), new Vector3(0.6f, 0.2f, 0.9f), dark);
        Box("UpperWing", root, new Vector3(0f, 1.2f, 0.7f), new Vector3(8f, 0.12f, 1.35f), wing);
        Box("LowerWing", root, new Vector3(0f, -0.42f, 0.55f), new Vector3(7.2f, 0.12f, 1.25f), wing);
        foreach (float x in new[] { -2.7f, 2.7f })
            foreach (float z in new[] { 0.25f, 1.05f })
                Box("Strut", root, new Vector3(x, 0.39f, z), new Vector3(0.07f, 1.5f, 0.07f), dark);
        Box("Tailplane", root, new Vector3(0f, 0.1f, -2.25f), new Vector3(2.8f, 0.1f, 0.9f), wing);
        Box("Fin", root, new Vector3(0f, 0.7f, -2.3f), new Vector3(0.1f, 1.1f, 0.85f), body);
        foreach (float x in new[] { -0.7f, 0.7f })
        {
            Box("Gear", root, new Vector3(x * 0.8f, -0.85f, 1.1f), new Vector3(0.06f, 0.8f, 0.06f), dark);
            var w = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            w.name = "Wheel";
            Object.DestroyImmediate(w.GetComponent<Collider>());
            w.transform.SetParent(root, false);
            w.transform.localPosition = new Vector3(x, -1.25f, 1.1f);
            w.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
            w.transform.localScale = new Vector3(0.55f, 0.08f, 0.55f);
            w.GetComponent<MeshRenderer>().sharedMaterial = dark;
        }

        var prop = new GameObject("Propeller").transform;
        prop.SetParent(root, false);
        prop.localPosition = new Vector3(0f, 0f, 2.8f);
        Box("Blade", prop, Vector3.zero, new Vector3(0.18f, 2.5f, 0.05f), dark);
        Box("Hub", prop, new Vector3(0f, 0f, 0.05f), new Vector3(0.3f, 0.3f, 0.2f), body);
        return prop;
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
