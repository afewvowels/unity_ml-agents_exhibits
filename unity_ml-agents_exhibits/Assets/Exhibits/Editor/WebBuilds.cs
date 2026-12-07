using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Menu: Exhibits > Build Web > (exhibit)
/// WebGL 2 builds with the museum page template (Assets/WebGLTemplates/Museum).
/// Needs the "Web Build Support" module (Unity Hub > Installs > Add modules).
///
///   Smoke Test  builds a tiny physics scene (no ML-Agents) into Builds/Web/web-smoke-test, to prove the
///               toolchain links and runs. Serve it with:  py -m http.server 8000 -d Builds\Web\web-smoke-test
///   Chameleon   builds into Builds/Web/chameleon the same way.
///
/// Each exhibit's page (title, hint, buttons, which GameObject the buttons SendMessage to) comes from
/// its PageConfig below, written into index.html after the build.
///
/// Settings it applies (all WebGL only):
///  - WebGL 2 only (no WebGPU: it pulls in extra bindings, and the exhibits run their networks on the CPU)
///  - Brotli with the JS decompression fallback, so any static server works with no special headers;
///    data caching off (with the fallback on it breaks loading in some Unity 6 versions)
///  - Medium managed stripping plus Assets/Exhibits/link.xml (Minimal kept every library ML-Agents
///    touches and made a ~20 MB page; the metadata alone was 13.6 MB)
///  - switches the editor's active platform to Web first: URP strips shaders by the *active* platform,
///    and a web build made while Windows was active drew nothing but shadows
///  - Strict Shader Variant Matching during the build: a missing variant shows magenta, named in the console
///  - removes the old -lembind workaround. The real link failure was App UI's native library; see
///    WebBuildFixes.cs.
/// </summary>
public static class WebBuilds
{
    const string WebsiteFolder = "nextjs_keithbsmithcom";
    const string SmokeScenePath = "Assets/Scenes/WebSmokeTest.unity";

    [System.Serializable]
    class PageConfig
    {
        public string obj;          // GameObject the buttons SendMessage to
        public string label;        // canvas aria-label
        public string hint;         // line above the buttons
        public string loading;      // text under the progress bar
        public string[] buttons;    // "Label:Method" pairs
    }

    [MenuItem("Exhibits/Build Web/Smoke Test", priority = 0)]
    static void BuildSmokeTest()
    {
        if (!CanBuild()) return;
        CreateSmokeTestScene();
        Build("web-smoke-test", "Web Smoke Test", SmokeScenePath, new PageConfig
        {
            obj = "WebSmokeTest",
            label = "A pile of falling shapes and a swinging jointed chain",
            hint = "Unity web build check: PhysX bodies, jointed chain with drives, page bridge.",
            loading = "Building the pile…",
            buttons = new[] { "Drop:Drop", "Kick:Kick", "Unlit:Unlit", "Scale:Scale", "Diagnose:Diagnose" },
        }, intoWebsite: false);
    }

    [MenuItem("Exhibits/Build Web/Chameleon")]
    static void BuildChameleon()
    {
        if (!CanBuild()) return;
        Build("chameleon", "Chameleon", "Assets/Scenes/Chameleon.unity", new PageConfig
        {
            obj = "ChameleonExhibit",
            label = "A chameleon on a branch, changing colour to match a swatch",
            hint = "A small neural network picks every colour change. Nothing is scripted.",
            loading = "Waking the chameleon…",
            buttons = new[] { "Randomize:Randomize", "Scramble:Scramble" },
        }, intoWebsite: false);
    }

    [MenuItem("Exhibits/Build Web/Walker")]
    static void BuildWalker()
    {
        if (!CanBuild()) return;
        Build("walker", "Walker", "Assets/Scenes/Walker.unity", new PageConfig
        {
            obj = "WalkerExhibit",
            label = "A jointed mannequin walking across a gridded floor toward a red marker",
            hint = "Click the floor to move the red marker. A neural network drives every joint; nothing is animated.",
            loading = "Standing it up…",
            buttons = new[] { "Stroll:Stroll", "Walk:Walk", "Run:Run", "Reset:ResetWalker" },
        }, intoWebsite: false);
    }

    static bool CanBuild()
    {
        if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.WebGL, BuildTarget.WebGL))
        {
            EditorUtility.DisplayDialog("Web Build Support missing",
                "Add the \"Web Build Support\" module to this Unity version in Unity Hub (Installs > ⚙ > Add modules), then restart Unity.",
                "OK");
            return false;
        }
        return EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo();
    }

    static void Build(string id, string title, string scenePath, PageConfig page, bool intoWebsite)
    {
        if (!File.Exists(scenePath))
        {
            Debug.LogError($"[WebBuilds] Scene not found: {scenePath}. Make the exhibit scene first (see README).");
            return;
        }

        string repoRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
        string outDir;
        if (intoWebsite)
        {
            string website = Path.GetFullPath(Path.Combine(repoRoot, "..", WebsiteFolder));
            if (!Directory.Exists(Path.Combine(website, "public")))
            {
                Debug.LogError($"[WebBuilds] Website repo not found at {website}");
                return;
            }
            outDir = Path.Combine(website, "public", "games", id);
        }
        else
        {
            outDir = Path.Combine(repoRoot, "Builds", "Web", id);
        }
        // Start clean so old build files don't linger
        if (Directory.Exists(outDir)) Directory.Delete(outDir, true);

        // URP decides which shader variants to keep from the editor's *active* platform
        // (ShaderBuildPreprocessor reads EditorUserBuildSettings.activeBuildTarget), not the one being
        // built. Building for the web while Windows was active stripped every variant of Lit's
        // ForwardLit pass, and the page drew nothing but shadows. So switch first. The first switch
        // reimports textures for the web (a few minutes); TrainingBuilds switches back.
        if (!SwitchPlatform(BuildTargetGroup.WebGL, BuildTarget.WebGL)) return;

        ApplyWebSettings();
        WebBuildFixes.Apply(true);

        string oldProductName = PlayerSettings.productName;
        bool oldStrict = PlayerSettings.strictShaderVariantMatching;
        PlayerSettings.productName = title;
        // Web builds only: a missing shader variant draws magenta and is named in the browser console,
        // instead of the object silently not drawing.
        PlayerSettings.strictShaderVariantMatching = true;
        var options = new BuildPlayerOptions
        {
            scenes = new[] { scenePath },
            locationPathName = outDir,
            target = BuildTarget.WebGL,
            options = BuildOptions.None
        };

        try
        {
            BuildReport report = BuildPipeline.BuildPlayer(options);
            if (report.summary.result != BuildResult.Succeeded)
            {
                Debug.LogError($"[WebBuilds] Build failed: {report.summary.result}. The first red error above " +
                               "(usually 'undefined symbol: …') says what didn't link.");
                return;
            }
            WritePageConfig(Path.Combine(outDir, "index.html"), page);
            Debug.Log($"[WebBuilds] Built {title} into {outDir}\n{SizeReport(outDir)}" +
                      (intoWebsite ? "" : $"\nTry it:  py -m http.server 8000 -d \"{outDir}\"   then open http://localhost:8000"));
            EditorUtility.RevealInFinder(Path.Combine(outDir, "index.html"));
        }
        finally
        {
            PlayerSettings.productName = oldProductName;
            PlayerSettings.strictShaderVariantMatching = oldStrict;
        }
    }

    /// <summary>Makes target the editor's active platform (shared with TrainingBuilds). False if it couldn't.</summary>
    public static bool SwitchPlatform(BuildTargetGroup group, BuildTarget target)
    {
        if (EditorUserBuildSettings.activeBuildTarget == target) return true;
        Debug.Log($"[Builds] Switching the active platform to {target} first, so URP keeps the right shader variants.");
        if (EditorUserBuildSettings.SwitchActiveBuildTarget(group, target)) return true;
        Debug.LogError($"[Builds] Couldn't switch the active platform to {target}. Switch it in File > Build Profiles and build again.");
        return false;
    }

    static void ApplyWebSettings()
    {
        PlayerSettings.WebGL.template = "PROJECT:Museum";
        PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Brotli;
        PlayerSettings.WebGL.decompressionFallback = true;
        PlayerSettings.WebGL.dataCaching = false;
        PlayerSettings.WebGL.nameFilesAsHashes = false;
        PlayerSettings.WebGL.exceptionSupport = WebGLExceptionSupport.ExplicitlyThrownExceptionsOnly;
        PlayerSettings.SetManagedStrippingLevel(NamedBuildTarget.WebGL, ManagedStrippingLevel.Medium);
        PlayerSettings.runInBackground = true;
        RemoveEmscriptenArg("-lembind");
        PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.WebGL, false);
        PlayerSettings.SetGraphicsAPIs(BuildTarget.WebGL, new[] { GraphicsDeviceType.OpenGLES3 });
    }

    /// <summary>Swaps the page config in the built index.html (between /*EXHIBIT*/ and /*END*/).</summary>
    static void WritePageConfig(string indexPath, PageConfig page)
    {
        if (!File.Exists(indexPath)) return;
        string html = File.ReadAllText(indexPath);
        int a = html.IndexOf("/*EXHIBIT*/"), b = html.IndexOf("/*END*/");
        if (a < 0 || b < a)
        {
            Debug.LogWarning("[WebBuilds] index.html has no /*EXHIBIT*/…/*END*/ block; the page keeps its defaults.");
            return;
        }
        a += "/*EXHIBIT*/".Length;
        string json = JsonUtility.ToJson(page).Replace("</", "<\\/");
        File.WriteAllText(indexPath, html.Substring(0, a) + json + html.Substring(b));
    }

    static string SizeReport(string outDir)
    {
        var files = Directory.GetFiles(outDir, "*", SearchOption.AllDirectories)
            .Select(f => new FileInfo(f)).OrderByDescending(f => f.Length).ToArray();
        long total = files.Sum(f => f.Length);
        return $"Download: {total / 1048576f:0.0} MB total\n" + string.Join("\n",
            files.Take(6).Select(f => $"  {f.Length / 1048576f,6:0.00} MB  {Path.GetRelativePath(outDir, f.FullName)}"));
    }

    // PlayerSettings.WebGL.emscriptenArgs is marked obsolete in newer Unity versions,
    // so reach it through reflection to keep this file compiling everywhere.
    static void RemoveEmscriptenArg(string arg)
    {
        var prop = typeof(PlayerSettings.WebGL).GetProperty("emscriptenArgs",
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
        if (prop == null || !prop.CanWrite) return;
        string current = (prop.GetValue(null) as string) ?? "";
        if (!current.Contains(arg)) return;
        prop.SetValue(null, string.Join(" ", current.Split(' ').Where(t => t.Length > 0 && t != arg)));
        Debug.Log($"[WebBuilds] Removed \"{arg}\" from the Emscripten args.");
    }

    // ---------- Smoke test scene ----------

    static void CreateSmokeTestScene()
    {
        Directory.CreateDirectory("Assets/Scenes");
        var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);

        var rp = GraphicsSettings.currentRenderPipeline;
        Material mat = rp != null ? rp.defaultMaterial : null;

        var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
        floor.name = "Floor";
        floor.transform.position = new Vector3(0f, -0.5f, 0f);
        floor.transform.localScale = new Vector3(16f, 1f, 10f);
        if (mat) floor.GetComponent<MeshRenderer>().sharedMaterial = mat;

        var test = new GameObject("WebSmokeTest").AddComponent<WebSmokeTest>();
        test.material = mat;
        test.unlitMaterial = UnlitMaterial();

        // Engine code stripping keeps only the native classes the build's scenes use, and the test
        // makes spheres and capsules at runtime. One of each in the scene (hidden) keeps their
        // colliders; link.xml asks for them too.
        foreach (var t in new[] { PrimitiveType.Sphere, PrimitiveType.Capsule })
        {
            var keep = GameObject.CreatePrimitive(t);
            keep.name = "Keep " + t;
            keep.transform.position = new Vector3(0f, -50f, 0f);
            keep.SetActive(false);
        }

        var cam = Camera.main;
        if (cam)
        {
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.965f, 0.957f, 0.937f); // the gallery wall, #f6f4ef
            cam.transform.position = new Vector3(1.5f, 5.5f, -11f);
            cam.transform.LookAt(new Vector3(1.5f, 1.5f, 0f));
        }
        var sun = Object.FindFirstObjectByType<Light>();
        if (sun) sun.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

        EditorSceneManager.SaveScene(scene, SmokeScenePath);
    }

    static Material UnlitMaterial()
    {
        const string path = "Assets/Exhibits/WebSmokeTest/SmokeUnlit.mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat) return mat;
        var shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (!shader) { Debug.LogWarning("[WebBuilds] URP Unlit shader not found; the Unlit toggle won't work."); return null; }
        mat = new Material(shader);
        AssetDatabase.CreateAsset(mat, path);
        return mat;
    }
}
