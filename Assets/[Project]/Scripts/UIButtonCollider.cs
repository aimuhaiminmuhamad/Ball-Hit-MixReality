using UnityEngine;

namespace BallHit
{
    /// <summary>Keeps a BoxCollider matching this RectTransform so the VR pointer can hit it.</summary>
    [RequireComponent(typeof(RectTransform), typeof(BoxCollider))]
    [ExecuteAlways]
    public class UIButtonCollider : MonoBehaviour
    {
        [SerializeField] private float m_depth = 10f;

        private void OnEnable() => Fit();
        private void OnRectTransformDimensionsChange() => Fit();

        private void Fit()
        {
            var rt = (RectTransform)transform;
            var box = GetComponent<BoxCollider>();
            if (box == null) return;
            var r = rt.rect;
            box.isTrigger = true;
            box.center = new Vector3(r.center.x, r.center.y, 0f);
            box.size = new Vector3(r.width, r.height, m_depth);
        }
    }
}
