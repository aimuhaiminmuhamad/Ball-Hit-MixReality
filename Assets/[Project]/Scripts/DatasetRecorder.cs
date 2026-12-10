using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Meta.XR;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;

namespace BallHit
{
    /// <summary>
    /// Records full-resolution passthrough camera frames on the headset for training a ball-only YOLO model.
    /// X = save one frame, Y = toggle auto capture.
    /// Output (YOLO format), per session, in {persistentDataPath}/BallDataset/{yyyyMMdd_HHmmss}/:
    ///   images/frame_00000.jpg + labels/frame_00000.txt   ball detected: draft labels, review them!
    ///   unlabeled/frame_00001.jpg                         no detection for this frame: label by hand
    /// Undetected frames stay out of images/ because YOLO reads a missing or empty label as "no ball here".
    /// Pull with: adb pull /sdcard/Android/data/{package}/files/BallDataset
    /// </summary>
    public class DatasetRecorder : MonoBehaviour
    {
        [SerializeField] private PassthroughCameraAccess m_cameraAccess;
        [SerializeField] private BallDetector m_detector;

        [Header("Enable")]
        [Tooltip("Turn off for release builds.")]
        [SerializeField] private bool m_enableRecorder = true;

        [Header("Controls (left controller)")]
        [SerializeField] private OVRInput.RawButton m_captureButton = OVRInput.RawButton.X;
        [SerializeField] private OVRInput.RawButton m_autoToggleButton = OVRInput.RawButton.Y;
        [SerializeField] private float m_autoInterval = 0.5f;

        [Header("Output")]
        [SerializeField] private string m_folderName = "BallDataset";
        [SerializeField, Range(50, 100)] private int m_jpgQuality = 90;
        [Tooltip("Write YOLO .txt labels from the current detector (class 0). They are drafts: review/fix them in Roboflow or CVAT.")]
        [SerializeField] private bool m_writeDraftLabels = true;
        [Tooltip("Wait at most this long (s) for the detector to start on a new frame, so the label matches the photo. After that the photo is saved unlabeled.")]
        [SerializeField] private float m_maxLabelWait = 0.3f;
        [SerializeField] private int m_maxPendingReadbacks = 3;

        [Header("UI")]
        [SerializeField] private TMP_Text m_status;
        [SerializeField] private GameObject m_statusRoot;

        public int SavedCount { get; private set; }
        public int LabeledCount { get; private set; }
        public string SessionFolder { get; private set; }
        public bool AutoCapture { get; private set; }

        /// <summary>One photo, complete once both its pixels and its labels are known.</summary>
        private class Shot
        {
            public int Index;
            public byte[] Jpg;
            public bool LabelsDone;
            public List<BallDetection> Labels;
        }

        private int m_pending;
        private float m_nextAuto;
        private float m_flashUntil;
        private float m_requestedAt = -1f; // < 0: no capture is waiting for the detector
        private Shot m_awaitingLabels;
        private string m_imagesDir, m_labelsDir, m_unlabeledDir;

        private bool CanLabel => m_writeDraftLabels && m_detector != null && m_detector.IsReady && m_detector.IsRunning;

        private void Awake()
        {
            if (!m_enableRecorder)
            {
                if (m_statusRoot != null) m_statusRoot.SetActive(false);
                enabled = false;
                return;
            }

            SessionFolder = Path.Combine(Application.persistentDataPath, m_folderName, DateTime.Now.ToString("yyyyMMdd_HHmmss"));
            m_imagesDir = Path.Combine(SessionFolder, "images");
            m_labelsDir = Path.Combine(SessionFolder, "labels");
            m_unlabeledDir = Path.Combine(SessionFolder, "unlabeled");
            Directory.CreateDirectory(m_imagesDir);
            Directory.CreateDirectory(m_labelsDir);
            Directory.CreateDirectory(m_unlabeledDir);
            File.WriteAllText(Path.Combine(SessionFolder, "classes.txt"), "ball\n");
            Debug.Log($"[DatasetRecorder] Saving frames to {SessionFolder}");
        }

        private void OnEnable()
        {
            if (m_detector == null) return;
            m_detector.OnFrameStarted += HandleFrameStarted;
            m_detector.OnDetections += HandleDetections;
        }

        private void OnDisable()
        {
            if (m_detector == null) return;
            m_detector.OnFrameStarted -= HandleFrameStarted;
            m_detector.OnDetections -= HandleDetections;
        }

        private void Update()
        {
            UpdateStatus();
            if (!m_cameraAccess.IsPlaying) return;

            if (OVRInput.GetDown(m_autoToggleButton))
            {
                AutoCapture = !AutoCapture;
                m_nextAuto = Time.time;
            }

            if (OVRInput.GetDown(m_captureButton))
            {
                Capture();
            }
            else if (AutoCapture && Time.time >= m_nextAuto)
            {
                m_nextAuto = Time.time + m_autoInterval;
                Capture();
            }

            // Detector too slow to pick up this photo: save it now, without labels.
            if (m_requestedAt >= 0f && Time.time - m_requestedAt > m_maxLabelWait)
            {
                m_requestedAt = -1f;
                TakeShot(m_cameraAccess.GetTexture(), false);
            }
        }

        /// <summary>Saves a camera frame: the one the detector analyses next, so the draft label matches the photo.</summary>
        public void Capture()
        {
            if (m_requestedAt >= 0f || m_pending >= m_maxPendingReadbacks) return;
            if (CanLabel)
            {
                m_requestedAt = Time.time;
            }
            else
            {
                TakeShot(m_cameraAccess.GetTexture(), false);
            }
        }

        private void HandleFrameStarted(Texture texture)
        {
            if (m_requestedAt < 0f) return;
            m_requestedAt = -1f;
            TakeShot(texture, true);
        }

        private void HandleDetections(List<BallDetection> detections, Pose cameraPose)
        {
            if (m_awaitingLabels == null) return;
            var shot = m_awaitingLabels;
            m_awaitingLabels = null;
            shot.Labels = new List<BallDetection>(detections);
            shot.LabelsDone = true;
            SaveIfComplete(shot);
        }

        private void TakeShot(Texture texture, bool waitForLabels)
        {
            if (texture == null) return;

            var shot = new Shot { Index = SavedCount++, LabelsDone = !waitForLabels };
            if (waitForLabels) m_awaitingLabels = shot;

            int w = texture.width, h = texture.height;
            m_pending++;
            AsyncGPUReadback.Request(texture, 0, TextureFormat.RGBA32, request => OnReadback(request, w, h, shot));
        }

        private void OnReadback(AsyncGPUReadbackRequest request, int width, int height, Shot shot)
        {
            m_pending--;
            if (request.hasError)
            {
                if (m_awaitingLabels == shot) m_awaitingLabels = null;
                Debug.LogWarning("[DatasetRecorder] GPU readback failed");
                return;
            }

            var tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
            tex.LoadRawTextureData(request.GetData<byte>());
            tex.Apply(false);
            shot.Jpg = tex.EncodeToJPG(m_jpgQuality);
            Destroy(tex);

            m_flashUntil = Time.time + 0.15f;
            SaveIfComplete(shot);
        }

        private void SaveIfComplete(Shot shot)
        {
            if (shot.Jpg == null || !shot.LabelsDone) return;

            bool labeled = shot.Labels != null && shot.Labels.Count > 0;
            if (labeled) LabeledCount++;

            string name = $"frame_{shot.Index:00000}";
            byte[] jpg = shot.Jpg;
            string imagePath = Path.Combine(labeled ? m_imagesDir : m_unlabeledDir, name + ".jpg");
            string labelPath = Path.Combine(m_labelsDir, name + ".txt");
            string labelText = labeled ? BuildYoloLabel(shot.Labels) : null;

            string result = shot.Labels == null ? "not analysed" : $"{shot.Labels.Count} ball(s)";
            Debug.Log($"[DatasetRecorder] {name}: {result}, detector {(m_detector != null ? m_detector.InferenceHz : 0f):F1} Hz");

            Task.Run(() =>
            {
                try
                {
                    // Label first: an image must never end up in images/ without its label.
                    if (labelText != null) File.WriteAllText(labelPath, labelText);
                    File.WriteAllBytes(imagePath, jpg);
                }
                catch (Exception e)
                {
                    Debug.LogError($"[DatasetRecorder] Write failed: {e.Message}");
                }
            });
        }

        /// <summary>YOLO format: "class cx cy w h", normalized, origin top-left.</summary>
        private static string BuildYoloLabel(List<BallDetection> detections)
        {
            var sb = new StringBuilder();
            foreach (var d in detections)
            {
                var r = d.ViewportRect;
                float cx = r.center.x;
                float cy = 1f - r.center.y; // viewport is bottom-left origin, YOLO is top-left
                sb.Append(string.Format(CultureInfo.InvariantCulture, "0 {0:F6} {1:F6} {2:F6} {3:F6}\n", cx, cy, r.width, r.height));
            }
            return sb.ToString();
        }

        private void UpdateStatus()
        {
            if (m_status == null) return;
            float hz = m_detector != null ? m_detector.InferenceHz : 0f;
            m_status.text = $"<b>DATASET REC</b>  {hz:F1} Hz\nX: photo   Y: auto {(AutoCapture ? "<color=#ff5555>ON</color>" : "off")}\nSaved: {SavedCount}  Labeled: {LabeledCount}";
            m_status.color = Time.time < m_flashUntil ? new Color(1f, 0.9f, 0.3f) : Color.white;
        }
    }
}
