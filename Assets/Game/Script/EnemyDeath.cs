using System.Collections;
using DG.Tweening;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using FMODUnity;

[DisallowMultipleComponent]
[RequireComponent(typeof(Health))]
public sealed class EnemyDeath : MonoBehaviour
{
    private static readonly int WhiteAmountPropertyId = Shader.PropertyToID("_WhiteAmount");
    private static readonly int WipeProgressPropertyId = Shader.PropertyToID("_Wipe_Progress");
    private static readonly int WipeSoftnessPropertyId = Shader.PropertyToID("_Wipe_Softness");
    private static readonly int WipeAnglePropertyId = Shader.PropertyToID("_Wipe_Angle");

    [Header("Death Animations")]
    [Tooltip("Animation chết khi Enemy bị hạ bởi đòn Light lúc đang đứng trên mặt đất.")]
    [SerializeField] private AnimationClip normalDeath;
    [Tooltip("Animation chết khi Enemy bị hạ bởi Knockback hoặc một đòn chí mạng trên không, sau khi recovery khi tiếp đất.")]
    [SerializeField, InspectorName("Other Death")] private AnimationClip otherDeath;

    [Header("Death Sound")]
    [Tooltip("Sự kiện FMOD phát một lần khi máu của Enemy chạm 0.")]
    [SerializeField] private EventReference deathSoundEvent;

    [Header("Death Fade and Swipe")]
    [Tooltip("Thời gian sprite chuyển dần sang màu trắng sau animation chết.")]
    [SerializeField, Min(0f)] private float fadeToWhiteDuration = 0.2f;
    [Tooltip("Thời gian đường quét làm sprite biến mất.")]
    [SerializeField, Min(0.01f)] private float swipeDuration = 0.35f;
    [Tooltip("Góc hướng quét, tính bằng độ. Giữ 270 để dùng hướng hiện tại.")]
    [SerializeField, Range(0f, 360f)] private float swipeAngleDegrees = 270f;
    [Tooltip("Độ mờ ở mép đường quét. Nên lớn hơn 0.")]
    [SerializeField, Min(0.001f)] private float swipeSoftness = 0.05f;
    [Tooltip("Để trống để tự tìm SpriteRenderer trên object này và các object con.")]
    [SerializeField] private SpriteRenderer[] deathSpriteRenderers;

    private Health health;
    private PlayableGraph deathGraph;
    private AnimationClipPlayable deathPlayable;
    private MaterialPropertyBlock deathPropertyBlock;
    private Tween deathFadeTween;
    private Tween deathSwipeTween;
    private bool isDying;
    private bool deathAnimationStarted;
    private bool hasPlayedDeathSound;
    private bool hasAwardedKillScore;
    private HitInfo lastFatalHitInfo;

    public bool IsDying => isDying;
    public bool IsDeathAnimationPlaying => deathAnimationStarted;

    private void Awake()
    {
        health = GetComponent<Health>();
        deathPropertyBlock = new MaterialPropertyBlock();
        if (deathSpriteRenderers == null || deathSpriteRenderers.Length == 0)
        {
            deathSpriteRenderers = GetComponentsInChildren<SpriteRenderer>(true);
        }
    }

    private void OnEnable()
    {
        if (health == null)
        {
            health = GetComponent<Health>();
        }

        if (health == null)
        {
            return;
        }

        health.HealthChanged += HandleHealthChanged;
        health.Died += HandleDeath;

        if (health.IsDead || health.IsDeathPending)
        {
            PlayDeathSound();
        }

        if (health.IsDead)
        {
            HandleDeath(health, null);
        }
    }

    private void OnDisable()
    {
        if (health != null)
        {
            health.HealthChanged -= HandleHealthChanged;
            health.Died -= HandleDeath;
        }

        if (deathFadeTween != null && deathFadeTween.IsActive())
        {
            deathFadeTween.Kill();
        }

        if (deathSwipeTween != null && deathSwipeTween.IsActive())
        {
            deathSwipeTween.Kill();
        }
    }

    private void OnDestroy()
    {
        if (deathFadeTween != null && deathFadeTween.IsActive())
        {
            deathFadeTween.Kill();
        }

        if (deathSwipeTween != null && deathSwipeTween.IsActive())
        {
            deathSwipeTween.Kill();
        }

        if (deathGraph.IsValid())
        {
            deathGraph.Destroy();
        }
    }

    private void HandleDeath(Health deadHealth, HitInfo fatalHitInfo)
    {
        if (isDying)
        {
            return;
        }

        isDying = true;
        lastFatalHitInfo = fatalHitInfo;
        bool useOtherDeath = ShouldRunLandingRecovery(fatalHitInfo);
        AnimationClip deathClip = useOtherDeath && otherDeath != null
            ? otherDeath
            : normalDeath;

        if (useOtherDeath)
        {
            PrepareForDeathRecovery();
            JailerAI jailerAI = GetComponent<JailerAI>();
            if (jailerAI != null &&
                jailerAI.BeginDeathRecovery(() => FinishDeathRecovery(deathClip)))
            {
                return;
            }
        }

        FinishDeathRecovery(deathClip);
    }

    private void HandleHealthChanged(int currentHealth, int maximumHealth)
    {
        if (currentHealth <= 0)
        {
            PlayDeathSound();
        }
    }

    private void PlayDeathSound()
    {
        if (hasPlayedDeathSound)
        {
            return;
        }

        hasPlayedDeathSound = true;
        if (!deathSoundEvent.IsNull)
        {
            RuntimeManager.PlayOneShot(deathSoundEvent, transform.position);
        }
    }

    private static bool ShouldRunLandingRecovery(HitInfo fatalHitInfo)
    {
        return fatalHitInfo != null &&
               (!fatalHitInfo.TargetWasGroundedAtHit ||
                (fatalHitInfo.CrowdControl != null &&
                 fatalHitInfo.CrowdControl.type != CrowdControlType.Light));
    }

    private void PrepareForDeathRecovery()
    {
        DisableComponents<JailerHitReaction>();
        DisableComponents<CrowdControl>();
        DisableComponents<EnemyGravity>();
        HideHealthBar();
    }

    private void FinishDeathRecovery(AnimationClip deathClip)
    {
        DisableGameplay();

        if (deathClip == null || deathClip.length <= 0f)
        {
            AwardKillScoreOnce();
            Destroy(gameObject);
            return;
        }

        Animator animator = GetComponentInChildren<Animator>(true);
        if (animator == null || !animator.gameObject.activeInHierarchy)
        {
            AwardKillScoreOnce();
            Destroy(gameObject);
            return;
        }

        animator.enabled = true;
        PlayDeathAnimation(animator, deathClip);
        deathAnimationStarted = true;
        AwardKillScoreOnce();
        GetWipeProgressRange(out float wipeStart, out float wipeEnd);
        ApplyDeathShaderValues(0f, wipeStart);
        StartCoroutine(PlayDeathFadeAndSwipe(deathClip, wipeStart, wipeEnd));
    }

    private void AwardKillScoreOnce()
    {
        if (hasAwardedKillScore)
        {
            return;
        }

        hasAwardedKillScore = true;
        StyleRankSystem.Instance?.AwardEnemyKill(lastFatalHitInfo);
    }

    private void HideHealthBar()
    {
        CanvasGroup[] canvasGroups = GetComponentsInChildren<CanvasGroup>(true);
        for (int i = 0; i < canvasGroups.Length; i++)
        {
            if (canvasGroups[i] == null)
            {
                continue;
            }

            canvasGroups[i].alpha = 0f;
            canvasGroups[i].interactable = false;
            canvasGroups[i].blocksRaycasts = false;
        }
    }

    private void DisableGameplay()
    {
        DisableComponents<JailerAI>();
        DisableComponents<JailerHitReaction>();
        DisableComponents<CrowdControl>();
        DisableComponents<EnemyGravity>();
        DisableComponents<HitReceiver>();

        Collider2D[] colliders = GetComponentsInChildren<Collider2D>(true);
        for (int i = 0; i < colliders.Length; i++)
        {
            if (colliders[i] != null)
            {
                colliders[i].enabled = false;
            }
        }

        Rigidbody2D[] bodies = GetComponentsInChildren<Rigidbody2D>(true);
        for (int i = 0; i < bodies.Length; i++)
        {
            if (bodies[i] != null)
            {
                bodies[i].simulated = false;
            }
        }

        CanvasGroup[] canvasGroups = GetComponentsInChildren<CanvasGroup>(true);
        for (int i = 0; i < canvasGroups.Length; i++)
        {
            if (canvasGroups[i] == null)
            {
                continue;
            }

            canvasGroups[i].alpha = 0f;
            canvasGroups[i].interactable = false;
            canvasGroups[i].blocksRaycasts = false;
        }
    }

    private void DisableComponents<T>() where T : Behaviour
    {
        T[] components = GetComponentsInChildren<T>(true);
        for (int i = 0; i < components.Length; i++)
        {
            if (components[i] != null)
            {
                components[i].enabled = false;
            }
        }
    }

    private void PlayDeathAnimation(Animator animator, AnimationClip clip)
    {
        deathGraph = PlayableGraph.Create($"EnemyDeath_{name}");
        deathGraph.SetTimeUpdateMode(DirectorUpdateMode.GameTime);

        deathPlayable = AnimationClipPlayable.Create(deathGraph, clip);
        deathPlayable.SetApplyFootIK(false);
        deathPlayable.SetApplyPlayableIK(false);

        AnimationPlayableOutput output = AnimationPlayableOutput.Create(
            deathGraph,
            "EnemyDeath",
            animator);
        output.SetSourcePlayable(deathPlayable);
        deathGraph.Play();
    }

    private IEnumerator PlayDeathFadeAndSwipe(AnimationClip clip, float wipeStart, float wipeEnd)
    {
        yield return new WaitForSeconds(clip.length);

        if (deathPlayable.IsValid())
        {
            float frameRate = clip.frameRate > 0f ? clip.frameRate : 60f;
            double lastFrameTime = Mathf.Max(0f, clip.length - 1f / frameRate);
            deathPlayable.SetTime(lastFrameTime);
            deathPlayable.SetSpeed(0d);
        }

        ApplyDeathShaderValues(0f, wipeStart);

        if (fadeToWhiteDuration <= 0f)
        {
            SetWhiteAmount(1f);
            StartDeathSwipe(wipeStart, wipeEnd);
        }
        else
        {
            deathFadeTween = DOVirtual.Float(0f, 1f, fadeToWhiteDuration, SetWhiteAmount)
                .SetEase(Ease.Linear)
                .SetLink(gameObject, LinkBehaviour.KillOnDestroy)
                .OnComplete(() => StartDeathSwipe(wipeStart, wipeEnd));
        }
    }

    private void StartDeathSwipe(float wipeStart, float wipeEnd)
    {
        deathSwipeTween = DOVirtual.Float(
                wipeStart,
                wipeEnd,
                Mathf.Max(0.01f, swipeDuration),
                SetWipeProgress)
            .SetEase(Ease.Linear)
            .SetLink(gameObject, LinkBehaviour.KillOnDestroy)
            .OnComplete(() => Destroy(gameObject));
    }

    private void ApplyDeathShaderValues(float whiteAmount, float wipeProgress)
    {
        SetWhiteAmount(whiteAmount);
        SetWipeProgress(wipeProgress);
        SetWipeSoftness(Mathf.Max(0.001f, swipeSoftness));
        SetWipeAngle(swipeAngleDegrees);
    }

    private void GetWipeProgressRange(out float wipeStart, out float wipeEnd)
    {
        // Rotate centers UVs around (0.5, 0.5). The projected unit square has
        // this angle-dependent range on its X axis, so the tween spends nearly
        // all its duration crossing the sprite instead of traveling offscreen.
        float angleRadians = swipeAngleDegrees * Mathf.Deg2Rad;
        float halfSpan = 0.5f * (
            Mathf.Abs(Mathf.Cos(angleRadians)) +
            Mathf.Abs(Mathf.Sin(angleRadians)));
        float minimumCoordinate = 0.5f - halfSpan;
        float maximumCoordinate = 0.5f + halfSpan;
        float softness = Mathf.Max(0.001f, swipeSoftness);

        // Smoothstep begins fully visible once its second edge reaches the
        // first UV coordinate, and is fully hidden once its first edge reaches
        // the last coordinate.
        wipeStart = minimumCoordinate - softness;
        wipeEnd = maximumCoordinate;
    }

    private void SetWhiteAmount(float amount)
    {
        SetShaderFloat(WhiteAmountPropertyId, amount);
    }

    private void SetWipeProgress(float progress)
    {
        SetShaderFloat(WipeProgressPropertyId, progress);
    }

    private void SetWipeSoftness(float softness)
    {
        SetShaderFloat(WipeSoftnessPropertyId, softness);
    }

    private void SetWipeAngle(float angle)
    {
        SetShaderFloat(WipeAnglePropertyId, angle);
    }

    private void SetShaderFloat(int propertyId, float value)
    {
        if (deathSpriteRenderers == null)
        {
            return;
        }

        if (deathPropertyBlock == null)
        {
            deathPropertyBlock = new MaterialPropertyBlock();
        }

        foreach (SpriteRenderer spriteRenderer in deathSpriteRenderers)
        {
            if (spriteRenderer == null)
            {
                continue;
            }

            Material sharedMaterial = spriteRenderer.sharedMaterial;
            if (sharedMaterial == null || !sharedMaterial.HasProperty(propertyId))
            {
                continue;
            }

            spriteRenderer.GetPropertyBlock(deathPropertyBlock);
            deathPropertyBlock.SetFloat(propertyId, value);
            spriteRenderer.SetPropertyBlock(deathPropertyBlock);
        }
    }
}
