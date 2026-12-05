using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Menu: Exhibits > Build Web > (exhibit)
/// Builds an exhibit for WebGL straight into the website repo, next to this one:
///   D:\github\nextjs_keithbsmithcom\public\games\<id>\
/// using the museum page template in Assets/WebGLTemplates/Museum.
/// Needs the "Web Build Support" module (Unity Hub > Installs > Add modules).
/// </summary>
public static class WebBuilds
{
    const string WebsiteFolder = "nextjs_keithbsmithcom";

    [MenuItem("Exhibits/Build Web/Chameleon")]
    static void BuildChameleon() => Build("chameleon", "Chameleon", "Assets/Scenes/Chameleon.unity");

    static void Build(string id, string title, string scenePath)
    {
        if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.WebGL, BuildTarget.WebGL))
        {
            EditorUtility.DisplayDialog("Web Build Support missing",
                "Add the \"Web Build Support\" module to this Unity version in Unity Hub (Installs > ⚙ > Add modules), then restart Unity.",
                "OK");
            return;
        }
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        if (!File.Exists(scenePath))
        {
            Debug.LogError($"[WebBuilds] Scene not found: {scenePath}. Make the exhibit scene first (see README).");
            return;
        }

        string repoRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
        string website = Path.GetFullPath(Path.Combine(repoRoot, "..", WebsiteFolder));
        if (!Directory.Exists(Path.Combine(website, "public")))
        {
            Debug.LogError($"[WebBuilds] Website repo not found at {website}");
            return;
        }
        string outDir = Path.Combine(website, "public", "games", id);

        // Start clean so old build files don't linger in the website repo
        if (Directory.Exists(outDir)) Directory.Delete(outDir, true);

        string oldProductName = PlayerSettings.productName;
        PlayerSettings.productName = title;

        PlayerSettings.WebGL.template = "PROJECT:Museum";
        // Brotli with a JS fallback: small downloads, and no special server headers needed on Vercel
        PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Brotli;
        PlayerSettings.WebGL.decompressionFallback = true;
        PlayerSettings.WebGL.nameFilesAsHashes = false;
        PlayerSettings.WebGL.dataCaching = true;
        // ML-Agents and the inference engine use reflection; don't strip them away
        PlayerSettings.SetManagedStrippingLevel(NamedBuildTarget.WebGL, ManagedStrippingLevel.Minimal);
        PlayerSettings.runInBackground = true;
        // A package ships C++ that uses Emscripten's embind; the linker needs the embind library
        AddEmscriptenArg("-lembind");
        // WebGL 2 only. The WebGPU backend pulls in extra C++ bindings that fail to link,
        // and the exhibit runs its network on the CPU anyway.
        PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.WebGL, false);
        PlayerSettings.SetGraphicsAPIs(BuildTarget.WebGL, new[] { UnityEngine.Rendering.GraphicsDeviceType.OpenGLES3 });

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
            if (report.summary.result == BuildResult.Succeeded)
            {
                Debug.Log($"[WebBuilds] Built {title} into {outDir} " +
                          $"({report.summary.totalSize / (1024 * 1024)} MB). " +
                          $"Test it with `npm run dev` in the website repo: /games/{id}/index.html");
                EditorUtility.RevealInFinder(Path.Combine(outDir, "index.html"));
            }
            else
            {
                Debug.LogError($"[WebBuilds] Build failed: {report.summary.result}");
            }
        }
        finally
        {
            PlayerSettings.productName = oldProductName;
        }
    }

    // PlayerSettings.WebGL.emscriptenArgs is marked obsolete in newer Unity versions,
    // so set it through reflection to keep this file compiling everywhere.
    static void AddEmscriptenArg(string arg)
    {
        var prop = typeof(PlayerSettings.WebGL).GetProperty("emscriptenArgs",
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
        if (prop == null || !prop.CanWrite)
        {
            Debug.LogWarning($"[WebBuilds] Couldn't set Emscripten args; add \"{arg}\" by hand if linking fails.");
            return;
        }
        string current = (prop.GetValue(null) as string) ?? "";
        if (!current.Contains(arg)) prop.SetValue(null, (current + " " + arg).Trim());
    }
}
