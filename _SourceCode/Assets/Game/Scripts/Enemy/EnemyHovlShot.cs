using System.Reflection;
using UnityEngine;

namespace FPSGame
{
    /// <summary>
    /// Damage relay for external projectile visuals (Hovl, Knife Plasma, etc.).
    /// Any shot that passes close to the player detonates with an impact (cover or not).
    /// Damage still respects cover via <see cref="Health.CanTakeDamage"/>.
    /// </summary>
    public class EnemyHovlShot : MonoBehaviour
    {
        const float kProximityHitRadius = 1.15f;

        const float kLandArriveRadius = 0.85f;

        EnemyAI m_Owner;
        PlayerController m_Player;
        PlayerController m_GuaranteedHit;
        float m_Damage;
        bool m_Spent;
        bool m_UseSweep;
        bool m_InstantBeam;
        bool m_HasLandPoint;
        Vector3 m_LandPoint;
        Vector3 m_PrevPos;
        float m_LandSpeed = 40f;

        public void Arm(EnemyAI owner, float damage, PlayerController guaranteedHit = null)
        {
            m_Owner = owner;
            m_Damage = damage;
            m_GuaranteedHit = guaranteedHit;
            m_HasLandPoint = false;
            m_Player = guaranteedHit != null ? guaranteedHit : Object.FindAnyObjectByType<PlayerController>();
            m_PrevPos = transform.position;
            SetupCollisionIgnore(owner);

            m_InstantBeam = HasComponentNamed("Laser");
            m_UseSweep = GetComponent<Collider>() == null && !m_InstantBeam;

            if (m_InstantBeam)
                ApplyInstantBeamDamage();
        }

        /// <summary>
        /// Miss shot: ignore trajectory cosmetics and detonate at this chosen world landing point.
        /// </summary>
        public void ArmLanding(EnemyAI owner, float damage, Vector3 landPoint)
        {
            m_Owner = owner;
            m_Damage = damage;
            m_GuaranteedHit = null;
            m_HasLandPoint = true;
            m_LandPoint = landPoint;
            m_Player = Object.FindAnyObjectByType<PlayerController>();
            m_PrevPos = transform.position;
            SetupCollisionIgnore(owner);

            m_InstantBeam = false;
            m_UseSweep = false;
            // Disable Knife self-flight so world colliders cannot steal the landing point.
            DisableKnifeFlight();
            ForceAim(landPoint - transform.position);
        }

        void DisableKnifeFlight()
        {
            foreach (var behaviour in GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (behaviour == null || behaviour.GetType().Name != "RaycastProjectile") continue;
                var speedField = behaviour.GetType().GetField("speed",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                if (speedField != null && speedField.FieldType == typeof(float))
                {
                    float speed = (float)speedField.GetValue(behaviour);
                    if (speed > 1f) m_LandSpeed = speed;
                    speedField.SetValue(behaviour, 0f);
                }
                behaviour.enabled = false;
            }
        }

        void SetupCollisionIgnore(EnemyAI owner)
        {
            var col = GetComponent<Collider>();
            if (col == null || owner == null) return;
            foreach (var other in owner.GetComponentsInChildren<Collider>())
            {
                if (other != null && other != col)
                    Physics.IgnoreCollision(col, other, true);
            }
        }

        bool HasComponentNamed(string typeName)
        {
            foreach (var behaviour in GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (behaviour != null && behaviour.GetType().Name == typeName)
                    return true;
            }
            return false;
        }

        void ApplyInstantBeamDamage()
        {
            if (m_GuaranteedHit != null && !m_GuaranteedHit.Health.IsDead)
            {
                // Laser visual already played — apply damage; cover may still block it.
                m_Spent = true;
                m_GuaranteedHit.Health.TakeDamage(m_Damage);
                ShotAudio.PlayBulletHit(transform.position, ResolveImpactHitVolume());
                return;
            }

            float maxDist = 400f;
            foreach (var behaviour in GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (behaviour == null || behaviour.GetType().Name != "Laser") continue;
                var field = behaviour.GetType().GetField("maxDistance",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                if (field != null && field.FieldType == typeof(float))
                    maxDist = (float)field.GetValue(behaviour);
                break;
            }

            if (Physics.Raycast(transform.position, transform.forward, out var hit, maxDist, ~0, QueryTriggerInteraction.Ignore))
                TryHit(hit.collider);
        }

        public void SetFlightSpeed(float speed)
        {
            if (speed > 1f) m_LandSpeed = speed;
            if (m_HasLandPoint) return; // Landing shots are driven by LateUpdate, not Knife flight.
            foreach (var behaviour in GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (behaviour == null || behaviour.GetType().Name != "RaycastProjectile") continue;
                var field = behaviour.GetType().GetField("speed",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                if (field != null && field.FieldType == typeof(float))
                    field.SetValue(behaviour, speed);
            }
        }

        /// <summary>
        /// Lock the visual projectile (and any Knife raycast origin) onto the intended aim direction.
        /// Prefab OnEnable can leave child axes facing barrel-forward otherwise.
        /// </summary>
        public void ForceAim(Vector3 worldDirection)
        {
            if (worldDirection.sqrMagnitude < 0.0001f) return;
            var dir = worldDirection.normalized;
            var rot = Quaternion.LookRotation(dir, Vector3.up);
            transform.rotation = rot;

            foreach (var behaviour in GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (behaviour == null || behaviour.GetType().Name != "RaycastProjectile") continue;
                var originField = behaviour.GetType().GetField("raycastOrigin",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                if (originField == null || originField.FieldType != typeof(Transform)) continue;
                var origin = originField.GetValue(behaviour) as Transform;
                if (origin == null) continue;
                origin.rotation = rot;
            }
        }

        void LateUpdate()
        {
            if (m_Spent || m_InstantBeam) return;

            // Miss shots: move straight to the chosen landing point and detonate there.
            if (m_HasLandPoint)
            {
                var toLand = m_LandPoint - transform.position;
                float landDist = toLand.magnitude;
                if (landDist <= kLandArriveRadius)
                {
                    transform.position = m_LandPoint;
                    DetonateAtPoint(m_LandPoint, dealDamage: false);
                    return;
                }
                if (landDist > 0.0001f)
                {
                    var step = Mathf.Min(landDist, m_LandSpeed * Time.deltaTime);
                    var dir = toLand / landDist;
                    transform.rotation = Quaternion.LookRotation(dir, Vector3.up);
                    transform.position += dir * step;
                }
                m_PrevPos = transform.position;
                return;
            }

            // Accuracy-confirmed shots steer into the player.
            if (m_GuaranteedHit != null)
            {
                if (m_GuaranteedHit.Health.IsDead)
                    m_GuaranteedHit = null;
                else
                {
                    var aim = m_GuaranteedHit.AimPoint;
                    var toAim = aim - transform.position;
                    if (toAim.sqrMagnitude > 0.0001f)
                        transform.rotation = Quaternion.LookRotation(toAim.normalized, Vector3.up);
                }
            }

            // Any bullet that passes close enough: explode + impact (even behind cover).
            if (TryProximityDetonate())
                return;

            if (!m_UseSweep)
            {
                m_PrevPos = transform.position;
                return;
            }

            var delta = transform.position - m_PrevPos;
            float dist = delta.magnitude;
            if (dist > 1e-5f
                && Physics.Raycast(m_PrevPos, delta.normalized, out var hit, dist + 0.05f, ~0, QueryTriggerInteraction.Ignore))
            {
                // Hitting the cover crate next to the player still counts as a near hit visually.
                if (IsNearPlayer(hit.point) || hit.collider.GetComponentInParent<PlayerController>() != null)
                {
                    DetonateNearPlayer(hit.point, m_Player);
                    return;
                }
                TryHit(hit.collider);
            }

            m_PrevPos = transform.position;
        }

        bool TryProximityDetonate()
        {
            if (m_Player == null || m_Player.Health.IsDead) return false;
            if (!IsNearPlayer(transform.position)) return false;
            DetonateNearPlayer(transform.position, m_Player);
            return true;
        }

        bool IsNearPlayer(Vector3 point)
        {
            if (m_Player == null) return false;
            var aim = m_Player.AimPoint;
            var chest = m_Player.transform.position + Vector3.up * 1.0f;
            return Vector3.Distance(point, aim) <= kProximityHitRadius
                || Vector3.Distance(point, chest) <= kProximityHitRadius;
        }

        void OnCollisionEnter(Collision collision)
        {
            if (m_Spent || collision == null) return;
            var point = collision.contactCount > 0 ? collision.GetContact(0).point : transform.position;
            if (IsNearPlayer(point) || collision.collider.GetComponentInParent<PlayerController>() != null)
                DetonateNearPlayer(point, m_Player);
            else
                TryHit(collision.collider);
        }

        void OnTriggerEnter(Collider other)
        {
            TryHit(other);
        }

        void TryHit(Collider other)
        {
            if (m_Spent || other == null) return;
            if (m_Owner != null && other.GetComponentInParent<EnemyAI>() == m_Owner) return;
            var player = other.GetComponentInParent<PlayerController>();
            if (player == null) return;
            DetonateNearPlayer(transform.position, player);
        }

        /// <summary>
        /// Always shows explosion/impact. Damage applies only when the player can take it (exposed).
        /// </summary>
        void DetonateNearPlayer(Vector3 explodeAt, PlayerController player)
        {
            DetonateAtPoint(explodeAt, dealDamage: player != null, player);
        }

        void DetonateAtPoint(Vector3 explodeAt, bool dealDamage, PlayerController player = null)
        {
            if (m_Spent) return;
            m_Spent = true;

            if (dealDamage && player != null && !player.Health.IsDead)
                player.Health.TakeDamage(m_Damage);

            // Use only the Knife demo explosion wired on the projectile — not the tinted FX_Handgun*_Impact overlays.
            TriggerKnifeExplosion(explodeAt);
            // Authored Knife impact prefabs have no AudioSource — always play a hit boom (ground, cover, player).
            ShotAudio.PlayBulletHit(explodeAt, ResolveImpactHitVolume());
            StopKnifeProjectile();
            Destroy(gameObject, 0.05f);
        }

        float ResolveImpactHitVolume()
        {
            if (m_Owner != null
                && (m_Owner.isRoundScheduled || GameConfig.IsScheduledRobotType(m_Owner.enemyTypeId)))
                return 0.85f;
            return 0.72f;
        }

        void TriggerKnifeExplosion(Vector3 position)
        {
            foreach (var behaviour in GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (behaviour == null || behaviour.GetType().Name != "RaycastProjectile") continue;

                var explosionField = behaviour.GetType().GetField("explosion",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                var scaleField = behaviour.GetType().GetField("explosionScale",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                var prefab = explosionField != null ? explosionField.GetValue(behaviour) as GameObject : null;
                if (prefab == null) continue;

                var fx = Instantiate(prefab, position, Quaternion.identity);
                float scale = scaleField != null ? (float)scaleField.GetValue(behaviour) : 1f;
                fx.transform.localScale *= scale;
                GraphicsQuality.PrepareImpactFx(fx);
                Destroy(fx, 10f);
                break;
            }
        }

        void StopKnifeProjectile()
        {
            foreach (var behaviour in GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (behaviour == null || behaviour.GetType().Name != "RaycastProjectile") continue;
                var onHit = behaviour.GetType().GetMethod("OnHit", BindingFlags.Instance | BindingFlags.NonPublic);
                if (onHit != null)
                    onHit.Invoke(behaviour, null);
                else
                    behaviour.enabled = false;
            }

            foreach (var ps in GetComponentsInChildren<ParticleSystem>(true))
            {
                if (ps != null) ps.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            }
        }
    }
}
