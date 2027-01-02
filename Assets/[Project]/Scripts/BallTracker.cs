using System;
using System.Collections.Generic;
using Meta.XR;
using UnityEngine;

namespace BallHit
{
    /// <summary>
    /// Turns detections into a 3D ball position.
    /// Before locking it follows the "focus" ball (closest to the view center) and measures its size and color.
    /// After <see cref="Lock"/> it only follows detections that match the locked ball.
    /// </summary>
    public class BallTracker : MonoBehaviour
    {
        [SerializeField] private BallDetector m_detector;
        [SerializeField] private EnvironmentRaycastManager m_environmentRaycast;

        [Header("Size")]
        [Tooltip("Used when the size can't be measured during locking.")]
        [SerializeField] private float m_defaultDiameter = 0.2f;
        [SerializeField] private Vector2 m_diameterRange = new Vector2(0.04f, 0.45f);

        [Header("Lock / focus")]
        [Tooltip("Focus ball must be within this distance of the view center (viewport units).")]
        [SerializeField] private float m_focusMaxCenterDistance = 0.35f;
        [SerializeField] private int m_lockSampleCount = 6;
        [SerializeField] private float m_focusTimeout = 0.6f;

        [Header("Matching after lock")]
        [Tooltip("Max color difference (chromaticity + brightness) to accept a detection as the locked ball.")]
        [SerializeField] private float m_maxColorDistance = 0.18f;
        [Tooltip("If true, the YOLO class must match the locked class. Off by default because YOLO swaps sports ball/orange.")]
        [SerializeField] private bool m_requireSameClass = false;
        [Tooltip("Reject detections that jump further than this (m) from the predicted position.")]
        [SerializeField] private float m_maxJump = 2.0f;
        [SerializeField] private float m_trackingTimeout = 0.4f;

        public bool IsLocked { get; private set; }
        public int LockedClassId { get; private set; } = -1;
        public Color LockedColor { get; private set; } = Color.white;
        public float LockedDiameter { get; private set; }

        public bool HasFocus => Time.time - m_focusTime < m_focusTimeout;
        public Vector3 FocusPosition { get; private set; }
        public float FocusDiameter { get; private set; }
        public int FocusClassId { get; private set; } = -1;
        public Color FocusColor { get; private set; }
        public int FocusSampleCount => m_samples.Count;

        public bool IsTracking => IsLocked && Time.time - LastSeenTime < m_trackingTimeout;
        public float LastSeenTime { get; private set; } = -10f;
        public Vector3 LastPosition { get; private set; }

        /// <summary>World position of the locked ball and the time it was observed.</summary>
        public event Action<Vector3, float> OnBallObserved;
        public event Action<bool> OnLockChanged;
        public event Action OnMotionReset;

        public BallDetector Detector => m_detector;

        private struct FocusSample { public Color Color; public float Diameter; public bool HasDiameter; public int ClassId; }
        private readonly Queue<FocusSample> m_samples = new();
        private float m_focusTime = -10f;
        private float m_nextFocusLog;
        private Vector3 m_lastVelocity;

        private void OnEnable() => m_detector.OnDetections += HandleDetections;
        private void OnDisable() => m_detector.OnDetections -= HandleDetections;

        /// <summary>Locks the ball currently in focus. Returns false if no ball is in focus.</summary>
        public bool Lock()
        {
            if (!HasFocus || m_samples.Count == 0) return false;

            float r = 0, g = 0, b = 0, d = 0; int dn = 0;
            var classVotes = new Dictionary<int, int>();
            foreach (var s in m_samples)
            {
                r += s.Color.r; g += s.Color.g; b += s.Color.b;
                if (s.HasDiameter) { d += s.Diameter; dn++; }
                classVotes.TryGetValue(s.ClassId, out int v);
                classVotes[s.ClassId] = v + 1;
            }
            int n = m_samples.Count;
            LockedColor = new Color(r / n, g / n, b / n, 1f);
            LockedDiameter = dn > 0 ? Mathf.Clamp(d / dn, m_diameterRange.x, m_diameterRange.y) : m_defaultDiameter;

            int best = -1, bestVotes = -1;
            foreach (var kv in classVotes)
            {
                if (kv.Value > bestVotes) { best = kv.Key; bestVotes = kv.Value; }
            }
            LockedClassId = best;

            IsLocked = true;
            LastSeenTime = -10f;
            m_lastVelocity = Vector3.zero;
            Debug.Log($"[BallTracker] Locked ball: class={m_detector.GetLabel(LockedClassId)} diameter={LockedDiameter:0.000}m color={LockedColor}");
            OnLockChanged?.Invoke(true);
            return true;
        }

        public void Unlock()
        {
            IsLocked = false;
            LockedClassId = -1;
            m_samples.Clear();
            OnLockChanged?.Invoke(false);
        }

        /// <summary>Forgets position history but keeps the lock, so old samples can't create a false velocity or hit.</summary>
        public void ResetMotion()
        {
            LastSeenTime = -10f;
            m_lastVelocity = Vector3.zero;
            OnMotionReset?.Invoke();
        }

        private void HandleDetections(List<BallDetection> detections, Pose cameraPose)
        {
            if (Time.timeScale == 0f) return; // paused
            if (IsLocked) TrackLocked(detections, cameraPose);
            else UpdateFocus(detections, cameraPose);
        }

        // ---------- Before lock: follow the ball closest to the view center ----------

        private void UpdateFocus(List<BallDetection> detections, Pose cameraPose)
        {
            int bestIndex = -1;
            float bestDist = m_focusMaxCenterDistance;
            for (int i = 0; i < detections.Count; i++)
            {
                float dist = Vector2.Distance(detections[i].ViewportRect.center, new Vector2(0.5f, 0.5f));
                if (dist < bestDist) { bestDist = dist; bestIndex = i; }
            }
            if (bestIndex < 0) return;

            var det = detections[bestIndex];
            var cam = m_detector.CameraAccess;
            var centerRay = cam.ViewportPointToRay(det.ViewportRect.center, cameraPose);
            float angularRadius = 0.5f * AngularSize(det, cameraPose, useMin: !det.TouchesEdge);

            // Measure size: depth raycast hits the ball surface (ball is held close to the headset).
            bool hasDiameter = false;
            float diameter = FocusDiameter > 0 ? FocusDiameter : m_defaultDiameter;
            if (m_environmentRaycast != null && EnvironmentRaycastManager.IsSupported &&
                m_environmentRaycast.Raycast(centerRay, out var hit, 5f))
            {
                float surfaceDist = Vector3.Distance(centerRay.origin, hit.point);
                float s = Mathf.Sin(angularRadius);
                if (s > 0f && s < 0.95f)
                {
                    float radius = surfaceDist * s / (1f - s);
                    diameter = 2f * radius;
                    hasDiameter = !det.TouchesEdge && diameter > m_diameterRange.x && diameter < m_diameterRange.y;
                }
            }
            diameter = Mathf.Clamp(diameter, m_diameterRange.x, m_diameterRange.y);

            var position = centerRay.GetPoint(DistanceFromSize(diameter, angularRadius));

            // A different ball came into focus: restart the averaging.
            if (HasFocus && Vector3.Distance(position, FocusPosition) > 0.35f)
            {
                m_samples.Clear();
            }

            m_samples.Enqueue(new FocusSample { Color = det.MeanColor, Diameter = diameter, HasDiameter = hasDiameter, ClassId = det.ClassId });
            while (m_samples.Count > m_lockSampleCount) m_samples.Dequeue();

            if (Time.time >= m_nextFocusLog)
            {
                m_nextFocusLog = Time.time + 2f;
                // The ball is near the view center here, so a large angle means the 3D position is wrong.
                var head = Camera.main != null ? Camera.main.transform : null;
                float angle = head != null ? Vector3.Angle(head.forward, position - head.position) : -1f;
                Debug.Log($"[BallTracker] Focus ball: {angle:F0} deg from view center, {Vector3.Distance(centerRay.origin, position):F2} m, diameter {diameter:F2} m");
            }

            FocusPosition = position;
            FocusDiameter = diameter;
            FocusClassId = det.ClassId;
            FocusColor = det.MeanColor;
            m_focusTime = Time.time;
        }

        // ---------- After lock: follow only the locked ball ----------

        private void TrackLocked(List<BallDetection> detections, Pose cameraPose)
        {
            bool recentlySeen = Time.time - LastSeenTime < m_trackingTimeout;
            Vector3 predicted = LastPosition + m_lastVelocity * Mathf.Clamp(Time.time - LastSeenTime, 0f, 0.3f);

            int bestIndex = -1;
            float bestScore = float.MaxValue;
            Vector3 bestPos = default;

            for (int i = 0; i < detections.Count; i++)
            {
                var det = detections[i];
                if (m_requireSameClass && det.ClassId != LockedClassId) continue;

                float colorDist = ColorDistance(det.MeanColor, LockedColor);
                if (colorDist > m_maxColorDistance) continue;

                var pos = EstimatePosition(det, cameraPose);
                float jump = recentlySeen ? Vector3.Distance(pos, predicted) : 0f;
                if (jump > m_maxJump) continue;

                float score = colorDist + 0.15f * jump + (det.ClassId == LockedClassId ? 0f : 0.03f);
                if (score < bestScore) { bestScore = score; bestIndex = i; bestPos = pos; }
            }

            if (bestIndex < 0) return;

            float now = Time.time;
            if (recentlySeen)
            {
                float dt = now - LastSeenTime;
                if (dt > 0f) m_lastVelocity = Vector3.Lerp(m_lastVelocity, (bestPos - LastPosition) / dt, 0.5f);
            }
            else
            {
                m_lastVelocity = Vector3.zero;
            }

            LastPosition = bestPos;
            LastSeenTime = now;
            OnBallObserved?.Invoke(bestPos, now);
        }

        private Vector3 EstimatePosition(BallDetection det, Pose cameraPose)
        {
            var ray = m_detector.CameraAccess.ViewportPointToRay(det.ViewportRect.center, cameraPose);
            // Motion blur stretches the box along the motion, so the smaller side is the better size estimate.
            float angularRadius = 0.5f * AngularSize(det, cameraPose, useMin: !det.TouchesEdge);
            return ray.GetPoint(DistanceFromSize(LockedDiameter, angularRadius));
        }

        private static float DistanceFromSize(float diameter, float angularRadius)
        {
            float s = Mathf.Sin(Mathf.Max(angularRadius, 0.002f));
            return Mathf.Clamp(0.5f * diameter / s, 0.15f, 8f);
        }

        /// <summary>Angular size (radians) of the box, using width or height.</summary>
        private float AngularSize(BallDetection det, Pose cameraPose, bool useMin)
        {
            var cam = m_detector.CameraAccess;
            var r = det.ViewportRect;
            float cy = r.center.y, cx = r.center.x;
            float w = Vector3.Angle(cam.ViewportPointToRay(new Vector2(r.xMin, cy), cameraPose).direction,
                                    cam.ViewportPointToRay(new Vector2(r.xMax, cy), cameraPose).direction);
            float h = Vector3.Angle(cam.ViewportPointToRay(new Vector2(cx, r.yMin), cameraPose).direction,
                                    cam.ViewportPointToRay(new Vector2(cx, r.yMax), cameraPose).direction);
            return Mathf.Deg2Rad * (useMin ? Mathf.Min(w, h) : Mathf.Max(w, h));
        }

        /// <summary>Lighting-tolerant color difference: mostly chromaticity, a bit of brightness.</summary>
        public static float ColorDistance(Color a, Color b)
        {
            float sa = a.r + a.g + a.b + 1e-4f, sb = b.r + b.g + b.b + 1e-4f;
            var ca = new Vector2(a.r / sa, a.g / sa);
            var cb = new Vector2(b.r / sb, b.g / sb);
            float chroma = Vector2.Distance(ca, cb);
            float brightness = Mathf.Abs(sa - sb) / 3f;
            return chroma + 0.25f * brightness;
        }
    }
}
