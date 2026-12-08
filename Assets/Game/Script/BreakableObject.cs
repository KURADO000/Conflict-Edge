using System.Collections;
using DG.Tweening;
using FMODUnity;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

/// <summary>Shared death behavior for destructible props. Requires Health and HitReceiver.</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Health), typeof(HitReceiver))]
public sealed class BreakableObject : MonoBehaviour
{
    public enum DeathResult { Disappear, KeepLastFrame }
    public enum MotionType { None, Line, Arc }

    [Header("Death")]
    [SerializeField] private AnimationClip deathAnimation;
    [SerializeField] private EventReference deathSound;

    [Header("After Death")]
    [SerializeField] private DeathResult result = DeathResult.Disappear;
    [Tooltip("Với Disappear, thời gian fade dần rồi hủy object. 0 thì biến mất ngay.")]
    [SerializeField, Min(0f)] private float duration = 1f;

    [Header("Motion During Duration")]
    [SerializeField] private MotionType motion = MotionType.None;
    [SerializeField] private Vector2 motionOffset = new Vector2(0f, -1f);
    [SerializeField, Min(0f)] private float arcHeight = 1f;
    [SerializeField] private bool useLocalDirection = true;

    [Header("Fall and Stay")]
    [SerializeField] private bool useFreeFall;
    [SerializeField] private AnimationClip landedIdleAnimation;
    [SerializeField] private EventReference landingSound;
    [SerializeField] private float freeFallGravityScale = 1f;

    [Header("On Break")]
    [Tooltip("Bật riêng cho cửa/object cần làm các enemy xung quanh chú ý đến Player.")]
    [SerializeField] private bool alertEnemiesOnBreak;
    [Tooltip("Enemy trong bán kính này sẽ quay về phía Player khi object bị phá.")]
    [SerializeField, Min(0f)] private float enemyAlertRadius = 8f;
    [Tooltip("FMOD event BGM mới phát sau khi object bị phá. Để trống thì giữ nguyên nhạc.")]
    [SerializeField] private EventReference replacementBgmEvent;
    [Tooltip("Emitter của BGM hiện tại. Để trống sẽ tự tìm emitter tên BGM hoặc event event:/BGM Start.")]
    [SerializeField] private StudioEventEmitter currentBgmEmitter;

    private Health health;
    private Rigidbody2D body;
    private PlayableGraph graph;
    private AnimationClipPlayable playable;
    private bool dying;
    private bool landed;
    private float landedIdleElapsed;
    private Vector3 deathStartPosition;
    private Vector2 originalVelocity;
    private SpriteRenderer[] fadeRenderers;
    private Color[] fadeStartingColors;

    private void Awake()
    {
        health = GetComponent<Health>();
        body = GetComponent<Rigidbody2D>();

        Collider2D[] colliders = GetComponentsInChildren<Collider2D>(true);
        bool hasActiveCollider = false;
        for (int i = 0; i < colliders.Length; i++)
        {
            if (colliders[i] != null && colliders[i].enabled && colliders[i].gameObject.activeInHierarchy)
            {
                hasActiveCollider = true;
                break;
            }
        }

        if (!hasActiveCollider)
        {
            Debug.LogError("BreakableObject needs an enabled Collider2D on itself or a child so player attacks can hit it.", this);
        }
    }

    private void OnEnable()
    {
        if (health == null) health = GetComponent<Health>();
        if (health != null) health.Died += OnDied;
    }

    private void OnDisable()
    {
        if (health != null) health.Died -= OnDied;
        if (graph.IsValid()) graph.Destroy();
    }

    private void Update()
    {
        if (!landed || landedIdleAnimation == null || !playable.IsValid()) return;
        landedIdleElapsed += Time.deltaTime;
        playable.SetTime(landedIdleElapsed % Mathf.Max(0.001f, landedIdleAnimation.length));
    }

    private void OnDied(Health _, HitInfo __)
    {
        if (dying) return;
        dying = true;
        HandleBreakResponse();
        deathStartPosition = transform.position;
        if (body != null)
        {
            originalVelocity = body.linearVelocity;
        }

        DisableGameplayScripts();
        PlaySound(deathSound);

        if (useFreeFall)
        {
            BeginFall();
            return;
        }

        if (result == DeathResult.Disappear && duration <= 0f)
        {
            Destroy(gameObject);
            return;
        }

        if (deathAnimation == null || deathAnimation.length <= 0f)
        {
            Debug.LogError("BreakableObject needs a death animation when duration is above zero or it must stay.", this);
            Destroy(gameObject);
            return;
        }

        ImmobilizeWithoutDisablingCollider();

        if (!TryPlayClip(deathAnimation))
        {
            Destroy(gameObject);
            return;
        }

        if (result == DeathResult.Disappear)
        {
            CacheFadeRenderers();
            StartCoroutine(PlayTimedDeath());
        }
        else
            StartCoroutine(HoldFinalFrame());
    }

    private void HandleBreakResponse()
    {
        if (alertEnemiesOnBreak)
        {
            PlayerMovement player = FindFirstObjectByType<PlayerMovement>();
            if (player != null && enemyAlertRadius > 0f)
            {
                float radiusSquared = enemyAlertRadius * enemyAlertRadius;
                JailerAI[] enemies = FindObjectsByType<JailerAI>(FindObjectsSortMode.None);
                for (int i = 0; i < enemies.Length; i++)
                {
                    JailerAI enemy = enemies[i];
                    if (enemy == null ||
                        (enemy.transform.position - transform.position).sqrMagnitude > radiusSquared)
                    {
                        continue;
                    }

                    enemy.FacePlayerFromBreak(player.transform);
                }
            }
        }

        PlayReplacementBgm();
    }

    private void PlayReplacementBgm()
    {
        if (replacementBgmEvent.IsNull)
        {
            return;
        }

        StudioEventEmitter emitter = ResolveCurrentBgmEmitter();
        if (!BreakableBgmController.TryPlayReplacement(replacementBgmEvent, out string error))
        {
            Debug.LogError(error, this);
            return;
        }

        if (emitter != null)
        {
            // Only stop the current track after the replacement started successfully.
            emitter.Stop();
        }
    }

    private StudioEventEmitter ResolveCurrentBgmEmitter()
    {
        if (currentBgmEmitter != null)
        {
            return currentBgmEmitter;
        }

        StudioEventEmitter[] emitters = FindObjectsByType<StudioEventEmitter>(FindObjectsSortMode.None);
        for (int i = 0; i < emitters.Length; i++)
        {
            StudioEventEmitter emitter = emitters[i];
            if (emitter == null)
            {
                continue;
            }

            bool isCurrentBgmEmitter = emitter.gameObject.name == "BGM";
#if UNITY_EDITOR
            isCurrentBgmEmitter |= emitter.EventReference.Path == "event:/BGM Start";
#endif
            if (isCurrentBgmEmitter)
            {
                currentBgmEmitter = emitter;
                return emitter;
            }
        }

        return null;
    }

    private IEnumerator PlayTimedDeath()
    {
        float elapsed = 0f;
        while (elapsed < duration)
        {
            float dt = Time.deltaTime;
            elapsed += dt;
            float progress = Mathf.Clamp01(elapsed / duration);
            ApplyMotion(progress);
            ApplyFade(progress);
            if (elapsed >= deathAnimation.length) FreezeClipAtLastFrame(deathAnimation);
            yield return null;
        }
        ApplyFade(1f);
        Destroy(gameObject);
    }

    private void CacheFadeRenderers()
    {
        fadeRenderers = GetComponentsInChildren<SpriteRenderer>(true);
        fadeStartingColors = new Color[fadeRenderers.Length];
        for (int i = 0; i < fadeRenderers.Length; i++)
        {
            fadeStartingColors[i] = fadeRenderers[i] != null
                ? fadeRenderers[i].color
                : Color.white;
        }
    }

    private void ApplyFade(float progress)
    {
        if (fadeRenderers == null || fadeStartingColors == null)
        {
            return;
        }

        float alphaMultiplier = 1f - Mathf.Clamp01(progress);
        for (int i = 0; i < fadeRenderers.Length; i++)
        {
            if (fadeRenderers[i] == null)
            {
                continue;
            }

            Color color = fadeStartingColors[i];
            color.a *= alphaMultiplier;
            fadeRenderers[i].color = color;
        }
    }

    private IEnumerator HoldFinalFrame()
    {
        yield return new WaitForSeconds(deathAnimation.length);
        FreezeClipAtLastFrame(deathAnimation);
    }

    private void ApplyMotion(float t)
    {
        if (motion == MotionType.None) return;
        Vector3 direction = motionOffset;
        if (useLocalDirection) direction = transform.TransformVector(motionOffset);
        Vector3 offset = direction * t;
        if (motion == MotionType.Arc)
            offset.y += 4f * arcHeight * t * (1f - t);
        Vector3 position = deathStartPosition + offset;
        if (body != null && body.simulated) body.MovePosition(position);
        else transform.position = position;
    }

    private void BeginFall()
    {
        if (deathAnimation == null || landed || !TryPlayClip(deathAnimation))
        {
            Debug.LogError("BreakableObject free fall needs a death animation.", this);
            Destroy(gameObject);
            return;
        }

        if (body == null)
        {
            Debug.LogError("BreakableObject free fall needs a Rigidbody2D.", this);
            Destroy(gameObject);
            return;
        }

        body.simulated = true;
        body.bodyType = RigidbodyType2D.Dynamic;
        body.constraints = RigidbodyConstraints2D.FreezeRotation;
        body.gravityScale = Mathf.Max(0.01f, freeFallGravityScale);
        body.linearVelocity = originalVelocity;
    }

    private void OnCollisionEnter2D(Collision2D collision)
    {
        if (useFreeFall && dying && !landed && collision != null &&
            collision.collider != null && !IsOwnCollider(collision.collider.transform))
            Land();
    }

    private void OnTriggerEnter2D(Collider2D other)
    {
        if (useFreeFall && dying && !landed && other != null && !IsOwnCollider(other.transform))
            Land();
    }

    private bool IsOwnCollider(Transform other) => other == transform || other.IsChildOf(transform);

    private void Land()
    {
        landed = true;
        body.linearVelocity = Vector2.zero;
        body.angularVelocity = 0f;
        body.gravityScale = 0f;
        body.constraints = RigidbodyConstraints2D.FreezeAll;
        if (graph.IsValid()) graph.Destroy();
        if (landedIdleAnimation != null && TryPlayClip(landedIdleAnimation))
        {
            landedIdleElapsed = 0f;
            playable.SetSpeed(0d);
        }
        PlaySound(landingSound);
    }

    private void ImmobilizeWithoutDisablingCollider()
    {
        if (body == null) return;
        body.linearVelocity = Vector2.zero;
        body.angularVelocity = 0f;
        body.gravityScale = 0f;
        body.bodyType = RigidbodyType2D.Kinematic;
    }

    private bool TryPlayClip(AnimationClip clip)
    {
        Animator animator = GetComponentInChildren<Animator>(true);
        if (animator == null || clip == null) return false;
        if (graph.IsValid()) graph.Destroy();
        animator.enabled = true;
        graph = PlayableGraph.Create($"BreakableObject_{name}");
        graph.SetTimeUpdateMode(DirectorUpdateMode.GameTime);
        playable = AnimationClipPlayable.Create(graph, clip);
        playable.SetApplyFootIK(false);
        playable.SetApplyPlayableIK(false);
        AnimationPlayableOutput output = AnimationPlayableOutput.Create(graph, "Breakable", animator);
        output.SetSourcePlayable(playable);
        graph.Play();
        return true;
    }

    private void FreezeClipAtLastFrame(AnimationClip clip)
    {
        if (!playable.IsValid()) return;
        float rate = clip.frameRate > 0f ? clip.frameRate : 60f;
        playable.SetTime(Mathf.Max(0f, clip.length - 1f / rate));
        playable.SetSpeed(0d);
    }

    private void DisableGameplayScripts()
    {
        Behaviour[] behaviours = GetComponentsInChildren<Behaviour>(true);
        foreach (Behaviour behaviour in behaviours)
        {
            if (behaviour != null && behaviour != this && !(behaviour is Animator))
                behaviour.enabled = false;
        }
    }

    private void PlaySound(EventReference sound)
    {
        if (!sound.IsNull) RuntimeManager.PlayOneShot(sound, transform.position);
    }

    private void OnValidate()
    {
        duration = Mathf.Max(0f, duration);
        enemyAlertRadius = Mathf.Max(0f, enemyAlertRadius);
        arcHeight = Mathf.Max(0f, arcHeight);
        freeFallGravityScale = Mathf.Max(0.01f, freeFallGravityScale);
    }
}
