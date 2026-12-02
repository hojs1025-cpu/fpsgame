using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace FPSGame
{
    /// <summary>Keeps robots from stacking on each other or sinking into walls, crates, and drums.</summary>
    public static class RobotClearance
    {
        static readonly Collider[] s_Hits = new Collider[32];
        static readonly NavMeshPath s_Path = new NavMeshPath();

        public static Vector3 Resolve(Vector3 position, float radius, float height, Transform self, IList<Transform> peers = null, int agentTypeId = 0)
        {
            position = ResolvePeers(position, radius, self, peers);
            position = ResolveWorld(position, radius, height, self);

            var filter = BossFilter(agentTypeId);
            if (NavMesh.SamplePosition(position, out var hit, Mathf.Max(1.5f, radius * 1.25f), filter))
                position = hit.position;
            return position;
        }

        public static NavMeshQueryFilter BossFilter(int agentTypeId = -1)
        {
            if (agentTypeId < 0) agentTypeId = EnemyNavMesh.BossAgentTypeId;
            return new NavMeshQueryFilter
            {
                agentTypeID = agentTypeId,
                areaMask = NavMesh.AllAreas
            };
        }

        /// <summary>
        /// Search around <paramref name="from"/> for a walkable spot that fits a wide agent.
        /// Used when a mech is stuck off the NavMesh or overlapping non-walkable space.
        /// </summary>
        public static bool TryFindEscapePosition(
            Vector3 from,
            float agentRadius,
            int agentTypeId,
            out Vector3 escape,
            float agentHeight = 2.6f,
            Transform self = null)
        {
            var filter = BossFilter(agentTypeId);
            float minEdge = Mathf.Clamp(agentRadius * 0.35f, 0.45f, 1.0f);

            if (IsGoodSpot(from, filter, minEdge, agentRadius, agentHeight, self, out escape))
                return true;

            // Expanding rings — prefer the nearest clear cell around the stuck body.
            float[] rings = { 1f, 2f, 3.5f, 5.5f, 8f, 12f };
            for (int r = 0; r < rings.Length; r++)
            {
                float ring = rings[r];
                int steps = 8 + r * 4;
                for (int i = 0; i < steps; i++)
                {
                    float ang = (i / (float)steps) * Mathf.PI * 2f + r * 0.35f;
                    var probe = from + new Vector3(Mathf.Cos(ang) * ring, 0f, Mathf.Sin(ang) * ring);
                    if (IsGoodSpot(probe, filter, minEdge, agentRadius, agentHeight, self, out escape))
                        return true;
                }
            }

            // Last resort: any nearby sample on this agent mesh that is collider-clear.
            if (NavMesh.SamplePosition(from, out var hit, 12f, filter)
                && !HasBlockingCollision(hit.position, agentRadius, agentHeight, self))
            {
                escape = hit.position;
                return true;
            }

            escape = from;
            return false;
        }

        static bool IsGoodSpot(
            Vector3 probe,
            NavMeshQueryFilter filter,
            float minEdge,
            float agentRadius,
            float agentHeight,
            Transform self,
            out Vector3 spot)
        {
            spot = probe;
            if (!NavMesh.SamplePosition(probe, out var hit, 1.75f, filter)) return false;
            spot = hit.position;
            if (NavMesh.FindClosestEdge(spot, out var edge, filter) && edge.distance < minEdge)
                return false;
            if (HasBlockingCollision(spot, agentRadius, agentHeight, self))
                return false;
            return true;
        }

        /// <summary>
        /// True when a capsule at <paramref name="position"/> overlaps blocking props or other living robots.
        /// </summary>
        public static bool HasBlockingCollision(Vector3 position, float radius, float height, Transform self)
        {
            float r = Mathf.Max(0.2f, radius * 0.9f);
            float h = Mathf.Max(r * 2f + 0.1f, height);
            var bottom = position + Vector3.up * (r + 0.05f);
            var top = position + Vector3.up * Mathf.Max(r + 0.15f, h - r);
            int count = Physics.OverlapCapsuleNonAlloc(bottom, top, r, s_Hits, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                var col = s_Hits[i];
                if (col == null) continue;
                if (self != null && (col.transform == self || col.transform.IsChildOf(self))) continue;
                if (col.GetComponentInParent<PlayerController>() != null) continue;

                var enemy = col.GetComponentInParent<EnemyAI>();
                if (enemy != null)
                {
                    if (self != null && enemy.transform == self) continue;
                    if (enemy.State != EnemyAI.AIState.Dead) return true;
                    continue;
                }

                if (EnemyNavMesh.IsBlockingProp(col)) return true;
            }
            return false;
        }

        /// <summary>
        /// Snap a desired move target onto the agent mesh, inset from borders, clear of colliders,
        /// and reachable by a complete path. Rejects targets that would cause edge trembling or prop clips.
        /// </summary>
        public static bool TryValidateDestination(
            Vector3 from,
            Vector3 desired,
            float agentRadius,
            int agentTypeId,
            out Vector3 destination,
            float sampleRadius = 4f,
            float agentHeight = 2.6f,
            Transform self = null)
        {
            destination = desired;
            var filter = new NavMeshQueryFilter
            {
                agentTypeID = agentTypeId,
                areaMask = NavMesh.AllAreas
            };
            float minEdge = Mathf.Clamp(agentRadius * 0.4f, 0.4f, 1.15f);
            float height = Mathf.Max(1.5f, agentHeight);

            if (!TryAcceptDestination(from, desired, filter, minEdge, sampleRadius, agentRadius, height, self, out destination))
            {
                if (!TryFindEscapePosition(desired, agentRadius, agentTypeId, out destination, height, self))
                    return false;
                if (!IsDestinationUsable(from, destination, filter, agentRadius, height, self))
                    return false;
            }

            return true;
        }

        static bool TryAcceptDestination(
            Vector3 from,
            Vector3 desired,
            NavMeshQueryFilter filter,
            float minEdge,
            float sampleRadius,
            float agentRadius,
            float agentHeight,
            Transform self,
            out Vector3 destination)
        {
            destination = desired;
            if (!TrySnapInset(desired, filter, minEdge, sampleRadius, out destination))
                return false;

            // Separate from props, then require the corrected cell still be clear and on-mesh.
            destination = ResolveWorld(destination, agentRadius, agentHeight, self);
            if (!NavMesh.SamplePosition(destination, out var hit, sampleRadius, filter))
                return false;
            destination = hit.position;

            if (NavMesh.FindClosestEdge(destination, out var edge, filter) && edge.distance < minEdge * 0.75f)
                return false;
            if (HasBlockingCollision(destination, agentRadius, agentHeight, self))
                return false;
            if (!IsDestinationUsable(from, destination, filter, agentRadius, agentHeight, self))
                return false;
            return true;
        }

        static bool IsDestinationUsable(
            Vector3 from,
            Vector3 destination,
            NavMeshQueryFilter filter,
            float agentRadius,
            float agentHeight,
            Transform self)
        {
            if (HasBlockingCollision(destination, agentRadius, agentHeight, self))
                return false;
            if (!NavMesh.CalculatePath(from, destination, filter, s_Path)
                || s_Path.status != NavMeshPathStatus.PathComplete)
                return false;
            return true;
        }

        static bool TrySnapInset(
            Vector3 desired,
            NavMeshQueryFilter filter,
            float minEdge,
            float sampleRadius,
            out Vector3 snapped)
        {
            snapped = desired;
            if (!NavMesh.SamplePosition(desired, out var hit, sampleRadius, filter))
                return false;

            snapped = hit.position;
            if (!NavMesh.FindClosestEdge(snapped, out var edge, filter))
                return true;

            if (edge.distance >= minEdge)
                return true;

            // Push inward from the border, then re-sample.
            var push = edge.normal;
            push.y = 0f;
            if (push.sqrMagnitude < 0.0001f)
                return false;

            var inset = snapped + push.normalized * (minEdge - edge.distance + 0.15f);
            if (!NavMesh.SamplePosition(inset, out hit, sampleRadius, filter))
                return false;
            snapped = hit.position;
            if (NavMesh.FindClosestEdge(snapped, out edge, filter) && edge.distance < minEdge * 0.75f)
                return false;
            return true;
        }

        public static Vector3 ResolvePeers(Vector3 position, float radius, Transform self, IList<Transform> peers)
        {
            if (peers == null || peers.Count == 0) return position;
            float min = radius * 2.25f;
            float minSqr = min * min;
            for (int pass = 0; pass < 4; pass++)
            {
                Vector3 push = Vector3.zero;
                for (int i = 0; i < peers.Count; i++)
                {
                    var other = peers[i];
                    if (other == null || other == self) continue;
                    var delta = position - other.position;
                    delta.y = 0f;
                    float sqr = delta.sqrMagnitude;
                    if (sqr >= minSqr) continue;
                    if (sqr < 0.0001f) delta = new Vector3((i & 1) == 0 ? 1f : -1f, 0f, (i & 2) == 0 ? 1f : -1f);
                    float dist = Mathf.Sqrt(Mathf.Max(sqr, 0.0001f));
                    push += delta / dist * (min - dist);
                }
                if (push.sqrMagnitude < 0.0001f) break;
                position += Vector3.ClampMagnitude(push, radius * 1.1f);
            }
            return position;
        }

        public static Vector3 ResolveWorld(Vector3 position, float radius, float height, Transform self)
        {
            for (int pass = 0; pass < 5; pass++)
            {
                var bottom = position + Vector3.up * (radius + 0.05f);
                var top = position + Vector3.up * Mathf.Max(radius + 0.15f, height - radius);
                int count = Physics.OverlapCapsuleNonAlloc(bottom, top, radius * 0.95f, s_Hits, ~0, QueryTriggerInteraction.Ignore);
                Vector3 push = Vector3.zero;
                for (int i = 0; i < count; i++)
                {
                    var col = s_Hits[i];
                    if (col == null) continue;
                    if (self != null && (col.transform == self || col.transform.IsChildOf(self))) continue;
                    if (col.GetComponentInParent<PlayerController>() != null) continue;

                    var enemy = col.GetComponentInParent<EnemyAI>();
                    if (enemy != null && enemy.State != EnemyAI.AIState.Dead) continue;
                    if (enemy == null && !EnemyNavMesh.IsBlockingProp(col)) continue;

                    var probe = position + Vector3.up * 0.95f;
                    var closest = col.ClosestPoint(probe);
                    var delta = probe - closest;
                    delta.y = 0f;
                    float gap = radius + 0.15f;
                    if (delta.sqrMagnitude < 0.0001f)
                    {
                        delta = position - col.bounds.center;
                        delta.y = 0f;
                    }
                    if (delta.sqrMagnitude < 0.0001f) delta = Vector3.forward;
                    float dist = delta.magnitude;
                    if (dist < gap)
                        push += delta / dist * (gap - dist);
                }
                if (push.sqrMagnitude < 0.0001f) break;
                position += Vector3.ClampMagnitude(push, radius * 1.25f);
            }
            return position;
        }
    }
}
