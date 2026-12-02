using UnityEngine;

namespace FPSGame
{
    /// <summary>
    /// Where the boss appears once normal spawning stops. Keep it somewhere the player's camera cannot see,
    /// so the boss walks into view. Move it freely in the Scene view; the spawner uses the first enabled one.
    /// </summary>
    public class BossSpawnPoint : MonoBehaviour
    {
        public Color gizmoColor = new Color(0.75f, 0.2f, 1f, 1f);

        void OnDrawGizmos()
        {
            var pos = transform.position;
            var size = new Vector3(0.7f, 1.8f, 0.7f);
            Gizmos.color = new Color(gizmoColor.r, gizmoColor.g, gizmoColor.b, 0.25f);
            Gizmos.DrawCube(pos + Vector3.up * size.y * 0.5f, size);
            Gizmos.color = gizmoColor;
            Gizmos.DrawWireCube(pos + Vector3.up * size.y * 0.5f, size);
            Gizmos.DrawLine(pos + Vector3.up * size.y, pos + Vector3.up * 6f);
            Gizmos.DrawSphere(pos + Vector3.up * 6f, 0.4f);
            Gizmos.DrawLine(pos + Vector3.up * 0.9f, pos + Vector3.up * 0.9f + transform.forward * 2f);

#if UNITY_EDITOR
            var style = new GUIStyle(UnityEditor.EditorStyles.boldLabel) { normal = { textColor = gizmoColor }, fontSize = 15 };
            UnityEditor.Handles.Label(pos + Vector3.up * 6.8f, $"BOSS SPAWN\n{name}", style);
#endif
        }
    }
}
