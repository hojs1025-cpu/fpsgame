using System;
using System.Collections;
using UnityEngine;

namespace FPSGame
{
    /// <summary>
    /// Hitscan first-person weapon. The visual model is fully replaceable:
    /// assign any prefab to <see cref="weaponModelPrefab"/> (arms + gun, or just a gun) and it replaces
    /// the children of <see cref="modelRoot"/> at startup. Put an empty child named "Muzzle" in that prefab
    /// to mark where tracers and muzzle flashes start.
    /// </summary>
    public class PlayerWeapon : MonoBehaviour
    {
        public static event Action<Vector3> Fired;

        [Header("Model (swappable)")]
        [Tooltip("Optional. If set, replaces whatever is under Model Root at startup.")]
        public GameObject weaponModelPrefab;
        public Transform modelRoot;
        public Transform muzzle;
        [Tooltip("Scale applied to Model Root. The default rifle is robot-sized; use 1 for a model made for first-person view.")]
        public float modelScale = 0.35f;

        [Header("Effects")]
        [Tooltip("Particle burst used only when a shot hits an enemy. Wall hits use the classic flash sphere.")]
        public GameObject enemyImpactEffectPrefab;
        [SerializeField] private GameObject _muzzleEffectPrefab;
        [SerializeField] private GameObject _worldImpactEffectPrefab;
        [Tooltip("Optional flying projectile visual (e.g. Knife Plasma). When set, replaces the LineRenderer tracer.")]
        public GameObject projectileVisualPrefab;
        public Material tracerMaterial;
        public Color muzzleFlashColor = new Color(0.35f, 0.9f, 1f);
        public AudioClip fireSound;

        [Header("Feel")]
        public float spreadDegrees = 0.4f;
        public float recoilKickBack = 0.04f;
        public float recoilRecoverSpeed = 12f;
        [Tooltip("How far the weapon drops while hidden (Idle).")]
        public Vector3 loweredOffset = new Vector3(0f, -0.2f, -0.08f);
        public float aimTurnSpeed = 20f;

        public bool TriggerHeld { get; set; }
        /// <summary>Screen position of the crosshair; shots go through this pixel.</summary>
        public Vector2 AimScreenPosition { get; set; }
        public bool Lowered { get; set; }
        /// <summary>Overlay camera that draws the weapon (set by CombatCamera). Used so the gun visually points at the crosshair.</summary>
        public Camera ViewModelCamera { get; set; }

        Camera m_Camera;
        AudioSource m_Audio;
        Light m_FlashLight;
        Vector3 m_ModelRestPos;
        Vector3 m_HolderRestPos;
        float m_LowerBlend;
        float m_NextFireTime;

        void Awake()
        {
            m_Camera = GetComponentInParent<Camera>();
            m_HolderRestPos = transform.localPosition;
            AimScreenPosition = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
            if (modelRoot == null) modelRoot = transform;
            if (modelRoot != transform) modelRoot.localScale = Vector3.one * modelScale;

            if (weaponModelPrefab != null)
            {
                for (int i = modelRoot.childCount - 1; i >= 0; i--)
                    Destroy(modelRoot.GetChild(i).gameObject);
                var model = Instantiate(weaponModelPrefab, modelRoot, false);
                var customMuzzle = FindDeep(model.transform, "Muzzle");
                if (customMuzzle != null) muzzle = customMuzzle;
            }
            if (muzzle == null) muzzle = FindDeep(modelRoot, "Muzzle") ?? modelRoot;

            m_ModelRestPos = modelRoot.localPosition;
            m_Audio = GetComponent<AudioSource>();
            if (m_Audio == null)
            {
                m_Audio = gameObject.AddComponent<AudioSource>();
                m_Audio.playOnAwake = false;
                m_Audio.spatialBlend = 0f;
            }
            if (fireSound == null) fireSound = ShotAudio.Player;

            var flashGo = new GameObject("MuzzleFlashLight");
            flashGo.transform.SetParent(muzzle, false);
            m_FlashLight = flashGo.AddComponent<Light>();
            m_FlashLight.type = LightType.Point;
            m_FlashLight.range = 4f;
            m_FlashLight.intensity = 0f;
            m_FlashLight.color = muzzleFlashColor;
        }

        void Update()
        {
            m_LowerBlend = Mathf.MoveTowards(m_LowerBlend, Lowered ? 1f : 0f, 6f * Time.deltaTime);
            transform.localPosition = m_HolderRestPos + loweredOffset * m_LowerBlend;

            // Point the gun through the crosshair as seen by the camera that draws it.
            var viewCamera = ViewModelCamera != null ? ViewModelCamera : m_Camera;
            var aimPoint = viewCamera.ScreenPointToRay(AimScreenPosition).GetPoint(20f);
            var aimRotation = Quaternion.LookRotation(aimPoint - transform.position, m_Camera.transform.up);
            var loweredRotation = m_Camera.transform.rotation * Quaternion.Euler(25f, -10f, 0f);
            var targetRotation = Quaternion.Slerp(aimRotation, loweredRotation, m_LowerBlend);
            transform.rotation = Quaternion.Slerp(transform.rotation, targetRotation, 1f - Mathf.Exp(-aimTurnSpeed * Time.deltaTime));

            modelRoot.localPosition = Vector3.Lerp(modelRoot.localPosition, m_ModelRestPos, recoilRecoverSpeed * Time.deltaTime);
            if (m_FlashLight.intensity > 0f)
                m_FlashLight.intensity = Mathf.MoveTowards(m_FlashLight.intensity, 0f, 120f * Time.deltaTime);

            if (TriggerHeld && Time.time >= m_NextFireTime)
            {
                m_NextFireTime = Time.time + 1f / Mathf.Max(0.1f, GameConfig.Current.player.fireRate);
                Fire();
            }
        }

        void Fire()
        {
            var config = GameConfig.Current.player;
            var cursorRay = AimRay();
            var origin = cursorRay.origin;
            var direction = Quaternion.AngleAxis(UnityEngine.Random.Range(0f, spreadDegrees), UnityEngine.Random.onUnitSphere) * cursorRay.direction;

            Vector3 endPoint = origin + direction * config.range;
            EnemyAI hitEnemy = null;
            Vector3 hitNormal = -direction;
            var aimRay = new Ray(origin, direction);
            if (RaycastIgnoringPlayer(aimRay, config.range, out var hit))
            {
                endPoint = hit.point;
                hitNormal = hit.normal;
                hitEnemy = hit.collider.GetComponentInParent<EnemyAI>();
            }

            // Always flash at the weapon muzzle (view-model layer) when the player fires.
            SpawnMuzzleEffect();

            bool useProjectile = projectileVisualPrefab != null;
            if (useProjectile)
            {
                // Damage waits until the flying bullet reaches the enemy.
                // Fly along the cursor ray so bullet height matches the crosshair (not gun-tip skew).
                SpawnProjectileVisual(aimRay, endPoint, hitEnemy);
            }
            else
            {
                // Instant tracer: apply damage on the hitscan frame.
                if (hitEnemy != null)
                {
                    hitEnemy.OnShotByPlayer();
                    SpawnEnemyBodyHit(endPoint, hitNormal);
                    CombatCamera.ReportPlayerHit(hitEnemy);
                }
                StartCoroutine(Tracer(TracerStart(), endPoint));
            }

            m_FlashLight.intensity = 6f;
            modelRoot.localPosition = m_ModelRestPos - Vector3.forward * recoilKickBack;
            if (fireSound != null && fireSound != ShotAudio.Player && m_Audio != null)
                m_Audio.PlayOneShot(fireSound, 0.85f);
            else
                ShotAudio.PlayPlayerFire(0.85f);

            Fired?.Invoke(origin);
        }

        /// <summary>
        /// Spawns the flying projectile on the cursor aim ray so its height matches the crosshair.
        /// (Spawning from the view-model muzzle and angling toward the aim point made shots under a
        /// drone still clip the body.) Damage is applied by <see cref="PlayerProjectileShot"/> on impact.
        /// </summary>
        void SpawnProjectileVisual(Ray aimRay, Vector3 aimPoint, EnemyAI predictedTarget)
        {
            float aimDist = Vector3.Distance(aimRay.origin, aimPoint);
            float startDist = Mathf.Min(1.2f, Mathf.Max(0.35f, aimDist * 0.15f));
            Vector3 spawnPos = aimRay.GetPoint(startDist);
            Vector3 direction = aimRay.direction.sqrMagnitude > 1e-6f
                ? aimRay.direction.normalized
                : (aimPoint - spawnPos).normalized;
            if (direction.sqrMagnitude < 1e-6f) direction = transform.forward;

            var rotation = Quaternion.LookRotation(direction, Vector3.up);
            var shot = Instantiate(projectileVisualPrefab, spawnPos, rotation);
            shot.transform.SetPositionAndRotation(spawnPos, rotation);

            var player = GetComponentInParent<PlayerController>();
            if (player != null)
            {
                var playerCols = player.GetComponentsInChildren<Collider>(true);
                foreach (var shotCol in shot.GetComponentsInChildren<Collider>(true))
                {
                    if (shotCol == null) continue;
                    foreach (var pc in playerCols)
                    {
                        if (pc != null) Physics.IgnoreCollision(shotCol, pc, true);
                    }
                }
            }

            var relay = shot.GetComponent<PlayerProjectileShot>();
            if (relay == null) relay = shot.AddComponent<PlayerProjectileShot>();
            relay.Arm(predictedTarget, enemyImpactEffectPrefab);
            // 5× the previous 70 flight speed so hits register quickly at boss ranges.
            float speed = GameConfig.Current.player.bulletSpeed > 0f
                ? GameConfig.Current.player.bulletSpeed
                : 350f;
            relay.SetFlightSpeed(speed);

            foreach (var behaviour in shot.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (behaviour == null || behaviour.GetType().Name != "ParticleGroupEmitter") continue;
                var emit = behaviour.GetType().GetMethod("Emit", new[] { typeof(int) });
                emit?.Invoke(behaviour, new object[] { 1 });
            }
        }

        void SpawnMuzzleEffect()
        {
            if (_muzzleEffectPrefab == null || muzzle == null) return;

            // Parent to the muzzle so the flash tracks the view-model barrel.
            var fx = Instantiate(_muzzleEffectPrefab, muzzle.position, muzzle.rotation, muzzle);
            fx.transform.localPosition = Vector3.zero;
            fx.transform.localRotation = Quaternion.identity;

            // Weapon is drawn by the FirstPersonWeapon overlay camera; keep the flash on that layer.
            int layer = muzzle.gameObject.layer;
            foreach (var t in fx.GetComponentsInChildren<Transform>(true))
                t.gameObject.layer = layer;

            // Plasma Gun MuzzleflashEmitter has "Distortion Out" (Knife/Distortion). On the weapon
            // overlay camera the opaque texture sample is black → solid black billboard. Strip first.
            CombatVfx.StripDistortionLayers(fx);

            foreach (var ps in fx.GetComponentsInChildren<ParticleSystem>(true))
            {
                if (ps == null || !ps.gameObject.activeInHierarchy) continue;
                var main = ps.main;
                // Local space keeps the burst glued to the barrel under the weapon camera.
                main.simulationSpace = ParticleSystemSimulationSpace.Local;
                ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                ps.Play(true);
            }

            // Match demo shot emitters: emit once if the prefab uses ParticleGroupEmitter.
            foreach (var behaviour in fx.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (behaviour == null || !behaviour.isActiveAndEnabled) continue;
                if (behaviour.GetType().Name != "ParticleGroupEmitter") continue;
                var emit = behaviour.GetType().GetMethod("Emit", new[] { typeof(int) });
                emit?.Invoke(behaviour, new object[] { 1 });
            }

            CombatVfx.MakeAdditiveTransparent(fx);
            GraphicsQuality.PrepareImpactFx(fx);
            Destroy(fx, 3f);
        }

        Ray AimRay() => m_Camera.ScreenPointToRay(AimScreenPosition);

        /// <summary>World point that appears on screen where the (overlay-drawn) muzzle is.</summary>
        Vector3 TracerStart()
        {
            if (ViewModelCamera == null) return muzzle.position;
            var screen = ViewModelCamera.WorldToScreenPoint(muzzle.position);
            return m_Camera.ScreenToWorldPoint(new Vector3(screen.x, screen.y, 1.5f));
        }

        static bool RaycastIgnoringPlayer(Ray ray, float range, out RaycastHit closest)
        {
            closest = default;
            float best = float.MaxValue;
            foreach (var hit in Physics.RaycastAll(ray, range, ~0, QueryTriggerInteraction.Ignore))
            {
                if (hit.distance >= best || hit.collider.GetComponentInParent<PlayerController>() != null) continue;
                best = hit.distance;
                closest = hit;
            }
            return best < float.MaxValue;
        }

        IEnumerator Tracer(Vector3 from, Vector3 to)
        {
            var go = new GameObject("Tracer");
            var line = go.AddComponent<LineRenderer>();
            line.useWorldSpace = true;
            line.positionCount = 2;
            line.SetPosition(0, from);
            line.SetPosition(1, to);
            line.startWidth = 0.025f;
            line.endWidth = 0.01f;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            if (tracerMaterial != null) line.sharedMaterial = tracerMaterial;
            // Electric cyan bolt color (HDR) so the shot reads as energy, not warm lead.
            var electric = new Color(0.55f, 0.95f, 1.4f, 1f);
            line.startColor = electric;
            line.endColor = new Color(electric.r, electric.g, electric.b, 0.15f);
            yield return new WaitForSeconds(0.04f);
            Destroy(go);
        }

        /// <summary>Green burst on the enemy body. Other combat particles stay off.</summary>
        void SpawnEnemyBodyHit(Vector3 point, Vector3 normal)
        {
            if (enemyImpactEffectPrefab == null) return;
            var fx = Instantiate(enemyImpactEffectPrefab, point + normal * 0.02f, Quaternion.LookRotation(normal));
            GraphicsQuality.PrepareImpactFx(fx);
            Destroy(fx, 1.5f);
        }

        static Transform FindDeep(Transform root, string name)
        {
            if (root.name == name) return root;
            foreach (Transform child in root)
            {
                var found = FindDeep(child, name);
                if (found != null) return found;
            }
            return null;
        }
    }
}
