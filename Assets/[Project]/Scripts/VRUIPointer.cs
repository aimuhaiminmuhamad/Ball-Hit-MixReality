using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace BallHit
{
    /// <summary>
    /// Simple laser pointer for world-space UI. Uses controllers if connected, otherwise hand pointer pose.
    /// Click: index trigger (controller) or index pinch (hand). Buttons need a collider (see UIButtonCollider).
    /// </summary>
    public class VRUIPointer : MonoBehaviour
    {
        [SerializeField] private Transform m_rightControllerAnchor;
        [SerializeField] private Transform m_leftControllerAnchor;
        [SerializeField] private OVRHand m_rightHand;
        [SerializeField] private OVRHand m_leftHand;
        [SerializeField] private LineRenderer m_line;
        [SerializeField] private Transform m_cursor;
        [SerializeField] private float m_maxDistance = 6f;
        [SerializeField] private LayerMask m_uiLayers = 1 << 5;

        private Selectable m_hovered;
        private PointerEventData m_eventData;
        private bool m_prevRightPinch, m_prevLeftPinch;
        private OVRInput.Controller m_lastController = OVRInput.Controller.RTouch;

        private void Update()
        {
            // Call TryGetPointer first: it keeps the pinch state current, so a pinch held in a system menu isn't a click later.
            if (!TryGetPointer(out var origin, out var direction, out bool click) || GameManager.SystemHasFocus)
            {
                SetHover(null);
                SetVisual(false, default, default);
                return;
            }

            Vector3 end = origin + direction * m_maxDistance;
            Selectable target = null;
            if (Physics.Raycast(origin, direction, out var hit, m_maxDistance, m_uiLayers, QueryTriggerInteraction.Collide))
            {
                end = hit.point;
                target = hit.collider.GetComponentInParent<Selectable>();
                if (target != null && (!target.IsInteractable() || !target.isActiveAndEnabled)) target = null;
            }

            // Only show the laser when pointing at UI, so it doesn't distract during play.
            bool overUi = hit.collider != null;
            SetVisual(overUi, origin, end);
            SetHover(target);

            if (click && target != null)
            {
                ExecuteEvents.Execute(target.gameObject, EventData(), ExecuteEvents.pointerClickHandler);
            }
        }

        private bool TryGetPointer(out Vector3 origin, out Vector3 direction, out bool click)
        {
            origin = default; direction = default; click = false;

            bool rTouch = OVRInput.IsControllerConnected(OVRInput.Controller.RTouch);
            bool lTouch = OVRInput.IsControllerConnected(OVRInput.Controller.LTouch);
            if (rTouch || lTouch)
            {
                if (OVRInput.GetDown(OVRInput.RawButton.RIndexTrigger)) m_lastController = OVRInput.Controller.RTouch;
                else if (OVRInput.GetDown(OVRInput.RawButton.LIndexTrigger)) m_lastController = OVRInput.Controller.LTouch;
                if (m_lastController == OVRInput.Controller.RTouch && !rTouch) m_lastController = OVRInput.Controller.LTouch;
                if (m_lastController == OVRInput.Controller.LTouch && !lTouch) m_lastController = OVRInput.Controller.RTouch;

                var anchor = m_lastController == OVRInput.Controller.RTouch ? m_rightControllerAnchor : m_leftControllerAnchor;
                if (anchor == null) return false;
                origin = anchor.position;
                direction = anchor.forward;
                click = m_lastController == OVRInput.Controller.RTouch
                    ? OVRInput.GetDown(OVRInput.RawButton.RIndexTrigger)
                    : OVRInput.GetDown(OVRInput.RawButton.LIndexTrigger);
                return true;
            }

            bool rightPinch = HandPinch(m_rightHand);
            bool leftPinch = HandPinch(m_leftHand);
            bool rightStart = rightPinch && !m_prevRightPinch;
            bool leftStart = leftPinch && !m_prevLeftPinch;
            m_prevRightPinch = rightPinch;
            m_prevLeftPinch = leftPinch;

            var hand = HandValid(m_rightHand) ? m_rightHand : HandValid(m_leftHand) ? m_leftHand : null;
            if (hand == null) return false;
            origin = hand.PointerPose.position;
            direction = hand.PointerPose.forward;
            click = hand == m_rightHand ? rightStart : leftStart;
            return true;
        }

        private static bool HandValid(OVRHand h) => h != null && h.IsTracked && h.IsPointerPoseValid;
        private static bool HandPinch(OVRHand h) => HandValid(h) && h.GetFingerIsPinching(OVRHand.HandFinger.Index);

        private void SetHover(Selectable target)
        {
            if (target == m_hovered) return;
            if (m_hovered != null) ExecuteEvents.Execute(m_hovered.gameObject, EventData(), ExecuteEvents.pointerExitHandler);
            m_hovered = target;
            if (m_hovered != null) ExecuteEvents.Execute(m_hovered.gameObject, EventData(), ExecuteEvents.pointerEnterHandler);
        }

        private PointerEventData EventData()
        {
            // The scene has no EventSystem, so don't touch currentInputModule: it throws without one.
            return m_eventData ??= new PointerEventData(EventSystem.current);
        }

        private void SetVisual(bool visible, Vector3 from, Vector3 to)
        {
            if (m_line != null)
            {
                m_line.enabled = visible;
                if (visible)
                {
                    m_line.positionCount = 2;
                    m_line.SetPosition(0, from);
                    m_line.SetPosition(1, to);
                }
            }
            if (m_cursor != null)
            {
                m_cursor.gameObject.SetActive(visible);
                if (visible) m_cursor.position = to;
            }
        }
    }
}
