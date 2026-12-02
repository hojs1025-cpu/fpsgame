using UnityEditor;
using UnityEngine;

namespace FPSGame.EditorTools
{
    /// <summary>
    /// Editor UI to randomly redistribute enemy spawn points around the player.
    /// Open with FPSGame → Randomize Enemy Spawn Points…
    /// </summary>
    public class SpawnPointsWindow : EditorWindow
    {
        int m_Count = 8;
        float m_MinDistance = 12f;
        float m_MaxDistance = 45f;

        [MenuItem("FPSGame/Randomize Enemy Spawn Points…", priority = 45)]
        public static void Open()
        {
            var window = GetWindow<SpawnPointsWindow>("Spawn Points");
            window.minSize = new Vector2(320, 180);
            window.Show();
        }

        void OnGUI()
        {
            GUILayout.Label("Enemy Spawn Points", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "Deletes the current enemy spawn markers and places new ones at random, " +
                "spread out on the navmesh around User-Position. Boss spawn is left alone.",
                MessageType.Info);

            m_Count = EditorGUILayout.IntSlider("Count", m_Count, 4, 12);
            m_MinDistance = EditorGUILayout.Slider("Min distance", m_MinDistance, 6f, 30f);
            m_MaxDistance = EditorGUILayout.Slider("Max distance", m_MaxDistance, 20f, 60f);
            if (m_MaxDistance < m_MinDistance + 5f) m_MaxDistance = m_MinDistance + 5f;

            GUILayout.Space(12);
            var previous = GUI.backgroundColor;
            GUI.backgroundColor = new Color(0.35f, 0.85f, 0.55f);
            if (GUILayout.Button("Randomize Spawn Points", GUILayout.Height(40)))
            {
                if (EditorUtility.DisplayDialog(
                        "Randomize Spawn Points",
                        $"Replace all enemy spawn points with {m_Count} new random ones?",
                        "Randomize", "Cancel"))
                {
                    int created = FPSGameSetup.RandomizeEnemySpawnPoints(m_Count, m_MinDistance, m_MaxDistance);
                    ShowNotification(new GUIContent(created > 0 ? $"Created {created} spawn points" : "Failed — see Console"));
                }
            }
            GUI.backgroundColor = previous;
        }
    }
}
