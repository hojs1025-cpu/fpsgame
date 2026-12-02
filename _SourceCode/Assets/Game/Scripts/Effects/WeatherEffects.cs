using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.VFX;

namespace FPSGame
{
    /// <summary>
    /// Round weather via Visual Effect Graph.
    /// Volumes follow the player and blanket the battlefield; intensity controls heaviness.
    /// </summary>
    public class WeatherEffects : MonoBehaviour
    {
        public static WeatherEffects Instance { get; private set; }

        struct CloudDrift
        {
            public Transform Transform;
            public Vector3 Home;
            public float Height01;
            public Vector2 Dir;
            public float Speed;
            public float Bob;
            public float Phase;
        }

        Transform m_Player;
        Camera m_Camera;
        Transform m_RainRoot;
        Transform m_SnowRoot;
        Transform m_CloudRoot;
        Transform m_FogRoot;
        readonly System.Collections.Generic.List<VisualEffect> m_Layers = new();
        readonly System.Collections.Generic.List<CloudDrift> m_CloudDrifts = new();
        readonly System.Collections.Generic.List<VisualEffect> m_RainEmitters = new();
        float m_RainScatterRadius = 3.5f;
        AudioSource m_RainAudio;

        Light m_Sun;
        float m_SunIntensity = 1f;
        Color m_SunColor = Color.white;
        bool m_CapturedEnvironment;
        bool m_HadFog;
        FogMode m_PrevFogMode;
        Color m_PrevFogColor;
        float m_PrevFogDensity;
        float m_PrevFogStart;
        float m_PrevFogEnd;
        AmbientMode m_PrevAmbientMode;
        Color m_PrevAmbient;
        Color m_PrevSky;
        Color m_PrevEquator;
        Color m_PrevGround;

        static Texture2D s_RainDrop;
        static Texture2D s_SoftDisc;
        static Texture2D s_CloudPuff;

        public static void ApplyForRound(RoundEntry round)
        {
            if (round == null || !round.HasAnyWeather)
            {
                if (Instance != null) Destroy(Instance.gameObject);
                return;
            }

            var fx = Instance;
            if (fx == null)
            {
                var go = new GameObject("WeatherEffects");
                fx = go.AddComponent<WeatherEffects>();
            }
            fx.Apply(round);
        }

        void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
            ClearLayers();
            RestoreEnvironment();
        }

        void LateUpdate()
        {
            ResolvePlayer();
            ResolveCamera();
            if (m_Player == null) return;

            transform.position = m_Player.position;
            if (m_RainRoot != null) m_RainRoot.localPosition = new Vector3(0f, 12f, 0f);
            if (m_SnowRoot != null) m_SnowRoot.localPosition = new Vector3(0f, 10f, 0f);
            if (m_FogRoot != null) m_FogRoot.localPosition = new Vector3(0f, 1.6f, 0f);

            // Cloud local +Z tracks look yaw so the forward-biased deck stays in front of the player.
            if (m_CloudRoot != null)
            {
                var cam = m_Camera != null ? m_Camera.transform : m_Player;
                m_CloudRoot.localPosition = Vector3.zero;
                m_CloudRoot.rotation = Quaternion.Euler(0f, cam.eulerAngles.y, 0f);
            }

            TickCloudDrift();
            TickRainScatter();
        }

        void TickRainScatter()
        {
            // Randomize each emitter's spawn point every frame so drops don't form continuous streams.
            for (int i = 0; i < m_RainEmitters.Count; i++)
            {
                var vfx = m_RainEmitters[i];
                if (vfx == null) continue;
                Vector3 scatter = new Vector3(
                    (Random.value - 0.5f) * 2f * m_RainScatterRadius,
                    (Random.value - 0.5f) * m_RainScatterRadius * 0.6f,
                    (Random.value - 0.5f) * 2f * m_RainScatterRadius);
                SetVector3(vfx, "Initial Position", scatter);
            }
        }

        void TickCloudDrift()
        {
            if (m_CloudDrifts.Count == 0) return;
            float t = Time.time;
            for (int i = 0; i < m_CloudDrifts.Count; i++)
            {
                var c = m_CloudDrifts[i];
                if (c.Transform == null) continue;
                float heightBoost = Mathf.Lerp(0.7f, 1.8f, c.Height01);
                float amp = Mathf.Lerp(8f, 22f, c.Height01);
                float ang = t * c.Speed * heightBoost + c.Phase;
                Vector3 drift = new Vector3(
                    c.Dir.x * Mathf.Sin(ang) * amp + c.Dir.y * Mathf.Cos(ang * 0.7f) * amp * 0.4f,
                    0f,
                    c.Dir.y * Mathf.Cos(ang * 0.9f) * amp + c.Dir.x * Mathf.Sin(ang * 0.55f) * amp * 0.4f);
                float bob = Mathf.Sin(t * (0.35f + c.Height01 * 0.55f) + c.Phase) * c.Bob * heightBoost;
                c.Transform.localPosition = c.Home + drift + Vector3.up * bob;
            }
        }

        void ResolvePlayer()
        {
            if (m_Player != null) return;
            if (GameManager.Instance != null && GameManager.Instance.player != null)
            {
                m_Player = GameManager.Instance.player.transform;
                return;
            }
            var player = FindAnyObjectByType<PlayerController>();
            if (player != null) m_Player = player.transform;
        }

        void ResolveCamera()
        {
            if (m_Camera != null) return;
            if (m_Player != null)
            {
                m_Camera = m_Player.GetComponentInChildren<Camera>();
                if (m_Camera != null) return;
            }
            m_Camera = Camera.main;
        }

        public void Apply(RoundEntry round)
        {
            if (m_CapturedEnvironment) RestoreEnvironment();
            CaptureEnvironment();
            m_CapturedEnvironment = true;
            ClearLayers();
            if (round == null) return;

            ResolvePlayer();

            float rain = round.RainIntensity;
            float snow = round.SnowIntensity;
            float clouds = round.CloudIntensity;
            float fog = round.FogIntensity;

            if (rain > 0f)
            {
                BuildRainInView(rain);
                StartRainAudio(round.weatherRainAudio, rain);
            }
            if (snow > 0f) BuildSnowInView(snow);
            if (clouds > 0f) BuildCloudsInView(clouds);

            if (fog > 0f) ApplyThickFog(fog, clouds > 0f);
            if (clouds > 0f) ApplyDarkSky(clouds);
            else if (fog > 0f) TintAmbient(new Color(0.55f, 0.58f, 0.62f), Mathf.Lerp(0.9f, 0.55f, fog));

            if (fog > 0f) BuildFogField(fog, clouds > 0f);
        }

        void ClearLayers()
        {
            StopRainAudio();
            for (int i = 0; i < m_Layers.Count; i++)
            {
                var vfx = m_Layers[i];
                if (vfx != null && vfx.gameObject != null) Destroy(vfx.gameObject);
            }
            m_Layers.Clear();
            m_CloudDrifts.Clear();
            m_RainEmitters.Clear();

            DestroyRoot(ref m_RainRoot);
            DestroyRoot(ref m_SnowRoot);
            DestroyRoot(ref m_CloudRoot);
            DestroyRoot(ref m_FogRoot);
        }

        void StartRainAudio(int rainAudioIndex, float heaviness)
        {
            StopRainAudio();
            var clip = ShotAudio.GetRainClip(rainAudioIndex);
            if (clip == null) return;
            m_RainAudio = gameObject.AddComponent<AudioSource>();
            m_RainAudio.clip = clip;
            m_RainAudio.loop = true;
            m_RainAudio.playOnAwake = false;
            m_RainAudio.spatialBlend = 0f;
            m_RainAudio.volume = Mathf.Lerp(0.25f, 0.7f, Mathf.Clamp01(heaviness));
            m_RainAudio.Play();
        }

        void StopRainAudio()
        {
            if (m_RainAudio == null) return;
            if (m_RainAudio.isPlaying) m_RainAudio.Stop();
            Destroy(m_RainAudio);
            m_RainAudio = null;
        }

        static void DestroyRoot(ref Transform root)
        {
            if (root == null) return;
            Destroy(root.gameObject);
            root = null;
        }

        Transform EnsureRoot(ref Transform root, string name)
        {
            if (root != null) return root;
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            root = go.transform;
            return root;
        }

        void CaptureEnvironment()
        {
            if (m_Sun == null)
            {
                foreach (var light in FindObjectsByType<Light>())
                {
                    if (light != null && light.type == LightType.Directional && light.enabled)
                    {
                        m_Sun = light;
                        break;
                    }
                }
            }
            if (m_Sun != null)
            {
                m_SunIntensity = m_Sun.intensity;
                m_SunColor = m_Sun.color;
            }

            m_HadFog = RenderSettings.fog;
            m_PrevFogMode = RenderSettings.fogMode;
            m_PrevFogColor = RenderSettings.fogColor;
            m_PrevFogDensity = RenderSettings.fogDensity;
            m_PrevFogStart = RenderSettings.fogStartDistance;
            m_PrevFogEnd = RenderSettings.fogEndDistance;
            m_PrevAmbientMode = RenderSettings.ambientMode;
            m_PrevAmbient = RenderSettings.ambientLight;
            m_PrevSky = RenderSettings.ambientSkyColor;
            m_PrevEquator = RenderSettings.ambientEquatorColor;
            m_PrevGround = RenderSettings.ambientGroundColor;
        }

        void RestoreEnvironment()
        {
            if (m_Sun != null)
            {
                m_Sun.intensity = m_SunIntensity;
                m_Sun.color = m_SunColor;
            }
            RenderSettings.fog = m_HadFog;
            RenderSettings.fogMode = m_PrevFogMode;
            RenderSettings.fogColor = m_PrevFogColor;
            RenderSettings.fogDensity = m_PrevFogDensity;
            RenderSettings.fogStartDistance = m_PrevFogStart;
            RenderSettings.fogEndDistance = m_PrevFogEnd;
            RenderSettings.ambientMode = m_PrevAmbientMode;
            RenderSettings.ambientLight = m_PrevAmbient;
            RenderSettings.ambientSkyColor = m_PrevSky;
            RenderSettings.ambientEquatorColor = m_PrevEquator;
            RenderSettings.ambientGroundColor = m_PrevGround;
        }

        void ApplyThickFog(float heaviness, bool stormy)
        {
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = stormy
                ? Color.Lerp(new Color(0.42f, 0.44f, 0.48f), new Color(0.28f, 0.3f, 0.34f), heaviness)
                : Color.Lerp(new Color(0.72f, 0.76f, 0.8f), new Color(0.55f, 0.6f, 0.65f), heaviness);
            RenderSettings.fogDensity = Mathf.Lerp(0.012f, 0.058f, heaviness * heaviness);
        }

        void ApplyDarkSky(float heaviness)
        {
            float dim = Mathf.Lerp(0.5f, 0.2f, heaviness);
            if (m_Sun != null)
            {
                m_Sun.intensity = m_SunIntensity * dim;
                m_Sun.color = Color.Lerp(m_SunColor, new Color(0.42f, 0.46f, 0.58f), 0.55f * heaviness);
            }
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = Color.Lerp(new Color(0.28f, 0.3f, 0.36f), new Color(0.14f, 0.15f, 0.2f), heaviness);
            RenderSettings.ambientEquatorColor = Color.Lerp(new Color(0.2f, 0.21f, 0.24f), new Color(0.1f, 0.1f, 0.12f), heaviness);
            RenderSettings.ambientGroundColor = Color.Lerp(new Color(0.1f, 0.1f, 0.11f), new Color(0.05f, 0.05f, 0.06f), heaviness);
        }

        void TintAmbient(Color tint, float dim)
        {
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = Color.Lerp(m_PrevAmbient, tint, 0.45f) * dim;
            if (m_Sun != null)
                m_Sun.intensity = m_SunIntensity * dim;
        }

        void BuildRainInView(float heaviness)
        {
            var root = EnsureRoot(ref m_RainRoot, "RainField");
            m_RainEmitters.Clear();
            // Dense field + wide scatter so rain reads as volume, not sparse white blobs.
            float rate = HeavyRate(32f, heaviness);
            var drop = RainDrop();
            m_RainScatterRadius = 4.2f;

            const int grid = 13;
            const float spacing = 4.8f;
            float half = (grid - 1) * 0.5f;
            for (int z = 0; z < grid; z++)
            for (int x = 0; x < grid; x++)
            {
                var vfx = CreateVfx(root, $"Rain_{x}_{z}", "VFX/Weather_Rain");
                if (vfx == null) continue;
                float lx = (x - half) * spacing + (Hash01(x, z, 1) - 0.5f) * spacing * 0.7f;
                float lz = (z - half) * spacing + (Hash01(x, z, 2) - 0.5f) * spacing * 0.7f;
                float ly = (Hash01(x, z, 3) - 0.5f) * 2.5f;
                vfx.transform.localPosition = new Vector3(lx, ly, lz);
                m_RainEmitters.Add(vfx);

                // Random lateral push per emitter so fall directions differ across the field.
                float vx = (Hash01(x, z, 11) - 0.5f) * 6f;
                float vz = (Hash01(x, z, 12) - 0.5f) * 6f;
                ConfigureWeatherVfx(
                    vfx,
                    spawnRate: rate,
                    life: 1.4f,
                    velocity: new Vector3(vx, -16f, vz),
                    velocityDiv: 4.5f, // wide cone — drops spread in all directions while falling
                    force: new Vector3((Hash01(x, z, 13) - 0.5f) * 1.2f, -7f, (Hash01(x, z, 14) - 0.5f) * 1.2f),
                    drag: 0.08f,
                    texture: drop,
                    color: ClearRainGradient(),
                    size: 0.10f,
                    angle: new Vector2(0f, 0f),
                    softFade: 0.2f,
                    bounds: new Vector3(24f, 36f, 24f));
            }
        }

        void BuildSnowInView(float heaviness)
        {
            var root = EnsureRoot(ref m_SnowRoot, "SnowField");
            float rate = HeavyRate(14f, heaviness);
            var flake = SoftDisc();

            // ~55m snowfall volume — small flakes across the battlefield.
            const int grid = 9;
            const float spacing = 7f;
            float half = (grid - 1) * 0.5f;
            for (int z = 0; z < grid; z++)
            for (int x = 0; x < grid; x++)
            {
                var vfx = CreateVfx(root, $"Snow_{x}_{z}", "VFX/Weather_Snow");
                if (vfx == null) continue;
                float lx = (x - half) * spacing + (Hash01(x, z, 4) - 0.5f) * spacing * 0.4f;
                float lz = (z - half) * spacing + (Hash01(x, z, 5) - 0.5f) * spacing * 0.4f;
                vfx.transform.localPosition = new Vector3(lx, (Hash01(x, z, 6) - 0.5f) * 2f, lz);
                ConfigureWeatherVfx(
                    vfx,
                    spawnRate: rate,
                    life: 5.5f,
                    velocity: new Vector3(0.4f, -1.4f, 0.2f),
                    velocityDiv: 0.85f,
                    force: new Vector3(0.15f, -0.45f, 0f),
                    drag: 0.35f,
                    texture: flake,
                    color: FadeGradient(new Color(1f, 1f, 1f, 0.8f)),
                    size: 0.07f,
                    angle: new Vector2(0f, 360f),
                    softFade: 0.35f,
                    bounds: new Vector3(18f, 28f, 18f));
            }
        }

        void BuildCloudsInView(float heaviness)
        {
            var root = EnsureRoot(ref m_CloudRoot, "CloudField");
            m_CloudDrifts.Clear();
            float rate = HeavyRate(5.5f, heaviness);
            var puff = CloudPuff();
            float alpha = Mathf.Lerp(0.5f, 0.88f, heaviness);

            // Mostly in front of the player (local +Z). Height > ~2.5 floors (~11m+).
            int count = Mathf.RoundToInt(Mathf.Lerp(26f, 48f, heaviness));
            for (int i = 0; i < count; i++)
            {
                var vfx = CreateVfx(root, $"Cloud_{i}", "VFX/Weather_Clouds");
                if (vfx == null) continue;

                float height01 = Hash01(i, 23, 9);
                float height = Mathf.Lerp(12f, 28f, height01); // ~4–9 floors

                Vector3 home;
                if (Hash01(i, 17, 7) < 0.88f)
                {
                    // Forward hemisphere: wide fan ahead of the camera.
                    float yaw = (Hash01(i, 19, 8) - 0.5f) * 130f * Mathf.Deg2Rad;
                    float dist = Mathf.Lerp(8f, 52f, Mathf.Sqrt(Hash01(i, 29, 10)));
                    home = new Vector3(Mathf.Sin(yaw) * dist, height, Mathf.Cos(yaw) * dist);
                }
                else
                {
                    // Small minority behind / to the sides for sky fill.
                    float yaw = (120f + Hash01(i, 31, 11) * 120f) * Mathf.Deg2Rad * (Hash01(i, 37, 12) < 0.5f ? 1f : -1f);
                    float dist = Mathf.Lerp(10f, 36f, Hash01(i, 41, 13));
                    home = new Vector3(Mathf.Sin(yaw) * dist, height, Mathf.Cos(yaw) * dist);
                }
                home.x += (Hash01(i, 43, 14) - 0.5f) * 6f;
                home.z += (Hash01(i, 47, 15) - 0.5f) * 4f;
                vfx.transform.localPosition = home;

                float dirAng = Hash01(i, 53, 16) * Mathf.PI * 2f;
                m_CloudDrifts.Add(new CloudDrift
                {
                    Transform = vfx.transform,
                    Home = home,
                    Height01 = height01,
                    Dir = new Vector2(Mathf.Cos(dirAng), Mathf.Sin(dirAng)),
                    Speed = Mathf.Lerp(0.55f, 1.35f, Hash01(i, 59, 17)),
                    Bob = Mathf.Lerp(0.35f, 1.1f, Hash01(i, 61, 18)),
                    Phase = Hash01(i, 67, 19) * Mathf.PI * 2f
                });

                float move = Mathf.Lerp(0.55f, 1.6f, height01);
                var color = SolidGradient(new Color(
                    Mathf.Lerp(0.42f, 0.3f, height01),
                    Mathf.Lerp(0.44f, 0.32f, height01),
                    Mathf.Lerp(0.5f, 0.38f, height01),
                    alpha));

                ConfigureWeatherVfx(
                    vfx,
                    spawnRate: rate * Mathf.Lerp(0.8f, 1.25f, height01),
                    life: Mathf.Lerp(12f, 18f, height01),
                    velocity: new Vector3(move * (0.8f + Hash01(i, 71, 20)), 0.02f, move * (0.35f + Hash01(i, 73, 21) * 0.5f)),
                    velocityDiv: 0.45f,
                    force: new Vector3(move * 0.22f, 0f, move * 0.08f),
                    drag: 0.18f,
                    texture: puff,
                    color: color,
                    size: Mathf.Lerp(11f, 20f, heaviness) * (0.75f + Hash01(i, 79, 22) * 0.6f),
                    angle: new Vector2(-18f, 18f),
                    softFade: 1.2f,
                    bounds: new Vector3(40f, 28f, 40f));
            }
        }

        void BuildFogField(float heaviness, bool stormy)
        {
            var root = EnsureRoot(ref m_FogRoot, "FogField");
            float a = Mathf.Lerp(0.18f, 0.55f, heaviness);
            var fogColor = stormy
                ? new Color(0.38f, 0.4f, 0.45f, a)
                : new Color(0.78f, 0.82f, 0.86f, a);

            const int grid = 3;
            const float spacing = 18f;
            float half = (grid - 1) * 0.5f;
            float rate = HeavyRate(16f, heaviness);
            for (int z = 0; z < grid; z++)
            for (int x = 0; x < grid; x++)
            {
                var vfx = CreateVfx(root, $"Fog_{x}_{z}", "VFX/Weather_Fog");
                if (vfx == null) continue;
                vfx.transform.localPosition = new Vector3((x - half) * spacing, 0f, (z - half) * spacing);
                ConfigureWeatherVfx(
                    vfx,
                    spawnRate: rate,
                    life: 6f,
                    velocity: new Vector3(0.25f, 0.04f, 0.25f),
                    velocityDiv: 1.8f,
                    force: Vector3.zero,
                    drag: 0.55f,
                    texture: SoftDisc(),
                    color: FadeGradient(fogColor),
                    size: Mathf.Lerp(10f, 18f, heaviness),
                    angle: new Vector2(0f, 360f),
                    softFade: 0.8f,
                    bounds: new Vector3(36f, 18f, 36f));
            }
        }

        void ConfigureWeatherVfx(
            VisualEffect vfx,
            float spawnRate,
            float life,
            Vector3 velocity,
            float velocityDiv,
            Vector3 force,
            float drag,
            Texture texture,
            Gradient color,
            float size,
            Vector2 angle,
            float softFade,
            Vector3 bounds)
        {
            SetFloat(vfx, "Spawn Rate", spawnRate);
            SetFloat(vfx, "LifeTime", life);
            SetVector3(vfx, "Initial Velocity", velocity);
            SetFloat(vfx, "Initial Velocity Divergence", velocityDiv);
            SetVector3(vfx, "Global Force", force);
            SetFloat(vfx, "Drag", drag);
            SetBool(vfx, "Use Flipbook", false);
            SetTexture(vfx, "Main Texture", texture);
            SetGradient(vfx, "Color Over Life", color);
            SetCurve(vfx, "Size Over Life", ConstantCurve(size));
            SetVector2(vfx, "Angle Min/Max", angle);
            SetFloat(vfx, "Soft Particle Fade Distance", softFade);
            if (vfx.HasVector3("Bounds_center")) vfx.SetVector3("Bounds_center", Vector3.zero);
            if (vfx.HasVector3("Bounds_size")) vfx.SetVector3("Bounds_size", bounds);
            Play(vfx);
        }

        VisualEffect CreateVfx(Transform parent, string name, string resourcesPath)
        {
            var asset = Resources.Load<VisualEffectAsset>(resourcesPath);
            if (asset == null)
            {
                Debug.LogError("[WeatherEffects] Missing VFX asset Resources/" + resourcesPath + ".vfx");
                return null;
            }

            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var vfx = go.AddComponent<VisualEffect>();
            vfx.visualEffectAsset = asset;
            vfx.Reinit();
            m_Layers.Add(vfx);
            return vfx;
        }

        static void Play(VisualEffect vfx)
        {
            if (vfx == null) return;
            vfx.enabled = true;
            vfx.Play();
        }

        /// <summary>Intensity = heaviness. Low = sparse, high = dense downpour/blizzard/overcast.</summary>
        static float HeavyRate(float baseRate, float heaviness)
        {
            float h = Mathf.Clamp01(heaviness);
            // Squared curve so mid values feel moderate and 1.0 is clearly heavy.
            float weight = Mathf.Lerp(0.12f, 1.85f, h * h);
            float q = Mathf.Max(0.7f, GraphicsQuality.VfxScale);
            return baseRate * weight * q;
        }

        static float Hash01(int x, int z, int salt)
        {
            int n = x * 73856093 ^ z * 19349663 ^ salt * 83492791;
            n = (n << 13) ^ n;
            return (1f - ((n * (n * n * 15731 + 789221) + 1376312589) & 0x7fffffff) / 1073741824f) * 0.5f + 0.5f;
        }

        static void SetFloat(VisualEffect vfx, string id, float value)
        {
            if (vfx.HasFloat(id)) vfx.SetFloat(id, value);
        }

        static void SetBool(VisualEffect vfx, string id, bool value)
        {
            if (vfx.HasBool(id)) vfx.SetBool(id, value);
        }

        static void SetVector3(VisualEffect vfx, string id, Vector3 value)
        {
            if (vfx.HasVector3(id)) vfx.SetVector3(id, value);
            else if (vfx.HasVector3(id + "_vector")) vfx.SetVector3(id + "_vector", value);
            else if (vfx.HasVector3(id + "_position")) vfx.SetVector3(id + "_position", value);
        }

        static void SetVector2(VisualEffect vfx, string id, Vector2 value)
        {
            if (vfx.HasVector2(id)) vfx.SetVector2(id, value);
        }

        static void SetTexture(VisualEffect vfx, string id, Texture texture)
        {
            if (texture != null && vfx.HasTexture(id)) vfx.SetTexture(id, texture);
        }

        static void SetGradient(VisualEffect vfx, string id, Gradient gradient)
        {
            if (gradient != null && vfx.HasGradient(id)) vfx.SetGradient(id, gradient);
        }

        static void SetCurve(VisualEffect vfx, string id, AnimationCurve curve)
        {
            if (curve != null && vfx.HasAnimationCurve(id)) vfx.SetAnimationCurve(id, curve);
        }

        static Gradient SolidGradient(Color color)
        {
            var g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(color, 0f), new GradientColorKey(color, 1f) },
                new[] { new GradientAlphaKey(color.a * 0.15f, 0f), new GradientAlphaKey(color.a, 0.12f), new GradientAlphaKey(color.a * 0.85f, 0.75f), new GradientAlphaKey(0f, 1f) });
            return g;
        }

        static Gradient ClearRainGradient()
        {
            // Cool, soft drops — translucent instead of solid white.
            var c = new Color(0.72f, 0.78f, 0.88f, 1f);
            var g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(c, 0f), new GradientColorKey(c, 1f) },
                new[] { new GradientAlphaKey(0.08f, 0f), new GradientAlphaKey(0.38f, 0.12f), new GradientAlphaKey(0.32f, 0.75f), new GradientAlphaKey(0f, 1f) });
            return g;
        }

        static Gradient FadeGradient(Color color)
        {
            var g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(color, 0f), new GradientColorKey(color, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(color.a, 0.2f), new GradientAlphaKey(color.a * 0.85f, 0.7f), new GradientAlphaKey(0f, 1f) });
            return g;
        }

        static AnimationCurve ConstantCurve(float value)
        {
            return AnimationCurve.Constant(0f, 1f, value);
        }

        static Texture2D RainDrop()
        {
            // Soft vertical oval — same solid fill idea as snow's SoftDisc, just taller.
            if (s_RainDrop != null) return s_RainDrop;
            const int w = 64;
            const int h = 64;
            s_RainDrop = new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                name = "WeatherRainDrop",
                hideFlags = HideFlags.HideAndDontSave,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            float cx = (w - 1) * 0.5f;
            float cy = (h - 1) * 0.5f;
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    float nx = (x - cx) / cx;
                    float ny = (y - cy) / cy;
                    // Ellipse: narrower width, longer height so it reads as a drop.
                    float d = Mathf.Sqrt((nx * 1.55f) * (nx * 1.55f) + (ny * 0.75f) * (ny * 0.75f));
                    float a = Mathf.Clamp01(1f - d);
                    a = a * a * (3f - 2f * a);
                    s_RainDrop.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            }
            s_RainDrop.Apply(false, true);
            return s_RainDrop;
        }

        static Texture2D SoftDisc()
        {
            if (s_SoftDisc != null) return s_SoftDisc;
            const int size = 64;
            s_SoftDisc = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "WeatherSoftDisc",
                hideFlags = HideFlags.HideAndDontSave,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            float center = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float nx = (x - center) / center;
                    float ny = (y - center) / center;
                    float d = Mathf.Sqrt(nx * nx + ny * ny);
                    float a = Mathf.Clamp01(1f - d);
                    a = a * a * (3f - 2f * a);
                    s_SoftDisc.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            }
            s_SoftDisc.Apply(false, true);
            return s_SoftDisc;
        }

        static Texture2D CloudPuff()
        {
            if (s_CloudPuff != null) return s_CloudPuff;
            const int size = 128;
            s_CloudPuff = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "WeatherCloudPuff",
                hideFlags = HideFlags.HideAndDontSave,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };

            Vector2[] lobes =
            {
                new Vector2(-0.28f, -0.05f),
                new Vector2(0.05f, 0.12f),
                new Vector2(0.32f, -0.08f),
                new Vector2(-0.08f, -0.22f),
                new Vector2(0.18f, -0.18f),
                new Vector2(-0.2f, 0.18f)
            };
            float[] radii = { 0.42f, 0.48f, 0.38f, 0.34f, 0.3f, 0.28f };

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float u = (x / (float)(size - 1)) * 2f - 1f;
                    float v = (y / (float)(size - 1)) * 2f - 1f;
                    float flatV = v * 1.55f;
                    float dens = 0f;
                    for (int i = 0; i < lobes.Length; i++)
                    {
                        float dx = (u - lobes[i].x) / radii[i];
                        float dy = (flatV - lobes[i].y) / (radii[i] * 0.72f);
                        dens += Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy));
                    }
                    dens = Mathf.Clamp01(dens * 0.55f);
                    dens = dens * dens * (3f - 2f * dens);
                    float edge = Mathf.Clamp01(1.15f - Mathf.Sqrt(u * u + flatV * flatV));
                    s_CloudPuff.SetPixel(x, y, new Color(1f, 1f, 1f, dens * edge));
                }
            }
            s_CloudPuff.Apply(false, true);
            return s_CloudPuff;
        }
    }
}
