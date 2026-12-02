using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

namespace FPSGame
{
    /// <summary>
    /// Loads the enemy navigation mesh. Uses assets baked by "FPSGame > Rebake Enemy NavMesh" when assigned,
    /// otherwise bakes from scene colliders at startup. Registers both Humanoid (small robots) and Boss meshes.
    /// Floor / crossing sources are flattened to axis-aligned slabs (per height band) so convex kit geometry
    /// does not create noisy slopes, while slightly elevated decks remain walkable.
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public class EnemyNavMesh : MonoBehaviour
    {
        public const string BossAgentName = "Boss";
        public const int BossAgentTypeId = -887442657;

        const int AreaWalkable = 0;
        const int AreaNotWalkable = 1;
        const float BakeAgentSlopeDegrees = 12f;
        // Roads / crossings sit a few tenths above asphalt — climb must clear that step.
        const float BakeAgentClimb = 0.7f;
        // Auto-include raised decks this far above the main floor band (named bridges can go higher).
        const float MaxElevatedAboveMain = 3.25f;
        const float HeightBandMerge = 0.35f;

        public NavMeshData bakedData;
        [Tooltip("Wider clearance mesh for Obliterator-sized bosses. Built at runtime if missing.")]
        public NavMeshData bakedBossData;

        NavMeshDataInstance m_Instance;
        NavMeshDataInstance m_BossInstance;

        void Awake()
        {
            var scene = SceneManager.GetActiveScene();
            var humanoid = bakedData != null ? bakedData : Build(scene, 0);
            m_Instance = NavMesh.AddNavMeshData(humanoid);

            var boss = bakedBossData != null ? bakedBossData : Build(scene, BossAgentTypeId);
            m_BossInstance = NavMesh.AddNavMeshData(boss);
        }

        void OnDestroy()
        {
            if (m_Instance.valid) m_Instance.Remove();
            if (m_BossInstance.valid) m_BossInstance.Remove();
        }

        public static NavMeshData Build(Scene scene) => Build(scene, 0);

        public static NavMeshData Build(Scene scene, int agentTypeId)
        {
            var colliders = new List<Collider>();
            foreach (var root in scene.GetRootGameObjects())
                foreach (var col in root.GetComponentsInChildren<Collider>())
                    if (IsLevelGeometry(col)) colliders.Add(col);

            var floors = new List<Collider>();
            var obstacles = new List<Collider>();
            for (int i = 0; i < colliders.Count; i++)
            {
                var col = colliders[i];
                if (IsWalkableFloor(col)) floors.Add(col);
                else if (IsBlockingProp(col) || IsStructuralObstacle(col)) obstacles.Add(col);
            }

            var bounds = new Bounds(Vector3.zero, Vector3.zero);
            bool hasBounds = false;
            void Encapsulate(Collider col)
            {
                if (!hasBounds) { bounds = col.bounds; hasBounds = true; }
                else bounds.Encapsulate(col.bounds);
            }
            for (int i = 0; i < floors.Count; i++) Encapsulate(floors[i]);
            for (int i = 0; i < obstacles.Count; i++) Encapsulate(obstacles[i]);
            if (!hasBounds)
            {
                foreach (var col in colliders) Encapsulate(col);
            }
            bounds.Expand(2f);

            // Mark prop / wall roots Not Walkable so their tops never become elevated platforms.
            var markups = new List<NavMeshBuildMarkup>(obstacles.Count);
            var marked = new HashSet<Transform>();
            for (int i = 0; i < obstacles.Count; i++)
            {
                var root = obstacles[i].transform.root;
                if (!marked.Add(root)) continue;
                markups.Add(new NavMeshBuildMarkup
                {
                    root = root,
                    overrideArea = true,
                    area = AreaNotWalkable,
                    ignoreFromBuild = false
                });
            }

            // Collect only as Not Walkable carving geometry (props/walls). Floors are injected as flat slabs.
            var collected = new List<NavMeshBuildSource>();
            NavMeshBuilder.CollectSources(
                bounds, ~0, NavMeshCollectGeometry.PhysicsColliders, AreaNotWalkable, markups, collected);

            collected.RemoveAll(s =>
            {
                if (!(s.component is Collider col)) return true;
                if (!IsLevelGeometry(col)) return true;
                // Never keep raw floors/ramps/stairs — they create raised/sloped walkable polys.
                if (IsWalkableFloor(col) || IsRampOrStair(col)) return true;
                // Keep blocking / structural colliders as carve-outs.
                return !(IsBlockingProp(col) || IsStructuralObstacle(col));
            });

            // Force every remaining source to Not Walkable so prop tops cannot become platforms.
            for (int i = 0; i < collected.Count; i++)
            {
                var src = collected[i];
                src.area = AreaNotWalkable;
                collected[i] = src;
            }

            float floorBandY = EstimateFloorBandY(floors);

            // Slightly elevated crossings / bridges / decks — walkable slabs at their own height.
            for (int i = 0; i < colliders.Count; i++)
            {
                var col = colliders[i];
                if (floors.Contains(col)) continue;
                if (!IsElevatedCrossing(col, floorBandY)) continue;
                floors.Add(col);
            }

            int flatCount = AddWalkableFloorSlabs(collected, floors, floorBandY);
            if (flatCount == 0 && floors.Count > 0)
            {
                for (int i = 0; i < floors.Count; i++)
                    collected.Add(BuildFlatFloorSource(floors[i], ApproximateSurfaceY(floors[i])));
            }

            var settings = ResolveSettings(agentTypeId);
            var data = NavMeshBuilder.BuildNavMeshData(settings, collected, bounds, Vector3.zero, Quaternion.identity);
            string suffix = agentTypeId == BossAgentTypeId ? "_Boss" : "";
            data.name = scene.name + "_EnemyNavMesh" + suffix;
            return data;
        }

        /// <summary>
        /// Axis-aligned thin slab covering the collider's XZ footprint at a flat walk height.
        /// Avoids raised / tilted polygons from convex hulls and ramp meshes.
        /// </summary>
        static NavMeshBuildSource BuildFlatFloorSource(Collider col, float walkY)
        {
            var b = col.bounds;
            const float thickness = 0.12f;
            var center = new Vector3(b.center.x, walkY - thickness * 0.5f, b.center.z);
            var size = new Vector3(Mathf.Max(0.75f, b.size.x), thickness, Mathf.Max(0.75f, b.size.z));

            return new NavMeshBuildSource
            {
                shape = NavMeshBuildSourceShape.Box,
                transform = Matrix4x4.TRS(center, Quaternion.identity, Vector3.one),
                size = size,
                area = AreaWalkable,
                component = col,
                generateLinks = false
            };
        }

        /// <summary>
        /// Emit flat walkable slabs clustered by surface height so roads / crossings keep their elevation
        /// instead of being crushed onto the main ground band.
        /// </summary>
        static int AddWalkableFloorSlabs(List<NavMeshBuildSource> collected, List<Collider> floors, float mainFloorY)
        {
            var entries = new List<(Collider col, float y)>(floors.Count);
            for (int i = 0; i < floors.Count; i++)
            {
                var col = floors[i];
                float surfaceY = ApproximateSurfaceY(col);
                bool named = IsNamedCrossing(col);
                float rise = surfaceY - mainFloorY;
                // Keep main band + slightly elevated decks; named bridges/crossings may sit higher.
                if (!named && rise > MaxElevatedAboveMain) continue;
                if (!named && rise < -0.75f) continue;
                entries.Add((col, surfaceY));
            }

            if (entries.Count == 0) return 0;

            entries.Sort((a, b) => a.y.CompareTo(b.y));
            int added = 0;
            int bandStart = 0;
            while (bandStart < entries.Count)
            {
                float bandY = entries[bandStart].y;
                int bandEnd = bandStart + 1;
                float sum = bandY;
                while (bandEnd < entries.Count
                       && entries[bandEnd].y - bandY <= HeightBandMerge)
                {
                    sum += entries[bandEnd].y;
                    bandEnd++;
                }

                float walkY = sum / (bandEnd - bandStart);
                for (int i = bandStart; i < bandEnd; i++)
                {
                    collected.Add(BuildFlatFloorSource(entries[i].col, walkY));
                    added++;
                }
                bandStart = bandEnd;
            }
            return added;
        }

        /// <summary>
        /// Bridges, walkways, road crossings, and thin raised decks just above the main floor.
        /// </summary>
        public static bool IsElevatedCrossing(Collider col, float mainFloorY)
        {
            if (!IsLevelGeometry(col)) return false;
            if (IsStructuralObstacle(col)) return false;

            string path = ObjectPath(col.transform).ToLowerInvariant();
            if (ContainsAny(path,
                    "wall", "fence", "column", "prop_", "env_prop", "crate", "barrel",
                    "drum", "pipe", "flue", "cover", "door", "gate", "barrier",
                    "stair_", "_stairs", "stairs"))
                return false;

            var size = col.bounds.size;
            float surfaceY = ApproximateSurfaceY(col);
            float rise = surfaceY - mainFloorY;

            if (IsNamedCrossing(col))
            {
                // Prefer the deck / top plate, not tall support volumes.
                if (size.y > 2.5f && size.y > Mathf.Max(size.x, size.z) * 0.45f) return false;
                return rise >= -0.1f && rise <= Mathf.Max(MaxElevatedAboveMain, 8f);
            }

            // Thin horizontal platforms a short step above the main band (garage pads, raised tiles, etc.).
            if (rise < 0.05f || rise > MaxElevatedAboveMain) return false;
            if (size.y > 1.1f) return false;
            if (size.x < 1.5f || size.z < 1.5f) return false;

            // Staired-ground deck plates are flat crossings, not stair meshes.
            if (ContainsAny(path, "stairedground", "staired_ground")
                && size.y <= 0.55f && size.x >= 2f && size.z >= 2f)
                return true;

            if (ContainsAny(path, "ground_", "factory_ground", "road_", "floor", "garage", "tile",
                    "crossing", "crosswalk", "bridge", "walkway", "overpass"))
                return true;

            return col is BoxCollider && size.y <= 0.6f;
        }

        static bool IsNamedCrossing(Collider col)
        {
            if (col == null) return false;
            string path = ObjectPath(col.transform).ToLowerInvariant();
            return ContainsAny(path,
                "crossing", "crosswalk", "bridge", "walkway", "overpass",
                "catwalk", "footbridge", "support_set_v1_bridge");
        }

        static float ApproximateSurfaceY(Collider col)
        {
            var b = col.bounds;
            // Convex kit floors bulge upward — walkable asphalt is nearer the lower hull.
            if (col is MeshCollider)
                return Mathf.Lerp(b.min.y, b.max.y, 0.2f);
            return b.max.y;
        }

        static float EstimateFloorBandY(List<Collider> floors)
        {
            if (floors == null || floors.Count == 0) return 0f;
            var samples = new List<float>(floors.Count);
            for (int i = 0; i < floors.Count; i++)
            {
                var b = floors[i].bounds;
                // Large horizontal footprints dominate the main playable plane.
                float area = b.size.x * b.size.z;
                if (area < 4f) continue;
                samples.Add(ApproximateSurfaceY(floors[i]));
            }
            if (samples.Count == 0)
            {
                for (int i = 0; i < floors.Count; i++)
                    samples.Add(ApproximateSurfaceY(floors[i]));
            }
            samples.Sort();
            return samples[samples.Count / 2];
        }

        static NavMeshBuildSettings ResolveSettings(int agentTypeId)
        {
            NavMeshBuildSettings settings = default;
            bool found = false;
            for (int i = 0; i < NavMesh.GetSettingsCount(); i++)
            {
                var s = NavMesh.GetSettingsByIndex(i);
                if (s.agentTypeID == agentTypeId)
                {
                    settings = s;
                    found = true;
                    break;
                }
            }

            if (!found)
            {
                settings = NavMesh.GetSettingsByID(0);
                if (agentTypeId == BossAgentTypeId)
                {
                    settings.agentTypeID = BossAgentTypeId;
                    settings.agentRadius = 1.7f;
                    settings.agentHeight = 3.2f;
                }
            }

            // Keep bake nearly flat — steep kit faces must not become walkable slopes.
            settings.agentSlope = BakeAgentSlopeDegrees;
            settings.agentClimb = BakeAgentClimb;
            return settings;
        }

        public static bool IsLevelGeometry(Collider col)
        {
            if (col == null || !col.enabled || col.isTrigger || !col.gameObject.activeInHierarchy) return false;
            if (col is CharacterController) return false;
            if (col.GetComponentInParent<PlayerController>() != null) return false;
            if (col.GetComponentInParent<EnemyAI>() != null) return false;
            return true;
        }

        /// <summary>Main ground / road tiles robots should walk on (not stairs, ramps, or prop tops).</summary>
        public static bool IsWalkableFloor(Collider col)
        {
            if (!IsLevelGeometry(col)) return false;
            if (IsRampOrStair(col)) return false;

            string path = ObjectPath(col.transform).ToLowerInvariant();
            if (ContainsAny(path,
                    "stair_", "_stairs", "stairs", "road_up", "ramp", "slope", "column",
                    "wall", "fence", "prop_", "env_prop", "dock", "crate",
                    "barrel", "drum", "pipe", "flue", "cover"))
                return false;

            // Flat "StairedGround" deck plates are slightly elevated crossings.
            if (ContainsAny(path, "stairedground", "staired_ground"))
            {
                var deck = col.bounds.size;
                if (deck.y <= 0.55f && deck.x >= 2f && deck.z >= 2f)
                    return true;
                return false;
            }

            if (ContainsAny(path,
                    "ground_", "ground_modular", "factory_ground", "floor",
                    "road_", "road_set", "asphalt", "tile_floor", "walkway",
                    "crossing", "crosswalk", "bridge", "overpass", "catwalk"))
                return true;

            // Large flat-ish boxes near ground height with wide footprint.
            var size = col.bounds.size;
            if (col is BoxCollider && size.y <= 0.6f && size.x >= 2f && size.z >= 2f)
                return true;

            return false;
        }

        public static bool IsRampOrStair(Collider col)
        {
            if (col == null) return false;
            string path = ObjectPath(col.transform).ToLowerInvariant();
            var size = col.bounds.size;

            // Flat "StairedGround" deck plates are slightly elevated crossings, not stair volumes.
            if (ContainsAny(path, "stairedground", "staired_ground")
                && size.y <= 0.55f && size.x >= 2f && size.z >= 2f
                && !ContainsAny(path, "stair_", "_stairs", "stairs"))
                return false;

            if (ContainsAny(path, "stair_", "_stairs", "stairs", "road_up", "ramp", "slope"))
                return true;
            if (ContainsAny(path, "staired") && ContainsAny(path, "stair"))
                return true;

            // Steep mesh hulls: tall relative to footprint → treat as non-flat.
            float footprint = Mathf.Max(size.x, size.z);
            if (footprint > 0.5f && size.y > 0.85f && size.y > footprint * 0.35f)
            {
                if (ContainsAny(path, "ground", "road", "floor"))
                    return true;
            }
            return false;
        }

        static bool IsStructuralObstacle(Collider col)
        {
            if (!IsLevelGeometry(col)) return false;
            string path = ObjectPath(col.transform).ToLowerInvariant();
            return ContainsAny(path, "wall", "fence", "column", "door", "gate", "barrier");
        }

        /// <summary>Walls, crates, barrels, and other tall props robots must not walk through.</summary>
        public static bool IsBlockingProp(Collider col)
        {
            if (col == null) return false;
            var size = col.bounds.size;
            if (size.y >= 0.55f) return true;
            float horizontal = Mathf.Max(size.x, size.z);
            float thin = Mathf.Min(size.x, size.z);
            return size.y >= 0.35f && thin < 0.75f && horizontal > 1.2f;
        }

        static string ObjectPath(Transform t)
        {
            if (t == null) return string.Empty;
            var names = new List<string>();
            while (t != null)
            {
                names.Add(t.name);
                t = t.parent;
            }
            names.Reverse();
            return string.Join("/", names);
        }

        static bool ContainsAny(string haystack, params string[] needles)
        {
            for (int i = 0; i < needles.Length; i++)
            {
                if (haystack.IndexOf(needles[i], System.StringComparison.Ordinal) >= 0)
                    return true;
            }
            return false;
        }
    }
}
