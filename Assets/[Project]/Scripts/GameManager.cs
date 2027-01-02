using System;
using System.Collections;
using Meta.XR;
using Meta.XR.MRUtilityKit;
using UnityEngine;

namespace BallHit
{
    public enum GameState { Boot, LockBall, Ready, Countdown, Playing, GameOver }

    /// <summary>Game flow: Boot → LockBall → Ready → Countdown → Playing (60 s) → GameOver.</summary>
    public class GameManager : MonoBehaviour
    {
        public static GameManager Instance { get; private set; }

        [SerializeField] private PassthroughCameraAccess m_cameraAccess;
        [SerializeField] private BallDetector m_detector;
        [SerializeField] private BallTracker m_tracker;
        [SerializeField] private EnemySpawner m_spawner;

        [Header("Rules")]
        [SerializeField] private float m_gameDuration = 60f;
        [SerializeField] private int m_countdownSeconds = 3;
        [Tooltip("How long to wait for the room scan (MRUK) before trying to load it again.")]
        [SerializeField] private float m_sceneLoadTimeout = 8f;

        public GameState State { get; private set; } = GameState.Boot;
        public int Score { get; private set; }
        public int HighScore { get; private set; }
        public float TimeLeft { get; private set; }
        public float GameDuration => m_gameDuration;
        public string BootStatus { get; private set; } = "Starting...";
        public BallTracker Tracker => m_tracker;
        public BallDetector Detector => m_detector;

        public event Action<GameState> OnStateChanged;
        public event Action<int> OnScoreChanged;
        public event Action<float> OnTimeChanged;
        public event Action<int> OnCountdownTick;

        /// <summary>True while the system has the user's attention (Universal Menu, dialog) or the headset is off. Ignore input then.</summary>
        public static bool SystemHasFocus
        {
            get
            {
#if UNITY_EDITOR
                return false; // no headset focus in the Editor
#else
                return !OVRManager.hasInputFocus || (OVRManager.instance != null && !OVRManager.instance.isUserPresent);
#endif
            }
        }

        private bool m_paused;
        private bool m_appPaused;

        private const string HighScoreKey = "BallHit.HighScore";

        private void Awake()
        {
            Instance = this;
            HighScore = PlayerPrefs.GetInt(HighScoreKey, 0);
        }

        private void Update() => SetPaused(m_appPaused || SystemHasFocus);

        private void OnApplicationPause(bool paused)
        {
            m_appPaused = paused;
            if (paused) SetPaused(true); // Update may not run again before the app is suspended
        }

        private void OnDestroy()
        {
            Time.timeScale = 1f;
            AudioListener.pause = false;
        }

        /// <summary>Freezes the round (timer, enemies, countdown, physics) while still rendering.</summary>
        private void SetPaused(bool paused)
        {
            if (m_paused == paused) return;
            m_paused = paused;
            Time.timeScale = paused ? 0f : 1f;
            AudioListener.pause = paused;
            m_tracker.ResetMotion(); // the ball may have moved while time stood still
            foreach (var hand in FindObjectsByType<OVRHand>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                foreach (var r in hand.GetComponentsInChildren<Renderer>(true)) r.forceRenderingOff = paused;
            }
            Debug.Log($"[GameManager] {(paused ? "Paused" : "Resumed")} in {State}, {TimeLeft:F1} s left");
        }

        private IEnumerator Start()
        {
            OVRPermissionsRequester.Request(new[]
            {
                OVRPermissionsRequester.Permission.Scene,
                OVRPermissionsRequester.Permission.PassthroughCameraAccess
            });

            BootStatus = "Waiting for camera permission...";
            while (!m_cameraAccess.IsPlaying) yield return null;

            BootStatus = "Loading AI model...";
            while (!m_detector.IsReady) yield return null;

            yield return WaitForRoom();

            SetState(GameState.LockBall);
        }

        /// <summary>Waits for the room scan: enemies only spawn inside it. Offers Space Setup when there is none.</summary>
        private IEnumerator WaitForRoom()
        {
            BootStatus = "Loading room...\nLook around slowly.";
            float nextRetry = Time.time + m_sceneLoadTimeout;
            while (MRUK.Instance == null || !MRUK.Instance.IsInitialized || MRUK.Instance.GetCurrentRoom() == null)
            {
                yield return null;
                if (MRUK.Instance == null) continue;

                bool scan = !SystemHasFocus && OVRInput.GetDown(OVRInput.RawButton.A);
                if (!scan && Time.time < nextRetry) continue;

                if (scan)
                {
                    Debug.Log("[GameManager] Opening Space Setup");
                    var setup = OVRScene.RequestSpaceSetup();
                    while (!setup.IsCompleted) yield return null;
                }

                // The room can't be located while the headset is off or tracking is lost, so keep trying.
                var load = MRUK.Instance.LoadSceneFromDevice(requestSceneCaptureIfNoDataFound: false);
                while (!load.IsCompleted) yield return null;
                Debug.Log($"[GameManager] Room load: {(load.IsFaulted ? load.Exception?.Message : load.Result.ToString())}");
                BootStatus = "Room not found.\nLook around slowly, or press A to scan your room.";
                nextRetry = Time.time + m_sceneLoadTimeout;
            }

            var room = MRUK.Instance.GetCurrentRoom();
            Debug.Log($"[GameManager] Room ready: {room.FloorAnchors.Count} floor(s), {room.WallAnchors.Count} wall(s), {MRUK.Instance.Rooms.Count} room(s) loaded");
        }

        // ----- Called from UI -----

        /// <summary>Locks the ball currently highlighted. Returns false if there is none.</summary>
        public bool LockBall()
        {
            if (State != GameState.LockBall) return false;
            if (!m_tracker.Lock()) return false;
            SetState(GameState.Ready);
            return true;
        }

        public void ChangeBall()
        {
            if (State == GameState.Countdown || State == GameState.Playing) return;
            m_tracker.Unlock();
            SetState(GameState.LockBall);
        }

        public void Play()
        {
            if (State != GameState.Ready && State != GameState.GameOver) return;
            StopAllCoroutines();
            StartCoroutine(RunGame());
        }

        public void AddScore(int points)
        {
            if (State != GameState.Playing) return;
            Score += points;
            OnScoreChanged?.Invoke(Score);
        }

        // ----- Game loop -----

        private IEnumerator RunGame()
        {
            Score = 0;
            OnScoreChanged?.Invoke(Score);
            TimeLeft = m_gameDuration;
            OnTimeChanged?.Invoke(TimeLeft);

            SetState(GameState.Countdown);
            for (int i = m_countdownSeconds; i > 0; i--)
            {
                OnCountdownTick?.Invoke(i);
                yield return new WaitForSeconds(1f);
            }
            OnCountdownTick?.Invoke(0);

            SetState(GameState.Playing);
            m_spawner.BeginSpawning();
            while (TimeLeft > 0f)
            {
                yield return null;
                TimeLeft = Mathf.Max(0f, TimeLeft - Time.deltaTime);
                OnTimeChanged?.Invoke(TimeLeft);
            }

            m_spawner.StopAndClear();
            if (Score > HighScore)
            {
                HighScore = Score;
                PlayerPrefs.SetInt(HighScoreKey, HighScore);
                PlayerPrefs.Save();
            }
            SetState(GameState.GameOver);
        }

        private void SetState(GameState state)
        {
            State = state;
            Debug.Log($"[GameManager] State → {state}");
            OnStateChanged?.Invoke(state);
        }
    }
}
