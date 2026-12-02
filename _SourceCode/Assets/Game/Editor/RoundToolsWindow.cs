using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using FPSGame;

namespace FPSGame.EditorTools
{
    /// <summary>
    /// Registers the active round scene on the main menu. The Add button disables itself once that scene is listed.
    /// </summary>
    public class RoundToolsWindow : EditorWindow
    {
        public const string MainMenuScenePath = "Assets/Game/Scenes/MainMenu.unity";
        public const string Round1ScenePath = FPSGameSetup.ScenePath;

        string m_DisplayName = "Round 1";
        string m_ZoneId = "Zone 1";
        string m_Description = "Survive the assault. Defeat the commander.";
        bool m_HasBoss = true;
        float m_TimeLimitSeconds = 180f;
        int m_EnemySpawnCount = 12;
        bool m_SpawnNormalEnemies = true;
        bool m_SpawnSelfDestruct = true;
        bool m_SpawnDrones;
        int m_DroneSpawnCount = 3;
        int m_Acs17AutoCannonCount;
        int m_Acs17LightningGunCount;
        int m_LgtLightningGunCount;
        int m_RlvLightningGunCount;
        int m_TankCannonCount;
        int m_TankGoussGunCount;
        bool m_WeatherSnow;
        float m_WeatherSnowIntensity = RoundEntry.DefaultSnowIntensity;
        bool m_WeatherRain;
        float m_WeatherRainIntensity = RoundEntry.DefaultRainIntensity;
        int m_WeatherRainAudio; // 0 = rain1, 1 = rain2
        bool m_WeatherDarkClouds;
        float m_WeatherCloudIntensity = RoundEntry.DefaultCloudIntensity;
        bool m_WeatherFog;
        float m_WeatherFogIntensity = RoundEntry.DefaultFogIntensity;
        int m_BossHitsToKill = 20;
        string m_BossTypeId = "Boss";
        readonly int[] m_ScheduledRobotHitsToKill = { 3, 3, 3, 3, 4, 4 };
        static readonly string[] s_ScheduledRobotLabels =
        {
            "ACS17 AutoCannon",
            "ACS17 LightningGun",
            "LGT LightningGun",
            "RLV LightningGun",
            "Tank Cannon",
            "Tank Gauss Gun",
        };
        int m_BattlefieldFireCount = BattlefieldFires.DefaultCount;
        float m_EnemyAttackMultiplier = 1f;
        float m_SpawnWeight01 = 0.35f;
        float m_SpawnWeight02 = 1f;
        float m_SpawnWeight03 = 0.8f;
        float m_SpawnWeight04 = 0.8f;
        int m_GraphicsQualityIndex; // 0 = high, 1 = low
        Vector2 m_Scroll;
        Vector2 m_RegisteredScroll;
        static readonly string[] s_GraphicsQualityLabels = { "high (high-performance PCs)", "low (Core i5 6th / integrated GPU)" };

        static readonly string[] s_HandgunIds = { "Handgun01", "Handgun02", "Handgun03", "Handgun04" };

        struct BossPrefabOption
        {
            public string Label;
            public string PrefabPath;
        }

        static readonly BossPrefabOption[] s_BossPrefabOptions =
        {
            new BossPrefabOption
            {
                Label = "Obliterator Orange",
                PrefabPath = "Assets/Game/Prefabs/Enemies/Boss_Obliterator_Teal.prefab",
            },
            new BossPrefabOption
            {
                Label = "Obliterator Crimson",
                PrefabPath = "Assets/Game/Prefabs/Enemies/Boss_Obliterator_Crimson.prefab",
            },
            new BossPrefabOption
            {
                Label = "Obliterator Blue",
                PrefabPath = "Assets/Game/Prefabs/Enemies/Boss_Obliterator_Violet.prefab",
            },
            new BossPrefabOption
            {
                Label = "Obliterator Lime",
                PrefabPath = "Assets/Game/Prefabs/Enemies/Boss_Obliterator_Lime.prefab",
            },
        };

        [MenuItem("FPSGame/Round Tools", priority = 5)]
        public static void Open()
        {
            var window = GetWindow<RoundToolsWindow>("Round Tools");
            window.minSize = new Vector2(980f, 420f);
        }

        [MenuItem("FPSGame/Create / Open Main Menu Scene", priority = 6)]
        public static void CreateMainMenuSceneMenu()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            EnsureMainMenuScene(openAfterCreate: true);
        }

        [MenuItem("FPSGame/Remove Active Round From Main Menu", priority = 7)]
        public static void RemoveActiveRoundMenu()
        {
            RemoveActiveRound(LoadOrCreateCatalog());
        }

        [MenuItem("FPSGame/Remove Active Round From Main Menu", true)]
        public static bool RemoveActiveRoundMenuValidate()
        {
            var path = SceneManager.GetActiveScene().path;
            if (string.IsNullOrEmpty(path) || PathsEqual(path, MainMenuScenePath)) return false;
            var catalog = AssetDatabase.LoadAssetAtPath<RoundCatalog>(RoundCatalog.AssetPath);
            return catalog != null && catalog.ContainsScenePath(path);
        }

        void OnEnable()
        {
            RefreshSuggestedName();
            LoadCombatConfigFields();
            ReloadScheduledRobotHitsFromConfig();
        }

        void OnFocus()
        {
            RefreshSuggestedName();
            LoadCombatConfigFields();
            ReloadScheduledRobotHitsFromConfig();
        }

        void OnGUI()
        {
            m_Scroll = EditorGUILayout.BeginScrollView(m_Scroll);

            var catalog = LoadOrCreateCatalog();
            var scene = SceneManager.GetActiveScene();
            var path = scene.path;
            bool isMainMenu = PathsEqual(path, MainMenuScenePath);
            bool alreadyAdded = !string.IsNullOrEmpty(path) && catalog.ContainsScenePath(path);
            bool canAdd = !isMainMenu && !string.IsNullOrEmpty(path) && scene.IsValid() && !alreadyAdded;
            bool canRemove = !isMainMenu && alreadyAdded;

            float colWidth = Mathf.Max(280f, (position.width - 36f) / 3f);

            EditorGUILayout.Space(4);
            EditorGUILayout.BeginHorizontal();

            // —— Column 1: Main Menu / rounds ——
            EditorGUILayout.BeginVertical(GUILayout.Width(colWidth));
            DrawMainMenuRoundsColumn(catalog, scene, path, isMainMenu, alreadyAdded, canAdd, canRemove);
            EditorGUILayout.Space(6);
            DrawRegisteredList(catalog);
            EditorGUILayout.EndVertical();

            EditorGUILayout.Space(6);

            // —— Column 2: this round + scene tools ——
            EditorGUILayout.BeginVertical(GUILayout.Width(colWidth));
            DrawRoundGameplaySection(catalog, path, isMainMenu);
            EditorGUILayout.Space(6);
            DrawQuickActionsColumn(catalog);
            EditorGUILayout.Space(6);
            DrawSceneFixupsColumn(isMainMenu);
            EditorGUILayout.Space(6);
            DrawBattlefieldFiresSection(isMainMenu);
            EditorGUILayout.EndVertical();

            EditorGUILayout.Space(6);

            // —— Column 3: global combat / graphics config ——
            EditorGUILayout.BeginVertical(GUILayout.Width(colWidth));
            DrawGraphicsQualitySection();
            EditorGUILayout.Space(6);
            DrawEnemyAttackMultiplierSection();
            EditorGUILayout.Space(6);
            DrawEnemySpawnProbabilitySection();
            EditorGUILayout.Space(6);
            DrawBossHitCountSection();
            EditorGUILayout.Space(6);
            DrawScheduledRobotHitsSection();
            EditorGUILayout.EndVertical();

            EditorGUILayout.EndHorizontal();
            EditorGUILayout.EndScrollView();
        }

        void DrawMainMenuRoundsColumn(
            RoundCatalog catalog, Scene scene, string path,
            bool isMainMenu, bool alreadyAdded, bool canAdd, bool canRemove)
        {
            EditorGUILayout.LabelField("Main Menu / Rounds", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Active scene", string.IsNullOrEmpty(path) ? "(unsaved)" : Path.GetFileNameWithoutExtension(path));
            m_DisplayName = EditorGUILayout.TextField("Display name", m_DisplayName);
            var availableZones = catalog.GetZones();
            int zoneIndex = availableZones.IndexOf(m_ZoneId);
            var choices = availableZones.Concat(new[] { "New zone..." }).ToArray();
            int chosen = EditorGUILayout.Popup("Zone", zoneIndex >= 0 ? zoneIndex : availableZones.Count, choices);
            if (chosen < availableZones.Count) m_ZoneId = availableZones[chosen];
            m_ZoneId = EditorGUILayout.TextField("Zone ID / new zone", m_ZoneId);
            EditorGUILayout.LabelField("Mission description");
            m_Description = EditorGUILayout.TextArea(m_Description, GUILayout.MinHeight(36), GUILayout.MaxHeight(48));
            var registered = catalog.FindByPath(path);
            using (new EditorGUI.DisabledScope(registered == null))
                if (GUILayout.Button("Save mission / zone changes"))
                    AddActiveRound(catalog, m_DisplayName, m_ZoneId, m_Description);

            using (new EditorGUI.DisabledScope(true))
                EditorGUILayout.IntField("Rounds on Main Menu", catalog.rounds.Count);

            EditorGUILayout.BeginHorizontal();
            using (new EditorGUI.DisabledScope(!canAdd))
            {
                var label = alreadyAdded ? "On Menu" : "Add to Menu";
                if (GUILayout.Button(label, GUILayout.Height(26)))
                    AddActiveRound(catalog, m_DisplayName.Trim(), m_ZoneId, m_Description);
            }
            using (new EditorGUI.DisabledScope(!canRemove))
            {
                var prev = GUI.backgroundColor;
                if (canRemove) GUI.backgroundColor = new Color(0.85f, 0.35f, 0.3f);
                if (GUILayout.Button("Remove", GUILayout.Height(26)))
                    RemoveActiveRound(catalog);
                GUI.backgroundColor = prev;
            }
            EditorGUILayout.EndHorizontal();

            if (isMainMenu)
                EditorGUILayout.HelpBox("Open a round scene to add/remove.", MessageType.None);
            else if (string.IsNullOrEmpty(path))
                EditorGUILayout.HelpBox("Save the scene before adding it.", MessageType.Warning);
            else if (alreadyAdded)
                EditorGUILayout.HelpBox($"Registered as \"{catalog.FindByPath(path)?.displayName}\".", MessageType.None);
        }

        void DrawQuickActionsColumn(RoundCatalog catalog)
        {
            EditorGUILayout.LabelField("Quick actions", EditorStyles.boldLabel);
            if (GUILayout.Button("Open Main Menu scene"))
            {
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                EnsureMainMenuScene(openAfterCreate: true);
            }

            if (GUILayout.Button("Open Round 1 scene"))
            {
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                EditorSceneManager.OpenScene(Round1ScenePath, OpenSceneMode.Single);
            }

            if (GUILayout.Button("Ensure Round 1 is on Main Menu"))
                EnsureRound1Registered(catalog);
        }

        void DrawSceneFixupsColumn(bool isMainMenu)
        {
            EditorGUILayout.LabelField("Scene fixups", EditorStyles.boldLabel);
            bool canSnap = !isMainMenu && (
                GameObject.Find("User-Position") != null
                || Object.FindAnyObjectByType<FPSGame.EnemySpawnPoint>(FindObjectsInactive.Include) != null
                || Object.FindAnyObjectByType<FPSGame.BossSpawnPoint>(FindObjectsInactive.Include) != null
                || Object.FindAnyObjectByType<FPSGame.EnemyAI>(FindObjectsInactive.Include) != null);
            using (new EditorGUI.DisabledScope(!canSnap))
            {
                if (GUILayout.Button("Snap All To Ground", GUILayout.Height(28)))
                    FPSGameSetup.SnapAllToGround();
            }
        }

        void LoadCombatConfigFields()
        {
            var config = GameConfig.Load();
            m_EnemyAttackMultiplier = config.enemyAttackMultiplier > 0f ? config.enemyAttackMultiplier : 1f;
            m_SpawnWeight01 = GetSpawnWeight(config, "Handgun01", 0.35f);
            m_SpawnWeight02 = GetSpawnWeight(config, "Handgun02", 1f);
            m_SpawnWeight03 = GetSpawnWeight(config, "Handgun03", 0.8f);
            m_SpawnWeight04 = GetSpawnWeight(config, "Handgun04", 0.8f);
            var g = config.graphics ?? new GraphicsConfig();
            m_GraphicsQualityIndex = g.IsLowMode() ? 1 : 0;
        }

        void DrawGraphicsQualitySection()
        {
            EditorGUILayout.LabelField("Graphics quality", EditorStyles.boldLabel);
            m_GraphicsQualityIndex = EditorGUILayout.Popup("qualityMode", m_GraphicsQualityIndex, s_GraphicsQualityLabels);
            EditorGUILayout.HelpBox("Restart Play Mode after saving.", MessageType.None);
            if (GUILayout.Button("Save Graphics Quality Mode", GUILayout.Height(26)))
                SaveGraphicsQualityMode();
        }

        void SaveGraphicsQualityMode()
        {
            var config = GameConfig.Load();
            config.graphics ??= new GraphicsConfig();
            config.graphics.qualityMode = m_GraphicsQualityIndex == 1 ? GraphicsQuality.LowMode : GraphicsQuality.HighMode;
            GameConfig.Save(config);
            if (Application.isPlaying)
                GraphicsQuality.ApplyFromConfig();
            EditorUtility.DisplayDialog(
                "Graphics Quality",
                $"Saved graphics.qualityMode = \"{config.graphics.qualityMode}\"\nto {GameConfig.FilePath}\n\nRestart Play Mode if it was not already playing.",
                "OK");
        }

        static float GetSpawnWeight(GameConfig config, string id, float fallback)
        {
            if (config?.enemyTypes == null) return fallback;
            foreach (var type in config.enemyTypes)
            {
                if (type != null && string.Equals(type.id, id, System.StringComparison.OrdinalIgnoreCase))
                    return Mathf.Max(0f, type.spawnWeight);
            }
            return fallback;
        }

        void DrawEnemyAttackMultiplierSection()
        {
            EditorGUILayout.LabelField("Enemy attack multiplier", EditorStyles.boldLabel);
            m_EnemyAttackMultiplier = Mathf.Max(0f, EditorGUILayout.FloatField("enemyAttackMultiplier", m_EnemyAttackMultiplier));
            if (GUILayout.Button("Save Attack Multiplier", GUILayout.Height(26)))
                SaveEnemyAttackMultiplier();
        }

        void DrawEnemySpawnProbabilitySection()
        {
            EditorGUILayout.LabelField("Spawn probability (Handgun 1–4)", EditorStyles.boldLabel);
            m_SpawnWeight01 = Mathf.Max(0f, EditorGUILayout.FloatField("Handgun01", m_SpawnWeight01));
            m_SpawnWeight02 = Mathf.Max(0f, EditorGUILayout.FloatField("Handgun02", m_SpawnWeight02));
            m_SpawnWeight03 = Mathf.Max(0f, EditorGUILayout.FloatField("Handgun03", m_SpawnWeight03));
            m_SpawnWeight04 = Mathf.Max(0f, EditorGUILayout.FloatField("Handgun04", m_SpawnWeight04));
            float sum = m_SpawnWeight01 + m_SpawnWeight02 + m_SpawnWeight03 + m_SpawnWeight04;
            if (sum > 0.0001f)
            {
                EditorGUILayout.LabelField(
                    $"01:{m_SpawnWeight01 / sum:P0}  02:{m_SpawnWeight02 / sum:P0}  03:{m_SpawnWeight03 / sum:P0}  04:{m_SpawnWeight04 / sum:P0}");
            }
            if (GUILayout.Button("Save Spawn Probabilities", GUILayout.Height(26)))
                SaveEnemySpawnProbabilities();
        }

        void SaveEnemyAttackMultiplier()
        {
            var config = GameConfig.Load();
            config.enemyAttackMultiplier = Mathf.Max(0f, m_EnemyAttackMultiplier);
            GameConfig.Save(config);
            EditorUtility.DisplayDialog(
                "Enemy Attack Multiplier",
                $"Saved enemyAttackMultiplier = {config.enemyAttackMultiplier:0.###}\nto {GameConfig.FilePath}",
                "OK");
        }

        void SaveEnemySpawnProbabilities()
        {
            var config = GameConfig.Load();
            float[] weights = { m_SpawnWeight01, m_SpawnWeight02, m_SpawnWeight03, m_SpawnWeight04 };
            for (int i = 0; i < s_HandgunIds.Length; i++)
            {
                var type = config.GetEnemyType(s_HandgunIds[i]);
                type.spawnWeight = Mathf.Max(0f, weights[i]);
                // Ensure the returned default (if missing) is written into the array.
                EnsureEnemyTypeInConfig(config, type);
            }
            GameConfig.Save(config);
            EditorUtility.DisplayDialog(
                "Enemy Spawn Probabilities",
                $"Saved Handgun01–04 spawnWeight to\n{GameConfig.FilePath}\n\n" +
                $"01={m_SpawnWeight01:0.##}, 02={m_SpawnWeight02:0.##}, 03={m_SpawnWeight03:0.##}, 04={m_SpawnWeight04:0.##}",
                "OK");
        }

        static void EnsureEnemyTypeInConfig(GameConfig config, EnemyTypeConfig type)
        {
            if (config.enemyTypes == null)
            {
                config.enemyTypes = new[] { type };
                return;
            }
            for (int i = 0; i < config.enemyTypes.Length; i++)
            {
                if (config.enemyTypes[i] != null
                    && string.Equals(config.enemyTypes[i].id, type.id, System.StringComparison.OrdinalIgnoreCase))
                {
                    config.enemyTypes[i].spawnWeight = type.spawnWeight;
                    return;
                }
            }
            var list = new List<EnemyTypeConfig>(config.enemyTypes) { type };
            config.enemyTypes = list.ToArray();
        }

        void DrawBossHitCountSection()
        {
            EditorGUILayout.LabelField("Boss hit count", EditorStyles.boldLabel);
            UpdateBossTypeIdFromScene();
            EditorGUILayout.LabelField("Boss type", m_BossTypeId);
            m_BossHitsToKill = Mathf.Max(1, EditorGUILayout.IntField("Hits to kill", m_BossHitsToKill));
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Reload"))
                ReloadBossHitsFromConfig();
            if (GUILayout.Button("Apply Hits", GUILayout.Height(26)))
                ApplyBossHitCount();
            EditorGUILayout.EndHorizontal();
        }

        void DrawScheduledRobotHitsSection()
        {
            EditorGUILayout.LabelField("Scheduled robot hits", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "Shots required to kill each Round Tools combat robot. Applies in every round.",
                MessageType.None);
            var ids = GameConfig.ScheduledRobotTypeIds;
            int n = Mathf.Min(ids.Length, m_ScheduledRobotHitsToKill.Length);
            for (int i = 0; i < n; i++)
            {
                string label = i < s_ScheduledRobotLabels.Length ? s_ScheduledRobotLabels[i] : ids[i];
                m_ScheduledRobotHitsToKill[i] = Mathf.Max(1, EditorGUILayout.IntField(label, m_ScheduledRobotHitsToKill[i]));
            }

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Reload"))
                ReloadScheduledRobotHitsFromConfig();
            if (GUILayout.Button("Apply Hits", GUILayout.Height(26)))
                ApplyScheduledRobotHits();
            EditorGUILayout.EndHorizontal();
        }

        void ReloadScheduledRobotHitsFromConfig()
        {
            var config = GameConfig.Load();
            var ids = GameConfig.ScheduledRobotTypeIds;
            int n = Mathf.Min(ids.Length, m_ScheduledRobotHitsToKill.Length);
            for (int i = 0; i < n; i++)
                m_ScheduledRobotHitsToKill[i] = config.GetScheduledRobotHitsToKill(ids[i]);
        }

        void ApplyScheduledRobotHits()
        {
            var config = GameConfig.Load();
            EnsureScheduledRobotTypes(config);
            var ids = GameConfig.ScheduledRobotTypeIds;
            int n = Mathf.Min(ids.Length, m_ScheduledRobotHitsToKill.Length);
            for (int i = 0; i < n; i++)
                config.SetScheduledRobotHitsToKill(ids[i], m_ScheduledRobotHitsToKill[i]);
            GameConfig.Save(config);
            EditorUtility.DisplayDialog(
                "Scheduled Robot Hits",
                "Updated shots-to-kill for all scheduled combat robots in config.json.",
                "OK");
        }

        static void EnsureScheduledRobotTypes(GameConfig config)
        {
            if (config == null) return;
            foreach (var id in GameConfig.ScheduledRobotTypeIds)
            {
                bool found = false;
                if (config.enemyTypes != null)
                {
                    foreach (var type in config.enemyTypes)
                    {
                        if (type != null && string.Equals(type.id, id, System.StringComparison.OrdinalIgnoreCase))
                        {
                            found = true;
                            break;
                        }
                    }
                }
                if (found) continue;
                var defaults = new GameConfig();
                EnemyTypeConfig template = null;
                foreach (var type in defaults.enemyTypes)
                {
                    if (type != null && string.Equals(type.id, id, System.StringComparison.OrdinalIgnoreCase))
                    {
                        template = type;
                        break;
                    }
                }
                var list = new List<EnemyTypeConfig>();
                if (config.enemyTypes != null) list.AddRange(config.enemyTypes);
                list.Add(template ?? new EnemyTypeConfig { id = id, maxHealth = 3f, spawnWeight = 0f });
                config.enemyTypes = list.ToArray();
            }
        }

        void DrawBattlefieldFiresSection(bool isMainMenu)
        {
            EditorGUILayout.LabelField("Battlefield fires", EditorStyles.boldLabel);

            int placed = BattlefieldFires.CountInActiveScene();
            EditorGUILayout.LabelField("In scene", placed > 0 ? $"{placed} under '{BattlefieldFires.RootName}'" : "none");

            m_BattlefieldFireCount = EditorGUILayout.IntSlider(
                "How many", m_BattlefieldFireCount, 1, 40);

            using (new EditorGUI.DisabledScope(isMainMenu))
            {
                if (GUILayout.Button("Scatter Fires", GUILayout.Height(26)))
                {
                    BattlefieldFires.ScatterInActiveScene(m_BattlefieldFireCount);
                    Repaint();
                }

                using (new EditorGUI.DisabledScope(placed <= 0))
                {
                    if (GUILayout.Button("Snap Fires To Ground", GUILayout.Height(24)))
                    {
                        BattlefieldFires.SnapAllToGround();
                        Repaint();
                    }
                }
            }
        }

        void DrawRoundGameplaySection(RoundCatalog catalog, string path, bool isMainMenu)
        {
            EditorGUILayout.LabelField("This round gameplay", EditorStyles.boldLabel);
            using (new EditorGUI.DisabledScope(isMainMenu || string.IsNullOrEmpty(path)))
            {
                EditorGUI.BeginChangeCheck();
                m_HasBoss = EditorGUILayout.Toggle("Boss exists", m_HasBoss);
                if (EditorGUI.EndChangeCheck())
                    ApplyBossSpawnVisibility(m_HasBoss);

                // Eliminate-all rounds always need the normal-enemy quota.
                if (!m_HasBoss)
                    m_SpawnNormalEnemies = true;

                if (m_HasBoss)
                {
                    DrawBossPrefabPicker();
                    m_TimeLimitSeconds = EditorGUILayout.FloatField("Boss after (sec)", Mathf.Max(1f, m_TimeLimitSeconds));
                    m_SpawnNormalEnemies = EditorGUILayout.Toggle("Spawn normal enemies", m_SpawnNormalEnemies);
                }
                else
                {
                    m_EnemySpawnCount = Mathf.Max(1, EditorGUILayout.IntField("Enemies to spawn", m_EnemySpawnCount));
                }

                m_SpawnSelfDestruct = EditorGUILayout.Toggle("Spawn self-destruct robots", m_SpawnSelfDestruct);
                m_SpawnDrones = EditorGUILayout.Toggle("Spawn drones", m_SpawnDrones);
                using (new EditorGUI.DisabledScope(!m_SpawnDrones))
                {
                    m_DroneSpawnCount = EditorGUILayout.IntSlider("Drone count", m_DroneSpawnCount, 1, 20);
                }

                EditorGUILayout.Space(4);
                EditorGUILayout.LabelField("Scheduled combat robots", EditorStyles.miniBoldLabel);
                EditorGUILayout.HelpBox(
                    "Counts spawn on an equal-interval schedule across the mission (boss rounds: until 10s before boss; eliminate-all: estimated from enemy quota). Max 2 of these robots alive at once.",
                    MessageType.None);
                m_Acs17AutoCannonCount = EditorGUILayout.IntSlider("ACS17 AutoCannon", m_Acs17AutoCannonCount, 0, 20);
                m_Acs17LightningGunCount = EditorGUILayout.IntSlider("ACS17 LightningGun", m_Acs17LightningGunCount, 0, 20);
                m_LgtLightningGunCount = EditorGUILayout.IntSlider("LGT LightningGun", m_LgtLightningGunCount, 0, 20);
                m_RlvLightningGunCount = EditorGUILayout.IntSlider("RLV LightningGun", m_RlvLightningGunCount, 0, 20);
                m_TankCannonCount = EditorGUILayout.IntSlider("Tank Cannon", m_TankCannonCount, 0, 20);
                m_TankGoussGunCount = EditorGUILayout.IntSlider("Tank Gauss Gun", m_TankGoussGunCount, 0, 20);

                EditorGUILayout.Space(4);
                EditorGUILayout.LabelField("Weather effects", EditorStyles.miniBoldLabel);
                EditorGUILayout.HelpBox(
                    "Intensity = heaviness. Defaults: Snow 0.55, Rain 0.60, Clouds 0.70, Fog 0.55.",
                    MessageType.None);
                DrawWeatherRow("Snow heaviness", ref m_WeatherSnow, ref m_WeatherSnowIntensity, RoundEntry.DefaultSnowIntensity);
                DrawWeatherRow("Rain heaviness", ref m_WeatherRain, ref m_WeatherRainIntensity, RoundEntry.DefaultRainIntensity);
                using (new EditorGUI.DisabledScope(!m_WeatherRain))
                {
                    m_WeatherRainAudio = EditorGUILayout.Popup(
                        "Rain audio",
                        Mathf.Clamp(m_WeatherRainAudio, 0, 1),
                        new[] { "rain1.mp3", "rain2.mp3" });
                }
                DrawWeatherRow("Clouds heaviness", ref m_WeatherDarkClouds, ref m_WeatherCloudIntensity, RoundEntry.DefaultCloudIntensity);
                DrawWeatherRow("Fog heaviness", ref m_WeatherFog, ref m_WeatherFogIntensity, RoundEntry.DefaultFogIntensity);

                if (GUILayout.Button("Save Round Settings", GUILayout.Height(26)))
                    SaveRoundGameplaySettings(catalog, path);

                var randomizeLabel = m_HasBoss
                    ? "Randomize User / Spawns / Boss"
                    : "Randomize User / Spawns";
                if (GUILayout.Button(randomizeLabel, GUILayout.Height(26)))
                {
                    FPSGameSetup.RandomizeRoundLayout(includeBoss: m_HasBoss);
                    ApplyBossSpawnVisibility(m_HasBoss);
                    EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
                }
            }
        }

        void DrawBossPrefabPicker()
        {
            var labels = new string[s_BossPrefabOptions.Length];
            for (int i = 0; i < s_BossPrefabOptions.Length; i++)
                labels[i] = s_BossPrefabOptions[i].Label;

            int current = FindBossPrefabOptionIndex();
            EditorGUI.BeginChangeCheck();
            int next = EditorGUILayout.Popup("Boss type", Mathf.Max(0, current), labels);
            if (EditorGUI.EndChangeCheck())
                ApplyBossPrefabOption(next);

            var boss = GetSceneBossPrefab();
            string typeId = boss != null && !string.IsNullOrEmpty(boss.enemyTypeId) ? boss.enemyTypeId : m_BossTypeId;
            EditorGUILayout.LabelField("enemyTypeId", typeId);
        }

        static int FindBossPrefabOptionIndex()
        {
            var boss = GetSceneBossPrefab();
            if (boss == null) return 0;
            string path = AssetDatabase.GetAssetPath(boss);
            for (int i = 0; i < s_BossPrefabOptions.Length; i++)
            {
                if (PathsEqual(path, s_BossPrefabOptions[i].PrefabPath))
                    return i;
            }
            return 0;
        }

        static EnemyAI GetSceneBossPrefab()
        {
            var spawner = Object.FindAnyObjectByType<EnemySpawner>();
            return spawner != null ? spawner.bossPrefab : null;
        }

        void ApplyBossPrefabOption(int index)
        {
            if (index < 0 || index >= s_BossPrefabOptions.Length) return;
            var option = s_BossPrefabOptions[index];
            var prefab = AssetDatabase.LoadAssetAtPath<EnemyAI>(option.PrefabPath);
            if (prefab == null)
            {
                Debug.LogError($"[FPSGame] Missing boss prefab at {option.PrefabPath}");
                return;
            }

            var spawner = Object.FindAnyObjectByType<EnemySpawner>();
            if (spawner == null)
            {
                EditorUtility.DisplayDialog("Boss Type", "No EnemySpawner found in the active round scene.", "OK");
                return;
            }

            Undo.RecordObject(spawner, "Set Boss Prefab");
            spawner.bossPrefab = prefab;
            EditorUtility.SetDirty(spawner);
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());

            if (!string.IsNullOrEmpty(prefab.enemyTypeId))
                m_BossTypeId = prefab.enemyTypeId;
            m_BossHitsToKill = GameConfig.Load().GetBossHitsToKill(m_BossTypeId);
            Debug.Log($"[FPSGame] Round boss set to {option.Label} ({m_BossTypeId}).");
        }

        void UpdateBossTypeIdFromScene()
        {
            var boss = GetSceneBossPrefab();
            if (boss == null)
                boss = AssetDatabase.LoadAssetAtPath<EnemyAI>("Assets/Game/Prefabs/Enemies/Boss_Obliterator_Teal.prefab");
            if (boss != null && !string.IsNullOrEmpty(boss.enemyTypeId))
                m_BossTypeId = boss.enemyTypeId;
        }

        void ReloadBossHitsFromConfig()
        {
            UpdateBossTypeIdFromScene();
            m_BossHitsToKill = GameConfig.Load().GetBossHitsToKill(m_BossTypeId);
        }

        void RefreshBossHitFieldsFromScene() => ReloadBossHitsFromConfig();

        void ApplyBossHitCount()
        {
            UpdateBossTypeIdFromScene();
            var config = GameConfig.Load();
            config.SetBossHitsToKill(m_BossTypeId, m_BossHitsToKill);
            GameConfig.Save(config);
            EditorUtility.DisplayDialog(
                "Boss Hit Count",
                $"Set {m_BossTypeId} to {m_BossHitsToKill} hits.\nThis applies to every round using that boss.",
                "OK");
        }

        void SaveRoundGameplaySettings(RoundCatalog catalog, string path)
        {
            if (catalog == null || string.IsNullOrEmpty(path))
            {
                EditorUtility.DisplayDialog("Round Settings", "Open a saved round scene first.", "OK");
                return;
            }

            catalog = LoadOrCreateCatalog();
            var entry = catalog.FindByPath(path);
            if (entry == null)
            {
                if (!EditorUtility.DisplayDialog(
                        "Round Settings",
                        "This scene is not on the Main Menu yet. Register it now?",
                        "Register", "Cancel"))
                    return;
                AddActiveRound(catalog, m_DisplayName.Trim(), m_ZoneId, m_Description);
                entry = catalog.FindByPath(path);
            }
            if (entry == null) return;

            Undo.RecordObject(catalog, "Save Round Settings");
            entry.hasBoss = m_HasBoss;
            entry.spawnNormalEnemies = m_HasBoss ? m_SpawnNormalEnemies : true;
            entry.spawnSelfDestruct = m_SpawnSelfDestruct;
            entry.spawnDrones = m_SpawnDrones;
            entry.droneSpawnCount = Mathf.Clamp(m_DroneSpawnCount, 1, 20);
            entry.acs17AutoCannonCount = Mathf.Clamp(m_Acs17AutoCannonCount, 0, 20);
            entry.acs17LightningGunCount = Mathf.Clamp(m_Acs17LightningGunCount, 0, 20);
            entry.lgtLightningGunCount = Mathf.Clamp(m_LgtLightningGunCount, 0, 20);
            entry.rlvLightningGunCount = Mathf.Clamp(m_RlvLightningGunCount, 0, 20);
            entry.tankCannonCount = Mathf.Clamp(m_TankCannonCount, 0, 20);
            entry.tankGoussGunCount = Mathf.Clamp(m_TankGoussGunCount, 0, 20);
            entry.weatherSnow = m_WeatherSnow;
            entry.weatherSnowIntensity = Mathf.Clamp(m_WeatherSnowIntensity, 0.05f, 1f);
            entry.weatherRain = m_WeatherRain;
            entry.weatherRainIntensity = Mathf.Clamp(m_WeatherRainIntensity, 0.05f, 1f);
            entry.weatherRainAudio = Mathf.Clamp(m_WeatherRainAudio, 0, 1);
            entry.weatherDarkClouds = m_WeatherDarkClouds;
            entry.weatherCloudIntensity = Mathf.Clamp(m_WeatherCloudIntensity, 0.05f, 1f);
            entry.weatherFog = m_WeatherFog;
            entry.weatherFogIntensity = Mathf.Clamp(m_WeatherFogIntensity, 0.05f, 1f);
            if (m_HasBoss)
                entry.timeLimitSeconds = Mathf.Max(1f, m_TimeLimitSeconds);
            else
            {
                entry.enemySpawnCount = Mathf.Max(1, m_EnemySpawnCount);
                entry.timeLimitSeconds = 0f;
            }
            EditorUtility.SetDirty(catalog);
            AssetDatabase.SaveAssets();
            ApplyBossSpawnVisibility(m_HasBoss);
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
            EditorSceneManager.SaveOpenScenes();
            Debug.Log(
                $"[FPSGame] Round settings saved: hasBoss={entry.hasBoss}, " +
                $"normalEnemies={entry.spawnNormalEnemies}/{entry.enemySpawnCount}, " +
                $"selfDestruct={entry.spawnSelfDestruct}, drones={entry.spawnDrones}/{entry.droneSpawnCount}, " +
                $"scheduledRobots={entry.TotalScheduledRobotCount}, weather=" +
                WeatherSummary(entry) +
                $", timeLimit={entry.timeLimitSeconds:F0}s ({entry.displayName}).");
        }

        static string WeatherSummary(RoundEntry entry)
        {
            if (entry == null || !entry.HasAnyWeather) return "none";
            var parts = new List<string>();
            if (entry.weatherSnow) parts.Add($"snow@{entry.SnowIntensity:0.##}");
            if (entry.weatherRain) parts.Add($"rain@{entry.RainIntensity:0.##}/{(entry.weatherRainAudio == 1 ? "rain2" : "rain1")}");
            if (entry.weatherDarkClouds) parts.Add($"clouds@{entry.CloudIntensity:0.##}");
            if (entry.weatherFog) parts.Add($"fog@{entry.FogIntensity:0.##}");
            return string.Join(" ", parts);
        }

        static void DrawWeatherRow(string label, ref bool enabled, ref float intensity, float defaultIntensity)
        {
            EditorGUILayout.BeginHorizontal();
            bool next = EditorGUILayout.Toggle(enabled, GUILayout.Width(18));
            EditorGUILayout.LabelField(label, GUILayout.MinWidth(120), GUILayout.MaxWidth(150));
            using (new EditorGUI.DisabledScope(!next))
            {
                intensity = EditorGUILayout.Slider(intensity, 0.05f, 1f);
            }
            if (GUILayout.Button("Default", GUILayout.Width(58)))
                intensity = defaultIntensity;
            EditorGUILayout.EndHorizontal();

            if (next && !enabled)
                intensity = defaultIntensity;
            enabled = next;
        }

        static float IntensityOrDefault(float value, float fallback)
        {
            if (value <= 0.001f) return fallback;
            return Mathf.Clamp(value, 0.05f, 1f);
        }

        static void ApplyBossSpawnVisibility(bool hasBoss)
        {
            var root = FindNamedRootIncludingInactive(FPSGameSetup.BossRootName);
            if (root != null)
            {
                Undo.RecordObject(root, hasBoss ? "Show Boss Spawn" : "Hide Boss Spawn");
                root.SetActive(hasBoss);
                EditorUtility.SetDirty(root);
            }

            foreach (var point in Object.FindObjectsByType<BossSpawnPoint>(FindObjectsInactive.Include))
            {
                if (point == null) continue;
                if (root != null && point.transform.IsChildOf(root.transform)) continue;
                Undo.RecordObject(point.gameObject, hasBoss ? "Show Boss Spawn" : "Hide Boss Spawn");
                point.gameObject.SetActive(hasBoss);
                EditorUtility.SetDirty(point.gameObject);
            }

            var spawner = Object.FindAnyObjectByType<EnemySpawner>();
            if (spawner != null && hasBoss)
            {
                var point = Object.FindAnyObjectByType<BossSpawnPoint>(FindObjectsInactive.Include);
                if (point != null)
                {
                    Undo.RecordObject(spawner, "Show Boss Spawn");
                    spawner.bossSpawnPoint = point;
                    EditorUtility.SetDirty(spawner);
                }
            }

            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
        }

        static GameObject FindNamedRootIncludingInactive(string name)
        {
            var scene = SceneManager.GetActiveScene();
            if (!scene.IsValid()) return null;
            foreach (var root in scene.GetRootGameObjects())
                if (root.name == name) return root;
            foreach (var t in Object.FindObjectsByType<Transform>(FindObjectsInactive.Include))
                if (t != null && t.parent == null && t.name == name) return t.gameObject;
            return null;
        }

        void DrawRegisteredList(RoundCatalog catalog)
        {
            EditorGUILayout.LabelField("Registered rounds", EditorStyles.boldLabel);
            if (catalog.rounds.Count == 0)
            {
                EditorGUILayout.LabelField("  (none)");
                return;
            }

            float listHeight = Mathf.Min(160f, 22f * catalog.rounds.Count + 8f);
            m_RegisteredScroll = EditorGUILayout.BeginScrollView(m_RegisteredScroll, GUILayout.Height(listHeight));
            for (int i = 0; i < catalog.rounds.Count; i++)
            {
                var r = catalog.rounds[i];
                if (r == null) continue;
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.LabelField($"{r.zoneId} / {r.displayName}", GUILayout.MinWidth(120));
                if (GUILayout.Button("Edit", GUILayout.Width(44)))
                {
                    EditorSceneManager.SaveOpenScenes();
                    EditorSceneManager.OpenScene(r.scenePath, OpenSceneMode.Single);
                    RefreshSuggestedName();
                }
                if (GUILayout.Button("X", GUILayout.Width(24)))
                {
                    RemoveRoundAt(catalog, i);
                    GUIUtility.ExitGUI();
                }
                EditorGUILayout.EndHorizontal();
            }
            EditorGUILayout.EndScrollView();
        }

        public static void RemoveActiveRound(RoundCatalog catalog)
        {
            catalog ??= LoadOrCreateCatalog();
            var path = SceneManager.GetActiveScene().path;
            if (string.IsNullOrEmpty(path) || !catalog.ContainsScenePath(path))
            {
                EditorUtility.DisplayDialog("Remove Round", "This scene is not on the Main Menu.", "OK");
                return;
            }

            var entry = catalog.FindByPath(path);
            var label = entry != null ? entry.displayName : path;
            if (!EditorUtility.DisplayDialog(
                    "Remove Round",
                    $"Remove \"{label}\" from the Main Menu?\n\nThe scene asset itself will not be deleted.",
                    "Remove", "Cancel"))
                return;

            int index = catalog.rounds.FindIndex(r => r != null && r.MatchesPath(path));
            if (index < 0) return;
            RemoveRoundAt(catalog, index);
            Debug.Log($"[FPSGame] Removed \"{label}\" from Main Menu.");
            if (HasOpenInstances<RoundToolsWindow>())
                GetWindow<RoundToolsWindow>().Repaint();
        }

        static void RemoveRoundAt(RoundCatalog catalog, int index)
        {
            if (catalog == null || index < 0 || index >= catalog.rounds.Count) return;
            Undo.RecordObject(catalog, "Remove Round From Main Menu");
            catalog.rounds.RemoveAt(index);
            EditorUtility.SetDirty(catalog);
            AssetDatabase.SaveAssets();
            EnsureBuildSettingsOrder(catalog);
        }

        void RefreshSuggestedName()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<RoundCatalog>(RoundCatalog.AssetPath);
            var path = SceneManager.GetActiveScene().path;
            m_DisplayName = SuggestName(catalog, path);
            var entry = catalog != null ? catalog.FindByPath(path) : null;
            var cfg = GameConfig.Load();
            float defaultLimit = Mathf.Max(1f, cfg.enemySpawn.stopSpawningAfterSeconds + cfg.boss.spawnDelaySeconds);
            if (entry != null)
            {
                m_ZoneId = entry.zoneId;
                m_Description = entry.description;
                m_HasBoss = entry.hasBoss;
                m_TimeLimitSeconds = entry.timeLimitSeconds > 0f ? entry.timeLimitSeconds : defaultLimit;
                m_EnemySpawnCount = Mathf.Max(1, entry.enemySpawnCount > 0 ? entry.enemySpawnCount : 12);
                m_SpawnNormalEnemies = entry.hasBoss ? entry.spawnNormalEnemies : true;
                m_SpawnSelfDestruct = entry.spawnSelfDestruct;
                m_SpawnDrones = entry.spawnDrones;
                m_DroneSpawnCount = Mathf.Clamp(entry.droneSpawnCount > 0 ? entry.droneSpawnCount : 3, 1, 20);
                m_Acs17AutoCannonCount = Mathf.Clamp(entry.acs17AutoCannonCount, 0, 20);
                m_Acs17LightningGunCount = Mathf.Clamp(entry.acs17LightningGunCount, 0, 20);
                m_LgtLightningGunCount = Mathf.Clamp(entry.lgtLightningGunCount, 0, 20);
                m_RlvLightningGunCount = Mathf.Clamp(entry.rlvLightningGunCount, 0, 20);
                m_TankCannonCount = Mathf.Clamp(entry.tankCannonCount, 0, 20);
                m_TankGoussGunCount = Mathf.Clamp(entry.tankGoussGunCount, 0, 20);
                m_WeatherSnow = entry.weatherSnow;
                m_WeatherSnowIntensity = IntensityOrDefault(entry.weatherSnowIntensity, RoundEntry.DefaultSnowIntensity);
                m_WeatherRain = entry.weatherRain;
                m_WeatherRainIntensity = IntensityOrDefault(entry.weatherRainIntensity, RoundEntry.DefaultRainIntensity);
                m_WeatherRainAudio = Mathf.Clamp(entry.weatherRainAudio, 0, 1);
                m_WeatherDarkClouds = entry.weatherDarkClouds;
                m_WeatherCloudIntensity = IntensityOrDefault(entry.weatherCloudIntensity, RoundEntry.DefaultCloudIntensity);
                m_WeatherFog = entry.weatherFog;
                m_WeatherFogIntensity = IntensityOrDefault(entry.weatherFogIntensity, RoundEntry.DefaultFogIntensity);
            }
            else
            {
                m_HasBoss = true;
                m_TimeLimitSeconds = defaultLimit;
                m_EnemySpawnCount = 12;
                m_SpawnNormalEnemies = true;
                m_SpawnSelfDestruct = true;
                m_SpawnDrones = false;
                m_DroneSpawnCount = 3;
                m_Acs17AutoCannonCount = 0;
                m_Acs17LightningGunCount = 0;
                m_LgtLightningGunCount = 0;
                m_RlvLightningGunCount = 0;
                m_TankCannonCount = 0;
                m_TankGoussGunCount = 0;
                m_WeatherSnow = false;
                m_WeatherSnowIntensity = RoundEntry.DefaultSnowIntensity;
                m_WeatherRain = false;
                m_WeatherRainIntensity = RoundEntry.DefaultRainIntensity;
                m_WeatherRainAudio = 0;
                m_WeatherDarkClouds = false;
                m_WeatherCloudIntensity = RoundEntry.DefaultCloudIntensity;
                m_WeatherFog = false;
                m_WeatherFogIntensity = RoundEntry.DefaultFogIntensity;
            }
            RefreshBossHitFieldsFromScene();
        }

        static string SuggestName(RoundCatalog catalog, string path)
        {
            if (catalog != null && catalog.ContainsScenePath(path))
                return catalog.FindByPath(path).displayName;
            if (PathsEqual(path, Round1ScenePath)) return "Round 1";
            if (string.IsNullOrEmpty(path)) return "Round 1";
            return HumanizeSceneName(Path.GetFileNameWithoutExtension(path), catalog);
        }

        static string HumanizeSceneName(string file, RoundCatalog catalog)
        {
            if (!string.IsNullOrEmpty(file) &&
                (file.StartsWith("Round_", System.StringComparison.OrdinalIgnoreCase) ||
                 file.StartsWith("Round", System.StringComparison.OrdinalIgnoreCase)))
            {
                var digits = new string(file.Where(char.IsDigit).ToArray());
                if (!string.IsNullOrEmpty(digits) && int.TryParse(digits, out var n)) return "Round " + n;
            }

            int next = (catalog != null ? catalog.rounds.Count : 0) + 1;
            return string.IsNullOrEmpty(file) ? $"Round {next}" : file.Replace('_', ' ');
        }

        public static RoundCatalog LoadOrCreateCatalog()
        {
            EnsureFolder("Assets/Game/Resources");
            var catalog = AssetDatabase.LoadAssetAtPath<RoundCatalog>(RoundCatalog.AssetPath);
            if (catalog != null) return catalog;

            catalog = ScriptableObject.CreateInstance<RoundCatalog>();
            AssetDatabase.CreateAsset(catalog, RoundCatalog.AssetPath);
            AssetDatabase.SaveAssets();
            return catalog;
        }

        public static void EnsureRound1Registered(RoundCatalog catalog = null)
        {
            catalog ??= LoadOrCreateCatalog();
            if (!catalog.ContainsScenePath(Round1ScenePath))
                AddRound(catalog, Round1ScenePath, "Round 1");
            EnsureMainMenuScene(openAfterCreate: false);
            EnsureBuildSettingsOrder(catalog);
            Debug.Log("[FPSGame] Round 1 is registered on the Main Menu.");
        }

        public static void AddActiveRound(RoundCatalog catalog, string displayName)
        {
            var existing = catalog != null ? catalog.FindByPath(SceneManager.GetActiveScene().path) : null;
            AddActiveRound(catalog, displayName, existing != null ? existing.zoneId : "Zone 1", existing != null ? existing.description : "Survive the assault. Defeat the commander.");
        }

        public static void AddActiveRound(RoundCatalog catalog, string displayName, string zoneId, string description)
        {
            catalog ??= LoadOrCreateCatalog();
            var scene = SceneManager.GetActiveScene();
            if (string.IsNullOrEmpty(scene.path) || PathsEqual(scene.path, MainMenuScenePath))
            {
                Debug.LogWarning("[FPSGame] Open and save a gameplay round before registration.");
                return;
            }
            EditorSceneManager.SaveScene(scene);
            if (string.IsNullOrWhiteSpace(displayName)) displayName = SuggestName(catalog, scene.path);
            AddRound(catalog, scene.path, displayName, zoneId, description);
            EnsureMainMenuScene(openAfterCreate: false);
            EnsureBuildSettingsOrder(catalog);
            Debug.Log($"[FPSGame] Registered {zoneId} / {displayName} ({scene.path}).");
            if (HasOpenInstances<RoundToolsWindow>()) GetWindow<RoundToolsWindow>().Repaint();
        }

        static void AddRound(RoundCatalog catalog, string scenePath, string displayName, string zoneId = "Zone 1", string description = "Survive the assault. Defeat the commander.")
        {
            if (catalog == null || string.IsNullOrWhiteSpace(scenePath)) return;
            scenePath = scenePath.Replace('\\', '/');
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(scenePath) == null || PathsEqual(scenePath, MainMenuScenePath))
            {
                Debug.LogWarning($"[FPSGame] Invalid round scene: {scenePath}");
                return;
            }
            zoneId = string.IsNullOrWhiteSpace(zoneId) ? "Zone 1" : zoneId.Trim();
            Undo.RecordObject(catalog, "Register Round And Zone");
            var entry = catalog.FindByPath(scenePath);
            if (entry == null) { entry = new RoundEntry(); catalog.rounds.Add(entry); }
            entry.zoneId = zoneId;
            entry.description = description ?? "";
            entry.displayName = string.IsNullOrWhiteSpace(displayName) ? Path.GetFileNameWithoutExtension(scenePath) : displayName.Trim();
            entry.scenePath = scenePath;
            entry.sceneName = Path.GetFileNameWithoutExtension(scenePath);
            if (!catalog.zones.Contains(zoneId)) catalog.zones.Add(zoneId);
            EditorUtility.SetDirty(catalog);
            AssetDatabase.SaveAssets();
        }

        /// <summary>Creates the Main Menu scene if missing. Optionally opens it.</summary>
        public static void EnsureMainMenuScene(bool openAfterCreate)
        {
            EnsureFolder("Assets/Game/Scenes");
            var catalog = LoadOrCreateCatalog();

            if (!File.Exists(MainMenuScenePath))
            {
                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

                var camGo = new GameObject("Main Menu Camera");
                var cam = camGo.AddComponent<Camera>();
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.04f, 0.06f, 0.08f, 1f);
                cam.orthographic = true;
                camGo.tag = "MainCamera";
                camGo.AddComponent<AudioListener>();

                var root = new GameObject("MainMenu");
                var menu = root.AddComponent<MainMenuController>();
                menu.catalog = catalog;
                menu.titleText = "FPS WAREHOUSE";

                EditorSceneManager.SaveScene(scene, MainMenuScenePath);
                AssetDatabase.Refresh();
                Debug.Log($"[FPSGame] Created {MainMenuScenePath}");
                if (!openAfterCreate) return;
                EditorSceneManager.OpenScene(MainMenuScenePath, OpenSceneMode.Single);
                return;
            }

            if (openAfterCreate)
                EditorSceneManager.OpenScene(MainMenuScenePath, OpenSceneMode.Single);

            // Keep catalog reference on the MainMenuController without disturbing the user's current scene
            // unless we just opened Main Menu.
            if (openAfterCreate || PathsEqual(SceneManager.GetActiveScene().path, MainMenuScenePath))
                BindCatalogInActiveMainMenu(catalog);
        }

        static void BindCatalogInActiveMainMenu(RoundCatalog catalog)
        {
            var menu = Object.FindAnyObjectByType<MainMenuController>();
            if (menu == null) return;
            if (menu.catalog == catalog) return;
            menu.catalog = catalog;
            EditorUtility.SetDirty(menu);
            EditorSceneManager.MarkSceneDirty(menu.gameObject.scene);
        }

        public static void EnsureBuildSettingsOrder(RoundCatalog catalog)
        {
            // Slim builds: MainMenu only in player data; rounds ship as Addressables.
            AddressableContentSetup.EnsureRoundScenesAddressable(catalog);
        }

        static bool PathsEqual(string a, string b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
            return string.Equals(a.Replace('\\', '/'), b.Replace('\\', '/'), System.StringComparison.OrdinalIgnoreCase);
        }

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            var parts = path.Split('/');
            var cur = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                var next = cur + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(cur, parts[i]);
                cur = next;
            }
        }
    }
}
