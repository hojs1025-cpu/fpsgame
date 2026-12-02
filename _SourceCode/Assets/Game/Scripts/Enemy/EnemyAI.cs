using System;
using System.Collections;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.VFX;
using Random = UnityEngine.Random;

namespace FPSGame
{
    /// <summary>
    /// Enemy robot brain: Search for the player -> once found, loop Move (reposition) -> Shoot (burst) until dead.
    /// Stats come from config.json "enemyTypes" entry whose id matches <see cref="enemyTypeId"/>.
    /// </summary>
    [RequireComponent(typeof(NavMeshAgent), typeof(Health))]
    public class EnemyAI : MonoBehaviour
    {
        public enum AIState { Searching, Moving, Shooting, Dead }

        [Tooltip("Must match an 'id' in config.json enemyTypes. Each robot type gets its own stats and bullet damage.")]
        public string enemyTypeId = "Handgun01";

        [Header("Weapon")]
        [Tooltip("Projectile prefab for this robot type (add particle effects to it later).")]
        public EnemyProjectile projectilePrefab;
        [Tooltip("Visible projectile particle parented to the bullet.")]
        public GameObject projectileVisualPrefab;
        public Transform muzzle;
        [Tooltip("Optional second muzzle (e.g. Obliterator gun_r). Boss volleys alternate left/right.")]
        public Transform muzzleSecondary;
        [Tooltip("Optional particle effect spawned at the muzzle for every shot.")]
        public GameObject muzzleFlashPrefab;
        [Tooltip("Preserve the handgun's barrel point instead of using the old assault-rifle offset.")]
        [SerializeField] private bool _useAuthoredMuzzle;
        [SerializeField] private GameObject _deathEffectPrefab;
        [SerializeField] private GameObject _hitEffectPrefab;
        [Tooltip("Electric discharge played on death in addition to the typed death burst.")]
        [SerializeField] private GameObject _electricDeathEffectPrefab;
        public GameObject HitEffectPrefab => _hitEffectPrefab;
        public GameObject DeathEffectPrefab => _deathEffectPrefab;
        public GameObject ElectricDeathEffectPrefab => _electricDeathEffectPrefab;

        [Header("Animator state names")]
        public string idleState = "Idle";
        public string moveState = "Run";
        public string shootState = "Shoot";
        public string dieState = "Die";
        public float crossFade = 0.15f;

        [Header("Boss")]
        [Tooltip("Boss robots ignore one-shot kills and die after config.json → boss.hitsToKill hits.")]
        public bool isBoss;

        [Header("Self-destruct")]
        [Tooltip("Ironclad-style kamikaze: only move anim, rush the player, explode on contact.")]
        public bool isSelfDestruct;
        [Tooltip("Flying kamikaze (drone): appears on ground, takes a short air path, then dives to explode.")]
        public bool isFlying;
        [Tooltip("Fallback if config.json SelfDestruct.explodeDistance is missing.")]
        public float explodeDistance = 1.75f;
        [Tooltip("Fallback if config.json SelfDestruct.explodeRadius is missing. Prefer editing config.json.")]
        public float explodeRadius = 6f;
        [Tooltip("Drone cruise height above spawn ground.")]
        public float flyHeight = 3.5f;
        [Tooltip("Drone air speed (m/s).")]
        public float flySpeed = 7f;
        [Tooltip("Flying drones randomly pick one of these on explode (Aerial / Napalm). Falls back to death effect.")]
        [SerializeField] GameObject[] _flyingExplosionPrefabs;

        [Header("Scheduled combat robots")]
        [Tooltip("Spawned by Round Tools schedule (not the Handgun director). Excluded from normal alive caps.")]
        public bool isRoundScheduled;
        [Tooltip("Play a drone-style explosion VFX/SFX when this robot dies.")]
        public bool explodeOnDeath;
        [Tooltip("Optional child gun Animator(s) that take a Fire trigger on each shot.")]
        public bool triggerGunFireOnShot = true;

        [Header("Misc")]
        public float eyeHeight = 1.5f;
        public float destroyAfterDeathSeconds = 4f;

        public event Action<EnemyAI> Died;

        public AIState State { get; private set; } = AIState.Searching;
        public Health Health { get; private set; }
        public EnemyTypeConfig Stats { get; private set; }
        public bool HasFoundPlayer { get; private set; }

        NavMeshAgent m_Agent;
        Animator m_Animator;
        PlayerController m_Player;
        string m_CurrentAnim;
        NavMeshPath m_Path;
        SkinnedMeshRenderer m_AssaultRifle;
        SkinnedMeshRenderer m_Pistol;
        Transform m_GunBone;
        Transform m_RightHand;
        Transform m_BossHead;
        Quaternion m_BossHeadRestLocal = Quaternion.identity;
        /// <summary>Bone-local axis that faces the body forward at bind time (often up/right, not +Z).</summary>
        Vector3 m_HeadAimAxisLocal = Vector3.forward;
        Transform m_DroneBasicBody;
        bool m_MuzzleCalibrated;
        bool m_DeathPoseLocked;
        bool m_DidDetonate;
        float m_NextBurstPauseScale = 1f;

        const float kBossHeadYawMax = 55f;
        const float kBossHeadTurnSpeed = 8f;

        Vector3 EyePosition => transform.position + Vector3.up * (eyeHeight * transform.lossyScale.y);

        void Awake()
        {
            m_Agent = GetComponent<NavMeshAgent>();
            m_Path = new NavMeshPath();
            m_Animator = GetComponentInChildren<Animator>();
            if (m_Animator != null) m_Animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            Health = GetComponent<Health>();

            Stats = GameConfig.Current.GetEnemyType(enemyTypeId);
            if (isBoss)
                Health.SetMax(GameConfig.Current.GetBossHitsToKill(enemyTypeId));
            else if (isRoundScheduled)
                Health.SetMax(GameConfig.Current.GetScheduledRobotHitsToKill(enemyTypeId));
            else
                Health.SetMax(Stats.maxHealth);
            Health.Died += OnDied;
            if (m_Agent != null) m_Agent.speed = Stats.moveSpeed;

            if (isSelfDestruct)
            {
                // Ground kamikaze: move-only. Flying drone keeps Idle (Military_Drone@Idle.fbx) for rotors.
                if (!isFlying)
                {
                    idleState = moveState;
                    dieState = moveState;
                }
                else
                {
                    idleState = "Idle";
                    dieState = "Idle";
                }
                m_MuzzleCalibrated = true;
                // Radius / trigger distance come from config.json enemy type.
                if (Stats.explodeRadius > 0f) explodeRadius = Stats.explodeRadius;
                if (Stats.explodeDistance > 0f) explodeDistance = Stats.explodeDistance;
                if (Stats.flySpeed > 0f) flySpeed = Stats.flySpeed;
                if (Stats.moveSpeed > 0f && isFlying) flySpeed = Stats.moveSpeed;

                if (isFlying)
                {
                    // Per-drone random cruise height within config min/max.
                    float minH = Stats.flyHeightMin > 0f ? Stats.flyHeightMin : 2f;
                    float maxH = Stats.flyHeightMax > 0f ? Stats.flyHeightMax : 5f;
                    if (maxH < minH) (minH, maxH) = (maxH, minH);
                    flyHeight = Random.Range(minH, maxH);

                    // Drones fly on a scripted path — disable navmesh.
                    if (m_Agent != null)
                    {
                        m_Agent.enabled = false;
                        m_Agent = null;
                    }

                    EnsureDroneMainBodyHitbox();
                }
                else if (m_Agent != null)
                {
                    m_Agent.updateRotation = true;
                    m_Agent.acceleration = Mathf.Max(8f, m_Agent.acceleration);
                    m_Agent.stoppingDistance = Mathf.Max(0.05f, explodeDistance * 0.35f);
                }
            }
            else
            {
                BindMuzzleToAssaultRifle();
            }

            if (isRoundScheduled && m_Agent != null)
            {
                // Wide chassis: Boss clearance NavMesh. Radius stays under bake radius (1.7) so paths remain valid.
                ApplyWideAgentNavMesh(m_Agent, preferRadius: 1.35f, preferHeight: 2.6f);
                m_Agent.obstacleAvoidanceType = ObstacleAvoidanceType.HighQualityObstacleAvoidance;
            }

            // Combat mechs with a turret head: aim headBone at the player while firing.
            if (UsesTurretHeadAim())
                BindAimableHead();

            if (isBoss)
            {
                // Heavy boss: slow turns / accel; faces the player itself when fighting.
                // Handgun boss remaps locomotion to walk; Obliterator keeps authored MoveForward / IdleStatic.
                if (HasAnimState("walk_gunMiddle_hg"))
                    moveState = "walk_gunMiddle_hg";
                var boss = GameConfig.Current.boss;
                if (m_Agent != null)
                {
                    ApplyWideAgentNavMesh(m_Agent, preferRadius: 1.55f, preferHeight: 3.2f);
                    m_Agent.angularSpeed = boss.turnSpeedDegrees;
                    m_Agent.acceleration = boss.acceleration;
                    m_Agent.updateRotation = false;
                }
                if (m_Animator != null) m_Animator.speed = boss.animationSpeed;
                BindBossDualGuns();
                BindAimableHead();
            }
        }

        bool UsesTurretHeadAim()
        {
            if (string.IsNullOrEmpty(enemyTypeId)) return false;
            return enemyTypeId.StartsWith("ACS17", StringComparison.OrdinalIgnoreCase)
                || enemyTypeId.StartsWith("LGT_", StringComparison.OrdinalIgnoreCase)
                || enemyTypeId.StartsWith("RLV_", StringComparison.OrdinalIgnoreCase)
                || enemyTypeId.StartsWith("Tank_", StringComparison.OrdinalIgnoreCase);
        }

        static void ApplyWideAgentNavMesh(NavMeshAgent agent, float preferRadius, float preferHeight)
        {
            if (agent == null) return;
            var pos = agent.transform.position;
            bool wasEnabled = agent.enabled;
            agent.enabled = false;
            agent.agentTypeID = EnemyNavMesh.BossAgentTypeId;
            agent.radius = Mathf.Clamp(preferRadius, 0.8f, 1.65f);
            agent.height = Mathf.Max(agent.height, preferHeight);
            agent.enabled = wasEnabled;
            if (agent.enabled)
            {
                if (RobotClearance.TryFindEscapePosition(
                        pos, agent.radius, EnemyNavMesh.BossAgentTypeId, out var onMesh,
                        agent.height, agent.transform))
                    agent.Warp(onMesh);
                else
                    agent.Warp(pos);
            }
        }

        /// <summary>
        /// Bind an aimable head bone: Obliterator <c>center02</c>, tank turret parts,
        /// else <c>headBone</c> / <c>HeadBone</c> / <c>LGT_headBone</c>.
        /// </summary>
        void BindAimableHead()
        {
            m_BossHead = null;
            Transform center = null;
            Transform headBone = null;
            Transform headBoneAlt = null;
            Transform lgtHead = null;
            Transform tankCannonHead = null;
            Transform tankGoussHead = null;
            foreach (var t in GetComponentsInChildren<Transform>(true))
            {
                if (t.name == "center02") center = t;
                else if (t.name == "headBone") headBone = t;
                else if (t.name == "HeadBone") headBoneAlt = t;
                else if (t.name == "LGT_headBone") lgtHead = t;
                else if (t.name == "Tank_part1_gun1") tankCannonHead = t;
                else if (t.name == "acs17_part1_body1 (1)") tankGoussHead = t;
            }

            Transform pick = null;
            if (enemyTypeId != null && enemyTypeId.StartsWith("Tank_Cannon", StringComparison.OrdinalIgnoreCase))
                pick = tankCannonHead;
            else if (enemyTypeId != null && enemyTypeId.StartsWith("Tank_Gouss", StringComparison.OrdinalIgnoreCase))
                pick = tankGoussHead;

            if (pick == null)
            {
                pick = center != null ? center
                    : headBone != null ? headBone
                    : headBoneAlt != null ? headBoneAlt
                    : lgtHead != null ? lgtHead
                    : tankCannonHead != null ? tankCannonHead
                    : tankGoussHead;
            }

            if (pick == null) return;
            m_BossHead = pick;
            m_BossHeadRestLocal = pick.localRotation;
            BindGunEndMuzzle(pick);
            m_HeadAimAxisLocal = DetectHeadAimLocalAxis(pick);
        }

        /// <summary>
        /// Prefer <c>Gun_End</c> under the aim head so shots leave the barrel tip.
        /// </summary>
        void BindGunEndMuzzle(Transform head)
        {
            if (head == null) return;

            Transform gunEnd = null;
            foreach (var t in head.GetComponentsInChildren<Transform>(true))
            {
                if (t.name != "Gun_End") continue;
                gunEnd = t;
                break;
            }

            if (gunEnd == null)
            {
                foreach (var t in GetComponentsInChildren<Transform>(true))
                {
                    if (t.name != "Gun_End") continue;
                    gunEnd = t;
                    break;
                }
            }

            if (gunEnd == null) return;
            muzzle = gunEnd;
            _useAuthoredMuzzle = true;
            m_MuzzleCalibrated = true;
        }

        /// <summary>
        /// Combat-kit head bones rarely use +Z as barrel forward (ACS uses +Y, LGT +X, etc.).
        /// Prefer the axis toward Gun_End when available; else match body forward at rest.
        /// </summary>
        Vector3 DetectHeadAimLocalAxis(Transform bone)
        {
            if (muzzle != null && muzzle != bone && muzzle.IsChildOf(bone))
            {
                var toMuzzle = bone.InverseTransformPoint(muzzle.position);
                if (toMuzzle.sqrMagnitude > 0.0001f)
                {
                    toMuzzle.Normalize();
                    float af = Mathf.Abs(toMuzzle.z), ar = Mathf.Abs(toMuzzle.x), au = Mathf.Abs(toMuzzle.y);
                    if (af >= ar && af >= au) return toMuzzle.z >= 0f ? Vector3.forward : Vector3.back;
                    if (ar >= af && ar >= au) return toMuzzle.x >= 0f ? Vector3.right : Vector3.left;
                    return toMuzzle.y >= 0f ? Vector3.up : Vector3.down;
                }
            }

            var bodyFwd = transform.forward;
            float df = Vector3.Dot(bone.forward, bodyFwd);
            float dr = Vector3.Dot(bone.right, bodyFwd);
            float du = Vector3.Dot(bone.up, bodyFwd);
            float absF = Mathf.Abs(df), absR = Mathf.Abs(dr), absU = Mathf.Abs(du);
            if (absF >= absR && absF >= absU) return df >= 0f ? Vector3.forward : Vector3.back;
            if (absR >= absF && absR >= absU) return dr >= 0f ? Vector3.right : Vector3.left;
            return du >= 0f ? Vector3.up : Vector3.down;
        }

        [Obsolete("Use BindAimableHead")]
        void BindBossHead() => BindAimableHead();

        /// <summary>
        /// Ensure the only player-kill hitbox sits on <c>P_Military_Drone_Basic</c>
        /// (fitted to the <c>Military_Drone_Basic</c> mesh). Root/other colliders are stripped.
        /// </summary>
        void EnsureDroneMainBodyHitbox()
        {
            Transform basicBone = null;
            Renderer basicMesh = null;
            foreach (var t in GetComponentsInChildren<Transform>(true))
            {
                if (t.name == "P_Military_Drone_Basic") basicBone = t;
            }
            foreach (var r in GetComponentsInChildren<Renderer>(true))
            {
                if (r != null && r.name == "Military_Drone_Basic") basicMesh = r;
            }
            if (basicBone == null || basicMesh == null) return;
            m_DroneBasicBody = basicBone;

            // Only the Basic bone may keep a kill collider.
            foreach (var col in GetComponentsInChildren<Collider>(true))
            {
                if (col == null) continue;
                if (col.transform == basicBone || col.transform.IsChildOf(basicBone))
                {
                    // Keep / replace only the box on the Basic bone itself.
                    if (col.transform != basicBone)
                        Destroy(col);
                    continue;
                }
                Destroy(col);
            }

            var box = basicBone.GetComponent<BoxCollider>();
            if (box == null) box = basicBone.gameObject.AddComponent<BoxCollider>();
            box.isTrigger = false;

            var world = basicMesh.bounds;
            var localMin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var localMax = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            var c = world.center;
            var e = world.extents;
            var corners = new[]
            {
                c + new Vector3(-e.x, -e.y, -e.z),
                c + new Vector3(-e.x, -e.y,  e.z),
                c + new Vector3(-e.x,  e.y, -e.z),
                c + new Vector3(-e.x,  e.y,  e.z),
                c + new Vector3( e.x, -e.y, -e.z),
                c + new Vector3( e.x, -e.y,  e.z),
                c + new Vector3( e.x,  e.y, -e.z),
                c + new Vector3( e.x,  e.y,  e.z),
            };
            for (int i = 0; i < corners.Length; i++)
            {
                var lp = basicBone.InverseTransformPoint(corners[i]);
                localMin = Vector3.Min(localMin, lp);
                localMax = Vector3.Max(localMax, lp);
            }

            box.center = (localMin + localMax) * 0.5f;
            var size = localMax - localMin;
            size.y = Mathf.Max(0.04f, size.y * 0.9f);
            box.size = size;
        }

        const float kObliteratorMuzzleTipMeters = 0.85f;

        /// <summary>Obliterator-style dual barrels: gun_l / gun_r tips become muzzle + muzzleSecondary.</summary>
        void BindBossDualGuns()
        {
            Transform gunL = null, gunR = null;
            foreach (var t in GetComponentsInChildren<Transform>(true))
            {
                if (t.name == "gun_l") gunL = t;
                else if (t.name == "gun_r") gunR = t;
            }
            if (gunL != null)
            {
                muzzle = EnsureBarrelMuzzleTip(gunL, "MuzzleTip_L");
                _useAuthoredMuzzle = true;
                m_MuzzleCalibrated = true;
            }
            if (gunR != null)
                muzzleSecondary = EnsureBarrelMuzzleTip(gunR, "MuzzleTip_R");
        }

        /// <summary>
        /// Gun bone axes on Obliterator are mirrored / not barrel-forward.
        /// Place a tip child along the mech's forward so rockets leave the visible barrel ends.
        /// </summary>
        Transform EnsureBarrelMuzzleTip(Transform gunBone, string tipName)
        {
            var existing = gunBone.Find(tipName);
            if (existing != null) return existing;

            var tip = new GameObject(tipName).transform;
            tip.SetParent(gunBone, false);
            // Prefer bone axis aligned with body forward; otherwise flip (gun_l faces backward).
            Vector3 bodyFwd = transform.forward;
            Vector3 axis = gunBone.forward;
            if (Vector3.Dot(axis, bodyFwd) < 0f) axis = -axis;
            if (axis.sqrMagnitude < 0.001f) axis = bodyFwd;
            tip.localPosition = gunBone.InverseTransformDirection(axis.normalized) * kObliteratorMuzzleTipMeters;
            tip.localRotation = Quaternion.LookRotation(
                gunBone.InverseTransformDirection(axis.normalized),
                gunBone.InverseTransformDirection(Vector3.up));
            return tip;
        }

        bool HasAnimState(string stateName)
        {
            if (m_Animator == null || string.IsNullOrEmpty(stateName)) return false;
            return m_Animator.HasState(0, Animator.StringToHash(stateName));
        }

        Transform ResolveFirePoint(int shotIndex, int shotCount)
        {
            if (muzzleSecondary != null && muzzle != null)
            {
                // 8 rockets → 4 from gun_l then 4 from gun_r (not alternating).
                int leftCount = (shotCount + 1) / 2;
                return shotIndex < leftCount ? muzzle : muzzleSecondary;
            }
            return muzzle != null ? muzzle : transform;
        }

        /// <summary>
        /// Parents the fire point to the animated gun bone. When <see cref="_useAuthoredMuzzle"/> is set,
        /// the prefab's HandgunMuzzle local pose is left untouched so shots spawn exactly there.
        /// </summary>
        void BindMuzzleToAssaultRifle()
        {
            m_AssaultRifle = null;
            m_Pistol = null;
            m_GunBone = null;
            m_RightHand = null;
            m_MuzzleCalibrated = false;

            foreach (var smr in GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr.name == "Pistol") m_Pistol = smr;
                else if (smr.name == "AssaultRifle") m_AssaultRifle = smr;
            }

            foreach (var t in GetComponentsInChildren<Transform>(true))
            {
                if (t.name == "ArmPosition_Right") m_GunBone = t;
                else if (t.name == "Hand_Right") m_RightHand = t;
            }

            if (muzzle == null)
            {
                // Prefer an authored HandgunMuzzle if the reference was left empty.
                foreach (var t in GetComponentsInChildren<Transform>(true))
                {
                    if (t.name == "HandgunMuzzle")
                    {
                        muzzle = t;
                        _useAuthoredMuzzle = true;
                        break;
                    }
                }
            }

            if (muzzle == null)
            {
                var go = new GameObject("Muzzle");
                muzzle = go.transform;
            }

            var parent = m_GunBone != null ? m_GunBone : m_RightHand != null ? m_RightHand : transform;

            // Authored Gun_End / HandgunMuzzle: keep hierarchy so turret aim still moves the barrel tip.
            if (_useAuthoredMuzzle)
            {
                m_MuzzleCalibrated = true;
                return;
            }

            muzzle.SetParent(parent, false);

            if (m_Pistol != null)
            {
                ApplyPistolMuzzleOffset();
                return;
            }

            ApplyFallbackMuzzleOffset();
        }

        // Barrel tip of the Pistol mesh on ArmPosition_Right. Same for Handgun01–04.
        // Tracks idle / run / shoot because the pistol is skinned to that bone.
        static readonly Vector3 kPistolMuzzleLocalPos = new Vector3(-42.60f, -37.32f, -0.49f);

        void ApplyPistolMuzzleOffset()
        {
            if (muzzle == null || _useAuthoredMuzzle) return;
            muzzle.localPosition = kPistolMuzzleLocalPos;
            if (m_RightHand != null && muzzle.parent != null)
            {
                var axis = muzzle.position - m_RightHand.position;
                if (axis.sqrMagnitude > 0.0001f)
                    muzzle.rotation = Quaternion.LookRotation(axis.normalized, Vector3.up);
            }
            m_MuzzleCalibrated = true;
        }

        // Measured from the posed AssaultRifle tip on ArmPosition_Right (lossyScale ~0.01).
        // Bind/T-pose baking produces a different (wrong) offset, so this is the safe default that
        // tracks Idle/Walk/Run/Shoot once the Animator is driving the gun bone.
        static readonly Vector3 kFallbackMuzzleLocalPos = new Vector3(-85.8217f, -85.678f, 1.6217f);
        static readonly Vector3 kFallbackMuzzleLocalEuler = new Vector3(35.81f, 268.86f, 4.39f);

        void ApplyFallbackMuzzleOffset()
        {
            if (muzzle == null || _useAuthoredMuzzle) return;
            muzzle.localPosition = kFallbackMuzzleLocalPos;
            muzzle.localRotation = Quaternion.Euler(kFallbackMuzzleLocalEuler);
            m_MuzzleCalibrated = true;
        }

        /// <summary>
        /// Bakes the posed AssaultRifle and stores the barrel tip as a local offset on the gun bone.
        /// Rejects bind/T-pose samples (wrong tip relative to the bone) and falls back to the measured offset.
        /// Once set, the bone parent keeps the muzzle on the rifle through every gesture.
        /// </summary>
        public void CalibrateMuzzleToRifleTip()
        {
            if (muzzle == null) return;
            // HandgunMuzzle (and any other authored fire point) must not be rewritten at shoot time.
            if (_useAuthoredMuzzle)
            {
                m_MuzzleCalibrated = true;
                return;
            }
            if (m_Pistol != null)
            {
                ApplyPistolMuzzleOffset();
                return;
            }

            if (m_AssaultRifle == null || m_GunBone == null || m_RightHand == null)
            {
                foreach (var smr in GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    if (smr.name == "AssaultRifle") m_AssaultRifle = smr;
                foreach (var t in GetComponentsInChildren<Transform>(true))
                {
                    if (t.name == "ArmPosition_Right") m_GunBone = t;
                    else if (t.name == "Hand_Right") m_RightHand = t;
                }
            }

            var bone = m_GunBone != null ? m_GunBone : m_RightHand != null ? m_RightHand : transform;
            if (muzzle.parent != bone) muzzle.SetParent(bone, false);

            if (m_AssaultRifle == null)
            {
                ApplyFallbackMuzzleOffset();
                return;
            }

            if (m_Animator != null)
            {
                m_Animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                m_Animator.Update(0f);
            }

            var baked = new Mesh();
            m_AssaultRifle.BakeMesh(baked, true);
            var verts = baked.vertices;
            if (verts == null || verts.Length == 0)
            {
                DestroyImmediate(baked);
                ApplyFallbackMuzzleOffset();
                return;
            }

            var handPos = m_RightHand != null ? m_RightHand.position : bone.position;
            var tip = handPos;
            float best = -1f;
            for (int i = 0; i < verts.Length; i++)
            {
                var world = m_AssaultRifle.transform.TransformPoint(verts[i]);
                float d = (world - handPos).sqrMagnitude;
                if (d > best)
                {
                    best = d;
                    tip = world;
                }
            }
            DestroyImmediate(baked);

            var axis = tip - handPos;
            if (axis.sqrMagnitude < 0.2f)
            {
                ApplyFallbackMuzzleOffset();
                return;
            }

            tip -= axis.normalized * 0.05f;
            var unscaled = Quaternion.Inverse(bone.rotation) * (tip - bone.position);

            // Posed rifle tip sits roughly (-0.86,-0.86) in unscaled bone space.
            // Bind/T-pose baking yields a small positive offset and must be rejected.
            if (unscaled.x > -0.3f || unscaled.y > -0.3f)
            {
                ApplyFallbackMuzzleOffset();
                return;
            }

            var ls = bone.lossyScale;
            muzzle.localPosition = new Vector3(
                ApproxDiv(unscaled.x, ls.x),
                ApproxDiv(unscaled.y, ls.y),
                ApproxDiv(unscaled.z, ls.z));
            muzzle.localRotation = Quaternion.Inverse(bone.rotation) * Quaternion.LookRotation(axis.normalized, Vector3.up);

            // Final sanity: muzzle must land on the baked tip.
            if (Vector3.Distance(muzzle.position, tip) > 0.2f)
            {
                ApplyFallbackMuzzleOffset();
                return;
            }

            m_MuzzleCalibrated = true;
        }

        static float ApproxDiv(float value, float scale) => Mathf.Abs(scale) > 0.00001f ? value / scale : value;

        Vector3 ResolveMuzzleOrigin()
        {
            if (muzzle != null)
                return muzzle.position;
            if (!m_MuzzleCalibrated) CalibrateMuzzleToRifleTip();
            return muzzle != null ? muzzle.position : EyePosition + transform.forward * 0.6f;
        }

        void OnEnable() => PlayerWeapon.Fired += OnPlayerFired;
        void OnDisable() => PlayerWeapon.Fired -= OnPlayerFired;

        void Start()
        {
            m_Player = FindAnyObjectByType<PlayerController>();
            if (m_Player == null)
            {
                Debug.LogError("[EnemyAI] No PlayerController in scene.");
                enabled = false;
                return;
            }
            if (isSelfDestruct && isFlying) StartCoroutine(FlyingSelfDestructBrain());
            else if (isSelfDestruct) StartCoroutine(SelfDestructBrain());
            else StartCoroutine(Brain());
        }

        void Update()
        {
            if (State == AIState.Dead || m_Player == null) return;
            if (GameManager.Instance != null && GameManager.Instance.IsGameOver)
            {
                StopAllCoroutines();
                StopMoving();
                if (!isSelfDestruct) Play(idleState);
                return;
            }
            if (GameManager.Instance != null && GameManager.Instance.IsMissionBriefing)
            {
                StopMoving();
                return;
            }

            if (!isSelfDestruct) SyncLocomotionAnim();

            if (isBoss)
            {
                float turn = GameConfig.Current.boss.turnSpeedDegrees / 45f;
                bool moving = m_Agent != null && m_Agent.enabled && m_Agent.velocity.sqrMagnitude > 0.05f;
                // Face travel while pathing so the deep mech body does not swing through walls.
                if (moving && State != AIState.Shooting)
                    FaceTowards(transform.position + m_Agent.velocity, turn);
                else if (HasFoundPlayer && m_Player != null)
                    FaceTowards(m_Player.transform.position, turn);
            }
            else if (State == AIState.Shooting) FaceTowards(m_Player.transform.position, 10f);
        }

        /// <summary>
        /// Keep feet matching NavMesh motion: never glide in idle, never stand still in a run clip.
        /// </summary>
        void SyncLocomotionAnim()
        {
            if (State == AIState.Dead || State == AIState.Shooting) return;
            if (m_Agent == null || !m_Agent.enabled || !m_Agent.isOnNavMesh) return;

            bool moving = !m_Agent.isStopped
                && m_Agent.hasPath
                && m_Agent.velocity.sqrMagnitude > 0.08f;

            if (moving)
            {
                if (m_CurrentAnim == idleState) Play(moveState);
            }
            else if (State != AIState.Moving && m_CurrentAnim == moveState)
            {
                Play(idleState);
            }
        }

        void LateUpdate()
        {
            if (State == AIState.Dead)
            {
                if (!isSelfDestruct) HoldDeathOnFirstClip();
                return;
            }
            if (!isSelfDestruct)
            {
                // Fallback is applied in Bind; live bake only upgrades it once a posed tip is accepted.
                if (!m_MuzzleCalibrated) CalibrateMuzzleToRifleTip();
            }
            // The handgun controller exits run/idle into jump or another pose. Put the requested clip back.
            KeepRequestedClip();
            AimCombatHead();
            KeepWideBodyOnNavMesh();
        }

        float m_NextNavRecoverTime;

        /// <summary>
        /// If a wide mech is off the NavMesh (or trapped in non-walkable overlap), search nearby
        /// for a clear Boss-mesh cell and warp there so pathing can resume.
        /// </summary>
        void KeepWideBodyOnNavMesh()
        {
            if (!isRoundScheduled || m_Agent == null || !m_Agent.enabled) return;
            if (Time.time < m_NextNavRecoverTime) return;

            if (m_Agent.isOnNavMesh)
            {
                // Light prop separation only — do not Warp every frame (that cancels paths).
                float radius = Mathf.Max(0.6f, m_Agent.radius);
                float height = Mathf.Max(1.5f, m_Agent.height);
                var cleared = RobotClearance.ResolveWorld(transform.position, radius, height, transform);
                var delta = cleared - transform.position;
                delta.y = 0f;
                if (delta.sqrMagnitude > 0.04f)
                    m_Agent.Move(Vector3.ClampMagnitude(delta, radius * 0.2f));
                return;
            }

            m_NextNavRecoverTime = Time.time + 0.35f;
            TryRecoverOntoNavMesh(resumePlayerChase: HasFoundPlayer || State == AIState.Searching || State == AIState.Moving);
        }

        bool TryRecoverOntoNavMesh(bool resumePlayerChase)
        {
            if (m_Agent == null || !m_Agent.enabled) return false;
            float radius = Mathf.Max(0.6f, m_Agent.radius);
            float height = Mathf.Max(1.5f, m_Agent.height);
            if (!RobotClearance.TryFindEscapePosition(
                    transform.position, radius, EnemyNavMesh.BossAgentTypeId, out var escape, height, transform))
                return false;

            escape = RobotClearance.Resolve(escape, radius, height, transform,
                agentTypeId: EnemyNavMesh.BossAgentTypeId);
            if (RobotClearance.HasBlockingCollision(escape, radius, height, transform))
                return false;
            if (!m_Agent.Warp(escape))
                transform.position = escape;

            if (!m_Agent.isOnNavMesh) return false;
            m_Agent.isStopped = false;
            if (resumePlayerChase && m_Player != null)
                TrySetMoveDestination(m_Player.transform.position);
            return true;
        }

        /// <summary>
        /// Validate the target is on-mesh, inset from borders, and fully reachable before pathing.
        /// Skips SetDestination when the target would drive the agent into a trembling edge chase.
        /// </summary>
        bool TrySetMoveDestination(Vector3 desired)
        {
            if (m_Agent == null || !m_Agent.enabled || !m_Agent.isOnNavMesh) return false;

            float radius = Mathf.Max(0.4f, m_Agent.radius);
            float height = Mathf.Max(1.5f, m_Agent.height);
            int typeId = m_Agent.agentTypeID;
            if (!RobotClearance.TryValidateDestination(
                    transform.position, desired, radius, typeId, out var dest,
                    agentHeight: height, self: transform))
                return false;

            // Avoid thrashing SetDestination with tiny target changes (common near borders).
            if (!m_Agent.pathPending
                && m_Agent.hasPath
                && m_Agent.pathStatus == NavMeshPathStatus.PathComplete
                && (m_Agent.destination - dest).sqrMagnitude < 0.35f * 0.35f)
            {
                m_Agent.isStopped = false;
                return true;
            }

            m_Agent.isStopped = false;
            return m_Agent.SetDestination(dest);
        }

        const float kTurretHeadMaxSwing = 80f;

        /// <summary>
        /// Boss: yaw head toward the player once aware.
        /// ACS/LGT/RLV: while shooting, swing the headBone aim-axis toward the player; otherwise hold rest.
        /// </summary>
        void AimCombatHead()
        {
            if (m_BossHead == null || m_Player == null) return;

            bool turret = UsesTurretHeadAim();
            bool shouldAim = isBoss
                ? HasFoundPlayer
                : (turret && HasFoundPlayer && State == AIState.Shooting);
            if (!shouldAim)
            {
                if (turret)
                {
                    m_BossHead.localRotation = Quaternion.Slerp(
                        m_BossHead.localRotation, m_BossHeadRestLocal, kBossHeadTurnSpeed * Time.deltaTime);
                }
                return;
            }

            var aimPoint = m_Player.AimPoint;
            var toPlayer = aimPoint - m_BossHead.position;
            if (toPlayer.sqrMagnitude < 0.01f) return;

            if (turret)
            {
                AimTurretHeadToward(toPlayer.normalized);
                return;
            }

            // Boss: yaw-only relative to rest pose (Obliterator center02).
            var flat = toPlayer;
            flat.y = 0f;
            if (flat.sqrMagnitude < 0.01f) return;
            float bossYaw = Vector3.SignedAngle(transform.forward, flat.normalized, Vector3.up);
            bossYaw = Mathf.Clamp(bossYaw, -kBossHeadYawMax, kBossHeadYawMax);
            var bossTarget = m_BossHeadRestLocal * Quaternion.AngleAxis(bossYaw, Vector3.up);
            m_BossHead.localRotation = Quaternion.Slerp(
                m_BossHead.localRotation, bossTarget, kBossHeadTurnSpeed * Time.deltaTime);
        }

        /// <summary>
        /// Rotate the bound head so its rest-pose aim axis points at <paramref name="worldDir"/>.
        /// </summary>
        void AimTurretHeadToward(Vector3 worldDir)
        {
            if (m_BossHead == null || worldDir.sqrMagnitude < 0.0001f) return;
            worldDir.Normalize();

            var parentRot = m_BossHead.parent != null ? m_BossHead.parent.rotation : Quaternion.identity;
            var restWorld = parentRot * m_BossHeadRestLocal;
            var restAim = (restWorld * m_HeadAimAxisLocal).normalized;
            if (restAim.sqrMagnitude < 0.0001f) return;

            // Clamp swing away from the rest aim so the neck does not wrap through the chassis.
            float angle = Vector3.Angle(restAim, worldDir);
            if (angle > kTurretHeadMaxSwing)
                worldDir = Vector3.Slerp(restAim, worldDir, kTurretHeadMaxSwing / Mathf.Max(angle, 0.001f)).normalized;

            var targetWorld = Quaternion.FromToRotation(restAim, worldDir) * restWorld;
            m_BossHead.rotation = Quaternion.Slerp(
                m_BossHead.rotation, targetWorld, kBossHeadTurnSpeed * 1.75f * Time.deltaTime);
        }

        void KeepRequestedClip()
        {
            // Flying kamikaze: keep Idle (Military_Drone@Idle) looping so rotors spin until explode.
            if (isSelfDestruct && isFlying)
            {
                if (m_Animator == null || !m_Animator.enabled || string.IsNullOrEmpty(m_CurrentAnim)) return;
                var flying = m_Animator.GetCurrentAnimatorStateInfo(0);
                if (!m_Animator.IsInTransition(0) && flying.IsName(m_CurrentAnim) && flying.normalizedTime >= 0.99f)
                    m_Animator.Play(m_CurrentAnim, 0, flying.normalizedTime % 1f);
                return;
            }
            if (m_Animator == null || string.IsNullOrEmpty(m_CurrentAnim)) return;
            var current = m_Animator.GetCurrentAnimatorStateInfo(0);
            bool inTransition = m_Animator.IsInTransition(0);
            var next = inTransition ? m_Animator.GetNextAnimatorStateInfo(0) : default;
            // Handgun run exits into a jump. Remap only when that walk state exists (not Obliterator).
            bool handgunBoss = isBoss && HasAnimState("walk_gunMiddle_hg");
            if (IsJumpState(current) || (inTransition && IsJumpState(next))
                || (handgunBoss && (IsRunState(current) || (inTransition && IsRunState(next)))))
            {
                if (handgunBoss && IsRunOrJumpName(m_CurrentAnim)) m_CurrentAnim = "walk_gunMiddle_hg";
                m_Animator.Play(m_CurrentAnim, 0, 0f);
                return;
            }
            if (inTransition && !next.IsName(m_CurrentAnim))
            {
                m_Animator.CrossFadeInFixedTime(m_CurrentAnim, 0.12f);
                return;
            }
            if (!inTransition && !current.IsName(m_CurrentAnim))
            {
                m_Animator.CrossFadeInFixedTime(m_CurrentAnim, 0.12f);
                return;
            }
            // Exit-time on the run state is 4 loops, which is what starts the jump. Stay inside the loop.
            if (!inTransition && current.IsName(m_CurrentAnim) && current.normalizedTime >= 3.5f)
                m_Animator.Play(m_CurrentAnim, 0, current.normalizedTime % 1f);
        }

        static bool IsJumpState(AnimatorStateInfo info)
        {
            return info.IsName("jump_gunMiddle_hg") || info.IsName("jumpVertical_gunMiddle_hg") || info.IsName("jump");
        }

        static bool IsRunState(AnimatorStateInfo info)
        {
            return info.IsName("run_gunMiddle_hg") || info.IsName("run_guard_hg");
        }

        static bool IsRunOrJumpName(string state)
        {
            if (string.IsNullOrEmpty(state)) return false;
            return state.IndexOf("run", System.StringComparison.OrdinalIgnoreCase) >= 0
                || state.IndexOf("jump", System.StringComparison.OrdinalIgnoreCase) >= 0;
        }

        void HoldDeathOnFirstClip()
        {
            if (m_DeathPoseLocked || m_Animator == null || string.IsNullOrEmpty(dieState)) return;
            var state = m_Animator.GetCurrentAnimatorStateInfo(0);
            if (!state.IsName(dieState) || state.normalizedTime < 0.98f) return;
            m_Animator.Play(dieState, 0, 0.99f);
            m_Animator.speed = 0f;
            m_DeathPoseLocked = true;
        }

        IEnumerator SelfDestructBrain()
        {
            HasFoundPlayer = true;
            State = AIState.Moving;
            Play(moveState);

            while (State != AIState.Dead)
            {
                if (GameManager.Instance != null && GameManager.Instance.IsGameOver)
                {
                    StopMoving();
                    yield break;
                }
                while (GameManager.Instance != null && GameManager.Instance.IsMissionBriefing)
                {
                    StopMoving();
                    yield return null;
                }

                if (m_Player == null || m_Player.Health.IsDead)
                {
                    StopMoving();
                    yield break;
                }

                if (m_Agent != null && m_Agent.isOnNavMesh)
                {
                    m_Agent.isStopped = false;
                    m_Agent.SetDestination(m_Player.transform.position);
                }

                float dist = Vector3.Distance(transform.position, m_Player.transform.position);
                if (dist <= explodeDistance)
                {
                    Detonate();
                    yield break;
                }

                yield return null;
            }
        }

        /// <summary>
        /// Ground spawn → fast takeoff/cruise → mid approach →
        /// diagonal dive onto the cover crate top (Zone 1 ConcreteBlock / Zone 2 road block) → explode.
        /// No overhead hover above the user (that hid the drone from the camera).
        /// All flight targets / checks use <see cref="DroneBodyWorldPos"/> (P_Military_Drone_Basic).
        /// </summary>
        IEnumerator FlyingSelfDestructBrain()
        {
            HasFoundPlayer = true;
            State = AIState.Moving;

            while (GameManager.Instance != null && GameManager.Instance.IsMissionBriefing)
                yield return null;

            if (m_Player == null || m_Player.Health.IsDead) yield break;

            Vector3 bodyStart = DroneBodyWorldPos;
            float speed = Mathf.Max(2f, flySpeed);

            float playerY = m_Player.transform.position.y;
            float height = Mathf.Max(2.5f, flyHeight);
            float neededHeight = (playerY - bodyStart.y) + 3.2f;
            if (neededHeight > height) height = neededHeight;

            // DroneWingFx spins P_Military_Drone_Screws_* like Idle.fbx for the whole flight.
            var wingFx = GetComponentInChildren<DroneWingFx>(true);
            if (wingFx != null)
            {
                wingFx.enabled = true;
                wingFx.Spin = true;
            }

            Play("Takeoff");
            Vector3 cruise = bodyStart + Vector3.up * height;
            yield return FlyBodyTo(cruise, speed * 1.05f, faceTravel: false);

            if (State == AIState.Dead) yield break;
            // Body idle pose while approaching; rotors are driven by DroneWingFx (Idle.fbx Z-spin).
            if (m_Animator != null && !m_Animator.enabled) m_Animator.enabled = true;
            Play(idleState); // Idle
            if (wingFx != null) wingFx.Spin = true;

            Vector3 present = ResolveDronePresentTarget();
            Vector3 body = DroneBodyWorldPos;
            Vector3 toPresent = present - body;
            toPresent.y = 0f;
            if (toPresent.sqrMagnitude < 0.01f) toPresent = transform.forward;
            toPresent.Normalize();
            Vector3 side = Vector3.Cross(Vector3.up, toPresent).normalized;
            if (Random.value < 0.5f) side = -side;

            float distFlat = Vector3.Distance(
                new Vector3(body.x, 0f, body.z),
                new Vector3(present.x, 0f, present.z));
            float midT = Mathf.Clamp(distFlat * 0.4f, 3f, 12f);
            Vector3 mid = body + toPresent * midT + side * Random.Range(1.5f, 3.5f);
            mid.y = Mathf.Max(bodyStart.y + height, present.y + 1.2f);

            yield return FlyBodyTo(mid, speed * 1.25f, faceTravel: true);
            if (State == AIState.Dead) yield break;

            // Diagonal approach at full speed all the way to the cover top.
            float approachSpeed = Mathf.Max(speed * 1.35f, flySpeed * 1.35f);
            while (State != AIState.Dead)
            {
                if (GameManager.Instance != null && GameManager.Instance.IsGameOver) yield break;
                while (GameManager.Instance != null && GameManager.Instance.IsMissionBriefing)
                    yield return null;
                if (m_Player == null || m_Player.Health.IsDead) yield break;

                present = ResolveDronePresentTarget();
                FaceDroneTowardPlayer(10f);
                MoveDroneBodyTowards(present, approachSpeed * Time.deltaTime);

                body = DroneBodyWorldPos;
                float landY = present.y;
                float flat = Vector2.Distance(
                    new Vector2(body.x, body.z),
                    new Vector2(present.x, present.z));

                // Explode once Basic is over the cover top and at landing height.
                if (flat <= 0.45f && body.y <= landY + 0.2f)
                {
                    Detonate();
                    yield break;
                }

                if (Vector3.Distance(body, present) <= 0.15f)
                {
                    Detonate();
                    yield break;
                }
                yield return null;
            }
        }

        /// <summary>World position of the main drone body (P_Military_Drone_Basic).</summary>
        Vector3 DroneBodyWorldPos =>
            m_DroneBasicBody != null ? m_DroneBasicBody.position : transform.position;

        /// <summary>Move the root so <see cref="DroneBodyWorldPos"/> advances toward <paramref name="bodyTarget"/>.</summary>
        void MoveDroneBodyTowards(Vector3 bodyTarget, float maxDelta)
        {
            Vector3 body = DroneBodyWorldPos;
            Vector3 nextBody = Vector3.MoveTowards(body, bodyTarget, maxDelta);
            transform.position += nextBody - body;
        }

        /// <summary>
        /// Top-center of the player cover crate
        /// (Zone 1: <c>Factory_Env_Prop_ConcreteBlock_01</c>, Zone 2: road block under CoverObject).
        /// Target is for <c>P_Military_Drone_Basic</c>, not the root pivot.
        /// </summary>
        Vector3 ResolveDronePresentTarget()
        {
            var player = m_Player != null ? m_Player : FindPlayerForDroneAim();
            return ResolveDronePresentTarget(player);
        }

        Vector3 ResolveDronePresentTarget(PlayerController player)
        {
            if (TryGetCoverTopLandingPoint(out Vector3 coverTop))
                return coverTop;

            // Fallback if cover is missing: camera-height slot near the player/anchor.
            if (player == null) return DroneBodyWorldPos;
            var anchor = player.coverAnchor != null ? player.coverAnchor : player.transform;
            Vector3 pos = anchor.position;
            pos.y = ResolveDroneLandingHeight(player);
            return pos;
        }

        float ResolveDroneLandingHeight() => ResolveDroneLandingHeight(m_Player);

        float ResolveDroneLandingHeight(PlayerController player)
        {
            if (TryGetCoverTopLandingPoint(out Vector3 coverTop))
                return coverTop.y;
            if (CombatCamera.Instance != null)
                return CombatCamera.Instance.transform.position.y;
            if (player != null && player.playerCamera != null)
                return player.playerCamera.transform.position.y;
            if (player != null)
                return player.PeekEyePoint.y;
            return DroneBodyWorldPos.y;
        }

        /// <summary>
        /// Resolves the cover mesh used for landing: prefer ConcreteBlock_01 under CoverObject,
        /// otherwise the CoverObject bounds (Zone 2 road block uses the same path).
        /// </summary>
        static bool TryGetCoverTopLandingPoint(out Vector3 topCenter)
        {
            topCenter = default;
            Transform coverRoot = ResolveCoverRoot();
            if (coverRoot == null) return false;

            Transform landingMesh = FindCoverLandingMesh(coverRoot);
            if (!TryGetWorldBounds(landingMesh != null ? landingMesh : coverRoot, out Bounds bounds))
                return false;

            // Slight lift so the Basic body sits on the flat top, not inside the mesh.
            const float surfaceLift = 0.08f;
            topCenter = new Vector3(bounds.center.x, bounds.max.y + surfaceLift, bounds.center.z);
            return true;
        }

        static Transform ResolveCoverRoot()
        {
            var rig = UnityEngine.Object.FindAnyObjectByType<UserPositionRig>();
            if (rig != null && rig.cover != null) return rig.cover;

            var go = GameObject.Find("CoverObject (player hides here)");
            return go != null ? go.transform : null;
        }

        static Transform FindCoverLandingMesh(Transform coverRoot)
        {
            // Zone 1 player cover prefab name (instances may be renamed with " (n)").
            const string concreteBlock = "Factory_Env_Prop_ConcreteBlock_01";
            foreach (var t in coverRoot.GetComponentsInChildren<Transform>(true))
            {
                if (t == null) continue;
                if (t.name == concreteBlock || t.name.StartsWith(concreteBlock + " ", System.StringComparison.Ordinal))
                    return t;
            }
            // Zone 2: Road_block_v1 (or any other cover mesh) — use cover root / first solid child.
            return coverRoot;
        }

        static bool TryGetWorldBounds(Transform root, out Bounds bounds)
        {
            bounds = default;
            if (root == null) return false;

            var cols = root.GetComponentsInChildren<Collider>(true);
            bool any = false;
            for (int i = 0; i < cols.Length; i++)
            {
                var c = cols[i];
                if (c == null || !c.enabled || c.isTrigger) continue;
                if (!any)
                {
                    bounds = c.bounds;
                    any = true;
                }
                else bounds.Encapsulate(c.bounds);
            }
            if (any) return true;

            var rends = root.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < rends.Length; i++)
            {
                var r = rends[i];
                if (r == null || !r.enabled) continue;
                if (!any)
                {
                    bounds = r.bounds;
                    any = true;
                }
                else bounds.Encapsulate(r.bounds);
            }
            return any;
        }

        static PlayerController FindPlayerForDroneAim()
        {
            if (PlayerController.Instance != null) return PlayerController.Instance;
            return UnityEngine.Object.FindAnyObjectByType<PlayerController>();
        }

        void FaceDroneTowardPlayer(float turnSpeed)
        {
            if (m_Player == null) return;
            var toPlayer = m_Player.PeekEyePoint - DroneBodyWorldPos;
            toPlayer.y = 0f;
            if (toPlayer.sqrMagnitude < 0.01f) return;
            transform.rotation = Quaternion.Slerp(
                transform.rotation,
                Quaternion.LookRotation(toPlayer.normalized, Vector3.up),
                turnSpeed * Time.deltaTime);
        }

        /// <summary>Fly so <see cref="DroneBodyWorldPos"/> reaches <paramref name="bodyTarget"/>.</summary>
        IEnumerator FlyBodyTo(Vector3 bodyTarget, float speed, bool faceTravel)
        {
            while (State != AIState.Dead && Vector3.Distance(DroneBodyWorldPos, bodyTarget) > 0.2f)
            {
                if (GameManager.Instance != null && GameManager.Instance.IsGameOver) yield break;
                while (GameManager.Instance != null && GameManager.Instance.IsMissionBriefing)
                    yield return null;

                Vector3 body = DroneBodyWorldPos;
                Vector3 nextBody = Vector3.MoveTowards(body, bodyTarget, speed * Time.deltaTime);
                Vector3 delta = nextBody - body;
                if (faceTravel && delta.sqrMagnitude > 0.0001f)
                {
                    var flat = new Vector3(delta.x, 0f, delta.z);
                    if (flat.sqrMagnitude > 0.0001f)
                    {
                        transform.rotation = Quaternion.Slerp(
                            transform.rotation,
                            Quaternion.LookRotation(flat.normalized, Vector3.up),
                            8f * Time.deltaTime);
                    }
                }
                transform.position += delta;
                yield return null;
            }

            if (State != AIState.Dead)
                transform.position += bodyTarget - DroneBodyWorldPos;
        }

        IEnumerator FlyTo(Vector3 target, float speed, bool faceTravel)
        {
            while (State != AIState.Dead && Vector3.Distance(transform.position, target) > 0.2f)
            {
                if (GameManager.Instance != null && GameManager.Instance.IsGameOver) yield break;
                while (GameManager.Instance != null && GameManager.Instance.IsMissionBriefing)
                    yield return null;

                Vector3 next = Vector3.MoveTowards(transform.position, target, speed * Time.deltaTime);
                Vector3 delta = next - transform.position;
                if (faceTravel && delta.sqrMagnitude > 0.0001f)
                {
                    var flat = new Vector3(delta.x, 0f, delta.z);
                    if (flat.sqrMagnitude > 0.0001f)
                    {
                        transform.rotation = Quaternion.Slerp(
                            transform.rotation,
                            Quaternion.LookRotation(flat.normalized, Vector3.up),
                            8f * Time.deltaTime);
                    }
                }
                transform.position = next;
                yield return null;
            }
            if (State != AIState.Dead) transform.position = target;
        }

        void Detonate()
        {
            if (State == AIState.Dead || m_DidDetonate) return;
            ApplySelfDestructBlast();
            Health.Kill();
        }

        /// <summary>
        /// Explosion VFX + damage: hurts the player and kills nearby non-boss enemies
        /// (including when this robot is shot down, not only on contact).
        /// </summary>
        void ApplySelfDestructBlast()
        {
            if (m_DidDetonate) return;
            m_DidDetonate = true;

            // Drone VFX at P_Military_Drone_Basic; ground SD lifts slightly for readability.
            Vector3 blastOrigin;
            if (isFlying)
            {
                if (m_DroneBasicBody == null)
                {
                    foreach (var t in GetComponentsInChildren<Transform>(true))
                    {
                        if (t.name != "P_Military_Drone_Basic") continue;
                        m_DroneBasicBody = t;
                        break;
                    }
                }
                blastOrigin = m_DroneBasicBody != null ? m_DroneBasicBody.position : transform.position;
            }
            else
            {
                blastOrigin = transform.position + Vector3.up * (eyeHeight * 0.4f);
            }
            var blastFx = ResolveSelfDestructExplosionFx();
            if (blastFx != null)
                SpawnOneShotFx(blastFx, blastOrigin, isFlying ? 6f : 4f, isFlying ? 4f : 1f);
            else
                SpawnOneShotFx(_electricDeathEffectPrefab, blastOrigin, 2f);
            ShotAudio.PlayExplosion(
                blastOrigin,
                isFlying ? ExplosionKind.Drone : ExplosionKind.SelfDestruct,
                isFlying ? 1f : 0.9f);

            float radius = Mathf.Max(0.5f, Stats != null && Stats.explodeRadius > 0f ? Stats.explodeRadius : explodeRadius);

            if (m_Player != null && !m_Player.Health.IsDead
                && Vector3.Distance(transform.position, m_Player.transform.position) <= radius)
            {
                // Blast ignores cover — crates do not block self-destruct explosion damage.
                float blastDamage = GameConfig.Current.ScaleEnemyAttack(Stats.bulletDamage);
                m_Player.Health.TakeDamage(blastDamage, ignoreCover: true);
                CombatCamera.ReportAttack(this, blastDamage);
            }

            // Chain: nearby robots die in the blast (bosses take one hit instead of a full kill).
            var enemies = FindObjectsByType<EnemyAI>();
            for (int i = 0; i < enemies.Length; i++)
            {
                var other = enemies[i];
                if (other == null || other == this || other.State == AIState.Dead) continue;
                if (Vector3.Distance(other.transform.position, transform.position) > radius) continue;
                if (other.isBoss) other.Health.TakeDamage(1f);
                else other.Health.Kill();
            }
        }

        IEnumerator Brain()
        {
            Play(idleState);
            while (GameManager.Instance != null && GameManager.Instance.IsMissionBriefing)
            {
                StopMoving();
                yield return null;
            }
            yield return new WaitForSeconds(0.4f);

            if (isRoundScheduled)
                TryRecoverOntoNavMesh(resumePlayerChase: true);

            // Search: walk toward the player until we see or hear them.
            State = AIState.Searching;
            Play(moveState);
            while (!HasFoundPlayer)
            {
                if (GameManager.Instance != null && GameManager.Instance.IsMissionBriefing)
                {
                    StopMoving();
                    Play(idleState);
                    yield return null;
                    continue;
                }
                // Resume locomotion if briefing (or another pause) left us on idle.
                if (m_CurrentAnim == idleState) Play(moveState);
                if (!m_Agent.isOnNavMesh)
                    TryRecoverOntoNavMesh(resumePlayerChase: true);
                if (m_Agent.isOnNavMesh)
                    TrySetMoveDestination(m_Player.transform.position);
                if (CanSeePlayer()) HasFoundPlayer = true;
                yield return new WaitForSeconds(0.25f);
            }

            // Stop the search chase before shoot/idle — otherwise the agent keeps sliding in idle.
            StopMoving();

            // Engage: move and shoot, again and again, until dead.
            while (State != AIState.Dead)
            {
                if (GameManager.Instance != null && GameManager.Instance.IsGameOver)
                {
                    StopMoving();
                    Play(idleState);
                    yield break;
                }
                while (GameManager.Instance != null && GameManager.Instance.IsMissionBriefing)
                {
                    StopMoving();
                    Play(idleState);
                    yield return null;
                }

                // Relocate about half the time so fire pressure comes in waves, not a constant stream.
                // No LOS (e.g. heard the player through a wall): hunt, never shoot blind.
                bool canSee = CanSeePlayer();
                bool relocate = !canSee || Random.value < 0.55f;
                if (relocate)
                {
                    yield return MoveToEngagePosition();
                    if (State == AIState.Dead) yield break;
                    canSee = CanSeePlayer();
                }

                if (!canSee)
                {
                    StopMoving();
                    Play(idleState);
                    yield return new WaitForSeconds(Stats.pauseBetweenBursts * m_NextBurstPauseScale);
                    continue;
                }

                yield return ShootBurst();
                if (State == AIState.Dead) yield break;

                StopMoving();
                Play(idleState);
                yield return new WaitForSeconds(Stats.pauseBetweenBursts * m_NextBurstPauseScale);
            }
        }

        IEnumerator MoveToEngagePosition()
        {
            State = AIState.Moving;
            if (!m_Agent.isOnNavMesh && isRoundScheduled)
                TryRecoverOntoNavMesh(resumePlayerChase: false);
            if (!m_Agent.isOnNavMesh)
            {
                Play(idleState);
                yield break;
            }

            var target = PickEngagePosition();
            if (!TrySetMoveDestination(target))
            {
                // No safe reachable cell — stay put instead of jittering at a mesh border.
                Play(idleState);
                yield break;
            }
            Play(moveState);

            var boss = GameConfig.Current.boss;
            bool fireWhileWalking = isBoss && boss.shootWhileWalking;
            float walkInterval = 1f / Mathf.Max(0.1f, Stats.fireRate * boss.walkingFireRateMultiplier);
            float nextWalkShot = Time.time + walkInterval;

            float timeout = Time.time + (isBoss ? 10f : 6f);
            while (State != AIState.Dead && Time.time < timeout)
            {
                if (!m_Agent.pathPending)
                {
                    if (m_Agent.pathStatus != NavMeshPathStatus.PathComplete)
                        break;
                    if (m_Agent.remainingDistance <= m_Agent.stoppingDistance + 0.2f)
                        break;
                }
                if (fireWhileWalking && Time.time >= nextWalkShot)
                {
                    nextWalkShot = Time.time + walkInterval;
                    float dist = Vector3.Distance(transform.position, m_Player.transform.position);
                    bool pointBlank = dist <= GameConfig.Current.boss.pointBlankDistance;
                    // Up close the cover crate blocks the eye ray; still shoot if he is facing you.
                    bool facing = AngleToPlayer() < (pointBlank ? 80f : 30f);
                    if (facing && (pointBlank || CanSeePlayer())) Fire();
                }
                yield return null;
            }
            StopMoving();
        }

        IEnumerator ShootBurst()
        {
            State = AIState.Shooting;
            StopMoving();
            Play(shootState);

            // Let the shoot gesture pose the rifle, then lock the muzzle to that tip.
            yield return null;
            m_MuzzleCalibrated = false;
            CalibrateMuzzleToRifleTip();

            // Turn toward the player before the first shot.
            float turnTimeout = Time.time + (isBoss ? 2.5f : 1f);
            while (Time.time < turnTimeout && AngleToPlayer() > 15f) yield return null;

            if (!m_MuzzleCalibrated) CalibrateMuzzleToRifleTip();

            // Vary pressure: light poke, medium burst, or heavy dump.
            float roll = Random.value;
            int low = Mathf.Max(1, Stats.burstMin);
            int high = Mathf.Max(low, Stats.burstMax);
            int mid = Mathf.Max(low, (low + high) / 2);
            int shots;
            float rateScale;
            if (roll < 0.4f)
            {
                shots = Random.Range(1, Mathf.Min(low, 3) + 1);
                rateScale = 0.75f;
                m_NextBurstPauseScale = Random.Range(1.15f, 1.85f);
            }
            else if (roll < 0.75f)
            {
                shots = Random.Range(low, mid + 1);
                rateScale = 1f;
                m_NextBurstPauseScale = Random.Range(0.9f, 1.3f);
            }
            else
            {
                shots = Random.Range(mid, high + 1);
                rateScale = 1.2f;
                m_NextBurstPauseScale = Random.Range(0.55f, 0.95f);
            }

            float interval = 1f / Mathf.Max(0.1f, Stats.fireRate * rateScale);
            for (int i = 0; i < shots && State == AIState.Shooting; i++)
            {
                // Cover / walls: abort the burst the moment LOS is lost (no wall-bang spam).
                // Boss keeps the existing point-blank exception when the cover crate occludes the eye ray.
                if (!CanSeePlayer() && !IsBossPointBlankShot())
                    break;
                Fire();
                yield return new WaitForSeconds(interval);
            }
        }

        bool IsBossPointBlankShot()
        {
            if (!isBoss || m_Player == null) return false;
            return Vector3.Distance(transform.position, m_Player.transform.position)
                <= GameConfig.Current.boss.pointBlankDistance;
        }

        void Fire()
        {
            if (projectilePrefab == null && projectileVisualPrefab == null) return;
            // Final gate: never spawn a shot without a clear line to the player
            // (boss point-blank still allowed when cover blocks the eye ray).
            if (!CanSeePlayer() && !IsBossPointBlankShot()) return;

            if (!_useAuthoredMuzzle && !m_MuzzleCalibrated) CalibrateMuzzleToRifleTip();

            // Boss Multi-Rocket style: one Fire() spawns N projectiles (8 → 4 per barrel).
            int count = 1;
            float spreadDeg = 0f;
            if (isBoss)
            {
                var bossCfg = GameConfig.Current.boss;
                count = Mathf.Max(1, bossCfg.projectilesPerShot);
                spreadDeg = Mathf.Max(0f, bossCfg.shotSpreadDegrees);
            }
            float damagePerProjectile = GameConfig.Current.ScaleEnemyAttack(Stats.bulletDamage) / count;

            var aimPoint = m_Player.AimPoint;
            var originForRange = ResolveFirePoint(0, count).position;
            float distance = Vector3.Distance(originForRange, aimPoint);
            // Boss uses boss.* accuracy from config.json; other enemies use enemyAccuracy × type multiplier.
            float hitChance = isBoss
                ? GameConfig.Current.boss.HitChance(distance)
                : GameConfig.Current.enemyAccuracy.HitChance(distance, Stats.accuracyMultiplier);
            // Cover: hidden player cannot be hit (including by the boss). Exposed: roll uses the distance curve above.
            bool willHit = m_Player.IsExposed && Random.value < hitChance;

            Vector3 sharedTarget = aimPoint;
            if (willHit)
                sharedTarget += Random.insideUnitSphere * 0.05f;
            else if (!isBoss)
                sharedTarget = PickMissTarget(aimPoint, originForRange, distance);

            Vector3 lastOrigin = originForRange;
            for (int i = 0; i < count; i++)
            {
                // First half of the volley from gun_l, second half from gun_r.
                var firePoint = ResolveFirePoint(i, count);
                var origin = firePoint.position;
                lastOrigin = origin;

                // Landing point is what matters: hits go to the player; boss misses each pick an arbitrary spot.
                Vector3 landPoint = willHit || !isBoss
                    ? sharedTarget
                    : PickBossMissLanding(aimPoint, origin, distance);

                var shotDir = landPoint - origin;
                if (shotDir.sqrMagnitude < 0.0001f) shotDir = transform.forward;
                else shotDir.Normalize();

                var right = Vector3.Cross(shotDir, Vector3.up);
                if (right.sqrMagnitude < 0.001f) right = Vector3.Cross(shotDir, Vector3.right);
                right.Normalize();
                var up = Vector3.Cross(right, shotDir).normalized;

                Vector3 dir = shotDir;
                // Only hits use the authored cone spread. Miss landings stay locked to their chosen spot.
                if (willHit && count > 1 && spreadDeg > 0.01f)
                {
                    dir = Quaternion.AngleAxis(Random.Range(-spreadDeg, spreadDeg), right)
                        * Quaternion.AngleAxis(Random.Range(-spreadDeg, spreadDeg), up)
                        * shotDir;
                }
                else if (!willHit && !isBoss && count > 1 && spreadDeg > 0.01f)
                {
                    dir = Quaternion.AngleAxis(Random.Range(-spreadDeg, spreadDeg), right)
                        * Quaternion.AngleAxis(Random.Range(-spreadDeg, spreadDeg), up)
                        * shotDir;
                }

                if (dir.sqrMagnitude < 0.0001f) dir = transform.forward;
                else dir.Normalize();
                var rotation = Quaternion.LookRotation(dir, Vector3.up);

                if (projectileVisualPrefab != null)
                {
                    var shot = Instantiate(projectileVisualPrefab, origin, rotation);
                    // Some Knife prefabs store a non-zero root localPosition; force world pose after spawn.
                    shot.transform.SetPositionAndRotation(origin, rotation);
                    var relay = shot.GetComponent<EnemyHovlShot>();
                    if (relay == null) relay = shot.AddComponent<EnemyHovlShot>();
                    if (willHit)
                        relay.Arm(this, damagePerProjectile, m_Player);
                    else
                        relay.ArmLanding(this, damagePerProjectile, landPoint);
                    relay.SetFlightSpeed(Stats.bulletSpeed);
                    relay.ForceAim(landPoint - origin);
                }
                else if (projectilePrefab != null)
                {
                    var projectile = Instantiate(projectilePrefab, origin, rotation);
                    projectile.transform.SetPositionAndRotation(origin, rotation);
                    if (willHit)
                        projectile.Launch(this, damagePerProjectile, Stats.bulletSpeed, m_Player, null);
                    else
                        projectile.LaunchAt(this, damagePerProjectile, Stats.bulletSpeed, landPoint, null);
                }

                if (muzzleFlashPrefab != null)
                    Destroy(Instantiate(muzzleFlashPrefab, origin, rotation), 2f);
            }

            float reportDamage = GameConfig.Current.ScaleEnemyAttack(Stats.bulletDamage);
            if (m_Player.IsExposed) CombatCamera.ReportAttack(this, willHit ? reportDamage : reportDamage * 0.5f);
            ShotAudio.PlayEnemyFire(lastOrigin, ResolveEnemyShotKind(), isBoss ? 1f : 0.9f);
            TriggerGunFireAnimators();
        }

        /// <summary>Shared miss landing for normal enemies (one spot per burst).</summary>
        Vector3 PickMissTarget(Vector3 aimPoint, Vector3 origin, float distance)
        {
            var acc = GameConfig.Current.enemyAccuracy;
            float t = Mathf.InverseLerp(acc.closeDistance, acc.farDistance, distance);
            float radius = Random.Range(0.8f, Mathf.Lerp(1.2f, 3.2f, t));
            float yaw = Random.Range(0f, 360f);
            var flat = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;

            var away = aimPoint - origin;
            away.y = 0f;
            if (away.sqrMagnitude > 0.01f)
                flat = (flat + away.normalized * 0.2f).normalized;

            return aimPoint + flat * radius + Vector3.up * Random.Range(0.15f, 1.4f);
        }

        /// <summary>
        /// Arbitrary landing point for a boss miss rocket. Trajectory is irrelevant —
        /// the projectile is steered to detonate here.
        /// </summary>
        Vector3 PickBossMissLanding(Vector3 aimPoint, Vector3 origin, float distance)
        {
            float rangeScale = Mathf.Lerp(1f, 1.6f, Mathf.InverseLerp(10f, 45f, distance));
            float radius = Random.Range(3.5f, 14f) * rangeScale;
            float yaw = Random.Range(0f, 360f);
            var offset = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward * radius;
            var probe = aimPoint + offset;
            probe.y = aimPoint.y;

            // Snap to a walkable cell when possible so impacts sit on the map, not mid-air.
            if (NavMesh.SamplePosition(probe, out var navHit, 10f, NavMesh.AllAreas))
                return navHit.position + Vector3.up * Random.Range(0.35f, 1.6f);

            // Fallback: keep the arbitrary offset near player height.
            return probe + Vector3.up * Random.Range(0.2f, 2.5f);
        }

        void TriggerGunFireAnimators()
        {
            if (!triggerGunFireOnShot) return;
            var animators = GetComponentsInChildren<Animator>(true);
            for (int i = 0; i < animators.Length; i++)
            {
                var anim = animators[i];
                if (anim == null || anim == m_Animator) continue;
                foreach (var p in anim.parameters)
                {
                    if (p.type != AnimatorControllerParameterType.Trigger) continue;
                    if (!string.Equals(p.name, "Fire", StringComparison.OrdinalIgnoreCase)) continue;
                    anim.ResetTrigger(p.name);
                    anim.SetTrigger(p.name);
                    break;
                }
            }
        }

        NavMeshQueryFilter AgentNavFilter()
        {
            return new NavMeshQueryFilter
            {
                agentTypeID = m_Agent != null ? m_Agent.agentTypeID : 0,
                areaMask = NavMesh.AllAreas
            };
        }

        Vector3 PickEngagePosition()
        {
            var playerPos = m_Player.transform.position;
            var filter = AgentNavFilter();
            float agentRadius = m_Agent != null ? Mathf.Max(0.4f, m_Agent.radius) : 0.5f;
            float agentHeight = m_Agent != null ? Mathf.Max(1.5f, m_Agent.height) : 2.6f;
            float minEdge = Mathf.Clamp(agentRadius * 0.4f, 0.4f, 1.15f);

            // A boss without line of sight follows the real path around walls instead of probing nearby spots.
            // Cap progress so it does not close into melee while hunting for a sightline.
            if (isBoss && !CanSeePlayer() && NavMesh.CalculatePath(transform.position, playerPos, filter, m_Path)
                && m_Path.status == NavMeshPathStatus.PathComplete
                && m_Path.corners.Length > 1)
            {
                float preferMin = GameConfig.Current.boss.preferredDistanceMin;
                float distToPlayer = Vector3.Distance(transform.position, playerPos);
                if (distToPlayer > preferMin + 2f)
                {
                    var along = PointAlongPath(m_Path.corners, Random.Range(3f, 6f));
                    if (RobotClearance.TryValidateDestination(
                            transform.position, along, agentRadius, filter.agentTypeID, out var safeAlong,
                            agentHeight: agentHeight, self: transform))
                        return safeAlong;
                }
            }

            var best = transform.position;
            float bestScore = float.MinValue;
            bool found = false;

            for (int i = 0; i < 16; i++)
            {
                var toPlayer = playerPos - transform.position;
                toPlayer.y = 0f;
                float dist = toPlayer.magnitude;
                var forward = dist > 0.01f ? toPlayer / dist : transform.forward;
                var side = Vector3.Cross(Vector3.up, forward);

                // Step toward the preferred distance band, with a sideways strafe component.
                // Boss holds a long standoff and backs off if it gets too close.
                float preferMin = isBoss ? GameConfig.Current.boss.preferredDistanceMin : Stats.preferredDistanceMin;
                float preferMax = isBoss ? GameConfig.Current.boss.preferredDistanceMax : Stats.preferredDistanceMax;
                float advance, strafe;
                if (isBoss)
                {
                    if (dist > preferMax) advance = Random.Range(2f, 4f);
                    else if (dist < preferMin) advance = -Random.Range(5f, 10f);
                    else advance = Random.Range(-2f, 1.5f);
                    strafe = Random.Range(-5f, 5f);
                }
                else
                {
                    advance = dist > preferMax ? Random.Range(4f, 9f)
                            : dist < preferMin ? -Random.Range(2f, 5f)
                            : Random.Range(-2f, 3f);
                    strafe = Random.Range(-6f, 6f);
                }
                var candidate = transform.position + forward * advance + side * strafe;

                if (!NavMesh.SamplePosition(candidate, out var navHit, 3f, filter)) continue;
                // Skip border cells — destinations on the rim cause trembling.
                float edgeClearance = 0f;
                if (NavMesh.FindClosestEdge(navHit.position, out var edge, filter))
                {
                    edgeClearance = edge.distance;
                    if (edgeClearance < minEdge) continue;
                }
                if (RobotClearance.HasBlockingCollision(navHit.position, agentRadius, agentHeight, transform))
                    continue;
                if (!NavMesh.CalculatePath(transform.position, navHit.position, filter, m_Path)
                    || m_Path.status != NavMeshPathStatus.PathComplete)
                    continue;

                float candidateDist = Vector3.Distance(navHit.position, playerPos);
                float score = 0f;
                if (HasLineOfSight(navHit.position + Vector3.up * (eyeHeight * transform.lossyScale.y), m_Player.PeekEyePoint)) score += 10f;
                if (candidateDist >= preferMin && candidateDist <= preferMax) score += 5f;
                if (isBoss && candidateDist < preferMin) score -= 8f;
                if (Vector3.Distance(navHit.position, transform.position) > 2f) score += 2f;
                score += edgeClearance; // Prefer deeper interior of the mesh.
                score += Random.value;

                if (score > bestScore)
                {
                    bestScore = score;
                    best = navHit.position;
                    found = true;
                }
            }

            if (found
                && RobotClearance.TryValidateDestination(
                    transform.position, best, agentRadius, filter.agentTypeID, out var validated,
                    agentHeight: agentHeight, self: transform))
                return validated;
            return transform.position;
        }

        static Vector3 PointAlongPath(Vector3[] corners, float distance)
        {
            for (int i = 1; i < corners.Length; i++)
            {
                float segment = Vector3.Distance(corners[i - 1], corners[i]);
                if (distance <= segment) return Vector3.MoveTowards(corners[i - 1], corners[i], distance);
                distance -= segment;
            }
            return corners[corners.Length - 1];
        }

        bool CanSeePlayer()
        {
            if (m_Player == null) return false;
            var target = m_Player.PeekEyePoint;
            float range = Stats.detectionRange;
            // Turret mechs / tanks: prefer the barrel tip so chassis bulk does not fake a clear shot.
            if (UsesTurretHeadAim() && muzzle != null
                && Vector3.Distance(muzzle.position, target) <= range
                && HasLineOfSight(muzzle.position, target))
                return true;

            var eye = EyePosition;
            return Vector3.Distance(eye, target) <= range && HasLineOfSight(eye, target);
        }

        bool HasLineOfSight(Vector3 from, Vector3 to)
        {
            var dir = to - from;
            float dist = dir.magnitude;
            if (dist < 0.001f) return true;
            var hits = Physics.RaycastAll(from, dir / dist, dist, ~0, QueryTriggerInteraction.Ignore);
            System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
            foreach (var hit in hits)
            {
                if (hit.collider == null) continue;
                if (hit.collider.GetComponentInParent<EnemyAI>() != null) continue;
                if (hit.collider.GetComponentInParent<PlayerController>() != null) continue;
                return false;
            }
            return true;
        }

        /// <summary>
        /// Mark this instance as a Round Tools scheduled mech and lock HP to configured hits-to-kill.
        /// Must run after Instantiate — <see cref="Awake"/> cannot see the spawner flag yet.
        /// </summary>
        public void ConfigureAsRoundScheduled()
        {
            isRoundScheduled = true;
            if (Health == null) Health = GetComponent<Health>();
            if (Health != null)
            {
                int hits = GameConfig.Current.GetScheduledRobotHitsToKill(enemyTypeId);
                Health.SetMax(hits);
            }
            // Ensure turret head bind survives spawn-time flagging after Awake/Start.
            if (UsesTurretHeadAim() && m_BossHead == null)
                BindAimableHead();
        }

        /// <summary>A player bullet hit this robot: bosses / scheduled mechs lose one hit point, self-destruct / one-shot robots die immediately.</summary>
        public void OnShotByPlayer()
        {
            if (State == AIState.Dead) return;
            if (Health == null) Health = GetComponent<Health>();
            if (Health == null || Health.IsDead) return;

            var config = GameConfig.Current.player;
            HasFoundPlayer = true;
            if (isBoss || isRoundScheduled) Health.TakeDamage(1f);
            else if (isSelfDestruct || config.oneShotKill) Health.Kill();
            else Health.TakeDamage(config.bulletDamage);
        }

        void OnPlayerFired(Vector3 position)
        {
            if (State != AIState.Dead && Vector3.Distance(transform.position, position) <= Stats.hearingRange)
                HasFoundPlayer = true;
        }

        void OnDied(Health _)
        {
            if (State == AIState.Dead) return;
            State = AIState.Dead;
            StopAllCoroutines();
            StopMoving();
            if (m_Agent != null) m_Agent.enabled = false;
            foreach (var col in GetComponentsInChildren<Collider>()) col.enabled = false;

            if (isSelfDestruct)
            {
                // Shot down or contact: full blast so nearby enemies die too.
                if (!m_DidDetonate) ApplySelfDestructBlast();
                // Leave DroneWingFx spinning until the GameObject is destroyed with the blast.
                Died?.Invoke(this);
                Destroy(gameObject, isFlying ? 0.2f : 0.15f);
                return;
            }

            if (isBoss)
            {
                StartCoroutine(BossDeathSpectacle());
                return;
            }

            SpawnDeathEffects();
            if (explodeOnDeath)
                SpawnDeathExplosion();
            // Play the fall once. The handgun controller exits die_back_rest into a second death clip;
            // LateUpdate freezes the pose at the end of the first clip so that transition never starts.
            // Scheduled mechs: snap into death (no cross-fade) so they don't keep walking after the kill.
            if (isRoundScheduled && m_Animator != null && !string.IsNullOrEmpty(dieState))
            {
                m_CurrentAnim = dieState;
                m_Animator.Play(dieState, 0, 0f);
                m_Animator.Update(0f);
            }
            else
            {
                Play(dieState);
            }
            Died?.Invoke(this);
            float despawn = explodeOnDeath
                ? Mathf.Min(destroyAfterDeathSeconds, 1.6f)
                : destroyAfterDeathSeconds;
            Destroy(gameObject, despawn);
        }

        void SpawnDeathExplosion()
        {
            var origin = transform.position + Vector3.up * (eyeHeight * transform.lossyScale.y * 0.45f);
            var fx = ResolveSelfDestructExplosionFx();
            if (fx != null)
                SpawnOneShotFx(fx, origin, 4f, 3.5f);
            else
                SpawnOneShotFx(_deathEffectPrefab, origin, 4f, 2.5f);
            ShotAudio.PlayExplosion(origin, ExplosionKind.Drone, 1f);
        }

        /// <summary>
        /// Boss kill beat: camera centers on the body, IdleStatic die pose holds,
        /// win panel appears, then the body disappears.
        /// </summary>
        IEnumerator BossDeathSpectacle()
        {
            CombatCamera.BeginBossDeathFocus(this);
            if (m_Animator != null) m_Animator.speed = 1f;
            Play(dieState);
            Died?.Invoke(this);

            // Hold IdleStatic briefly, then explode (<1.5s from kill).
            yield return new WaitForSeconds(1.2f);

            // Same explosion VFX + boom as the self-destruct robot.
            var origin = transform.position + Vector3.up * (eyeHeight * transform.lossyScale.y * 0.4f);
            SpawnOneShotFx(_deathEffectPrefab, origin, 4f);
            ShotAudio.PlayExplosion(origin, ExplosionKind.Boss, 1f);

            foreach (var r in GetComponentsInChildren<Renderer>(true))
                r.enabled = false;
            yield return new WaitForSeconds(0.15f);
            Destroy(gameObject);
        }

        EnemyShotKind ResolveEnemyShotKind()
        {
            if (isBoss) return EnemyShotKind.Boss;
            // Handgun01 uses the blue material pack — dedicated blue-robot shot clip.
            if (!string.IsNullOrEmpty(enemyTypeId)
                && (enemyTypeId.Equals("Handgun01", System.StringComparison.OrdinalIgnoreCase)
                    || enemyTypeId.IndexOf("Blue", System.StringComparison.OrdinalIgnoreCase) >= 0))
                return EnemyShotKind.Blue;
            return EnemyShotKind.Robot;
        }

        GameObject ResolveSelfDestructExplosionFx()
        {
            if (_flyingExplosionPrefabs != null && _flyingExplosionPrefabs.Length > 0
                && (isFlying || explodeOnDeath))
            {
                // Skip null slots, then pick at random (Aerial / Napalm, etc.).
                int valid = 0;
                for (int i = 0; i < _flyingExplosionPrefabs.Length; i++)
                    if (_flyingExplosionPrefabs[i] != null) valid++;
                if (valid > 0)
                {
                    int pick = Random.Range(0, valid);
                    for (int i = 0; i < _flyingExplosionPrefabs.Length; i++)
                    {
                        if (_flyingExplosionPrefabs[i] == null) continue;
                        if (pick == 0) return _flyingExplosionPrefabs[i];
                        pick--;
                    }
                }
            }
            return _deathEffectPrefab;
        }

        void SpawnDeathEffects()
        {
            // Death VFX is cyan flash light only — typed particle death bursts stay off.
            var origin = transform.position + Vector3.up * (eyeHeight * transform.lossyScale.y * 0.65f);
            SpawnOneShotFx(_electricDeathEffectPrefab, origin, 1f);
        }

        static void SpawnOneShotFx(GameObject prefab, Vector3 origin, float lifetime, float scale = 1f)
        {
            if (prefab == null) return;
            var fx = Instantiate(prefab, origin, Quaternion.identity);
            if (scale > 0.01f && Mathf.Abs(scale - 1f) > 0.01f)
                fx.transform.localScale = Vector3.one * scale;

            foreach (var ps in fx.GetComponentsInChildren<ParticleSystem>(true))
            {
                var main = ps.main;
                main.scalingMode = ParticleSystemScalingMode.Hierarchy;
                ps.Play(true);
            }

            // UNI Aerial / Napalm are Visual Effect Graph assets, not ParticleSystems.
            foreach (var vfx in fx.GetComponentsInChildren<VisualEffect>(true))
            {
                vfx.enabled = true;
                vfx.Reinit();
                vfx.Play();
            }

            UnityEngine.Object.Destroy(fx, lifetime);
        }

        void StopMoving()
        {
            if (m_Agent == null || !m_Agent.enabled) return;
            if (m_Agent.isOnNavMesh)
            {
                m_Agent.isStopped = true;
                m_Agent.ResetPath();
                m_Agent.velocity = Vector3.zero;
            }
        }

        float AngleToPlayer()
        {
            var dir = m_Player.transform.position - transform.position;
            dir.y = 0f;
            return Vector3.Angle(transform.forward, dir);
        }

        void FaceTowards(Vector3 point, float speed)
        {
            var dir = point - transform.position;
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.01f) return;
            transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(dir), speed * Time.deltaTime);
        }

        void Play(string state)
        {
            if (isBoss && IsRunOrJumpName(state) && HasAnimState("walk_gunMiddle_hg"))
                state = "walk_gunMiddle_hg";
            if (m_Animator == null || string.IsNullOrEmpty(state) || m_CurrentAnim == state) return;
            m_CurrentAnim = state;
            m_Animator.CrossFadeInFixedTime(state, crossFade);
        }

#if UNITY_EDITOR
        void OnDrawGizmos()
        {
            if (!isFlying) return;
            DrawDroneFinalLandingGizmo(selected: false);
        }

        void OnDrawGizmosSelected()
        {
            if (!isFlying) return;
            DrawDroneFinalLandingGizmo(selected: true);
        }

        void DrawDroneFinalLandingGizmo(bool selected)
        {
            var player = m_Player != null ? m_Player : FindPlayerForDroneAim();
            if (player == null) return;

            Vector3 present = ResolveDronePresentTarget(player);
            Vector3 body = Application.isPlaying ? DroneBodyWorldPos : transform.position;
            if (!Application.isPlaying)
            {
                // Prefer Basic bone in edit mode too.
                if (m_DroneBasicBody == null)
                {
                    foreach (var t in GetComponentsInChildren<Transform>(true))
                    {
                        if (t.name != "P_Military_Drone_Basic") continue;
                        m_DroneBasicBody = t;
                        break;
                    }
                }
                body = DroneBodyWorldPos;
            }

            float size = selected ? 0.35f : 0.28f;
            var fill = new Color(1f, 0.85f, 0.15f, selected ? 0.35f : 0.18f);
            var wire = new Color(1f, 0.9f, 0.2f, selected ? 1f : 0.8f);

            Gizmos.color = fill;
            Gizmos.DrawCube(present, Vector3.one * size);
            Gizmos.color = wire;
            Gizmos.DrawWireCube(present, Vector3.one * size);
            Gizmos.DrawWireSphere(present, size * 0.55f);

            // Line from current Basic body to the final landing slot.
            Gizmos.color = new Color(1f, 0.75f, 0.1f, selected ? 0.95f : 0.65f);
            Gizmos.DrawLine(body, present);

            // Drop axis at the landing XZ (cover-top marker).
            var groundMark = present;
            groundMark.y = player.transform.position.y;
            Gizmos.DrawLine(groundMark, present);

            if (TryGetCoverTopLandingPoint(out _) && ResolveCoverRoot() is Transform coverRoot)
            {
                Transform mesh = FindCoverLandingMesh(coverRoot);
                if (TryGetWorldBounds(mesh != null ? mesh : coverRoot, out Bounds b))
                {
                    Gizmos.color = new Color(0.2f, 1f, 0.45f, selected ? 0.9f : 0.55f);
                    Gizmos.DrawWireCube(b.center, b.size);
                }
            }
        }
#endif
    }
}
