using FMODUnity;
using UnityEngine;

/// <summary>Shared hit feedback used by the Player and Jailer reactions.</summary>
[RequireComponent(typeof(HitReceiver))]
public abstract class HitReactionBase : MonoBehaviour
{
    private static readonly int WhiteAmountPropertyId = Shader.PropertyToID("_WhiteAmount");

    [Header("On Hit VFX")]
    [SerializeField] protected GameObject onHitVfxPrefab;

    [Header("Hit Sound")]
    [Tooltip("FMOD event played for a normal hit or an explicit PlayReaction call.")]
    [SerializeField] protected EventReference hitSoundEvent;

    [Header("White Hit Flash")]
    [Tooltip("How long the sprite stays white after a hit.")]
    [SerializeField, Min(0.01f)] private float whiteFlashDuration = 0.1f;
    [Tooltip("How strongly the sprite blends to white. 1 makes it fully white.")]
    [SerializeField, Range(0f, 1f)] private float whiteFlashAmount = 1f;
    [Tooltip("Leave empty to find every SpriteRenderer under this character. Player also uses these for obstacle blinking.")]
    [SerializeField] protected SpriteRenderer[] whiteFlashSpriteRenderers;

    protected HitReceiver hitReceiver;
    protected Rigidbody2D body;

    private MaterialPropertyBlock hitFlashPropertyBlock;
    private float whiteFlashElapsed;
    private bool isWhiteFlashing;

    protected virtual void Awake()
    {
        hitReceiver = GetComponent<HitReceiver>();
        body = GetComponent<Rigidbody2D>();
        hitFlashPropertyBlock = new MaterialPropertyBlock();

        if (whiteFlashSpriteRenderers == null || whiteFlashSpriteRenderers.Length == 0)
        {
            whiteFlashSpriteRenderers = GetComponentsInChildren<SpriteRenderer>(true);
        }

        ApplyWhiteFlashAmount(0f);
    }

    protected virtual void OnEnable()
    {
        if (hitReceiver == null)
        {
            hitReceiver = GetComponent<HitReceiver>();
        }

        if (hitReceiver != null)
        {
            hitReceiver.HitReceived += DispatchHitReceived;
        }
    }

    private void DispatchHitReceived(HitInfo hitInfo)
    {
        // A lethal hit may disable this component before its event handler runs.
        if (isActiveAndEnabled && hitInfo != null)
        {
            HandleHitReceived(hitInfo);
        }
    }

    protected abstract void HandleHitReceived(HitInfo hitInfo);

    protected virtual void Update()
    {
        UpdateWhiteFlash();
    }

    protected virtual void OnDisable()
    {
        if (hitReceiver != null)
        {
            hitReceiver.HitReceived -= DispatchHitReceived;
        }

        isWhiteFlashing = false;
        whiteFlashElapsed = 0f;
        ApplyWhiteFlashAmount(0f);
    }

    protected void StartWhiteFlash()
    {
        if (whiteFlashSpriteRenderers == null || whiteFlashSpriteRenderers.Length == 0)
        {
            return;
        }

        whiteFlashElapsed = 0f;
        isWhiteFlashing = whiteFlashDuration > 0f;
        ApplyWhiteFlashAmount(isWhiteFlashing ? whiteFlashAmount : 0f);
    }

    private void UpdateWhiteFlash()
    {
        if (!isWhiteFlashing)
        {
            return;
        }

        whiteFlashElapsed += Time.deltaTime;
        if (whiteFlashElapsed < whiteFlashDuration)
        {
            return;
        }

        isWhiteFlashing = false;
        whiteFlashElapsed = 0f;
        ApplyWhiteFlashAmount(0f);
    }

    private void ApplyWhiteFlashAmount(float amount)
    {
        if (whiteFlashSpriteRenderers == null)
        {
            return;
        }

        if (hitFlashPropertyBlock == null)
        {
            hitFlashPropertyBlock = new MaterialPropertyBlock();
        }

        foreach (SpriteRenderer spriteRenderer in whiteFlashSpriteRenderers)
        {
            if (spriteRenderer == null)
            {
                continue;
            }

            Material sharedMaterial = spriteRenderer.sharedMaterial;
            if (sharedMaterial == null || !sharedMaterial.HasProperty(WhiteAmountPropertyId))
            {
                continue;
            }

            spriteRenderer.GetPropertyBlock(hitFlashPropertyBlock);
            hitFlashPropertyBlock.SetFloat(WhiteAmountPropertyId, amount);
            spriteRenderer.SetPropertyBlock(hitFlashPropertyBlock);
        }
    }

    /// <summary>Plays shared white-flash feedback without starting a reaction animation.</summary>
    public void PlayHitFlash()
    {
        StartWhiteFlash();
    }

    protected void PlayHitSound()
    {
        if (!hitSoundEvent.IsNull)
        {
            RuntimeManager.PlayOneShot(hitSoundEvent, transform.position);
        }
    }

    protected void SpawnOnHitVfx(Collider2D attackHitbox, Vector2? targetCenter)
    {
        if (onHitVfxPrefab == null)
        {
            return;
        }

        Vector2 center = GetCharacterCenter(targetCenter);
        Vector2 spawnPoint = center;
        if (attackHitbox != null && attackHitbox.enabled && attackHitbox.gameObject.activeInHierarchy)
        {
            spawnPoint = attackHitbox.ClosestPoint(center);
        }

        Instantiate(onHitVfxPrefab,
            new Vector3(spawnPoint.x, spawnPoint.y, transform.position.z),
            Quaternion.identity);
    }

    protected Vector2 GetCharacterCenter(Vector2? fallbackCenter)
    {
        SpriteRenderer[] spriteRenderers = GetComponentsInChildren<SpriteRenderer>();
        Bounds visualBounds = default;
        bool hasVisualBounds = false;
        foreach (SpriteRenderer spriteRenderer in spriteRenderers)
        {
            if (spriteRenderer == null || !spriteRenderer.enabled ||
                !spriteRenderer.gameObject.activeInHierarchy)
            {
                continue;
            }

            if (hasVisualBounds)
            {
                visualBounds.Encapsulate(spriteRenderer.bounds);
            }
            else
            {
                visualBounds = spriteRenderer.bounds;
                hasVisualBounds = true;
            }
        }

        if (hasVisualBounds)
        {
            return visualBounds.center;
        }

        Collider2D characterCollider = body != null ? body.GetComponent<Collider2D>() : null;
        if (characterCollider == null)
        {
            characterCollider = GetComponentInChildren<Collider2D>();
        }

        if (characterCollider != null)
        {
            return characterCollider.bounds.center;
        }

        if (fallbackCenter.HasValue)
        {
            return fallbackCenter.Value;
        }

        return body != null ? body.position : (Vector2)transform.position;
    }
}
