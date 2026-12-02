using System;
using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace FPSGame
{
    public class GameManager : MonoBehaviour
    {
        public static GameManager Instance { get; private set; }

        public PlayerController player;
        public EnemySpawner spawner;
        [Tooltip("Optional. If empty, loads RoundCatalog from Resources.")]
        public RoundCatalog catalog;

        public event Action BossPhaseStarted;
        public event Action<EnemyAI> BossSpawned;
        public event Action Victory;
        public event Action GameOver;
        public event Action MissionBriefingBegan;
        public event Action MissionBriefingEnded;

        /// <summary>True when the game has ended, either by death or by defeating the boss.</summary>
        public bool IsGameOver { get; private set; }
        public bool IsVictory { get; private set; }
        public bool IsBossPhase { get; private set; }
        /// <summary>True while the opening mission card is up; combat and the round timer wait.</summary>
        public bool IsMissionBriefing { get; private set; } = true;
        public bool IsCombatActive => !IsMissionBriefing && !IsGameOver;
        [Tooltip("Total seconds the mission card is shown, including fade in and fade out.")]
        [SerializeField] float missionBriefingSeconds = 5f;
        public float MissionBriefingSeconds => Mathf.Max(1.5f, missionBriefingSeconds);
        public float BossPhaseStartTime { get; private set; }
        public EnemyAI Boss { get; private set; }
        public int Kills { get; private set; }

        public const string MainMenuSceneName = "MainMenu";
        [Header("Scoring")]
        [SerializeField] private int _pointsPerKill = 100;
        [SerializeField] private int _victoryBonus = 1000;
        [SerializeField] private int _pointsPerRemainingHealth = 10;
        public int Score => Kills * _pointsPerKill + (IsVictory ? _victoryBonus + Mathf.CeilToInt(player != null ? player.Health.Current : 0f) * _pointsPerRemainingHealth : 0);
        public float RoundDuration { get; private set; }
        public RoundEntry CurrentRound
        {
            get
            {
                if (catalog == null) return null;
                var scene = SceneManager.GetActiveScene();
                var byPath = catalog.FindByPath(scene.path);
                if (byPath != null) return byPath;
                return catalog.FindBySceneName(scene.name);
            }
        }

        public bool HasNextRound
        {
            get
            {
                if (catalog == null) return false;
                var next = catalog.GetNextRound(CurrentSceneKey());
                if (next == null) return false;
                string key = !string.IsNullOrEmpty(next.sceneName) ? next.sceneName : next.scenePath;
                return !string.IsNullOrEmpty(key) && SceneLoad.IsAvailable(key);
            }
        }
        InputAction _menuAction;
        InputAction _restartAction;

        void OnEnable()
        {
            _menuAction = new InputAction("Return to menu", InputActionType.Button, "<Keyboard>/escape", interactions: "Press");
            _restartAction = new InputAction("Restart", InputActionType.Button, "<Keyboard>/space", interactions: "Press");
            _menuAction.performed += OnMenuPressed;
            _restartAction.performed += OnRestartPressed;
            _menuAction.Enable();
            _restartAction.Enable();
        }

        void OnDisable()
        {
            _menuAction?.Dispose();
            _restartAction?.Dispose();
        }

        void OnMenuPressed(InputAction.CallbackContext context) => ReturnToMainMenu();
        void OnRestartPressed(InputAction.CallbackContext context)
        {
            if (IsGameOver && !IsVictory) RestartRound();
        }

        void Awake()
        {
            Instance = this;
            if (player == null) player = FindAnyObjectByType<PlayerController>();
            if (spawner == null) spawner = FindAnyObjectByType<EnemySpawner>();
            if (catalog == null) catalog = RoundCatalog.Load();
            foreach (var ps in FindObjectsByType<ParticleSystem>(FindObjectsInactive.Include))
                ps.gameObject.SetActive(false);
            SceneFader.Ensure();
        }

        void Start()
        {
            if (player != null) player.Health.Died += _ => EndGame(false);

            if (spawner != null)
            {
                spawner.SpawningStopped += StartBossPhase;
                spawner.BossSpawned += OnBossSpawned;
            }

            // After Awake disabled leftover scene particles — spawn weather for this round.
            WeatherEffects.ApplyForRound(CurrentRound);
            BeginMissionBriefing();
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        void Update()
        {
            if (!IsCombatActive) return;
            RoundDuration += Time.deltaTime;
            TryEndNoBossRoundWhenCleared();
        }

        void TryEndNoBossRoundWhenCleared()
        {
            var round = CurrentRound;
            if (round == null || round.hasBoss || IsGameOver) return;
            if (spawner == null) return;
            // No-boss rounds always require the normal-enemy quota.
            if (spawner.TotalSpawned >= Mathf.Max(1, round.enemySpawnCount) && spawner.AliveCount == 0)
                EndGame(true);
        }

        void BeginMissionBriefing()
        {
            IsMissionBriefing = true;
            if (player != null)
            {
                player.SetInputEnabled(false);
                player.SetCursorCaptured(true);
            }
            MissionBriefingBegan?.Invoke();
        }

        /// <summary>Ends the mission card and starts combat. The HUD calls this after the fade-out finishes.</summary>
        public void AcceptMission()
        {
            if (!IsMissionBriefing || IsGameOver) return;
            IsMissionBriefing = false;
            if (player != null)
            {
                player.SetInputEnabled(true);
                player.SetCursorCaptured(true);
            }
            else
            {
                Cursor.lockState = CursorLockMode.Confined;
                Cursor.visible = false;
            }
            MissionBriefingEnded?.Invoke();
        }

        public void ReturnToMainMenu()
        {
            Time.timeScale = 1f;
            SceneFader.Ensure().FadeToScene(MainMenuSceneName);
        }

        public void RestartRound()
        {
            Time.timeScale = 1f;
            SceneFader.Ensure().FadeToScene(SceneManager.GetActiveScene().name);
        }

        public void RegisterKill()
        {
            Kills++;
            TryEndNoBossRoundWhenCleared();
        }

        void StartBossPhase()
        {
            var round = CurrentRound;
            if (round != null && !round.hasBoss) return;
            IsBossPhase = true;
            BossPhaseStartTime = Time.time;
            BossPhaseStarted?.Invoke();
        }

        void OnBossSpawned(EnemyAI boss)
        {
            Boss = boss;
            boss.Died += OnBossDied;
            BossSpawned?.Invoke(boss);
        }

        void OnBossDied(EnemyAI boss)
        {
            // Freeze input immediately; delay the win panel so the death show can play.
            if (player != null) player.SetInputEnabled(false);
            StartCoroutine(BossVictorySequence(boss));
        }

        /// <summary>
        /// Camera + die anim + explosion first; win panel before the boss finishes despawning.
        /// </summary>
        IEnumerator BossVictorySequence(EnemyAI boss)
        {
            // Win panel just before the boss explosion (~1.2s in EnemyAI.BossDeathSpectacle).
            yield return new WaitForSeconds(1.0f);
            EndGame(true);
        }

        void EndGame(bool victory)
        {
            if (IsGameOver) return;
            IsGameOver = true;
            IsVictory = victory;
            if (player != null) player.SetInputEnabled(false);
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            string scoreKey = "BestScore." + SceneManager.GetActiveScene().path;
            if (Score > PlayerPrefs.GetInt(scoreKey, 0))
            {
                PlayerPrefs.SetInt(scoreKey, Score);
                PlayerPrefs.Save();
            }
            if (victory) Victory?.Invoke();
            else GameOver?.Invoke();
        }

        /// <summary>Explicit continuation from the score panel; finishing a zone returns to selection.</summary>
        public void ContinueRound()
        {
            if (!IsVictory) return;
            LoadNextRoundLooping();
        }

        /// <summary>
        /// Loads the next catalog round. After the last round, loops back to Round 1.
        /// </summary>
        void LoadNextRoundLooping()
        {
            if (catalog == null) catalog = RoundCatalog.Load();
            Time.timeScale = 1f;

            string target = ResolveNextRoundSceneName();
            if (string.IsNullOrEmpty(target))
                target = MainMenuSceneName;

            SceneFader.Ensure().FadeToScene(target);
        }

        string ResolveNextRoundSceneName()
        {
            if (catalog == null || catalog.rounds == null || catalog.rounds.Count == 0)
                return null;

            var next = catalog.GetNextRound(CurrentSceneKey());
            if (next != null)
            {
                string key = !string.IsNullOrEmpty(next.sceneName) ? next.sceneName : next.scenePath;
                if (!string.IsNullOrEmpty(key) && SceneLoad.IsAvailable(key))
                    return key;
            }

            // The zone is complete. Do not enter an unfinished zone or loop silently.
            return MainMenuSceneName;
        }

        /// <summary>
        /// Addressable scenes sometimes report an empty <see cref="Scene.path"/>; fall back to the scene name.
        /// </summary>
        static string CurrentSceneKey()
        {
            var scene = SceneManager.GetActiveScene();
            return !string.IsNullOrEmpty(scene.path) ? scene.path : scene.name;
        }
    }
}
