using UnityEngine;

namespace FPSGame
{
    /// <summary>
    /// Builds layered energy bursts for player, handgun enemies and the commander.
    /// Authored effect prefabs retain their own colors, silhouettes and particle budgets.
    /// </summary>
    public static class CombatVfx
    {
        public static GameObject CreatePlayerEnemyImpact()
        {
            var root = new GameObject("FX_PlayerEnemyImpact");
            AddBurst(root.transform, "Hit", new Color(0.4f, 1f, 0.85f, 1f), GraphicsQuality.ScaleParticleCount(20), 0.04f, 0.22f, 2.2f, 0.18f, true);
            AddBurst(root.transform, "Sparks", new Color(0.2f, 1f, 0.65f, 1f), GraphicsQuality.ScaleParticleCount(40), 0.015f, 0.09f, 6f, 0.4f, false);
            AddPointLight(root.transform, new Color(0.3f, 1f, 0.7f), 2f, GraphicsQuality.IsLow ? 3.5f : 5f, 0.1f);
            return root;
        }

        /// <summary>Cyan flash light used when a robot dies.</summary>
        public static GameObject CreateElectricDeath(string name = "FX_Enemy_ElectricDeath", bool heavy = false)
        {
            var root = new GameObject(name);
            var cyan = new Color(0.35f, 0.9f, 1f, 1f);
            float intensity = heavy ? 5f : 3.5f;
            if (GraphicsQuality.IsLow) intensity *= 0.75f;
            AddPointLight(root.transform, cyan, heavy ? 5f : 3.5f, intensity, heavy ? 0.28f : 0.2f);
            return root;
        }

        public static GameObject CreateBurst(string name, Color color, bool heavy = false, bool muzzle = false)
        {
            var root = new GameObject(name);
            AddBurst(root.transform, "EnergyCore", color, GraphicsQuality.ScaleParticleCount(heavy ? 32 : 14), 0.04f, heavy ? 0.3f : 0.12f, muzzle ? 1.8f : 3f, 0.18f, true);
            var sparks = AddBurst(root.transform, "IonSparks", color, GraphicsQuality.ScaleParticleCount(heavy ? 70 : 30), 0.015f, 0.045f, heavy ? 8f : 5f, muzzle ? 0.16f : 0.55f, false);
            sparks.GetComponent<ParticleSystemRenderer>().renderMode = ParticleSystemRenderMode.Stretch;
            sparks.GetComponent<ParticleSystemRenderer>().lengthScale = 2f;
            if (!muzzle)
            {
                var halo = AddBurst(root.transform, "Shockwave", color, GraphicsQuality.ScaleParticleCount(24), 0.05f, 0.1f, heavy ? 5f : 2.5f, 0.4f, true);
                var shape = halo.shape;
                shape.shapeType = ParticleSystemShapeType.Circle;
                shape.radius = 0.12f;
                var velocity = halo.velocityOverLifetime;
                velocity.enabled = true;
                velocity.orbitalZ = 2f;
            }
            return root;
        }

        public static ParticleSystem CreateMenuEnergy(Transform parent, Material material)
        {
            var go = new GameObject("CommanderEnergy");
            go.transform.SetParent(parent, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.duration = 8f;
            main.loop = true;
            main.startLifetime = 4f;
            main.startSpeed = 0.35f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.018f, 0.065f);
            main.startColor = new Color(0.15f, 0.85f, 1f);
            main.maxParticles = 180;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            var emission = ps.emission;
            emission.rateOverTime = 30f;
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.radius = 1.2f;
            shape.angle = 8f;
            go.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);
            var colorOver = ps.colorOverLifetime;
            colorOver.enabled = true;
            var gradient = new Gradient();
            gradient.SetKeys(new[]{ new GradientColorKey(new Color(0.1f,0.7f,1f),0f), new GradientColorKey(new Color(0.65f,0.3f,1f),1f) }, new[]{ new GradientAlphaKey(0f,0f), new GradientAlphaKey(0.8f,0.2f), new GradientAlphaKey(0f,1f) });
            colorOver.color = gradient;
            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            ps.Play();
            return ps;
        }

        static ParticleSystem AddBurst(Transform parent, string name, Color color, int count, float sizeMin, float sizeMax, float speed, float lifetime, bool additiveLook)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.material = SharedParticleMaterial(additiveLook);

            var main = ps.main;
            main.duration = 0.15f;
            main.loop = false;
            main.playOnAwake = true;
            main.startLifetime = lifetime;
            main.startSpeed = speed;
            main.startSize = new ParticleSystem.MinMaxCurve(sizeMin, sizeMax);
            main.startColor = color;
            main.gravityModifier = additiveLook ? 0f : 0.4f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = Mathf.Max(64, count * 2);

            var emission = ps.emission;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)count) });

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = additiveLook ? 12f : 35f;
            shape.radius = 0.02f;

            var colorOver = ps.colorOverLifetime;
            colorOver.enabled = true;
            var gradient = new Gradient();
            gradient.SetKeys(
                new[] { new GradientColorKey(color, 0f), new GradientColorKey(color, 1f) },
                new[] { new GradientAlphaKey(color.a, 0f), new GradientAlphaKey(0f, 1f) });
            colorOver.color = gradient;

            var sizeOver = ps.sizeOverLifetime;
            sizeOver.enabled = true;
            sizeOver.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 1f, 1f, 0f));
            return ps;
        }

        static void AddPointLight(Transform parent, Color color, float range, float intensity, float life)
        {
            var go = new GameObject("FlashLight");
            go.transform.SetParent(parent, false);
            var light = go.AddComponent<Light>();
            light.type = LightType.Point;
            light.range = range;
            light.intensity = intensity;
            light.color = color;
            light.shadows = LightShadows.None;
            if (life > 0f) go.AddComponent<AutoFadeLight>().lifetime = life;
        }

        static Material s_Additive;
        static Material s_Alpha;

        static Material SharedParticleMaterial(bool additive)
        {
            if (additive)
            {
                if (s_Additive == null)
                {
                    var shader = Shader.Find("Universal Render Pipeline/Particles/Unlit")
                                 ?? Shader.Find("Particles/Standard Unlit")
                                 ?? Shader.Find("Sprites/Default");
                    s_Additive = new Material(shader) { name = "M_VfxAdditive" };
                    ConfigureParticleBlend(s_Additive, additive: true);
                }
                return s_Additive;
            }

            if (s_Alpha == null)
            {
                var shader = Shader.Find("Universal Render Pipeline/Particles/Unlit")
                             ?? Shader.Find("Particles/Standard Unlit")
                             ?? Shader.Find("Sprites/Default");
                s_Alpha = new Material(shader) { name = "M_VfxAlpha" };
                ConfigureParticleBlend(s_Alpha, additive: false);
            }
            return s_Alpha;
        }

        /// <summary>
        /// URP Particles/Unlit: Premultiply (_Blend=1) turns black glow texels into opaque black quads.
        /// Additive One/One keeps only the bright core visible.
        /// </summary>
        public static void ConfigureParticleBlend(Material mat, bool additive)
        {
            if (mat == null) return;
            if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
            if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 0f);
            if (mat.HasProperty("_AlphaClip")) mat.SetFloat("_AlphaClip", 0f);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.renderQueue = 3000;
            mat.SetShaderPassEnabled("DepthOnly", false);
            mat.SetShaderPassEnabled("SHADOWCASTER", false);

            if (additive)
            {
                // BlendMode.Additive = 2 in URP Particles/Unlit
                if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 2f);
                if (mat.HasProperty("_SrcBlend")) mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.One);
                if (mat.HasProperty("_DstBlend")) mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
                if (mat.HasProperty("_SrcBlendAlpha")) mat.SetFloat("_SrcBlendAlpha", (float)UnityEngine.Rendering.BlendMode.One);
                if (mat.HasProperty("_DstBlendAlpha")) mat.SetFloat("_DstBlendAlpha", (float)UnityEngine.Rendering.BlendMode.One);
                mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            }
            else
            {
                if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 0f);
                if (mat.HasProperty("_SrcBlend")) mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                if (mat.HasProperty("_DstBlend")) mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                if (mat.HasProperty("_SrcBlendAlpha")) mat.SetFloat("_SrcBlendAlpha", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                if (mat.HasProperty("_DstBlendAlpha")) mat.SetFloat("_DstBlendAlpha", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            }
        }

        /// <summary>Forces additive transparency on URP Particles/Unlit only (skips Knife muzzle/distortion shaders).</summary>
        public static void MakeAdditiveTransparent(GameObject fxRoot)
        {
            if (fxRoot == null) return;
            foreach (var renderer in fxRoot.GetComponentsInChildren<ParticleSystemRenderer>(true))
            {
                if (renderer == null) continue;
                var shared = renderer.sharedMaterial;
                if (shared == null || shared.shader == null) continue;
                string shaderName = shared.shader.name;
                if (shaderName.IndexOf("Particles/Unlit", System.StringComparison.Ordinal) < 0)
                    continue;
                var mat = renderer.material;
                ConfigureParticleBlend(mat, additive: true);
            }
        }

        /// <summary>
        /// Knife Plasma muzzle includes a "Distortion Out" particle that samples the camera opaque texture.
        /// On the FirstPersonWeapon overlay camera that sample is black, which draws a solid black billboard.
        /// Always strip Distortion layers from view-model muzzle flashes.
        /// </summary>
        public static void StripDistortionLayers(GameObject fxRoot)
        {
            if (fxRoot == null) return;
            foreach (var renderer in fxRoot.GetComponentsInChildren<ParticleSystemRenderer>(true))
            {
                if (renderer == null) continue;
                var mat = renderer.sharedMaterial;
                string shaderName = mat != null && mat.shader != null ? mat.shader.name : string.Empty;
                bool byShader = shaderName == "Knife/Distortion" || shaderName.IndexOf("Distortion", System.StringComparison.OrdinalIgnoreCase) >= 0;
                bool byName = renderer.gameObject.name.IndexOf("Distortion", System.StringComparison.OrdinalIgnoreCase) >= 0;
                if (!byShader && !byName) continue;

                renderer.enabled = false;
                var ps = renderer.GetComponent<ParticleSystem>();
                if (ps != null) ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                renderer.gameObject.SetActive(false);
            }
        }
    }

    /// <summary>Fades and destroys a one-shot impact light.</summary>
    public class AutoFadeLight : MonoBehaviour
    {
        public float lifetime = 0.08f;
        Light m_Light;
        float m_Start;
        float m_Intensity;

        void Awake()
        {
            m_Light = GetComponent<Light>();
            m_Start = Time.time;
            m_Intensity = m_Light != null ? m_Light.intensity : 0f;
        }

        void Update()
        {
            float t = (Time.time - m_Start) / Mathf.Max(0.01f, lifetime);
            if (m_Light != null) m_Light.intensity = Mathf.Lerp(m_Intensity, 0f, t);
            if (t >= 1f) Destroy(gameObject);
        }
    }
}
