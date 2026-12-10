// Run through Unity MCP (Unity_RunCommand). Not compiled by Unity: it is outside Assets/.
using UnityEditor;
using System.IO;

internal class CommandScript : IRunCommand
{
    public void Execute(ExecutionResult result)
    {
        if (EditorUtility.scriptCompilationFailed) { result.LogError("compile errors"); return; }
        if (EditorApplication.isCompiling) { result.LogError("still compiling"); return; }

        Directory.CreateDirectory("Builds");
        File.WriteAllText("Builds/build_status.txt", "RUNNING");
        // delayCall lets this command return before the build blocks the Editor.
        EditorApplication.delayCall += () =>
        {
            try
            {
                var r = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = new[] { "Assets/[Project]/Scenes/BallHitGame.unity" },
                    locationPathName = "Builds/BallHitMR.apk",
                    target = BuildTarget.Android,
                    options = BuildOptions.None
                });
                File.WriteAllText("Builds/build_status.txt", "DONE " + r.summary.result + " errors=" + r.summary.totalErrors + " time=" + r.summary.totalTime);
            }
            catch (System.Exception e) { File.WriteAllText("Builds/build_status.txt", "DONE EXCEPTION " + e.Message); }
        };
        result.Log("build queued");
    }
}
