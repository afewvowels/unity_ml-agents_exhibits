using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Policies;

/// <summary>
/// Menu: Exhibits > Create Scene > Walker
/// Builds Assets/Scenes/Walker.unity from scratch: materials, a floor grid texture, the capsule mannequin
/// (14 rigidbodies, 13 ConfigurableJoints), the WalkerArea prefab (floor, target, walker with Behavior
/// Parameters and Decision Requester), 16 copies in a 4 x 4 grid, the chase camera and the exhibit
/// controller. Running it again overwrites the scene, prefab and materials.
///
/// The mannequin is about 1.75 m tall and 69 kg, facing +Z, feet on the floor at y = 0.
/// Joint limits (degrees; X = bend, Y = twist, Z = sideways swing; a locked axis isn't driven):
///   spine, chest  X −20..30, Y ±20, Z ±20     head      X −30..30, Y ±40
///   thigh         X −30..90, Z ±30             shin      X −130..0
///   foot          X −40..40, Z ±20             upper arm X −60..150, Z ±80
///   forearm       X 0..140
/// PhysX joint angles run opposite to a transform's Euler angles on the X axis, so with these limits a
/// positive X swings a leg or arm forward and the knee bends back. Check with the Flail heuristic: the
/// knees should only ever fold backward and the elbows forward. If they're the wrong way round, flip the
/// signs of the X limits here (low ↔ −high) and rebuild.
/// </summary>
public static class WalkerSetup
{
    const string Dir = "Assets/Exhibits/Walker";
    const string MatDir = Dir + "/Materials";
    const string ScenePath = "Assets/Scenes/Walker.unity";
    const string PrefabPath = Dir + "/WalkerArea.prefab";
    const int Grid = 4;
    const float Spacing = 50f;
    const float FloorSize = 44f;
    const float Lift = 0.01f; // start a centimetre off the floor
    static readonly Color Wall = new Color(0.965f, 0.957f, 0.937f);

    [MenuItem("Exhibits/Create Scene/Walker")]
    static void Create()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        Directory.CreateDirectory(MatDir);
        Directory.CreateDirectory("Assets/Scenes");

        Material plaster = MakeMaterial("Plaster", new Color(0.93f, 0.90f, 0.83f));
        Material ink = MakeMaterial("Ink", new Color(0.16f, 0.16f, 0.15f));
        Material red = MakeMaterial("TargetRed", new Color(0.84f, 0.22f, 0.16f), new Color(0.84f, 0.22f, 0.16f) * 0.4f);
        Material floorMat = MakeMaterial("Floor", Color.white);
        floorMat.mainTexture = GridTexture();
        floorMat.mainTextureScale = new Vector2(FloorSize / 2f, FloorSize / 2f); // 2 m squares
        EditorUtility.SetDirty(floorMat);

        var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);

        // ---- One area ----
        var area = new GameObject("WalkerArea");

        var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
        floor.name = "Floor";
        floor.transform.SetParent(area.transform, false);
        floor.transform.localPosition = new Vector3(0f, -0.5f, 0f);
        floor.transform.localScale = new Vector3(FloorSize, 1f, FloorSize);
        floor.GetComponent<MeshRenderer>().sharedMaterial = floorMat;

        var target = new GameObject("Target");
        target.transform.SetParent(area.transform, false);
        target.transform.localPosition = new Vector3(0f, 0f, 8f);
        Visual(PrimitiveType.Cylinder, "Dot", target.transform, new Vector3(0f, 0.01f, 0f), new Vector3(0.7f, 0.01f, 0.7f), red);
        Visual(PrimitiveType.Cylinder, "Pole", target.transform, new Vector3(0f, 0.6f, 0f), new Vector3(0.04f, 0.6f, 0.04f), ink);
        Visual(PrimitiveType.Sphere, "Top", target.transform, new Vector3(0f, 1.25f, 0f), new Vector3(0.16f, 0.16f, 0.16f), red);

        var walker = new GameObject("Walker");
        walker.transform.SetParent(area.transform, false);
        var bp = walker.AddComponent<BehaviorParameters>();
        bp.BehaviorName = "Walker";
        bp.BrainParameters.VectorObservationSize = WalkerAgent.ObsSize;
        bp.BrainParameters.NumStackedVectorObservations = 1;
        bp.BrainParameters.ActionSpec = ActionSpec.MakeContinuous(WalkerAgent.ActionSize);
        var agent = walker.AddComponent<WalkerAgent>();
        agent.MaxStep = 3000;
        agent.target = target.transform;
        agent.ground = floor.GetComponent<Collider>();
        BuildBody(walker.transform, agent, plaster, ink);
        var dr = walker.AddComponent<DecisionRequester>();
        dr.DecisionPeriod = 5;
        dr.TakeActionsBetweenDecisions = true;

        var prefab = PrefabUtility.SaveAsPrefabAsset(area, PrefabPath);
        Object.DestroyImmediate(area);

        // ---- Training copies, far enough apart that they never meet ----
        WalkerAgent first = null;
        for (int i = 0; i < Grid * Grid; i++)
        {
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            inst.name = $"WalkerArea ({i})";
            inst.transform.position = new Vector3((i % Grid) * Spacing, 0f, (i / Grid) * Spacing);
            if (i == 0) first = inst.GetComponentInChildren<WalkerAgent>();
        }

        // ---- Camera, exhibit, light ----
        var cam = Camera.main;
        if (cam)
        {
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Wall;
            cam.farClipPlane = 300f;
            cam.transform.position = new Vector3(3f, 2.5f, -5f);
            cam.transform.LookAt(new Vector3(0f, 1f, 0f));
            var follow = cam.gameObject.AddComponent<WalkerCamera>();
            follow.agent = first;
        }
        var exhibit = new GameObject("WalkerExhibit").AddComponent<WalkerExhibit>();
        exhibit.cam = cam ? cam.GetComponent<WalkerCamera>() : null;
        // The brain to show, if one has been copied in (training doesn't use it: the trainer drives the agents).
        exhibit.model = AssetDatabase.LoadAssetAtPath<Unity.InferenceEngine.ModelAsset>(Dir + "/Models/Walker.onnx");

        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.Linear;
        RenderSettings.fogColor = Wall;
        RenderSettings.fogStartDistance = 15f;
        RenderSettings.fogEndDistance = 40f;
        var sun = Object.FindFirstObjectByType<Light>();
        if (sun) sun.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

        EditorSceneManager.SaveScene(scene, ScenePath);
        AssetDatabase.SaveAssets();
        Debug.Log($"[Walker] Created {ScenePath} with {Grid * Grid} areas. To check the body: select WalkerArea (0)/Walker, " +
                  "set Behavior Type to Heuristic Only, pick Heuristic Mode Stand (should stand stiffly, then topple slowly) " +
                  "or Flail (knees bend back only, elbows forward only), and press Play.");
    }

    // ---------- The mannequin ----------

    static void BuildBody(Transform root, WalkerAgent a, Material plaster, Material ink)
    {
        var hips = Part("Hips", root, new Vector3(0f, 1.00f, 0f), 12f);
        Box(hips, new Vector3(0.32f, 0.18f, 0.20f), plaster);

        var spine = Part("Spine", root, new Vector3(0f, 1.17f, 0f), 8f);
        Box(spine, new Vector3(0.30f, 0.16f, 0.18f), plaster);
        Joint(spine, hips, new Vector3(0f, 1.09f, 0f), -20f, 30f, 20f, 20f);

        var chest = Part("Chest", root, new Vector3(0f, 1.39f, 0f), 10f);
        Box(chest, new Vector3(0.36f, 0.26f, 0.22f), plaster);
        Joint(chest, spine, new Vector3(0f, 1.26f, 0f), -20f, 30f, 20f, 20f);

        var head = Part("Head", root, new Vector3(0f, 1.66f, 0f), 5f);
        Sphere(head, 0.11f, plaster);
        // A nose, so you can tell which way it's looking (no collider)
        Visual(PrimitiveType.Cube, "Nose", head.transform, new Vector3(0f, 0f, 0.11f), new Vector3(0.04f, 0.04f, 0.05f), ink);
        Joint(head, chest, new Vector3(0f, 1.53f, 0f), -30f, 30f, 40f, 0f);

        WalkerBodyPart thighL = null, shinL = null, footL = null, thighR = null, shinR = null, footR = null;
        foreach (int side in new[] { -1, 1 })
        {
            float x = 0.10f * side;
            string s = side < 0 ? "L" : "R";
            var thigh = Part("Thigh" + s, root, new Vector3(x, 0.73f, 0f), 8f);
            Capsule(thigh, 0.075f, 0.46f, plaster);
            Joint(thigh, hips, new Vector3(x, 0.95f, 0f), -30f, 90f, 0f, 30f);

            var shin = Part("Shin" + s, root, new Vector3(x, 0.29f, 0f), 4f);
            Capsule(shin, 0.06f, 0.44f, plaster);
            Joint(shin, thigh, new Vector3(x, 0.51f, 0f), -130f, 0f, 0f, 0f);

            var foot = Part("Foot" + s, root, new Vector3(x, 0.03f, 0.05f), 1.2f);
            Box(foot, new Vector3(0.10f, 0.06f, 0.24f), ink);
            Joint(foot, shin, new Vector3(x, 0.07f, 0f), -40f, 40f, 0f, 20f);
            foot.mayTouchGround = true;

            if (side < 0) { thighL = thigh; shinL = shin; footL = foot; }
            else { thighR = thigh; shinR = shin; footR = foot; }
        }

        WalkerBodyPart upperL = null, foreL = null, upperR = null, foreR = null;
        foreach (int side in new[] { -1, 1 })
        {
            float x = 0.25f * side;
            string s = side < 0 ? "L" : "R";
            var upper = Part("UpperArm" + s, root, new Vector3(x, 1.36f, 0f), 2.5f);
            Capsule(upper, 0.05f, 0.30f, plaster);
            Joint(upper, chest, new Vector3(x, 1.49f, 0f), -60f, 150f, 0f, 80f);

            var fore = Part("Forearm" + s, root, new Vector3(x, 1.07f, 0f), 1.5f);
            Capsule(fore, 0.045f, 0.28f, plaster);
            // The hand: a collider on the forearm (it has no joint of its own)
            var hand = new GameObject("Hand");
            hand.transform.SetParent(fore.transform, false);
            hand.transform.localPosition = new Vector3(0f, -0.19f, 0f);
            hand.AddComponent<SphereCollider>().radius = 0.05f;
            Visual(PrimitiveType.Sphere, "HandMesh", hand.transform, Vector3.zero, Vector3.one * 0.1f, ink);
            Joint(fore, upper, new Vector3(x, 1.21f, 0f), 0f, 140f, 0f, 0f);

            if (side < 0) { upperL = upper; foreL = fore; }
            else { upperR = upper; foreR = fore; }
        }

        a.hips = hips; a.spine = spine; a.chest = chest; a.head = head;
        a.thighL = thighL; a.shinL = shinL; a.footL = footL;
        a.thighR = thighR; a.shinR = shinR; a.footR = footR;
        a.upperArmL = upperL; a.forearmL = foreL; a.upperArmR = upperR; a.forearmR = foreR;
    }

    static WalkerBodyPart Part(string name, Transform root, Vector3 pos, float mass)
    {
        var go = new GameObject(name);
        go.transform.SetParent(root, false);
        go.transform.localPosition = pos + Vector3.up * Lift;
        var rb = go.AddComponent<Rigidbody>();
        rb.mass = mass;
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        var part = go.AddComponent<WalkerBodyPart>();
        part.rb = rb;
        return part;
    }

    /// <summary>
    /// Hangs child from parent at a world point. X = bend (low..high), Y = twist (±y), Z = sideways (±z);
    /// a zero range locks that axis.
    /// </summary>
    static void Joint(WalkerBodyPart child, WalkerBodyPart parent, Vector3 anchorWorld, float lowX, float highX, float y, float z)
    {
        anchorWorld += Vector3.up * Lift;
        var j = child.gameObject.AddComponent<ConfigurableJoint>();
        j.connectedBody = parent.GetComponent<Rigidbody>();
        j.autoConfigureConnectedAnchor = false;
        j.axis = Vector3.right;
        j.secondaryAxis = Vector3.up;
        j.anchor = child.transform.InverseTransformPoint(child.transform.parent.TransformPoint(anchorWorld));
        j.connectedAnchor = parent.transform.InverseTransformPoint(parent.transform.parent.TransformPoint(anchorWorld));
        j.xMotion = j.yMotion = j.zMotion = ConfigurableJointMotion.Locked;
        j.angularXMotion = highX > lowX ? ConfigurableJointMotion.Limited : ConfigurableJointMotion.Locked;
        j.angularYMotion = y > 0f ? ConfigurableJointMotion.Limited : ConfigurableJointMotion.Locked;
        j.angularZMotion = z > 0f ? ConfigurableJointMotion.Limited : ConfigurableJointMotion.Locked;
        j.lowAngularXLimit = new SoftJointLimit { limit = lowX };
        j.highAngularXLimit = new SoftJointLimit { limit = highX };
        j.angularYLimit = new SoftJointLimit { limit = y };
        j.angularZLimit = new SoftJointLimit { limit = z };
        j.rotationDriveMode = RotationDriveMode.Slerp;
        j.enableCollision = false;
        child.parent = parent;
        child.joint = j;
    }

    // ---------- Colliders with their meshes ----------

    static void Box(WalkerBodyPart p, Vector3 size, Material mat)
    {
        p.gameObject.AddComponent<BoxCollider>().size = size;
        Visual(PrimitiveType.Cube, "Mesh", p.transform, Vector3.zero, size, mat);
    }

    static void Sphere(WalkerBodyPart p, float radius, Material mat)
    {
        p.gameObject.AddComponent<SphereCollider>().radius = radius;
        Visual(PrimitiveType.Sphere, "Mesh", p.transform, Vector3.zero, Vector3.one * radius * 2f, mat);
    }

    static void Capsule(WalkerBodyPart p, float radius, float height, Material mat)
    {
        var c = p.gameObject.AddComponent<CapsuleCollider>();
        c.radius = radius;
        c.height = height;
        c.direction = 1; // along Y
        // Unity's capsule mesh is 1 wide and 2 tall
        Visual(PrimitiveType.Capsule, "Mesh", p.transform, Vector3.zero, new Vector3(radius * 2f, height / 2f, radius * 2f), mat);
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

    // ---------- Assets ----------

    /// <summary>A pale floor tile with an ink line on two edges, so a 2 m grid shows how far it's walked.</summary>
    static Texture2D GridTexture()
    {
        string path = MatDir + "/FloorGrid.png";
        if (!File.Exists(path))
        {
            const int n = 128;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false);
            var fill = new Color(0.90f, 0.885f, 0.85f);
            var line = new Color(0.72f, 0.70f, 0.66f);
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                    tex.SetPixel(x, y, x < 2 || y < 2 ? line : fill);
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(path);
            var imp = (TextureImporter)AssetImporter.GetAtPath(path);
            imp.wrapMode = TextureWrapMode.Repeat;
            imp.anisoLevel = 8;
            imp.SaveAndReimport();
        }
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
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
        if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.2f);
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
