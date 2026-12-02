using UnityEngine;

namespace FPSGame
{
    /// <summary>
    /// Keeps the cover crate, combat camera and player tied to the scene object named "User-Position".
    /// Move / rotate User-Position in the Scene view and the whole player setup follows.
    /// The camera ignores the player's hide/peek offset so cover pose never wobbles the view.
    /// </summary>
    [ExecuteAlways]
    public class UserPositionRig : MonoBehaviour
    {
        public Transform cover;
        public PlayerController player;
        public CombatCamera combatCamera;

        [Tooltip("Local offset of the cover relative to User-Position when first linked.")]
        public Vector3 coverLocalPosition;
        public Quaternion coverLocalRotation = Quaternion.identity;

        Transform m_Anchor;

        void OnEnable() => Resolve();
        void Start() => Resolve();

        void Resolve()
        {
            m_Anchor = transform;
            if (player == null) player = FindAnyObjectByType<PlayerController>();
            if (combatCamera == null) combatCamera = FindAnyObjectByType<CombatCamera>();
            if (cover == null)
            {
                var go = GameObject.Find("CoverObject (player hides here)");
                if (go != null) cover = go.transform;
            }

            if (player != null) player.coverAnchor = m_Anchor;

            if (cover != null && cover.parent != m_Anchor)
            {
                // Preserve current world pose as a local offset under User-Position.
                coverLocalPosition = Quaternion.Inverse(m_Anchor.rotation) * (cover.position - m_Anchor.position);
                coverLocalRotation = Quaternion.Inverse(m_Anchor.rotation) * cover.rotation;
                cover.SetParent(m_Anchor, true);
                coverLocalPosition = cover.localPosition;
                coverLocalRotation = cover.localRotation;
            }
        }

        void LateUpdate()
        {
            if (m_Anchor == null) return;

            if (cover != null && cover.parent == m_Anchor)
            {
                // Keep cover as a child; nothing else to do.
            }
            else if (cover != null)
            {
                cover.SetPositionAndRotation(
                    m_Anchor.position + m_Anchor.rotation * coverLocalPosition,
                    m_Anchor.rotation * coverLocalRotation);
            }

            if (player != null)
            {
                if (!Application.isPlaying)
                {
                    // In edit mode, snap the player root onto the anchor so the Scene view preview matches.
                    player.transform.SetPositionAndRotation(m_Anchor.position, m_Anchor.rotation);
                }
                // Keep the weapon/camera hierarchy under the player, which follows coverAnchor in play mode.
                if (player.coverAnchor != m_Anchor) player.coverAnchor = m_Anchor;
            }

            if (combatCamera != null)
                combatCamera.FollowAnchor(m_Anchor);
        }

        public void Bind(Transform coverTransform, PlayerController playerController, CombatCamera camera)
        {
            cover = coverTransform;
            player = playerController;
            combatCamera = camera;
            Resolve();
        }
    }
}
