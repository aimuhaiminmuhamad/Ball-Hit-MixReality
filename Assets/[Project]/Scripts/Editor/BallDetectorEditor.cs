using System.IO;
using Unity.InferenceEngine;
using UnityEditor;
using UnityEngine;

namespace BallHit.EditorTools
{
    /// <summary>
    /// Adds "Convert ONNX → Sentis" to the BallDetector inspector.
    /// Works with exports of shape (1, 4 + classes, N): Training/train_yolox.py, or Ultralytics YOLOv8 / YOLO11 with nms=False.
    /// The generated model outputs (corners[N,4], classIds[N], scores[N]) — the format BallDetector expects.
    /// </summary>
    [CustomEditor(typeof(BallDetector))]
    public class BallDetectorEditor : Editor
    {
        private const string OnnxPrefKey = "BallHit.BallDetector.OnnxGuid";
        private const string OutputFolder = "Assets/[Project]/Models";

        private ModelAsset m_onnx;
        private string m_outputName = "ball_yolo";
        private bool m_quantize; // 8-bit weights break YOLOX-Nano: scores drop to 0
        private bool m_showConverter = true;

        private const string CocoModelPath = "Assets/PassthroughCameraApiSamples/MultiObjectDetection/SentisInference/Model/yolov9sentis.sentis";
        private const string CocoLabelsPath = "Assets/PassthroughCameraApiSamples/MultiObjectDetection/SentisInference/Model/SentisYoloClasses.txt";

        private void OnEnable()
        {
            var guid = EditorPrefs.GetString(OnnxPrefKey, "");
            if (!string.IsNullOrEmpty(guid))
            {
                m_onnx = AssetDatabase.LoadAssetAtPath<ModelAsset>(AssetDatabase.GUIDToAssetPath(guid));
            }
        }

        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();

            EditorGUILayout.Space(12);
            m_showConverter = EditorGUILayout.Foldout(m_showConverter, "Model converter (ONNX → Sentis)", true);
            if (!m_showConverter) return;

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.HelpBox(
                    "Train and export with Training/train_yolox.py (YOLOX, Apache-2.0).\n" +
                    "Drop the .onnx into the project, select it below and press Convert.",
                    MessageType.Info);

                EditorGUI.BeginChangeCheck();
                m_onnx = (ModelAsset)EditorGUILayout.ObjectField("ONNX model", m_onnx, typeof(ModelAsset), false);
                if (EditorGUI.EndChangeCheck())
                {
                    EditorPrefs.SetString(OnnxPrefKey, m_onnx != null ? AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(m_onnx)) : "");
                    if (m_onnx != null) m_outputName = Path.GetFileNameWithoutExtension(AssetDatabase.GetAssetPath(m_onnx));
                }
                m_outputName = EditorGUILayout.TextField("Output name", m_outputName);
                m_quantize = EditorGUILayout.Toggle(new GUIContent("Quantize weights (UInt8)", "Smaller file, but breaks YOLOX-Nano (scores drop to 0). Fine for YOLO11n."), m_quantize);

                using (new EditorGUI.DisabledScope(m_onnx == null || string.IsNullOrWhiteSpace(m_outputName)))
                {
                    if (GUILayout.Button("Convert and assign to this BallDetector", GUILayout.Height(28)))
                    {
                        Convert();
                    }
                }

                EditorGUILayout.Space(4);
                var current = serializedObject.FindProperty("m_model").objectReferenceValue;
                bool isCoco = current != null && AssetDatabase.GetAssetPath(current) == CocoModelPath;
                using (new EditorGUI.DisabledScope(isCoco))
                {
                    if (GUILayout.Button(isCoco ? "Original COCO model is already active" : "Use original COCO model (Meta sample)"))
                    {
                        AssignModel(
                            AssetDatabase.LoadAssetAtPath<ModelAsset>(CocoModelPath),
                            AssetDatabase.LoadAssetAtPath<TextAsset>(CocoLabelsPath),
                            new[] { 32, 47, 49 });
                        Debug.Log("[BallDetector] Switched to original COCO model (classes 32 sports ball, 47 apple, 49 orange).");
                    }
                }
            }

            // Status of the model that will run on the headset.
            EditorGUILayout.Space(4);
            serializedObject.Update();
            var model = serializedObject.FindProperty("m_model").objectReferenceValue;
            var ids = serializedObject.FindProperty("m_ballClassIds");
            var idList = new System.Text.StringBuilder();
            for (int i = 0; i < ids.arraySize; i++) idList.Append(i == 0 ? "" : ", ").Append(ids.GetArrayElementAtIndex(i).intValue);
            EditorGUILayout.HelpBox(
                $"Active model: {(model != null ? AssetDatabase.GetAssetPath(model) : "NONE")}\nBall class ids: {idList}",
                model != null ? MessageType.None : MessageType.Warning);
        }

        private void Convert()
        {
            var source = ModelLoader.Load(m_onnx);
            int classCount = -1;
            string outShapeText = "?";
            try
            {
                // Run one dummy inference to read the output shape (1, 4 + classes, N).
                int h = 640, w = 640;
                try { h = source.inputs[0].shape.Get(2); w = source.inputs[0].shape.Get(3); } catch { }
                if (h <= 0) h = 640;
                if (w <= 0) w = 640;
                using var worker = new Worker(source, BackendType.CPU);
                using var dummy = new Tensor<float>(new TensorShape(1, 3, h, w));
                worker.Schedule(dummy);
                var output0 = worker.PeekOutput(0);
                output0.CompleteAllPendingOperations();
                var shape = output0.shape;
                outShapeText = shape.ToString();
                if (shape.rank == 3) classCount = shape[1] - 4;
            }
            catch (System.Exception e)
            {
                Debug.LogException(e);
            }

            if (classCount <= 0)
            {
                EditorUtility.DisplayDialog("Unsupported model",
                    $"Expected output shape (1, 4 + classes, N) but got {outShapeText}.\nExport with Training/train_yolox.py.",
                    "OK");
                return;
            }

            var model = AddBoxDecoding(source);
            if (m_quantize) ModelQuantizer.QuantizeWeights(QuantizationType.Uint8, ref model);

            Directory.CreateDirectory(OutputFolder);
            string modelPath = $"{OutputFolder}/{m_outputName}.sentis";
            ModelWriter.Save(modelPath, model);

            // Labels: single-class → "ball"; multi-class → placeholders to edit.
            string labelsPath = $"{OutputFolder}/{m_outputName}_labels.txt";
            if (!File.Exists(labelsPath))
            {
                var lines = new string[classCount];
                for (int i = 0; i < classCount; i++) lines[i] = classCount == 1 ? "ball" : $"class{i}";
                File.WriteAllText(labelsPath, string.Join("\n", lines));
            }

            AssetDatabase.Refresh();

            var sentis = AssetDatabase.LoadAssetAtPath<ModelAsset>(modelPath);
            var labels = AssetDatabase.LoadAssetAtPath<TextAsset>(labelsPath);
            var ids = new int[classCount];
            for (int i = 0; i < classCount; i++) ids[i] = i;
            AssignModel(sentis, labels, ids);

            Debug.Log($"[BallDetector] Converted {AssetDatabase.GetAssetPath(m_onnx)} → {modelPath} ({classCount} class(es), input {source.inputs[0].shape}).");
            EditorUtility.DisplayDialog("Model converted",
                $"Saved {modelPath}\nClasses: {classCount}\nInput: {source.inputs[0].shape}\n\nAssigned to BallDetector (Ball Class Ids = 0..{classCount - 1}).",
                "OK");
        }

        /// <summary>Raw YOLO output (1, 4 + classes, N) to corners, class ids and scores.</summary>
        internal static Model AddBoxDecoding(Model source)
        {
            // Same post-processing as the Meta sample: centers → corners, best class + score per anchor.
            var graph = new FunctionalGraph();
            var input = graph.AddInput(source, 0);
            var centersToCorners = Functional.Constant(new TensorShape(4, 4), new[]
            {
                1f, 0f, 1f, 0f,
                0f, 1f, 0f, 1f,
                -0.5f, 0f, 0.5f, 0f,
                0f, -0.5f, 0f, 0.5f
            });
            var output = Functional.Forward(source, input)[0];          // (1, 4+C, N)
            var boxes = output[0, ..4, ..].Transpose(0, 1);              // (N, 4)
            var classScores = output[0, 4.., ..].Transpose(0, 1);       // (N, C)
            var scores = Functional.ReduceMax(classScores, 1);           // (N)
            var classIds = Functional.ArgMax(classScores, 1);            // (N)
            var corners = Functional.MatMul(boxes, centersToCorners);    // (N, 4)
            return graph.Compile(corners, classIds, scores);
        }

        private void AssignModel(ModelAsset model, TextAsset labels, int[] classIds)
        {
            serializedObject.Update();
            serializedObject.FindProperty("m_model").objectReferenceValue = model;
            serializedObject.FindProperty("m_labels").objectReferenceValue = labels;
            var ids = serializedObject.FindProperty("m_ballClassIds");
            ids.arraySize = classIds.Length;
            for (int i = 0; i < classIds.Length; i++) ids.GetArrayElementAtIndex(i).intValue = classIds[i];
            serializedObject.ApplyModifiedProperties();
            EditorUtility.SetDirty(target);
        }
    }
}
