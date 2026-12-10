using System;
using System.Collections;
using UnityEngine;

namespace BallHit
{
    /// <summary>A monster target. Gets hit when the ball proxy enters its trigger.</summary>
    [RequireComponent(typeof(Collider))]
    public class Enemy : MonoBehaviour
    {
        [SerializeField] private int m_points = 10;
        [Tooltip("Seconds before the enemy disappears on its own (0 = never).")]
        [SerializeField] private float m_lifetime = 7f;
        [SerializeField] private Animator m_animator;
        [SerializeField] private Transform m_visualRoot;
        [SerializeField] private AudioSource m_audio;
        [SerializeField] private AudioClip m_spawnClip;
        [SerializeField] private AudioClip m_hitClip;

        [Header("Animator states")]
        [SerializeField] private string m_idleState = "IdleBattle";
        [SerializeField] private string m_spawnState = "Taunt";
        [SerializeField] private string m_hitState = "GetHit";
        [SerializeField] private string m_dieState = "Die";

        public int Points => m_points;
        public bool IsAlive { get; private set; }
        public EnemySpawner.SurfaceKind Surface { get; set; }

        public event Action<Enemy> OnFinished;

        private Collider m_collider;
        private Vector3 m_visualScale = Vector3.one;
        private float m_age;

        private void Awake()
        {
            m_collider = GetComponent<Collider>();
            m_collider.isTrigger = true;
            if (m_visualRoot == null && transform.childCount > 0) m_visualRoot = transform.GetChild(0);
            if (m_visualRoot != null) m_visualScale = m_visualRoot.localScale;
            if (m_animator == null) m_animator = GetComponentInChildren<Animator>();
        }

        public void Spawn(Vector3 position, Quaternion rotation)
        {
            StopAllCoroutines();
            transform.SetPositionAndRotation(position, rotation);
            gameObject.SetActive(true);
            IsAlive = true;
            m_age = 0f;
            m_collider.enabled = true;
            PlayState(m_spawnState, m_idleState);
            PlayClip(m_spawnClip);
            StartCoroutine(ScaleRoutine(0f, 1f, 0.25f));
        }

        private void Update()
        {
            if (!IsAlive) return;
            m_age += Time.deltaTime;
            if (m_lifetime > 0f && m_age >= m_lifetime)
            {
                IsAlive = false;
                m_collider.enabled = false;
                StartCoroutine(VanishRoutine());
            }
        }

        private void OnTriggerEnter(Collider other)
        {
            if (!IsAlive) return;
            if (other.GetComponentInParent<BallProxy>() == null) return;
            var gm = GameManager.Instance;
            if (gm != null && gm.State != GameState.Playing) return;
            Hit();
        }

        public void Hit()
        {
            if (!IsAlive) return;
            IsAlive = false;
            m_collider.enabled = false;
            GameManager.Instance?.AddScore(m_points);
            ScorePopup.Show(transform.position + transform.up * 0.25f, $"+{m_points}");
            PlayClip(m_hitClip);
            StartCoroutine(DieRoutine());
        }

        /// <summary>Remove immediately (used at game over).</summary>
        public void ForceDespawn()
        {
            StopAllCoroutines();
            IsAlive = false;
            Finish();
        }

        private IEnumerator DieRoutine()
        {
            PlayState(m_hitState, null);
            yield return new WaitForSeconds(0.25f);
            PlayState(m_dieState, null);
            yield return new WaitForSeconds(0.9f);
            yield return ScaleRoutine(1f, 0f, 0.2f);
            Finish();
        }

        private IEnumerator VanishRoutine()
        {
            yield return ScaleRoutine(1f, 0f, 0.3f);
            Finish();
        }

        private IEnumerator ScaleRoutine(float from, float to, float duration)
        {
            if (m_visualRoot == null) yield break;
            for (float t = 0f; t < duration; t += Time.deltaTime)
            {
                float k = Mathf.SmoothStep(from, to, t / duration);
                m_visualRoot.localScale = m_visualScale * k;
                yield return null;
            }
            m_visualRoot.localScale = m_visualScale * to;
        }

        private void Finish()
        {
            if (m_visualRoot != null) m_visualRoot.localScale = m_visualScale;
            gameObject.SetActive(false);
            OnFinished?.Invoke(this);
        }

        private void PlayState(string state, string fallback)
        {
            if (m_animator == null) return;
            if (!string.IsNullOrEmpty(state) && m_animator.HasState(0, Animator.StringToHash(state)))
            {
                m_animator.CrossFadeInFixedTime(state, 0.1f);
            }
            else if (!string.IsNullOrEmpty(fallback) && m_animator.HasState(0, Animator.StringToHash(fallback)))
            {
                m_animator.CrossFadeInFixedTime(fallback, 0.1f);
            }
        }

        private void PlayClip(AudioClip clip)
        {
            if (m_audio != null && clip != null) m_audio.PlayOneShot(clip);
        }
    }
}
