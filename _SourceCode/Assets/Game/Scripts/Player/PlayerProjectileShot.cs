using System.Reflection;
using UnityEngine;

namespace FPSGame
{
    /// <summary>
    /// Applies player damage when a flying weapon visual (Knife Plasma, etc.) reaches an enemy.
    /// Hitscan only predicts the target; death waits for this projectile impact.
    /// </summary>
    public class PlayerProjectileShot : MonoBehaviour
    {
        const float kProximityHitRadius = 0.9f;

        EnemyAI m_Target;
        GameObject m_ImpactFx;
        bool m_Spent;
        bool m_UseSweep;
        Vector3 m_PrevPos;

        public void Arm(EnemyAI predictedTarget, GameObject impactFx)
        {
            m_Target = predictedTarget;
            m_ImpactFx = impactFx;
            m_PrevPos = transform.position;
            m_UseSweep = GetComponentInChildren<Collider>() == null && !HasComponentNamed("Laser");

            // Strip enemy-side damage relays so player plasma cannot hurt the player via EnemyHovlShot.
            foreach (var relay in GetComponentsInChildren<EnemyHovlShot>(true))
                Destroy(relay);

            if (HasComponentNamed("Laser"))
            {
                // Beam already fired in OnEnable — apply predicted hit immediately for lasers only.
                if (m_Target != null)
                    ApplyHit(m_Target, m_Target.transform.position);
                return;
            }
        }

        public void SetFlightSpeed(float speed)
        {
            foreach (var behaviour in GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (behaviour == null || behaviour.GetType().Name != "RaycastProjectile") continue;
                var field = behaviour.GetType().GetField("speed",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                if (field != null && field.FieldType == typeof(float))
                    field.SetValue(behaviour, speed);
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

        void LateUpdate()
        {
            if (m_Spent) return;

            if (m_Target != null && m_Target.State == EnemyAI.AIState.Dead)
                m_Target = null;

            var delta = transform.position - m_PrevPos;
            float dist = delta.magnitude;
            if (dist > 1e-5f)
            {
                var ray = new Ray(m_PrevPos, delta.normalized);

                if (m_Target != null && !m_Target.isFlying)
                {
                    // Ground / boss / scheduled mechs: proximity so large hitboxes still register at high speed.
                    if (SegmentHitsEnemy(m_Target, m_PrevPos, transform.position, out var hitPoint))
                    {
                        ApplyHit(m_Target, hitPoint);
                        return;
                    }
                }

                // Exact physics hit only. Flying drones die only if the ray hits P_Military_Drone_Basic.
                if (Physics.Raycast(ray, out var hit, dist + 0.05f, ~0, QueryTriggerInteraction.Ignore))
                {
                    var enemy = hit.collider.GetComponentInParent<EnemyAI>();
                    if (enemy != null)
                    {
                        if (enemy.isFlying && !IsDroneMainBodyCollider(hit.collider))
                        {
                            // Hit some other drone part / leftover collider — ignore for kill.
                        }
                        else
                        {
                            ApplyHit(enemy, hit.point);
                            return;
                        }
                    }
                    else if (m_UseSweep)
                    {
                        DetonateVisual(hit.point);
                        return;
                    }
                }
            }

            m_PrevPos = transform.position;
        }

        static bool SegmentHitsEnemy(EnemyAI target, Vector3 a, Vector3 b, out Vector3 hitPoint)
        {
            hitPoint = b;
            if (target == null) return false;

            float proximity = ResolveProximity(target);
            // Prefer real collider volume — scheduled mechs are much wider than the old 0.9m eye probe.
            var cols = target.GetComponentsInChildren<Collider>();
            bool anyCol = false;
            float best = float.MaxValue;
            Vector3 bestPoint = b;
            for (int i = 0; i < cols.Length; i++)
            {
                var col = cols[i];
                if (col == null || !col.enabled || col.isTrigger) continue;
                anyCol = true;
                // Sample the segment so fast bullets can't tunnel through wide chassis.
                const int samples = 4;
                for (int s = 0; s <= samples; s++)
                {
                    var p = Vector3.Lerp(a, b, s / (float)samples);
                    var closest = col.ClosestPoint(p);
                    float d = Vector3.Distance(p, closest);
                    if (d < best)
                    {
                        best = d;
                        bestPoint = closest;
                    }
                }
            }
            if (anyCol && best <= Mathf.Max(0.35f, proximity * 0.35f))
            {
                hitPoint = bestPoint;
                return true;
            }

            float aimHeight = target.eyeHeight > 0.05f ? target.eyeHeight : 1.2f;
            var aim = target.transform.position + Vector3.up * aimHeight;
            if (anyCol)
            {
                var main = target.GetComponent<Collider>();
                if (main != null) aim = main.bounds.center;
            }
            if (DistancePointToSegment(aim, a, b) <= proximity)
            {
                hitPoint = aim;
                return true;
            }
            return false;
        }

        static float ResolveProximity(EnemyAI target)
        {
            // Wide scheduled combat robots need the same generous register radius as bosses.
            if (!target.isBoss && !target.isRoundScheduled) return kProximityHitRadius;

            float fromCol = 0f;
            foreach (var col in target.GetComponentsInChildren<Collider>())
            {
                if (col == null || !col.enabled || col.isTrigger) continue;
                fromCol = Mathf.Max(fromCol, col.bounds.extents.magnitude * 0.85f);
            }
            if (fromCol > 0.01f) return Mathf.Max(2.5f, fromCol);
            return Mathf.Max(2.5f, target.eyeHeight + 1f);
        }

        static float DistancePointToSegment(Vector3 point, Vector3 a, Vector3 b)
        {
            var ab = b - a;
            float lenSq = ab.sqrMagnitude;
            if (lenSq < 1e-8f) return Vector3.Distance(point, a);
            float t = Mathf.Clamp01(Vector3.Dot(point - a, ab) / lenSq);
            return Vector3.Distance(point, a + ab * t);
        }

        void OnCollisionEnter(Collision collision)
        {
            if (m_Spent || collision == null) return;
            var enemy = collision.collider.GetComponentInParent<EnemyAI>();
            if (enemy != null)
            {
                if (enemy.isFlying && !IsDroneMainBodyCollider(collision.collider))
                    return;
                ApplyHit(enemy, collision.GetContact(0).point);
            }
            else DetonateVisual(transform.position);
        }

        void OnTriggerEnter(Collider other)
        {
            if (m_Spent || other == null) return;
            if (other.GetComponentInParent<PlayerController>() != null) return;
            var enemy = other.GetComponentInParent<EnemyAI>();
            if (enemy == null) return;
            if (enemy.isFlying)
            {
                // Drones only die from a precise hit on P_Military_Drone_Basic.
                return;
            }
            ApplyHit(enemy, other.ClosestPoint(transform.position));
        }

        /// <summary>
        /// Drone kill volume is the collider on/under <c>P_Military_Drone_Basic</c> only.
        /// </summary>
        public static bool IsDroneMainBodyCollider(Collider col)
        {
            if (col == null) return false;
            var t = col.transform;
            while (t != null)
            {
                if (t.name == "P_Military_Drone_Basic" || t.name == "Military_Drone_Basic")
                    return true;
                if (t.GetComponent<EnemyAI>() != null)
                    return false;
                t = t.parent;
            }
            return false;
        }

        void ApplyHit(EnemyAI enemy, Vector3 point)
        {
            if (m_Spent || enemy == null) return;
            m_Spent = true;

            enemy.OnShotByPlayer();
            CombatCamera.ReportPlayerHit(enemy);

            if (m_ImpactFx != null)
            {
                var overlay = Instantiate(m_ImpactFx, point, Quaternion.identity);
                GraphicsQuality.PrepareImpactFx(overlay);
                Destroy(overlay, 1.5f);
            }

            TriggerKnifeExplosion(point);
            StopKnifeProjectile();
            Destroy(gameObject, 0.05f);
        }

        void DetonateVisual(Vector3 point)
        {
            if (m_Spent) return;
            m_Spent = true;
            TriggerKnifeExplosion(point);
            StopKnifeProjectile();
            Destroy(gameObject, 0.05f);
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
                if (onHit != null) onHit.Invoke(behaviour, null);
                else behaviour.enabled = false;
            }

            foreach (var ps in GetComponentsInChildren<ParticleSystem>(true))
            {
                if (ps != null) ps.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            }
        }
    }
}
