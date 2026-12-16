using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;

public static class SmokeBuild
{
    public static void Run()
    {
        var path = Path.GetFullPath("Build/PlayerProbe.app");
        if (Directory.Exists(path)) throw new InvalidOperationException("Smoke build requires an unused output.");
        var report = BuildPipeline.BuildPlayer(new[] { "Assets/Game/Scenes/Boot.unity" }, path,
            BuildTarget.StandaloneOSX, BuildOptions.Development);
        if (report.summary.result != BuildResult.Succeeded)
            throw new InvalidOperationException("Starter build failed: " + report.summary.result);
    }
}
