using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceLocations;
using UnityEngine.ResourceManagement.ResourceProviders;
using UnityEngine.SceneManagement;

namespace FPSGame
{
    /// <summary>
    /// Loads round scenes from Build Settings or Addressables (slim player builds keep only MainMenu built-in).
    /// </summary>
    public static class SceneLoad
    {
        public static bool IsAvailable(string key)
        {
            if (string.IsNullOrWhiteSpace(key)) return false;
            key = key.Trim();
            if (Application.CanStreamedLevelBeLoaded(key)) return true;

            string name = SceneNameFromKey(key);
            if (!string.IsNullOrEmpty(name) && name != key && Application.CanStreamedLevelBeLoaded(name))
                return true;

#if UNITY_EDITOR
            if (key.EndsWith(".unity", System.StringComparison.OrdinalIgnoreCase) && System.IO.File.Exists(key))
                return true;
            if (!string.IsNullOrEmpty(name) && System.IO.File.Exists("Assets/Game/Scenes/" + name + ".unity"))
                return true;
#endif
            return HasAddressable(key) || (!string.IsNullOrEmpty(name) && name != key && HasAddressable(name));
        }

        public static IEnumerator LoadAsync(string key)
        {
            if (string.IsNullOrWhiteSpace(key)) yield break;
            key = key.Trim();

            string builtIn = ResolveBuiltInKey(key);
            if (!string.IsNullOrEmpty(builtIn))
            {
                var op = SceneManager.LoadSceneAsync(builtIn);
                while (op != null && !op.isDone) yield return null;
                yield break;
            }

            string address = ResolveAddressableKey(key);
            if (string.IsNullOrEmpty(address))
            {
                Debug.LogError("[SceneLoad] Scene not found in Build Settings or Addressables: " + key);
                yield break;
            }

            var handle = Addressables.LoadSceneAsync(address, LoadSceneMode.Single);
            while (!handle.IsDone) yield return null;
            if (handle.Status != AsyncOperationStatus.Succeeded)
                Debug.LogError("[SceneLoad] Addressable scene load failed: " + address + " (" + handle.OperationException + ")");
        }

        static string ResolveBuiltInKey(string key)
        {
            if (Application.CanStreamedLevelBeLoaded(key)) return key;
            string name = SceneNameFromKey(key);
            if (!string.IsNullOrEmpty(name) && Application.CanStreamedLevelBeLoaded(name)) return name;
            return null;
        }

        static string ResolveAddressableKey(string key)
        {
            if (HasAddressable(key)) return key;
            string name = SceneNameFromKey(key);
            if (!string.IsNullOrEmpty(name) && HasAddressable(name)) return name;
            if (key.EndsWith(".unity", System.StringComparison.OrdinalIgnoreCase) && HasAddressable(key.Replace('\\', '/')))
                return key.Replace('\\', '/');
            return null;
        }

        static bool HasAddressable(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            try
            {
                var handle = Addressables.LoadResourceLocationsAsync(key);
                IList<IResourceLocation> locs = handle.WaitForCompletion();
                bool found = false;
                if (locs != null)
                {
                    for (int i = 0; i < locs.Count; i++)
                    {
                        if (locs[i] == null) continue;
                        if (locs[i].ResourceType == typeof(SceneInstance) ||
                            locs[i].ResourceType == typeof(Scene) ||
                            string.Equals(locs[i].ResourceType?.Name, "SceneInstance", System.StringComparison.Ordinal))
                        {
                            found = true;
                            break;
                        }
                    }
                }
                Addressables.Release(handle);
                return found;
            }
            catch (System.Exception)
            {
                return false;
            }
        }

        static string SceneNameFromKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            key = key.Replace('\\', '/');
            if (key.EndsWith(".unity", System.StringComparison.OrdinalIgnoreCase))
                return System.IO.Path.GetFileNameWithoutExtension(key);
            if (key.Contains("/")) return System.IO.Path.GetFileNameWithoutExtension(key);
            return key;
        }
    }
}
