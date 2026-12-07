using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Policies;

/// <summary>
/// Menu: Exhibits > Create Scene > Cipher
/// Builds Assets/Scenes/Cipher.unity from scratch: materials, the CipherArea prefab (Alice's room, the hallway
/// with Eve and the 4 lamps on a beam over it, Bob's room; a board on each back wall), 16 copies in a 4 x 4
/// grid for training, and a camera on area 0 (Tab hops to the next).
/// Running it again overwrites the scene, prefab and materials.
/// </summary>
public static class CipherSetup
{
    const string Dir = "Assets/Exhibits/Cipher";
    const string MatDir = Dir + "/Materials";
    const string ScenePath = "Assets/Scenes/Cipher.unity";
    const string PrefabPath = Dir + "/CipherArea.prefab";
    const string WiresPath = Dir + "/TwistedPair.asset";
    const int Areas = 16;
    static readonly Vector2 Spacing = new Vector2(18f, 10f);
    static readonly Color Sky = new Color(0.12f, 0.12f, 0.17f);

    const float HallHalfX = 2.5f, RoomWidth = 4.5f, HalfZ = 3f, WallHeight = 2f;
    const float AliceX = -(HallHalfX + RoomWidth * 0.5f), BobX = HallHalfX + RoomWidth * 0.5f;
    const float BoardZ = HalfZ - 0.05f;
    const float TileStep = 0.55f;
    // The line: a twisted pair out of the top of Alice's board, along the top edge of the back wall (over the
    // dividing walls) and down into Bob's board. The lamps sit on it above Eve's board, where they hide nothing.
    const float BoardTop = 1.9f;
    // Chunky and cartoony: each strand is 12 cm across, the pair about 25 cm
    const float WireRadius = 0.06f, PairRadius = 0.066f, TwistPitch = 0.48f;
    const float WireY = WallHeight + 0.2f;
    const float WireZ = HalfZ - 0.15f;     // off the back wall by more than the pair's thickness

    [MenuItem("Exhibits/Create Scene/Cipher")]
    static void Create()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        Directory.CreateDirectory(MatDir);
        Directory.CreateDirectory("Assets/Scenes");

        Material floorAlice = MakeMaterial("FloorAlice", new Color(0.93f, 0.86f, 0.78f), smooth: 0.1f);
        Material floorHall = MakeMaterial("FloorHall", new Color(0.42f, 0.42f, 0.46f), smooth: 0.1f);
        Material floorBob = MakeMaterial("FloorBob", new Color(0.78f, 0.86f, 0.93f), smooth: 0.1f);
        Material wallMat = MakeMaterial("Wall", new Color(0.33f, 0.34f, 0.42f), smooth: 0.2f);
        Material boardMat = MakeMaterial("Board", new Color(0.13f, 0.14f, 0.17f), smooth: 0.3f);
        Material wireA = MakeMaterial("WireCopper", new Color(0.85f, 0.45f, 0.2f), smooth: 0.7f);
        Material wireB = MakeMaterial("WireBlue", new Color(0.2f, 0.32f, 0.75f), smooth: 0.5f);
        Material socketMat = MakeMaterial("Socket", new Color(0.6f, 0.55f, 0.45f), smooth: 0.7f);
        Material aliceMat = MakeMaterial("Alice", new Color(0.98f, 0.62f, 0.78f), smooth: 0.4f);
        Material bobMat = MakeMaterial("Bob", new Color(0.55f, 0.75f, 1f), smooth: 0.4f);
        Material eveMat = MakeMaterial("Eve", new Color(0.42f, 0.28f, 0.55f), smooth: 0.5f);
        Material eyeMat = MakeMaterial("Eye", new Color(0.08f, 0.08f, 0.1f), smooth: 0.8f);
        Material eveEyeMat = MakeMaterial("EveEye", new Color(1f, 0.25f, 0.2f), new Color(1f, 0.15f, 0.1f) * 1.5f);

        Material bitOn = MakeMaterial("BitOn", new Color(0.95f, 0.95f, 0.92f), new Color(0.9f, 0.9f, 0.85f) * 0.6f, 0.5f);
        Material bitOff = MakeMaterial("BitOff", new Color(0.22f, 0.23f, 0.27f), smooth: 0.5f);
        Material keyOn = MakeMaterial("KeyOn", new Color(1f, 0.78f, 0.25f), new Color(1f, 0.7f, 0.15f) * 0.9f, 0.6f);
        Material keyOff = MakeMaterial("KeyOff", new Color(0.35f, 0.28f, 0.12f), smooth: 0.6f);
        Material keyUnused = MakeMaterial("KeyUnused", new Color(0.18f, 0.18f, 0.2f), smooth: 0.2f);
        Material lampOn = MakeMaterial("LampOn", new Color(1f, 0.92f, 0.55f), new Color(1f, 0.85f, 0.35f) * 2.5f, 0.9f);
        Material lampOff = MakeMaterial("LampOff", new Color(0.3f, 0.3f, 0.28f), smooth: 0.9f);
        Material pipIdle = MakeMaterial("PipIdle", new Color(0.3f, 0.3f, 0.33f), smooth: 0.3f);
        Material pipRight = MakeMaterial("PipRight", new Color(0.3f, 0.9f, 0.4f), new Color(0.2f, 0.8f, 0.3f) * 1.2f);
        Material pipWrong = MakeMaterial("PipWrong", new Color(0.95f, 0.3f, 0.3f), new Color(0.9f, 0.2f, 0.2f) * 1.2f);

        var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);

        // ---- One area: Alice's room at -x, the hallway in the middle, Bob's room at +x ----
        var areaGo = new GameObject("CipherArea");
        var area = areaGo.AddComponent<CipherArea>();
        area.bitOn = bitOn; area.bitOff = bitOff;
        area.keyOn = keyOn; area.keyOff = keyOff; area.keyUnused = keyUnused;
        area.lampOn = lampOn; area.lampOff = lampOff;
        area.pipIdle = pipIdle; area.pipRight = pipRight; area.pipWrong = pipWrong;
        var t = areaGo.transform;

        Floor("FloorAlice", t, new Vector3(AliceX, 0f, 0f), RoomWidth, floorAlice);
        Floor("FloorHall", t, Vector3.zero, HallHalfX * 2f, floorHall);
        Floor("FloorBob", t, new Vector3(BobX, 0f, 0f), RoomWidth, floorBob);
        float totalX = (HallHalfX + RoomWidth) * 2f;
        Box("WallAliceHall", t, new Vector3(-HallHalfX, WallHeight * 0.5f, 0f), new Vector3(0.3f, WallHeight, HalfZ * 2f), wallMat);
        Box("WallHallBob", t, new Vector3(HallHalfX, WallHeight * 0.5f, 0f), new Vector3(0.3f, WallHeight, HalfZ * 2f), wallMat);
        Box("BackWall", t, new Vector3(0f, WallHeight * 0.5f, HalfZ + 0.15f), new Vector3(totalX + 0.3f, WallHeight, 0.3f), wallMat);

        // The line from Alice to Bob, and the lamps clipped onto it above Eve's board
        var wires = new GameObject("Wires");
        wires.transform.SetParent(t, false);
        wires.AddComponent<MeshFilter>().sharedMesh = SaveWires(new[]
        {
            new Vector3(AliceX, BoardTop + 0.04f, WireZ),
            new Vector3(AliceX, WireY, WireZ),
            new Vector3(BobX, WireY, WireZ),
            new Vector3(BobX, BoardTop + 0.04f, WireZ),
        });
        wires.AddComponent<MeshRenderer>().sharedMaterials = new[] { wireA, wireB };
        // where the line plugs into the tops of the two boards
        Box("PlugAlice", t, new Vector3(AliceX, BoardTop + 0.06f, WireZ + 0.02f), new Vector3(0.4f, 0.16f, 0.3f), socketMat);
        Box("PlugBob", t, new Vector3(BobX, BoardTop + 0.06f, WireZ + 0.02f), new Vector3(0.4f, 0.16f, 0.3f), socketMat);
        area.lamps = new Renderer[CipherArea.Bits];
        for (int i = 0; i < CipherArea.Bits; i++)
        {
            float x = TileX(0f, i);
            Prim(PrimitiveType.Cylinder, $"Socket{i + 1}", t, new Vector3(x, WireY + 0.15f, WireZ), new Vector3(0.2f, 0.06f, 0.2f), socketMat);
            var lamp = Prim(PrimitiveType.Sphere, $"Lamp{i + 1}", t, new Vector3(x, WireY + 0.41f, WireZ), new Vector3(0.38f, 0.44f, 0.38f), lampOff);
            area.lamps[i] = lamp.GetComponent<Renderer>();
        }

        // Boards on the back wall: a top row (message / guess) and, in the two rooms, a bottom row (the key)
        Box("AliceBoard", t, new Vector3(AliceX, 1.15f, BoardZ), new Vector3(2.6f, 1.5f, 0.06f), boardMat);
        area.messageTiles = Row("Message", t, AliceX, 1.5f, bitOff);
        area.aliceKeyTiles = Row("AliceKey", t, AliceX, 0.75f, keyOff, small: true);

        Box("BobBoard", t, new Vector3(BobX, 1.15f, BoardZ), new Vector3(2.6f, 1.5f, 0.06f), boardMat);
        area.bobGuessTiles = Row("BobGuess", t, BobX, 1.4f, pipIdle);
        area.bobPips = Row("BobPip", t, BobX, 1.78f, pipIdle, pip: true);
        area.bobKeyTiles = Row("BobKey", t, BobX, 0.75f, keyOff, small: true);

        Box("EveBoard", t, new Vector3(0f, 1.15f, BoardZ), new Vector3(2.6f, 1.1f, 0.06f), boardMat);
        area.eveGuessTiles = Row("EveGuess", t, 0f, 1.1f, pipIdle);
        area.evePips = Row("EvePip", t, 0f, 1.48f, pipIdle, pip: true);

        // The three of them, facing their boards (and the lamps)
        area.alice = AddAgent<AliceAgent>(Bot("Alice", t, new Vector3(AliceX, 0f, -0.9f), aliceMat, eyeMat), "CipherAlice", CipherArea.AliceObs, area);
        area.bob = AddAgent<BobAgent>(Bot("Bob", t, new Vector3(BobX, 0f, -0.9f), bobMat, eyeMat), "CipherBob", CipherArea.BobObs, area);
        area.eve = AddAgent<EveAgent>(Bot("Eve", t, new Vector3(0f, 0f, -0.9f), eveMat, eveEyeMat), "CipherEve", CipherArea.EveObs, area);
        area.aliceBot = area.alice.transform;
        area.bobBot = area.bob.transform;
        area.eveBot = area.eve.transform;

        var prefab = PrefabUtility.SaveAsPrefabAsset(areaGo, PrefabPath);
        Object.DestroyImmediate(areaGo);

        // ---- Training copies in a 4 x 4 grid ----
        CipherArea first = null;
        for (int i = 0; i < Areas; i++)
        {
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            inst.name = $"CipherArea ({i})";
            inst.transform.position = new Vector3((i % 4) * Spacing.x, 0f, (i / 4) * Spacing.y);
            if (i == 0) first = inst.GetComponent<CipherArea>();
        }

        // ---- Camera, light ----
        var cam = Camera.main;
        if (cam)
        {
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Sky;
            cam.transform.SetPositionAndRotation(new Vector3(0f, 9f, -11f), Quaternion.Euler(38f, 0f, 0f));
            cam.gameObject.AddComponent<CipherCamera>().target = first;
        }
        var sun = Object.FindFirstObjectByType<Light>();
        if (sun)
        {
            sun.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
            sun.intensity = 0.85f;
            sun.shadows = LightShadows.Soft;
        }

        EditorSceneManager.SaveScene(scene, ScenePath);
        AssetDatabase.SaveAssets();
        Debug.Log($"[Cipher] Created {ScenePath} with {Areas} areas. Test drive: press Play (no trainer = all three fall back " +
                  "to their autopilots: Alice and Bob use the one-time pad, so Bob is always right and Eve hovers around 50%). " +
                  "Untick Autopilot on any of them to play that part yourself (1-4 toggle bits). Tab hops areas.");
    }

    static T AddAgent<T>(GameObject go, string behavior, int obs, CipherArea area) where T : CipherAgent
    {
        var bp = go.AddComponent<BehaviorParameters>();
        bp.BehaviorName = behavior;
        bp.BrainParameters.VectorObservationSize = obs;
        bp.BrainParameters.NumStackedVectorObservations = 1;
        bp.BrainParameters.ActionSpec = ActionSpec.MakeDiscrete(2, 2, 2, 2);
        var agent = go.AddComponent<T>();
        agent.area = area;
        agent.MaxStep = 0;
        return agent;
    }

    /// <summary>Bit i sits left to right as you look at the board: bit 1 on the left.</summary>
    static float TileX(float centerX, int i) => centerX + (i - (CipherArea.Bits - 1) * 0.5f) * TileStep;

    static Renderer[] Row(string name, Transform parent, float centerX, float y, Material mat, bool small = false, bool pip = false)
    {
        var row = new Renderer[CipherArea.Bits];
        Vector3 size = pip ? new Vector3(0.36f, 0.1f, 0.05f) : small ? new Vector3(0.36f, 0.36f, 0.06f) : new Vector3(0.44f, 0.44f, 0.06f);
        for (int i = 0; i < CipherArea.Bits; i++)
        {
            var go = Box($"{name}{i + 1}", parent, new Vector3(TileX(centerX, i), y, BoardZ - 0.06f), size, mat);
            row[i] = go.GetComponent<Renderer>();
        }
        return row;
    }

    /// <summary>Builds the twisted pair along a path of corners and saves it as a mesh asset (one submesh per strand).</summary>
    static Mesh SaveWires(Vector3[] corners)
    {
        var mesh = TwistedPair(corners, PairRadius, WireRadius, TwistPitch);
        mesh.name = "TwistedPair";
        if (AssetDatabase.LoadAssetAtPath<Mesh>(WiresPath)) AssetDatabase.DeleteAsset(WiresPath);
        AssetDatabase.CreateAsset(mesh, WiresPath);
        return mesh;
    }

    static Mesh TwistedPair(Vector3[] corners, float pairRadius, float wireRadius, float pitch)
    {
        const int Sides = 12;
        const float Step = 0.025f;

        // Round the corners (Chaikin, 3 passes), then resample every Step along the curve
        var pts = new List<Vector3>(corners);
        for (int pass = 0; pass < 3; pass++)
        {
            var next = new List<Vector3> { pts[0] };
            for (int i = 0; i < pts.Count - 1; i++)
            {
                next.Add(Vector3.Lerp(pts[i], pts[i + 1], 0.25f));
                next.Add(Vector3.Lerp(pts[i], pts[i + 1], 0.75f));
            }
            next.Add(pts[pts.Count - 1]);
            pts = next;
        }
        var path = new List<Vector3> { pts[0] };
        float carry = 0f;
        for (int i = 0; i < pts.Count - 1; i++)
        {
            Vector3 a = pts[i], b = pts[i + 1];
            float len = Vector3.Distance(a, b);
            float d = Step - carry;
            for (; d <= len; d += Step) path.Add(Vector3.Lerp(a, b, d / len));
            carry = len - (d - Step);
        }
        if (path[path.Count - 1] != pts[pts.Count - 1]) path.Add(pts[pts.Count - 1]);

        // Frames carried along the path without twisting (parallel transport)
        int n = path.Count;
        var tangent = new Vector3[n];
        for (int k = 0; k < n; k++)
            tangent[k] = (path[Mathf.Min(k + 1, n - 1)] - path[Mathf.Max(k - 1, 0)]).normalized;
        var normal = new Vector3[n];
        normal[0] = Vector3.Cross(tangent[0], Vector3.forward).sqrMagnitude > 1e-4f
            ? Vector3.Cross(tangent[0], Vector3.forward).normalized
            : Vector3.Cross(tangent[0], Vector3.up).normalized;
        for (int k = 1; k < n; k++)
            normal[k] = Vector3.ProjectOnPlane(Quaternion.FromToRotation(tangent[k - 1], tangent[k]) * normal[k - 1], tangent[k]).normalized;

        // Two strands winding around the path half a turn apart, each a tube
        var verts = new List<Vector3>();
        var tris = new[] { new List<int>(), new List<int>() };
        float s = 0f;
        for (int strand = 0; strand < 2; strand++)
        {
            int start = verts.Count;
            s = 0f;
            for (int k = 0; k < n; k++)
            {
                if (k > 0) s += Vector3.Distance(path[k], path[k - 1]);
                Vector3 bin = Vector3.Cross(tangent[k], normal[k]);
                float a = 2f * Mathf.PI * s / pitch + strand * Mathf.PI;
                Vector3 c = path[k] + (Mathf.Cos(a) * normal[k] + Mathf.Sin(a) * bin) * pairRadius;
                for (int j = 0; j < Sides; j++)
                {
                    float r = 2f * Mathf.PI * j / Sides;
                    verts.Add(c + (Mathf.Cos(r) * normal[k] + Mathf.Sin(r) * bin) * wireRadius);
                }
            }
            for (int k = 0; k < n - 1; k++)
                for (int j = 0; j < Sides; j++)
                {
                    int a0 = start + k * Sides + j, a1 = start + k * Sides + (j + 1) % Sides;
                    int b0 = a0 + Sides, b1 = a1 + Sides;
                    tris[strand].AddRange(new[] { a0, a1, b0, a1, b1, b0 });
                }
        }

        var mesh = new Mesh();
        if (verts.Count > 65000) mesh.indexFormat = IndexFormat.UInt32;
        mesh.SetVertices(verts);
        mesh.subMeshCount = 2;
        mesh.SetTriangles(tris[0], 0);
        mesh.SetTriangles(tris[1], 1);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    static GameObject Bot(string name, Transform parent, Vector3 pos, Material body, Material eye)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = pos;
        // eyes on the +z face, toward the boards
        Box("Body", go.transform, new Vector3(0f, 0.4f, 0f), Vector3.one * 0.78f, body);
        Box("EyeL", go.transform, new Vector3(-0.17f, 0.55f, 0.39f), new Vector3(0.14f, 0.2f, 0.04f), eye);
        Box("EyeR", go.transform, new Vector3(0.17f, 0.55f, 0.39f), new Vector3(0.14f, 0.2f, 0.04f), eye);
        return go;
    }

    static void Floor(string name, Transform parent, Vector3 pos, float width, Material mat)
    {
        var f = GameObject.CreatePrimitive(PrimitiveType.Quad);
        f.name = name;
        Object.DestroyImmediate(f.GetComponent<Collider>());
        f.transform.SetParent(parent, false);
        f.transform.localPosition = pos;
        f.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        f.transform.localScale = new Vector3(width, HalfZ * 2f, 1f);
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
