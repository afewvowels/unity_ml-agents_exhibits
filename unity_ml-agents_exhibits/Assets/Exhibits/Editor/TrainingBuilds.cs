using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Menu: Exhibits > Build Training Env > (exhibit)
/// Builds a standalone Windows player into <repo>/Builds/<Name>/<Name>.exe
/// for headless, multi-instance training with train.ps1.
/// Make sure the agents' Behavior Type is "Default" before building.
/// </summary>
public static class TrainingBuilds
{
    [MenuItem("Exhibits/Build Training Env/Chameleon")]
    static void BuildChameleon() => Build("Chameleon", "Assets/Scenes/Chameleon.unity");

    [MenuItem("Exhibits/Build Training Env/Cube Guy")]
    static void BuildCubeGuy() => Build("CubeGuy", "Assets/Scenes/CubeGuy.unity");

    [MenuItem("Exhibits/Build Training Env/Doom")]
    static void BuildDoom() => Build("Doom", "Assets/Scenes/Doom.unity");

    [MenuItem("Exhibits/Build Training Env/Infinite Road")]
    static void BuildInfiniteRoad() => Build("InfiniteRoad", "Assets/Scenes/InfiniteRoad.unity");

    [MenuItem("Exhibits/Build Training Env/Parking Lot")]
    static void BuildParkingLot() => Build("ParkingLot", "Assets/Scenes/ParkingLot.unity");

    [MenuItem("Exhibits/Build Training Env/Biplane")]
    static void BuildBiplane() => Build("Biplane", "Assets/Scenes/Biplane.unity");

    static void Build(string name, string scenePath)
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        if (!File.Exists(scenePath))
        {
            Debug.LogError($"[TrainingBuilds] Scene not found: {scenePath}");
            return;
        }

        // Repo root is one folder above the Unity project
        string repoRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
        string exePath = Path.Combine(repoRoot, "Builds", name, name + ".exe");

        // Training builds must keep simulating when they don't have focus
        PlayerSettings.runInBackground = true;
        PlayerSettings.visibleInBackground = true;
        PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
        PlayerSettings.defaultScreenWidth = 640;
        PlayerSettings.defaultScreenHeight = 360;
        PlayerSettings.resizableWindow = true;

        var options = new BuildPlayerOptions
        {
            scenes = new[] { scenePath },
            locationPathName = exePath,
            target = BuildTarget.StandaloneWindows64,
            options = BuildOptions.None
        };

        BuildReport report = BuildPipeline.BuildPlayer(options);
        if (report.summary.result == BuildResult.Succeeded)
        {
            Debug.Log($"[TrainingBuilds] Built {name} to {exePath} " +
                      $"({report.summary.totalSize / (1024 * 1024)} MB). " +
                      $"Train with: .\\train.ps1 -RunId {name.ToLower()}-01");
            EditorUtility.RevealInFinder(exePath);
        }
        else
        {
            Debug.LogError($"[TrainingBuilds] Build failed: {report.summary.result}");
        }
    }
}
