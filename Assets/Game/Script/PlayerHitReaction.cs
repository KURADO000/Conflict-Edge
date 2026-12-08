using UnityEngine;

/// <summary>Player hit feedback and shared invulnerability for all damage sources; ignores Blaster feedback.</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(HitReceiver))]
public sealed class PlayerHitReaction : HitReactionBase
{
    private bool isInvulnerable;
    private float invulnerabilityRemaining;
    private float blinkInterval;
    private float blinkElapsed;
    private bool blinkVisible = true;
    private bool[] blinkRenderersOriginallyEnabled;

    public bool IsInvulnerable => isInvulnerable;

    protected override void HandleHitReceived(HitInfo hitInfo)
    {
        // Blaster damage still applies through Health; the Player has no Blaster hit feedback.
        if (hitInfo.IsBlasterHit)
        {
            return;
        }

        // Obstacle contacts always flash the Player, even if their sound or VFX is suppressed.
        if (hitInfo.IsObstacleHit || hitInfo.SuppressReactionAnimation ||
            !hitInfo.SuppressHitSound || !hitInfo.SuppressOnHitVfx)
        {
            StartWhiteFlash();
        }

        if (!hitInfo.SuppressHitSound)
        {
            PlayHitSound();
        }

        if (!hitInfo.SuppressOnHitVfx)
        {
            SpawnOnHitVfx(
                hitInfo.AttackHitbox,
                hitInfo.HasTargetCenter ? hitInfo.TargetCenter : (Vector2?)null);
        }
    }

    /// <summary>Starts the Player's shared damage invulnerability and sprite blink.</summary>
    public bool BeginInvulnerability(float duration, float blinkFrequencyHz)
    {
        if (!isActiveAndEnabled || isInvulnerable || duration <= 0f)
        {
            return false;
        }

        CacheSpriteRenderersIfNeeded();
        blinkRenderersOriginallyEnabled = new bool[whiteFlashSpriteRenderers.Length];
        for (int i = 0; i < whiteFlashSpriteRenderers.Length; i++)
        {
            blinkRenderersOriginallyEnabled[i] =
                whiteFlashSpriteRenderers[i] != null && whiteFlashSpriteRenderers[i].enabled;
        }

        isInvulnerable = true;
        invulnerabilityRemaining = duration;
        blinkInterval = 0.5f / Mathf.Max(0.1f, blinkFrequencyHz);
        blinkElapsed = 0f;
        blinkVisible = true;
        return true;
    }

    protected override void Update()
    {
        base.Update();

        if (!isInvulnerable)
        {
            return;
        }

        float deltaTime = Time.deltaTime;
        invulnerabilityRemaining -= deltaTime;
        if (invulnerabilityRemaining <= 0f)
        {
            EndInvulnerability();
            return;
        }

        blinkElapsed += deltaTime;
        while (blinkElapsed >= blinkInterval)
        {
            blinkElapsed -= blinkInterval;
            blinkVisible = !blinkVisible;
            ApplyBlinkVisibility();
        }
    }

    protected override void OnDisable()
    {
        EndInvulnerability();
        base.OnDisable();
    }

    private void EndInvulnerability()
    {
        isInvulnerable = false;
        invulnerabilityRemaining = 0f;
        blinkElapsed = 0f;
        RestoreBlinkRendererStates();
    }

    private void ApplyBlinkVisibility()
    {
        if (whiteFlashSpriteRenderers == null || blinkRenderersOriginallyEnabled == null)
        {
            return;
        }

        int count = Mathf.Min(whiteFlashSpriteRenderers.Length, blinkRenderersOriginallyEnabled.Length);
        for (int i = 0; i < count; i++)
        {
            if (whiteFlashSpriteRenderers[i] != null && blinkRenderersOriginallyEnabled[i])
            {
                whiteFlashSpriteRenderers[i].enabled = blinkVisible;
            }
        }
    }

    private void RestoreBlinkRendererStates()
    {
        if (whiteFlashSpriteRenderers == null || blinkRenderersOriginallyEnabled == null)
        {
            return;
        }

        int count = Mathf.Min(whiteFlashSpriteRenderers.Length, blinkRenderersOriginallyEnabled.Length);
        for (int i = 0; i < count; i++)
        {
            if (whiteFlashSpriteRenderers[i] != null)
            {
                whiteFlashSpriteRenderers[i].enabled = blinkRenderersOriginallyEnabled[i];
            }
        }

        blinkRenderersOriginallyEnabled = null;
    }

    private void CacheSpriteRenderersIfNeeded()
    {
        if (whiteFlashSpriteRenderers == null || whiteFlashSpriteRenderers.Length == 0)
        {
            whiteFlashSpriteRenderers = GetComponentsInChildren<SpriteRenderer>(true);
        }
    }
}
