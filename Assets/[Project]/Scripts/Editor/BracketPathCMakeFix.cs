#if UNITY_ANDROID
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor.Android;
using UnityEngine;

namespace BallHit.EditorTools
{
    /// <summary>
    /// CMake's file(GLOB) treats the square brackets in this project's path ("[ProjectCoba]") as a
    /// wildcard, finds no sources, and the Gradle build fails with "No SOURCES given to target".
    /// Replaces the glob in the generated CMakeLists.txt files with an explicit file list.
    /// </summary>
    internal class BracketPathCMakeFix : IPostGenerateGradleAndroidProject
    {
        private static readonly Regex s_glob =
            new(@"file\(\s*GLOB_RECURSE\s+UNITY_SOURCE_FILES\b[^)]*\)");

        public int callbackOrder => 0;

        public void OnPostGenerateGradleAndroidProject(string path)
        {
            // The path may be relative, so check the absolute one for brackets.
            var fullPath = Path.GetFullPath(path);
            if (!fullPath.Contains("[") && !fullPath.Contains("]")) return;

            var cppRoot = Path.Combine(fullPath, "src", "main", "cpp");
            foreach (var module in new[] { "GameActivity", "FramePacing" })
            {
                var dir = Path.Combine(cppRoot, module);
                var cmake = Path.Combine(dir, "CMakeLists.txt");
                if (!File.Exists(cmake)) continue;

                var text = File.ReadAllText(cmake);
                if (!s_glob.IsMatch(text)) continue; // already patched by a previous incremental build

                var sources = Directory.GetFiles(dir, "*.*", SearchOption.AllDirectories)
                    .Where(f => f.EndsWith(".cpp") || f.EndsWith(".c") || f.EndsWith(".h"))
                    .Select(f => "    \"" + f.Substring(dir.Length + 1).Replace('\\', '/') + "\"")
                    .OrderBy(f => f);
                var list = "set(UNITY_SOURCE_FILES\n" + string.Join("\n", sources) + "\n)";

                File.WriteAllText(cmake, s_glob.Replace(text, _ => list));
                Debug.Log($"[BracketPathCMakeFix] Patched {module}/CMakeLists.txt");
            }
        }
    }
}
#endif
