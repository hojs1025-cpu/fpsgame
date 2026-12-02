using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

namespace FPSGame.EditorTools
{
    /// <summary>
    /// Builds a random combat zone from the SciFi Warehouse Kit modular pieces
    /// (6m floor tiles, walls, pillars, crates, shelves).
    /// </summary>
    public static class ModularZoneGenerator
    {
        public const string ZoneRootName = "=== RANDOM ZONE ===";
        const float TileSize = 6f;
        const string Kit = "Assets/SciFi Warehouse Kit/Prefabs";

        static readonly string[] FloorPaths =
        {
            Kit + "/Structures/Floor/Floor Tile 01.prefab",
            Kit + "/Structures/Floor/Floor Tile 02.prefab",
            Kit + "/Structures/Floor/Floor Tile 03.prefab",
            Kit + "/Structures/Floor/Floor Tile 04.prefab",
        };

        static readonly string[] WallPaths =
        {
            Kit + "/Structures/Walls/Wall Plain.prefab",
            Kit + "/Structures/Walls/Wall Window.prefab",
            Kit + "/Structures/Walls/Wall Corridor.prefab",
        };

        const string WallDoorPath = Kit + "/Structures/Walls/Wall Door.prefab";
        const string PillarPath = Kit + "/Structures/Pillars and Beams/Pillar.prefab";
        const string CeilingPath = Kit + "/Structures/Ceiling/Ceiling Closed.prefab";

        static readonly string[] CoverPaths =
        {
            Kit + "/Props/Crates Barrels Pallets/Crate Short.prefab",
            Kit + "/Props/Crates Barrels Pallets/Crate Long.prefab",
            Kit + "/Props/Crates Barrels Pallets/Pallet Variations/Pallet Variation 03.prefab",
            Kit + "/Props/Shelves/Shelves Empty.prefab",
            Kit + "/Props/Shelves/Shelf Variation 05.prefab",
        };

        /// <summary>
        /// Creates (or replaces) a modular zone. Returns the root, or null on failure.
        /// </summary>
        public static GameObject Generate(int widthTiles, int depthTiles, float distanceFromPlayer, bool rebakeNavMesh, bool placeSpawnPoints)
        {
            widthTiles = Mathf.Clamp(widthTiles, 2, 8);
            depthTiles = Mathf.Clamp(depthTiles, 2, 8);

            var anchor = GameObject.Find("User-Position");
            if (anchor == null)
            {
                Debug.LogError("[FPSGame] User-Position not found.");
                return null;
            }

            var floors = LoadAll(FloorPaths);
            var walls = LoadAll(WallPaths);
            var door = AssetDatabase.LoadAssetAtPath<GameObject>(WallDoorPath);
            var pillar = AssetDatabase.LoadAssetAtPath<GameObject>(PillarPath);
            var ceiling = AssetDatabase.LoadAssetAtPath<GameObject>(CeilingPath);
            var covers = LoadAll(CoverPaths);
            if (floors.Count == 0 || walls.Count == 0)
            {
                Debug.LogError("[FPSGame] SciFi Warehouse Kit floor/wall prefabs missing.");
                return null;
            }

            var existing = GameObject.Find(ZoneRootName);
            if (existing != null) Undo.DestroyObjectImmediate(existing);

            var root = new GameObject(ZoneRootName);
            Undo.RegisterCreatedObjectUndo(root, "Generate Random Zone");

            var rng = new System.Random();
            var playerPos = anchor.transform.position;
            var forward = anchor.transform.forward;
            forward.y = 0f;
            if (forward.sqrMagnitude < 0.01f) forward = Vector3.forward;
            forward.Normalize();
            // Angle the zone so it sits in front of the player with a random yaw.
            float yaw = (float)(rng.NextDouble() * 50.0 - 25.0);
            var toZone = Quaternion.Euler(0f, yaw, 0f) * forward;
            var origin = playerPos + toZone * distanceFromPlayer;
            origin.y = playerPos.y;

            // Snap origin so the zone's near edge faces the player roughly.
            float zoneWidth = widthTiles * TileSize;
            float zoneDepth = depthTiles * TileSize;
            origin -= toZone * (zoneDepth * 0.5f);
            var rotation = Quaternion.LookRotation(toZone, Vector3.up);
            root.transform.SetPositionAndRotation(origin, rotation);

            var floorRoot = new GameObject("Floors").transform;
            floorRoot.SetParent(root.transform, false);
            var wallRoot = new GameObject("Walls").transform;
            wallRoot.SetParent(root.transform, false);
            var propRoot = new GameObject("Props").transform;
            propRoot.SetParent(root.transform, false);

            // Floors: tiles are authored with pivot at a corner and mesh extending +X/+Z.
            for (int x = 0; x < widthTiles; x++)
            for (int z = 0; z < depthTiles; z++)
            {
                var tile = (GameObject)PrefabUtility.InstantiatePrefab(floors[rng.Next(floors.Count)], floorRoot);
                tile.transform.localPosition = new Vector3(x * TileSize - zoneWidth * 0.5f, 0f, z * TileSize);
                Undo.RegisterCreatedObjectUndo(tile, "Generate Random Zone");

                if (ceiling != null && rng.NextDouble() < 0.55)
                {
                    var ceil = (GameObject)PrefabUtility.InstantiatePrefab(ceiling, floorRoot);
                    ceil.transform.localPosition = tile.transform.localPosition;
                    Undo.RegisterCreatedObjectUndo(ceil, "Generate Random Zone");
                }
            }

            // Outer walls along each edge. Leave 1–2 door gaps so enemies/player can enter.
            PlaceEdgeWalls(wallRoot, walls, door, widthTiles, depthTiles, zoneWidth, rng);
            PlaceCorners(wallRoot, pillar, widthTiles, depthTiles, zoneWidth);

            // Interior cover / shelves.
            int coverCount = Mathf.Clamp(widthTiles * depthTiles / 2, 3, 12);
            for (int i = 0; i < coverCount && covers.Count > 0; i++)
            {
                float lx = (float)(rng.NextDouble() * (zoneWidth - 2f) - zoneWidth * 0.5f + 1f);
                float lz = (float)(rng.NextDouble() * (zoneDepth - 2f) + 1f);
                // Keep the center lane somewhat open.
                if (Mathf.Abs(lx) < 1.2f && lz > zoneDepth * 0.3f && lz < zoneDepth * 0.7f) continue;

                var prefab = covers[rng.Next(covers.Count)];
                var prop = (GameObject)PrefabUtility.InstantiatePrefab(prefab, propRoot);
                prop.transform.localPosition = new Vector3(lx, 0f, lz);
                prop.transform.localRotation = Quaternion.Euler(0f, rng.Next(0, 4) * 90f, 0f);
                Undo.RegisterCreatedObjectUndo(prop, "Generate Random Zone");
            }

            Selection.activeGameObject = root;
            SceneView.lastActiveSceneView?.FrameSelected();
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
            Debug.Log($"[FPSGame] Random zone {widthTiles}x{depthTiles} created at {origin}.");

            if (rebakeNavMesh)
            {
                FPSGameSetup.RebakeNavMenu();
            }

            if (placeSpawnPoints)
            {
                // Prefer spawn points around the new zone (still uses navmesh near the player).
                FPSGameSetup.RandomizeEnemySpawnPoints(8, Mathf.Max(8f, distanceFromPlayer - 6f), distanceFromPlayer + zoneDepth + 8f);
            }

            return root;
        }

        static void PlaceEdgeWalls(Transform wallRoot, List<GameObject> walls, GameObject door, int widthTiles, int depthTiles, float zoneWidth, System.Random rng)
        {
            float zoneDepth = depthTiles * TileSize;
            int doorSide = rng.Next(0, 4); // 0=near(-Z relative? our tiles go +Z from origin), 1=far, 2=left, 3=right
            // Near edge is z=0 (toward player), far is z=depth.

            // North/South edges (along X), walls face outward. Wall mesh extends +Z locally and is thin on X.
            // Our Wall Plain: size (0.3, 10, 6) centered at local (0,4,3) — so place at edge and rotate.
            for (int x = 0; x < widthTiles; x++)
            {
                float lx = x * TileSize - zoneWidth * 0.5f;
                bool nearDoor = doorSide == 0 && x == widthTiles / 2;
                bool farDoor = doorSide == 1 && x == widthTiles / 2;
                PlaceWall(wallRoot, nearDoor && door != null ? door : walls[rng.Next(walls.Count)],
                    new Vector3(lx, 0f, 0f), Quaternion.Euler(0f, 180f, 0f));
                PlaceWall(wallRoot, farDoor && door != null ? door : walls[rng.Next(walls.Count)],
                    new Vector3(lx + TileSize, 0f, zoneDepth), Quaternion.Euler(0f, 0f, 0f));
            }

            for (int z = 0; z < depthTiles; z++)
            {
                float lz = z * TileSize;
                bool leftDoor = doorSide == 2 && z == depthTiles / 2;
                bool rightDoor = doorSide == 3 && z == depthTiles / 2;
                PlaceWall(wallRoot, leftDoor && door != null ? door : walls[rng.Next(walls.Count)],
                    new Vector3(-zoneWidth * 0.5f, 0f, lz + TileSize), Quaternion.Euler(0f, 90f, 0f));
                PlaceWall(wallRoot, rightDoor && door != null ? door : walls[rng.Next(walls.Count)],
                    new Vector3(zoneWidth * 0.5f, 0f, lz), Quaternion.Euler(0f, -90f, 0f));
            }
        }

        static void PlaceCorners(Transform wallRoot, GameObject pillar, int widthTiles, int depthTiles, float zoneWidth)
        {
            if (pillar == null) return;
            float zoneDepth = depthTiles * TileSize;
            var corners = new[]
            {
                new Vector3(-zoneWidth * 0.5f, 0f, 0f),
                new Vector3(zoneWidth * 0.5f, 0f, 0f),
                new Vector3(-zoneWidth * 0.5f, 0f, zoneDepth),
                new Vector3(zoneWidth * 0.5f, 0f, zoneDepth),
            };
            foreach (var c in corners)
            {
                var p = (GameObject)PrefabUtility.InstantiatePrefab(pillar, wallRoot);
                p.transform.localPosition = c;
                Undo.RegisterCreatedObjectUndo(p, "Generate Random Zone");
            }
        }

        static void PlaceWall(Transform parent, GameObject prefab, Vector3 localPos, Quaternion localRot)
        {
            var wall = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            wall.transform.localPosition = localPos;
            wall.transform.localRotation = localRot;
            Undo.RegisterCreatedObjectUndo(wall, "Generate Random Zone");
        }

        static List<GameObject> LoadAll(string[] paths)
        {
            var list = new List<GameObject>();
            foreach (var p in paths)
            {
                var go = AssetDatabase.LoadAssetAtPath<GameObject>(p);
                if (go != null) list.Add(go);
            }
            return list;
        }
    }

    public class ModularZoneWindow : EditorWindow
    {
        int m_Width = 4;
        int m_Depth = 4;
        float m_Distance = 22f;
        bool m_Rebake = true;
        bool m_SpawnPoints = false;

        [MenuItem("FPSGame/Generate Random Zone…", priority = 46)]
        public static void Open()
        {
            var window = GetWindow<ModularZoneWindow>("Random Zone");
            window.minSize = new Vector2(340, 220);
            window.Show();
        }

        void OnGUI()
        {
            GUILayout.Label("Modular Random Zone", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "Builds a random arena from the SciFi Warehouse Kit (floor tiles, walls, doors, pillars, crates). " +
                "Replaces the previous === RANDOM ZONE === if one exists.",
                MessageType.Info);

            m_Width = EditorGUILayout.IntSlider("Width (tiles)", m_Width, 2, 8);
            m_Depth = EditorGUILayout.IntSlider("Depth (tiles)", m_Depth, 2, 8);
            m_Distance = EditorGUILayout.Slider("Distance from player", m_Distance, 12f, 40f);
            m_Rebake = EditorGUILayout.Toggle("Rebake enemy NavMesh", m_Rebake);
            m_SpawnPoints = EditorGUILayout.Toggle("Also randomize spawn points", m_SpawnPoints);

            GUILayout.Space(12);
            var previous = GUI.backgroundColor;
            GUI.backgroundColor = new Color(0.4f, 0.75f, 1f);
            if (GUILayout.Button("Generate Random Zone", GUILayout.Height(40)))
            {
                var root = ModularZoneGenerator.Generate(m_Width, m_Depth, m_Distance, m_Rebake, m_SpawnPoints);
                ShowNotification(new GUIContent(root != null ? "Zone created" : "Failed — see Console"));
            }
            GUI.backgroundColor = previous;
        }
    }
}
