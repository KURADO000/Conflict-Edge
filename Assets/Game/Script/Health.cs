using System;
using UnityEngine;

/// <summary>
/// Stores one character's health and applies confirmed damage from HitReceiver.
/// UI and death behaviour can subscribe to the events without being owned here.
/// </summary>
[DisallowMultipleComponent]
public sealed class Health : MonoBehaviour
{
    [Header("Health")]
    [SerializeField, Min(1)] private int maxHealth = 100;

    private int currentHealth;
    private bool isDead;
    private bool isDeathPending;
    private bool pendingDeathHasLeftGround;
    private HitInfo pendingDeathHitInfo;
    private HitReceiver hitReceiver;

    /// <summary>Invoked with the new current and maximum health after a change.</summary>
    public event Action<int, int> HealthChanged;
    /// <summary>Invoked after damage is applied; includes the originating hit when available.</summary>
    public event Action<int, HitInfo> Damaged;
    /// <summary>Invoked after healing is applied.</summary>
    public event Action<int> Healed;
    /// <summary>Invoked once when health first reaches zero.</summary>
    public event Action<Health, HitInfo> Died;

    public int CurrentHealth => currentHealth;
    public int MaxHealth => maxHealth;
    public float NormalizedHealth => maxHealth > 0 ? (float)currentHealth / maxHealth : 0f;
    public bool IsDead => isDead;
    public bool IsDeathPending => isDeathPending;

    private void Awake()
    {
        maxHealth = Mathf.Max(1, maxHealth);
        currentHealth = maxHealth;
        hitReceiver = GetComponent<HitReceiver>();
    }

    private void OnEnable()
    {
        if (hitReceiver == null)
        {
            hitReceiver = GetComponent<HitReceiver>();
        }

        if (hitReceiver != null)
        {
            hitReceiver.HitReceived += HandleHitReceived;
        }
    }

    private void OnDisable()
    {
        if (hitReceiver != null)
        {
            hitReceiver.HitReceived -= HandleHitReceived;
        }
    }

    private void Update()
    {
        if (!isDeathPending)
        {
            return;
        }

        bool grounded = IsGrounded();
        if (!grounded)
        {
            pendingDeathHasLeftGround = true;
            return;
        }

        if (!pendingDeathHasLeftGround)
        {
            return;
        }

        CompletePendingDeath();
    }

    private bool IsGrounded()
    {
        JailerAI jailerAI = GetComponent<JailerAI>();
        if (jailerAI != null)
        {
            return jailerAI.IsGroundedNow;
        }

        ActionController actionController = GetComponent<ActionController>();
        return actionController != null && actionController.IsGrounded;
    }

    private bool ShouldWaitForLanding(HitInfo hitInfo)
    {
        bool hasGroundedDeathLifecycle = GetComponent<JailerAI>() != null ||
                                        GetComponent<ActionController>() != null;
        return hasGroundedDeathLifecycle && hitInfo != null &&
               ((!hitInfo.TargetWasGroundedAtHit) ||
                (hitInfo.CrowdControl != null &&
                 hitInfo.CrowdControl.type != CrowdControlType.Light));
    }

    private void CompletePendingDeath()
    {
        if (!isDeathPending || isDead)
        {
            return;
        }

        isDeathPending = false;
        pendingDeathHasLeftGround = false;
        isDead = true;
        Died?.Invoke(this, pendingDeathHitInfo);
        pendingDeathHitInfo = null;
    }

    /// <summary>Applies non-negative damage. Returns the amount actually removed.</summary>
    public int TakeDamage(int amount)
    {
        PlayerHitReaction playerHitReaction = GetComponentInParent<PlayerHitReaction>();
        if (playerHitReaction != null && playerHitReaction.IsInvulnerable)
        {
            return 0;
        }

        return ChangeHealth(-Mathf.Max(0, amount), null);
    }

    /// <summary>Restores health up to MaxHealth. Returns the amount actually restored.</summary>
    public int Heal(int amount)
    {
        if (isDead || amount <= 0)
        {
            return 0;
        }

        int previousHealth = currentHealth;
        currentHealth = (int)Math.Min((long)maxHealth, (long)currentHealth + amount);
        int restored = currentHealth - previousHealth;
        if (restored > 0)
        {
            HealthChanged?.Invoke(currentHealth, maxHealth);
            Healed?.Invoke(restored);
        }

        return restored;
    }

    /// <summary>Sets health directly, clamped to the valid range. Setting zero triggers Died once.</summary>
    public void SetHealth(int value)
    {
        ChangeHealth(Mathf.Clamp(value, 0, maxHealth) - currentHealth, null);
    }

    /// <summary>Changes MaxHealth and optionally restores health to the new maximum.</summary>
    public void SetMaxHealth(int value, bool refill = false)
    {
        maxHealth = Mathf.Max(1, value);
        if (!isDead)
        {
            currentHealth = refill ? maxHealth : Mathf.Min(currentHealth, maxHealth);
        }

        // Notify even if current health stayed the same because the maximum changed.
        HealthChanged?.Invoke(currentHealth, maxHealth);

        UpdateDeathState(null);
    }

    private void HandleHitReceived(HitInfo hitInfo)
    {
        if (hitInfo != null)
        {
            EnemyDeath enemyDeath = GetComponentInParent<EnemyDeath>();
            if (enemyDeath != null && !enemyDeath.IsDying)
            {
                // Score the attack's authored damage for every accepted hit,
                // including extra air-combo hits after health reached zero.
                StyleRankSystem.Instance?.AwardEnemyDamage(hitInfo, hitInfo.Damage);
            }

            ChangeHealth(-hitInfo.Damage, hitInfo);
        }
    }

    private int ChangeHealth(int delta, HitInfo hitInfo)
    {
        if (isDead || delta == 0)
        {
            return 0;
        }

        int previousHealth = currentHealth;
        currentHealth = Mathf.Clamp(currentHealth + delta, 0, maxHealth);
        int actualChange = currentHealth - previousHealth;
        if (actualChange == 0)
        {
            return 0;
        }

        HealthChanged?.Invoke(currentHealth, maxHealth);
        if (actualChange < 0)
        {
            Damaged?.Invoke(-actualChange, hitInfo);

            if (GetComponentInParent<PlayerHitReaction>() != null)
            {
                MatchCombatStatistics.RecordDamageTaken(-actualChange);
                StyleRankSystem.Instance?.ApplyPlayerHitPenalty();
            }
            else if (hitInfo != null && IsPlayerAttacker(hitInfo.Attacker))
            {
                MatchCombatStatistics.RecordDamageDealt(-actualChange);
            }

        }
        else
        {
            Healed?.Invoke(actualChange);
        }

        UpdateDeathState(actualChange < 0 ? hitInfo : null);
        return Mathf.Abs(actualChange);
    }

    private static bool IsPlayerAttacker(GameObject attacker)
    {
        return attacker != null && attacker.GetComponentInParent<PlayerMovement>() != null;
    }

    private void UpdateDeathState(HitInfo hitInfo)
    {
        if (!isDead && currentHealth <= 0)
        {
            if (ShouldWaitForLanding(hitInfo))
            {
                isDeathPending = true;
                pendingDeathHitInfo = hitInfo;
                pendingDeathHasLeftGround = !hitInfo.TargetWasGroundedAtHit;
                return;
            }

            isDead = true;
            Died?.Invoke(this, hitInfo);
        }
    }

    private void OnValidate()
    {
        maxHealth = Mathf.Max(1, maxHealth);
    }
}
