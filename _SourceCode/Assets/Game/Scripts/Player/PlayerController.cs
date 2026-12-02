using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace FPSGame
{
    public enum PlayerState
    {
        Idle,   // hidden behind cover, cannot shoot, cannot be hit
        Shoot,  // peeking out of cover, can shoot, can be hit
        Move    // reserved, not used yet
    }

    /// <summary>
    /// Cover-shooter player. The view comes from the fixed <see cref="CombatCamera"/>; the mouse moves a free crosshair.
    /// Clicking (or holding Right Mouse) switches Idle → Shoot and the player pops out of cover;
    /// after "returnToIdleDelay" seconds without input the player hides again.
    /// </summary>
    [RequireComponent(typeof(Health))]
    public class PlayerController : MonoBehaviour
    {
        public static PlayerController Instance { get; private set; }

        [Header("Cover")]
        [Tooltip("Where the player takes cover. Defaults to the 'User-Position' object in the scene.")]
        public Transform coverAnchor;
        [Tooltip("Hidden pose, local to the cover anchor. Y is eye height. Move X/Z to hide beside an object.")]
        public Vector3 hiddenEyeOffset = new Vector3(0f, 0.85f, 0f);
        [Tooltip("Peek pose, local to the cover anchor. Y is eye height.")]
        public Vector3 peekEyeOffset = new Vector3(0f, 1.65f, 0f);

        [Header("References")]
        [Tooltip("Follows the player's head (hide/peek). Enemies aim at it.")]
        public Transform cameraPivot;
        public Camera playerCamera;
        public PlayerWeapon weapon;
        [Header("Effects")]
        [SerializeField] private GameObject _deathEffectPrefab;
        [SerializeField] private float _deathEffectLifetime = 2f;

        public PlayerState State{ get; private set; } = PlayerState.Idle;
        public bool IsExposed => State == PlayerState.Shoot && m_PoseBlend > 0.6f;
        public Health Health { get; private set; }

        /// <summary>Raised when the player goes into hiding (Idle) or comes out to shoot.</summary>
        public static event Action<PlayerController, PlayerState> StateChanged;
        public float StateChangedTime { get; private set; }
        public float TimeInState => Time.time - StateChangedTime;

        /// <summary>The point enemies aim at (upper chest).</summary>
        public Vector3 AimPoint => (cameraPivot != null ? cameraPivot.position : transform.position + Vector3.up * 1.6f) + Vector3.down * 0.25f;

        /// <summary>Where the head will be when peeking; enemies use it to judge line of sight.</summary>
        public Vector3 PeekEyePoint => AnchorPoint(peekEyeOffset);

        CapsuleCollider m_Hitbox;
        float m_PoseBlend;
        float m_LastCombatInputTime = -999f;
        bool m_IgnoreClickUntilRelease;
        bool m_InputEnabled = true;

        void Awake()
        {
            Instance = this;
            Health = GetComponent<Health>();
            m_Hitbox = GetComponent<CapsuleCollider>();
            if (playerCamera == null) playerCamera = GetComponentInChildren<Camera>();
            if (weapon == null) weapon = GetComponentInChildren<PlayerWeapon>();
            if (coverAnchor == null)
            {
                var anchor = GameObject.Find("User-Position");
                coverAnchor = anchor != null ? anchor.transform : transform;
            }

            Health.SetMax(GameConfig.Current.player.maxHealth);
            Health.CanTakeDamage = () => IsExposed;
            Health.Died += OnDied;
        }

        void OnDied(Health health)
        {
            m_InputEnabled = false;
            if (weapon != null) weapon.TriggerHeld = false;
        }

        void OnDestroy()
        {
            if (Health != null) Health.Died -= OnDied;
            if (Instance == this) Instance = null;
        }

        void Start()
        {
            ApplyPose(true);
            SetCursorCaptured(true);
        }

        public void SetInputEnabled(bool enabled) => m_InputEnabled = enabled;

        public void SetCursorCaptured(bool captured) => CaptureCursor(captured);

        void Update()
        {
            var mouse = Mouse.current;
            var keyboard = Keyboard.current;

            // Hold still while the auto mission card is on screen.
            if (GameManager.Instance != null && GameManager.Instance.IsMissionBriefing)
            {
                if (weapon != null)
                {
                    weapon.TriggerHeld = false;
                    weapon.Lowered = true;
                }
                ApplyPose(false);
                return;
            }

            // ESC is handled by GameManager (return to Main Menu).
            if (m_InputEnabled && mouse != null && mouse.leftButton.wasPressedThisFrame && Cursor.visible)
            {
                CaptureCursor(true);
                m_IgnoreClickUntilRelease = true;
            }
            if (mouse != null && !mouse.leftButton.isPressed) m_IgnoreClickUntilRelease = false;

            bool active = m_InputEnabled && mouse != null && !Cursor.visible;
            bool fireHeld = active && mouse.leftButton.isPressed && !m_IgnoreClickUntilRelease;
            bool peekHeld = active && mouse.rightButton.isPressed;

            if (fireHeld || peekHeld) m_LastCombatInputTime = Time.time;
            bool inCombat = Time.time - m_LastCombatInputTime < GameConfig.Current.player.returnToIdleDelay;
            SetState(active && inCombat ? PlayerState.Shoot : PlayerState.Idle);

            if (weapon != null)
            {
                if (mouse != null) weapon.AimScreenPosition = mouse.position.ReadValue();
                weapon.TriggerHeld = fireHeld && IsExposed;
                weapon.Lowered = State == PlayerState.Idle;
            }

            ApplyPose(false);
        }

        public void SetState(PlayerState state)
        {
            if (state == PlayerState.Move) return; // movement is not part of the game yet
            if (state == State) return;
            State = state;
            StateChangedTime = Time.time;
            StateChanged?.Invoke(this, state);
        }

        void ApplyPose(bool instant)
        {
            float target = State == PlayerState.Shoot ? 1f : 0f;
            float speed = GameConfig.Current.player.poseChangeSpeed;
            m_PoseBlend = instant ? target : Mathf.MoveTowards(m_PoseBlend, target, speed * Time.deltaTime);

            float smooth = Mathf.SmoothStep(0f, 1f, m_PoseBlend);
            var eyeOffset = Vector3.Lerp(hiddenEyeOffset, peekEyeOffset, smooth);

            var anchor = coverAnchor != null ? coverAnchor : transform;
            transform.SetPositionAndRotation(AnchorPoint(new Vector3(eyeOffset.x, 0f, eyeOffset.z)), anchor.rotation);

            if (cameraPivot != null) cameraPivot.localPosition = new Vector3(0f, eyeOffset.y, 0f);

            if (m_Hitbox != null)
            {
                m_Hitbox.height = eyeOffset.y + 0.15f;
                m_Hitbox.center = new Vector3(0f, m_Hitbox.height * 0.5f, 0f);
            }
        }

        Vector3 AnchorPoint(Vector3 localOffset)
        {
            var anchor = coverAnchor != null ? coverAnchor : transform;
            return anchor.position + anchor.rotation * localOffset;
        }

        /// <summary>The OS cursor is hidden and kept in the window; the HUD draws a crosshair at the mouse position.</summary>
        static void CaptureCursor(bool captured)
        {
            Cursor.lockState = captured ? CursorLockMode.Confined : CursorLockMode.None;
            Cursor.visible = !captured;
        }

        void OnDrawGizmos()
        {
            var anchor = coverAnchor != null ? coverAnchor : transform;
            var hidden = anchor.position + anchor.rotation * hiddenEyeOffset;
            var peek = anchor.position + anchor.rotation * peekEyeOffset;
            Gizmos.color = new Color(0.2f, 0.6f, 1f);
            Gizmos.DrawWireSphere(hidden, 0.15f);
            Gizmos.color = new Color(1f, 0.3f, 0.2f);
            Gizmos.DrawWireSphere(peek, 0.15f);
            Gizmos.color = Color.white;
            Gizmos.DrawLine(hidden, peek);
        }
    }
}
