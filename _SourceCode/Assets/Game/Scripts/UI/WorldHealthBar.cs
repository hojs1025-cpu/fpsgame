using UnityEngine;

namespace FPSGame
{
    /// <summary>
    /// Legacy world-space health billboard. Disabled for all enemies — boss HP uses the HUD bar.
    /// Kept so existing prefab references do not break.
    /// </summary>
    public class WorldHealthBar : MonoBehaviour
    {
        public Health health;
        public Vector3 offset = new Vector3(0f, 2.2f, 0f);
        public Vector2 size = new Vector2(0.9f, 0.1f);
        public Material barMaterial;

        void Awake()
        {
            enabled = false;
        }

        void Start()
        {
            enabled = false;
        }
    }
}
