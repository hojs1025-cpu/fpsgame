using System;
using System.IO;
using UnityEngine;

namespace FPSGame
{
    [Serializable]
    public class EnemySpawnConfig
    {
        public float startDelaySeconds = 3f;
        public float spawnIntervalSeconds = 6f;
        public float minSpawnIntervalSeconds = 2f;
        public float spawnIntervalDecreasePerMinute = 1.5f;
        public int initialMaxAliveEnemies = 2;
        public int maxAliveEnemiesCap = 7;
        public float maxAliveIncreaseEverySeconds = 30f;
        public float squadSpawnChance = 0.25f;
        public float stopSpawningAfterSeconds = 180f;
        public float minSpawnDistanceFromPlayer = 8f;
        public float spawnPointCooldownSeconds = 6f;
        public bool avoidSpawnPointsInPlayerView = true;
        [Tooltip("After an enemy dies, wait this long then try to spawn a replacement (if under the alive cap).")]
        public float respawnDelaySeconds = 1.25f;
        [Tooltip("Minimum self-destruct robots to spawn each minute (at least 1).")]
        public int selfDestructMinPerMinute = 1;
        [Tooltip("Maximum self-destruct robots to spawn each minute.")]
        public int selfDestructMaxPerMinute = 5;
        [Tooltip("Chance a self-destruct spawn is a spaced group of 2–3 instead of one.")]
        public float selfDestructGroupChance = 0.35f;
        [Tooltip("Minimum distance between self-destruct robots spawned together.")]
        public float selfDestructMinSeparation = 8f;
        [Tooltip("Soft cap on how many self-destruct robots can be alive at once.")]
        public int selfDestructMaxAlive = 3;
    }

    [Serializable]
    public class PlayerConfig
    {
        public float maxHealth = 100f;
        public float bulletDamage = 100f;
        public float fireRate = 8f;
        public float range = 200f;
        [Tooltip("Flying projectile speed. Default is 5× the old 70.")]
        public float bulletSpeed = 350f;
        public bool oneShotKill = true;
        public float poseChangeSpeed = 8f;
        public float returnToIdleDelay = 2.5f;
    }

    [Serializable]
    public class BossHitCountEntry
    {
        [Tooltip("Must match EnemyAI.enemyTypeId on the boss prefab.")]
        public string enemyTypeId = "Boss";
        [Tooltip("Player shots required to kill this boss. Shared by every round that uses this boss.")]
        public int hitsToKill = 20;
    }

    [Serializable]
    public class BossConfig
    {
        public string enemyTypeId = "Boss";
        public float spawnDelaySeconds = 3f;
        public int hitsToKill = 20;
        public float animationSpeed = 1f;
        public float turnSpeedDegrees = 180f;
        public float acceleration = 3f;
        public bool shootWhileWalking = true;
        public float walkingFireRateMultiplier = 0.5f;

        [Tooltip("Boss stays roughly in this band from the player (meters).")]
        public float preferredDistanceMin = 22f;
        public float preferredDistanceMax = 36f;

        [Tooltip("Projectiles spawned per Fire() — matches Knife Multi Rocket Launcher (8).")]
        public int projectilesPerShot = 8;
        [Tooltip("Cone spread in degrees around the aim direction (Multi Rocket spreadCurve ≈ 25).")]
        public float shotSpreadDegrees = 25f;

        [Tooltip("Boss hit-chance curve (independent from enemyAccuracy).")]
        public float accuracyCloseDistance = 6f;
        public float accuracyFarDistance = 40f;
        public float pointBlankDistance = 3.5f;
        public float hitChanceAtPointBlank = 1f;
        public float hitChanceAtCloseDistance = 0.85f;
        public float hitChanceAtFarDistance = 0.28f;
        [Tooltip("Extra scale on the boss curve; 1 = use the chances above as-is.")]
        public float accuracyMultiplier = 1f;

        public float HitChance(float distance)
        {
            float pointBlank = Mathf.Max(0.5f, pointBlankDistance);
            float close = Mathf.Max(pointBlank + 0.1f, accuracyCloseDistance);
            float chance;
            if (distance <= pointBlank)
                chance = hitChanceAtPointBlank;
            else if (distance < close)
            {
                float u = Mathf.InverseLerp(pointBlank, close, distance);
                chance = Mathf.Lerp(hitChanceAtPointBlank, hitChanceAtCloseDistance, u);
            }
            else
            {
                float t = Mathf.InverseLerp(close, Mathf.Max(close + 0.1f, accuracyFarDistance), distance);
                chance = Mathf.Lerp(hitChanceAtCloseDistance, hitChanceAtFarDistance, t);
            }
            return Mathf.Clamp01(chance * accuracyMultiplier);
        }
    }

    [Serializable]
    public class CameraConfig
    {
        public float height = 2.0f;
        public float forwardOffset = 0.5f;
        public float maxFieldOfView = 60f;
        public float minFieldOfView = 26f;
        public float framePaddingDegrees = 6f;
        public float maxPanAngle = 30f;
        public float rotateSpeed = 1.6f;
        public float zoomSpeed = 1.6f;
        public float reframeHoldSeconds = 4.5f;
        public float edgeMarginDegrees = 1f;
        public float zoomInSlackDegrees = 12f;
        public float zoomInDelaySeconds = 3f;
        public float minShotChangeDegrees = 4f;
        public float lostEnemyGraceSeconds = 0.5f;
        public float returnToOverviewDelay = 3f;
        public float focusAttackThreshold = 30f;
        public float focusWindowSeconds = 4f;
        public float focusHoldSeconds = 4f;
        public float idleCameraDelay = 1f;
        public float idleExtraFieldOfView = 10f;
        public float idleMinFieldOfView = 50f;
        public float idlePitchDownDegrees = 12f;
    }

    [Serializable]
    public class EnemyAccuracyConfig
    {
        public float closeDistance = 6f;
        public float farDistance = 40f;
        public float hitChanceAtCloseDistance = 0.55f;
        public float hitChanceAtFarDistance = 0.08f;

        public float HitChance(float distance, float multiplier)
        {
            float t = Mathf.InverseLerp(closeDistance, farDistance, distance);
            return Mathf.Clamp01(Mathf.Lerp(hitChanceAtCloseDistance, hitChanceAtFarDistance, t) * multiplier);
        }
    }

    [Serializable]
    public class EnemyTypeConfig
    {
        public string id = "Handgun01";
        public float maxHealth = 100f;
        public float moveSpeed = 3.5f;
        public float bulletDamage = 2f;
        public float bulletSpeed = 45f;
        public float fireRate = 5f;
        public int burstMin = 3;
        public int burstMax = 6;
        public float pauseBetweenBursts = 0.6f;
        public float accuracyMultiplier = 1f;
        public float detectionRange = 60f;
        public float hearingRange = 35f;
        public float preferredDistanceMin = 10f;
        public float preferredDistanceMax = 25f;
        public float spawnWeight = 1f;
        public float unlockAfterSeconds = 0f;
        [Tooltip("Self-destruct only: blast radius that kills nearby enemies / damages the player.")]
        public float explodeRadius = 6f;
        [Tooltip("Self-destruct only: start detonating when this close to the player.")]
        public float explodeDistance = 1.75f;
        [Tooltip("Flying self-destruct drone: maximum cruise height above ground.")]
        public float flyHeightMax = 5f;
        [Tooltip("Flying self-destruct drone: minimum cruise height. Each drone picks randomly between min and max.")]
        public float flyHeightMin = 2f;
        [Tooltip("Flying self-destruct drone: air speed (m/s). 0 = use moveSpeed.")]
        public float flySpeed = 0f;
    }

    /// <summary>
    /// Graphics quality mode for low-end (e.g. Core i5 6th gen) vs high-end PCs.
    /// Applied at startup by <see cref="GraphicsQuality"/>.
    /// </summary>
    [Serializable]
    public class GraphicsConfig
    {
        [Tooltip("\"low\" = Core i5 / integrated GPU friendly. \"high\" = high-performance PCs.")]
        public string qualityMode = "high";

        [Tooltip("URP render scale in low mode (0.5–1). Lower = faster, softer image.")]
        public float lowRenderScale = 0.85f;
        [Tooltip("URP render scale in high mode.")]
        public float highRenderScale = 1f;

        [Tooltip("Realtime shadow distance (meters) in low mode.")]
        public float lowShadowDistance = 30f;
        [Tooltip("Realtime shadow distance (meters) in high mode.")]
        public float highShadowDistance = 50f;

        [Tooltip("Scales spawned combat VFX particle counts in low mode (0–1).")]
        public float lowVfxScale = 0.7f;
        [Tooltip("Scales spawned combat VFX particle counts in high mode.")]
        public float highVfxScale = 1f;

        [Tooltip("Texture mipmap limit in low mode (0 = full res, 1 = half, 2 = quarter).")]
        public int lowTextureMipBias = 0;
        [Tooltip("Texture mipmap limit in high mode.")]
        public int highTextureMipBias = 0;

        [Tooltip("Application.targetFrameRate in low mode (0 = uncapped).")]
        public int lowTargetFrameRate = 60;
        [Tooltip("Application.targetFrameRate in high mode (0 = uncapped).")]
        public int highTargetFrameRate = 60;

        [Tooltip("In low mode, strip realtime shadows from scene lights.")]
        public bool lowDisableLightShadows = false;
        [Tooltip("In low mode, swap URP Lit materials to Simple Lit for cheaper shading.")]
        public bool lowUseSimpleLit = false;

        public bool IsLowMode()
        {
            if (string.IsNullOrWhiteSpace(qualityMode)) return false;
            return string.Equals(qualityMode.Trim(), "low", StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    /// Runtime settings loaded from StreamingAssets/config.json.
    /// The file is read once per play session; edit it and restart play mode (or the built game) to apply changes.
    /// </summary>
    [Serializable]
    public class GameConfig
    {
        public const string FileName = "config.json";

        public GraphicsConfig graphics = new GraphicsConfig();
        public EnemySpawnConfig enemySpawn = new EnemySpawnConfig();
        public PlayerConfig player = new PlayerConfig();
        public CameraConfig camera = new CameraConfig();
        public BossConfig boss = new BossConfig();
        [Tooltip("Multiplies every enemy attack (bullets, boss rockets, self-destruct blast). 1 = unchanged.")]
        public float enemyAttackMultiplier = 1f;
        [Tooltip("Per-boss hit counts keyed by EnemyAI.enemyTypeId. Falls back to boss.hitsToKill.")]
        public BossHitCountEntry[] bossHitCounts =
        {
            new BossHitCountEntry { enemyTypeId = "Boss", hitsToKill = 20 }
        };
        public EnemyAccuracyConfig enemyAccuracy = new EnemyAccuracyConfig();
        public EnemyTypeConfig[] enemyTypes =
        {
            new EnemyTypeConfig { id = "Handgun01", bulletDamage = 2f, fireRate = 3.5f, moveSpeed = 3f, burstMin = 1, burstMax = 6, pauseBetweenBursts = 0.7f, spawnWeight = 0.35f },
            new EnemyTypeConfig { id = "Handgun02", bulletDamage = 1.5f, fireRate = 5f, moveSpeed = 4.2f, burstMin = 2, burstMax = 8, pauseBetweenBursts = 0.55f },
            new EnemyTypeConfig { id = "Handgun03", bulletDamage = 3f, fireRate = 2.2f, moveSpeed = 2.5f, burstMin = 1, burstMax = 4, pauseBetweenBursts = 0.9f },
            new EnemyTypeConfig { id = "Handgun04", bulletDamage = 2f, fireRate = 3.5f, moveSpeed = 2.8f, burstMin = 1, burstMax = 6, pauseBetweenBursts = 0.75f },
            // Boss bulletDamage is total damage for one volley (split across projectilesPerShot rockets).
            new EnemyTypeConfig { id = "Boss", maxHealth = 20f, bulletDamage = 10f, fireRate = 4f, moveSpeed = 2.4f, burstMin = 2, burstMax = 7, pauseBetweenBursts = 0.7f, spawnWeight = 0f },
            // Self-destruct Ironclad: 1 HP (one-shot); bulletDamage = explosion damage; spawnWeight 0 (own spawn schedule).
            new EnemyTypeConfig { id = "SelfDestruct", maxHealth = 1f, bulletDamage = 12f, fireRate = 1f, moveSpeed = 4.5f, burstMin = 1, burstMax = 1, pauseBetweenBursts = 1f, spawnWeight = 0f, preferredDistanceMin = 2f, preferredDistanceMax = 6f, explodeRadius = 6f, explodeDistance = 1.75f },
            new EnemyTypeConfig { id = "SelfDestructDrone", maxHealth = 1f, bulletDamage = 12f, fireRate = 1f, moveSpeed = 7f, burstMin = 1, burstMax = 1, pauseBetweenBursts = 1f, spawnWeight = 0f, preferredDistanceMin = 2f, preferredDistanceMax = 6f, explodeRadius = 6f, explodeDistance = 2f, flyHeightMin = 2.5f, flyHeightMax = 5f, flySpeed = 7f },
            // Round Tools scheduled combat robots (spawnWeight 0 — own equal-interval schedule).
            new EnemyTypeConfig { id = "ACS17_AutoCannon", maxHealth = 3f, bulletDamage = 3f, bulletSpeed = 55f, fireRate = 4f, moveSpeed = 2.6f, burstMin = 3, burstMax = 8, pauseBetweenBursts = 0.85f, spawnWeight = 0f, preferredDistanceMin = 12f, preferredDistanceMax = 26f },
            new EnemyTypeConfig { id = "ACS17_LightningGun", maxHealth = 3f, bulletDamage = 3.5f, bulletSpeed = 60f, fireRate = 3.2f, moveSpeed = 2.5f, burstMin = 2, burstMax = 6, pauseBetweenBursts = 0.9f, spawnWeight = 0f, preferredDistanceMin = 12f, preferredDistanceMax = 26f },
            new EnemyTypeConfig { id = "LGT_LightningGun", maxHealth = 3f, bulletDamage = 4f, bulletSpeed = 58f, fireRate = 2.8f, moveSpeed = 2.3f, burstMin = 2, burstMax = 5, pauseBetweenBursts = 1f, spawnWeight = 0f, preferredDistanceMin = 14f, preferredDistanceMax = 28f },
            new EnemyTypeConfig { id = "RLV_LightningGun", maxHealth = 3f, bulletDamage = 4f, bulletSpeed = 58f, fireRate = 2.6f, moveSpeed = 2.4f, burstMin = 2, burstMax = 5, pauseBetweenBursts = 1f, spawnWeight = 0f, preferredDistanceMin = 14f, preferredDistanceMax = 28f },
            new EnemyTypeConfig { id = "Tank_Cannon", maxHealth = 4f, bulletDamage = 5f, bulletSpeed = 50f, fireRate = 1.6f, moveSpeed = 2f, burstMin = 1, burstMax = 3, pauseBetweenBursts = 1.2f, spawnWeight = 0f, preferredDistanceMin = 16f, preferredDistanceMax = 30f },
            new EnemyTypeConfig { id = "Tank_GoussGun", maxHealth = 4f, bulletDamage = 4.5f, bulletSpeed = 70f, fireRate = 2.2f, moveSpeed = 2f, burstMin = 2, burstMax = 4, pauseBetweenBursts = 1.1f, spawnWeight = 0f, preferredDistanceMin = 16f, preferredDistanceMax = 30f }
        };

        public static readonly string[] ScheduledRobotTypeIds =
        {
            "ACS17_AutoCannon",
            "ACS17_LightningGun",
            "LGT_LightningGun",
            "RLV_LightningGun",
            "Tank_Cannon",
            "Tank_GoussGun"
        };

        public static bool IsScheduledRobotType(string enemyTypeId)
        {
            if (string.IsNullOrEmpty(enemyTypeId)) return false;
            for (int i = 0; i < ScheduledRobotTypeIds.Length; i++)
            {
                if (string.Equals(ScheduledRobotTypeIds[i], enemyTypeId, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        static GameConfig s_Current;

        public static GameConfig Current => s_Current ??= Load();

        public static string FilePath => Path.Combine(Application.streamingAssetsPath, FileName);

        public static GameConfig Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    var config = JsonUtility.FromJson<GameConfig>(File.ReadAllText(FilePath));
                    if (config != null)
                    {
                        config.graphics ??= new GraphicsConfig();
                        config.enemyTypes ??= Array.Empty<EnemyTypeConfig>();
                        config.NormalizeBossHitCounts();
                        return config;
                    }
                }
                Debug.LogWarning($"[GameConfig] {FilePath} not found, using defaults.");
            }
            catch (Exception e)
            {
                Debug.LogError($"[GameConfig] Failed to read {FilePath}: {e.Message}. Using defaults.");
            }
            return new GameConfig();
        }

        public static void Reload() => s_Current = Load();

        /// <summary>Writes config.json and reloads the in-memory cache.</summary>
        public static void Save(GameConfig config)
        {
            if (config == null) throw new ArgumentNullException(nameof(config));
            config.NormalizeBossHitCounts();
            var dir = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);
            File.WriteAllText(FilePath, JsonUtility.ToJson(config, true));
            s_Current = config;
            Debug.Log($"[GameConfig] Saved {FilePath}");
        }

        public EnemyTypeConfig GetEnemyType(string id)
        {
            foreach (var type in enemyTypes)
                if (string.Equals(type.id, id, StringComparison.OrdinalIgnoreCase))
                    return type;

            Debug.LogWarning($"[GameConfig] No enemyTypes entry with id '{id}', using defaults.");
            return new EnemyTypeConfig { id = id };
        }

        /// <summary>Applies <see cref="enemyAttackMultiplier"/> to a base enemy attack value.</summary>
        public float ScaleEnemyAttack(float baseDamage)
        {
            float mult = enemyAttackMultiplier > 0f ? enemyAttackMultiplier : 1f;
            return baseDamage * mult;
        }

        public int GetBossHitsToKill(string enemyTypeId)
        {
            if (!string.IsNullOrEmpty(enemyTypeId) && bossHitCounts != null)
            {
                foreach (var entry in bossHitCounts)
                {
                    if (entry == null || string.IsNullOrEmpty(entry.enemyTypeId)) continue;
                    if (string.Equals(entry.enemyTypeId, enemyTypeId, StringComparison.OrdinalIgnoreCase))
                        return Mathf.Max(1, entry.hitsToKill);
                }
            }

            return Mathf.Max(1, boss != null ? boss.hitsToKill : 20);
        }

        public void SetBossHitsToKill(string enemyTypeId, int hitsToKill)
        {
            if (string.IsNullOrWhiteSpace(enemyTypeId)) enemyTypeId = boss != null ? boss.enemyTypeId : "Boss";
            hitsToKill = Mathf.Max(1, hitsToKill);

            var list = new System.Collections.Generic.List<BossHitCountEntry>();
            if (bossHitCounts != null)
            {
                foreach (var entry in bossHitCounts)
                    if (entry != null && !string.IsNullOrEmpty(entry.enemyTypeId))
                        list.Add(entry);
            }

            bool found = false;
            for (int i = 0; i < list.Count; i++)
            {
                if (!string.Equals(list[i].enemyTypeId, enemyTypeId, StringComparison.OrdinalIgnoreCase)) continue;
                list[i].hitsToKill = hitsToKill;
                found = true;
                break;
            }
            if (!found) list.Add(new BossHitCountEntry { enemyTypeId = enemyTypeId, hitsToKill = hitsToKill });
            bossHitCounts = list.ToArray();

            if (boss != null && string.Equals(boss.enemyTypeId, enemyTypeId, StringComparison.OrdinalIgnoreCase))
                boss.hitsToKill = hitsToKill;

            // Keep the matching enemyTypes maxHealth in sync for tooling that reads it.
            SetEnemyTypeMaxHealth(enemyTypeId, hitsToKill);
        }

        /// <summary>Shots required to kill a Round Tools scheduled combat robot. Stored as enemyTypes.maxHealth.</summary>
        public int GetScheduledRobotHitsToKill(string enemyTypeId)
        {
            var type = GetEnemyType(enemyTypeId);
            return Mathf.Max(1, Mathf.RoundToInt(type.maxHealth));
        }

        public void SetScheduledRobotHitsToKill(string enemyTypeId, int hitsToKill)
        {
            if (string.IsNullOrWhiteSpace(enemyTypeId)) return;
            SetEnemyTypeMaxHealth(enemyTypeId, Mathf.Max(1, hitsToKill));
        }

        void SetEnemyTypeMaxHealth(string enemyTypeId, int hitsToKill)
        {
            hitsToKill = Mathf.Max(1, hitsToKill);
            if (enemyTypes == null) return;
            foreach (var type in enemyTypes)
            {
                if (type == null) continue;
                if (string.Equals(type.id, enemyTypeId, StringComparison.OrdinalIgnoreCase))
                    type.maxHealth = hitsToKill;
            }
        }

        void NormalizeBossHitCounts()
        {
            if (boss == null) boss = new BossConfig();
            if (bossHitCounts == null || bossHitCounts.Length == 0)
            {
                bossHitCounts = new[]
                {
                    new BossHitCountEntry
                    {
                        enemyTypeId = string.IsNullOrEmpty(boss.enemyTypeId) ? "Boss" : boss.enemyTypeId,
                        hitsToKill = Mathf.Max(1, boss.hitsToKill)
                    }
                };
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetOnPlay() => s_Current = null;
    }
}
