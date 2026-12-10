using TMPro;
using UnityEngine;

namespace BallHit
{
    /// <summary>Shows a marker on the ball in focus while locking, and on the locked ball afterwards.</summary>
    public class BallLockVisualizer : MonoBehaviour
    {
        [SerializeField] private BallTracker m_tracker;
        [SerializeField] private Transform m_marker;
        [SerializeField] private Renderer m_markerRenderer;
        [SerializeField] private TMP_Text m_label;
        [SerializeField] private Color m_focusColor = new Color(1f, 0.85f, 0.1f, 0.45f);
        [SerializeField] private Color m_lockedColor = new Color(0.2f, 1f, 0.35f, 0.45f);
        [SerializeField] private bool m_showWhileLocked = false;
        [SerializeField] private float m_smoothing = 20f;

        private MaterialPropertyBlock m_mpb;
        private Transform m_head;

        private void Awake()
        {
            m_mpb = new MaterialPropertyBlock();
            m_marker.gameObject.SetActive(false);
        }

        private void LateUpdate()
        {
            if (m_head == null && Camera.main != null) m_head = Camera.main.transform;

            bool show; Vector3 pos; float size; Color color; string text;
            if (!m_tracker.IsLocked)
            {
                show = m_tracker.HasFocus;
                pos = m_tracker.FocusPosition;
                size = m_tracker.FocusDiameter;
                color = m_focusColor;
                text = $"{m_tracker.Detector.GetLabel(m_tracker.FocusClassId)}  {m_tracker.FocusDiameter * 100f:0} cm";
            }
            else
            {
                show = m_showWhileLocked && m_tracker.IsTracking;
                pos = m_tracker.LastPosition;
                size = m_tracker.LockedDiameter;
                color = m_lockedColor;
                text = "LOCKED";
            }

            if (m_marker.gameObject.activeSelf != show) m_marker.gameObject.SetActive(show);
            if (!show) return;

            float k = 1f - Mathf.Exp(-m_smoothing * Time.deltaTime);
            m_marker.position = Vector3.Lerp(m_marker.position, pos, k);
            m_marker.localScale = Vector3.one * (size * 1.15f);

            if (m_markerRenderer != null)
            {
                m_markerRenderer.GetPropertyBlock(m_mpb);
                m_mpb.SetColor("_Color", color);
                m_markerRenderer.SetPropertyBlock(m_mpb);
            }

            if (m_label != null)
            {
                m_label.text = text;
                m_label.transform.position = m_marker.position + Vector3.up * (size * 0.5f + 0.06f);
                if (m_head != null) m_label.transform.rotation = Quaternion.LookRotation(m_label.transform.position - m_head.position);
            }
        }
    }
}
