using UnityEngine;

namespace FPSGame
{
    /// <summary>
    /// Keeps Military_Drone rotors spinning the same way <c>Military_Drone@Idle.fbx</c> does:
    /// <c>P_Military_Drone_Screws_01..04</c> hubs rotate on <b>local Z</b> at ~2160 deg/s.
    /// Applied in LateUpdate after the Animator so wings keep spinning for the whole
    /// flight path (Takeoff → approach → dive) until the drone explodes.
    /// </summary>
    [DefaultExecutionOrder(1000)]
    public class DroneWingFx : MonoBehaviour
    {
        [Tooltip("Matches Military_Drone@Idle.fbx (~2160 deg/s on local Z).")]
        public float spinSpeed = 2160f;
        [Tooltip("Blink half-period in seconds (on/off each).")]
        public float blinkInterval = 0.35f;
        public float lightIntensity = 1.4f;
        public float lightRange = 0.35f;

        Transform[] m_Hubs;
        float[] m_Angles;
        Light[] m_Lights;
        AudioSource m_WingAudio;
        float m_BlinkTimer;
        bool m_BlinkOn = true;
        bool m_Spin = true;

        /// <summary>Keep spinning until detonation / destroy. Default true.</summary>
        public bool Spin
        {
            get => m_Spin;
            set
            {
                m_Spin = value;
                if (!m_Spin) StopWingAudio();
                else StartWingAudio();
            }
        }

        void Awake()
        {
            m_Hubs = new Transform[4];
            m_Angles = new float[4];
            m_Lights = new Light[4];
            for (int i = 0; i < 4; i++)
            {
                int n = i + 1;
                // Idle.fbx keys these P_ hubs (local Z). Skinned B_ bones are children of them.
                var hub = FindDeep(transform, $"P_Military_Drone_Screws_0{n}");
                m_Hubs[i] = hub;
                if (hub == null) continue;

                var existing = hub.Find("WingBlinkLight");
                if (existing != null) Destroy(existing.gameObject);

                var lightGo = new GameObject("WingBlinkLight");
                lightGo.transform.SetParent(hub, false);
                lightGo.transform.localPosition = Vector3.up * 0.02f;
                var light = lightGo.AddComponent<Light>();
                light.type = LightType.Point;
                light.color = Color.white;
                light.intensity = lightIntensity;
                light.range = lightRange;
                light.shadows = LightShadows.None;
                light.renderMode = LightRenderMode.ForcePixel;
                m_Lights[i] = light;
            }

            foreach (var smr in GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr != null && smr.name == "Military_Drone_Screws")
                    smr.updateWhenOffscreen = true;
            }

            SetupWingAudio();
        }

        void OnEnable()
        {
            m_Spin = true;
            StartWingAudio();
        }

        void OnDisable()
        {
            StopWingAudio();
        }

        void SetupWingAudio()
        {
            var clip = ShotAudio.WingDrone;
            if (clip == null) return;
            m_WingAudio = GetComponent<AudioSource>();
            if (m_WingAudio == null) m_WingAudio = gameObject.AddComponent<AudioSource>();
            m_WingAudio.clip = clip;
            m_WingAudio.loop = true;
            m_WingAudio.playOnAwake = false;
            m_WingAudio.spatialBlend = 1f;
            m_WingAudio.rolloffMode = AudioRolloffMode.Linear;
            m_WingAudio.minDistance = 4f;
            m_WingAudio.maxDistance = 40f;
            m_WingAudio.dopplerLevel = 0.15f;
            m_WingAudio.volume = 0.55f;
        }

        void StartWingAudio()
        {
            if (m_WingAudio == null || m_WingAudio.clip == null) return;
            if (!m_WingAudio.isPlaying) m_WingAudio.Play();
        }

        void StopWingAudio()
        {
            if (m_WingAudio != null && m_WingAudio.isPlaying) m_WingAudio.Stop();
        }

        void Update()
        {
            m_BlinkTimer += Time.deltaTime;
            if (m_BlinkTimer < blinkInterval) return;
            m_BlinkTimer = 0f;
            m_BlinkOn = !m_BlinkOn;
            for (int i = 0; i < m_Lights.Length; i++)
            {
                if (m_Lights[i] != null)
                    m_Lights[i].enabled = m_BlinkOn;
            }
        }

        void LateUpdate()
        {
            if (!m_Spin || !isActiveAndEnabled) return;

            // Always overwrite Animator screw poses (Idle/Takeoff/Move) with Idle-style Z spin
            // so rotors never freeze while the drone flies toward the player.
            float step = spinSpeed * Time.deltaTime;
            for (int i = 0; i < 4; i++)
            {
                if (m_Hubs[i] == null) continue;
                m_Angles[i] += step;
                // Same axis/direction as Military_Drone@Idle.fbx (all four hubs, local Z).
                m_Hubs[i].localRotation = Quaternion.Euler(0f, 0f, m_Angles[i]);
            }
        }

        static Transform FindDeep(Transform root, string name)
        {
            if (root.name == name) return root;
            for (int i = 0; i < root.childCount; i++)
            {
                var found = FindDeep(root.GetChild(i), name);
                if (found != null) return found;
            }
            return null;
        }

#if UNITY_EDITOR
        [Tooltip("Scene gizmo color for the drone hit collider.")]
        public Color colliderGizmoColor = new Color(0.15f, 1f, 0.35f, 1f);

        void OnDrawGizmos() => DrawColliderGizmos(selected: false);
        void OnDrawGizmosSelected() => DrawColliderGizmos(selected: true);

        void DrawColliderGizmos(bool selected)
        {
            var cols = GetComponentsInChildren<Collider>(true);
            if (cols == null || cols.Length == 0) return;

            var fill = colliderGizmoColor;
            fill.a = selected ? 0.22f : 0.1f;
            var wire = colliderGizmoColor;
            wire.a = selected ? 1f : 0.75f;

            for (int i = 0; i < cols.Length; i++)
            {
                var col = cols[i];
                if (col == null || !col.enabled) continue;

                bool isMainBody = col.transform.name == "P_Military_Drone_Basic"
                    || col.transform.name == "Military_Drone_Basic";
                var useFill = isMainBody ? fill : new Color(1f, 0.35f, 0.1f, fill.a);
                var useWire = isMainBody ? wire : new Color(1f, 0.45f, 0.15f, wire.a);

                if (col is BoxCollider box)
                {
                    var prev = Gizmos.matrix;
                    Gizmos.matrix = box.transform.localToWorldMatrix;
                    Gizmos.color = useFill;
                    Gizmos.DrawCube(box.center, box.size);
                    Gizmos.color = useWire;
                    Gizmos.DrawWireCube(box.center, box.size);
                    Gizmos.matrix = prev;
                }
                else if (col is SphereCollider sphere)
                {
                    var prev = Gizmos.matrix;
                    Gizmos.matrix = sphere.transform.localToWorldMatrix;
                    Gizmos.color = fill;
                    Gizmos.DrawSphere(sphere.center, sphere.radius);
                    Gizmos.color = wire;
                    Gizmos.DrawWireSphere(sphere.center, sphere.radius);
                    Gizmos.matrix = prev;
                }
                else if (col is CapsuleCollider capsule)
                {
                    Gizmos.color = fill;
                    Gizmos.DrawCube(capsule.bounds.center, capsule.bounds.size);
                    Gizmos.color = wire;
                    Gizmos.DrawWireCube(capsule.bounds.center, capsule.bounds.size);
                }
                else
                {
                    Gizmos.color = wire;
                    Gizmos.DrawWireCube(col.bounds.center, col.bounds.size);
                }
            }
        }
#endif
    }
}
