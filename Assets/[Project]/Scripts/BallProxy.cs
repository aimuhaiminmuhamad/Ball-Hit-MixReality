using UnityEngine;

namespace BallHit
{
    /// <summary>
    /// Invisible (or debug-visible) physics stand-in for the real ball.
    /// Kinematic rigidbody + trigger sphere that follows the tracked position with prediction.
    /// </summary>
    [RequireComponent(typeof(Rigidbody), typeof(SphereCollider))]
    public class BallProxy : MonoBehaviour
    {
        [SerializeField] private BallTracker m_tracker;
        [Tooltip("Extra look-ahead to hide camera + inference latency (s).")]
        [SerializeField] private float m_predictTime = 0.08f;
        [SerializeField] private float m_maxExtrapolation = 0.25f;
        [SerializeField] private float m_lostTimeout = 0.35f;
        [Tooltip("Collider is slightly larger than the real ball so hits feel fair despite latency.")]
        [SerializeField] private float m_radiusMultiplier = 1.3f;
        [SerializeField] private float m_followSharpness = 30f;
        [SerializeField, Range(0, 1)] private float m_velocitySmoothing = 0.5f;
        [SerializeField] private float m_maxSpeed = 15f;

        [Header("Debug")]
        [SerializeField] private Transform m_debugVisual;
        [SerializeField] private bool m_showDebugVisual = true;

        public bool IsActive { get; private set; }
        public Vector3 Velocity => m_velocity;

        private Rigidbody m_rb;
        private SphereCollider m_collider;
        private Vector3 m_lastObsPos;
        private float m_lastObsTime = -10f;
        private Vector3 m_velocity;

        private void Awake()
        {
            m_rb = GetComponent<Rigidbody>();
            m_rb.isKinematic = true;
            m_rb.useGravity = false;
            m_rb.interpolation = RigidbodyInterpolation.Interpolate;
            m_rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;

            m_collider = GetComponent<SphereCollider>();
            m_collider.isTrigger = true;
            SetActive(false);
        }

        private void OnEnable()
        {
            m_tracker.OnBallObserved += HandleObservation;
            m_tracker.OnMotionReset += HandleMotionReset;
        }

        private void OnDisable()
        {
            m_tracker.OnBallObserved -= HandleObservation;
            m_tracker.OnMotionReset -= HandleMotionReset;
        }

        private void HandleMotionReset()
        {
            m_lastObsTime = -10f; // the next sighting snaps instead of sweeping across the room
            m_velocity = Vector3.zero;
            SetActive(false);
        }

        private void HandleObservation(Vector3 position, float time)
        {
            float dt = time - m_lastObsTime;
            if (dt > 0f && dt < m_lostTimeout)
            {
                var v = Vector3.ClampMagnitude((position - m_lastObsPos) / dt, m_maxSpeed);
                m_velocity = Vector3.Lerp(m_velocity, v, 1f - m_velocitySmoothing);
            }
            else
            {
                // First sighting after being lost: snap.
                m_velocity = Vector3.zero;
                m_rb.position = position;
                transform.position = position;
            }
            m_lastObsPos = position;
            m_lastObsTime = time;
        }

        private void FixedUpdate()
        {
            bool active = m_tracker.IsLocked && Time.time - m_lastObsTime < m_lostTimeout;
            SetActive(active);
            if (!active) return;

            float diameter = m_tracker.LockedDiameter;
            m_collider.radius = 0.5f * diameter * m_radiusMultiplier;
            if (m_debugVisual != null) m_debugVisual.localScale = Vector3.one * diameter;

            float ahead = Mathf.Min(Time.time - m_lastObsTime + m_predictTime, m_maxExtrapolation);
            var target = m_lastObsPos + m_velocity * ahead;
            float k = 1f - Mathf.Exp(-m_followSharpness * Time.fixedDeltaTime);
            m_rb.MovePosition(Vector3.Lerp(m_rb.position, target, k));
        }

        private void SetActive(bool active)
        {
            if (IsActive == active && m_collider.enabled == active) return;
            IsActive = active;
            m_collider.enabled = active;
            if (m_debugVisual != null) m_debugVisual.gameObject.SetActive(active && m_showDebugVisual);
        }

        public void SetDebugVisible(bool visible)
        {
            m_showDebugVisual = visible;
            if (m_debugVisual != null) m_debugVisual.gameObject.SetActive(IsActive && visible);
        }
    }
}
