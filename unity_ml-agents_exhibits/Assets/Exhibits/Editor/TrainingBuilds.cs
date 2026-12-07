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

    [MenuItem("Exhibits/Build Training Env/Doom V2")]
    static void BuildDoomV2() => Build("DoomV2", "Assets/Scenes/DoomV2.unity");

    [MenuItem("Exhibits/Build Training Env/Infinite Road")]
    static void BuildInfiniteRoad() => Build("InfiniteRoad", "Assets/Scenes/InfiniteRoad.unity");

    [MenuItem("Exhibits/Build Training Env/Parking Lot")]
    static void BuildParkingLot() => Build("ParkingLot", "Assets/Scenes/ParkingLot.unity");

    [MenuItem("Exhibits/Build Training Env/Biplane")]
    static void BuildBiplane() => Build("Biplane", "Assets/Scenes/Biplane.unity");

    [MenuItem("Exhibits/Build Training Env/Maze")]
    static void BuildMaze() => Build("Maze", "Assets/Scenes/Maze.unity");

    [MenuItem("Exhibits/Build Training Env/Line Follower")]
    static void BuildLineFollower() => Build("LineFollower", "Assets/Scenes/LineFollower.unity");

    [MenuItem("Exhibits/Build Training Env/Soccer Twos")]
    static void BuildSoccerTwos() => Build("SoccerTwos", "Assets/Scenes/SoccerTwos.unity");

    [MenuItem("Exhibits/Build Training Env/Walker")]
    static void BuildWalker() => Build("Walker", "Assets/Scenes/Walker.unity");

    [MenuItem("Exhibits/Build Training Env/Fingerspell")]
    static void BuildFingerspell() => Build("Fingerspell", "Assets/Scenes/Fingerspell.unity");

    [MenuItem("Exhibits/Build Training Env/Lightbulb")]
    static void BuildLightbulb() => Build("Lightbulb", "Assets/Scenes/Lightbulb.unity");

    [MenuItem("Exhibits/Build Training Env/Frog")]
    static void BuildFrog() => Build("Frog", "Assets/Scenes/Frog.unity");

    [MenuItem("Exhibits/Build Training Env/Cipher")]
    static void BuildCipher() => Build("Cipher", "Assets/Scenes/Cipher.unity");

    [MenuItem("Exhibits/Build Training Env/Painter")]
    static void BuildPainter() => Build("Painter", "Assets/Scenes/Painter.unity");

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
        // URP strips shaders by the editor's active platform, so make it Windows (a web build leaves it on Web).
        if (!WebBuilds.SwitchPlatform(BuildTargetGroup.Standalone, BuildTarget.StandaloneWindows64)) return;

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
