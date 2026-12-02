using System;
using System.Collections.Generic;
using UnityEngine;

namespace FPSGame
{
    [Serializable]
    public class RoundEntry
    {
        [Tooltip("Zone this round belongs to. Add another ID to expose a new zone in the menu.")]
        public string zoneId = "Zone 1";
        [Tooltip("Optional mission description shown in the menu.")]
        public string description = "Survive the assault. Defeat the commander.";

        [Tooltip("Label shown on the main menu button.")]
        public string displayName = "Round 1";
        [Tooltip("Asset path, e.g. Assets/Game/Scenes/Round 1.unity")]
        public string scenePath;
        [Tooltip("Build-settings scene name used by SceneManager.LoadScene.")]
        public string sceneName;

        [Tooltip("When false, this round has no boss. Clear the fixed enemy quota to win.")]
        public bool hasBoss = true;
        [Tooltip("With boss: combat seconds until the boss appears. Ignored when hasBoss is false. 0 = use config.json defaults.")]
        public float timeLimitSeconds = 0f;
        [Tooltip("No-boss rounds only: total normal enemies to spawn (all can be alive at once). Ignored when hasBoss is true.")]
        public int enemySpawnCount = 12;

        [Tooltip("Boss rounds only: when true, spawn normal handgun enemies. No-boss rounds always spawn normals.")]
        public bool spawnNormalEnemies = true;
        [Tooltip("When true, this round spawns ground self-destruct Ironclad robots on the per-minute cadence.")]
        public bool spawnSelfDestruct = true;
        [Tooltip("When true, this round spawns flying self-destruct drones.")]
        public bool spawnDrones;
        [Tooltip("How many drones to spawn this round (only used when spawnDrones is true).")]
        [Range(1, 20)]
        public int droneSpawnCount = 3;

        [Header("Scheduled combat robots (Round Tools)")]
        [Tooltip("ACS17 AutoCannon units to spawn this round (0 = none).")]
        [Range(0, 20)]
        public int acs17AutoCannonCount;
        [Tooltip("ACS17 LightningGun units to spawn this round (0 = none).")]
        [Range(0, 20)]
        public int acs17LightningGunCount;
        [Tooltip("LGT LightningGun units to spawn this round (0 = none).")]
        [Range(0, 20)]
        public int lgtLightningGunCount;
        [Tooltip("RLV LightningGun units to spawn this round (0 = none).")]
        [Range(0, 20)]
        public int rlvLightningGunCount;
        [Tooltip("Tank Cannon units to spawn this round (0 = none).")]
        [Range(0, 20)]
        public int tankCannonCount;
        [Tooltip("Tank Gauss Gun units to spawn this round (0 = none).")]
        [Range(0, 20)]
        public int tankGoussGunCount;

        public int TotalScheduledRobotCount =>
            Mathf.Max(0, acs17AutoCannonCount)
            + Mathf.Max(0, acs17LightningGunCount)
            + Mathf.Max(0, lgtLightningGunCount)
            + Mathf.Max(0, rlvLightningGunCount)
            + Mathf.Max(0, tankCannonCount)
            + Mathf.Max(0, tankGoussGunCount);

        public const float DefaultSnowIntensity = 0.55f;
        public const float DefaultRainIntensity = 0.60f;
        public const float DefaultCloudIntensity = 0.70f;
        public const float DefaultFogIntensity = 0.55f;

        [Header("Weather (multi-select)")]
        [Tooltip("Soft falling snow across the battlefield.")]
        public bool weatherSnow;
        [Range(0.05f, 1f)]
        [Tooltip("How heavy the snow is (0.05 light … 1 blizzard). Default 0.55.")]
        public float weatherSnowIntensity = DefaultSnowIntensity;
        [Tooltip("Rain across the battlefield.")]
        public bool weatherRain;
        [Range(0.05f, 1f)]
        [Tooltip("How heavy the rain is (0.05 drizzle … 1 downpour). Default 0.60.")]
        public float weatherRainIntensity = DefaultRainIntensity;
        [Tooltip("Rain ambient clip: 0 = rain1.mp3, 1 = rain2.mp3.")]
        [Range(0, 1)]
        public int weatherRainAudio;
        [Tooltip("Dark heavy clouds overhead.")]
        public bool weatherDarkClouds;
        [Range(0.05f, 1f)]
        [Tooltip("How heavy the cloud cover is. Default 0.70.")]
        public float weatherCloudIntensity = DefaultCloudIntensity;
        [Tooltip("Fog haze around the player.")]
        public bool weatherFog;
        [Range(0.05f, 1f)]
        [Tooltip("How heavy the fog is. Default 0.55.")]
        public float weatherFogIntensity = DefaultFogIntensity;

        public bool HasAnyWeather => weatherSnow || weatherRain || weatherDarkClouds || weatherFog;

        public float SnowIntensity => weatherSnow ? ClampIntensity(weatherSnowIntensity, DefaultSnowIntensity) : 0f;
        public float RainIntensity => weatherRain ? ClampIntensity(weatherRainIntensity, DefaultRainIntensity) : 0f;
        public float CloudIntensity => weatherDarkClouds ? ClampIntensity(weatherCloudIntensity, DefaultCloudIntensity) : 0f;
        public float FogIntensity => weatherFog ? ClampIntensity(weatherFogIntensity, DefaultFogIntensity) : 0f;

        static float ClampIntensity(float value, float fallback)
        {
            if (value <= 0.001f) return fallback;
            return Mathf.Clamp(value, 0.05f, 1f);
        }

        public bool MatchesPath(string path)
        {
            if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(scenePath)) return false;
            return string.Equals(scenePath.Replace('\\', '/'), path.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase);
        }

        public bool MatchesSceneName(string name)
        {
            if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(sceneName)) return false;
            return string.Equals(sceneName, name, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    /// Ordered list of playable rounds shown on the main menu.
    /// Edited by the Round Tools window when you click "Add this round to Main Menu".
    /// Loaded at runtime from Resources (<see cref="ResourcesName"/>).
    /// </summary>
    [CreateAssetMenu(menuName = "FPSGame/Round Catalog", fileName = "RoundCatalog")]
    public class RoundCatalog : ScriptableObject
    {
        public const string AssetPath = "Assets/Game/Resources/RoundCatalog.asset";
        public const string ResourcesName = "RoundCatalog";

        [Tooltip("Zones displayed even before rounds are registered.")]
        public List<string> zones = new List<string> { "Zone 1", "Zone 2" };
        public List<RoundEntry> rounds = new List<RoundEntry>();

        public static string NormalizeZone(string zoneId) => string.IsNullOrWhiteSpace(zoneId) ? "Zone 1" : zoneId.Trim();

        public List<string> GetZones()
        {
            var result = new List<string>();
            if (zones != null)
                foreach (var zone in zones)
                    if (!string.IsNullOrWhiteSpace(zone) && !result.Contains(NormalizeZone(zone))) result.Add(NormalizeZone(zone));
            if (rounds != null)
                foreach (var round in rounds)
                    if (round != null && !result.Contains(NormalizeZone(round.zoneId))) result.Add(NormalizeZone(round.zoneId));
            return result;
        }

        public List<RoundEntry> GetRounds(string zoneId)
        {
            var result = new List<RoundEntry>();
            if (rounds == null) return result;
            foreach (var round in rounds)
                if (round != null && NormalizeZone(round.zoneId) == NormalizeZone(zoneId) && !result.Exists(r => r.MatchesPath(round.scenePath))) result.Add(round);
            return result;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetCache() => s_Cached = null;

        static RoundCatalog s_Cached;

        public static RoundCatalog Load()
        {
            if (s_Cached != null) return s_Cached;
            s_Cached = Resources.Load<RoundCatalog>(ResourcesName);
            return s_Cached;
        }

        public bool ContainsScenePath(string scenePath)
        {
            if (string.IsNullOrEmpty(scenePath)) return false;
            foreach (var r in rounds)
                if (r != null && r.MatchesPath(scenePath)) return true;
            return false;
        }

        public RoundEntry FindByPath(string scenePath)
        {
            foreach (var r in rounds)
                if (r != null && r.MatchesPath(scenePath)) return r;
            return null;
        }

        public RoundEntry FindBySceneName(string sceneName)
        {
            foreach (var r in rounds)
                if (r != null && r.MatchesSceneName(sceneName)) return r;
            return null;
        }

        public int IndexOfSceneName(string sceneName)
        {
            for (int i = 0; i < rounds.Count; i++)
                if (rounds[i] != null && rounds[i].MatchesSceneName(sceneName))
                    return i;
            return -1;
        }

        /// <summary>Next round after <paramref name="sceneName"/>, or null if this is the last / unknown.</summary>
        public RoundEntry GetNextRound(string sceneName)
        {
            if (rounds == null) return null;
            int i = rounds.FindIndex(r => r != null && (r.MatchesPath(sceneName) || r.MatchesSceneName(sceneName)));
            if (i < 0) return null;
            for (int next = i + 1; next < rounds.Count; next++)
                if (rounds[next] != null && !rounds[next].MatchesPath(rounds[i].scenePath) && NormalizeZone(rounds[next].zoneId) == NormalizeZone(rounds[i].zoneId))
                    return rounds[next];
            return null;
        }

        /// <summary>Next round, wrapping to the first entry after the last round.</summary>
        public RoundEntry GetNextRoundLooping(string sceneName)
        {
            if (rounds == null || rounds.Count == 0) return null;
            int i = IndexOfSceneName(sceneName);
            if (i < 0) return rounds[0];
            int next = (i + 1) % rounds.Count;
            return rounds[next];
        }
    }
}
