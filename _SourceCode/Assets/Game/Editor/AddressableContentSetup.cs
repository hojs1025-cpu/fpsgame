using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.AddressableAssets.Settings.GroupSchemas;
using UnityEngine;

namespace FPSGame.EditorTools
{
    /// <summary>
    /// Marks gameplay round scenes as Addressable and keeps only MainMenu in Player Build Settings.
    /// </summary>
    public static class AddressableContentSetup
    {
        public const string RoundScenesGroupName = "Round Scenes";
        public const string MainMenuScenePath = RoundToolsWindow.MainMenuScenePath;

        [MenuItem("FPSGame/Build Size/1. Configure Addressable Round Scenes")]
        public static void ConfigureFromMenu()
        {
            int count = EnsureRoundScenesAddressable();
            Debug.Log($"[BuildSize] Addressable round scenes configured ({count} entries). MainMenu stays in Build Settings.");
        }

        public static int EnsureRoundScenesAddressable(RoundCatalog catalog = null)
        {
            var settings = AddressableAssetSettingsDefaultObject.GetSettings(true);
            if (settings == null)
            {
                Debug.LogError("[BuildSize] AddressableAssetSettings missing.");
                return 0;
            }

            settings.BuildAddressablesWithPlayerBuild = AddressableAssetSettings.PlayerBuildOption.BuildWithPlayer;

            var group = GetOrCreateRoundScenesGroup(settings);
            ConfigureGroupForSize(group);

            if (catalog == null) catalog = RoundCatalog.Load();
            var paths = CollectRoundScenePaths(catalog);

            int added = 0;
            foreach (var path in paths)
            {
                if (MakeAddressableScene(settings, group, path))
                    added++;
            }

            // Only Main Menu stays in the player data file.
            EditorBuildSettings.scenes = new[]
            {
                new EditorBuildSettingsScene(MainMenuScenePath, true)
            };

            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssets();
            return added;
        }

        static AddressableAssetGroup GetOrCreateRoundScenesGroup(AddressableAssetSettings settings)
        {
            var group = settings.FindGroup(RoundScenesGroupName);
            if (group != null) return group;

            group = settings.CreateGroup(
                RoundScenesGroupName,
                false,
                false,
                true,
                null,
                typeof(BundledAssetGroupSchema),
                typeof(ContentUpdateGroupSchema));
            return group;
        }

        static void ConfigureGroupForSize(AddressableAssetGroup group)
        {
            if (group == null) return;
            var bundled = group.GetSchema<BundledAssetGroupSchema>();
            if (bundled == null) bundled = group.AddSchema<BundledAssetGroupSchema>();

            bundled.IncludeInBuild = true;
            // LZ4 for local StreamingAssets. PackTogether avoids duplicating shared level art across rounds.
            bundled.Compression = BundledAssetGroupSchema.BundleCompressionMode.LZ4;
            bundled.BundleMode = BundledAssetGroupSchema.BundlePackingMode.PackTogether;
            bundled.UseAssetBundleCrc = true;
            bundled.UseAssetBundleCache = true;
            EditorUtility.SetDirty(bundled);

            var update = group.GetSchema<ContentUpdateGroupSchema>();
            if (update == null) update = group.AddSchema<ContentUpdateGroupSchema>();
            update.StaticContent = true;
            EditorUtility.SetDirty(update);
        }

        static List<string> CollectRoundScenePaths(RoundCatalog catalog)
        {
            var paths = new List<string>();
            void Add(string path)
            {
                if (string.IsNullOrWhiteSpace(path)) return;
                path = path.Replace('\\', '/');
                if (!path.EndsWith(".unity", System.StringComparison.OrdinalIgnoreCase)) return;
                if (PathsEqual(path, MainMenuScenePath)) return;
                if (!File.Exists(path)) return;
                if (paths.Any(p => PathsEqual(p, path))) return;
                paths.Add(path);
            }

            if (catalog != null && catalog.rounds != null)
            {
                foreach (var round in catalog.rounds)
                    if (round != null) Add(round.scenePath);
            }

            // Only catalog rounds — avoid packing editor/test scenes (e.g. VisualVerification) into the build.
            return paths;
        }

        static bool MakeAddressableScene(AddressableAssetSettings settings, AddressableAssetGroup group, string path)
        {
            path = path.Replace('\\', '/');
            string guid = AssetDatabase.AssetPathToGUID(path);
            if (string.IsNullOrEmpty(guid)) return false;

            var entry = settings.FindAssetEntry(guid);
            if (entry == null)
                entry = settings.CreateOrMoveEntry(guid, group, false, false);
            else if (entry.parentGroup != group)
                settings.MoveEntry(entry, group, false, false);

            string sceneName = Path.GetFileNameWithoutExtension(path);
            entry.SetAddress(sceneName);
            entry.SetLabel("round", true, true, false);
            // Path also locatable for catalog scenePath keys.
            entry.SetLabel("default", true, true, false);
            EditorUtility.SetDirty(group);
            return true;
        }

        static bool PathsEqual(string a, string b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
            return string.Equals(a.Replace('\\', '/'), b.Replace('\\', '/'), System.StringComparison.OrdinalIgnoreCase);
        }
    }
}
