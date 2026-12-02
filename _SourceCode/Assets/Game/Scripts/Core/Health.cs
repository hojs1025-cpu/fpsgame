using System;
using UnityEngine;

namespace FPSGame
{
    public class Health : MonoBehaviour
    {
        [SerializeField] float maxHealth = 100f;

        public float Max => maxHealth;
        public float Current { get; private set; }
        public bool IsDead { get; private set; }
        public float Normalized => maxHealth > 0f ? Current / maxHealth : 0f;

        /// <summary>Return false to ignore incoming damage (e.g. player hidden behind cover).</summary>
        public Func<bool> CanTakeDamage;

        public event Action<Health> Changed;
        public event Action<Health, float> Damaged;
        public event Action<Health> Died;

        void Awake()
        {
            Current = maxHealth;
        }

        public void SetMax(float value, bool refill = true)
        {
            maxHealth = Mathf.Max(1f, value);
            if (refill) Current = maxHealth;
            Changed?.Invoke(this);
        }

        public bool TakeDamage(float amount) => TakeDamage(amount, ignoreCover: false);

        /// <param name="ignoreCover">
        /// When true, damage applies even if <see cref="CanTakeDamage"/> would block it
        /// (e.g. player crouched behind a crate hit by a self-destruct blast).
        /// </param>
        public bool TakeDamage(float amount, bool ignoreCover)
        {
            if (IsDead || amount <= 0f) return false;
            if (!ignoreCover && CanTakeDamage != null && !CanTakeDamage()) return false;

            Current = Mathf.Max(0f, Current - amount);
            Damaged?.Invoke(this, amount);
            Changed?.Invoke(this);

            if (Current <= 0f) Kill();
            return true;
        }

        public void Kill()
        {
            if (IsDead) return;
            Current = 0f;
            IsDead = true;
            Changed?.Invoke(this);
            Died?.Invoke(this);
        }
    }
}
