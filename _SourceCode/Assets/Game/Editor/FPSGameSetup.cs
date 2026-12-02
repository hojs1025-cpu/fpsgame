using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace FPSGame.EditorTools
{
    /// <summary>
    /// FPSGame menu. "Setup SciFi Warehouse Scene" only creates what is missing, so it is safe to re-run:
    /// existing prefabs, spawn points and the player in the scene are left untouched.
    /// </summary>
    public static class FPSGameSetup
    {
        public const string ScenePath = "Assets/Game/Scenes/Round 1.unity";
        const string RobotPrefabPath = "Assets/SciFiWarriorPBRHPPolyart/Prefabs/PBRCharacter.prefab";
        const string RobotAnimFolder = "Assets/SciFiWarriorPBRHPPolyart/Animations/";
        const string GameRoot = "Assets/Game";
        const string DefaultNavMeshAssetPath = GameRoot + "/NavMesh/SciFiWarehouse_EnemyNavMesh.asset";

        public const string SpawnRootName = "=== ENEMY SPAWN POINTS ===";
        public const string BossRootName = "=== BOSS SPAWN POINT ===";
        const string SystemsName = "=== GAME SYSTEMS ===";
        const int DefaultSpawnPointCount = 8;

        [MenuItem("FPSGame/Setup SciFi Warehouse Scene", priority = 0)]
        public static void SetupScene()
        {
            if (!OpenWarehouseScene()) return;
            SetupActiveSceneGameplay();
        }

        [MenuItem("FPSGame/Setup Active Scene Gameplay", priority = 1)]
        public static void SetupActiveSceneGameplay()
        {
            var scene = SceneManager.GetActiveScene();
            if (!scene.IsValid() || string.IsNullOrEmpty(scene.path))
            {
                Debug.LogError("[FPSGame] Save the scene before setting up gameplay.");
                return;
            }

            foreach (var folder in new[] { "Prefabs/Enemies", "Prefabs/Player", "Prefabs/Projectiles", "Prefabs/Effects", "Materials", "Animations", "Meshes", "NavMesh" })
                EnsureFolder($"{GameRoot}/{folder}");
            EnsureLayer(CombatCamera.WeaponLayerName);

            var tracerMat = GetOrCreateUnlitMaterial("M_PlayerTracer", new Color(0.9f, 3.4f, 5f));
            var bulletMat = GetOrCreateUnlitMaterial("M_EnemyBullet", new Color(4f, 0.8f, 0.3f));
            var barMat = GetOrCreateUnlitMaterial("M_HealthBar", Color.white);
            var enemyHitFx = EnsureEnemyHitEffect();

            var enemies = new List<EnemyAI>();
            foreach (var pair in new[] { ("hand01", "Handgun01"), ("hand02", "Handgun02"), ("hand03", "Handgun03"), ("hand04", "Handgun04") })
            {
                var id = pair.Item2;
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{GameRoot}/Prefabs/Enemies/{pair.Item1}.prefab");
                var ai = prefab != null ? prefab.GetComponent<EnemyAI>() : null;
                if (ai == null || ai.isBoss || ai.enemyTypeId != id)
                {
                    Debug.LogError($"[FPSGame] Missing or invalid game enemy prefab: {id}. Repair its EnemyAI assignment before setup.");
                    return;
                }
                enemies.Add(ai);
            }
            var bossAsset = AssetDatabase.LoadAssetAtPath<GameObject>($"{GameRoot}/Prefabs/Enemies/Boss_Handgun01.prefab");
            var boss = bossAsset != null ? bossAsset.GetComponent<EnemyAI>() : null;
            if (boss == null || !boss.isBoss)
            {
                Debug.LogError("[FPSGame] Missing or invalid Boss_Handgun01. Assign the temporary commander before setup.");
                return;
            }
            var rifle = GetOrCreateRiflePrefab();
            var playerPrefab = GetOrCreatePlayerPrefab(rifle, tracerMat, enemyHitFx);

            var anchor = GameObject.Find("User-Position");
            if (anchor == null)
            {
                Debug.LogError("[FPSGame] 'User-Position' not found in the scene.");
                return;
            }

            // Old demo player uses the legacy Input Manager, which is disabled in this project.
            var oldPlayer = GameObject.Find("FirstPersonPlayer");
            if (oldPlayer != null) oldPlayer.SetActive(false);

            // The robot placed in the scene becomes a spawn location; enemies now come from the spawner.
            Vector3? robotPosition = null;
            var sceneRobot = scene.GetRootGameObjects().FirstOrDefault(g => g.name == "PBRCharacter" && g.activeSelf);
            if (sceneRobot != null)
            {
                robotPosition = sceneRobot.transform.position;
                sceneRobot.name = "PBRCharacter (disabled - enemies are spawned)";
                sceneRobot.SetActive(false);
            }

            var player = Object.FindAnyObjectByType<PlayerController>();
            if (player == null)
            {
                var go = (GameObject)PrefabUtility.InstantiatePrefab(playerPrefab, scene);
                go.transform.position = anchor.transform.position;
                player = go.GetComponent<PlayerController>();
                player.coverAnchor = anchor.transform;
            }
            else
            {
                player.coverAnchor = anchor.transform;
                AssignPlayerEffects(player.weapon, enemyHitFx);
            }

            var spawnRoot = GameObject.Find(SpawnRootName);
            if (spawnRoot == null)
            {
                spawnRoot = new GameObject(SpawnRootName);
                CreateDefaultSpawnPoints(scene, spawnRoot.transform, anchor.transform.position, robotPosition);
                EnsureCoverObject(anchor.transform, spawnRoot.transform);
                AutoPlaceHidePosition(player, spawnRoot.transform);
            }

            var cover = EnsureCoverObject(anchor.transform, spawnRoot.transform);
            var (navData, bossNavData) = BakeNavMeshAssets(scene);
            var bossPoint = EnsureBossSpawnPoint(scene, navData, anchor.transform, spawnRoot.transform);

            var systems = GameObject.Find(SystemsName);
            if (systems == null) systems = new GameObject(SystemsName);
            var nav = GetOrAdd<EnemyNavMesh>(systems);
            nav.bakedData = navData;
            nav.bakedBossData = bossNavData;
            var spawner = GetOrAdd<EnemySpawner>(systems);
            spawner.spawnPointsRoot = spawnRoot.transform;
            spawner.enemyPrefabs = enemies;
            if (spawner.bossPrefab == null || AssetDatabase.GetAssetPath(spawner.bossPrefab).EndsWith("Boss_PBRRobot.prefab"))
                spawner.bossPrefab = boss;
            if (spawner.bossSpawnPoint == null) spawner.bossSpawnPoint = bossPoint;
            var manager = GetOrAdd<GameManager>(systems);
            manager.player = player;
            manager.spawner = spawner;
            GetOrAdd<GameHUD>(systems);

            var rig = GetOrAdd<UserPositionRig>(anchor);
            rig.Bind(cover != null ? cover.transform : null, player, player.GetComponentInChildren<CombatCamera>(true));

            AddActiveSceneToBuildSettings();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Selection.activeGameObject = spawnRoot;
            Debug.Log($"[FPSGame] Scene setup complete: {scene.path}");
        }

        [MenuItem("FPSGame/Rebake Enemy NavMesh", priority = 20)]
        public static void RebakeNavMenu()
        {
            var scene = SceneManager.GetActiveScene();
            var (humanoid, boss) = BakeNavMeshAssets(scene);
            var nav = Object.FindAnyObjectByType<EnemyNavMesh>();
            if (nav != null)
            {
                nav.bakedData = humanoid;
                nav.bakedBossData = boss;
                EditorUtility.SetDirty(nav);
                EditorSceneManager.MarkSceneDirty(scene);
            }
            Debug.Log("[FPSGame] Enemy NavMesh rebaked (Humanoid + Boss).");
        }

        [MenuItem("FPSGame/Snap All To Ground", priority = 22)]
        public static void SnapAllToGroundMenu()
        {
            if (!SnapAllToGround())
                EditorUtility.DisplayDialog(
                    "Snap All To Ground",
                    "Nothing snapped. Need User-Position, spawn points, or enemies in the active scene, with ground colliders under them.",
                    "OK");
        }

        [MenuItem("FPSGame/Snap All To Ground", true)]
        public static bool SnapAllToGroundMenuValidate()
            => CanSnapAnythingToGround();

        /// <summary>Backward-compatible alias used by Round Tools. </summary>
        public static bool SnapUserPositionToGround(bool snapSpawnPoints = true) => SnapAllToGround();

        static bool CanSnapAnythingToGround()
        {
            if (FindAllUserPositions().Count > 0) return true;
            if (Object.FindAnyObjectByType<EnemySpawnPoint>(FindObjectsInactive.Include) != null) return true;
            if (Object.FindAnyObjectByType<BossSpawnPoint>(FindObjectsInactive.Include) != null) return true;
            if (Object.FindAnyObjectByType<EnemyAI>(FindObjectsInactive.Include) != null) return true;
            return Object.FindAnyObjectByType<PlayerController>(FindObjectsInactive.Include) != null;
        }

        /// <summary>
        /// One-shot ground snap for the whole combat layout: every User-Position/player/cover,
        /// every enemy &amp; boss spawn point, and every EnemyAI (including bosses) already in the scene.
        /// </summary>
        public static bool SnapAllToGround()
        {
            var scene = SceneManager.GetActiveScene();
            if (!scene.IsValid()) return false;

            var users = FindAllUserPositions();
            var players = Object.FindObjectsByType<PlayerController>(FindObjectsInactive.Include);
            var enemySpawns = Object.FindObjectsByType<EnemySpawnPoint>(FindObjectsInactive.Include);
            var bossSpawns = Object.FindObjectsByType<BossSpawnPoint>(FindObjectsInactive.Include);
            var enemies = Object.FindObjectsByType<EnemyAI>(FindObjectsInactive.Include);

            if (users.Count == 0 && players.Length == 0 && enemySpawns.Length == 0 && bossSpawns.Length == 0 && enemies.Length == 0)
                return false;

            Undo.IncrementCurrentGroup();
            int undo = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Snap All To Ground");

            int snappedUsers = 0;
            int snappedPlayers = 0;
            int snappedCovers = 0;
            int snappedEnemySpawns = 0;
            int snappedBossSpawns = 0;
            int snappedEnemies = 0;
            int snappedBosses = 0;

            foreach (var user in users)
            {
                if (!SnapTransformPivotToGround(user.transform, user.transform, "Snap User-Position To Ground")) continue;
                snappedUsers++;

                var cover = user.transform.Find(CoverObjectName)?.gameObject ?? GameObject.Find(CoverObjectName);
                if (cover != null && SnapBoundsBottomToGround(cover.transform, user.transform, "Snap Cover To Ground"))
                    snappedCovers++;

                var rig = user.GetComponent<UserPositionRig>() ?? Undo.AddComponent<UserPositionRig>(user);
                var linkedPlayer = players.FirstOrDefault(p => p != null && (p.coverAnchor == user.transform || users.Count == 1));
                var cam = linkedPlayer != null ? linkedPlayer.GetComponentInChildren<CombatCamera>(true) : null;
                if (linkedPlayer != null)
                {
                    Undo.RecordObject(linkedPlayer.transform, "Snap FPSPlayer To Ground");
                    linkedPlayer.transform.position = user.transform.position;
                    linkedPlayer.coverAnchor = user.transform;
                    EditorUtility.SetDirty(linkedPlayer);
                    snappedPlayers++;
                }
                rig.Bind(cover != null ? cover.transform : null, linkedPlayer, cam);
                EditorUtility.SetDirty(user);
            }

            // Players that are not already handled via a User-Position.
            foreach (var player in players)
            {
                if (player == null) continue;
                if (player.coverAnchor != null && users.Exists(u => u.transform == player.coverAnchor)) continue;
                if (!SnapTransformPivotToGround(player.transform, player.transform, "Snap FPSPlayer To Ground")) continue;
                snappedPlayers++;
            }

            foreach (var spawn in enemySpawns)
            {
                if (spawn == null) continue;
                if (!SnapTransformPivotToGround(spawn.transform, spawn.transform, "Snap Enemy Spawn To Ground")) continue;
                snappedEnemySpawns++;
            }

            foreach (var spawn in bossSpawns)
            {
                if (spawn == null) continue;
                if (!SnapTransformPivotToGround(spawn.transform, spawn.transform, "Snap Boss Spawn To Ground")) continue;
                snappedBossSpawns++;
            }

            foreach (var enemy in enemies)
            {
                if (enemy == null) continue;
                if (!SnapBoundsBottomToGround(enemy.transform, enemy.transform, enemy.isBoss ? "Snap Boss To Ground" : "Snap Enemy To Ground"))
                {
                    // Fallback for enemies without renderers/colliders yet.
                    if (!SnapTransformPivotToGround(enemy.transform, enemy.transform, enemy.isBoss ? "Snap Boss To Ground" : "Snap Enemy To Ground"))
                        continue;
                }
                if (enemy.isBoss) snappedBosses++;
                else snappedEnemies++;
                EditorUtility.SetDirty(enemy);
            }

            EditorSceneManager.MarkSceneDirty(scene);
            Undo.CollapseUndoOperations(undo);

            int total = snappedUsers + snappedPlayers + snappedCovers + snappedEnemySpawns + snappedBossSpawns + snappedEnemies + snappedBosses;
            if (total == 0)
            {
                Debug.LogWarning("[FPSGame] Snap All To Ground found targets but no ground colliders under them.");
                return false;
            }

            Debug.Log(
                $"[FPSGame] Snap All To Ground — users:{snappedUsers} players:{snappedPlayers} covers:{snappedCovers} " +
                $"enemySpawns:{snappedEnemySpawns} bossSpawns:{snappedBossSpawns} enemies:{snappedEnemies} bosses:{snappedBosses}");
            return true;
        }

        static List<GameObject> FindAllUserPositions()
        {
            var result = new List<GameObject>();
            foreach (var root in SceneManager.GetActiveScene().GetRootGameObjects())
                CollectNamed(root.transform, "User-Position", result);
            foreach (var rig in Object.FindObjectsByType<UserPositionRig>(FindObjectsInactive.Include))
            {
                if (rig == null) continue;
                if (!result.Contains(rig.gameObject)) result.Add(rig.gameObject);
            }
            return result;
        }

        static void CollectNamed(Transform t, string name, List<GameObject> result)
        {
            if (t.name == name) result.Add(t.gameObject);
            for (int i = 0; i < t.childCount; i++) CollectNamed(t.GetChild(i), name, result);
        }

        static bool SnapTransformPivotToGround(Transform target, Transform ignoreRoot, string undoLabel)
        {
            if (target == null) return false;
            if (!TryFindGroundPoint(target.position, ignoreRoot, out var ground, out _)) return false;
            Undo.RecordObject(target, undoLabel);
            target.position = new Vector3(target.position.x, ground.y, target.position.z);
            EditorUtility.SetDirty(target);
            return true;
        }

        static bool SnapBoundsBottomToGround(Transform target, Transform ignoreRoot, string undoLabel)
        {
            if (target == null) return false;
            Physics.SyncTransforms();
            if (!TryGetWorldBounds(target, out var bounds)) return false;
            var probe = new Vector3(bounds.center.x, bounds.max.y + 1f, bounds.center.z);
            if (!TryFindGroundPoint(probe, ignoreRoot, out var ground, out _)) return false;
            Undo.RecordObject(target, undoLabel);
            target.position += Vector3.up * (ground.y - bounds.min.y);
            EditorUtility.SetDirty(target);
            return true;
        }

        static bool TryGetWorldBounds(Transform target, out Bounds bounds)
        {
            bounds = new Bounds(target.position, Vector3.zero);
            var rends = target.GetComponentsInChildren<Renderer>();
            if (rends.Length > 0)
            {
                bounds = rends[0].bounds;
                for (int i = 1; i < rends.Length; i++) bounds.Encapsulate(rends[i].bounds);
                return true;
            }
            var cols = target.GetComponentsInChildren<Collider>();
            if (cols.Length > 0)
            {
                bounds = cols[0].bounds;
                for (int i = 1; i < cols.Length; i++) bounds.Encapsulate(cols[i].bounds);
                return true;
            }
            return false;
        }

        static bool TryFindGroundPoint(Vector3 pos, Transform ignoreRoot, out Vector3 ground, out string colliderName)
        {
            ground = pos;
            colliderName = "";
            var origin = new Vector3(pos.x, pos.y + 80f, pos.z);
            var hits = Physics.RaycastAll(origin, Vector3.down, 250f, ~0, QueryTriggerInteraction.Ignore);
            System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
            foreach (var hit in hits)
            {
                if (hit.collider == null) continue;
                if (hit.collider.GetComponentInParent<PlayerController>() != null) continue;
                if (hit.collider.GetComponentInParent<EnemyAI>() != null) continue;
                if (ignoreRoot != null && (hit.collider.transform == ignoreRoot || hit.collider.transform.IsChildOf(ignoreRoot))) continue;
                if (hit.collider.GetComponentInParent<EnemySpawnPoint>() != null) continue;
                if (hit.collider.GetComponentInParent<BossSpawnPoint>() != null) continue;
                var walk = hit.collider.transform;
                bool underCover = false;
                while (walk != null)
                {
                    if (walk.name == CoverObjectName) { underCover = true; break; }
                    walk = walk.parent;
                }
                if (underCover) continue;
                ground = hit.point;
                colliderName = hit.collider.name;
                return true;
            }
            return false;
        }

        public const string CoverObjectName = "CoverObject (player hides here)";
        const string CoverPrefabPathWarehouse = "Assets/SciFi Warehouse Kit/Prefabs/Props/Crates Barrels Pallets/Crate Long.prefab";
        const string CoverPrefabPathRound2 = "Assets/RPG_FPS_game_assets_industrial/Fences/Road_blocks/Road_block_v1/Road_block_v1.prefab";
        const string CoverPrefabPathRound1 = "Assets/PretoriusLab/ModularFactoryEnvironment/Prefabs/Additional_EnvProps_Prefabs/Factory_Env_Prop_ConcreteBlock_01.prefab";

        static bool IsRound2ScenePath(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            return path.IndexOf("Round 2-", System.StringComparison.OrdinalIgnoreCase) >= 0
                || path.IndexOf("Zone 2", System.StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static bool IsRound1ScenePath(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            return path.IndexOf("Round 1-", System.StringComparison.OrdinalIgnoreCase) >= 0
                || path.IndexOf("Zone 1", System.StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static string CoverPrefabPathForActiveScene()
        {
            var path = SceneManager.GetActiveScene().path ?? "";
            if (IsRound2ScenePath(path)) return CoverPrefabPathRound2;
            if (IsRound1ScenePath(path)) return CoverPrefabPathRound1;
            return CoverPrefabPathWarehouse;
        }

        /// <summary>Places cover between the cover anchor and the spawn area, unless one already exists.</summary>
        public static GameObject EnsureCoverObject(Transform anchor, Transform spawnRoot)
        {
            var existing = GameObject.Find(CoverObjectName);
            if (existing != null)
            {
                if (existing.transform.parent != anchor)
                {
                    Undo.SetTransformParent(existing.transform, anchor, "Parent Cover to User-Position");
                    EditorUtility.SetDirty(existing);
                }
                return existing;
            }

            var points = spawnRoot.GetComponentsInChildren<EnemySpawnPoint>();
            if (points.Length == 0) return null;
            var toThreat = points.Aggregate(Vector3.zero, (acc, p) => acc + p.transform.position) / points.Length - anchor.position;
            toThreat.y = 0f;
            toThreat.Normalize();

            // Parent under User-Position so moving that object moves cover with the camera and weapon.
            var cover = new GameObject(CoverObjectName);
            cover.transform.SetParent(anchor, false);
            string scenePath = SceneManager.GetActiveScene().path ?? "";
            bool singleBlockCover = IsRound2ScenePath(scenePath) || IsRound1ScenePath(scenePath);
            var coverPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(CoverPrefabPathForActiveScene());
            if (coverPrefab == null)
            {
                Debug.LogError($"[FPSGame] Cover prefab missing for scene '{SceneManager.GetActiveScene().path}'.");
                Object.DestroyImmediate(cover);
                return null;
            }

            if (singleBlockCover)
            {
                var block = (GameObject)PrefabUtility.InstantiatePrefab(coverPrefab, cover.transform);
                block.transform.localPosition = Vector3.zero;
                block.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);
            }
            else
            {
                // Two stacked crates (~1.2m): tall enough to hide a crouching player, low enough to shoot over standing.
                var bottom = (GameObject)PrefabUtility.InstantiatePrefab(coverPrefab, cover.transform);
                var top = (GameObject)PrefabUtility.InstantiatePrefab(coverPrefab, cover.transform);
                bottom.transform.localPosition = Vector3.zero;
                Physics.SyncTransforms();
                float crateHeight = bottom.GetComponentsInChildren<Renderer>().Select(r => r.bounds.size.y).Max();
                if (crateHeight >= 1.05f)
                {
                    Object.DestroyImmediate(top);
                }
                else
                {
                    top.transform.localPosition = Vector3.up * crateHeight;
                    top.transform.localRotation = Quaternion.Euler(0f, 4f, 0f);
                }
            }

            cover.transform.rotation = Quaternion.LookRotation(toThreat);
            cover.transform.position = anchor.position;
            Physics.SyncTransforms();

            Bounds Measure() => cover.GetComponentsInChildren<Renderer>().Select(r => r.bounds).Aggregate((a, b) => { a.Encapsulate(b); return a; });

            // Turn the long side toward the threat, then put cover right in front of the anchor.
            var meshFilter = cover.GetComponentInChildren<MeshFilter>();
            if (meshFilter != null && meshFilter.sharedMesh != null)
            {
                var meshBounds = meshFilter.sharedMesh.bounds;
                if (meshBounds.size.z > meshBounds.size.x)
                    cover.transform.rotation = Quaternion.LookRotation(Vector3.Cross(Vector3.up, toThreat));
            }

            var bounds = Measure();
            float depth = Mathf.Abs(Vector3.Dot(bounds.size, new Vector3(Mathf.Abs(toThreat.x), 0f, Mathf.Abs(toThreat.z))));
            var desiredCenter = anchor.position + toThreat * (0.45f + depth * 0.5f);
            var shift = desiredCenter - bounds.center;
            shift.y = 0f;
            cover.transform.position += shift;
            Physics.SyncTransforms();
            SnapCoverToGround(cover);

            Debug.Log($"[FPSGame] Placed cover object at {cover.transform.position}, size {Measure().size}.");
            return cover;
        }

        /// <summary>
        /// Moves cover so its mesh bottom sits on the visible ground. Prefers upward-facing render-mesh
        /// triangles because many kit roads use convex MeshColliders whose hull sits above the asphalt.
        /// </summary>
        public static void SnapCoverToGround(GameObject cover)
        {
            if (cover == null) return;

            var renderers = cover.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0) return;

            var bounds = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++)
                bounds.Encapsulate(renderers[i].bounds);

            float groundY;
            if (!TrySampleRenderMeshGroundY(bounds, out groundY))
            {
                var cols = cover.GetComponentsInChildren<Collider>();
                var wasEnabled = new bool[cols.Length];
                for (int i = 0; i < cols.Length; i++)
                {
                    wasEnabled[i] = cols[i].enabled;
                    cols[i].enabled = false;
                }

                try
                {
                    var origin = new Vector3(bounds.center.x, bounds.max.y + 5f, bounds.center.z);
                    if (!Physics.Raycast(origin, Vector3.down, out var hit, 100f, ~0, QueryTriggerInteraction.Ignore))
                        return;
                    groundY = hit.point.y;
                }
                finally
                {
                    for (int i = 0; i < cols.Length; i++)
                        cols[i].enabled = wasEnabled[i];
                }
            }

            Undo.RecordObject(cover.transform, "Snap Cover To Ground");
            cover.transform.position += Vector3.up * (groundY - bounds.min.y);
            Physics.SyncTransforms();

            bounds = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++)
                bounds.Encapsulate(renderers[i].bounds);
            cover.transform.position += Vector3.up * (groundY - bounds.min.y);
            EditorUtility.SetDirty(cover);
        }

        static bool IsLikelyGroundMeshName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            return name.IndexOf("Road", System.StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("Ground", System.StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("Floor", System.StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("Sidewalk", System.StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("Pavement", System.StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static bool TrySampleRenderMeshGroundY(Bounds coverBounds, out float groundY)
        {
            groundY = 0f;
            var probe = new Bounds(coverBounds.center, coverBounds.size + Vector3.one * 6f);
            // Restrict to likely walkable meshes — factory scenes have thousands of MeshFilters.
            var filters = Object.FindObjectsByType<MeshFilter>(FindObjectsInactive.Exclude)
                .Where(mf => mf != null && mf.sharedMesh != null && IsLikelyGroundMeshName(mf.name))
                .Where(mf =>
                {
                    var rend = mf.GetComponent<Renderer>();
                    return rend != null && rend.bounds.Intersects(probe);
                })
                .ToArray();
            if (filters.Length == 0) return false;

            var samples = new System.Collections.Generic.List<float>();
            for (int ix = 0; ix < 5; ix++)
            for (int iz = 0; iz < 5; iz++)
            {
                float u = (ix + 0.5f) / 5f;
                float v = (iz + 0.5f) / 5f;
                var origin = new Vector3(
                    Mathf.Lerp(coverBounds.min.x, coverBounds.max.x, u),
                    coverBounds.max.y + 10f,
                    Mathf.Lerp(coverBounds.min.z, coverBounds.max.z, v));

                float best = float.NegativeInfinity;
                foreach (var mf in filters)
                {
                    if (RaycastUpwardMesh(mf, origin, Vector3.down, out float hy) && hy > best)
                        best = hy;
                }

                if (best > float.NegativeInfinity)
                    samples.Add(best);
            }

            if (samples.Count == 0) return false;
            samples.Sort();
            groundY = samples[samples.Count / 2];
            return true;
        }

        static bool RaycastUpwardMesh(MeshFilter mf, Vector3 origin, Vector3 dir, out float hitY)
        {
            hitY = float.NegativeInfinity;
            bool any = false;
            var mesh = mf.sharedMesh;
            var verts = mesh.vertices;
            var tris = mesh.triangles;
            var mtx = mf.transform.localToWorldMatrix;
            for (int i = 0; i < tris.Length; i += 3)
            {
                var a = mtx.MultiplyPoint3x4(verts[tris[i]]);
                var b = mtx.MultiplyPoint3x4(verts[tris[i + 1]]);
                var c = mtx.MultiplyPoint3x4(verts[tris[i + 2]]);
                var n = Vector3.Cross(b - a, c - a);
                if (n.y <= 0.01f) continue;
                if (!RayTriangle(origin, dir, a, b, c, out float t)) continue;
                float y = (origin + dir * t).y;
                if (!any || y > hitY)
                {
                    any = true;
                    hitY = y;
                }
            }
            return any;
        }

        static bool RayTriangle(Vector3 orig, Vector3 dir, Vector3 a, Vector3 b, Vector3 c, out float t)
        {
            t = 0f;
            var e1 = b - a;
            var e2 = c - a;
            var p = Vector3.Cross(dir, e2);
            float det = Vector3.Dot(e1, p);
            if (det > -1e-8f && det < 1e-8f) return false;
            float inv = 1f / det;
            var tv = orig - a;
            float u = Vector3.Dot(tv, p) * inv;
            if (u < 0f || u > 1f) return false;
            var q = Vector3.Cross(tv, e1);
            float v = Vector3.Dot(dir, q) * inv;
            if (v < 0f || u + v > 1f) return false;
            t = Vector3.Dot(e2, q) * inv;
            return t > 1e-6f;
        }

        [MenuItem("FPSGame/Auto-Place Player Hide Position", priority = 21)]
        public static void AutoPlaceHidePositionMenu()
        {
            var player = Object.FindAnyObjectByType<PlayerController>();
            var spawnRoot = GameObject.Find(SpawnRootName);
            if (player == null || spawnRoot == null)
            {
                Debug.LogError("[FPSGame] Need a PlayerController and the enemy spawn points in the scene.");
                return;
            }
            Undo.RecordObject(player, "Auto-Place Hide Position");
            AutoPlaceHidePosition(player, spawnRoot.transform);
            EditorSceneManager.MarkSceneDirty(player.gameObject.scene);
        }

        /// <summary>
        /// Finds a free spot within ~2m of the cover anchor that is hidden from as many spawn points as possible
        /// and stores it as the player's hidden (Idle) pose. The peek (Shoot) pose stays on the anchor.
        /// </summary>
        public static void AutoPlaceHidePosition(PlayerController player, Transform spawnRoot)
        {
            var anchor = player.coverAnchor != null ? player.coverAnchor : player.transform;
            var threats = spawnRoot.GetComponentsInChildren<EnemySpawnPoint>().Select(p => p.transform.position + Vector3.up * 1.5f).ToList();
            threats.AddRange(SampleEnemyStandPoints(player.gameObject.scene, anchor.position, 150));
            if (threats.Count == 0) return;

            var playerColliders = player.GetComponentsInChildren<Collider>().Where(c => c.enabled).ToArray();
            foreach (var c in playerColliders) c.enabled = false;
            Physics.SyncTransforms();

            float[] eyeHeights = { 1.65f, 0.85f };
            var origin = anchor.position;
            Vector3 bestOffset = Vector3.zero;
            float bestEye = 0.85f;
            int bestVisible = int.MaxValue;
            float bestScore = float.MaxValue;

            for (float radius = 0f; radius <= 2.61f; radius += 0.2f)
            {
                for (int step = 0; step < (radius == 0f ? 1 : 24); step++)
                {
                    float angle = step * Mathf.PI * 2f / 24f;
                    var offset = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * radius;
                    var floor = origin + offset;

                    if (Physics.CheckCapsule(floor + Vector3.up * 0.4f, floor + Vector3.up * 1.2f, 0.3f, ~0, QueryTriggerInteraction.Ignore)) continue;
                    if (radius > 0f && Physics.Linecast(origin + Vector3.up * 1f, floor + Vector3.up * 1f, out var block, ~0, QueryTriggerInteraction.Ignore)
                        && block.collider.GetComponentInParent<PlayerController>() == null) continue;

                    foreach (var eye in eyeHeights)
                    {
                        var eyePos = floor + Vector3.up * eye;
                        int visible = threats.Count(t => HasClearLine(t, eyePos));
                        // Fewer visible enemy positions first, then prefer standing (less camera drop) and staying close.
                        float score = visible * 10f + radius + (eye < 1f ? 0.5f : 0f);
                        if (score < bestScore)
                        {
                            bestScore = score;
                            bestVisible = visible;
                            bestOffset = offset;
                            bestEye = eye;
                        }
                    }
                }
            }

            foreach (var c in playerColliders) c.enabled = true;

            var local = Quaternion.Inverse(anchor.rotation) * bestOffset;
            player.hiddenEyeOffset = new Vector3(local.x, bestEye, local.z);
            player.peekEyeOffset = new Vector3(0f, 1.65f, 0f);
            EditorUtility.SetDirty(player);
            Debug.Log($"[FPSGame] Hide position set to {player.hiddenEyeOffset} (visible from {bestVisible}/{threats.Count} enemy positions).");
        }

        /// <summary>Random enemy eye positions on the navmesh, 6-40m from the player and on the same floor.</summary>
        static List<Vector3> SampleEnemyStandPoints(Scene scene, Vector3 playerPos, int count)
        {
            var result = new List<Vector3>();
            var nav = Object.FindAnyObjectByType<EnemyNavMesh>();
            var data = nav != null && nav.bakedData != null ? nav.bakedData : EnemyNavMesh.Build(scene);
            var instance = NavMesh.AddNavMeshData(data);
            try
            {
                var tri = NavMesh.CalculateTriangulation();
                var centers = new List<Vector3>();
                for (int i = 0; i + 2 < tri.indices.Length; i += 3)
                {
                    var c = (tri.vertices[tri.indices[i]] + tri.vertices[tri.indices[i + 1]] + tri.vertices[tri.indices[i + 2]]) / 3f;
                    float d = Vector3.Distance(c, playerPos);
                    if (d >= 6f && d <= 40f && Mathf.Abs(c.y - playerPos.y) < 1f) centers.Add(c + Vector3.up * 1.5f);
                }
                var rng = new System.Random(1234);
                for (int i = 0; i < count && centers.Count > 0; i++)
                {
                    int index = rng.Next(centers.Count);
                    result.Add(centers[index]);
                    centers.RemoveAt(index);
                }
            }
            finally
            {
                instance.Remove();
            }
            return result;
        }

        static bool HasClearLine(Vector3 from, Vector3 to)
        {
            var dir = to - from;
            foreach (var hit in Physics.RaycastAll(from, dir.normalized, dir.magnitude, ~0, QueryTriggerInteraction.Ignore))
                if (hit.collider.GetComponentInParent<PlayerController>() == null && hit.collider.GetComponentInParent<EnemyAI>() == null)
                    return false;
            return true;
        }

        [MenuItem("FPSGame/Add Enemy Spawn Point", priority = 40)]
        public static void AddSpawnPoint()
        {
            var root = GameObject.Find(SpawnRootName);
            if (root == null) root = new GameObject(SpawnRootName);
            int index = root.GetComponentsInChildren<EnemySpawnPoint>().Length + 1;
            var position = SceneView.lastActiveSceneView != null ? SceneView.lastActiveSceneView.pivot : Vector3.zero;
            if (Physics.Raycast(position + Vector3.up * 5f, Vector3.down, out var hit, 50f)) position = hit.point;
            var point = CreateSpawnPoint(root.transform, index, position);
            Undo.RegisterCreatedObjectUndo(point, "Add Enemy Spawn Point");
            Selection.activeGameObject = point;
        }

        [MenuItem("FPSGame/Select Enemy Spawn Points", priority = 41)]
        public static void SelectSpawnPoints()
        {
            var root = GameObject.Find(SpawnRootName);
            if (root == null) return;
            Selection.objects = root.GetComponentsInChildren<EnemySpawnPoint>().Select(p => (Object)p.gameObject).ToArray();
            SceneView.lastActiveSceneView?.FrameSelected();
        }

        /// <summary>
        /// Replaces every enemy spawn point with a fresh random set around User-Position.
        /// Returns how many points were created (0 on failure).
        /// </summary>
        public static int RandomizeEnemySpawnPoints(int count, float minDistance, float maxDistance)
        {
            var scene = SceneManager.GetActiveScene();
            var anchor = GameObject.Find("User-Position");
            if (anchor == null)
            {
                Debug.LogError("[FPSGame] User-Position not found.");
                return 0;
            }

            var root = GameObject.Find(SpawnRootName);
            if (root == null) root = new GameObject(SpawnRootName);

            Undo.RegisterFullObjectHierarchyUndo(root, "Randomize Enemy Spawn Points");
            foreach (var point in root.GetComponentsInChildren<EnemySpawnPoint>())
                Undo.DestroyObjectImmediate(point.gameObject);

            var positions = PickSpreadSpawnPositions(scene, anchor.transform.position, count, minDistance, maxDistance, null);
            for (int i = 0; i < positions.Count; i++)
            {
                var point = CreateSpawnPoint(root.transform, i + 1, positions[i]);
                Undo.RegisterCreatedObjectUndo(point, "Randomize Enemy Spawn Points");
                var look = anchor.transform.position - positions[i];
                look.y = 0f;
                if (look.sqrMagnitude > 0.01f) point.transform.rotation = Quaternion.LookRotation(look);
            }

            var spawner = Object.FindAnyObjectByType<EnemySpawner>();
            if (spawner != null)
            {
                Undo.RecordObject(spawner, "Randomize Enemy Spawn Points");
                spawner.spawnPointsRoot = root.transform;
                EditorUtility.SetDirty(spawner);
            }

            EditorSceneManager.MarkSceneDirty(scene);
            Selection.activeGameObject = root;
            SceneView.lastActiveSceneView?.FrameSelected();
            Debug.Log($"[FPSGame] Randomized {positions.Count} enemy spawn points.");
            return positions.Count;
        }

        /// <summary>
        /// Moves User-Position (and linked player/cover) to a random open navmesh combat spot.
        /// </summary>
        public static bool RandomizeUserPosition()
        {
            var scene = SceneManager.GetActiveScene();
            var user = GameObject.Find("User-Position");
            if (user == null)
            {
                Debug.LogError("[FPSGame] User-Position not found.");
                return false;
            }

            if (!TryPickRandomUserPose(scene, out var pos, out var rot))
            {
                Debug.LogWarning("[FPSGame] Could not find a random user pose.");
                return false;
            }

            Undo.RecordObject(user.transform, "Randomize User Position");
            user.transform.SetPositionAndRotation(pos, rot);

            var cover = GameObject.Find(CoverObjectName);
            if (cover != null)
            {
                Undo.RecordObject(cover.transform, "Randomize User Position");
                if (cover.transform.parent != user.transform)
                    Undo.SetTransformParent(cover.transform, user.transform, "Parent Cover to User-Position");
                cover.transform.position = pos + user.transform.forward * 1.6f;
                cover.transform.rotation = Quaternion.Euler(0f, rot.eulerAngles.y + 90f, 0f);
                if (TrySnapYToGround(cover.transform.position, out float cy, cover.transform))
                {
                    var col = cover.GetComponentInChildren<Collider>();
                    float half = col != null ? col.bounds.extents.y : 0.4f;
                    var cp = cover.transform.position;
                    cp.y = cy + half;
                    cover.transform.position = cp;
                }
            }

            var player = Object.FindAnyObjectByType<PlayerController>();
            if (player != null)
            {
                Undo.RecordObject(player.transform, "Randomize User Position");
                player.transform.SetPositionAndRotation(pos, rot);
                player.coverAnchor = user.transform;
                var cam = player.GetComponentInChildren<CombatCamera>(true);
                var rig = user.GetComponent<UserPositionRig>() ?? Undo.AddComponent<UserPositionRig>(user);
                Undo.RecordObject(rig, "Randomize User Position");
                rig.Bind(cover != null ? cover.transform : null, player, cam);
                EditorUtility.SetDirty(player);
            }

            EditorSceneManager.MarkSceneDirty(scene);
            Debug.Log($"[FPSGame] Randomized User-Position to {pos} yaw={rot.eulerAngles.y:F0}.");
            return true;
        }

        /// <summary>Moves the boss spawn point to a new hidden-but-reachable location relative to the user.</summary>
        public static bool RandomizeBossSpawnPoint()
        {
            var scene = SceneManager.GetActiveScene();
            var user = GameObject.Find("User-Position");
            if (user == null)
            {
                Debug.LogError("[FPSGame] User-Position not found.");
                return false;
            }

            var spawnRoot = GameObject.Find(SpawnRootName);
            var navData = EnemyNavMesh.Build(scene);
            var point = Object.FindAnyObjectByType<BossSpawnPoint>();
            if (point == null)
                point = EnsureBossSpawnPoint(scene, navData, user.transform, spawnRoot != null ? spawnRoot.transform : user.transform);
            else
            {
                // Force a new location by temporarily removing the existing point component's uniqueness check path.
                var root = GameObject.Find(BossRootName);
                if (root == null) root = point.transform.root.gameObject;
                Undo.DestroyObjectImmediate(point.gameObject);
                point = EnsureBossSpawnPoint(scene, navData, user.transform, spawnRoot != null ? spawnRoot.transform : user.transform);
            }

            var spawner = Object.FindAnyObjectByType<EnemySpawner>();
            if (spawner != null && point != null)
            {
                Undo.RecordObject(spawner, "Randomize Boss Spawn Point");
                spawner.bossSpawnPoint = point;
                EditorUtility.SetDirty(spawner);
            }

            EditorSceneManager.MarkSceneDirty(scene);
            if (point != null)
                Debug.Log($"[FPSGame] Randomized boss spawn to {point.transform.position}.");
            return point != null;
        }

        /// <summary>Randomizes user, enemy spawns, and optionally boss spawn for the active round scene.</summary>
        public static void RandomizeRoundLayout(int enemySpawnCount = DefaultSpawnPointCount, bool includeBoss = true)
        {
            if (!RandomizeUserPosition()) return;
            RandomizeEnemySpawnPoints(Mathf.Max(4, enemySpawnCount), 12f, 40f);
            if (includeBoss) RandomizeBossSpawnPoint();
            SnapAllToGround();
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
            Debug.Log(includeBoss
                ? "[FPSGame] Randomized round layout (user, enemy spawns, boss)."
                : "[FPSGame] Randomized round layout (user, enemy spawns).");
        }

        static bool TryPickRandomUserPose(Scene scene, out Vector3 position, out Quaternion rotation)
        {
            position = Vector3.zero;
            rotation = Quaternion.identity;
            var instance = NavMesh.AddNavMeshData(EnemyNavMesh.Build(scene));
            try
            {
                var tri = NavMesh.CalculateTriangulation();
                var candidates = new List<(Vector3 pos, float yaw, float score)>();
                var rng = new System.Random();
                float[] yaws = { 0f, 45f, 90f, 135f, 180f, 225f, 270f, 315f };

                for (int i = 0; i + 2 < tri.indices.Length; i += 3)
                {
                    if (rng.NextDouble() > 0.35) continue;
                    var center = (tri.vertices[tri.indices[i]] + tri.vertices[tri.indices[i + 1]] + tri.vertices[tri.indices[i + 2]]) / 3f;
                    if (!NavMesh.SamplePosition(center, out var hit, 0.75f, NavMesh.AllAreas)) continue;
                    if (!NavMesh.FindClosestEdge(hit.position, out var edge, NavMesh.AllAreas) || edge.distance < 1.0f) continue;

                    foreach (var yaw in yaws)
                    {
                        var fwd = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
                        var eye = hit.position + Vector3.up * 1.6f;
                        bool blocked = Physics.Raycast(eye, fwd, out var wall, 22f, ~0, QueryTriggerInteraction.Ignore);
                        float clear = blocked ? wall.distance : 22f;
                        if (clear < 14f) continue;
                        candidates.Add((hit.position, yaw, clear));
                    }
                }

                if (candidates.Count == 0) return false;
                candidates = candidates.OrderByDescending(c => c.score).Take(Mathf.Min(40, candidates.Count)).ToList();
                var pick = candidates[rng.Next(candidates.Count)];
                position = pick.pos;
                if (TrySnapYToGround(position, out float y, null)) position.y = y;
                rotation = Quaternion.Euler(0f, pick.yaw, 0f);
                return true;
            }
            finally
            {
                instance.Remove();
            }
        }

        static bool TrySnapYToGround(Vector3 world, out float y, Transform ignoreRoot)
        {
            y = world.y;
            var hits = Physics.RaycastAll(new Vector3(world.x, world.y + 40f, world.z), Vector3.down, 120f, ~0, QueryTriggerInteraction.Ignore);
            System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
            foreach (var hit in hits)
            {
                if (ignoreRoot != null && hit.collider.transform.IsChildOf(ignoreRoot)) continue;
                var n = hit.collider.name;
                if (n.IndexOf("Road", System.StringComparison.OrdinalIgnoreCase) >= 0
                    || n.IndexOf("Floor", System.StringComparison.OrdinalIgnoreCase) >= 0
                    || EnemyNavMesh.IsLevelGeometry(hit.collider))
                {
                    y = hit.point.y;
                    return true;
                }
            }
            if (hits.Length > 0)
            {
                y = hits[0].point.y;
                return true;
            }
            return false;
        }

        // ---------------------------------------------------------------- scene

        static bool OpenWarehouseScene()
        {
            if (SceneManager.GetActiveScene().path == ScenePath) return true;
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return false;
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            return true;
        }

        static void CreateDefaultSpawnPoints(Scene scene, Transform root, Vector3 playerPos, Vector3? robotPosition)
        {
            var chosen = PickSpreadSpawnPositions(scene, playerPos, DefaultSpawnPointCount, 12f, 45f, robotPosition);
            for (int i = 0; i < chosen.Count; i++)
            {
                var point = CreateSpawnPoint(root, i + 1, chosen[i]);
                var look = playerPos - chosen[i];
                look.y = 0f;
                if (look.sqrMagnitude > 0.01f) point.transform.rotation = Quaternion.LookRotation(look);
            }
            Debug.Log($"[FPSGame] Created {chosen.Count} enemy spawn points.");
        }

        static List<Vector3> PickSpreadSpawnPositions(Scene scene, Vector3 playerPos, int count, float minDistance, float maxDistance, Vector3? seedPosition)
        {
            var chosen = new List<Vector3>();
            var instance = NavMesh.AddNavMeshData(EnemyNavMesh.Build(scene));
            try
            {
                NavMesh.SamplePosition(playerPos, out var playerNav, 4f, NavMesh.AllAreas);
                var tri = NavMesh.CalculateTriangulation();
                var candidates = new List<Vector3>();
                var path = new NavMeshPath();

                for (int i = 0; i + 2 < tri.indices.Length; i += 3)
                {
                    var center = (tri.vertices[tri.indices[i]] + tri.vertices[tri.indices[i + 1]] + tri.vertices[tri.indices[i + 2]]) / 3f;
                    float dist = Vector3.Distance(center, playerPos);
                    if (dist < minDistance || dist > maxDistance || Mathf.Abs(center.y - playerPos.y) > 1.0f) continue;
                    if (!NavMesh.SamplePosition(center, out var hit, 0.5f, NavMesh.AllAreas)) continue;
                    if (!NavMesh.FindClosestEdge(hit.position, out var edge, NavMesh.AllAreas) || edge.distance < 0.8f) continue;
                    if (playerNav.hit && (!NavMesh.CalculatePath(hit.position, playerNav.position, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete)) continue;
                    candidates.Add(hit.position);
                }

                // Shuffle so each randomize pass produces a different layout.
                var rng = new System.Random();
                for (int i = candidates.Count - 1; i > 0; i--)
                {
                    int j = rng.Next(i + 1);
                    (candidates[i], candidates[j]) = (candidates[j], candidates[i]);
                }

                if (seedPosition.HasValue && NavMesh.SamplePosition(seedPosition.Value, out var seedHit, 2f, NavMesh.AllAreas))
                    chosen.Add(seedHit.position);
                if (chosen.Count == 0 && candidates.Count > 0) chosen.Add(candidates[0]);

                while (chosen.Count < count && candidates.Count > 0)
                {
                    var best = candidates.OrderByDescending(c => chosen.Min(p => Vector3.Distance(p, c))).First();
                    chosen.Add(best);
                    candidates.Remove(best);
                }
            }
            finally
            {
                instance.Remove();
            }
            return chosen;
        }

        /// <summary>
        /// Places one boss spawn point on the navmesh where the fixed combat camera has no line of sight,
        /// so the boss walks into view instead of popping in. Keeps an existing point untouched.
        /// </summary>
        static BossSpawnPoint EnsureBossSpawnPoint(Scene scene, NavMeshData navData, Transform anchor, Transform spawnRoot)
        {
            var existing = Object.FindAnyObjectByType<BossSpawnPoint>();
            if (existing != null) return existing;

            var cameraPos = anchor.position + anchor.rotation * new Vector3(0f, 1.7f, 0f);
            var threatDir = spawnRoot.GetComponentsInChildren<EnemySpawnPoint>()
                .Aggregate(Vector3.zero, (acc, p) => acc + (p.transform.position - cameraPos).normalized);
            threatDir.y = 0f;
            threatDir = threatDir.sqrMagnitude > 0.001f ? threatDir.normalized : anchor.forward;
            float[] heights = { 0.5f, 1.8f, 3.2f };

            var instance = NavMesh.AddNavMeshData(navData);
            Vector3? best = null;
            try
            {
                NavMesh.SamplePosition(anchor.position, out var playerNav, 4f, NavMesh.AllAreas);
                var tri = NavMesh.CalculateTriangulation();
                var path = new NavMeshPath();
                float bestScore = float.MinValue;
                for (int i = 0; i + 2 < tri.indices.Length; i += 3)
                {
                    var center = (tri.vertices[tri.indices[i]] + tri.vertices[tri.indices[i + 1]] + tri.vertices[tri.indices[i + 2]]) / 3f;
                    float dist = Vector3.Distance(center, anchor.position);
                    if (dist < 15f || dist > 45f || Mathf.Abs(center.y - anchor.position.y) > 1f) continue;
                    if (!NavMesh.SamplePosition(center, out var hit, 0.5f, NavMesh.AllAreas)) continue;
                    if (!NavMesh.FindClosestEdge(hit.position, out var edge, NavMesh.AllAreas) || edge.distance < 1.2f) continue;
                    if (playerNav.hit && (!NavMesh.CalculatePath(hit.position, playerNav.position, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete)) continue;

                    int blocked = heights.Count(h => !HasClearLine(cameraPos, hit.position + Vector3.up * h));
                    var toPoint = hit.position - anchor.position;
                    toPoint.y = 0f;
                    float angle = Vector3.Angle(threatDir, toPoint);
                    // Fully hidden first; then roughly in front of the player (not behind the cover) and ~28m away.
                    float score = blocked * 100f - (angle > 100f ? 50f : 0f) - Mathf.Abs(dist - 28f);
                    if (score > bestScore)
                    {
                        bestScore = score;
                        best = hit.position;
                    }
                }
            }
            finally
            {
                instance.Remove();
            }

            if (!best.HasValue)
            {
                Debug.LogWarning("[FPSGame] Could not find a hidden boss spawn location; place the BossSpawn object manually.");
                best = anchor.position + threatDir * 25f;
            }

            var root = GameObject.Find(BossRootName);
            if (root == null) root = new GameObject(BossRootName);
            var go = new GameObject("BossSpawn");
            go.transform.SetParent(root.transform, false);
            go.transform.position = best.Value;
            var look = anchor.position - best.Value;
            look.y = 0f;
            if (look.sqrMagnitude > 0.01f) go.transform.rotation = Quaternion.LookRotation(look);
            Debug.Log($"[FPSGame] Boss spawn point placed at {best.Value}.");
            return go.AddComponent<BossSpawnPoint>();
        }

        [MenuItem("FPSGame/Select Boss Spawn Point", priority = 42)]
        public static void SelectBossSpawnPoint()
        {
            var point = Object.FindAnyObjectByType<BossSpawnPoint>();
            if (point == null) return;
            Selection.activeGameObject = point.gameObject;
            SceneView.lastActiveSceneView?.FrameSelected();
        }

        static GameObject CreateSpawnPoint(Transform root, int index, Vector3 position)
        {
            var go = new GameObject($"EnemySpawn_{index:00}");
            go.transform.SetParent(root, false);
            go.transform.position = position;
            go.AddComponent<EnemySpawnPoint>();
            return go;
        }

        static string NavMeshAssetPathFor(Scene scene)
        {
            var name = string.IsNullOrEmpty(scene.name) ? "Scene" : scene.name;
            foreach (var c in System.IO.Path.GetInvalidFileNameChars())
                name = name.Replace(c, '_');
            // Keep Round 1 on the historical asset path so existing scenes stay linked.
            if (scene.path == ScenePath || name == "Round 1")
                return DefaultNavMeshAssetPath;
            return $"{GameRoot}/NavMesh/{name}_EnemyNavMesh.asset";
        }

        static NavMeshData BakeNavMeshAsset(Scene scene) => BakeNavMeshAssets(scene).humanoid;

        static (NavMeshData humanoid, NavMeshData boss) BakeNavMeshAssets(Scene scene)
        {
            var humanoid = EnemyNavMesh.Build(scene, 0);
            var boss = EnemyNavMesh.Build(scene, EnemyNavMesh.BossAgentTypeId);
            var path = NavMeshAssetPathFor(scene);
            var bossPath = path.Replace("_EnemyNavMesh.asset", "_EnemyNavMesh_Boss.asset");
            if (bossPath == path)
                bossPath = path.Replace(".asset", "_Boss.asset");
            EnsureFolder(System.IO.Path.GetDirectoryName(path).Replace('\\', '/'));
            AssetDatabase.DeleteAsset(path);
            AssetDatabase.DeleteAsset(bossPath);
            AssetDatabase.CreateAsset(humanoid, path);
            AssetDatabase.CreateAsset(boss, bossPath);
            AssetDatabase.SaveAssets();
            return (humanoid, boss);
        }

        static void AddActiveSceneToBuildSettings()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<RoundCatalog>(RoundCatalog.AssetPath);
            if (catalog != null) RoundToolsWindow.EnsureBuildSettingsOrder(catalog);
            else RoundToolsWindow.EnsureRound1Registered();
        }

        // ---------------------------------------------------------------- assets

        static Material GetOrCreateUnlitMaterial(string name, Color color)
        {
            string path = $"{GameRoot}/Materials/{name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.SetColor("_BaseColor", color);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", color);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        static AnimatorController GetOrCreateEnemyAnimator()
        {
            string path = $"{GameRoot}/Animations/EnemyRobot.controller";
            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(path);
            bool created = controller == null;
            if (created) controller = AnimatorController.CreateAnimatorControllerAtPath(path);

            var stateMachine = controller.layers[0].stateMachine;
            var idle = EnsureState(stateMachine, "Idle", "Idle_guard_ar.fbx", true);
            EnsureState(stateMachine, "Run", "Run_guard_AR.fbx", true);
            EnsureState(stateMachine, "Walk", "WalkFront_Shoot_ar.fbx", true);
            EnsureState(stateMachine, "Shoot", "Shoot_AutoShot_AR.fbx", true);
            EnsureState(stateMachine, "Die", "Die.fbx", false);
            if (created) stateMachine.defaultState = idle;
            AssetDatabase.SaveAssets();
            return controller;
        }

        static AnimatorState EnsureState(AnimatorStateMachine stateMachine, string name, string fbx, bool loop)
        {
            var existing = stateMachine.states.FirstOrDefault(s => s.state.name == name).state;
            return existing != null ? existing : AddState(stateMachine, name, fbx, loop);
        }

        static AnimatorState AddState(AnimatorStateMachine stateMachine, string name, string fbx, bool loop)
        {
            string fbxPath = RobotAnimFolder + fbx;
            if (loop && AssetImporter.GetAtPath(fbxPath) is ModelImporter importer)
            {
                var clips = importer.clipAnimations.Length > 0 ? importer.clipAnimations : importer.defaultClipAnimations;
                if (clips.Any(c => !c.loopTime))
                {
                    foreach (var c in clips) c.loopTime = true;
                    importer.clipAnimations = clips;
                    importer.SaveAndReimport();
                }
            }

            var clip = AssetDatabase.LoadAllAssetsAtPath(fbxPath).OfType<AnimationClip>().FirstOrDefault(c => !c.name.StartsWith("__preview__"));
            if (clip == null) Debug.LogWarning($"[FPSGame] No animation clip in {fbxPath}");
            var state = stateMachine.AddState(name);
            state.motion = clip;
            return state;
        }

        static GameObject EnsureEnemyHitEffect()
        {
            var effect = AssetDatabase.LoadAssetAtPath<GameObject>($"{GameRoot}/Prefabs/Effects/FX_Player_Impact.prefab");
            if (effect == null) Debug.LogError("[FPSGame] FX_Player_Impact is missing. Restore the player particle prefab.");
            return effect;
        }

        static void AssignPlayerEffects(PlayerWeapon weapon, GameObject enemyHitFx)
        {
            if (weapon == null) return;
            if (weapon.enemyImpactEffectPrefab == null || AssetDatabase.GetAssetPath(weapon.enemyImpactEffectPrefab).EndsWith("FX_PlayerEnemyImpact.prefab"))
                weapon.enemyImpactEffectPrefab = enemyHitFx;
            var serialized = new SerializedObject(weapon);
            foreach (var field in new[] { "_muzzleEffectPrefab", "_worldImpactEffectPrefab" })
            {
                var property = serialized.FindProperty(field);
                if (property.objectReferenceValue == null)
                    property.objectReferenceValue = AssetDatabase.LoadAssetAtPath<GameObject>($"{GameRoot}/Prefabs/Effects/{(field == "_muzzleEffectPrefab" ? "FX_Player_Muzzle" : "FX_Player_Impact")}.prefab");
            }
            serialized.ApplyModifiedProperties();
            EditorUtility.SetDirty(weapon);
        }

        /// <summary>Classic glowing sphere + short trail (no particle systems).</summary>
        static EnemyProjectile GetOrCreateEnemyBullet(Material material)
        {
            string path = $"{GameRoot}/Prefabs/Projectiles/EnemyBullet_Default.prefab";
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (existing != null)
            {
                RestoreClassicEnemyBullet(path, material);
                return AssetDatabase.LoadAssetAtPath<GameObject>(path).GetComponent<EnemyProjectile>();
            }

            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = "EnemyBullet_Default";
            Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.localScale = new Vector3(0.07f, 0.07f, 0.35f);
            var renderer = go.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            var trail = go.AddComponent<TrailRenderer>();
            trail.time = 0.08f;
            trail.startWidth = 0.05f;
            trail.endWidth = 0f;
            trail.sharedMaterial = material;
            trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            var bullet = go.AddComponent<EnemyProjectile>();
            bullet.impactEffectPrefab = null;
            var prefab = PrefabUtility.SaveAsPrefabAsset(go, path);
            Object.DestroyImmediate(go);
            return prefab.GetComponent<EnemyProjectile>();
        }

        static void RestoreClassicEnemyBullet(string path, Material material)
        {
            var contents = PrefabUtility.LoadPrefabContents(path);
            foreach (var ps in contents.GetComponentsInChildren<ParticleSystem>(true))
                Object.DestroyImmediate(ps.gameObject);
            var flash = contents.transform.Find("FlashLight");
            if (flash != null) Object.DestroyImmediate(flash.gameObject);

            var mesh = contents.GetComponent<MeshRenderer>();
            if (mesh != null)
            {
                mesh.enabled = true;
                mesh.sharedMaterial = material;
                mesh.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }

            var trail = contents.GetComponent<TrailRenderer>();
            if (trail == null) trail = contents.AddComponent<TrailRenderer>();
            trail.time = 0.08f;
            trail.startWidth = 0.05f;
            trail.endWidth = 0f;
            trail.sharedMaterial = material;
            trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            trail.startColor = Color.white;
            trail.endColor = new Color(1f, 1f, 1f, 0f);

            var projectile = contents.GetComponent<EnemyProjectile>();
            if (projectile != null) projectile.impactEffectPrefab = null;

            PrefabUtility.SaveAsPrefabAsset(contents, path);
            PrefabUtility.UnloadPrefabContents(contents);
        }

        static EnemyAI GetOrCreateEnemyPrefab(AnimatorController controller, EnemyProjectile bullet, Material barMaterial)
        {
            string path = $"{GameRoot}/Prefabs/Enemies/Enemy_PBRRobot.prefab";
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (existing != null)
            {
                var existingAi = existing.GetComponent<EnemyAI>();
                if (existingAi.muzzleFlashPrefab != null)
                {
                    existingAi.muzzleFlashPrefab = null;
                    PrefabUtility.SavePrefabAsset(existing);
                }
                return existingAi;
            }

            // Saved as a Prefab Variant of PBRCharacter, so the art stays linked to the original asset.
            var source = AssetDatabase.LoadAssetAtPath<GameObject>(RobotPrefabPath);
            var go = (GameObject)PrefabUtility.InstantiatePrefab(source);
            go.name = "Enemy_PBRRobot";

            var animator = go.GetComponent<Animator>();
            animator.runtimeAnimatorController = controller;
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

            var ai = go.AddComponent<EnemyAI>();
            ai.enemyTypeId = "PBRRobot";
            ai.projectilePrefab = bullet;

            var agent = go.GetComponent<NavMeshAgent>();
            agent.radius = 0.4f;
            agent.height = 1.8f;
            agent.angularSpeed = 540f;
            agent.acceleration = 16f;
            agent.stoppingDistance = 0.3f;

            var capsule = go.AddComponent<CapsuleCollider>();
            capsule.center = new Vector3(0f, 0.9f, 0f);
            capsule.height = 1.8f;
            capsule.radius = 0.35f;

            // Fire point on ArmPosition_Right at the posed AssaultRifle tip (tracks Idle/Walk/Run/Shoot).
            var gunBone = go.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "ArmPosition_Right")
                          ?? go.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "Hand_Right");
            var muzzle = new GameObject("Muzzle").transform;
            muzzle.SetParent(gunBone != null ? gunBone : go.transform, false);
            muzzle.localPosition = new Vector3(-85.8217f, -85.678f, 1.6217f);
            muzzle.localRotation = Quaternion.Euler(35.81f, 268.86f, 4.39f);
            ai.muzzle = muzzle;

            var prefab = PrefabUtility.SaveAsPrefabAsset(go, path);
            Object.DestroyImmediate(go);
            return prefab.GetComponent<EnemyAI>();
        }

        /// <summary>
        /// Boss = Prefab Variant of the normal enemy with the boss flag and its own config entry.
        /// Legacy factory retained for compatibility; active setup uses authored Boss_Handgun01 without scaling.
        /// </summary>
        static EnemyAI GetOrCreateBossPrefab(EnemyAI enemyPrefab)
        {
            string path = $"{GameRoot}/Prefabs/Enemies/Boss_PBRRobot.prefab";
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (existing != null)
            {
                var existingAi = existing.GetComponent<EnemyAI>();
                bool dirty = false;
                if (existingAi.moveState == "Run")
                {
                    existingAi.moveState = "Walk";
                    dirty = true;
                }
                if (existingAi.muzzleFlashPrefab != null)
                {
                    existingAi.muzzleFlashPrefab = null;
                    dirty = true;
                }
                if (dirty) PrefabUtility.SavePrefabAsset(existing);
                return existingAi;
            }

            var go = (GameObject)PrefabUtility.InstantiatePrefab(enemyPrefab.gameObject);
            go.name = "Boss_PBRRobot";
            var ai = go.GetComponent<EnemyAI>();
            ai.isBoss = true;
            ai.enemyTypeId = "Boss";
            ai.moveState = "Walk";
            ai.destroyAfterDeathSeconds = 8f;

            var prefab = PrefabUtility.SaveAsPrefabAsset(go, path);
            Object.DestroyImmediate(go);
            return prefab.GetComponent<EnemyAI>();
        }

        /// <summary>
        /// Builds a first-person rifle by baking the robot's AssaultRifle skinned mesh into a static mesh,
        /// re-oriented so the barrel points along +Z. Replace it with any model at any time.
        /// </summary>
        static GameObject GetOrCreateRiflePrefab()
        {
            string path = $"{GameRoot}/Prefabs/Player/FPS_Rifle.prefab";
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (existing != null) return existing;

            var root = new GameObject("FPS_Rifle");
            var model = new GameObject("Model");
            model.transform.SetParent(root.transform, false);
            var muzzle = new GameObject("Muzzle").transform;
            muzzle.SetParent(root.transform, false);

            var source = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(RobotPrefabPath));
            source.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            var smr = source.GetComponentsInChildren<SkinnedMeshRenderer>(true).FirstOrDefault(s => s.name == "AssaultRifle");
            var hand = source.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "Hand_Right");

            if (smr != null && hand != null && TryBakeRifle(smr, hand.position, out var mesh, out var length, out var muzzleLocal))
            {
                AssetDatabase.CreateAsset(mesh, $"{GameRoot}/Meshes/FPS_Rifle_Mesh.asset");
                model.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = model.AddComponent<MeshRenderer>();
                renderer.sharedMaterials = smr.sharedMaterials;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

                // Rifle origin = grip; the rear of the gun sits 0.3m behind the grip.
                model.transform.localPosition = new Vector3(0f, 0f, length * 0.5f - 0.3f);
                muzzle.localPosition = model.transform.localPosition + muzzleLocal;
            }
            else
            {
                Debug.LogWarning("[FPSGame] Could not bake the robot rifle, using a primitive placeholder gun.");
                BuildPlaceholderGun(model.transform);
                muzzle.localPosition = new Vector3(0f, 0.03f, 0.62f);
            }

            Object.DestroyImmediate(source);
            var prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
            Object.DestroyImmediate(root);
            return prefab;
        }

        static bool TryBakeRifle(SkinnedMeshRenderer smr, Vector3 handPos, out Mesh result, out float length, out Vector3 muzzleLocal)
        {
            result = null;
            length = 0f;
            muzzleLocal = Vector3.zero;

            var baked = new Mesh();
            smr.BakeMesh(baked, true);
            var verts = baked.vertices;
            if (verts.Length == 0) return false;

            // Baked vertices are relative to the renderer transform; pick the matrix that lands the gun at the hand.
            var t = smr.transform;
            var withScale = t.localToWorldMatrix;
            var noScale = Matrix4x4.TRS(t.position, t.rotation, Vector3.one);
            Vector3 Centroid(Matrix4x4 m) => verts.Aggregate(Vector3.zero, (acc, v) => acc + m.MultiplyPoint3x4(v)) / verts.Length;
            var matrix = Vector3.Distance(Centroid(withScale), handPos) < Vector3.Distance(Centroid(noScale), handPos) ? withScale : noScale;

            var world = verts.Select(v => matrix.MultiplyPoint3x4(v)).ToArray();
            var bounds = new Bounds(world[0], Vector3.zero);
            foreach (var w in world) bounds.Encapsulate(w);

            int axis = bounds.size.x >= bounds.size.y && bounds.size.x >= bounds.size.z ? 0 : bounds.size.y >= bounds.size.z ? 1 : 2;
            length = bounds.size[axis];
            if (length < 0.2f || length > 3f) return false;

            // The muzzle is the end of the long axis farthest from the shooting hand.
            var axisDir = Vector3.zero;
            axisDir[axis] = Mathf.Abs(bounds.max[axis] - handPos[axis]) > Mathf.Abs(bounds.min[axis] - handPos[axis]) ? 1f : -1f;
            var rotation = Quaternion.LookRotation(axisDir, axis == 1 ? Vector3.forward : Vector3.up);
            var inverse = Quaternion.Inverse(rotation);

            var local = world.Select(w => inverse * (w - bounds.center)).ToArray();
            var normals = baked.normals.Select(n => inverse * (t.rotation * n)).ToArray();

            result = new Mesh { name = "FPS_Rifle_Mesh" };
            result.indexFormat = baked.indexFormat;
            result.vertices = local;
            result.normals = normals;
            result.uv = baked.uv;
            result.subMeshCount = baked.subMeshCount;
            for (int i = 0; i < baked.subMeshCount; i++) result.SetTriangles(baked.GetTriangles(i), i);
            result.RecalculateBounds();
            result.RecalculateTangents();

            float maxZ = local.Max(v => v.z);
            float tipDepth = length * 0.03f;
            var tip = local.Where(v => v.z > maxZ - tipDepth).ToArray();
            muzzleLocal = tip.Aggregate(Vector3.zero, (acc, v) => acc + v) / tip.Length;
            muzzleLocal.z = maxZ;
            return true;
        }

        static void BuildPlaceholderGun(Transform parent)
        {
            void Part(PrimitiveType type, Vector3 pos, Vector3 scale, Vector3 euler)
            {
                var part = GameObject.CreatePrimitive(type);
                Object.DestroyImmediate(part.GetComponent<Collider>());
                part.transform.SetParent(parent, false);
                part.transform.localPosition = pos;
                part.transform.localScale = scale;
                part.transform.localEulerAngles = euler;
            }
            Part(PrimitiveType.Cube, new Vector3(0f, 0f, 0.1f), new Vector3(0.06f, 0.09f, 0.45f), Vector3.zero);
            Part(PrimitiveType.Cylinder, new Vector3(0f, 0.03f, 0.45f), new Vector3(0.025f, 0.17f, 0.025f), new Vector3(90f, 0f, 0f));
            Part(PrimitiveType.Cube, new Vector3(0f, -0.08f, 0.02f), new Vector3(0.04f, 0.1f, 0.05f), new Vector3(15f, 0f, 0f));
            Part(PrimitiveType.Cube, new Vector3(0f, 0.07f, 0.08f), new Vector3(0.03f, 0.04f, 0.15f), Vector3.zero);
        }

        static GameObject GetOrCreatePlayerPrefab(GameObject riflePrefab, Material tracerMaterial, GameObject enemyHitFx)
        {
            string path = $"{GameRoot}/Prefabs/Player/FPSPlayer.prefab";
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (existing != null)
            {
                var contents = PrefabUtility.LoadPrefabContents(path);
                AssignPlayerEffects(contents.GetComponentInChildren<PlayerWeapon>(true), enemyHitFx);
                PrefabUtility.SaveAsPrefabAsset(contents, path);
                PrefabUtility.UnloadPrefabContents(contents);
                return AssetDatabase.LoadAssetAtPath<GameObject>(path);
            }

            var player = new GameObject("FPSPlayer");
            player.AddComponent<Health>();
            var hitbox = player.AddComponent<CapsuleCollider>();
            hitbox.radius = 0.35f;
            hitbox.height = 1.8f;
            hitbox.center = new Vector3(0f, 0.9f, 0f);
            var controller = player.AddComponent<PlayerController>();

            var pivot = new GameObject("CameraPivot").transform;
            pivot.SetParent(player.transform, false);
            pivot.localPosition = new Vector3(0f, 1.65f, 0f);

            var camGo = new GameObject("PlayerCamera");
            camGo.tag = "MainCamera";
            camGo.transform.SetParent(pivot, false);
            var cam = camGo.AddComponent<Camera>();
            cam.nearClipPlane = 0.02f;
            cam.farClipPlane = 500f;
            cam.fieldOfView = 70f;
            camGo.AddComponent<AudioListener>();
            GetOrAdd<UniversalAdditionalCameraData>(camGo).renderPostProcessing = true;
            camGo.AddComponent<CombatCamera>();

            var holder = new GameObject("WeaponHolder");
            holder.transform.SetParent(camGo.transform, false);
            holder.transform.localPosition = new Vector3(0.24f, -0.3f, 0.38f);
            holder.AddComponent<AudioSource>().playOnAwake = false;
            var weapon = holder.AddComponent<PlayerWeapon>();

            var modelRoot = new GameObject("WeaponModel").transform;
            modelRoot.SetParent(holder.transform, false);
            var rifle = (GameObject)PrefabUtility.InstantiatePrefab(riflePrefab, modelRoot);
            weapon.modelRoot = modelRoot;
            weapon.muzzle = rifle.transform.Find("Muzzle");
            weapon.tracerMaterial = tracerMaterial;
            AssignPlayerEffects(weapon, enemyHitFx);

            controller.cameraPivot = pivot;
            controller.playerCamera = cam;
            controller.weapon = weapon;

            var prefab = PrefabUtility.SaveAsPrefabAsset(player, path);
            Object.DestroyImmediate(player);
            return prefab;
        }

        // ---------------------------------------------------------------- utils

        static T GetOrAdd<T>(GameObject go) where T : Component
        {
            var component = go.GetComponent<T>();
            return component != null ? component : go.AddComponent<T>();
        }

        static void EnsureLayer(string name)
        {
            if (LayerMask.NameToLayer(name) >= 0) return;
            var tagManager = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset")[0]);
            var layers = tagManager.FindProperty("layers");
            for (int i = layers.arraySize - 1; i >= 8; i--)
            {
                var layer = layers.GetArrayElementAtIndex(i);
                if (!string.IsNullOrEmpty(layer.stringValue)) continue;
                layer.stringValue = name;
                tagManager.ApplyModifiedProperties();
                return;
            }
            Debug.LogWarning($"[FPSGame] No free layer for '{name}'.");
        }

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            int slash = path.LastIndexOf('/');
            EnsureFolder(path.Substring(0, slash));
            AssetDatabase.CreateFolder(path.Substring(0, slash), path.Substring(slash + 1));
        }
    }
}
