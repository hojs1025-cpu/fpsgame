using UnityEngine;

namespace FPSGame
{
    /// <summary>
    /// Enemy bullet. Damage and speed are set by the shooter from config.json.
    /// Passing close to the player always detonates with an impact; cover may still block damage.
    /// </summary>
    public class EnemyProjectile : MonoBehaviour
    {
        const float kProximityHitRadius = 1.15f;

        public float radius = 0.05f;
        public float lifetime = 4f;
        [Tooltip("Optional effect spawned where the bullet hits.")]
        public GameObject impactEffectPrefab;

        const float kLandArriveRadius = 0.85f;

        EnemyAI m_Owner;
        PlayerController m_Player;
        PlayerController m_GuaranteedHit;
        float m_Damage;
        float m_Speed;
        float m_DieTime;
        bool m_HasLandPoint;
        Vector3 m_LandPoint;

        public void Launch(EnemyAI owner, float damage, float speed, PlayerController guaranteedHit = null, GameObject visualPrefab = null)
        {
            PrepareVisual(visualPrefab);
            m_Owner = owner;
            m_Damage = damage;
            m_Speed = speed;
            m_GuaranteedHit = guaranteedHit;
            m_HasLandPoint = false;
            m_Player = guaranteedHit != null ? guaranteedHit : Object.FindAnyObjectByType<PlayerController>();
            m_DieTime = Time.time + lifetime;
        }

        /// <summary>Miss shot: fly to an arbitrary landing point and detonate there.</summary>
        public void LaunchAt(EnemyAI owner, float damage, float speed, Vector3 landPoint, GameObject visualPrefab = null)
        {
            PrepareVisual(visualPrefab);
            m_Owner = owner;
            m_Damage = damage;
            m_Speed = speed;
            m_GuaranteedHit = null;
            m_HasLandPoint = true;
            m_LandPoint = landPoint;
            m_Player = Object.FindAnyObjectByType<PlayerController>();
            m_DieTime = Time.time + lifetime;
            var toLand = landPoint - transform.position;
            if (toLand.sqrMagnitude > 0.0001f)
                transform.rotation = Quaternion.LookRotation(toLand.normalized, Vector3.up);
        }

        void PrepareVisual(GameObject visualPrefab)
        {
            // Only strip the classic mesh when a Knife/Hovl visual replaces it.
            // No override → keep the authored bullet renderers/particles visible.
            if (visualPrefab == null) return;

            foreach (var renderer in GetComponentsInChildren<Renderer>(true))
                renderer.enabled = false;
            foreach (var ps in GetComponentsInChildren<ParticleSystem>(true))
                ps.gameObject.SetActive(false);
            AttachVisual(visualPrefab);
        }

        void Update()
        {
            if (GameManager.Instance != null && GameManager.Instance.IsGameOver)
            {
                Destroy(gameObject);
                return;
            }
            if (Time.time >= m_DieTime)
            {
                Destroy(gameObject);
                return;
            }

            float step = m_Speed * Time.deltaTime;

            if (m_HasLandPoint)
            {
                var toLand = m_LandPoint - transform.position;
                float aimDist = toLand.magnitude;
                if (aimDist > 0.001f)
                    transform.rotation = Quaternion.LookRotation(toLand / aimDist, Vector3.up);

                if (aimDist <= step + kLandArriveRadius)
                {
                    SpawnImpact(m_LandPoint, -transform.forward);
                    Destroy(gameObject);
                    return;
                }

                transform.position += transform.forward * step;
                return;
            }

            if (m_GuaranteedHit != null && !m_GuaranteedHit.Health.IsDead)
            {
                var aim = m_GuaranteedHit.AimPoint;
                var toAim = aim - transform.position;
                float aimDist = toAim.magnitude;
                if (aimDist > 0.001f)
                    transform.rotation = Quaternion.LookRotation(toAim / aimDist, Vector3.up);

                if (TryWorldBlock(step, aimDist, out var block) && !IsAdjacentCover(block.point))
                {
                    // Near the player/cover: still treat as a hit impact.
                    if (IsNearPlayer(block.point))
                        DetonateNearPlayer(block.point, m_GuaranteedHit);
                    else
                    {
                        SpawnImpact(block.point, block.normal);
                        Destroy(gameObject);
                    }
                    return;
                }

                if (aimDist <= step + kProximityHitRadius)
                {
                    DetonateNearPlayer(transform.position, m_GuaranteedHit);
                    return;
                }

                transform.position += transform.forward * step;
                return;
            }

            // Miss / free flight: still explode if the bullet skims the player.
            if (IsNearPlayer(transform.position))
            {
                DetonateNearPlayer(transform.position, m_Player);
                return;
            }

            var hits = Physics.SphereCastAll(transform.position, radius, transform.forward, step, ~0, QueryTriggerInteraction.Ignore);
            RaycastHit? closest = null;
            foreach (var hit in hits)
            {
                if (hit.collider.GetComponentInParent<EnemyAI>() != null) continue;
                if (closest == null || hit.distance < closest.Value.distance) closest = hit;
            }

            if (closest.HasValue)
            {
                var hit = closest.Value;
                if (IsNearPlayer(hit.point) || hit.collider.GetComponentInParent<PlayerController>() != null)
                {
                    DetonateNearPlayer(hit.point, m_Player);
                    return;
                }

                SpawnImpact(hit.point, hit.normal);
                Destroy(gameObject);
                return;
            }

            transform.position += transform.forward * step;
        }

        void DetonateNearPlayer(Vector3 point, PlayerController player)
        {
            if (player != null && !player.Health.IsDead)
                player.Health.TakeDamage(m_Damage);
            SpawnImpact(point, -transform.forward);
            Destroy(gameObject);
        }

        bool IsNearPlayer(Vector3 point)
        {
            if (m_Player == null || m_Player.Health.IsDead) return false;
            var aim = m_Player.AimPoint;
            var chest = m_Player.transform.position + Vector3.up * 1.0f;
            return Vector3.Distance(point, aim) <= kProximityHitRadius
                || Vector3.Distance(point, chest) <= kProximityHitRadius;
        }

        bool TryWorldBlock(float step, float aimDist, out RaycastHit block)
        {
            block = default;
            var hits = Physics.SphereCastAll(transform.position, radius, transform.forward, Mathf.Min(step, aimDist), ~0, QueryTriggerInteraction.Ignore);
            RaycastHit? closest = null;
            foreach (var hit in hits)
            {
                if (hit.collider.GetComponentInParent<EnemyAI>() != null) continue;
                if (hit.collider.GetComponentInParent<PlayerController>() != null) continue;
                if (closest == null || hit.distance < closest.Value.distance) closest = hit;
            }
            if (!closest.HasValue) return false;
            block = closest.Value;
            return block.distance < aimDist - 0.15f;
        }

        bool IsAdjacentCover(Vector3 point)
        {
            if (m_Player == null) return false;
            return Vector3.Distance(point, m_Player.transform.position) < 2.8f;
        }

        void AttachVisual(GameObject visualPrefab)
        {
            if (visualPrefab == null) return;
            var visual = Instantiate(visualPrefab, transform);
            visual.transform.localPosition = Vector3.zero;
            visual.transform.localRotation = Quaternion.identity;
            var parentScale = transform.lossyScale;
            visual.transform.localScale = new Vector3(
                1f / Mathf.Max(0.0001f, parentScale.x),
                1f / Mathf.Max(0.0001f, parentScale.y),
                1f / Mathf.Max(0.0001f, parentScale.z));
        }

        void SpawnImpact(Vector3 point, Vector3 normal)
        {
            // Prefer the bullet's own impact. Do not fall back to FX_Handgun*_Impact (tinted overlays).
            if (impactEffectPrefab != null)
            {
                var rot = normal.sqrMagnitude > 0.001f
                    ? Quaternion.LookRotation(normal)
                    : Quaternion.identity;
                var fx = Instantiate(impactEffectPrefab, point + normal.normalized * 0.02f, rot);
                GraphicsQuality.PrepareImpactFx(fx);
                Destroy(fx, 3f);
            }

            // Impact VFX prefabs are silent — always play a hit boom at the strike point.
            ShotAudio.PlayBulletHit(point, 0.72f);
        }
    }
}
