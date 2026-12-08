using System.Collections.Generic;
using FMODUnity;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.InputSystem;
using UnityEngine.Playables;

[DefaultExecutionOrder(20)]
[DisallowMultipleComponent]
[RequireComponent(typeof(Rigidbody2D))]
[RequireComponent(typeof(ActionController))]
public sealed class PlayerHelmBreaker : MonoBehaviour
{
    private enum Phase
    {
        None,
        SlowFall,
        Dive,
        LandingEnd
    }

    private sealed class CapturedTarget
    {
        public Rigidbody2D Body;
        public CrowdControl CrowdControl;
        public Vector2 HitboxOffset;
    }

    private sealed class LandingTarget
    {
        public Rigidbody2D Body;
        public HitReceiver Receiver;
        public Collider2D AttackHitbox;
        public Vector2 TargetCenter;
        public bool WasCapturedDuringHelmBreaker;
    }

    [Header("Action")]
    [SerializeField, Min(0)] private int actionPriority = 35;
    [SerializeField] private bool lockMovement = true;

    [Header("Input Buffer")]
    [Tooltip("Giữ Q trong chốc lát nếu chiêu khác đang giữ quyền hành động.")]
    [SerializeField, Min(0f)] private float inputBufferDuration = 0.2f;

    [Header("Dunk Reaction")]
    [Tooltip("Animation Dunk riêng của mục tiêu khi bị Helm Breaker bắt. Nếu bỏ trống, dùng Dunk Reaction mặc định.")]
    [SerializeField] private AnimationClip targetDunkReaction;

    [Header("Dive")]
    [Tooltip("Thời gian hãm tối thiểu; pha Start Up sẽ chờ ít nhất bằng thời lượng clip Start Up.")]
    [SerializeField, Min(0f)] private float slowFallDuration = 0.3f;
    [Tooltip("Tốc độ rơi trong đoạn mở đầu, tính theo unit/giây.")]
    [SerializeField, Min(0f)] private float slowFallSpeed = 0.5f;
    [Tooltip("Tốc độ bổ thẳng xuống sau đoạn mở đầu. Tốc độ được đặt tức thời, không tăng dần.")]
    [SerializeField, Min(0.01f)] private float diveSpeed = 28f;

    [Header("Hitbox")]
    [Tooltip("Hitbox riêng, bật sau độ trễ và giữ hoạt động đến khi chạm đất. Mục tiêu cao hơn chỉ bị kéo ngang tầm Player trong pha Slow Fall/Start Up.")]
    [SerializeField] private GameObject hitbox;
    [Tooltip("Độ trễ tính từ lúc Helm Breaker bắt đầu. Hitbox giữ hoạt động sau khi bật cho đến khi chạm đất.")]
    [SerializeField, Min(0f)] private float hitboxStartDelay = 0.1f;
    [Header("Sát thương khi chạm đất")]
    [SerializeField, Min(0)] private int landingDamage = 20;
    [SerializeField, Min(0f)] private float landingPoiseDamage = 20f;
    [Tooltip("Thời gian hit stop riêng khi hitbox chạm mục tiêu ở pha tiếp đất.")]
    [SerializeField, Min(0f)] private float landingHitStopDuration = 0.03f;
    [SerializeField] private LayerMask targetLayers = ~0;

    [Header("Dunk và lực hất khi chạm đất")]
    [SerializeField] private CrowdControlEffect landingLaunch = new CrowdControlEffect
    {
        motionType = CrowdControlMotionType.Arc,
        horizontalDistance = 2.5f,
        verticalDistance = -1f,
        arcHeight = 2.25f,
        arcPeakProgress = 0.45f,
        motionDuration = 0.38f,
        actionLockDuration = 0.45f
    };

    [Header("Animation")]
    [Tooltip("Clip Start Up chạy trong lúc nhân vật hãm trên không.")]
    [SerializeField] private AnimationClip helmBreakerStartUpAnimation;
    [Tooltip("Clip Fall chạy lặp lại trong lúc nhân vật bổ xuống.")]
    [SerializeField] private AnimationClip helmBreakerFallAnimation;
    [Tooltip("Clip Helm Breaker end, thường chỉ có một frame.")]
    [SerializeField] private AnimationClip helmBreakerEndAnimation;
    [Tooltip("Thời gian Start Up dùng khi chưa gán clip.")]
    [SerializeField, Min(0.01f)] private float startUpFallbackDuration = 0.35f;
    [Tooltip("Thời gian End dùng khi chưa gán clip.")]
    [SerializeField, Min(0.01f)] private float endFallbackDuration = 0.08f;
    [Tooltip("Animator nhân vật; nếu bỏ trống, script tự tìm trong Player.")]
    [SerializeField] private Animator characterAnimator;

    [Header("Sound")]
    [Tooltip("Âm thanh phát khi Helm Breaker bắt đầu kéo mục tiêu.")]
    [SerializeField] private EventReference pullSoundEvent;
    [Tooltip("Âm thanh phát khi Helm Breaker chạm đất.")]
    [SerializeField] private EventReference landingSoundEvent;

    [Header("Effect (để gắn prefab sau)")]
    [SerializeField] private GameObject landingEffectPrefab;
    [SerializeField] private Transform effectSpawnPoint;

    private readonly List<Collider2D> hitboxColliders = new List<Collider2D>(4);
    private readonly List<Collider2D> overlapResults = new List<Collider2D>(16);
    private readonly List<CapturedTarget> capturedTargets = new List<CapturedTarget>(4);
    private readonly HashSet<int> capturedTargetIds = new HashSet<int>();
    private readonly List<LandingTarget> landingTargets = new List<LandingTarget>(4);
    private readonly HashSet<int> landingTargetIds = new HashSet<int>();

    private Rigidbody2D body;
    private CameraImpulseShake cameraShake;
    private ActionController actionController;
    private Animator animator;
    private ContactFilter2D targetFilter;
    private PlayableGraph animationGraph;
    private AnimationClipPlayable animationPlayable;
    private AnimationClip activeAnimationClip;
    private bool animationGraphHitStopPaused;
    private double[] animationGraphRootSpeeds;
    private Phase phase;
    private bool actionActive;
    private long styleMoveUseId;
    private bool startUpAnimationFrozen;
    private bool hitboxStarted;
    private bool loopActiveAnimation;
    private bool warnedMissingStartUpAnimation;
    private bool warnedMissingFallAnimation;
    private bool warnedMissingEndAnimation;
    private float originalGravityScale = 1f;
    private CollisionDetectionMode2D originalCollisionDetectionMode;
    private float facingDirection = 1f;
    private float slowFallElapsed;
    private float hitboxStartElapsed;
    private float startUpAnimationElapsed;
    private float activeAnimationDuration;
    private float loopAnimationElapsed;
    private float landingAnimationElapsed;
    private int landingAnimationStartedFrame = -1;
    private int landingAnimationCompletionFrame = -1;
    private int startedFrame = -1;

    public bool IsActive => actionActive;
    public bool StartedThisFrame => actionActive && startedFrame == Time.frameCount;

    private void Awake()
    {
        body = GetComponent<Rigidbody2D>();
        cameraShake = GetComponent<CameraImpulseShake>();
        actionController = GetComponent<ActionController>();
        animator = characterAnimator != null ? characterAnimator : GetComponentInChildren<Animator>(true);

        if (landingLaunch == null)
        {
            landingLaunch = new CrowdControlEffect();
        }
        landingLaunch.type = CrowdControlType.Dunk;

        targetFilter = new ContactFilter2D();
        targetFilter.SetLayerMask(~0);
        targetFilter.useTriggers = true;

        if (hitbox != null)
        {
            hitboxColliders.AddRange(hitbox.GetComponentsInChildren<Collider2D>(true));
            hitbox.SetActive(false);
        }
    }

    private void OnEnable()
    {
        if (actionController == null)
        {
            actionController = GetComponent<ActionController>();
        }

        if (actionController != null)
        {
            actionController.ActionStarted += OnActionStarted;
        }
    }

    private void OnActionStarted(string actionName)
    {
        if (actionName == nameof(PlayerHelmBreaker))
        {
            return;
        }

        if (actionController != null)
        {
            // A repeated E press during Helm Breaker must not sit in the shared
            // action buffer and interfere with Streak after landing.
            actionController.ClearBufferedActionRequest(nameof(PlayerHelmBreaker));
        }

        if (actionActive)
        {
            CancelHelmBreaker();
        }
    }

    /// <summary>Receives the shared E/Streak action and routes airborne presses here.</summary>
    public void OnStreak(InputValue value)
    {
        if (HitReceiver.IsHitStopped(this))
        {
            return;
        }

        OnHelmBreaker(value);
    }

    /// <summary>Compatibility callback for scenes that still bind HelmBreaker directly.</summary>
    public void OnHelmBreaker(InputValue value)
    {
        if (HitReceiver.IsHitStopped(this))
        {
            return;
        }

        if (!value.isPressed || actionController == null || actionController.IsGrounded || actionActive)
        {
            return;
        }

        RequestStart();
    }

    private void Update()
    {
        HitReceiver.UpdatePlayableGraphHitStop(
            this,
            animationGraph,
            ref animationGraphHitStopPaused,
            ref animationGraphRootSpeeds);
        if (HitReceiver.IsHitStopped(this))
        {
            return;
        }

        if (!actionActive)
        {
            return;
        }

        if (actionController == null || actionController.CurrentActionName != nameof(PlayerHelmBreaker))
        {
            CancelHelmBreaker();
            return;
        }

        if (loopActiveAnimation && animationPlayable.IsValid() && activeAnimationClip != null &&
            activeAnimationClip.length > 0f)
        {
            loopAnimationElapsed += Time.deltaTime;
            animationPlayable.SetTime(loopAnimationElapsed % activeAnimationClip.length);
        }

        if (phase == Phase.SlowFall || phase == Phase.Dive)
        {
            // Reassert ownership in case another attack disabled the collider.
            if (hitboxStarted)
            {
                SetHitboxActive(true);
            }
            startUpAnimationElapsed += Time.deltaTime;
            if (!startUpAnimationFrozen && startUpAnimationElapsed >= activeAnimationDuration)
            {
                FreezeStartUpAnimation();
            }

            if (actionController.IsGrounded && body.linearVelocity.y <= 0.1f)
            {
                BeginLandingEnd();
            }
        }
        else if (phase == Phase.LandingEnd)
        {
            // BeginLandingEnd can run from FixedUpdate before this Update.
            // Keep the end clip alive through the first rendered frame before
            // counting its playback duration toward completion.
            if (Time.frameCount <= landingAnimationStartedFrame)
            {
                return;
            }

            landingAnimationElapsed += Time.deltaTime;
            if (landingAnimationElapsed >= activeAnimationDuration)
            {
                // Leave the graph alive for a full rendered frame at/after
                // the clip end so the last end pose is visible before Streak
                // can take over the Animator.
                if (landingAnimationCompletionFrame < 0)
                {
                    landingAnimationCompletionFrame = Time.frameCount;
                    if (animationPlayable.IsValid() && activeAnimationClip != null)
                    {
                        float frameDuration = 1f / Mathf.Max(1f, activeAnimationClip.frameRate);
                        animationPlayable.SetTime(
                            Mathf.Max(0f, activeAnimationClip.length - frameDuration));
                        animationPlayable.SetSpeed(0d);
                    }

                    return;
                }

                if (Time.frameCount > landingAnimationCompletionFrame)
                {
                    FinishHelmBreaker();
                }
            }
        }
    }

    private void FixedUpdate()
    {
        if (HitReceiver.IsHitStopped(this))
        {
            return;
        }

        if (!actionActive)
        {
            return;
        }

        body.gravityScale = 0f;

        if (phase == Phase.LandingEnd)
        {
            body.linearVelocity = Vector2.zero;
            return;
        }

        if (!hitboxStarted)
        {
            hitboxStartElapsed += Time.fixedDeltaTime;
            if (hitboxStartElapsed >= hitboxStartDelay)
            {
                hitboxStarted = true;
            }
        }

        SetHitboxActive(hitboxStarted);

        if (actionController.IsGrounded && body.linearVelocity.y <= 0.1f)
        {
            // The player can reach the floor on the first physics step after Q.
            // Take one last overlap sample before shutting down the hitbox so a
            // target touching it on that frame is still captured and launched.
            if (hitboxStarted)
            {
                ScanHitboxAndCaptureTargets();
                FollowCapturedTargets();
            }
            BeginLandingEnd();
            return;
        }

        if (phase == Phase.SlowFall)
        {
            slowFallElapsed += Time.fixedDeltaTime;
            body.linearVelocity = new Vector2(0f, -slowFallSpeed);

            if (hitboxStarted)
            {
                ScanHitboxAndCaptureTargets();
                FollowCapturedTargets();
            }

            float requiredSlowFallDuration = Mathf.Max(slowFallDuration, activeAnimationDuration);
            if (slowFallElapsed >= requiredSlowFallDuration && startUpAnimationFrozen)
            {
                phase = Phase.Dive;
                PlayAnimation(helmBreakerFallAnimation, 0.01f,
                    ref warnedMissingFallAnimation, loop: true);
            }

            return;
        }

        if (phase == Phase.Dive)
        {
            // Set a fixed vertical velocity every physics tick: there is no
            // acceleration ramp and no horizontal movement during the dive.
            body.linearVelocity = new Vector2(0f, -diveSpeed);
            if (hitboxStarted)
            {
                ScanHitboxAndCaptureTargets();
                FollowCapturedTargets();
            }
        }
    }

    private ActionRequestResult RequestStart()
    {
        if (actionController == null)
        {
            return ActionRequestResult.Rejected;
        }

        return actionController.RequestActionWithBuffer(
            nameof(PlayerHelmBreaker),
            actionPriority,
            inputBufferDuration,
            IsHelmBreakerRequestValid,
            CanStartHelmBreakerNow,
            TryStartImmediately);
    }

    private bool IsHelmBreakerRequestValid()
    {
        return isActiveAndEnabled && actionController != null && !actionController.IsGrounded;
    }

    private bool CanStartHelmBreakerNow()
    {
        return IsHelmBreakerRequestValid() && !actionActive;
    }

    private bool TryStartImmediately()
    {
        if (!CanStartHelmBreakerNow())
        {
            return false;
        }

        if (!actionController.RequestAction(nameof(PlayerHelmBreaker), actionPriority, lockMovement))
        {
            return false;
        }

        actionActive = true;
        styleMoveUseId = StyleRankSystem.NextMoveUseId();
        startedFrame = Time.frameCount;
        phase = Phase.SlowFall;
        startUpAnimationFrozen = false;
        facingDirection = Mathf.Sign(transform.localScale.x);
        if (Mathf.Approximately(facingDirection, 0f))
        {
            facingDirection = 1f;
        }

        originalGravityScale = body.gravityScale;
        originalCollisionDetectionMode = body.collisionDetectionMode;
        body.collisionDetectionMode = CollisionDetectionMode2D.Continuous;
        slowFallElapsed = 0f;
        hitboxStartElapsed = 0f;
        hitboxStarted = false;
        startUpAnimationElapsed = 0f;
        landingAnimationElapsed = 0f;
        capturedTargets.Clear();
        capturedTargetIds.Clear();
        landingTargets.Clear();
        landingTargetIds.Clear();
        body.gravityScale = 0f;
        body.linearVelocity = new Vector2(0f, -slowFallSpeed);
        SetHitboxActive(false);
        PlayHelmBreakerSound(pullSoundEvent);
        PlayAnimation(helmBreakerStartUpAnimation, startUpFallbackDuration,
            ref warnedMissingStartUpAnimation);
        return true;
    }

    private void BeginLandingEnd()
    {
        if (!actionActive || phase == Phase.LandingEnd)
        {
            return;
        }

        if (hitbox != null)
        {
            // A fast dive may reach the floor before the startup delay enables
            // the hitbox. Still resolve the landing hitbox at ground contact.
            SetHitboxActive(true);
            CollectLandingTargets();
            cameraShake?.Play(CameraImpulseShake.ShakeType.HelmBreakerLanding);
        }

        phase = Phase.LandingEnd;
        body.gravityScale = 0f;
        body.linearVelocity = Vector2.zero;
        SetHitboxActive(false);
        PlayHelmBreakerSound(landingSoundEvent);
        ReleaseCapturedTargets();
        LaunchLandingTargets();
        SpawnLandingEffect();

        landingAnimationElapsed = 0f;
        landingAnimationStartedFrame = Time.frameCount;
        landingAnimationCompletionFrame = -1;
        PlayAnimation(helmBreakerEndAnimation, endFallbackDuration,
            ref warnedMissingEndAnimation);
    }

    private void ScanHitboxAndCaptureTargets()
    {
        for (int i = 0; i < hitboxColliders.Count; i++)
        {
            Collider2D source = hitboxColliders[i];
            if (source == null || !source.enabled || !source.gameObject.activeInHierarchy)
            {
                continue;
            }

            overlapResults.Clear();
            source.Overlap(targetFilter, overlapResults);
            for (int overlapIndex = 0; overlapIndex < overlapResults.Count; overlapIndex++)
            {
                Collider2D other = overlapResults[overlapIndex];
                Rigidbody2D targetBody = other != null ? other.attachedRigidbody : null;
                if (targetBody == null || targetBody == body ||
                    targetBody.bodyType != RigidbodyType2D.Dynamic ||
                    !capturedTargetIds.Add(targetBody.GetInstanceID()))
                {
                    continue;
                }

                bool isStartupPhase = phase == Phase.SlowFall;
                if (isStartupPhase && targetBody.position.y <= body.position.y)
                {
                    capturedTargetIds.Remove(targetBody.GetInstanceID());
                    continue;
                }

                CrowdControl crowdControl = targetBody.GetComponent<CrowdControl>();
                if (crowdControl == null)
                {
                    crowdControl = other.GetComponentInParent<CrowdControl>();
                }

                if (crowdControl == null)
                {
                    crowdControl = targetBody.GetComponentInParent<CrowdControl>();
                }

                if (crowdControl == null || !crowdControl.TryBeginGrabControl(this))
                {
                    capturedTargetIds.Remove(targetBody.GetInstanceID());
                    continue;
                }

                HitReceiver targetReceiver = crowdControl.GetComponent<HitReceiver>();
                if (targetReceiver != null)
                {
                    // Start the Dunk reaction once on capture; hold its final
                    // frame through the grab until crowd control ends.
                    targetReceiver.ReceiveHit(new HitInfo(
                        null,
                        0,
                        0f,
                        facingDirection,
                        landingLaunch,
                        attackHitbox: source,
                        targetCenter: other.bounds.center,
                        suppressHitSound: true,
                        suppressOnHitVfx: true,
                        reactionAnimationOverride: targetDunkReaction,
                        holdReactionUntilCrowdControlEnds: true));
                }

                Vector2 hitboxOffset = targetBody.position - (Vector2)hitbox.transform.position;
                if (isStartupPhase)
                {
                    // During startup, align a higher target with the player's Y
                    // while preserving its horizontal offset from the hitbox.
                    hitboxOffset.y = body.position.y - hitbox.transform.position.y;
                }

                capturedTargets.Add(new CapturedTarget
                {
                    Body = targetBody,
                    CrowdControl = crowdControl,
                    HitboxOffset = hitboxOffset
                });
            }
        }
    }

    private void CollectLandingTargets()
    {
        landingTargets.Clear();
        landingTargetIds.Clear();

        for (int i = 0; i < hitboxColliders.Count; i++)
        {
            Collider2D source = hitboxColliders[i];
            if (source == null || !source.enabled || !source.gameObject.activeInHierarchy)
            {
                continue;
            }

            overlapResults.Clear();
            source.Overlap(targetFilter, overlapResults);
            for (int overlapIndex = 0; overlapIndex < overlapResults.Count; overlapIndex++)
            {
                Collider2D other = overlapResults[overlapIndex];
                if (other == null)
                {
                    continue;
                }

                if (!HitReceiver.TryFindAttackTarget(
                        other,
                        body,
                        targetLayers,
                        out HitReceiver hitReceiver,
                        out Rigidbody2D targetBody,
                        out int targetId) ||
                    !landingTargetIds.Add(targetId))
                {
                    continue;
                }

                landingTargets.Add(new LandingTarget
                {
                    Body = targetBody,
                    Receiver = hitReceiver,
                    AttackHitbox = source,
                    TargetCenter = other.bounds.center,
                    WasCapturedDuringHelmBreaker = capturedTargetIds.Contains(targetId)
                });
            }
        }
    }

    private void LaunchLandingTargets()
    {
        for (int i = 0; i < landingTargets.Count; i++)
        {
            LandingTarget target = landingTargets[i];
            if (target.Receiver != null && target.Receiver.isActiveAndEnabled)
            {
                bool wasCapturedDuringHelmBreaker = target.WasCapturedDuringHelmBreaker;
                target.Receiver.ReceiveHit(new HitInfo(
                    gameObject,
                    landingDamage,
                    landingPoiseDamage,
                    facingDirection,
                    landingLaunch,
                    1f,
                    landingHitStopDuration,
                    target.AttackHitbox,
                    target.TargetCenter,
                    suppressReactionAnimation: wasCapturedDuringHelmBreaker,
                    treatTargetAsAirborne: wasCapturedDuringHelmBreaker,
                    styleMoveId: nameof(PlayerHelmBreaker),
                    styleMoveUseId: styleMoveUseId));
            }
        }

        landingTargets.Clear();
        landingTargetIds.Clear();
    }

    private void FollowCapturedTargets()
    {
        if (hitbox == null || HitReceiver.IsHitStopped(this))
        {
            return;
        }

        // MovePosition is queued before physics integrates the player's velocity.
        // Predict the hitbox's next physics position so grabbed targets stay flush
        // with it instead of trailing one fixed step behind during the fast dive.
        Vector2 hitboxPosition = (Vector2)hitbox.transform.position +
                                 body.linearVelocity * Time.fixedDeltaTime;
        for (int i = capturedTargets.Count - 1; i >= 0; i--)
        {
            CapturedTarget target = capturedTargets[i];
            if (target.Body == null || target.CrowdControl == null ||
                !target.CrowdControl.SetGrabControlPosition(
                    this, hitboxPosition + target.HitboxOffset))
            {
                capturedTargets.RemoveAt(i);
            }
        }
    }

    private void ReleaseCapturedTargets()
    {
        for (int i = capturedTargets.Count - 1; i >= 0; i--)
        {
            CapturedTarget target = capturedTargets[i];
            if (target.CrowdControl == null || !target.CrowdControl.isActiveAndEnabled)
            {
                continue;
            }

            target.CrowdControl.EndGrabControl(this, Vector2.zero);
        }

        capturedTargets.Clear();
        capturedTargetIds.Clear();
    }

    private void SetHitboxActive(bool active)
    {
        if (hitbox != null && hitbox.activeSelf != active)
        {
            hitbox.SetActive(active);
        }
    }

    private void PlayAnimation(
        AnimationClip clip,
        float fallbackDuration,
        ref bool warnedMissingAnimation,
        bool loop = false)
    {
        StopAnimationPlayback();
        activeAnimationClip = clip;
        loopActiveAnimation = loop && clip != null && clip.length > 0f;
        loopAnimationElapsed = 0f;
        activeAnimationDuration = clip != null && clip.length > 0f
            ? clip.length
            : Mathf.Max(0.01f, fallbackDuration);

        if (animator == null || !animator.isActiveAndEnabled)
        {
            WarnMissingAnimationOnce(ref warnedMissingAnimation);
            return;
        }

        if (clip != null)
        {
            animationGraph = PlayableGraph.Create($"PlayerHelmBreaker_{clip.name}");
            animationGraph.SetTimeUpdateMode(DirectorUpdateMode.GameTime);
            animationPlayable = AnimationClipPlayable.Create(animationGraph, clip);
            animationPlayable.SetApplyFootIK(false);
            animationPlayable.SetApplyPlayableIK(false);
            if (loopActiveAnimation)
            {
                animationPlayable.SetSpeed(0d);
            }

            AnimationPlayableOutput output = AnimationPlayableOutput.Create(
                animationGraph, "PlayerHelmBreaker", animator);
            output.SetSourcePlayable(animationPlayable);
            animationGraph.Play();
            return;
        }

        WarnMissingAnimationOnce(ref warnedMissingAnimation);
    }

    private void FreezeStartUpAnimation()
    {
        startUpAnimationFrozen = true;
        if (animationGraph.IsValid() && animationPlayable.IsValid())
        {
            if (activeAnimationClip != null)
            {
                float frameDuration = 1f / Mathf.Max(1f, activeAnimationClip.frameRate);
                animationPlayable.SetTime(Mathf.Max(0f, activeAnimationClip.length - frameDuration));
            }

            animationPlayable.SetSpeed(0d);
        }
    }

    private void StopAnimationPlayback()
    {
        if (animationGraph.IsValid())
        {
            animationGraph.Destroy();
        }

        activeAnimationClip = null;
        loopActiveAnimation = false;
        loopAnimationElapsed = 0f;
    }

    private void WarnMissingAnimationOnce(ref bool warned)
    {
        if (warned)
        {
            return;
        }

        warned = true;
        Debug.LogWarning(
            "PlayerHelmBreaker: Chưa gán animation clip cho pha Helm Breaker này trong Inspector.",
            this);
    }

    private bool HasAnimatorState(string stateName)
    {
        if (animator == null || string.IsNullOrWhiteSpace(stateName))
        {
            return false;
        }

        return animator.HasState(0, Animator.StringToHash(stateName)) ||
               animator.HasState(0, Animator.StringToHash($"Base Layer.{stateName}"));
    }

    private void SpawnLandingEffect()
    {
        if (landingEffectPrefab == null)
        {
            return;
        }

        Vector3 spawnPosition = effectSpawnPoint != null
            ? effectSpawnPoint.position
            : transform.position;
        Instantiate(landingEffectPrefab, spawnPosition, Quaternion.identity);
    }

    private void PlayHelmBreakerSound(EventReference soundEvent)
    {
        if (!soundEvent.IsNull)
        {
            RuntimeManager.PlayOneShot(soundEvent, transform.position);
        }
    }

    private void FinishHelmBreaker()
    {
        CleanupHelmBreaker(true);
        PlayAnimatorState(actionController != null && actionController.IsGrounded ? "Idle" : "Fall");
    }

    private void CancelHelmBreaker()
    {
        CleanupHelmBreaker(false);
        if (actionController == null || actionController.CurrentActionName == "Idle")
        {
            PlayAnimatorState(actionController != null && actionController.IsGrounded ? "Idle" : "Fall");
        }
    }

    private void CleanupHelmBreaker(bool completed)
    {
        SetHitboxActive(false);
        ReleaseCapturedTargets();
        StopAnimationPlayback();

        if (body != null)
        {
            body.gravityScale = originalGravityScale;
            body.collisionDetectionMode = originalCollisionDetectionMode;
            body.linearVelocity = new Vector2(0f, completed ? 0f : body.linearVelocity.y);
        }

        if (actionController != null)
        {
            actionController.ClearBufferedActionRequest(nameof(PlayerHelmBreaker));
            actionController.ClearAction(nameof(PlayerHelmBreaker));
        }

        actionActive = false;
        phase = Phase.None;
        startUpAnimationFrozen = false;
        landingTargets.Clear();
        landingTargetIds.Clear();
        landingAnimationStartedFrame = -1;
        landingAnimationCompletionFrame = -1;
    }

    private void PlayAnimatorState(string stateName)
    {
        if (animator != null && animator.isActiveAndEnabled && HasAnimatorState(stateName))
        {
            animator.Play(Animator.StringToHash($"Base Layer.{stateName}"), 0, 0f);
        }
    }

    private void OnDisable()
    {
        if (actionController != null)
        {
            actionController.ActionStarted -= OnActionStarted;
            actionController.ClearBufferedActionRequest(nameof(PlayerHelmBreaker));
        }

        if (actionActive)
        {
            CleanupHelmBreaker(false);
        }
        else
        {
            SetHitboxActive(false);
            StopAnimationPlayback();
        }
    }

    private void OnValidate()
    {
        inputBufferDuration = Mathf.Max(0f, inputBufferDuration);
        hitboxStartDelay = Mathf.Max(0f, hitboxStartDelay);
        landingDamage = Mathf.Max(0, landingDamage);
        landingPoiseDamage = Mathf.Max(0f, landingPoiseDamage);
        landingHitStopDuration = Mathf.Max(0f, landingHitStopDuration);
        slowFallDuration = Mathf.Max(0f, slowFallDuration);
        slowFallSpeed = Mathf.Max(0f, slowFallSpeed);
        diveSpeed = Mathf.Max(0.01f, diveSpeed);
        startUpFallbackDuration = Mathf.Max(0.01f, startUpFallbackDuration);
        endFallbackDuration = Mathf.Max(0.01f, endFallbackDuration);

        if (landingLaunch == null)
        {
            landingLaunch = new CrowdControlEffect();
        }

        landingLaunch.type = CrowdControlType.Dunk;
        landingLaunch.motionType = CrowdControlMotionType.Arc;
        landingLaunch.arcPeakProgress = Mathf.Clamp(landingLaunch.arcPeakProgress, 0.01f, 0.99f);
    }
}

