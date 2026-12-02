using UnityEditor;
using UnityEngine;

namespace FPSGame.EditorTools
{
    /// <summary>
    /// Shrinks Windows player size: texture caps + crunch, audio Vorbis, Addressable rounds, strip settings.
    /// Target: total install under ~450MB (was ~1GB data.unity3d from 4K/uncompressed textures).
    /// </summary>
    public static class BuildSizeOptimizer
    {
        const int DefaultMaxTextureSize = 1024;
        const int UiMaxTextureSize = 2048;

        [MenuItem("FPSGame/Build Size/Prepare Slim Windows Build (<450MB)")]
        public static void PrepareSlimWindowsBuild()
        {
            try
            {
                EditorUtility.DisplayProgressBar("Build Size", "Player settings…", 0.05f);
                ApplyPlayerSettings();

                EditorUtility.DisplayProgressBar("Build Size", "Addressable round scenes…", 0.15f);
                AddressableContentSetup.EnsureRoundScenesAddressable();

                EditorUtility.DisplayProgressBar("Build Size", "Compressing textures…", 0.35f);
                int textures = OptimizeTextures();

                EditorUtility.DisplayProgressBar("Build Size", "Compressing audio…", 0.75f);
                int audio = OptimizeAudio();

                EditorUtility.DisplayProgressBar("Build Size", "Mesh compression…", 0.9f);
                int meshes = OptimizeMeshes();

                AssetDatabase.SaveAssets();
                Debug.Log(
                    $"[BuildSize] Slim Windows prep done. textures={textures}, audio={audio}, meshes={meshes}.\n" +
                    "Next: Build > New Build > Default Build Script (Addressables), then Build Windows x64 with LZ4HC.\n" +
                    "Only MainMenu is in Build Settings; rounds load from Addressables StreamingAssets.");
                EditorUtility.DisplayDialog(
                    "Slim Windows Build Ready",
                    "Configured Addressables + compression.\n\n" +
                    "1) Window → Asset Management → Addressables → Groups → Build → New Build → Default Build Script\n" +
                    "2) File → Build Settings → Windows → Compression LZ4HC → Build\n\n" +
                    "Expect total build folder under ~450MB (data.unity3d much smaller; content in StreamingAssets).",
                    "OK");
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
        }

        [MenuItem("FPSGame/Build Size/2. Optimize Textures (1024 + Crunch)")]
        public static void OptimizeTexturesMenu()
        {
            int n = OptimizeTextures();
            AssetDatabase.SaveAssets();
            Debug.Log($"[BuildSize] Optimized {n} textures.");
        }

        [MenuItem("FPSGame/Build Size/3. Optimize Audio (Vorbis)")]
        public static void OptimizeAudioMenu()
        {
            int n = OptimizeAudio();
            AssetDatabase.SaveAssets();
            Debug.Log($"[BuildSize] Optimized {n} audio clips.");
        }

        [MenuItem("FPSGame/Build Size/4. Apply Player Strip Settings")]
        public static void ApplyPlayerSettingsMenu()
        {
            ApplyPlayerSettings();
            Debug.Log("[BuildSize] Player strip / mip settings applied.");
        }

        public static void ApplyPlayerSettings()
        {
            PlayerSettings.mipStripping = true;
            PlayerSettings.SetManagedStrippingLevel(BuildTargetGroup.Standalone, ManagedStrippingLevel.High);
            PlayerSettings.stripEngineCode = true;
        }

        public static int OptimizeTextures()
        {
            string[] guids = AssetDatabase.FindAssets("t:Texture2D");
            int changed = 0;
            AssetDatabase.StartAssetEditing();
            try
            {
                for (int i = 0; i < guids.Length; i++)
                {
                    string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                    if (ShouldSkipTexturePath(path)) continue;
                    if (i % 50 == 0)
                        EditorUtility.DisplayProgressBar("Textures", path, (float)i / Mathf.Max(1, guids.Length));

                    var importer = AssetImporter.GetAtPath(path) as TextureImporter;
                    if (importer == null) continue;
                    if (!ApplyTextureImporter(importer, path)) continue;
                    AssetDatabase.WriteImportSettingsIfDirty(path);
                    changed++;
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
                EditorUtility.ClearProgressBar();
            }
            return changed;
        }

        static bool ApplyTextureImporter(TextureImporter importer, string path)
        {
            bool dirty = false;
            int maxSize = IsUiOrFontPath(path) ? UiMaxTextureSize : DefaultMaxTextureSize;

            // Lightmaps / HDR stay larger for quality.
            if (importer.textureType == TextureImporterType.Lightmap ||
                importer.textureType == TextureImporterType.DirectionalLightmap ||
                importer.textureType == TextureImporterType.Shadowmask)
                maxSize = Mathf.Max(maxSize, 2048);

            if (EnsurePlatform(importer, "DefaultTexturePlatform", maxSize, preferCrunch: true)) dirty = true;
            if (EnsurePlatform(importer, "Standalone", maxSize, preferCrunch: true)) dirty = true;

            if (importer.isReadable)
            {
                // Keep readable only when required; most game textures are not.
                if (!path.Contains("/Resources/") && importer.textureType != TextureImporterType.NormalMap)
                {
                    // Do not flip isReadable automatically — can break scripts. Skip.
                }
            }

            return dirty;
        }

        static bool EnsurePlatform(TextureImporter importer, string platform, int maxSize, bool preferCrunch)
        {
            var settings = importer.GetPlatformTextureSettings(platform);
            bool dirty = false;

            if (!settings.overridden && platform != "DefaultTexturePlatform")
            {
                settings.overridden = true;
                dirty = true;
            }

            if (settings.maxTextureSize > maxSize)
            {
                settings.maxTextureSize = maxSize;
                dirty = true;
            }

            // 0 = None (uncompressed) — force compressed.
            if (settings.textureCompression == TextureImporterCompression.Uncompressed)
            {
                settings.textureCompression = TextureImporterCompression.Compressed;
                dirty = true;
            }

            // Crunch shrinks Standalone downloads; skip for Normal maps if format fights crunch.
            bool canCrunch = preferCrunch &&
                             importer.textureType != TextureImporterType.NormalMap &&
                             importer.textureType != TextureImporterType.SingleChannel &&
                             importer.textureType != TextureImporterType.Cookie;

            if (canCrunch && !settings.crunchedCompression)
            {
                settings.crunchedCompression = true;
                settings.compressionQuality = 50;
                dirty = true;
            }

            if (dirty)
                importer.SetPlatformTextureSettings(settings);
            return dirty;
        }

        static bool ShouldSkipTexturePath(string path)
        {
            if (string.IsNullOrEmpty(path)) return true;
            path = path.Replace('\\', '/');
            if (path.StartsWith("Packages/")) return true;
            if (path.Contains("/Editor/")) return true;
            if (path.Contains("TextMesh Pro/Resources/Fonts")) return true;
            return false;
        }

        static bool IsUiOrFontPath(string path)
        {
            path = path.Replace('\\', '/');
            return path.Contains("/UI/") || path.Contains("TextMesh Pro") || path.Contains("/Fonts/");
        }

        public static int OptimizeAudio()
        {
            string[] guids = AssetDatabase.FindAssets("t:AudioClip");
            int changed = 0;
            AssetDatabase.StartAssetEditing();
            try
            {
                for (int i = 0; i < guids.Length; i++)
                {
                    string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                    if (path.StartsWith("Packages/") || path.Contains("/Editor/")) continue;
                    if (i % 20 == 0)
                        EditorUtility.DisplayProgressBar("Audio", path, (float)i / Mathf.Max(1, guids.Length));

                    var importer = AssetImporter.GetAtPath(path) as AudioImporter;
                    if (importer == null) continue;

                    var sample = importer.defaultSampleSettings;
                    bool dirty = false;
                    if (sample.compressionFormat != AudioCompressionFormat.Vorbis)
                    {
                        sample.compressionFormat = AudioCompressionFormat.Vorbis;
                        dirty = true;
                    }
                    if (sample.quality > 0.55f)
                    {
                        sample.quality = 0.5f;
                        dirty = true;
                    }
                    // Long loops stream from disk instead of bloating memory/data.
                    var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
                    if (clip != null && clip.length > 8f && sample.loadType != AudioClipLoadType.Streaming)
                    {
                        sample.loadType = AudioClipLoadType.Streaming;
                        dirty = true;
                    }
                    else if (clip != null && clip.length <= 8f && sample.loadType == AudioClipLoadType.DecompressOnLoad)
                    {
                        sample.loadType = AudioClipLoadType.CompressedInMemory;
                        dirty = true;
                    }

                    if (!dirty) continue;
                    importer.defaultSampleSettings = sample;

                    var standalone = importer.GetOverrideSampleSettings("Standalone");
                    standalone.compressionFormat = AudioCompressionFormat.Vorbis;
                    standalone.quality = sample.quality;
                    standalone.loadType = sample.loadType;
                    importer.SetOverrideSampleSettings("Standalone", standalone);
                    AssetDatabase.WriteImportSettingsIfDirty(path);
                    changed++;
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
                EditorUtility.ClearProgressBar();
            }
            return changed;
        }

        public static int OptimizeMeshes()
        {
            string[] guids = AssetDatabase.FindAssets("t:Model");
            int changed = 0;
            AssetDatabase.StartAssetEditing();
            try
            {
                for (int i = 0; i < guids.Length; i++)
                {
                    string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                    if (path.StartsWith("Packages/") || path.Contains("/Editor/")) continue;
                    if (i % 40 == 0)
                        EditorUtility.DisplayProgressBar("Meshes", path, (float)i / Mathf.Max(1, guids.Length));

                    var importer = AssetImporter.GetAtPath(path) as ModelImporter;
                    if (importer == null) continue;
                    bool dirty = false;
                    if (importer.meshCompression == ModelImporterMeshCompression.Off)
                    {
                        importer.meshCompression = ModelImporterMeshCompression.Medium;
                        dirty = true;
                    }
                    if (!importer.optimizeMeshPolygons)
                    {
                        importer.optimizeMeshPolygons = true;
                        dirty = true;
                    }
                    if (!importer.optimizeMeshVertices)
                    {
                        importer.optimizeMeshVertices = true;
                        dirty = true;
                    }
                    if (!dirty) continue;
                    AssetDatabase.WriteImportSettingsIfDirty(path);
                    changed++;
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
                EditorUtility.ClearProgressBar();
            }
            return changed;
        }
    }
}
