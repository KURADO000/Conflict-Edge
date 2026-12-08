using System;
using System.Collections.Generic;
using FMODUnity;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.InputSystem;
using UnityEngine.Playables;

[DefaultExecutionOrder(30)]
[DisallowMultipleComponent]
[RequireComponent(typeof(Rigidbody2D))]
[RequireComponent(typeof(ActionController))]
public sealed class PlayerStreak : MonoBehaviour
{
    private const int HitCount = 2;

    private enum AttackPhase
    {
        None,
        Dash,
        Slash
    }

    [Serializable]
    private sealed class HitData
    {
        [Header("Animation")]
        [Tooltip("Animation lướt của hit này.")]
        public AnimationClip dashAnimation;

        [Tooltip("Animation chém tại cuối quãng lướt của hit này.")]
        public AnimationClip slashAnimation;

        [Tooltip("Thời gian chém dự phòng khi chưa gán clip hoặc Animator không khả dụng.")]
        [Min(0.01f)]
        public float slashFallbackDuration = 0.35f;

        [Header("Combo Timing")]
        [Tooltip("Thời gian tối thiểu giữa hai lần bấm Streak; input sớm được buffer tới hết cooldown.")]
        [Min(0f)]
        public float cooldown = 0.35f;

        [Tooltip("Khoảng nhận input nối đòn sau cooldown.")]
        [Min(0f)]
        public float comboWindow = 0.8f;

        [Header("Dash")]
        [Tooltip("Khoảng cách lướt theo hướng nhân vật đang quay.")]
        [Min(0f)]
        public float dashDistance = 2f;

        [Tooltip("Thời gian lướt tới điểm cuối, tính bằng giây.")]
        [Min(0f)]
        public float dashDuration = 0.12f;

        [Header("Slash Movement")]
        [Tooltip("Khoảng cách lướt thêm trong pha chém theo hướng nhân vật đang quay.")]
        [Min(0f)]
        public float slashMovementDistance = 0.35f;

        [Tooltip("Thời gian hoàn thành quãng lướt thêm kể từ khi bắt đầu pha chém.")]
        [Min(0f)]
        public float slashMovementDuration = 0.1f;

        [Header("Hitbox")]
        [Tooltip("Hitbox bật trong pha chém. Hai hit có thể dùng chung hitbox.")]
        public GameObject hitbox;

        [Tooltip("Độ trễ từ đầu pha chém đến lúc bật hitbox.")]
        [Min(0f)]
        public float hitboxStartDelay = 0.05f;

        [Tooltip("Thời gian hitbox được bật.")]
        [Min(0f)]
        public float hitboxDuration = 0.12f;

        [Header("Hit Reaction")]
        [Tooltip("Kiểu phản ứng được gửi tới mục tiêu khi hit này trúng.")]
        public CrowdControlType hitReactionType = CrowdControlType.Light;

        [Header("Damage")]
        [Min(0)]
        public int damage = 10;

        [Tooltip("Chỉ lưu thông số cho hệ thống poise sau này, chưa được xử lý.")]
        [Min(0f)]
        public float poiseDamage;

        [Header("Hit Stop")]
        [Tooltip("Thời gian dừng game khi hit này trúng mục tiêu.")]
        [Min(0f)]
        public float hitStopDuration = 0.03f;

        [Header("Pull")]
        [Tooltip("Khoảng kéo mục tiêu về phía nhân vật khi hitbox trúng.")]
        [Min(0f)]
        public float pullDistance = 1.2f;

        [Tooltip("Thời gian kéo mục tiêu về phía nhân vật.")]
        [Min(0f)]
        public float pullDuration = 0.18f;
    }

    [Header("Two-hit Combo")]
    [Tooltip("Hit 1 rồi hit 2. Mỗi hit có animation lướt và animation chém riêng.")]
    [SerializeField] private HitData[] hits = new HitData[HitCount];

    [Tooltip("Thời gian giữ input Streak khi bấm sớm trong cooldown.")]
    [SerializeField, Min(0f)] private float inputBufferTime = 0.2f;

    [Tooltip("Thời gian giữ input khi một action cùng hoặc cao hơn priority đang chạy.")]
    [SerializeField, Min(0f)] private float blockedActionBufferTime = 0.5f;

    [Header("Action Priority")]
    [SerializeField] private int actionPriority = 30;
    [SerializeField] private bool lockMovement = true;

    [Header("Animator")]
    [Tooltip("Animator nhân vật; nếu bỏ trống, script tự tìm Animator trong Player.")]
    [SerializeField] private Animator characterAnimator;
    [SerializeField] private string idleAnimationState = "Idle";
    [SerializeField, Min(0f)] private float animationTransitionDuration = 0.03f;

    [Header("Audio")]
    [Tooltip("FMOD event phát khi bắt đầu pha lướt; dùng chung cho cả hai hit của Streak.")]
    [SerializeField] private EventReference dashSoundEvent;
    [Tooltip("FMOD event phát khi bắt đầu pha chém; dùng chung cho cả hai hit của Streak.")]
    [SerializeField] private EventReference slashSoundEvent;

    [Header("Crowd Control Targets")]
    [SerializeField] private LayerMask targetLayers = ~0;

    private readonly HashSet<int> hitTargetIds = new HashSet<int>();
    private readonly HashSet<string> warnedMissingAnimations = new HashSet<string>();
    private readonly List<Collider2D> overlapResults = new List<Collider2D>(16);
    private readonly Dictionary<GameObject, Collider2D[]> hitboxColliders =
        new Dictionary<GameObject, Collider2D[]>();

    private Rigidbody2D body;
    private ActionController actionController;
    private PlayerHelmBreaker helmBreaker;
    private Animator animator;
    private ContactFilter2D targetFilter;
    private PlayableGraph animationGraph;
    private HitData currentHit;
    private CrowdControlEffect[] pullEffects;
    private AttackPhase phase;
    private int currentHitIndex = -1;
    private long currentStyleMoveUseId;
    private float attackElapsed;
    private float dashElapsed;
    private float slashElapsed;
    private float slashMovementElapsed;
    private float bufferedInputRemaining;
    private float attackDirection = 1f;
    private bool comboRestartPending;
    private bool hasValidSlashAnimation;
    private bool hitboxIsActive;
    private bool animationGraphHitStopPaused;
    private double[] animationGraphRootSpeeds;
    private bool bufferedForHelmBreakerLanding;

    public bool IsAttacking { get; private set; }
    public int CurrentHitIndex => currentHitIndex;
    public int CurrentDamage { get; private set; }
    public float CurrentPoiseDamage { get; private set; }
    public GameObject CurrentHitbox => currentHit != null ? currentHit.hitbox : null;

    private void Awake()
    {
        EnsureHitSlots();
        body = GetComponent<Rigidbody2D>();
        actionController = GetComponent<ActionController>();
        helmBreaker = GetComponent<PlayerHelmBreaker>();
        animator = ResolveCharacterAnimator();

        targetFilter = new ContactFilter2D();
        targetFilter.SetLayerMask(~0);
        targetFilter.useTriggers = true;

        pullEffects = new CrowdControlEffect[hits.Length];
        foreach (HitData hit in hits)
        {
            if (hit == null || hit.hitbox == null)
            {
                continue;
            }

            if (!hitboxColliders.ContainsKey(hit.hitbox))
            {
                hitboxColliders.Add(hit.hitbox, hit.hitbox.GetComponentsInChildren<Collider2D>(true));
            }

            hit.hitbox.SetActive(false);
        }

        for (int i = 0; i < hits.Length; i++)
        {
            pullEffects[i] = new CrowdControlEffect
            {
                motionType = CrowdControlMotionType.Straight,
                motionDuration = Mathf.Max(0f, hits[i].pullDuration)
            };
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

    /// <summary>PlayerInput Send Messages callback for the grounded E/Streak action.</summary>
    public void OnStreak(InputValue value)
    {
        if (HitReceiver.IsHitStopped(this))
        {
            return;
        }

        if (!value.isPressed)
        {
            return;
        }

        if (helmBreaker != null && helmBreaker.IsActive)
        {
            if (!helmBreaker.StartedThisFrame)
            {
                // The first E press starts Helm Breaker. A later E press during
                // that move is saved until its landing/end animation completes.
                bufferedForHelmBreakerLanding = true;
            }

            return;
        }

        if (actionController != null && !actionController.IsGrounded)
        {
            bufferedForHelmBreakerLanding = false;
            bufferedInputRemaining = 0f;
            actionController.ClearBufferedActionRequest(nameof(PlayerStreak));
            return;
        }

        bufferedForHelmBreakerLanding = false;

        if (currentHit == null)
        {
            RequestGroundedStart();
            return;
        }

        HandleStreakInput();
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

        if (actionController != null && !actionController.IsGrounded)
        {
            bufferedInputRemaining = 0f;
            actionController.ClearBufferedActionRequest(nameof(PlayerStreak));

            if (bufferedForHelmBreakerLanding)
            {
                if (helmBreaker == null || !helmBreaker.IsActive)
                {
                    bufferedForHelmBreakerLanding = false;
                }

                return;
            }

            if (IsAttacking)
            {
                CancelStreak();
            }
            else if (currentHit != null)
            {
                FinishCombo();
            }

            return;
        }

        if (bufferedForHelmBreakerLanding)
        {
            // Helm Breaker keeps ownership through its end animation. Consume
            // the saved E only after that animation has completed.
            if (helmBreaker != null && helmBreaker.IsActive)
            {
                return;
            }

            // Helm Breaker keeps its action active until its end clip's last
            // frame has rendered, so the buffered Streak can start right after.
            bufferedForHelmBreakerLanding = false;
            if (currentHit == null && !IsAttacking)
            {
                RequestGroundedStart();
                return;
            }
        }

        if (currentHit == null)
        {
            return;
        }

        if (IsAttacking && actionController != null &&
            actionController.CurrentActionName != nameof(PlayerStreak))
        {
            CancelStreak();
            return;
        }

        attackElapsed += Time.deltaTime;

        if (bufferedInputRemaining > 0f)
        {
            bufferedInputRemaining -= Time.deltaTime;

            if (IsComboWindowOpen())
            {
                StartBufferedHit(GetNextHitIndex());
                return;
            }
        }

        if (!IsAttacking)
        {
            if (!IsComboChainActive())
            {
                FinishCombo();
            }

            return;
        }

        if (phase == AttackPhase.Slash)
        {
            slashElapsed += Time.deltaTime;
            UpdateHitbox();
            ScanHitboxForPull();

            if (HasSlashAnimationFinished())
            {
                FinishCurrentHit();
                if (!IsComboChainActive())
                {
                    FinishCombo();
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

        if (!IsAttacking || currentHit == null)
        {
            return;
        }

        if (phase == AttackPhase.Dash)
        {
            if (currentHit.dashDistance <= 0f || currentHit.dashDuration <= 0f)
            {
                BeginSlash();
                return;
            }

            float previousElapsed = dashElapsed;
            dashElapsed = Mathf.Min(dashElapsed + Time.fixedDeltaTime, currentHit.dashDuration);
            float timeRatio = (dashElapsed - previousElapsed) / currentHit.dashDuration;
            float distanceThisStep = currentHit.dashDistance * timeRatio;
            body.MovePosition(body.position + Vector2.right * (attackDirection * distanceThisStep));

            if (dashElapsed >= currentHit.dashDuration)
            {
                BeginSlash();
            }

            return;
        }

        if (phase != AttackPhase.Slash || currentHit.slashMovementDistance <= 0f ||
            currentHit.slashMovementDuration <= 0f || slashMovementElapsed >= currentHit.slashMovementDuration)
        {
            return;
        }

        float previousSlashMovementElapsed = slashMovementElapsed;
        slashMovementElapsed = Mathf.Min(
            slashMovementElapsed + Time.fixedDeltaTime,
            currentHit.slashMovementDuration);
        float slashTimeRatio =
            (slashMovementElapsed - previousSlashMovementElapsed) / currentHit.slashMovementDuration;
        float slashDistanceThisStep = currentHit.slashMovementDistance * slashTimeRatio;
        body.MovePosition(body.position + Vector2.right * (attackDirection * slashDistanceThisStep));
    }

    private void HandleStreakInput()
    {
        if (currentHit == null)
        {
            StartHit(0);
            return;
        }

        if (attackElapsed < currentHit.cooldown)
        {
            float timeUntilCooldownEnds = currentHit.cooldown - attackElapsed;
            bufferedInputRemaining = Mathf.Max(inputBufferTime, timeUntilCooldownEnds + Time.deltaTime);
            return;
        }

        if (IsComboWindowOpen())
        {
            StartHit(GetNextHitIndex());
        }
        else
        {
            StartHit(0);
        }
    }

    private bool StartBufferedHit(int hitIndex)
    {
        return actionController != null
            ? actionController.TryStartBufferedAction(() => StartHit(hitIndex), updateCurrentLockedFacing: true)
            : StartHit(hitIndex);
    }

    private void RequestGroundedStart()
    {
        if (actionController == null)
        {
            StartHit(0);
            return;
        }

        actionController.RequestActionWithBuffer(
            nameof(PlayerStreak),
            actionPriority,
            blockedActionBufferTime,
            IsStreakBufferValid,
            () => true,
            () => StartHit(0));
    }

    private int GetNextHitIndex()
    {
        if (comboRestartPending)
        {
            return 0;
        }

        return currentHitIndex == 0 ? 1 : 0;
    }

    private void OnActionStarted(string actionName)
    {
        if (HitReceiver.IsHitStopped(this))
        {
            return;
        }

        if (actionName == nameof(PlayerStreak))
        {
            return;
        }

        bufferedInputRemaining = 0f;

        if (IsAttacking && actionController != null &&
            actionController.CurrentActionName == nameof(PlayerStreak))
        {
            comboRestartPending = true;
            return;
        }

        if (IsAttacking)
        {
            CancelStreak();
        }
        else
        {
            FinishCombo();
        }
    }

    private bool IsStreakBufferValid()
    {
        return isActiveAndEnabled && actionController != null && actionController.IsGrounded &&
               !IsAttacking && currentHit == null;
    }

    private bool IsComboChainActive()
    {
        return currentHit != null && attackElapsed <= currentHit.cooldown + currentHit.comboWindow;
    }

    private bool IsComboWindowOpen()
    {
        if (currentHit == null)
        {
            return false;
        }

        return attackElapsed >= currentHit.cooldown &&
               attackElapsed <= currentHit.cooldown + currentHit.comboWindow;
    }

    private bool StartHit(int hitIndex)
    {
        if ((actionController != null && !actionController.IsGrounded) ||
            hits == null || hitIndex < 0 || hitIndex >= hits.Length)
        {
            return false;
        }

        bool continuingOwnedCombo = IsAttacking &&
            (actionController == null || actionController.CurrentActionName == nameof(PlayerStreak));

        if (!continuingOwnedCombo && actionController != null &&
            !actionController.RequestAction(nameof(PlayerStreak), actionPriority, lockMovement))
        {
            return false;
        }

        if (!continuingOwnedCombo)
        {
            currentStyleMoveUseId = StyleRankSystem.NextMoveUseId();
        }

        DisableAllHitboxes();
        currentHit = hits[hitIndex];
        currentHitIndex = hitIndex;
        phase = AttackPhase.Dash;
        hitTargetIds.Clear();
        attackElapsed = 0f;
        dashElapsed = 0f;
        slashElapsed = 0f;
        slashMovementElapsed = 0f;
        bufferedInputRemaining = 0f;
        comboRestartPending = false;
        hasValidSlashAnimation = false;
        IsAttacking = true;
        CurrentDamage = currentHit.damage;
        CurrentPoiseDamage = currentHit.poiseDamage;

        float facing = Mathf.Sign(transform.localScale.x);
        attackDirection = Mathf.Approximately(facing, 0f) ? 1f : facing;
        body.linearVelocity = new Vector2(0f, body.linearVelocity.y);

        PlayAnimation(currentHit.dashAnimation, hitIndex, "Dash");
        PlayStreakSound(dashSoundEvent);
        if (currentHit.dashDistance <= 0f || currentHit.dashDuration <= 0f)
        {
            BeginSlash();
        }

        return true;
    }

    private void BeginSlash()
    {
        if (!IsAttacking || currentHit == null || phase != AttackPhase.Dash)
        {
            return;
        }

        phase = AttackPhase.Slash;
        slashElapsed = 0f;
        slashMovementElapsed = 0f;
        hasValidSlashAnimation = PlayAnimation(currentHit.slashAnimation, currentHitIndex, "Slash");
        PlayStreakSound(slashSoundEvent);
    }

    private void PlayStreakSound(EventReference eventReference)
    {
        if (!eventReference.IsNull)
        {
            RuntimeManager.PlayOneShot(eventReference, transform.position);
        }
    }

    private bool HasSlashAnimationFinished()
    {
        if (!hasValidSlashAnimation || animator == null || !animator.isActiveAndEnabled ||
            currentHit.slashAnimation == null)
        {
            return slashElapsed >= Mathf.Max(0.01f, currentHit.slashFallbackDuration);
        }

        return slashElapsed >= Mathf.Max(0.01f, currentHit.slashAnimation.length);
    }

    private bool PlayAnimation(AnimationClip clip, int hitIndex, string phaseName)
    {
        StopAnimation();

        string animationKey = $"{hitIndex}:{phaseName}";
        if (clip == null)
        {
            if (warnedMissingAnimations.Add(animationKey))
            {
                Debug.LogWarning(
                    $"PlayerStreak: Chưa gán animation {phaseName} cho hit {hitIndex + 1}.",
                    this);
            }

            return false;
        }

        if (animator == null || !animator.isActiveAndEnabled)
        {
            if (warnedMissingAnimations.Add("Animator"))
            {
                Debug.LogWarning("PlayerStreak: Không tìm thấy Animator đang hoạt động trên nhân vật.", this);
            }

            return false;
        }

        animationGraph = PlayableGraph.Create($"PlayerStreak_{phaseName}_{clip.name}");
        animationGraph.SetTimeUpdateMode(DirectorUpdateMode.GameTime);
        AnimationClipPlayable playable = AnimationClipPlayable.Create(animationGraph, clip);
        playable.SetApplyFootIK(false);
        playable.SetApplyPlayableIK(false);

        AnimationPlayableOutput output = AnimationPlayableOutput.Create(
            animationGraph,
            "PlayerStreak",
            animator);
        output.SetSourcePlayable(playable);
        animationGraph.Play();
        return true;
    }

    private void StopAnimation()
    {
        if (animationGraph.IsValid())
        {
            animationGraph.Destroy();
        }
    }

    private Animator ResolveCharacterAnimator()
    {
        if (characterAnimator != null)
        {
            return characterAnimator;
        }

        Animator[] childAnimators = GetComponentsInChildren<Animator>(true);
        if (childAnimators.Length > 0)
        {
            return childAnimators[0];
        }

        Debug.LogWarning("PlayerStreak: Không tìm thấy Animator nhân vật. Hãy gán Animator vào ô Character Animator.", this);
        return null;
    }

    private void UpdateHitbox()
    {
        if (currentHit == null || currentHit.hitbox == null)
        {
            return;
        }

        bool shouldBeActive = currentHit.hitboxDuration > 0f &&
                              slashElapsed >= currentHit.hitboxStartDelay &&
                              slashElapsed < currentHit.hitboxStartDelay + currentHit.hitboxDuration;
        if (shouldBeActive != hitboxIsActive)
        {
            currentHit.hitbox.SetActive(shouldBeActive);
            hitboxIsActive = shouldBeActive;
        }
    }

    private void ScanHitboxForPull()
    {
        if (currentHit == null || currentHit.hitbox == null ||
            !currentHit.hitbox.activeInHierarchy ||
            !hitboxColliders.TryGetValue(currentHit.hitbox, out Collider2D[] sources))
        {
            return;
        }

        foreach (Collider2D source in sources)
        {
            if (source == null || !source.enabled || !source.gameObject.activeInHierarchy)
            {
                continue;
            }

            overlapResults.Clear();
            source.Overlap(targetFilter, overlapResults);

            foreach (Collider2D other in overlapResults)
            {
                if (!HitReceiver.TryFindAttackTarget(
                        other,
                        body,
                        targetLayers,
                        out HitReceiver hitReceiver,
                        out Rigidbody2D target,
                        out int targetId) ||
                    !hitTargetIds.Add(targetId))
                {
                    continue;
                }

                CrowdControlEffect pull = pullEffects[currentHitIndex];
                pull.type = currentHit.hitReactionType;
                pull.horizontalDistance = currentHit.pullDistance;
                pull.motionDuration = currentHit.pullDuration;
                Vector2 targetPosition = target != null ? target.position : other.bounds.center;
                float towardPlayer = Mathf.Sign(body.position.x - targetPosition.x);
                if (Mathf.Approximately(towardPlayer, 0f))
                {
                    towardPlayer = -attackDirection;
                }

                hitReceiver.ReceiveHit(new HitInfo(
                    gameObject,
                    currentHit.damage,
                    currentHit.poiseDamage,
                    towardPlayer,
                    pull,
                    1f,
                    currentHit.hitStopDuration,
                    source,
                    other.bounds.center,
                    styleMoveId: nameof(PlayerStreak),
                    styleMoveUseId: currentStyleMoveUseId));
            }
        }
    }

    private void FinishCurrentHit()
    {
        DisableAllHitboxes();
        StopAnimation();
        phase = AttackPhase.None;
        IsAttacking = false;
        CurrentDamage = 0;
        CurrentPoiseDamage = 0f;
        body.linearVelocity = new Vector2(0f, body.linearVelocity.y);

        if (actionController != null)
        {
            actionController.ClearAction(nameof(PlayerStreak));
        }

        PlayAnimatorState(idleAnimationState);
    }

    private void FinishCombo()
    {
        DisableAllHitboxes();
        currentHit = null;
        currentHitIndex = -1;
        phase = AttackPhase.None;
        comboRestartPending = false;
        CurrentDamage = 0;
        CurrentPoiseDamage = 0f;
        bufferedInputRemaining = 0f;
        bufferedForHelmBreakerLanding = false;
        hitTargetIds.Clear();
    }

    private void CancelStreak()
    {
        DisableAllHitboxes();
        StopAnimation();
        if (actionController != null &&
            actionController.CurrentActionName == nameof(PlayerStreak))
        {
            actionController.ClearAction(nameof(PlayerStreak));
        }

        IsAttacking = false;
        currentHit = null;
        currentHitIndex = -1;
        phase = AttackPhase.None;
        comboRestartPending = false;
        CurrentDamage = 0;
        CurrentPoiseDamage = 0f;
        bufferedInputRemaining = 0f;
        bufferedForHelmBreakerLanding = false;
        hitTargetIds.Clear();
    }

    private void PlayAnimatorState(string stateName)
    {
        if (animator == null || !animator.isActiveAndEnabled || string.IsNullOrWhiteSpace(stateName))
        {
            return;
        }

        int shortNameHash = Animator.StringToHash(stateName);
        int fullPathHash = Animator.StringToHash($"Base Layer.{stateName}");
        if (animator.HasState(0, shortNameHash) || animator.HasState(0, fullPathHash))
        {
            animator.CrossFadeInFixedTime(fullPathHash, animationTransitionDuration, 0, 0f);
        }
    }

    private void DisableAllHitboxes()
    {
        hitboxIsActive = false;
        if (hits == null)
        {
            return;
        }

        foreach (HitData hit in hits)
        {
            if (hit != null && hit.hitbox != null)
            {
                hit.hitbox.SetActive(false);
            }
        }
    }

    private void OnDisable()
    {
        if (actionController != null)
        {
            actionController.ActionStarted -= OnActionStarted;
            actionController.ClearBufferedActionRequest(nameof(PlayerStreak));
            actionController.ClearAction(nameof(PlayerStreak));
        }

        DisableAllHitboxes();
        StopAnimation();
        IsAttacking = false;
        currentHit = null;
        currentHitIndex = -1;
        phase = AttackPhase.None;
        comboRestartPending = false;
        CurrentDamage = 0;
        CurrentPoiseDamage = 0f;
        bufferedInputRemaining = 0f;
        bufferedForHelmBreakerLanding = false;
        hitTargetIds.Clear();
    }

    private void OnValidate()
    {
        EnsureHitSlots();
        inputBufferTime = Mathf.Max(0f, inputBufferTime);
        blockedActionBufferTime = Mathf.Max(0f, blockedActionBufferTime);
        animationTransitionDuration = Mathf.Max(0f, animationTransitionDuration);

        foreach (HitData hit in hits)
        {
            hit.slashFallbackDuration = Mathf.Max(0.01f, hit.slashFallbackDuration);
            hit.cooldown = Mathf.Max(0f, hit.cooldown);
            hit.comboWindow = Mathf.Max(0f, hit.comboWindow);
            hit.dashDistance = Mathf.Max(0f, hit.dashDistance);
            hit.dashDuration = Mathf.Max(0f, hit.dashDuration);
            hit.slashMovementDistance = Mathf.Max(0f, hit.slashMovementDistance);
            hit.slashMovementDuration = Mathf.Max(0f, hit.slashMovementDuration);
            hit.hitboxStartDelay = Mathf.Max(0f, hit.hitboxStartDelay);
            hit.hitboxDuration = Mathf.Max(0f, hit.hitboxDuration);
            hit.pullDistance = Mathf.Max(0f, hit.pullDistance);
            hit.pullDuration = Mathf.Max(0f, hit.pullDuration);
            hit.poiseDamage = Mathf.Max(0f, hit.poiseDamage);
        }
    }

    private void EnsureHitSlots()
    {
        if (hits == null)
        {
            hits = new HitData[HitCount];
        }
        else if (hits.Length != HitCount)
        {
            Array.Resize(ref hits, HitCount);
        }

        for (int i = 0; i < hits.Length; i++)
        {
            if (hits[i] == null)
            {
                hits[i] = new HitData();
            }
        }
    }
}

