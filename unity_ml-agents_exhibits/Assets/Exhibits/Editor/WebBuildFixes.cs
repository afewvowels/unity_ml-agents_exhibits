using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>
/// Keeps App UI's native syntax-highlighting library out of web builds.
///
/// The Inference Engine depends on App UI (com.unity.dt.app-ui), which ships
/// Runtime/Core/Platform/WebGL/Plugins/libAppUITextMateLib.a for WebGL with no define gate, so it is
/// linked into every web build, even with APP_UI_EDITOR_ONLY set. It was compiled with an older
/// Emscripten and uses an embind function Unity 6.6's toolchain no longer has, so the link fails:
///   undefined symbol: _emval_take_value
/// (-lembind can't help: the function itself is gone.) The library lives in the read-only package
/// cache, so instead of editing its import settings this tells Unity, every time the editor loads and
/// again right before a build, not to include it. Plugins/WebGL/AppUITextMateStub.jslib supplies empty
/// versions of its 30 functions so the C# side still links.
///
/// If a future App UI version fixes the library, delete this file and the stub.
/// </summary>
[InitializeOnLoad]
public class WebBuildFixes : IPreprocessBuildWithReport
{
    const string BrokenLibrary = "libAppUITextMateLib.a";

    static WebBuildFixes() => Apply(false);

    public int callbackOrder => -1000;

    public void OnPreprocessBuild(BuildReport report)
    {
        if (report.summary.platform == BuildTarget.WebGL) Apply(true);
    }

    /// <summary>Excludes the library from builds. Returns how many importers it found.</summary>
    public static int Apply(bool log)
    {
        int found = 0;
        foreach (var importer in PluginImporter.GetAllImporters())
        {
            if (importer == null || !importer.assetPath.EndsWith(BrokenLibrary)) continue;
            importer.SetIncludeInBuildDelegate(_ => false);
            found++;
            if (log)
                Debug.Log($"[WebBuildFixes] Leaving {importer.assetPath} out of the web build " +
                          $"(include in build: {importer.ShouldIncludeInBuild()}).");
        }
        if (log && found == 0)
            Debug.Log($"[WebBuildFixes] {BrokenLibrary} not found (App UI updated or removed?): nothing to leave out.");
        return found;
    }
}
