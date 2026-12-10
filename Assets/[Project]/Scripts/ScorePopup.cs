using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace BallHit
{
    /// <summary>Floating "+10" text in world space. Place one in the scene with a TMP text template child.</summary>
    public class ScorePopup : MonoBehaviour
    {
        private static ScorePopup s_instance;

        [SerializeField] private TextMeshPro m_template;
        [SerializeField] private float m_duration = 0.9f;
        [SerializeField] private float m_rise = 0.35f;

        private readonly Queue<TextMeshPro> m_pool = new();
        private Transform m_head;

        private void Awake()
        {
            s_instance = this;
            m_template.gameObject.SetActive(false);
        }

        public static void Show(Vector3 position, string text)
        {
            if (s_instance != null) s_instance.StartCoroutine(s_instance.Animate(position, text));
        }

        private IEnumerator Animate(Vector3 position, string text)
        {
            if (m_head == null && Camera.main != null) m_head = Camera.main.transform;
            var t = m_pool.Count > 0 ? m_pool.Dequeue() : Instantiate(m_template, transform);
            t.gameObject.SetActive(true);
            t.text = text;
            var baseColor = m_template.color;

            for (float e = 0f; e < m_duration; e += Time.deltaTime)
            {
                float k = e / m_duration;
                t.transform.position = position + Vector3.up * (m_rise * k);
                if (m_head != null) t.transform.rotation = Quaternion.LookRotation(t.transform.position - m_head.position);
                t.transform.localScale = Vector3.one * (k < 0.15f ? Mathf.Lerp(0.5f, 1.2f, k / 0.15f) : Mathf.Lerp(1.2f, 1f, (k - 0.15f) / 0.85f));
                t.color = new Color(baseColor.r, baseColor.g, baseColor.b, 1f - Mathf.Clamp01((k - 0.6f) / 0.4f));
                yield return null;
            }

            t.gameObject.SetActive(false);
            m_pool.Enqueue(t);
        }
    }
}
