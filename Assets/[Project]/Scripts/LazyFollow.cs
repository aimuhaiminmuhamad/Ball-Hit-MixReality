using UnityEngine;

namespace BallHit
{
    /// <summary>Keeps a world-space UI in front of the user, moving only when it drifts out of view.</summary>
    public class LazyFollow : MonoBehaviour
    {
        [SerializeField] private float m_distance = 1.0f;
        [SerializeField] private float m_heightOffset = -0.05f;
        [SerializeField] private float m_maxAngle = 25f;
        [SerializeField] private float m_smoothing = 4f;

        private Transform m_head;
        private bool m_moving;
        private bool m_snapNext = true;

        public void Snap() => m_snapNext = true;

        private void OnEnable() => m_snapNext = true;

        private void LateUpdate()
        {
            if (m_head == null)
            {
                if (Camera.main == null) return;
                m_head = Camera.main.transform;
            }

            var fwd = Vector3.ProjectOnPlane(m_head.forward, Vector3.up);
            if (fwd.sqrMagnitude < 1e-4f) fwd = m_head.up;
            fwd.Normalize();
            var target = m_head.position + fwd * m_distance + Vector3.up * m_heightOffset;

            if (m_snapNext)
            {
                transform.position = target;
                m_snapNext = false;
            }
            else
            {
                var toUi = Vector3.ProjectOnPlane(transform.position - m_head.position, Vector3.up);
                float angle = Vector3.Angle(fwd, toUi);
                if (angle > m_maxAngle || Mathf.Abs(toUi.magnitude - m_distance) > 0.4f) m_moving = true;
                if (m_moving)
                {
                    transform.position = Vector3.Lerp(transform.position, target, 1f - Mathf.Exp(-m_smoothing * Time.deltaTime));
                    if (Vector3.Distance(transform.position, target) < 0.02f) m_moving = false;
                }
            }

            var look = transform.position - m_head.position;
            look.y = 0f;
            if (look.sqrMagnitude > 1e-4f) transform.rotation = Quaternion.LookRotation(look.normalized, Vector3.up);
        }
    }
}
