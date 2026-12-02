using System.Reflection;
using UnityEngine;
using UnityEngine.VFX;

namespace FPSGame
{
    /// <summary>
    /// Turns the menu robot and cycles guard idle, a shot, and a run.
    /// The handgun controller otherwise walks itself into jump or death.
    /// </summary>
    public class MenuShowcase : MonoBehaviour
    {
        public const string IdleState = "idle_guard_hg";

        static readonly string[] ShowcaseStates = { "idle_guard_hg", "shoot_single_hg", "run_gunMiddle_hg" };
        static readonly float[] HoldSeconds = { 4.2f, 2.1f, 3.6f };
        const float ShotNormalizedTime = 0.4f;

        [SerializeField] private Transform _commander;
        [SerializeField] private GameObject _shotPrefab;
        [SerializeField] private float _turnAmplitude = 12f;
        [SerializeField] private float _turnSpeed = 0.3f;

        static readonly Vector3 MuzzleLocal = new Vector3(-42.60f, -37.32f, -0.49f);

        Animator m_Animator;
        Quaternion _restRotation;
        int m_Index;
        float m_HoldUntil;
        string m_State = IdleState;
        Transform m_Muzzle;
        Transform m_Hand;
        bool m_ShotThisPose;

        void Awake()
        {
            if (_commander == null) return;
            _restRotation = _commander.localRotation;
            m_Animator = _commander.GetComponentInChildren<Animator>();
            if (m_Animator == null) return;
            m_Animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        }

        void Start()
        {
            if (m_Animator == null) return;
            m_Animator.Rebind();
            m_Animator.Update(0f);
            BeginState(0);
        }

        void BeginState(int index)
        {
            m_Index = index;
            m_State = ShowcaseStates[index];
            m_HoldUntil = Time.unscaledTime + HoldSeconds[index];
            m_ShotThisPose = false;
            m_Animator.speed = 1f;
            m_Animator.CrossFadeInFixedTime(m_State, 0.25f);
        }

        void LateUpdate()
        {
            if (_commander != null)
                _commander.localRotation = _restRotation * Quaternion.Euler(0f, Mathf.Sin(Time.unscaledTime * _turnSpeed) * _turnAmplitude, 0f);

            if (m_Animator == null) return;
            if (Time.unscaledTime >= m_HoldUntil)
                BeginState((m_Index + 1) % ShowcaseStates.Length);

            if (m_State == "shoot_single_hg")
            {
                var info = m_Animator.GetCurrentAnimatorStateInfo(0);
                if (info.IsName(m_State) && !m_Animator.IsInTransition(0))
                {
                    if (!m_ShotThisPose && info.normalizedTime >= ShotNormalizedTime && info.normalizedTime < 1f)
                    {
                        m_ShotThisPose = true;
                        FireAlongGun();
                    }
                    if (info.normalizedTime >= 0.96f)
                        m_Animator.speed = 0f;
                }
            }

            if (m_State == "shoot_single_hg" && m_Animator.speed == 0f)
                return;

            bool inTransition = m_Animator.IsInTransition(0);
            bool onState = m_Animator.GetCurrentAnimatorStateInfo(0).IsName(m_State);
            bool nextIsState = inTransition && m_Animator.GetNextAnimatorStateInfo(0).IsName(m_State);
            bool leaving = inTransition && !m_Animator.GetNextAnimatorStateInfo(0).IsName(m_State);
            if (leaving || (!onState && !nextIsState))
                m_Animator.CrossFadeInFixedTime(m_State, 0.12f);
        }

        void FireAlongGun()
        {
            if (_commander == null) return;
            var muzzle = GunMuzzle();
            if (muzzle == null) return;
            var forward = muzzle.forward;
            if (forward.sqrMagnitude < 0.0001f) return;
            forward.Normalize();
            var rotation = Quaternion.LookRotation(forward, Vector3.up);

            // Prefer the same round FX wired on the commander EnemyAI.
            var ai = _commander.GetComponentInChildren<EnemyAI>(true);
            var muzzleFx = ai != null && ai.muzzleFlashPrefab != null ? ai.muzzleFlashPrefab : null;
            var projectileFx = ai != null && ai.projectileVisualPrefab != null ? ai.projectileVisualPrefab : _shotPrefab;
            if (muzzleFx == null && projectileFx == null) muzzleFx = _shotPrefab;

            if (muzzleFx != null)
            {
                var flash = Instantiate(muzzleFx, muzzle.position, rotation);
                PlayShowcaseFx(flash);
                Destroy(flash, 2f);
            }
            if (projectileFx == null) return;

            var shot = Instantiate(projectileFx, muzzle.position, rotation);
            shot.transform.SetParent(null, true);
            MenuGunShot.ResolveKnifeImpact(shot, out var impactPrefab, out var impactScale);
            foreach (var behaviour in shot.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (behaviour == null) continue;
                behaviour.enabled = false;
            }
            PlayShowcaseFx(shot);
            var flight = shot.AddComponent<MenuGunShot>();
            flight.Begin(forward, 14f, impactPrefab, impactScale);
            Destroy(shot, 2.2f);
        }

        static void PlayShowcaseFx(GameObject root)
        {
            if (root == null) return;
            foreach (var ps in root.GetComponentsInChildren<ParticleSystem>(true))
            {
                var main = ps.main;
                main.scalingMode = ParticleSystemScalingMode.Hierarchy;
                ps.gameObject.SetActive(true);
                ps.Clear(true);
                ps.Play(true);
            }
            foreach (var vfx in root.GetComponentsInChildren<VisualEffect>(true))
            {
                vfx.enabled = true;
                vfx.Reinit();
                vfx.Play();
            }
        }

        Transform GunMuzzle()
        {
            if (m_Muzzle == null)
            {
                Transform bone = null;
                foreach (var t in _commander.GetComponentsInChildren<Transform>(true))
                {
                    if (t.name == "ArmPosition_Right") bone = t;
                    else if (t.name == "Hand_Right") m_Hand = t;
                }
                if (bone == null) return null;
                var go = new GameObject("MenuMuzzle");
                m_Muzzle = go.transform;
                m_Muzzle.SetParent(bone, false);
                m_Muzzle.localPosition = MuzzleLocal;
            }
            if (m_Hand != null)
            {
                var axis = m_Muzzle.position - m_Hand.position;
                if (axis.sqrMagnitude > 0.0001f && axis.sqrMagnitude < 4f)
                    m_Muzzle.rotation = Quaternion.LookRotation(axis.normalized, Vector3.up);
                else if (m_Hand.forward.sqrMagnitude > 0.0001f)
                {
                    m_Muzzle.position = m_Hand.position + m_Hand.forward * 0.35f;
                    m_Muzzle.rotation = Quaternion.LookRotation(m_Hand.forward, Vector3.up);
                }
            }
            return m_Muzzle;
        }
    }

    /// <summary>Carries the menu shot along the gun forward and spawns impact FX on wall hits.</summary>
    public class MenuGunShot : MonoBehaviour
    {
        Vector3 m_Direction;
        float m_Speed;
        GameObject m_ImpactPrefab;
        float m_ImpactScale = 1f;
        bool m_Spent;

        public void Begin(Vector3 direction, float speed, GameObject impactPrefab = null, float impactScale = 1f)
        {
            m_Direction = direction.sqrMagnitude > 0.0001f ? direction.normalized : Vector3.forward;
            m_Speed = speed;
            m_ImpactPrefab = impactPrefab;
            m_ImpactScale = impactScale > 0.01f ? impactScale : 1f;
        }

        /// <summary>Pulls the Knife RaycastProjectile explosion prefab used by round combat.</summary>
        public static void ResolveKnifeImpact(GameObject shotRoot, out GameObject impactPrefab, out float impactScale)
        {
            impactPrefab = null;
            impactScale = 1f;
            if (shotRoot == null) return;
            foreach (var behaviour in shotRoot.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (behaviour == null || behaviour.GetType().Name != "RaycastProjectile") continue;
                var explosionField = behaviour.GetType().GetField("explosion",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                var scaleField = behaviour.GetType().GetField("explosionScale",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                impactPrefab = explosionField != null ? explosionField.GetValue(behaviour) as GameObject : null;
                if (scaleField != null) impactScale = (float)scaleField.GetValue(behaviour);
                if (impactPrefab != null) return;
            }
        }

        void Update()
        {
            if (m_Spent) return;
            float step = m_Speed * Time.unscaledDeltaTime;
            if (Physics.Raycast(transform.position, m_Direction, out var hit, step + 0.08f, ~0, QueryTriggerInteraction.Ignore))
            {
                // Ignore other flying FX / robots without solid level geometry.
                if (hit.collider != null && hit.collider.GetComponentInParent<MenuGunShot>() == null)
                {
                    SpawnImpact(hit.point, hit.normal);
                    m_Spent = true;
                    Destroy(gameObject);
                    return;
                }
            }
            transform.position += m_Direction * step;
        }

        void SpawnImpact(Vector3 point, Vector3 normal)
        {
            if (m_ImpactPrefab == null) return;
            var rot = normal.sqrMagnitude > 0.0001f
                ? Quaternion.LookRotation(normal)
                : Quaternion.identity;
            var fx = Instantiate(m_ImpactPrefab, point + normal * 0.02f, rot);
            fx.transform.localScale *= m_ImpactScale;
            GraphicsQuality.PrepareImpactFx(fx);
            foreach (var ps in fx.GetComponentsInChildren<ParticleSystem>(true))
            {
                var main = ps.main;
                main.scalingMode = ParticleSystemScalingMode.Hierarchy;
                ps.Play(true);
            }
            foreach (var vfx in fx.GetComponentsInChildren<VisualEffect>(true))
            {
                vfx.enabled = true;
                vfx.Reinit();
                vfx.Play();
            }
            Destroy(fx, 4f);
        }
    }
}
