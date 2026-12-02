using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;
using FPSGame;

namespace FPSGame.EditorTools
{
    /// <summary>
    /// Scatters DemoURP fire/smoke prefabs (UNI VFX) onto random NavMesh floor points in the open round.
    /// </summary>
    public static class BattlefieldFires
    {
        public const string RootName = "Battlefield Fires";
        public const int DefaultCount = 8;
        public const float MinSeparation = 3f;

        public struct EffectEntry
        {
            public string DisplayName;
            public string PrefabPath;
        }

        /// <summary>Effects from DemoURP.unity (default / non-colored variants).</summary>
        public static readonly EffectEntry[] Catalog =
        {
            new EffectEntry
            {
                DisplayName = "Small Fire",
                PrefabPath = "Assets/UNI VFX/Realistic Explosions, Fire & Smoke/Prefabs/UNI_Small_Fire.prefab"
            },
            new EffectEntry
            {
                DisplayName = "Thick Smoke",
                PrefabPath = "Assets/UNI VFX/Realistic Explosions, Fire & Smoke/Prefabs/UNI_Thick_Smoke.prefab"
            },
            new EffectEntry
            {
                DisplayName = "Long Smoke",
                PrefabPath = "Assets/UNI VFX/Realistic Explosions, Fire & Smoke/Prefabs/UNI_Long_Smoke.prefab"
            },
            new EffectEntry
            {
                DisplayName = "Steam Evaporation",
                PrefabPath = "Assets/UNI VFX/Realistic Explosions, Fire & Smoke/Prefabs/UNI_Steam_Evaporation.prefab"
            },
            new EffectEntry
            {
                DisplayName = "Small Smoke",
                PrefabPath = "Assets/UNI VFX/Realistic Explosions, Fire & Smoke/Prefabs/UNI_Small_Smoke.prefab"
            },
            new EffectEntry
            {
                DisplayName = "Bonfire",
                PrefabPath = "Assets/UNI VFX/Realistic Explosions, Fire & Smoke/Prefabs/UNI_Bonfire.prefab"
            },
            new EffectEntry
            {
                DisplayName = "Ground Fire",
                PrefabPath = "Assets/UNI VFX/Realistic Explosions, Fire & Smoke/Prefabs/UNI_Ground_Fire.prefab"
            },
        };

        public static string CatalogDescription()
        {
            var sb = new StringBuilder();
            sb.AppendLine($"Uses {Catalog.Length} DemoURP effect types (random pick per spawn):");
            for (int i = 0; i < Catalog.Length; i++)
                sb.AppendLine($"  {i + 1}. {Catalog[i].DisplayName}");
            return sb.ToString().TrimEnd();
        }

        public static int CountInActiveScene()
        {
            var root = GameObject.Find(RootName);
            if (root == null) return 0;
            int n = 0;
            for (int i = 0; i < root.transform.childCount; i++)
                if (root.transform.GetChild(i) != null) n++;
            return n;
        }

        /// <summary>Raycasts each fire under the Battlefield Fires root down onto the floor.</summary>
        public static int SnapAllToGround()
        {
            var root = GameObject.Find(RootName);
            if (root == null)
            {
                Debug.LogWarning($"[FPSGame] No '{RootName}' object in the scene.");
                return 0;
            }

            Undo.IncrementCurrentGroup();
            int undo = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Snap Fires To Ground");

            int snapped = 0;
            for (int i = 0; i < root.transform.childCount; i++)
            {
                var child = root.transform.GetChild(i);
                if (child == null) continue;
                if (!TrySnapTransformToGround(child)) continue;
                snapped++;
            }

            Undo.CollapseUndoOperations(undo);
            if (snapped > 0)
            {
                EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
                Debug.Log($"[FPSGame] Snapped {snapped} fire/smoke effect(s) to the ground.");
            }
            else
                Debug.LogWarning("[FPSGame] Could not snap any fires to the ground.");
            return snapped;
        }

        static bool TrySnapTransformToGround(Transform target)
        {
            var origin = target.position + Vector3.up * 40f;
            var hits = Physics.RaycastAll(origin, Vector3.down, 120f, ~0, QueryTriggerInteraction.Ignore);
            if (hits == null || hits.Length == 0) return false;
            System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));

            foreach (var hit in hits)
            {
                if (hit.collider == null) continue;
                if (hit.collider.transform.IsChildOf(target)) continue;
                // Skip other fire VFX volumes if they have colliders.
                var parent = hit.collider.transform;
                while (parent != null)
                {
                    if (parent.name == RootName) break;
                    parent = parent.parent;
                }
                if (parent != null && parent.name == RootName) continue;

                Undo.RecordObject(target, "Snap Fire To Ground");
                var pos = target.position;
                pos.y = hit.point.y + 0.02f;
                target.position = pos;
                EditorUtility.SetDirty(target);
                return true;
            }
            return false;
        }

        public static void ScatterInActiveScene() => ScatterInActiveScene(DefaultCount);

        public static void ScatterInActiveScene(int count)
        {
            count = Mathf.Clamp(count, 1, 64);
            var scene = SceneManager.GetActiveScene();
            if (!scene.IsValid() || string.IsNullOrEmpty(scene.path))
            {
                Debug.LogWarning("[FPSGame] Save the round scene before scattering fires.");
                return;
            }
            if (scene.path.Replace('\\', '/').EndsWith("MainMenu.unity"))
            {
                Debug.LogWarning("[FPSGame] Open a round scene to scatter battlefield fires.");
                return;
            }
            if (Object.FindAnyObjectByType<EnemySpawner>() == null)
            {
                Debug.LogWarning("[FPSGame] This scene has no round spawner.");
                return;
            }

            var prefabs = LoadCatalogPrefabs();
            if (prefabs.Count == 0)
            {
                Debug.LogError("[FPSGame] No DemoURP fire/smoke prefabs found under UNI VFX.");
                return;
            }

            var points = CollectFloorPoints(count);
            if (points.Count == 0)
            {
                Debug.LogWarning("[FPSGame] Could not find floor positions for fires.");
                return;
            }

            var existing = GameObject.Find(RootName);
            if (existing != null) Undo.DestroyObjectImmediate(existing);

            var root = new GameObject(RootName);
            Undo.RegisterCreatedObjectUndo(root, "Scatter Battlefield Fires");
            SceneManager.MoveGameObjectToScene(root, scene);

            var placed = new Dictionary<string, int>();
            for (int i = 0; i < points.Count; i++)
            {
                int pick = Random.Range(0, prefabs.Count);
                var entry = prefabs[pick];
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(entry.prefab, scene);
                Undo.RegisterCreatedObjectUndo(instance, "Scatter Battlefield Fires");
                instance.name = $"{entry.displayName}_{i + 1:00}";
                instance.transform.SetParent(root.transform, true);
                instance.transform.position = points[i];
                instance.transform.rotation = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f);

                if (!placed.ContainsKey(entry.displayName)) placed[entry.displayName] = 0;
                placed[entry.displayName]++;
            }

            EditorSceneManager.MarkSceneDirty(scene);
            Selection.activeGameObject = root;

            var summary = new StringBuilder();
            summary.Append($"[FPSGame] Placed {points.Count} fire/smoke effects in {scene.name}:");
            foreach (var kv in placed)
                summary.Append($" {kv.Key}×{kv.Value};");
            Debug.Log(summary.ToString());
        }

        struct LoadedPrefab
        {
            public string displayName;
            public GameObject prefab;
        }

        static List<LoadedPrefab> LoadCatalogPrefabs()
        {
            var list = new List<LoadedPrefab>();
            foreach (var entry in Catalog)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(entry.PrefabPath);
                if (prefab == null)
                {
                    Debug.LogWarning($"[FPSGame] Missing fire prefab: {entry.PrefabPath}");
                    continue;
                }
                list.Add(new LoadedPrefab { displayName = entry.DisplayName, prefab = prefab });
            }
            return list;
        }

        static List<Vector3> CollectFloorPoints(int count)
        {
            var points = new List<Vector3>();
            var nav = Object.FindAnyObjectByType<EnemyNavMesh>();
            var added = default(NavMeshDataInstance);
            bool hasNav = false;
            try
            {
                if (nav != null && nav.bakedData != null)
                {
                    added = NavMesh.AddNavMeshData(nav.bakedData);
                    hasNav = true;
                }
                var tri = NavMesh.CalculateTriangulation();
                if (tri.vertices == null || tri.indices == null || tri.indices.Length < 3)
                    return points;

                int triangles = tri.indices.Length / 3;
                for (int n = 0; n < count * 12 && points.Count < count; n++)
                {
                    int t = Random.Range(0, triangles) * 3;
                    var a = tri.vertices[tri.indices[t]];
                    var b = tri.vertices[tri.indices[t + 1]];
                    var c = tri.vertices[tri.indices[t + 2]];
                    float u = Random.value;
                    float v = Random.value;
                    if (u + v > 1f) { u = 1f - u; v = 1f - v; }
                    var point = a + (b - a) * u + (c - a) * v;
                    point.y += 0.02f;
                    if (TooClose(points, point, MinSeparation)) continue;
                    points.Add(point);
                }
            }
            finally
            {
                if (hasNav) NavMesh.RemoveNavMeshData(added);
            }
            return points;
        }

        static bool TooClose(List<Vector3> points, Vector3 point, float gap)
        {
            float gapSq = gap * gap;
            foreach (var other in points)
                if ((other - point).sqrMagnitude < gapSq) return true;
            return false;
        }
    }
}
