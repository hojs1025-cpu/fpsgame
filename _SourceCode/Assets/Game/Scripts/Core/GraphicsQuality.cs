using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace FPSGame
{
    /// <summary>
    /// Applies <see cref="GraphicsConfig.qualityMode"/> ("low" / "high") from config.json.
    /// Low mode targets older PCs (e.g. Core i5 6th gen + integrated GPU):
    /// Mobile URP asset, lower render scale, fewer shadows, cheaper lit shaders, lighter VFX.
    /// High mode uses the PC URP asset and full visual budget.
    /// Restart Play Mode / the built game after changing config.json.
    /// </summary>
    public static class GraphicsQuality
    {
        public const string LowMode = "low";
        public const string HighMode = "high";

        /// <summary>True when config qualityMode is "low".</summary>
        public static bool IsLow { get; private set; }

        /// <summary>0–1 scale applied to spawned combat particle counts.</summary>
        public static float VfxScale { get; private set; } = 1f;

        static bool s_Applied;
        static bool s_HookedScenes;
        static readonly HashSet<string> s_SimplifiedScenes = new HashSet<string>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Bootstrap()
        {
            ApplyFromConfig();
            if (!s_HookedScenes)
            {
                s_HookedScenes = true;
                SceneManager.sceneLoaded += OnSceneLoaded;
            }
        }

        /// <summary>Re-read config.json and apply (also used by editor tools after Save).</summary>
        public static void ApplyFromConfig()
        {
            var config = GameConfig.Current;
            var graphics = config.graphics ?? new GraphicsConfig();
            Apply(graphics);
        }

        public static void Apply(GraphicsConfig graphics)
        {
            if (graphics == null) graphics = new GraphicsConfig();

            IsLow = graphics.IsLowMode();
            VfxScale = Mathf.Clamp01(IsLow ? graphics.lowVfxScale : graphics.highVfxScale);

            int qualityIndex = ResolveQualityIndex(IsLow);
            if (qualityIndex >= 0)
                QualitySettings.SetQualityLevel(qualityIndex, applyExpensiveChanges: true);

            QualitySettings.globalTextureMipmapLimit = IsLow
                ? Mathf.Clamp(graphics.lowTextureMipBias, 0, 3)
                : Mathf.Clamp(graphics.highTextureMipBias, 0, 3);

            float shadowDist = IsLow ? graphics.lowShadowDistance : graphics.highShadowDistance;
            QualitySettings.shadowDistance = Mathf.Max(5f, shadowDist);

            if (IsLow)
            {
                // Milder low: hard main shadows, full textures, keep Lit look.
                QualitySettings.shadows = UnityEngine.ShadowQuality.HardOnly;
                QualitySettings.antiAliasing = 0;
                QualitySettings.softParticles = false;
                QualitySettings.realtimeReflectionProbes = false;
                QualitySettings.anisotropicFiltering = AnisotropicFiltering.Enable;
                QualitySettings.particleRaycastBudget = 128;
                QualitySettings.lodBias = 0.85f;
                QualitySettings.maximumLODLevel = 0;
                QualitySettings.skinWeights = SkinWeights.FourBones;
            }
            else
            {
                QualitySettings.shadows = UnityEngine.ShadowQuality.All;
                QualitySettings.anisotropicFiltering = AnisotropicFiltering.ForceEnable;
                QualitySettings.particleRaycastBudget = 256;
                QualitySettings.lodBias = 2f;
                QualitySettings.maximumLODLevel = 0;
                QualitySettings.skinWeights = SkinWeights.FourBones;
            }

            ApplyUrpOverrides(graphics);
            ApplyFrameRate(graphics);

            s_Applied = true;
            s_SimplifiedScenes.Clear();
            Debug.Log($"[GraphicsQuality] Mode={(IsLow ? LowMode : HighMode)} qualityLevel={QualitySettings.names[QualitySettings.GetQualityLevel()]} vfxScale={VfxScale:0.##}");
        }

        static int ResolveQualityIndex(bool low)
        {
            var names = QualitySettings.names;
            if (names == null || names.Length == 0) return -1;

            string want = low ? "Mobile" : "PC";
            for (int i = 0; i < names.Length; i++)
            {
                if (string.Equals(names[i], want, System.StringComparison.OrdinalIgnoreCase))
                    return i;
            }

            // Fallback: Mobile is usually index 0, PC index 1 in this project.
            if (low) return 0;
            return names.Length > 1 ? 1 : 0;
        }

        static void ApplyUrpOverrides(GraphicsConfig graphics)
        {
            var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (urp == null) urp = QualitySettings.renderPipeline as UniversalRenderPipelineAsset;
            if (urp == null) return;

            float scale = IsLow ? graphics.lowRenderScale : graphics.highRenderScale;
            urp.renderScale = Mathf.Clamp(scale, 0.4f, 1.25f);
            urp.shadowDistance = Mathf.Max(5f, IsLow ? graphics.lowShadowDistance : graphics.highShadowDistance);

            // Opaque texture is required for Knife Distortion impacts (sample scene color).
            // Without it, Distortion renders solid black instead of transparent refraction.
            urp.supportsCameraDepthTexture = true;
            urp.supportsCameraOpaqueTexture = true;
            if (IsLow)
                urp.msaaSampleCount = 1;
            else
                urp.msaaSampleCount = Mathf.Max(urp.msaaSampleCount, 2);
        }

        static void ApplyFrameRate(GraphicsConfig graphics)
        {
            int fps = IsLow ? graphics.lowTargetFrameRate : graphics.highTargetFrameRate;
            Application.targetFrameRate = fps > 0 ? fps : -1;
            QualitySettings.vSyncCount = 0;
        }

        static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (!s_Applied) ApplyFromConfig();
            OptimizeLoadedScene(scene);
        }

        static void OptimizeLoadedScene(Scene scene)
        {
            if (!scene.IsValid() || !IsLow) return;
            string sceneKey = string.IsNullOrEmpty(scene.path) ? scene.name : scene.path;
            if (!s_SimplifiedScenes.Add(sceneKey)) return;

            var graphics = GameConfig.Current.graphics ?? new GraphicsConfig();

            if (graphics.lowDisableLightShadows)
            {
                foreach (var light in Object.FindObjectsByType<Light>(FindObjectsInactive.Include))
                {
                    if (light == null) continue;
                    if (!light.gameObject.scene.IsValid() || light.gameObject.scene != scene) continue;
                    light.shadows = LightShadows.None;
                }
            }

            if (graphics.lowUseSimpleLit)
                SimplifyLitMaterialsInScene(scene);
        }

        static void SimplifyLitMaterialsInScene(Scene scene)
        {
            var lit = Shader.Find("Universal Render Pipeline/Lit");
            var simple = Shader.Find("Universal Render Pipeline/Simple Lit");
            if (lit == null || simple == null) return;

            foreach (var renderer in Object.FindObjectsByType<Renderer>(FindObjectsInactive.Include))
            {
                if (renderer == null) continue;
                if (!renderer.gameObject.scene.IsValid() || renderer.gameObject.scene != scene) continue;

                // Skip skinned characters — keep boss/enemy Lit look; still benefit from Mobile URP.
                if (renderer is SkinnedMeshRenderer) continue;

                var shared = renderer.sharedMaterials;
                if (shared == null || shared.Length == 0) continue;

                bool needsInstance = false;
                for (int i = 0; i < shared.Length; i++)
                {
                    if (shared[i] != null && shared[i].shader == lit)
                    {
                        needsInstance = true;
                        break;
                    }
                }
                if (!needsInstance) continue;

                var mats = renderer.materials;
                for (int i = 0; i < mats.Length; i++)
                {
                    if (mats[i] != null && mats[i].shader == lit)
                        mats[i].shader = simple;
                }
                renderer.materials = mats;
            }
        }

        /// <summary>Scales a particle burst count for the active quality mode.</summary>
        public static int ScaleParticleCount(int count)
        {
            if (count <= 0) return 0;
            int scaled = Mathf.RoundToInt(count * VfxScale);
            return Mathf.Max(1, scaled);
        }

        /// <summary>
        /// Ensures Knife Distortion impact layers stay visible and sample the scene as transparent refraction.
        /// Only disables Distortion if the opaque texture is somehow unavailable (would otherwise draw black).
        /// </summary>
        public static void PrepareImpactFx(GameObject fxRoot)
        {
            if (fxRoot == null) return;
            if (OpaqueTextureLikelyAvailable()) return;

            foreach (var renderer in fxRoot.GetComponentsInChildren<ParticleSystemRenderer>(true))
            {
                if (renderer == null) continue;
                var mat = renderer.sharedMaterial;
                if (mat == null || mat.shader == null) continue;
                string shaderName = mat.shader.name;
                if (shaderName != "Knife/Distortion" && !shaderName.Contains("Distortion")) continue;

                renderer.enabled = false;
                var ps = renderer.GetComponent<ParticleSystem>();
                if (ps != null) ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                renderer.gameObject.SetActive(false);
            }
        }

        static bool OpaqueTextureLikelyAvailable()
        {
            var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (urp == null) urp = QualitySettings.renderPipeline as UniversalRenderPipelineAsset;
            return urp != null && urp.supportsCameraOpaqueTexture;
        }
    }
}
