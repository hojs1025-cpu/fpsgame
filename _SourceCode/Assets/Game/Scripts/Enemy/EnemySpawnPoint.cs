using UnityEngine;

namespace FPSGame
{
    /// <summary>
    /// Marks a location where enemies can be generated. Move, duplicate (Ctrl+D) or delete these freely in the
    /// Scene view; the spawner picks up every enabled EnemySpawnPoint automatically.
    /// </summary>
    public class EnemySpawnPoint : MonoBehaviour
    {
        [Tooltip("Higher = chosen more often.")]
        public float weight = 1f;
        public Color gizmoColor = new Color(1f, 0.15f, 0.15f, 1f);

        public float LastUsedTime { get; set; } = -999f;

        void OnDrawGizmos()
        {
            var pos = transform.position;
            Gizmos.color = new Color(gizmoColor.r, gizmoColor.g, gizmoColor.b, 0.25f);
            Gizmos.DrawCube(pos + Vector3.up * 0.9f, new Vector3(0.7f, 1.8f, 0.7f));
            Gizmos.color = gizmoColor;
            Gizmos.DrawWireCube(pos + Vector3.up * 0.9f, new Vector3(0.7f, 1.8f, 0.7f));
            Gizmos.DrawLine(pos + Vector3.up * 1.8f, pos + Vector3.up * 4f);
            Gizmos.DrawSphere(pos + Vector3.up * 4f, 0.25f);
            Gizmos.DrawLine(pos + Vector3.up * 0.9f, pos + Vector3.up * 0.9f + transform.forward * 1.2f);

#if UNITY_EDITOR
            var style = new GUIStyle(UnityEditor.EditorStyles.boldLabel) { normal = { textColor = gizmoColor }, fontSize = 13 };
            UnityEditor.Handles.Label(pos + Vector3.up * 4.6f, $"ENEMY SPAWN\n{name}", style);
#endif
        }
    }
}
