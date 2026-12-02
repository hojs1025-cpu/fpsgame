using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using Random = UnityEngine.Random;

namespace FPSGame
{
    /// <summary>
    /// Escalating "director" spawner driven by config.json → enemySpawn:
    ///  - The spawn interval shrinks over time (spawnIntervalSeconds → minSpawnIntervalSeconds).
    ///  - The max number of alive enemies grows over time (initialMaxAliveEnemies → maxAliveEnemiesCap).
    ///  - Sometimes a squad of 2 spawns at once (squadSpawnChance).
    ///  - When an enemy dies, a replacement may be scheduled after respawnDelaySeconds.
    ///  - Spawn points that are too close, in the player's view, recently used, or occupied are avoided.
    ///  - Robot types are picked by spawnWeight once their unlockAfterSeconds has passed.
    ///  - After stopSpawningAfterSeconds, spawning stops and <see cref="SpawningStopped"/> fires;
    ///    boss.spawnDelaySeconds later the boss appears at the <see cref="BossSpawnPoint"/>.
    ///  - No-boss rounds use the same pacing but stop after a fixed enemy quota; clear them to win.
    /// </summary>
    public class EnemySpawner : MonoBehaviour
    {
        [Tooltip("One prefab per robot type. Each prefab's EnemyAI.enemyTypeId links it to config.json.")]
        public List<EnemyAI> enemyPrefabs = new List<EnemyAI>();
        [Tooltip("Parent of the spawn points. If empty, every EnemySpawnPoint in the scene is used.")]
        public Transform spawnPointsRoot;

        [Header("Self-destruct")]
        [Tooltip("Ironclad kamikaze prefab. Spawns individually (1–5/min, random each minute).")]
        public EnemyAI selfDestructPrefab;
        [Tooltip("Flying kamikaze drone. Spawn count comes from Round Tools when enabled for the round.")]
        public EnemyAI dronePrefab;

        [Header("Boss")]
        [Tooltip("Spawned once, config.json → boss.spawnDelaySeconds after normal spawning stops.")]
        public EnemyAI bossPrefab;
        [Tooltip("Where the boss appears. If empty, the first BossSpawnPoint in the scene is used.")]
        public BossSpawnPoint bossSpawnPoint;

        public event Action SpawningStopped;
        public event Action<EnemyAI> BossSpawned;

        public EnemyAI Boss { get; private set; }

        public float Elapsed { get; private set; }
        public bool IsSpawning { get; private set; }
        public int AliveCount => m_Alive.Count;
        public IReadOnlyList<EnemyAI> AliveEnemies => m_Alive;
        public int TotalSpawned { get; private set; }
        public float TimeUntilStop => Mathf.Max(0f, StopSpawningAtSeconds - Elapsed);
        public bool RoundHasBoss => ResolveHasBoss();
        public bool UsesFixedEnemyQuota => !RoundHasBoss;
        public int TargetEnemyCount => ResolveTargetEnemyCount();
        public float BossAppearAtSeconds => ResolveBossAppearAt();

        static EnemySpawnConfig Config => GameConfig.Current.enemySpawn;

        readonly List<EnemyAI> m_Alive = new List<EnemyAI>();
        EnemySpawnPoint[] m_Points;
        PlayerController m_Player;
        Camera m_PlayerCamera;
        float m_NextSpawnTime;
        float m_StopTime;
        float m_BossAppearAt;
        bool m_Stopped;
        bool m_BossSpawned;

        float m_SdMinuteStart;
        int m_SdMinuteTarget;
        int m_SdSpawnedThisMinute;
        float m_NextSdSpawnTime;

        int m_DroneTargetCount;
        int m_DronesSpawned;
        bool m_DronesEnabled;
        readonly List<float> m_DroneSchedule = new List<float>();

        struct ScheduledRobotSpawn
        {
            public float DueAt;
            public EnemyAI Prefab;
        }

        readonly List<ScheduledRobotSpawn> m_ScheduledRobots = new List<ScheduledRobotSpawn>();
        int m_ScheduledRobotIndex;
        const int MaxScheduledRobotsAlive = 2;
        const float BossModeRobotLeadSeconds = 10f;

        float StopSpawningAtSeconds => ResolveStopSpawningAt();

        void Start()
        {
            m_Player = FindAnyObjectByType<PlayerController>();
            m_PlayerCamera = m_Player != null ? m_Player.playerCamera : Camera.main;
            if (spawnPointsRoot == null)
            {
                var anyPoint = FindAnyObjectByType<EnemySpawnPoint>();
                if (anyPoint != null) spawnPointsRoot = anyPoint.transform.parent != null ? anyPoint.transform.parent : anyPoint.transform;
            }
            m_Points = spawnPointsRoot != null ? spawnPointsRoot.GetComponentsInChildren<EnemySpawnPoint>() : new EnemySpawnPoint[0];

            if (m_Points.Length == 0) Debug.LogError("[EnemySpawner] No EnemySpawnPoint found in the scene.");
            if (enemyPrefabs.Count == 0) Debug.LogError("[EnemySpawner] No enemy prefabs assigned.");
            EnsureSelfDestructPrefab();
            EnsureDronePrefab();
            // Leftover editor/playmode instances must not be standing on the map at round start.
            ClearScenePlacedScheduledRobots();
            BeginDroneSpawns();
            BeginScheduledRobotSpawns();

            m_BossAppearAt = BossAppearAtSeconds;
            m_NextSpawnTime = Config.startDelaySeconds;
            if (RoundAllowsSelfDestruct())
                BeginSelfDestructMinute(Config.startDelaySeconds);
            IsSpawning = true;
            if (UsesFixedEnemyQuota)
                Debug.Log($"[EnemySpawner] No-boss round: original spawn pacing, quota={TargetEnemyCount}.");
        }

        void Update()
        {
            if (m_Player == null) return;
            if (GameManager.Instance != null && !GameManager.Instance.IsCombatActive) return;

            Elapsed += Time.deltaTime;

            // Drones / scheduled robots keep their own mission-long schedules even after normal spawning stops.
            TickDroneSpawns();
            TickScheduledRobotSpawns();

            if (m_Stopped)
            {
                if (RoundHasBoss && !m_BossSpawned && Elapsed >= m_BossAppearAt) SpawnBoss();
                return;
            }

            if (UsesFixedEnemyQuota)
            {
                if (TotalSpawned >= TargetEnemyCount)
                {
                    m_Stopped = true;
                    m_StopTime = Elapsed;
                    IsSpawning = false;
                    Debug.Log($"[EnemySpawner] Fixed quota complete ({TotalSpawned}/{TargetEnemyCount}) at {Elapsed:F1}s.");
                    SpawningStopped?.Invoke();
                    return;
                }
            }
            else if (Elapsed >= StopSpawningAtSeconds)
            {
                m_Stopped = true;
                m_StopTime = Elapsed;
                IsSpawning = false;
                Debug.Log($"[EnemySpawner] Spawning stopped at {Elapsed:F0}s. Boss arrives at {m_BossAppearAt:F0}s.");
                SpawningStopped?.Invoke();
                return;
            }

            if (RoundAllowsSelfDestruct())
                TickSelfDestructSpawns();

            if (!RoundAllowsNormalEnemies()) return;
            if (Elapsed < m_NextSpawnTime) return;

            // Normal enemies only — self-destruct robots use their own per-minute budget.
            int free = CurrentMaxAlive() - AliveNormalCount();
            if (UsesFixedEnemyQuota)
                free = Mathf.Min(free, TargetEnemyCount - TotalSpawned);
            if (free <= 0)
            {
                m_NextSpawnTime = Elapsed + Mathf.Min(0.5f, Config.respawnDelaySeconds);
                return;
            }

            int count = Random.value < Config.squadSpawnChance ? 2 : 1;
            for (int i = 0; i < Mathf.Min(count, free); i++) SpawnOne();
            m_NextSpawnTime = Elapsed + CurrentInterval();
        }

        void EnsureSelfDestructPrefab()
        {
            if (selfDestructPrefab != null) return;
            // Fallback so every round gets kamikazes even if a scene forgot the reference.
            selfDestructPrefab = Resources.Load<EnemyAI>("Enemies/SelfDestruct_Ironclad");
            if (selfDestructPrefab == null)
                Debug.LogWarning("[EnemySpawner] Self-destruct prefab missing (assign on spawner or Resources/Enemies/SelfDestruct_Ironclad).");
        }

        void EnsureDronePrefab()
        {
            if (dronePrefab != null) return;
            dronePrefab = Resources.Load<EnemyAI>("Enemies/SelfDestruct_Drone");
            if (dronePrefab == null)
                Debug.LogWarning("[EnemySpawner] Drone prefab missing (assign on spawner or Resources/Enemies/SelfDestruct_Drone).");
        }

        void BeginDroneSpawns()
        {
            m_DronesEnabled = false;
            m_DroneTargetCount = 0;
            m_DronesSpawned = 0;
            m_DroneSchedule.Clear();
            var round = GameManager.Instance != null ? GameManager.Instance.CurrentRound : null;
            if (round == null || !round.spawnDrones || dronePrefab == null) return;

            m_DronesEnabled = true;
            m_DroneTargetCount = Mathf.Clamp(round.droneSpawnCount, 1, 20);

            // Spread drones across the mission instead of dumping them at the start.
            float windowStart = Config.startDelaySeconds + Mathf.Max(8f, Config.spawnIntervalSeconds);
            float windowEnd;
            if (UsesFixedEnemyQuota)
            {
                // Estimate combat length from enemy quota and spawn pacing.
                float avgInterval = (Config.spawnIntervalSeconds + Config.minSpawnIntervalSeconds) * 0.5f;
                windowEnd = windowStart + Mathf.Max(45f, TargetEnemyCount * avgInterval * 0.9f);
            }
            else
            {
                windowEnd = Mathf.Max(windowStart + 30f, StopSpawningAtSeconds - 3f);
            }

            if (windowEnd <= windowStart + 1f)
                windowEnd = windowStart + Mathf.Max(20f, m_DroneTargetCount * 8f);

            // Stratified random times: one slot per drone so spacing stays mission-wide.
            for (int i = 0; i < m_DroneTargetCount; i++)
            {
                float t0 = Mathf.Lerp(windowStart, windowEnd, i / (float)m_DroneTargetCount);
                float t1 = Mathf.Lerp(windowStart, windowEnd, (i + 1) / (float)m_DroneTargetCount);
                m_DroneSchedule.Add(Random.Range(t0, Mathf.Max(t0 + 0.1f, t1)));
            }
            m_DroneSchedule.Sort();

            Debug.Log($"[EnemySpawner] Drones enabled: count={m_DroneTargetCount}, window={windowStart:F0}s–{windowEnd:F0}s.");
        }

        void TickDroneSpawns()
        {
            if (!m_DronesEnabled || dronePrefab == null) return;
            if (m_DronesSpawned >= m_DroneTargetCount || m_DroneSchedule.Count == 0) return;

            float dueAt = m_DroneSchedule[Mathf.Min(m_DronesSpawned, m_DroneSchedule.Count - 1)];
            if (Elapsed < dueAt) return;

            // Soft gate on no-boss rounds: don't dump drones before enough enemies have appeared.
            if (UsesFixedEnemyQuota && TargetEnemyCount > 0)
            {
                float progress = (m_DronesSpawned + 0.35f) / (m_DroneTargetCount + 0.35f);
                int enemyGate = Mathf.FloorToInt(progress * TargetEnemyCount);
                if (TotalSpawned < Mathf.Max(1, enemyGate))
                    return;
            }

            if (SpawnOneDrone())
                m_DronesSpawned++;
            else if (m_DronesSpawned < m_DroneSchedule.Count)
                m_DroneSchedule[m_DronesSpawned] = Elapsed + 1.25f; // retry shortly if no free spawn point
        }

        bool SpawnOneDrone()
        {
            // Prefer spawn points outside the player's view.
            var point = PickSpawnPointOutsideView();
            if (point == null) point = PickSpawnPoint();
            if (point == null) return false;

            var position = point.transform.position;
            if (NavMesh.SamplePosition(position, out var navHit, 3f, NavMesh.AllAreas))
                position = navHit.position;

            var lookDir = m_Player.transform.position - position;
            lookDir.y = 0f;
            var rotation = lookDir.sqrMagnitude > 0.01f
                ? Quaternion.LookRotation(lookDir)
                : point.transform.rotation;

            var drone = Instantiate(dronePrefab, position, rotation);
            drone.name = $"{dronePrefab.name}_{m_DronesSpawned + 1:00}";
            drone.Died += OnEnemyDied;
            m_Alive.Add(drone);
            point.LastUsedTime = Time.time;
            Debug.Log($"[EnemySpawner] Drone spawned at {position} ({m_DronesSpawned + 1}/{m_DroneTargetCount}).");
            return true;
        }

        EnemySpawnPoint PickSpawnPointOutsideView()
        {
            var candidates = new List<EnemySpawnPoint>();
            foreach (var p in m_Points)
            {
                if (p == null || !p.isActiveAndEnabled) continue;
                if (IsOccupied(p)) continue;
                if (Vector3.Distance(p.transform.position, m_Player.transform.position) < Config.minSpawnDistanceFromPlayer) continue;
                if (IsVisibleToPlayer(p.transform.position)) continue;
                candidates.Add(p);
            }
            if (candidates.Count == 0) return null;
            return WeightedPick(candidates, p => p.weight);
        }

        void ClearScenePlacedScheduledRobots()
        {
            var found = FindObjectsByType<EnemyAI>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (int i = 0; i < found.Length; i++)
            {
                var enemy = found[i];
                if (enemy == null) continue;
                if (!enemy.isRoundScheduled && !GameConfig.IsScheduledRobotType(enemy.enemyTypeId))
                    continue;
                // Only strip pre-placed scene objects — runtime spawns are parented under nothing special,
                // but at Start() no scheduled spawns exist yet.
                Debug.LogWarning($"[EnemySpawner] Removing scene-placed scheduled robot '{enemy.name}' so it waits for its spawn slot.");
                Destroy(enemy.gameObject);
            }
        }

        void BeginScheduledRobotSpawns()
        {
            m_ScheduledRobots.Clear();
            m_ScheduledRobotIndex = 0;
            var round = GameManager.Instance != null ? GameManager.Instance.CurrentRound : null;
            if (round == null || round.TotalScheduledRobotCount <= 0) return;

            var queue = new List<EnemyAI>();
            AppendScheduledPrefab(queue, "ACS17_AutoCannon", round.acs17AutoCannonCount);
            AppendScheduledPrefab(queue, "ACS17_LightningGun", round.acs17LightningGunCount);
            AppendScheduledPrefab(queue, "LGT_LightningGun", round.lgtLightningGunCount);
            AppendScheduledPrefab(queue, "RLV_LightningGun", round.rlvLightningGunCount);
            AppendScheduledPrefab(queue, "Tank_Cannon", round.tankCannonCount);
            AppendScheduledPrefab(queue, "Tank_GoussGun", round.tankGoussGunCount);
            if (queue.Count == 0) return;

            // Shuffle so mixed types don't always appear in catalog order.
            for (int i = queue.Count - 1; i > 0; i--)
            {
                int j = Random.Range(0, i + 1);
                (queue[i], queue[j]) = (queue[j], queue[i]);
            }

            // Start after the first normal wave is already out — never at t=0 / briefing end.
            float windowStart = Mathf.Max(Config.startDelaySeconds + 8f, 12f);
            float windowEnd = ResolveScheduledRobotWindowEnd(windowStart);
            float duration = Mathf.Max(1f, windowEnd - windowStart);
            // Center samples in each interval so the first robot is not due the instant the window opens.
            float interval = duration / queue.Count;

            for (int i = 0; i < queue.Count; i++)
            {
                m_ScheduledRobots.Add(new ScheduledRobotSpawn
                {
                    DueAt = windowStart + interval * (i + 0.5f),
                    Prefab = queue[i]
                });
            }

            Debug.Log(
                $"[EnemySpawner] Scheduled robots: count={queue.Count}, window={windowStart:F0}s–{windowEnd:F0}s, " +
                $"interval={interval:F1}s, maxAlive={MaxScheduledRobotsAlive}.");
        }

        float ResolveScheduledRobotWindowEnd(float windowStart)
        {
            if (RoundHasBoss)
            {
                // Boss mode: spread across combat until 10s before the boss appears.
                float end = BossAppearAtSeconds - BossModeRobotLeadSeconds;
                if (end <= windowStart + 1f)
                    end = Mathf.Max(windowStart + 1f, BossAppearAtSeconds * 0.5f);
                return end;
            }

            // Eliminate-all: estimate session length from the enemy quota, then divide that span.
            float avgInterval = (Config.spawnIntervalSeconds + Config.minSpawnIntervalSeconds) * 0.5f;
            float estimated = windowStart + Mathf.Max(45f, TargetEnemyCount * avgInterval * 0.9f);
            return Mathf.Max(windowStart + 20f, estimated);
        }

        void AppendScheduledPrefab(List<EnemyAI> queue, string resourceName, int count)
        {
            if (count <= 0) return;
            var prefab = Resources.Load<EnemyAI>($"Enemies/{resourceName}");
            if (prefab == null)
            {
                Debug.LogWarning($"[EnemySpawner] Scheduled robot prefab missing: Resources/Enemies/{resourceName}");
                return;
            }
            for (int i = 0; i < count; i++)
                queue.Add(prefab);
        }

        void TickScheduledRobotSpawns()
        {
            if (m_ScheduledRobotIndex >= m_ScheduledRobots.Count) return;

            var next = m_ScheduledRobots[m_ScheduledRobotIndex];
            if (Elapsed < next.DueAt) return;

            if (AliveScheduledRobotCount() >= MaxScheduledRobotsAlive)
            {
                // Hold the slot until a living scheduled robot dies — keeps at most two on the field.
                var held = next;
                held.DueAt = Elapsed + 0.75f;
                m_ScheduledRobots[m_ScheduledRobotIndex] = held;
                return;
            }

            if (SpawnOneScheduledRobot(next.Prefab))
                m_ScheduledRobotIndex++;
            else
            {
                var retry = next;
                retry.DueAt = Elapsed + 1.25f;
                m_ScheduledRobots[m_ScheduledRobotIndex] = retry;
            }
        }

        bool SpawnOneScheduledRobot(EnemyAI prefab)
        {
            if (prefab == null) return false;
            var point = PickSpawnPointOutsideView();
            if (point == null) point = PickSpawnPoint();
            if (point == null) return false;

            // Prefer a clear Boss-mesh cell near the spawn point; fall back to a nearby escape search.
            var position = point.transform.position;
            if (!RobotClearance.TryFindEscapePosition(position, 1.35f, EnemyNavMesh.BossAgentTypeId, out position, 2.6f))
                return false;
            position = RobotClearance.Resolve(position, 1.35f, 2.6f, null, agentTypeId: EnemyNavMesh.BossAgentTypeId);
            if (RobotClearance.HasBlockingCollision(position, 1.35f, 2.6f, null))
                return false;

            var lookDir = m_Player.transform.position - position;
            lookDir.y = 0f;
            var rotation = lookDir.sqrMagnitude > 0.01f
                ? Quaternion.LookRotation(lookDir)
                : point.transform.rotation;

            var enemy = Instantiate(prefab, position, rotation);
            enemy.name = $"{prefab.name}_SCH{m_ScheduledRobotIndex + 1:00}";
            // Flag + HP must be applied after Instantiate — Awake runs with the prefab defaults.
            enemy.ConfigureAsRoundScheduled();
            if (enemy.TryGetComponent<NavMeshAgent>(out var agent))
            {
                agent.enabled = false;
                agent.agentTypeID = EnemyNavMesh.BossAgentTypeId;
                agent.radius = Mathf.Clamp(agent.radius > 0.01f ? agent.radius : 1.35f, 0.8f, 1.65f);
                agent.enabled = true;
                agent.Warp(position);
            }
            enemy.Died += OnEnemyDied;
            m_Alive.Add(enemy);
            point.LastUsedTime = Time.time;
            Debug.Log($"[EnemySpawner] Scheduled robot spawned: {enemy.name} at {position} ({m_ScheduledRobotIndex + 1}/{m_ScheduledRobots.Count}).");
            return true;
        }

        bool RoundAllowsNormalEnemies()
        {
            var round = GameManager.Instance != null ? GameManager.Instance.CurrentRound : null;
            // No-boss rounds always spawn the normal quota. Boss rounds can disable normals in Round Tools.
            if (round == null) return true;
            if (!round.hasBoss) return true;
            return round.spawnNormalEnemies;
        }

        bool RoundAllowsSelfDestruct()
        {
            var round = GameManager.Instance != null ? GameManager.Instance.CurrentRound : null;
            // Missing round entry keeps legacy always-on behavior; Round Tools can turn it off per round.
            return round == null || round.spawnSelfDestruct;
        }

        void BeginSelfDestructMinute(float startAtElapsed)
        {
            if (!RoundAllowsSelfDestruct() || selfDestructPrefab == null) return;
            int min = Mathf.Max(1, Config.selfDestructMinPerMinute);
            int max = Mathf.Max(min, Config.selfDestructMaxPerMinute);
            m_SdMinuteStart = startAtElapsed;
            m_SdMinuteTarget = Random.Range(min, max + 1);
            m_SdSpawnedThisMinute = 0;
            // First of the minute soon after the window opens so the "at least 1" guarantee is easy.
            m_NextSdSpawnTime = startAtElapsed + Random.Range(0.5f, 4f);
            Debug.Log($"[EnemySpawner] Self-destruct minute target={m_SdMinuteTarget} (from t={startAtElapsed:F1}s).");
        }

        void TickSelfDestructSpawns()
        {
            if (!RoundAllowsSelfDestruct() || selfDestructPrefab == null) return;
            if (Elapsed >= m_SdMinuteStart + 60f)
                BeginSelfDestructMinute(m_SdMinuteStart + 60f);

            // Guarantee at least one before the minute ends.
            if (m_SdSpawnedThisMinute == 0 && Elapsed >= m_SdMinuteStart + 50f)
                m_NextSdSpawnTime = Mathf.Min(m_NextSdSpawnTime, Elapsed);

            if (Elapsed < m_NextSdSpawnTime) return;
            if (m_SdSpawnedThisMinute >= m_SdMinuteTarget)
            {
                m_NextSdSpawnTime = m_SdMinuteStart + 60f;
                return;
            }

            int remaining = m_SdMinuteTarget - m_SdSpawnedThisMinute;
            int aliveSd = AliveSelfDestructCount();
            int room = Mathf.Max(0, Config.selfDestructMaxAlive - aliveSd);
            if (room <= 0)
            {
                m_NextSdSpawnTime = Elapsed + 0.75f;
                return;
            }

            int want = 1;
            if (remaining >= 2 && room >= 2 && Random.value < Config.selfDestructGroupChance)
                want = Mathf.Min(room, remaining, Random.Range(2, 4)); // 2 or 3

            int spawned = SpawnSelfDestructIndividuals(want);
            m_SdSpawnedThisMinute += spawned;

            if (m_SdSpawnedThisMinute >= m_SdMinuteTarget)
                m_NextSdSpawnTime = m_SdMinuteStart + 60f;
            else
            {
                float minuteEnd = m_SdMinuteStart + 60f;
                float timeLeft = Mathf.Max(1f, minuteEnd - Elapsed);
                int left = m_SdMinuteTarget - m_SdSpawnedThisMinute;
                float gap = Mathf.Clamp(timeLeft / Mathf.Max(1, left + 1), 2f, 18f);
                m_NextSdSpawnTime = Elapsed + Random.Range(gap * 0.6f, gap * 1.2f);
            }
        }

        int SpawnSelfDestructIndividuals(int count)
        {
            if (selfDestructPrefab == null || count <= 0) return 0;

            int spawned = 0;
            var used = new List<Vector3>();
            for (int i = 0; i < count; i++)
            {
                var point = PickSelfDestructSpawnPoint(used);
                if (point == null) break;

                var position = point.transform.position;
                if (NavMesh.SamplePosition(position, out var navHit, 3f, NavMesh.AllAreas))
                    position = navHit.position;

                var lookDir = m_Player.transform.position - position;
                lookDir.y = 0f;
                var rotation = lookDir.sqrMagnitude > 0.01f
                    ? Quaternion.LookRotation(lookDir)
                    : point.transform.rotation;

                var enemy = Instantiate(selfDestructPrefab, position, rotation);
                enemy.name = $"{selfDestructPrefab.name}_SD{m_SdSpawnedThisMinute + spawned + 1:00}";
                enemy.Died += OnEnemyDied;
                m_Alive.Add(enemy);
                point.LastUsedTime = Time.time;
                used.Add(position);
                spawned++;
            }

            if (spawned > 0)
                Debug.Log($"[EnemySpawner] Self-destruct x{spawned} (minute {m_SdSpawnedThisMinute + spawned}/{m_SdMinuteTarget}).");
            return spawned;
        }

        EnemySpawnPoint PickSelfDestructSpawnPoint(List<Vector3> keepAwayFrom)
        {
            float minSep = Mathf.Max(3f, Config.selfDestructMinSeparation);
            var path = new NavMeshPath();

            // Only spawn where a NavMesh path to the player exists. If none, skip this spawn.
            for (int strictness = 2; strictness >= 0; strictness--)
            {
                var candidates = new List<EnemySpawnPoint>();
                foreach (var p in m_Points)
                {
                    if (p == null || !p.isActiveAndEnabled) continue;
                    if (IsOccupied(p)) continue;
                    if (strictness >= 1 && Vector3.Distance(p.transform.position, m_Player.transform.position) < Config.minSpawnDistanceFromPlayer) continue;
                    if (strictness >= 1 && Time.time - p.LastUsedTime < Config.spawnPointCooldownSeconds) continue;
                    if (strictness >= 2 && Config.avoidSpawnPointsInPlayerView && IsVisibleToPlayer(p.transform.position)) continue;

                    bool tooClose = false;
                    for (int i = 0; i < keepAwayFrom.Count; i++)
                    {
                        if (Vector3.Distance(p.transform.position, keepAwayFrom[i]) < minSep)
                        {
                            tooClose = true;
                            break;
                        }
                    }
                    if (tooClose) continue;
                    if (!CanNavMeshReachPlayer(p.transform.position, path)) continue;

                    candidates.Add(p);
                }
                if (candidates.Count > 0) return WeightedPick(candidates, sp => sp.weight);
            }

            return null;
        }

        bool CanNavMeshReachPlayer(Vector3 from, NavMeshPath path)
        {
            if (m_Player == null) return false;
            if (!NavMesh.SamplePosition(from, out var start, 3f, NavMesh.AllAreas)) return false;
            if (!NavMesh.SamplePosition(m_Player.transform.position, out var end, 3f, NavMesh.AllAreas)) return false;
            if (!NavMesh.CalculatePath(start.position, end.position, NavMesh.AllAreas, path)) return false;
            return path.status == NavMeshPathStatus.PathComplete;
        }

        int AliveNormalCount()
        {
            int n = 0;
            for (int i = 0; i < m_Alive.Count; i++)
            {
                var e = m_Alive[i];
                // Handgun director only — self-destruct, drones, and Round Tools mechs have their own caps.
                if (e != null && !e.isSelfDestruct && !e.isRoundScheduled) n++;
            }
            return n;
        }

        int AliveScheduledRobotCount()
        {
            int n = 0;
            for (int i = 0; i < m_Alive.Count; i++)
            {
                var e = m_Alive[i];
                if (e != null && e.isRoundScheduled && e.State != EnemyAI.AIState.Dead) n++;
            }
            return n;
        }

        int AliveSelfDestructCount()
        {
            int n = 0;
            for (int i = 0; i < m_Alive.Count; i++)
            {
                var e = m_Alive[i];
                // Ground kamikazes only — drones use a separate round-tools quota.
                if (e != null && e.isSelfDestruct && !e.isFlying) n++;
            }
            return n;
        }

        public float CurrentInterval()
        {
            float decreased = Config.spawnIntervalSeconds - Config.spawnIntervalDecreasePerMinute * (Elapsed / 60f);
            return Mathf.Max(Config.minSpawnIntervalSeconds, decreased);
        }

        public int CurrentMaxAlive()
        {
            int steps = Config.maxAliveIncreaseEverySeconds > 0f ? Mathf.FloorToInt(Elapsed / Config.maxAliveIncreaseEverySeconds) : 0;
            return Mathf.Min(Config.maxAliveEnemiesCap, Config.initialMaxAliveEnemies + steps);
        }

        void SpawnOne()
        {
            var point = PickSpawnPoint();
            var prefab = PickEnemyPrefab();
            if (point == null || prefab == null) return;

            var position = point.transform.position;
            if (NavMesh.SamplePosition(position, out var navHit, 3f, NavMesh.AllAreas)) position = navHit.position;

            var lookDir = m_Player.transform.position - position;
            lookDir.y = 0f;
            var rotation = lookDir.sqrMagnitude > 0.01f ? Quaternion.LookRotation(lookDir) : point.transform.rotation;

            var enemy = Instantiate(prefab, position, rotation);
            enemy.name = $"{prefab.name}_{++TotalSpawned:00}";
            enemy.Died += OnEnemyDied;
            m_Alive.Add(enemy);
            point.LastUsedTime = Time.time;
        }

        bool ResolveHasBoss()
        {
            var round = GameManager.Instance != null ? GameManager.Instance.CurrentRound : null;
            if (round != null) return round.hasBoss;
            return bossPrefab != null;
        }

        float ResolveBossAppearAt()
        {
            var round = GameManager.Instance != null ? GameManager.Instance.CurrentRound : null;
            if (round != null && round.timeLimitSeconds > 0f)
                return Mathf.Max(0.1f, round.timeLimitSeconds);
            return Mathf.Max(0.1f, Config.stopSpawningAfterSeconds + GameConfig.Current.boss.spawnDelaySeconds);
        }

        float ResolveStopSpawningAt()
        {
            // No-boss rounds stop by quota, not by clock.
            if (UsesFixedEnemyQuota) return float.PositiveInfinity;
            var round = GameManager.Instance != null ? GameManager.Instance.CurrentRound : null;
            if (round != null && round.hasBoss && round.timeLimitSeconds > 0f)
                return Mathf.Max(0f, round.timeLimitSeconds - GameConfig.Current.boss.spawnDelaySeconds);
            return Config.stopSpawningAfterSeconds;
        }

        int ResolveTargetEnemyCount()
        {
            var round = GameManager.Instance != null ? GameManager.Instance.CurrentRound : null;
            if (round != null && !round.hasBoss)
                return Mathf.Max(1, round.enemySpawnCount);
            return int.MaxValue;
        }

        void SpawnBoss()
        {
            m_BossSpawned = true;
            if (!RoundHasBoss) return;
            if (bossPrefab == null)
            {
                Debug.LogError("[EnemySpawner] No boss prefab assigned.");
                return;
            }
            if (bossSpawnPoint == null) bossSpawnPoint = FindAnyObjectByType<BossSpawnPoint>();

            Vector3 position;
            if (bossSpawnPoint != null) position = bossSpawnPoint.transform.position;
            else
            {
                Debug.LogWarning("[EnemySpawner] No BossSpawnPoint in the scene; using a normal spawn point.");
                var fallback = PickSpawnPoint();
                if (fallback == null) return;
                position = fallback.transform.position;
            }
            if (NavMesh.SamplePosition(position, out var navHit, 3f, NavMesh.AllAreas)) position = navHit.position;

            var lookDir = m_Player.transform.position - position;
            lookDir.y = 0f;
            var rotation = lookDir.sqrMagnitude > 0.01f ? Quaternion.LookRotation(lookDir) : Quaternion.identity;

            Boss = Instantiate(bossPrefab, position, rotation);
            Boss.name = bossPrefab.name;
            // Boss HP is shown on the HUD only — strip any world billboard health bar.
            foreach (var bar in Boss.GetComponentsInChildren<WorldHealthBar>(true))
                Destroy(bar);
            // Keep the authored Handgun01 scale, including for future replacement bosses.
            Boss.Died += OnEnemyDied;
            m_Alive.Add(Boss);
            Debug.Log($"[EnemySpawner] Boss spawned at {position}.");
            BossSpawned?.Invoke(Boss);
        }

        void OnEnemyDied(EnemyAI enemy)
        {
            m_Alive.Remove(enemy);
            if (GameManager.Instance != null) GameManager.Instance.RegisterKill();

            // Original refill: while still spawning (and under quota on no-boss rounds), fill open slots sooner.
            if (m_Stopped || !IsSpawning) return;
            if (UsesFixedEnemyQuota && TotalSpawned >= TargetEnemyCount) return;
            float replaceAt = Elapsed + Mathf.Max(0f, Config.respawnDelaySeconds);
            if (replaceAt < m_NextSpawnTime) m_NextSpawnTime = replaceAt;
        }

        EnemySpawnPoint PickSpawnPoint()
        {
            // Try strict rules first, then relax them so a spawn always happens.
            for (int strictness = 2; strictness >= 0; strictness--)
            {
                var candidates = new List<EnemySpawnPoint>();
                foreach (var p in m_Points)
                {
                    if (p == null || !p.isActiveAndEnabled) continue;
                    if (IsOccupied(p)) continue;
                    if (strictness >= 1 && Vector3.Distance(p.transform.position, m_Player.transform.position) < Config.minSpawnDistanceFromPlayer) continue;
                    if (strictness >= 1 && Time.time - p.LastUsedTime < Config.spawnPointCooldownSeconds) continue;
                    if (strictness >= 2 && Config.avoidSpawnPointsInPlayerView && IsVisibleToPlayer(p.transform.position)) continue;
                    candidates.Add(p);
                }
                if (candidates.Count > 0) return WeightedPick(candidates, p => p.weight);
            }
            return null;
        }

        EnemyAI PickEnemyPrefab()
        {
            var unlocked = new List<EnemyAI>();
            foreach (var prefab in enemyPrefabs)
            {
                if (prefab == null) continue;
                // Combat-system mechs use the Round Tools schedule only — never the normal wave picker.
                if (GameConfig.IsScheduledRobotType(prefab.enemyTypeId)) continue;
                if (Elapsed >= GameConfig.Current.GetEnemyType(prefab.enemyTypeId).unlockAfterSeconds) unlocked.Add(prefab);
            }
            if (unlocked.Count == 0)
            {
                foreach (var prefab in enemyPrefabs)
                {
                    if (prefab == null || GameConfig.IsScheduledRobotType(prefab.enemyTypeId)) continue;
                    return prefab;
                }
                return null;
            }
            return WeightedPick(unlocked, p => GameConfig.Current.GetEnemyType(p.enemyTypeId).spawnWeight);
        }

        bool IsOccupied(EnemySpawnPoint point)
        {
            foreach (var enemy in m_Alive)
            {
                if (enemy == null) continue;
                float clearance = 1.5f;
                var agent = enemy.GetComponent<NavMeshAgent>();
                if (agent != null && agent.radius > 0.01f)
                    // Keep a little padding beyond the agent's own footprint so large mechs don't stack.
                    clearance = Mathf.Max(clearance, agent.radius * 2.1f);
                else if (enemy.isRoundScheduled)
                    clearance = 3.2f;
                if (Vector3.Distance(enemy.transform.position, point.transform.position) < clearance)
                    return true;
            }
            return false;
        }

        bool IsVisibleToPlayer(Vector3 position)
        {
            if (m_PlayerCamera == null) return false;
            var target = position + Vector3.up * 1.2f;
            var viewport = m_PlayerCamera.WorldToViewportPoint(target);
            bool inFrustum = viewport.z > 0f && viewport.x > -0.05f && viewport.x < 1.05f && viewport.y > -0.05f && viewport.y < 1.05f;
            if (!inFrustum) return false;

            var eye = m_PlayerCamera.transform.position;
            var dir = target - eye;
            return !Physics.Raycast(eye, dir.normalized, dir.magnitude - 0.3f, ~0, QueryTriggerInteraction.Ignore);
        }

        static T WeightedPick<T>(List<T> items, Func<T, float> weight)
        {
            float total = 0f;
            foreach (var item in items) total += Mathf.Max(0f, weight(item));
            if (total <= 0f) return items[Random.Range(0, items.Count)];

            float roll = Random.value * total;
            foreach (var item in items)
            {
                roll -= Mathf.Max(0f, weight(item));
                if (roll <= 0f) return item;
            }
            return items[items.Count - 1];
        }
    }
}
