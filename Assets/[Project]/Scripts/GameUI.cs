using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace BallHit
{
    /// <summary>Shows the right Dark UI panel for each game state and updates timer/score.</summary>
    public class GameUI : MonoBehaviour
    {
        [SerializeField] private GameManager m_game;

        [Header("Main canvas (menus)")]
        [SerializeField] private LazyFollow m_mainFollow;
        [SerializeField] private GameObject m_bootPanel;
        [SerializeField] private TMP_Text m_bootStatus;

        [SerializeField] private GameObject m_lockPanel;
        [SerializeField] private TMP_Text m_lockStatus;
        [SerializeField] private Button m_lockButton;

        [SerializeField] private GameObject m_readyPanel;
        [SerializeField] private TMP_Text m_readyInfo;
        [SerializeField] private Button m_playButton;
        [SerializeField] private Button m_readyChangeBallButton;

        [SerializeField] private GameObject m_countdownPanel;
        [SerializeField] private TMP_Text m_countdownText;

        [SerializeField] private GameObject m_gameOverPanel;
        [SerializeField] private TMP_Text m_finalScore;
        [SerializeField] private TMP_Text m_highScore;
        [SerializeField] private Button m_playAgainButton;
        [SerializeField] private Button m_gameOverChangeBallButton;

        [Header("HUD canvas (during play)")]
        [SerializeField] private GameObject m_hudRoot;
        [SerializeField] private TMP_Text m_timerText;
        [SerializeField] private TMP_Text m_scoreText;
        [SerializeField] private TMP_Text m_trackingText;
        [SerializeField] private Color m_timerWarningColor = new Color(1f, 0.3f, 0.3f);

        private Color m_timerColor = Color.white;

        private void Awake()
        {
            if (m_timerText != null) m_timerColor = m_timerText.color;
            m_lockButton.onClick.AddListener(OnLockClicked);
            m_playButton.onClick.AddListener(() => m_game.Play());
            m_playAgainButton.onClick.AddListener(() => m_game.Play());
            m_readyChangeBallButton.onClick.AddListener(() => m_game.ChangeBall());
            m_gameOverChangeBallButton.onClick.AddListener(() => m_game.ChangeBall());
        }

        private void OnEnable()
        {
            m_game.OnStateChanged += ShowState;
            m_game.OnScoreChanged += UpdateScore;
            m_game.OnTimeChanged += UpdateTimer;
            m_game.OnCountdownTick += UpdateCountdown;
        }

        private void OnDisable()
        {
            m_game.OnStateChanged -= ShowState;
            m_game.OnScoreChanged -= UpdateScore;
            m_game.OnTimeChanged -= UpdateTimer;
            m_game.OnCountdownTick -= UpdateCountdown;
        }

        private void Start()
        {
            ShowState(m_game.State);
            UpdateScore(0);
            UpdateTimer(m_game.GameDuration);
        }

        private void Update()
        {
            if (GameManager.SystemHasFocus) return;

            switch (m_game.State)
            {
                case GameState.Boot:
                    m_bootStatus.text = m_game.BootStatus;
                    break;

                case GameState.LockBall:
                    UpdateLockPanel();
                    if (OVRInput.GetDown(OVRInput.RawButton.A)) OnLockClicked();
                    break;

                case GameState.Ready:
                    if (OVRInput.GetDown(OVRInput.RawButton.A)) m_game.Play();
                    else if (OVRInput.GetDown(OVRInput.RawButton.B)) m_game.ChangeBall();
                    break;

                case GameState.GameOver:
                    if (OVRInput.GetDown(OVRInput.RawButton.A)) m_game.Play();
                    else if (OVRInput.GetDown(OVRInput.RawButton.B)) m_game.ChangeBall();
                    break;

                case GameState.Playing:
                    if (m_trackingText != null)
                    {
                        bool tracking = m_game.Tracker.IsTracking;
                        m_trackingText.text = tracking ? "BALL: TRACKED" : "BALL: LOST";
                        m_trackingText.color = tracking ? new Color(0.3f, 1f, 0.4f) : new Color(1f, 1f, 1f, 0.4f);
                    }
                    break;
            }
        }

        private void UpdateLockPanel()
        {
            var tracker = m_game.Tracker;
            bool focus = tracker.HasFocus;
            m_lockButton.interactable = focus;

            if (!focus)
            {
                m_lockStatus.text = "Hold your ball in front of you,\nin the center of your view.";
            }
            else
            {
                string label = m_game.Detector.GetLabel(tracker.FocusClassId);
                m_lockStatus.text = $"Ball found: <b>{label}</b>\nSize ~ {tracker.FocusDiameter * 100f:0} cm\nPress LOCK BALL (or A) to use this ball.";
            }
        }

        private void OnLockClicked()
        {
            if (!m_game.LockBall())
            {
                m_lockStatus.text = "No ball detected yet.\nBring the ball closer to the center of your view.";
            }
        }

        private void ShowState(GameState state)
        {
            m_bootPanel.SetActive(state == GameState.Boot);
            m_lockPanel.SetActive(state == GameState.LockBall);
            m_readyPanel.SetActive(state == GameState.Ready);
            m_countdownPanel.SetActive(state == GameState.Countdown);
            m_gameOverPanel.SetActive(state == GameState.GameOver);
            m_hudRoot.SetActive(state == GameState.Countdown || state == GameState.Playing);

            bool mainVisible = state != GameState.Playing;
            if (m_mainFollow.gameObject.activeSelf != mainVisible) m_mainFollow.gameObject.SetActive(mainVisible);
            if (mainVisible) m_mainFollow.Snap();

            if (state == GameState.Ready)
            {
                var t = m_game.Tracker;
                m_readyInfo.text = $"Ball locked: <b>{m_game.Detector.GetLabel(t.LockedClassId)}</b> (~ {t.LockedDiameter * 100f:0} cm)\n" +
                                   $"Hit the monsters on the floor.\nYou have {m_game.GameDuration:0} seconds!\n\nBest: {m_game.HighScore}";
            }
            else if (state == GameState.GameOver)
            {
                m_finalScore.text = m_game.Score.ToString();
                m_highScore.text = m_game.Score >= m_game.HighScore && m_game.Score > 0
                    ? "NEW BEST!"
                    : $"Best: {m_game.HighScore}";
            }
        }

        private void UpdateScore(int score)
        {
            if (m_scoreText != null) m_scoreText.text = $"SCORE  {score}";
        }

        private void UpdateTimer(float timeLeft)
        {
            if (m_timerText == null) return;
            int sec = Mathf.CeilToInt(timeLeft);
            m_timerText.text = $"{sec / 60:00}:{sec % 60:00}";
            m_timerText.color = sec <= 10 ? m_timerWarningColor : m_timerColor;
        }

        private void UpdateCountdown(int value)
        {
            if (m_countdownText != null) m_countdownText.text = value > 0 ? value.ToString() : "GO!";
        }
    }
}
