using UnityEditor;
using UnityEngine;

namespace FPSGame.EditorTools
{
    [CustomEditor(typeof(EnemySpawner))]
    public class EnemySpawnerEditor : Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();
            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField("Battlefield fires", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                $"{BattlefieldFires.Catalog.Length} DemoURP types · {BattlefieldFires.CountInActiveScene()} currently placed",
                MessageType.None);
            if (GUILayout.Button("Scatter / Randomize Fire Effects", GUILayout.Height(32)))
                BattlefieldFires.ScatterInActiveScene();
            using (new EditorGUI.DisabledScope(BattlefieldFires.CountInActiveScene() <= 0))
            {
                if (GUILayout.Button("Snap All Fires To Ground", GUILayout.Height(28)))
                    BattlefieldFires.SnapAllToGround();
            }
            if (GUILayout.Button("Randomize Enemy Spawn Points…", GUILayout.Height(32)))
                SpawnPointsWindow.Open();
            if (GUILayout.Button("Generate Random Zone…", GUILayout.Height(32)))
                ModularZoneWindow.Open();
        }
    }
}
