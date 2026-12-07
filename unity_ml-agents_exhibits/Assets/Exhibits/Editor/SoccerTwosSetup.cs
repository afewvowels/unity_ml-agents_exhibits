using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Policies;

/// <summary>
/// Menu: Exhibits > Create Scene > Soccer Twos
/// Builds Assets/Scenes/SoccerTwos.unity from scratch: materials, the SoccerField prefab (striped pitch,
/// lines, walls with bevelled corners, two goals, the ball and two blue and two purple players with
/// Behavior Parameters, Team Ids and Decision Requesters), 16 pitches in a 4 x 4 grid for training, and
/// a camera with a scoreboard (Space hops between pitches). Running it again overwrites the scene,
/// prefab and materials.
/// </summary>
public static class SoccerTwosSetup
{
    const string Dir = "Assets/Exhibits/SoccerTwos";
    const string MatDir = Dir + "/Materials";
    const string ScenePath = "Assets/Scenes/SoccerTwos.unity";
    const string PrefabPath = Dir + "/SoccerField.prefab";
    const int Fields = 16;
    const float GlassH = 3f;
    static readonly Vector2 Spacing = new Vector2(44f, 30f);
    static readonly Color Sky = new Color(0.12f, 0.15f, 0.2f);
    static readonly Color BlueCol = new Color(0.16f, 0.45f, 0.95f);
    static readonly Color PurpleCol = new Color(0.6f, 0.25f, 0.85f);

    [MenuItem("Exhibits/Create Scene/Soccer Twos")]
    static void Create()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        Directory.CreateDirectory(MatDir);
        Directory.CreateDirectory("Assets/Scenes");

        Material grass = MakeMaterial("Grass", new Color(0.29f, 0.6f, 0.27f), smooth: 0.05f);
        Material grassDark = MakeMaterial("GrassDark", new Color(0.25f, 0.53f, 0.24f), smooth: 0.05f);
        Material line = MakeMaterial("Line", new Color(0.95f, 0.97f, 0.95f), smooth: 0.1f);
        Material wall = MakeMaterial("Wall", new Color(0.82f, 0.84f, 0.88f), smooth: 0.3f);
        Material blue = MakeMaterial("Blue", BlueCol, smooth: 0.4f);
        Material purple = MakeMaterial("Purple", PurpleCol, smooth: 0.4f);
        Material blueGoal = MakeMaterial("BlueGoal", BlueCol * 0.8f, smooth: 0.3f);
        Material purpleGoal = MakeMaterial("PurpleGoal", PurpleCol * 0.8f, smooth: 0.3f);
        Material eye = MakeMaterial("Eye", new Color(0.06f, 0.06f, 0.08f), smooth: 0.8f);
        Material ballMat = MakeMaterial("Ball", Color.white, smooth: 0.5f);
        Material patch = MakeMaterial("BallPatch", new Color(0.1f, 0.1f, 0.12f), smooth: 0.5f);
        Material glass = MakeGlass("Glass", new Color(0.75f, 0.9f, 1f, 0.12f));
        Material shadowMat = MakeMaterial("BallShadow", new Color(0.12f, 0.25f, 0.12f), smooth: 0f);

        var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);

        // ---- One field ----
        var fieldGo = new GameObject("SoccerField");
        var field = fieldGo.AddComponent<SoccerField>();
        var t = fieldGo.transform;

        // Grass in stripes across the pitch, plus a skirt under the goals and walls
        float L = SoccerWorld.HalfL, W = SoccerWorld.HalfW;
        int stripes = 8;
        float sw = 2f * L / stripes;
        for (int i = 0; i < stripes; i++)
            Flat($"Stripe{i}", t, new Vector3(-L + sw * (i + 0.5f), 0f, 0f), new Vector2(sw, 2f * W), i % 2 == 0 ? grass : grassDark, 0f);
        Flat("Skirt", t, Vector3.zero, new Vector2(2f * (L + SoccerWorld.GoalDepth) + 3f, 2f * W + 3f), grassDark, -0.01f);

        // Lines
        var lines = new GameObject("Lines").transform;
        lines.SetParent(t, false);
        float lw = 0.12f;
        Flat("Halfway", lines, Vector3.zero, new Vector2(lw, 2f * W), line, 0.005f);
        Flat("SpotC", lines, Vector3.zero, new Vector2(0.35f, 0.35f), line, 0.006f);
        Ring("CentreCircle", lines, Vector3.zero, 3f, lw, line);
        for (int s = -1; s <= 1; s += 2)
        {
            float x = s * L;
            Flat($"GoalLine{s}", lines, new Vector3(x - s * lw / 2f, 0f, 0f), new Vector2(lw, 2f * W), line, 0.005f);
            // penalty box: 5 deep, 12 wide
            Flat($"BoxFront{s}", lines, new Vector3(x - s * 5f, 0f, 0f), new Vector2(lw, 12f), line, 0.005f);
            Flat($"BoxTop{s}", lines, new Vector3(x - s * 2.5f, 0f, 6f), new Vector2(5f, lw), line, 0.005f);
            Flat($"BoxBot{s}", lines, new Vector3(x - s * 2.5f, 0f, -6f), new Vector2(5f, lw), line, 0.005f);
            Flat($"Spot{s}", lines, new Vector3(x - s * 3.5f, 0f, 0f), new Vector2(0.3f, 0.3f), line, 0.006f);
        }
        for (int s = -1; s <= 1; s += 2)
            Flat($"Touch{s}", lines, new Vector3(0f, 0f, s * (W - lw / 2f)), new Vector2(2f * L, lw), line, 0.005f);

        // Walls from the world's own segments, so what you see is what the agents hit.
        var walls = new GameObject("Walls").transform;
        walls.SetParent(t, false);
        float thick = 0.3f, height = 1f;
        Renderer goalBack0 = null, goalBack1 = null;
        foreach (var sgm in SoccerWorld.Walls)
        {
            var a = new Vector3(sgm.ax, 0f, sgm.ay);
            var b = new Vector3(sgm.bx, 0f, sgm.by);
            Vector3 dir = b - a;
            Vector3 mid = (a + b) / 2f;
            Vector3 n = Vector3.Cross(Vector3.up, dir.normalized);
            if (Vector3.Dot(n, mid) < 0f) n = -n; // outward
            var go = Box(sgm.goal < 0 ? "Wall" : sgm.goal == 0 ? "BlueGoalWall" : "PurpleGoalWall", walls,
                mid + n * thick / 2f + Vector3.up * height / 2f,
                new Vector3(thick, height, dir.magnitude + thick),
                sgm.goal < 0 ? wall : sgm.goal == 0 ? blueGoal : purpleGoal);
            go.transform.localRotation = Quaternion.LookRotation(dir.normalized, Vector3.up);
            // the back of each goal is the one that lights up
            // glass boards up to 3 m on the pitch walls: the world holds a lofted ball at any height
            if (sgm.goal < 0)
            {
                var g = Box("Glass", walls, mid + n * thick / 2f + Vector3.up * (height + GlassH) / 2f,
                    new Vector3(0.04f, GlassH - height, dir.magnitude + thick), glass);
                g.transform.localRotation = go.transform.localRotation;
                g.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
            }
            if (sgm.goal == 0 && Mathf.Abs(sgm.ax - sgm.bx) < 0.01f) goalBack0 = go.GetComponent<Renderer>();
            if (sgm.goal == 1 && Mathf.Abs(sgm.ax - sgm.bx) < 0.01f) goalBack1 = go.GetComponent<Renderer>();
        }
        // posts and crossbars
        for (int s = -1; s <= 1; s += 2)
        {
            Material m = s < 0 ? blueGoal : purpleGoal;
            for (int p = -1; p <= 1; p += 2)
            {
                Cyl($"Post{s}{p}", walls, new Vector3(s * L, SoccerWorld.Crossbar / 2f, p * SoccerWorld.GoalHalf), new Vector3(0.25f, SoccerWorld.Crossbar / 2f, 0.25f), line);
            }
            // glass above the bar: a ball too high for the mouth bounces back off it
            Box($"GlassAboveBar{s}", walls, new Vector3(s * L, (SoccerWorld.Crossbar + GlassH) / 2f, 0f),
                new Vector3(0.04f, GlassH - SoccerWorld.Crossbar, 2f * SoccerWorld.GoalHalf), glass)
                .GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
            Box($"Crossbar{s}", walls, new Vector3(s * L, SoccerWorld.Crossbar, 0f), new Vector3(0.2f, 0.2f, 2f * SoccerWorld.GoalHalf + 0.25f), line);
            Box($"Roof{s}", walls, new Vector3(s * (L + SoccerWorld.GoalDepth / 2f), SoccerWorld.Crossbar, 0f), new Vector3(SoccerWorld.GoalDepth, 0.05f, 2f * SoccerWorld.GoalHalf), m)
                .GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
        }
        field.goalLights = new[] { goalBack0, goalBack1 };

        // Ball
        var ballGo = new GameObject("Ball");
        ballGo.transform.SetParent(t, false);
        var sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        sphere.name = "Sphere";
        Object.DestroyImmediate(sphere.GetComponent<Collider>());
        sphere.transform.SetParent(ballGo.transform, false);
        sphere.transform.localScale = Vector3.one * (2f * SoccerWorld.BallR);
        sphere.GetComponent<MeshRenderer>().sharedMaterial = ballMat;
        // dark patches so you can see it roll
        Vector3[] patches = { Vector3.up, Vector3.down, Vector3.left, Vector3.right, Vector3.forward, Vector3.back };
        for (int i = 0; i < patches.Length; i++)
        {
            var pg = Box($"Patch{i}", ballGo.transform, patches[i] * (SoccerWorld.BallR * 0.86f), Vector3.one * 0.3f, patch);
            pg.transform.localRotation = Quaternion.LookRotation(patches[i] + new Vector3(0.01f, 0.02f, 0.03f));
            pg.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
        }
        field.ball = ballGo.transform;
        var shadow = Cyl("BallShadow", t, new Vector3(0f, 0.012f, 0f), new Vector3(0.9f, 0.001f, 0.9f), shadowMat);
        shadow.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
        field.ballShadow = shadow.transform;

        // Players
        string[] names = { "Blue A", "Blue B", "Purple A", "Purple B" };
        for (int i = 0; i < 4; i++)
        {
            int team = i < 2 ? 0 : 1;
            var go = new GameObject(names[i]);
            go.transform.SetParent(t, false);
            Material body = team == 0 ? blue : purple;
            Box("Body", go.transform, new Vector3(0f, 0.45f, 0f), new Vector3(0.88f, 0.88f, 0.88f), body);
            Box("EyeL", go.transform, new Vector3(-0.18f, 0.62f, 0.44f), new Vector3(0.14f, 0.2f, 0.04f), eye);
            Box("EyeR", go.transform, new Vector3(0.18f, 0.62f, 0.44f), new Vector3(0.14f, 0.2f, 0.04f), eye);
            Box("Boot", go.transform, new Vector3(0f, 0.1f, 0.42f), new Vector3(0.7f, 0.2f, 0.12f), eye);

            var bp = go.AddComponent<BehaviorParameters>();
            bp.BehaviorName = "SoccerTwos";
            bp.TeamId = team;
            bp.BrainParameters.VectorObservationSize = SoccerWorld.ObsSize;
            bp.BrainParameters.NumStackedVectorObservations = 3;
            bp.BrainParameters.ActionSpec = ActionSpec.MakeDiscrete(3, 3, 3, 2);

            var agent = go.AddComponent<SoccerTwosAgent>();
            agent.field = field;
            agent.index = i;
            agent.MaxStep = 0;

            var dr = go.AddComponent<DecisionRequester>();
            dr.DecisionPeriod = 5;
            dr.TakeActionsBetweenDecisions = true;

            field.agents[i] = agent;
        }

        var prefab = PrefabUtility.SaveAsPrefabAsset(fieldGo, PrefabPath);
        Object.DestroyImmediate(fieldGo);

        // ---- Training copies in a 4 x 4 grid ----
        SoccerField first = null;
        for (int i = 0; i < Fields; i++)
        {
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            inst.name = $"SoccerField ({i})";
            inst.transform.position = new Vector3((i % 4) * Spacing.x, 0f, (i / 4) * Spacing.y);
            if (i == 0) first = inst.GetComponent<SoccerField>();
        }

        // ---- Camera, light ----
        var cam = Camera.main;
        if (cam)
        {
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Sky;
            cam.fieldOfView = 50f;
            cam.transform.SetPositionAndRotation(new Vector3(0f, 24f, -18f), Quaternion.Euler(52f, 0f, 0f));
            var sc = cam.gameObject.AddComponent<SoccerCamera>();
            sc.target = first;
        }
        var sun = Object.FindFirstObjectByType<Light>();
        if (sun)
        {
            sun.transform.rotation = Quaternion.Euler(55f, -35f, 0f);
            sun.shadows = LightShadows.Soft;
        }

        EditorSceneManager.SaveScene(scene, ScenePath);
        AssetDatabase.SaveAssets();
        Debug.Log($"[SoccerTwos] Created {ScenePath} with {Fields} pitches. Press Play to watch the scripted players. " +
                  "To play yourself: select SoccerField (0)/Blue A and tick Keyboard (W/S, Q/E, A/D, hold Shift to chip). Space hops the camera between pitches.");
    }

    static GameObject Flat(string name, Transform parent, Vector3 pos, Vector2 size, Material mat, float y)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
        go.name = name;
        Object.DestroyImmediate(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        go.transform.localPosition = pos + Vector3.up * y;
        go.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        go.transform.localScale = new Vector3(size.x, size.y, 1f);
        var r = go.GetComponent<MeshRenderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = ShadowCastingMode.Off;
        return go;
    }

    static void Ring(string name, Transform parent, Vector3 centre, float radius, float width, Material mat)
    {
        var ring = new GameObject(name).transform;
        ring.SetParent(parent, false);
        int n = 40;
        float seg = 2f * Mathf.PI * radius / n * 1.05f;
        for (int i = 0; i < n; i++)
        {
            float a = i * 2f * Mathf.PI / n;
            var p = centre + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * radius;
            var go = Flat($"Seg{i}", ring, p, new Vector2(width, seg), mat, 0.005f);
            go.transform.localRotation = Quaternion.Euler(90f, -a * Mathf.Rad2Deg, 0f);
        }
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

    static GameObject Cyl(string name, Transform parent, Vector3 pos, Vector3 scale, Material mat)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        go.name = name;
        Object.DestroyImmediate(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        go.transform.localPosition = pos;
        go.transform.localScale = scale;
        go.GetComponent<MeshRenderer>().sharedMaterial = mat;
        return go;
    }

    static Material MakeGlass(string name, Color color)
    {
        var mat = MakeMaterial(name, color, smooth: 0.9f);
        mat.color = color; // keep the alpha
        // URP Lit, transparent (alpha blend), no depth write; Standard gets its Fade mode
        if (mat.HasProperty("_Surface"))
        {
            mat.SetFloat("_Surface", 1f);
            mat.SetFloat("_Blend", 0f);
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        }
        else if (mat.HasProperty("_Mode"))
        {
            mat.SetFloat("_Mode", 2f);
            mat.EnableKeyword("_ALPHABLEND_ON");
        }
        mat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
        mat.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
        mat.SetInt("_ZWrite", 0);
        mat.renderQueue = (int)RenderQueue.Transparent;
        EditorUtility.SetDirty(mat);
        return mat;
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
        color.a = 1f;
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
