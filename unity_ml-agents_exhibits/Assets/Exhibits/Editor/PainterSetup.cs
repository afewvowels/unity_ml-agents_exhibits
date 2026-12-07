using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Policies;

/// <summary>
/// Menu: Exhibits > Create Scene > Painter
/// Builds Assets/Scenes/Painter.unity from scratch: an unlit material, the PainterArea prefab (the target on
/// the left, the agent's canvas on the right, both 9:16), 16 copies in a 4 x 4 grid, and an orthographic
/// camera over all of them. No physics and no camera sensor, so it trains headless.
/// Running it again overwrites the scene, prefab and material.
/// </summary>
public static class PainterSetup
{
    const string Dir = "Assets/Exhibits/Painter";
    const string MatDir = Dir + "/Materials";
    const string ScenePath = "Assets/Scenes/Painter.unity";
    const string PrefabPath = Dir + "/PainterArea.prefab";
    const int Areas = 16;
    const float PanelW = 3.6f, PanelH = 6.4f, Gap = 0.5f;
    static readonly Vector2 Spacing = new Vector2(2 * PanelW + Gap + 1.4f, PanelH + 1.2f);

    [MenuItem("Exhibits/Create Scene/Painter")]
    static void Create()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        Directory.CreateDirectory(MatDir);
        Directory.CreateDirectory("Assets/Scenes");

        Material unlit = MakeUnlit("Panel");

        var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);

        // ---- One area: target on the left, canvas on the right ----
        var areaGo = new GameObject("PainterArea");
        var targetQuad = Panel("Target", areaGo.transform, new Vector3(-(PanelW + Gap) * 0.5f, 0f, 0f), unlit);
        var canvasQuad = Panel("Canvas", areaGo.transform, new Vector3((PanelW + Gap) * 0.5f, 0f, 0f), unlit);

        var bp = areaGo.AddComponent<BehaviorParameters>();
        bp.BehaviorName = "Painter";
        bp.BrainParameters.VectorObservationSize = PainterAgent.ObsSize;
        bp.BrainParameters.NumStackedVectorObservations = 1;
        bp.BrainParameters.ActionSpec = ActionSpec.MakeDiscrete(PainterScenes.Shapes, PainterScenes.Slots,
            PainterScenes.GX, PainterScenes.GX, PainterScenes.GY, PainterScenes.GY);
        areaGo.AddComponent<PainterSensorComponent>();
        var agent = areaGo.AddComponent<PainterAgent>();
        agent.targetView = targetQuad.GetComponent<Renderer>();
        agent.canvasView = canvasQuad.GetComponent<Renderer>();
        agent.MaxStep = 0;

        var prefab = PrefabUtility.SaveAsPrefabAsset(areaGo, PrefabPath);
        Object.DestroyImmediate(areaGo);

        // ---- Training copies in a 4 x 4 grid ----
        for (int i = 0; i < Areas; i++)
        {
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            inst.name = $"PainterArea ({i})";
            inst.transform.position = new Vector3((i % 4 - 1.5f) * Spacing.x, (1.5f - i / 4) * Spacing.y, 0f);
        }

        // ---- Camera: orthographic, looking at the panels (quads face -z) ----
        var cam = Camera.main;
        if (cam)
        {
            cam.orthographic = true;
            cam.orthographicSize = 2 * Spacing.y + 0.3f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.16f, 0.16f, 0.18f);
            cam.transform.SetPositionAndRotation(new Vector3(0f, 0f, -10f), Quaternion.identity);
        }
        var sun = Object.FindFirstObjectByType<Light>();
        if (sun) Object.DestroyImmediate(sun.gameObject); // everything's unlit

        EditorSceneManager.SaveScene(scene, ScenePath);
        AssetDatabase.SaveAssets();
        Debug.Log($"[Painter] Created {ScenePath} with {Areas} areas. Test drive: press Play (no trainer = Autopilot " +
                  "replays the generator's strokes snapped to the 2 px grid, so each canvas should end up a close, blocky match). Untick " +
                  "Autopilot in the prefab for random scribbles. P = new palette, Up/Down = double/halve the stroke budget " +
                  "(all 16 log it). Complexity: Default Complexity on the agent.");
    }

    static GameObject Panel(string name, Transform parent, Vector3 pos, Material mat)
    {
        var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
        q.name = name;
        Object.DestroyImmediate(q.GetComponent<Collider>());
        q.transform.SetParent(parent, false);
        q.transform.localPosition = pos;
        q.transform.localScale = new Vector3(PanelW, PanelH, 1f);
        q.GetComponent<MeshRenderer>().sharedMaterial = mat;
        return q;
    }

    static Material MakeUnlit(string name)
    {
        string path = $"{MatDir}/{name}.mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        Shader shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Texture");
        if (!mat)
        {
            mat = new Material(shader);
            AssetDatabase.CreateAsset(mat, path);
        }
        else mat.shader = shader;
        mat.color = Color.white;
        EditorUtility.SetDirty(mat);
        return mat;
    }
}
