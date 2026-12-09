using System.IO;
using UnityEditor;
using UnityEngine;

// Builds the parkour game (the ParkourChallenge scene) for the Quest without opening a Unity window.
// Unity exports an Android (Gradle) project; Tools/build_parkour.sh then compiles it against Android
// platform 34 (this laptop's Android SDK has no platform 32, the project's target) and installs it.
// Command line: Unity -batchmode -projectPath <this project> -buildTarget Android -executeMethod ParkourBuild.BuildFromCommandLine -quit
public static class ParkourBuild
{
    const string ScenePath = "Assets/Scenes/ParkourChallenge.unity";
    const string ExportPath = "Builds/ParkourGradle";
    const string AppId = "com.DefaultCompany.VRParkour";
    const string ProductName = "VRParkour";

    [MenuItem("Parkour/Export Gradle Project")]
    public static void ExportGradle()
    {
        var android = UnityEditor.Build.NamedBuildTarget.Android;
        // The parkour game's own identity (the gym test build uses a different app id, so both can be installed).
        PlayerSettings.SetApplicationIdentifier(android, AppId);
        PlayerSettings.productName = ProductName;
        // "Faster (smaller) builds": IL2CPP generates less C++ code, so builds compile much faster.
        // The game logic runs slightly slower, which this project doesn't notice. Compiler stays on Release.
        PlayerSettings.SetIl2CppCodeGeneration(android, UnityEditor.Build.Il2CppCodeGeneration.OptimizeSize);

        bool oldExport = EditorUserBuildSettings.exportAsGoogleAndroidProject;
        try
        {
            EditorUserBuildSettings.exportAsGoogleAndroidProject = true;
            // Keep the folder between builds: Gradle's cache lives in it, which makes rebuilds much faster.
            Directory.CreateDirectory(ExportPath);
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = ExportPath,
                target = BuildTarget.Android,
                options = BuildOptions.None,
            });
            Debug.Log("Parkour: export " + report.summary.result + " in " + report.summary.totalTime);
            if (report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded && Application.isBatchMode)
                EditorApplication.Exit(1);
        }
        finally
        {
            EditorUserBuildSettings.exportAsGoogleAndroidProject = oldExport;
            AssetDatabase.SaveAssets();
        }
    }

    public static void BuildFromCommandLine() => ExportGradle();
}
