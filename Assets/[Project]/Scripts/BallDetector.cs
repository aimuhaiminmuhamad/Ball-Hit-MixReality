using System;
using System.Collections;
using System.Collections.Generic;
using Meta.XR;
using Unity.InferenceEngine;
using UnityEngine;
using UnityEngine.Rendering;

namespace BallHit
{
    /// <summary>One ball-like detection from a camera frame.</summary>
    public struct BallDetection
    {
        public int ClassId;
        public float Score;
        /// <summary>Bounding box in passthrough-camera viewport space (0..1, origin bottom-left).</summary>
        public Rect ViewportRect;
        /// <summary>Average color around the box center.</summary>
        public Color MeanColor;
        /// <summary>True when the box touches the image border (ball partly out of frame).</summary>
        public bool TouchesEdge;
    }

    /// <summary>
    /// Runs the YOLO model from the MultiObjectDetection sample on the passthrough camera
    /// and reports ball-like detections (with a color sample) every inference.
    /// </summary>
    public class BallDetector : MonoBehaviour
    {
        [SerializeField] private PassthroughCameraAccess m_cameraAccess;

        [Header("Model")]
        [SerializeField] private BackendType m_backend = BackendType.GPUCompute;
        [SerializeField] private ModelAsset m_model;
        [SerializeField] private TextAsset m_labels;
        [SerializeField, Range(0, 1)] private float m_scoreThreshold = 0.25f;
        [SerializeField, Range(0, 1)] private float m_iouThreshold = 0.5f;

        [Header("Ball classes (COCO ids)")]
        [Tooltip("32 = sports ball, 47 = apple, 49 = orange. YOLO often labels round balls as orange/apple.")]
        [SerializeField] private int[] m_ballClassIds = { 32, 47, 49 };

        [Header("Color sampling")]
        [SerializeField] private int m_colorSampleWidth = 96;

        /// <summary>Fired after every inference. Pose = camera pose when the frame was captured.</summary>
        public event Action<List<BallDetection>, Pose> OnDetections;
        /// <summary>Fired with the camera texture an inference is about to use. The next <see cref="OnDetections"/> belongs to this frame.</summary>
        public event Action<Texture> OnFrameStarted;

        public bool IsReady { get; private set; }
        public bool IsRunning { get; set; } = true;
        public float InferenceHz { get; private set; }
        public string[] Labels { get; private set; } = Array.Empty<string>();
        public PassthroughCameraAccess CameraAccess => m_cameraAccess;
        /// <summary>Detections from the latest inference (do not keep a reference; copy if needed).</summary>
        public IReadOnlyList<BallDetection> LatestDetections => m_results;
        /// <summary>Time.time when <see cref="LatestDetections"/> was produced.</summary>
        public float LatestDetectionTime { get; private set; } = -10f;

        private Worker m_worker;
        private Vector2Int m_inputSize;
        private RenderTexture m_colorRT;
        private Color32[] m_colorBuffer;
        private bool m_hasColors;
        private Transform m_trackingSpace;
        private float m_nextLog;
        private int m_logFrames, m_logFramesWithBall;
        private readonly List<BallDetection> m_results = new();
        private readonly List<int> m_candidates = new();

        public string GetLabel(int classId) =>
            classId >= 0 && classId < Labels.Length ? Labels[classId].Trim() : $"class {classId}";

        private IEnumerator Start()
        {
            if (m_labels != null)
            {
                Labels = m_labels.text.Split('\n');
            }

            var model = ModelLoader.Load(m_model);
            var shape = model.inputs[0].shape;
            m_inputSize = new Vector2Int(shape.Get(3), shape.Get(2));
            m_worker = new Worker(model, m_backend);

            while (!m_cameraAccess.IsPlaying)
            {
                yield return null;
            }

            var res = m_cameraAccess.CurrentResolution;
            int w = Mathf.Max(8, m_colorSampleWidth);
            int h = Mathf.Max(8, Mathf.RoundToInt(w * res.y / (float)res.x));
            m_colorRT = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32);
            m_colorRT.Create();
            m_colorBuffer = new Color32[w * h];

            IsReady = true;
            float last = Time.realtimeSinceStartup;

            while (true)
            {
                if (!IsRunning || !m_cameraAccess.IsPlaying)
                {
                    yield return null;
                    continue;
                }

                yield return RunInference();

                float now = Time.realtimeSinceStartup;
                float dt = now - last;
                last = now;
                if (dt > 0f)
                {
                    InferenceHz = Mathf.Lerp(InferenceHz, 1f / dt, 0.2f);
                }

                m_logFrames++;
                if (m_results.Count > 0) m_logFramesWithBall++;
                if (now >= m_nextLog)
                {
                    Debug.Log($"[BallDetector] {InferenceHz:F1} Hz, ball seen in {m_logFramesWithBall}/{m_logFrames} frames, colors {(m_hasColors ? "ok" : "MISSING")}, " +
                              $"tracking space {(m_trackingSpace != null ? m_trackingSpace.position.ToString("F2") + " yaw " + m_trackingSpace.eulerAngles.y.ToString("F0") : "none")}");
                    m_nextLog = now + 5f;
                    m_logFrames = m_logFramesWithBall = 0;
                }
            }
        }

        private void OnDestroy()
        {
            if (m_worker != null)
            {
                m_worker.PeekOutput(0)?.CompleteAllPendingOperations();
                m_worker.PeekOutput(1)?.CompleteAllPendingOperations();
                m_worker.PeekOutput(2)?.CompleteAllPendingOperations();
                m_worker.Dispose();
            }
            if (m_colorRT != null)
            {
                m_colorRT.Release();
                Destroy(m_colorRT);
            }
        }

        /// <summary>
        /// Despite its docs, GetCameraPose() is relative to the tracking space. That only equals world space until
        /// MRUK's world lock moves the tracking space, which happens as soon as a room scan is loaded.
        /// </summary>
        private Pose GetWorldCameraPose()
        {
            var pose = m_cameraAccess.GetCameraPose();
            if (m_trackingSpace == null)
            {
                var rig = FindFirstObjectByType<OVRCameraRig>();
                if (rig != null) m_trackingSpace = rig.trackingSpace;
            }
            return m_trackingSpace == null
                ? pose
                : new Pose(m_trackingSpace.TransformPoint(pose.position), m_trackingSpace.rotation * pose.rotation);
        }

        private IEnumerator RunInference()
        {
            var cameraPose = GetWorldCameraPose();
            var texture = m_cameraAccess.GetTexture();
            if (texture == null)
            {
                yield return null;
                yield break;
            }

            OnFrameStarted?.Invoke(texture);

            // Small copy of the frame for color sampling (read back asynchronously).
            Graphics.Blit(texture, m_colorRT);
            // Copy in the callback: the data is gone a frame later, long before the inference finishes.
            bool colorDone = false;
            AsyncGPUReadback.Request(m_colorRT, 0, TextureFormat.RGBA32, request =>
            {
                colorDone = true;
                m_hasColors = !request.hasError;
                if (m_hasColors) request.GetData<Color32>().CopyTo(m_colorBuffer);
            });

            using var input = new Tensor<float>(new TensorShape(1, 3, m_inputSize.y, m_inputSize.x));
            TextureConverter.ToTensor(texture, input, new TextureTransform());
            m_worker.Schedule(input);

            var boxesAwaiter = (m_worker.PeekOutput(0) as Tensor<float>).ReadbackAndCloneAsync().GetAwaiter();
            while (!boxesAwaiter.IsCompleted) yield return null;
            using var boxes = boxesAwaiter.GetResult();

            var classAwaiter = (m_worker.PeekOutput(1) as Tensor<int>).ReadbackAndCloneAsync().GetAwaiter();
            while (!classAwaiter.IsCompleted) yield return null;
            using var classIds = classAwaiter.GetResult();

            var scoreAwaiter = (m_worker.PeekOutput(2) as Tensor<float>).ReadbackAndCloneAsync().GetAwaiter();
            while (!scoreAwaiter.IsCompleted) yield return null;
            using var scores = scoreAwaiter.GetResult();

            while (!colorDone) yield return null;

            m_results.Clear();
            int count = Mathf.Min(boxes.shape[0], Mathf.Min(classIds.shape[0], scores.shape[0]));

            m_candidates.Clear();
            for (int i = 0; i < count; i++)
            {
                if (scores[i] >= m_scoreThreshold && IsBallClass(classIds[i]))
                {
                    m_candidates.Add(i);
                }
            }
            m_candidates.Sort((a, b) => scores[b].CompareTo(scores[a]));

            var suppressed = new bool[m_candidates.Count];
            for (int ci = 0; ci < m_candidates.Count; ci++)
            {
                if (suppressed[ci]) continue;
                int i = m_candidates[ci];
                var box = new Vector4(boxes[i, 0], boxes[i, 1], boxes[i, 2], boxes[i, 3]);

                for (int cj = ci + 1; cj < m_candidates.Count; cj++)
                {
                    if (suppressed[cj]) continue;
                    int j = m_candidates[cj];
                    var other = new Vector4(boxes[j, 0], boxes[j, 1], boxes[j, 2], boxes[j, 3]);
                    if (IoU(box, other) > m_iouThreshold) suppressed[cj] = true;
                }

                m_results.Add(ToDetection(classIds[i], scores[i], box));
            }

            LatestDetectionTime = Time.time;
            OnDetections?.Invoke(m_results, cameraPose);
        }

        private bool IsBallClass(int classId)
        {
            foreach (var id in m_ballClassIds)
            {
                if (id == classId) return true;
            }
            return false;
        }

        private BallDetection ToDetection(int classId, float score, Vector4 box)
        {
            // Model boxes: (x1, y1, x2, y2) in input pixels, origin top-left.
            float nx1 = Mathf.Clamp01(box.x / m_inputSize.x);
            float ny1 = Mathf.Clamp01(box.y / m_inputSize.y);
            float nx2 = Mathf.Clamp01(box.z / m_inputSize.x);
            float ny2 = Mathf.Clamp01(box.w / m_inputSize.y);

            var rect = new Rect(nx1, 1f - ny2, nx2 - nx1, ny2 - ny1);
            const float edge = 0.01f;
            return new BallDetection
            {
                ClassId = classId,
                Score = score,
                ViewportRect = rect,
                TouchesEdge = nx1 < edge || ny1 < edge || nx2 > 1f - edge || ny2 > 1f - edge,
                MeanColor = SampleColor(rect)
            };
        }

        private Color SampleColor(Rect viewportRect)
        {
            if (!m_hasColors) return Color.gray;

            int w = m_colorRT.width, h = m_colorRT.height;
            int cx = Mathf.Clamp(Mathf.RoundToInt(viewportRect.center.x * w), 0, w - 1);
            int cy = Mathf.Clamp(Mathf.RoundToInt(viewportRect.center.y * h), 0, h - 1);
            int r = Mathf.Max(1, Mathf.RoundToInt(0.25f * Mathf.Min(viewportRect.width * w, viewportRect.height * h)));

            float sr = 0, sg = 0, sb = 0; int n = 0;
            for (int y = cy - r; y <= cy + r; y++)
            {
                if (y < 0 || y >= h) continue;
                for (int x = cx - r; x <= cx + r; x++)
                {
                    if (x < 0 || x >= w) continue;
                    var c = m_colorBuffer[y * w + x];
                    sr += c.r; sg += c.g; sb += c.b; n++;
                }
            }
            if (n == 0) return Color.gray;
            return new Color(sr / (255f * n), sg / (255f * n), sb / (255f * n), 1f);
        }

        private static float IoU(Vector4 a, Vector4 b)
        {
            float x1 = Mathf.Max(a.x, b.x), y1 = Mathf.Max(a.y, b.y);
            float x2 = Mathf.Min(a.z, b.z), y2 = Mathf.Min(a.w, b.w);
            float inter = Mathf.Max(0, x2 - x1) * Mathf.Max(0, y2 - y1);
            float union = (a.z - a.x) * (a.w - a.y) + (b.z - b.x) * (b.w - b.y) - inter;
            return union <= 0f ? 0f : inter / union;
        }
    }
}
