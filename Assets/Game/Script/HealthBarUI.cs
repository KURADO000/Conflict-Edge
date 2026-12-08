using DG.Tweening;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Displays current health immediately and trails damage with a delayed fill image.
/// </summary>
[DisallowMultipleComponent]
public sealed class HealthBarUI : MonoBehaviour
{
    [Header("Health Source")]
    [SerializeField] private Health targetHealth;

    [Header("Fill Images")]
    [SerializeField] private Image currentHealthFill;
    [SerializeField] private Image delayedHealthFill;

    [Header("Damage Trail")]
    [SerializeField, Min(0f)] private float damageDelay = 1f;
    [SerializeField, Min(0f)] private float trailingFillDuration = 0.4f;
    [SerializeField] private Ease trailingFillEase = Ease.OutQuad;

    private int lastCurrentHealth;
    private int lastMaxHealth;
    private bool hasObservedHealth;
    private Sequence trailingSequence;

    private void OnEnable()
    {
        if (targetHealth == null)
        {
            return;
        }

        targetHealth.HealthChanged += HandleHealthChanged;
        targetHealth.Damaged += HandleDamaged;
        RefreshImmediately();
    }

    private void Start()
    {
        // Ensure initial values are read after Health.Awake on other GameObjects.
        if (targetHealth != null)
        {
            RefreshImmediately();
        }
    }

    private void OnDisable()
    {
        if (targetHealth != null)
        {
            targetHealth.HealthChanged -= HandleHealthChanged;
            targetHealth.Damaged -= HandleDamaged;
        }

        KillTrailingSequence();
    }

    private void HandleHealthChanged(int currentHealth, int maxHealth)
    {
        float normalizedHealth = NormalizeHealth(currentHealth, maxHealth);
        if (currentHealthFill != null)
        {
            currentHealthFill.fillAmount = normalizedHealth;
        }

        bool maxHealthChanged = hasObservedHealth && maxHealth != lastMaxHealth;
        bool healthIncreased = hasObservedHealth && currentHealth > lastCurrentHealth;

        // Healing and max-health changes update both images immediately.
        // Damage is handled by HandleDamaged so the white image can trail it.
        if (!hasObservedHealth || maxHealthChanged || healthIncreased)
        {
            SetDelayedFillImmediately(normalizedHealth);
        }

        lastCurrentHealth = currentHealth;
        lastMaxHealth = maxHealth;
        hasObservedHealth = true;
    }

    private void HandleDamaged(int amount, HitInfo hitInfo)
    {
        if (amount <= 0 || delayedHealthFill == null || targetHealth == null)
        {
            return;
        }

        KillTrailingSequence();
        float targetFill = targetHealth.NormalizedHealth;

        trailingSequence = DOTween.Sequence()
            .SetLink(gameObject);

        if (damageDelay > 0f)
        {
            trailingSequence.AppendInterval(damageDelay);
        }

        if (trailingFillDuration > 0f)
        {
            trailingSequence.Append(
                delayedHealthFill.DOFillAmount(targetFill, trailingFillDuration)
                    .SetEase(trailingFillEase));
        }
        else
        {
            trailingSequence.AppendCallback(() =>
            {
                if (delayedHealthFill != null)
                {
                    delayedHealthFill.fillAmount = targetFill;
                }
            });
        }
    }

    private void RefreshImmediately()
    {
        int currentHealth = targetHealth.CurrentHealth;
        int maxHealth = targetHealth.MaxHealth;
        float normalizedHealth = NormalizeHealth(currentHealth, maxHealth);

        if (currentHealthFill != null)
        {
            currentHealthFill.fillAmount = normalizedHealth;
        }

        SetDelayedFillImmediately(normalizedHealth);
        lastCurrentHealth = currentHealth;
        lastMaxHealth = maxHealth;
        hasObservedHealth = true;
    }

    private void SetDelayedFillImmediately(float value)
    {
        KillTrailingSequence();
        if (delayedHealthFill != null)
        {
            delayedHealthFill.fillAmount = value;
        }
    }

    private void KillTrailingSequence()
    {
        if (trailingSequence != null && trailingSequence.IsActive())
        {
            trailingSequence.Kill();
        }

        trailingSequence = null;
    }

    private static float NormalizeHealth(int currentHealth, int maxHealth)
    {
        return maxHealth > 0
            ? Mathf.Clamp01((float)currentHealth / maxHealth)
            : 0f;
    }

    private void OnValidate()
    {
        damageDelay = Mathf.Max(0f, damageDelay);
        trailingFillDuration = Mathf.Max(0f, trailingFillDuration);
    }
}
