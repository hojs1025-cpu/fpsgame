using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace FPSGame
{
    /// <summary>
    /// Fixed-position battlefield camera. It never follows the mouse or the player's cover pose.
    /// It works in "shots": it picks a framing, moves to it, and then holds still. A new shot is chosen only when a
    /// visible enemy is about to leave the frame, the frame is much wider than needed, or the camera starts/stops
    /// focusing on enemies that attack the player a lot. When the boss appears it hard-locks onto the boss.
    /// Otherwise it prefers the densest nearby enemy cluster so far-away robots stay large enough to shoot.
    /// While the player hides (Idle) the view widens and tilts down so the cover is visible.
    /// The first enemy hit after leaving Idle snaps the camera onto that target so they appear larger.
    /// Tunables live in config.json → "camera".
    /// </summary>
    [RequireComponent(typeof(Camera))]
    public class CombatCamera : MonoBehaviour
    {
        public static CombatCamera Instance { get; private set; }

        [Tooltip("Field of view used to draw the first-person weapon, independent of zoom.")]
        public float weaponFieldOfView = 60f;
        [Tooltip("Seconds between line-of-sight checks against enemies.")]
        public float visibilityCheckInterval = 0.15f;
        [Tooltip("World-space radius used to group enemies into a shootable cluster.")]
        public float enemyClusterRadius = 16f;
        [Tooltip("How long to hard-hold the boss after he spawns.")]
        public float bossFocusHoldSeconds = 12f;

        public const string WeaponLayerName = "FirstPersonWeapon";

        public Camera Camera { get; private set; }
        public IReadOnlyList<EnemyAI> FocusTargets => m_Focus;
        public IReadOnlyList<EnemyAI> TrackedTargets => m_Tracked;
        public float ShotFieldOfView => m_ShotFov;

        static CameraConfig Config => GameConfig.Current.camera;

        struct Attack
        {
            public float time;
            public EnemyAI attacker;
            public float amount;
        }

        readonly List<Attack> m_Attacks = new List<Attack>();
        readonly List<EnemyAI> m_Focus = new List<EnemyAI>();
        readonly List<EnemyAI> m_Tracked = new List<EnemyAI>();
        readonly List<EnemyAI> m_VisibleScratch = new List<EnemyAI>();
        readonly List<Vector3> m_Points = new List<Vector3>();
        readonly Dictionary<EnemyAI, float> m_LastSeen = new Dictionary<EnemyAI, float>();
        readonly Dictionary<EnemyAI, float> m_FocusUntil = new Dictionary<EnemyAI, float>();
        readonly RaycastHit[] m_Hits = new RaycastHit[16];

        EnemySpawner m_Spawner;
        PlayerController m_Player;
        EnemyAI m_PriorityBoss;
        EnemyAI m_StickyClusterCenter;
        float m_StickyClusterUntil;
        bool m_BossHooked;
        bool m_BossRevealPending;
        Quaternion m_BaseRotation;
        float m_BaseFov;
        Quaternion m_ShotRotation;
        float m_ShotFov;
        float m_LastReframeTime = -999f;
        float m_LastTrackedTime = -999f;
        float m_TooWideSince;
        float m_NextVisibilityCheck;
        bool m_ShotIsFocus;
        bool m_ForceBossShot;
        bool m_ForcePlayerShot;
        bool m_AwaitFirstPeekShot;
        bool m_BossDeathFocus;
        float m_IdleBlend;
        Vector3 m_ShakeOffset;
        Vector3 m_ShakeVelocity;
        float m_ShakeTrauma;

        /// <summary>Hold a settled zoom/shot this long so the player can aim.</summary>
        float ShotHoldSeconds => Mathf.Clamp(Config.reframeHoldSeconds, 4f, 5f);

        void Awake()
        {
            Instance = this;
            Camera = GetComponent<Camera>();
            // Detach so the player's hide/peek movement never moves the view.
            transform.SetParent(null, true);
        }

        void OnDestroy()
        {
            PlayerController.StateChanged -= OnPlayerStateChanged;
            if (m_Player != null && m_Player.Health != null)
                m_Player.Health.Damaged -= OnPlayerDamaged;
            if (GameManager.Instance != null)
                GameManager.Instance.BossSpawned -= OnBossAppeared;
            if (m_Spawner != null)
                m_Spawner.BossSpawned -= OnBossAppeared;
            if (Instance == this) Instance = null;
        }

        Transform m_Anchor;

        void Start()
        {
            m_Player = FindAnyObjectByType<PlayerController>();
            m_Anchor = m_Player != null && m_Player.coverAnchor != null ? m_Player.coverAnchor : transform;
            m_Spawner = FindAnyObjectByType<EnemySpawner>();

            PlaceAtAnchor(true);
            m_ShotRotation = m_BaseRotation;
            m_ShotFov = m_BaseFov;
            m_IdleBlend = IsHiding() ? 1f : 0f;
            ApplyView(1f);

            if (m_Player != null && m_Player.weapon != null) SetupWeaponCamera(m_Player.weapon);
            if (m_Player != null && m_Player.Health != null)
                m_Player.Health.Damaged += OnPlayerDamaged;
            PlayerController.StateChanged += OnPlayerStateChanged;
        }

        void OnPlayerStateChanged(PlayerController player, PlayerState state)
        {
            // Leaving cover: the first enemy this peek hits gets a tight zoom.
            if (state == PlayerState.Shoot) m_AwaitFirstPeekShot = true;
            else if (state == PlayerState.Idle)
            {
                m_AwaitFirstPeekShot = false;
                m_ForcePlayerShot = false;
            }
        }

        void OnPlayerDamaged(Health health, float amount)
        {
            float strength = Mathf.Clamp(amount / Mathf.Max(1f, health.Max), 0.08f, 0.45f);
            m_ShakeTrauma = Mathf.Min(1f, m_ShakeTrauma + strength * 1.8f);
            Vector3 kickDir = -transform.forward;
            for (int i = m_Attacks.Count - 1; i >= 0; i--)
            {
                if (m_Attacks[i].attacker == null || Time.time - m_Attacks[i].time > 2f) continue;
                kickDir = (transform.position - m_Attacks[i].attacker.transform.position).normalized;
                break;
            }
            kickDir.y = Mathf.Clamp(kickDir.y, -0.2f, 0.35f);
            m_ShakeOffset += kickDir * (0.045f + strength * 0.12f);
            m_ShakeOffset += transform.right * (UnityEngine.Random.Range(-0.03f, 0.03f) * (0.5f + strength));
            ShotAudio.PlayPlayerHit(0.7f + strength * 0.35f);
        }

        /// <summary>
        /// Called by <see cref="UserPositionRig"/> whenever User-Position moves, so the camera, cover and weapon stay locked to it.
        /// </summary>
        public void FollowAnchor(Transform anchor)
        {
            if (anchor == null) return;
            bool moved = m_Anchor != anchor || (m_Anchor != null && (m_Anchor.position - m_LastAnchorPos).sqrMagnitude > 0.0001f)
                         || (m_Anchor != null && Quaternion.Angle(m_Anchor.rotation, m_LastAnchorRot) > 0.05f);
            m_Anchor = anchor;
            if (!moved && Application.isPlaying) return;
            PlaceAtAnchor(!Application.isPlaying);
            m_LastAnchorPos = anchor.position;
            m_LastAnchorRot = anchor.rotation;
        }

        Vector3 m_LastAnchorPos;
        Quaternion m_LastAnchorRot;

        void PlaceAtAnchor(bool recomputeBase)
        {
            if (m_Anchor == null) return;
            var anchorPos = m_Anchor.position;
            transform.position = anchorPos + Vector3.up * Config.height;
            if (recomputeBase || !Application.isPlaying) ComputeBaseView();

            var forward = (Application.isPlaying ? m_ShotRotation : m_BaseRotation) * Vector3.forward;
            forward.y = 0f;
            if (forward.sqrMagnitude > 0.001f)
                transform.position = anchorPos + Vector3.up * Config.height + forward.normalized * Config.forwardOffset;
            if (recomputeBase || !Application.isPlaying)
            {
                ComputeBaseView();
                if (!Application.isPlaying)
                {
                    m_ShotRotation = m_BaseRotation;
                    m_ShotFov = m_BaseFov;
                    transform.rotation = m_BaseRotation;
                    if (Camera != null) Camera.fieldOfView = m_BaseFov;
                }
            }
        }

        /// <summary>
        /// Renders the first-person weapon with its own fixed-FOV overlay camera so zooming never pushes it off screen.
        /// </summary>
        void SetupWeaponCamera(PlayerWeapon weapon)
        {
            int layer = LayerMask.NameToLayer(WeaponLayerName);
            if (layer < 0)
            {
                Debug.LogWarning($"[CombatCamera] Layer '{WeaponLayerName}' missing; the weapon may leave the view when zoomed.");
                return;
            }

            foreach (var t in weapon.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;
            Camera.cullingMask &= ~(1 << layer);

            var go = new GameObject("WeaponCamera");
            go.transform.SetParent(transform, false);
            var weaponCamera = go.AddComponent<Camera>();
            weaponCamera.fieldOfView = weaponFieldOfView;
            weaponCamera.nearClipPlane = 0.01f;
            weaponCamera.farClipPlane = 10f;
            weaponCamera.cullingMask = 1 << layer;
            weaponCamera.GetUniversalAdditionalCameraData().renderType = CameraRenderType.Overlay;
            Camera.GetUniversalAdditionalCameraData().cameraStack.Add(weaponCamera);

            weapon.ViewModelCamera = weaponCamera;
        }

        /// <summary>Called when an enemy shoots at the player.</summary>
        public static void ReportAttack(EnemyAI attacker, float amount)
        {
            if (Instance == null || attacker == null) return;
            Instance.m_Attacks.Add(new Attack { time = Time.time, attacker = attacker, amount = amount });
        }

        /// <summary>
        /// First enemy hit after leaving Idle: snap out of the wide cover view and zoom so that enemy reads larger.
        /// </summary>
        public static void ReportPlayerHit(EnemyAI target)
        {
            if (Instance == null || target == null) return;
            Instance.OnPlayerHitEnemy(target);
        }

        void OnPlayerHitEnemy(EnemyAI target)
        {
            if (target.State == EnemyAI.AIState.Dead) return;
            if (!m_AwaitFirstPeekShot && m_IdleBlend < 0.2f) return;

            m_AwaitFirstPeekShot = false;
            m_LastSeen[target] = Time.time;
            m_FocusUntil[target] = Time.time + Mathf.Max(Config.focusHoldSeconds, ShotHoldSeconds);
            m_StickyClusterCenter = target;
            m_StickyClusterUntil = Time.time + ShotHoldSeconds;
            m_IdleBlend = 0f;
            m_ForcePlayerShot = true;
            m_LastReframeTime = -999f;
        }

        void ComputeBaseView()
        {
            m_Points.Clear();
            var root = m_Spawner != null ? m_Spawner.spawnPointsRoot : null;
            if (root != null)
                foreach (var point in root.GetComponentsInChildren<EnemySpawnPoint>())
                    AddBodyPoints(point.transform.position);

            if (m_Points.Count == 0)
            {
                m_BaseRotation = transform.rotation;
                m_BaseFov = Config.maxFieldOfView;
                return;
            }
            m_BaseRotation = Quaternion.LookRotation(AverageDirection(m_Points));
            m_BaseFov = Mathf.Clamp(RequiredFov(m_BaseRotation, m_Points), Config.minFieldOfView, Config.maxFieldOfView);
        }

        void LateUpdate()
        {
            EnsureBossHook();
            if (m_BossDeathFocus && (m_PriorityBoss == null))
            {
                m_BossDeathFocus = false;
                m_ForceBossShot = false;
            }
            else if (m_PriorityBoss != null && m_PriorityBoss.State == EnemyAI.AIState.Dead && !m_BossDeathFocus)
            {
                m_PriorityBoss = null;
                m_BossRevealPending = false;
                m_ForceBossShot = false;
            }

            if (Time.time >= m_NextVisibilityCheck)
            {
                m_NextVisibilityCheck = Time.time + visibilityCheckInterval;
                UpdateVisibility();
            }
            UpdateFocus();
            UpdateTracked();
            UpdateShot();

            // Don't idle-tilt away while a visible boss is framed, or right after a peek-shot zoom.
            float idleTarget = !m_BossDeathFocus && IsHiding() && !BossIsVisible && !m_ForcePlayerShot ? 1f : 0f;
            m_IdleBlend = Mathf.MoveTowards(m_IdleBlend, idleTarget, Time.deltaTime * 2.5f);
            float blend = m_BossDeathFocus
                ? 1f - Mathf.Exp(-Config.rotateSpeed * 2.5f * Time.deltaTime)
                : 1f - Mathf.Exp(-Config.rotateSpeed * Time.deltaTime);
            ApplyView(blend);
        }

        /// <summary>Hard-lock the combat camera on the dying boss until it despawns.</summary>
        public static void BeginBossDeathFocus(EnemyAI boss)
        {
            if (Instance == null || boss == null) return;
            Instance.m_PriorityBoss = boss;
            Instance.m_BossDeathFocus = true;
            Instance.m_BossRevealPending = false;
            Instance.m_ForceBossShot = true;
            Instance.m_ForcePlayerShot = false;
            Instance.m_IdleBlend = 0f;
            Instance.m_LastReframeTime = -999f;
            Instance.m_LastSeen[boss] = Time.time;
        }

        void EnsureBossHook()
        {
            if (m_BossHooked) return;
            if (GameManager.Instance != null)
            {
                GameManager.Instance.BossSpawned += OnBossAppeared;
                m_BossHooked = true;
                return;
            }
            if (m_Spawner == null) m_Spawner = FindAnyObjectByType<EnemySpawner>();
            if (m_Spawner != null)
            {
                m_Spawner.BossSpawned += OnBossAppeared;
                m_BossHooked = true;
            }
        }

        void OnBossAppeared(EnemyAI boss)
        {
            if (boss == null) return;
            // Remember the boss, but do not snap the camera until he is actually visible.
            m_PriorityBoss = boss;
            m_BossRevealPending = true;
            m_ForceBossShot = false;
        }

        bool IsHiding()
        {
            return m_Player != null && m_Player.State == PlayerState.Idle && m_Player.TimeInState >= Config.idleCameraDelay;
        }

        bool HasPriorityBoss =>
            m_PriorityBoss != null && (m_PriorityBoss.State != EnemyAI.AIState.Dead || m_BossDeathFocus);

        /// <summary>Boss focus when visible — or always during the death cinematic.</summary>
        bool BossIsVisible =>
            HasPriorityBoss && (m_BossDeathFocus || IsVisible(m_PriorityBoss));

        void ApplyView(float t)
        {
            float idle = Mathf.SmoothStep(0f, 1f, m_IdleBlend);
            var idleRotation = m_ShotRotation * Quaternion.Euler(Config.idlePitchDownDegrees, 0f, 0f);
            float idleFov = Mathf.Max(m_ShotFov + Config.idleExtraFieldOfView, Config.idleMinFieldOfView);

            var rotation = Quaternion.Slerp(m_ShotRotation, idleRotation, idle);
            float fov = Mathf.Lerp(m_ShotFov, idleFov, idle);

            UpdateHitShake(out var shakeRot);
            transform.rotation = Quaternion.Slerp(transform.rotation, rotation, t) * shakeRot;
            float zoomT = t >= 1f ? 1f : 1f - Mathf.Exp(-Config.zoomSpeed * Time.deltaTime);
            Camera.fieldOfView = Mathf.Lerp(Camera.fieldOfView, fov, zoomT);

            if (m_Anchor != null)
            {
                var forward = (Application.isPlaying ? m_ShotRotation : m_BaseRotation) * Vector3.forward;
                forward.y = 0f;
                var basePos = m_Anchor.position + Vector3.up * Config.height;
                if (forward.sqrMagnitude > 0.001f)
                    basePos += forward.normalized * Config.forwardOffset;
                transform.position = basePos + m_ShakeOffset;
            }
        }

        void UpdateHitShake(out Quaternion shakeRotation)
        {
            float dt = Time.deltaTime;
            m_ShakeTrauma = Mathf.MoveTowards(m_ShakeTrauma, 0f, dt * 1.6f);
            float shake = m_ShakeTrauma * m_ShakeTrauma;
            if (shake > 0.001f)
            {
                float yaw = Mathf.Sin(Time.time * 42f) * shake * 2.4f;
                float pitch = Mathf.Cos(Time.time * 51f) * shake * 1.8f;
                float roll = Mathf.Sin(Time.time * 37f) * shake * 1.2f;
                shakeRotation = Quaternion.Euler(pitch, yaw, roll);
            }
            else shakeRotation = Quaternion.identity;

            m_ShakeOffset = Vector3.SmoothDamp(m_ShakeOffset, Vector3.zero, ref m_ShakeVelocity, 0.08f, 12f, dt);
        }

        /// <summary>An enemy counts as visible when the camera has a clear line to its chest or head.</summary>
        void UpdateVisibility()
        {
            if (m_Spawner == null) return;
            foreach (var enemy in m_Spawner.AliveEnemies)
            {
                if (enemy == null || enemy.State == EnemyAI.AIState.Dead) continue;
                var feet = enemy.transform.position;
                if (HasLineOfSight(feet + Vector3.up * 1.2f) || HasLineOfSight(feet + Vector3.up * 1.8f))
                    m_LastSeen[enemy] = Time.time;
            }
        }

        bool HasLineOfSight(Vector3 target)
        {
            var origin = transform.position;
            var delta = target - origin;
            int count = Physics.RaycastNonAlloc(origin, delta.normalized, m_Hits, delta.magnitude, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                var col = m_Hits[i].collider;
                if (col.GetComponentInParent<EnemyAI>() != null || col.GetComponentInParent<PlayerController>() != null) continue;
                return false;
            }
            return true;
        }

        bool IsVisible(EnemyAI enemy)
        {
            return enemy != null && enemy.State != EnemyAI.AIState.Dead &&
                   m_LastSeen.TryGetValue(enemy, out var seen) && Time.time - seen <= Config.lostEnemyGraceSeconds;
        }

        void UpdateFocus()
        {
            float cutoff = Time.time - Config.focusWindowSeconds;
            m_Attacks.RemoveAll(a => a.time < cutoff || a.attacker == null || a.attacker.State == EnemyAI.AIState.Dead);

            var totals = new Dictionary<EnemyAI, float>();
            foreach (var attack in m_Attacks)
            {
                totals.TryGetValue(attack.attacker, out var sum);
                totals[attack.attacker] = sum + attack.amount;
            }

            foreach (var pair in totals)
                if (pair.Value >= Config.focusAttackThreshold) m_FocusUntil[pair.Key] = Time.time + Config.focusHoldSeconds;

            // Only lock onto the boss once he is in clear view (or during death cinematic).
            if (BossIsVisible)
            {
                m_FocusUntil[m_PriorityBoss] = Mathf.Max(
                    m_FocusUntil.TryGetValue(m_PriorityBoss, out var until) ? until : 0f,
                    Time.time + Mathf.Max(0.75f, bossFocusHoldSeconds));
                if (m_BossRevealPending || m_BossDeathFocus)
                {
                    m_BossRevealPending = false;
                    m_ForceBossShot = true;
                    m_IdleBlend = 0f;
                    if (m_BossDeathFocus) m_LastReframeTime = -999f;
                }
            }

            m_Focus.Clear();
            var expired = new List<EnemyAI>();
            foreach (var pair in m_FocusUntil)
            {
                bool keepDyingBoss = m_BossDeathFocus && pair.Key == m_PriorityBoss;
                if (pair.Key == null || (!keepDyingBoss && pair.Key.State == EnemyAI.AIState.Dead) || Time.time > pair.Value)
                    expired.Add(pair.Key);
                else if (keepDyingBoss || IsVisible(pair.Key)) m_Focus.Add(pair.Key);
            }
            foreach (var key in expired) m_FocusUntil.Remove(key);

            // Visible boss leads the focus list so framing prioritizes him.
            if (BossIsVisible)
            {
                m_Focus.Remove(m_PriorityBoss);
                m_Focus.Insert(0, m_PriorityBoss);
            }
        }

        void UpdateTracked()
        {
            m_Tracked.Clear();
            if (BossIsVisible)
            {
                m_Tracked.Add(m_PriorityBoss);
            }
            else if (m_ForcePlayerShot
                     && m_StickyClusterCenter != null
                     && m_StickyClusterCenter.State != EnemyAI.AIState.Dead
                     && IsVisible(m_StickyClusterCenter))
            {
                // First hit after Idle: frame only that enemy so the zoom reads clearly.
                m_Tracked.Add(m_StickyClusterCenter);
            }
            else if (m_Focus.Count > 0)
            {
                m_Tracked.AddRange(m_Focus);
            }
            else
            {
                SelectDenseEnemyCluster(m_Tracked);
            }

            if (m_Tracked.Count > 0) m_LastTrackedTime = Time.time;

            var stale = new List<EnemyAI>();
            foreach (var key in m_LastSeen.Keys)
                if (key == null || key.State == EnemyAI.AIState.Dead) stale.Add(key);
            foreach (var key in stale) m_LastSeen.Remove(key);
        }

        /// <summary>
        /// Frames the densest visible group so far-away robots stay large enough to shoot,
        /// instead of zooming out to fit every enemy on screen.
        /// Keeps the same cluster center while a shot is held so framing does not thrash.
        /// </summary>
        void SelectDenseEnemyCluster(List<EnemyAI> into)
        {
            if (m_Spawner == null) return;

            m_VisibleScratch.Clear();
            foreach (var enemy in m_Spawner.AliveEnemies)
                if (IsVisible(enemy)) m_VisibleScratch.Add(enemy);

            if (m_VisibleScratch.Count == 0)
            {
                m_StickyClusterCenter = null;
                return;
            }

            float radius = Mathf.Max(8f, enemyClusterRadius);

            // Hold the previous cluster during the shot lock so the camera does not jump mid-aim.
            if (m_StickyClusterCenter != null
                && m_StickyClusterCenter.State != EnemyAI.AIState.Dead
                && Time.time < m_StickyClusterUntil)
            {
                foreach (var enemy in m_VisibleScratch)
                {
                    if ((enemy.transform.position - m_StickyClusterCenter.transform.position).sqrMagnitude <= radius * radius)
                        into.Add(enemy);
                }
                if (into.Count == 0 && m_VisibleScratch.Contains(m_StickyClusterCenter))
                    into.Add(m_StickyClusterCenter);
                if (into.Count > 0) return;
            }

            if (m_VisibleScratch.Count <= 2)
            {
                into.AddRange(m_VisibleScratch);
                m_StickyClusterCenter = m_VisibleScratch[0];
                m_StickyClusterUntil = Time.time + ShotHoldSeconds;
                return;
            }

            EnemyAI bestCenter = null;
            float bestScore = float.NegativeInfinity;

            foreach (var center in m_VisibleScratch)
            {
                int neighbors = 0;
                foreach (var other in m_VisibleScratch)
                {
                    if ((other.transform.position - center.transform.position).sqrMagnitude <= radius * radius)
                        neighbors++;
                }

                float camDist = Vector3.Distance(transform.position, center.transform.position);
                float score = neighbors * 12f - camDist * 0.2f;
                if (score > bestScore)
                {
                    bestScore = score;
                    bestCenter = center;
                }
            }

            if (bestCenter == null)
            {
                into.AddRange(m_VisibleScratch);
                return;
            }

            m_StickyClusterCenter = bestCenter;
            m_StickyClusterUntil = Time.time + ShotHoldSeconds;

            foreach (var enemy in m_VisibleScratch)
            {
                if ((enemy.transform.position - bestCenter.transform.position).sqrMagnitude <= radius * radius)
                    into.Add(enemy);
            }
        }

        /// <summary>Decides whether the current shot still works; only then picks a new one.</summary>
        void UpdateShot()
        {
            bool focusing = m_Focus.Count > 0 || BossIsVisible;
            float sinceReframe = Time.time - m_LastReframeTime;
            bool forceBoss = BossIsVisible && (m_ForceBossShot || m_BossDeathFocus);
            bool forcePlayer = m_ForcePlayerShot && m_Tracked.Count > 0;
            float hold = ShotHoldSeconds;

            // Once a zoom/shot settles, keep it still for 4–5s so the player can aim.
            if (!forceBoss && !forcePlayer && sinceReframe < hold)
                return;

            Quaternion rotation;
            float fov;
            if (m_Tracked.Count == 0)
            {
                m_TooWideSince = Time.time;
                if (!forceBoss && !forcePlayer && Time.time - m_LastTrackedTime < Config.returnToOverviewDelay) return;
                rotation = m_BaseRotation;
                fov = m_BaseFov;
            }
            else
            {
                m_Points.Clear();
                foreach (var enemy in m_Tracked) AddBodyPoints(enemy.transform.position);

                bool focusChanged = focusing != m_ShotIsFocus;
                float halfNeeded = HalfAngle(m_ShotRotation, m_Points);
                bool leavingFrame = halfNeeded > m_ShotFov * 0.5f - Config.edgeMarginDegrees;
                bool tooWide = (halfNeeded + Config.framePaddingDegrees) * 2f < m_ShotFov - Config.zoomInSlackDegrees;
                if (!tooWide) m_TooWideSince = Time.time;
                tooWide &= Time.time - m_TooWideSince >= Config.zoomInDelaySeconds;

                if (!forceBoss && !forcePlayer && !focusChanged && !leavingFrame && !tooWide) return;

                ComputeShot(m_Points, out rotation, out fov, allowWidePan: BossIsVisible);

                if (BossIsVisible)
                {
                    // Death cinematic: pull in tightly so the boss fills the center of the frame.
                    float t = m_BossDeathFocus ? 0.08f : 0.22f;
                    float bossFov = Mathf.Lerp(Config.minFieldOfView, Config.maxFieldOfView, t);
                    fov = Mathf.Min(fov, bossFov);
                    fov = Mathf.Max(fov, Config.minFieldOfView);
                }
                else if (forcePlayer || m_Tracked.Count == 1)
                {
                    // Peek-shot / single-target: pull in so the enemy fills more of the frame.
                    float dist = Vector3.Distance(transform.position, m_Tracked[0].transform.position);
                    float tight = Mathf.Lerp(Config.minFieldOfView, Config.maxFieldOfView, dist > 18f ? 0.2f : 0.32f);
                    fov = Mathf.Min(fov, tight);
                    fov = Mathf.Max(fov, Config.minFieldOfView);
                }
                else if (m_Tracked.Count > 0)
                {
                    float avgDist = 0f;
                    foreach (var enemy in m_Tracked)
                        avgDist += Vector3.Distance(transform.position, enemy.transform.position);
                    avgDist /= m_Tracked.Count;
                    if (avgDist > 22f)
                    {
                        float tight = Mathf.Lerp(Config.minFieldOfView, Config.maxFieldOfView, 0.35f);
                        fov = Mathf.Min(fov, tight);
                    }
                }
            }

            bool changed = forceBoss || forcePlayer ||
                           Quaternion.Angle(rotation, m_ShotRotation) >= Config.minShotChangeDegrees ||
                           Mathf.Abs(fov - m_ShotFov) >= Config.minShotChangeDegrees;
            m_ShotIsFocus = focusing;
            if (!changed) return;

            m_ShotRotation = rotation;
            m_ShotFov = fov;
            m_LastReframeTime = Time.time;
            m_StickyClusterUntil = Time.time + hold;
            if (!m_BossDeathFocus) m_ForceBossShot = false;
            m_ForcePlayerShot = false;
        }

        void ComputeShot(List<Vector3> points, out Quaternion rotation, out float fov, bool allowWidePan = false)
        {
            var baseForward = m_BaseRotation * Vector3.forward;
            var dir = AverageDirection(points);
            float maxPan = allowWidePan ? Mathf.Max(Config.maxPanAngle, 70f) : Config.maxPanAngle;
            float angle = Vector3.Angle(baseForward, dir);
            if (angle > maxPan) dir = Vector3.Slerp(baseForward, dir, maxPan / angle);
            rotation = Quaternion.LookRotation(dir);
            fov = Mathf.Clamp(RequiredFov(rotation, points), Config.minFieldOfView, Config.maxFieldOfView);
        }

        void AddBodyPoints(Vector3 feet)
        {
            m_Points.Add(feet + Vector3.up * 0.1f);
            m_Points.Add(feet + Vector3.up * 1.9f);
        }

        Vector3 AverageDirection(List<Vector3> points)
        {
            var sum = Vector3.zero;
            foreach (var p in points) sum += (p - transform.position).normalized;
            return sum.sqrMagnitude > 0.0001f ? sum.normalized : transform.forward;
        }

        /// <summary>Largest angle (as half vertical FOV) from the view axis to any point.</summary>
        float HalfAngle(Quaternion rotation, List<Vector3> points)
        {
            var inverse = Quaternion.Inverse(rotation);
            float halfVertical = 0f;
            foreach (var p in points)
            {
                var local = inverse * (p - transform.position);
                if (local.z < 0.5f) return 90f;
                float v = Mathf.Atan2(Mathf.Abs(local.y), local.z) * Mathf.Rad2Deg;
                float h = Mathf.Atan2(Mathf.Abs(local.x), local.z) * Mathf.Rad2Deg;
                float hAsV = Camera.HorizontalToVerticalFieldOfView(h * 2f, Camera.aspect) * 0.5f;
                halfVertical = Mathf.Max(halfVertical, v, hAsV);
            }
            return halfVertical;
        }

        float RequiredFov(Quaternion rotation, List<Vector3> points)
        {
            return (HalfAngle(rotation, points) + Config.framePaddingDegrees) * 2f;
        }
    }
}
