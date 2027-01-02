using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using Unity.InferenceEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace BallHit.EditorTools
{
    /// <summary>
    /// Ball model steps without opening the Editor (Unity -batchmode -executeMethod ...), for a model named by -ballModel
    /// whose ONNX is in Assets/[Project]/Models.
    /// </summary>
    public static class BallModelInstaller
    {
        private const string Folder = "Assets/[Project]/Models";

        private static string Arg(string name)
        {
            var args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : throw new ArgumentException($"Missing {name}");
        }

        private static Model Convert(string name, bool quantize)
        {
            var onnx = AssetDatabase.LoadAssetAtPath<ModelAsset>($"{Folder}/{name}.onnx");
            var model = BallDetectorEditor.AddBoxDecoding(ModelLoader.Load(onnx));
            if (quantize) ModelQuantizer.QuantizeWeights(QuantizationType.Uint8, ref model);
            return model;
        }

        /// <summary>
        /// Compares the full and 8-bit versions, saved and loaded like in the game, with reference results.
        /// -ballModel may list several names (a,b). -checkFolder holds inputs.bin (n x 3 x 320 x 320 floats)
        /// and expected.bin (n x 5: x1 y1 x2 y2 score of the best box), and receives report.txt.
        /// </summary>
        public static void Check()
        {
            string dir = Arg("-checkFolder");
            var report = new StringBuilder();
            foreach (var name in Arg("-ballModel").Split(','))
            {
                foreach (bool quantize in new[] { false, true })
                {
                    report.Append($"{name} {(quantize ? "8-bit" : "full")}: ");
                    try { report.AppendLine(Compare(name, quantize, dir)); }
                    catch (Exception e) { report.AppendLine($"FAILED {e.GetType().Name}: {e.Message} {e.StackTrace.Split('\n')[0]}"); }
                }
            }
            File.WriteAllText($"{dir}/report.txt", report.ToString());
        }

        private static string Compare(string name, bool quantize, string dir)
        {
            var inputs = ReadFloats($"{dir}/inputs.bin");
            var expected = ReadFloats($"{dir}/expected.bin");
            int size = 3 * 320 * 320, n = inputs.Length / size;
            string file = $"{dir}/{name}_{quantize}.sentis";
            ModelWriter.Save(file, Convert(name, quantize));

            using var worker = new Worker(ModelLoader.Load(file), BackendType.CPU);
            float boxError = 0f, scoreError = 0f, lowest = 1f;
            var watch = new Stopwatch();
            for (int f = 0; f < n; f++)
            {
                var data = new float[size];
                Array.Copy(inputs, f * size, data, 0, size);
                using var input = new Tensor<float>(new TensorShape(1, 3, 320, 320), data);
                if (f > 0) watch.Start();
                worker.Schedule(input);
                using var boxes = (worker.PeekOutput(0) as Tensor<float>).ReadbackAndClone();
                using var scores = (worker.PeekOutput(2) as Tensor<float>).ReadbackAndClone();
                watch.Stop();
                int best = 0;
                for (int i = 1; i < scores.shape[0]; i++) if (scores[i] > scores[best]) best = i;
                for (int k = 0; k < 4; k++) boxError = Mathf.Max(boxError, Mathf.Abs(boxes[best, k] - expected[f * 5 + k]));
                scoreError = Mathf.Max(scoreError, Mathf.Abs(scores[best] - expected[f * 5 + 4]));
                lowest = Mathf.Min(lowest, scores[best]);
            }
            return $"{n} frames, max box error {boxError:F2} px, max score error {scoreError:F3}, lowest score {lowest:F2}, " +
                   $"{watch.Elapsed.TotalMilliseconds / Mathf.Max(1, n - 1):F1} ms/frame on this PC";
        }

        /// <summary>Saves the Sentis model (-quantize true|false) and assigns it to the BallDetector in the game scene.</summary>
        public static void Install()
        {
            string name = Arg("-ballModel"), path = $"{Folder}/{name}.sentis", labels = $"{Folder}/{name}_labels.txt";
            ModelWriter.Save(path, Convert(name, bool.Parse(Arg("-quantize"))));
            File.WriteAllText(labels, "ball");
            AssetDatabase.Refresh();

            var scene = EditorSceneManager.OpenScene("Assets/[Project]/Scenes/BallHitGame.unity");
            var detector = new SerializedObject(UnityEngine.Object.FindFirstObjectByType<BallDetector>());
            detector.FindProperty("m_model").objectReferenceValue = AssetDatabase.LoadAssetAtPath<ModelAsset>(path);
            detector.FindProperty("m_labels").objectReferenceValue = AssetDatabase.LoadAssetAtPath<TextAsset>(labels);
            var ids = detector.FindProperty("m_ballClassIds");
            ids.arraySize = 1;
            ids.GetArrayElementAtIndex(0).intValue = 0;
            detector.ApplyModifiedPropertiesWithoutUndo();
            EditorSceneManager.SaveScene(scene);
        }

        private static float[] ReadFloats(string path)
        {
            var bytes = File.ReadAllBytes(path);
            var floats = new float[bytes.Length / 4];
            Buffer.BlockCopy(bytes, 0, floats, 0, bytes.Length);
            return floats;
        }
    }
}
