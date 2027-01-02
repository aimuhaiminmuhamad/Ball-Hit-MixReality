using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;

namespace BallHit.EditorTools
{
    /// <summary>Test build without opening the Editor: Unity -batchmode -buildTarget Android -executeMethod BallHit.EditorTools.CommandLineBuild.Build</summary>
    public static class CommandLineBuild
    {
        public static void Build()
        {
            Directory.CreateDirectory("Builds");
            File.WriteAllText("Builds/build_status.txt", "RUNNING");
            var r = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { "Assets/[Project]/Scenes/BallHitGame.unity" },
                locationPathName = "Builds/BallHitMR.apk",
                target = BuildTarget.Android,
                options = BuildOptions.None
            }).summary;
            File.WriteAllText("Builds/build_status.txt", $"DONE {r.result} errors={r.totalErrors} time={r.totalTime}");
            EditorApplication.Exit(r.result == BuildResult.Succeeded ? 0 : 1);
        }
    }
}
