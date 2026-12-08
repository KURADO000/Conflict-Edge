using System.Collections.Generic;
using FMODUnity;
using UnityEngine;
using UnityEngine.InputSystem;

[DefaultExecutionOrder(30)]
[DisallowMultipleComponent]
[RequireComponent(typeof(Rigidbody2D))]
[RequireComponent(typeof(ActionController))]
[RequireComponent(typeof(PlayerJump))]
public sealed class PlayerHighRollerAndRouletteSpin : MonoBehaviour
{
    private enum MoveType
    {
        None,
        HighRoller,
        RouletteSpin
    }

    [Header("Input Buffer (Q / Skill)")]
    [Tooltip("Giữ lệnh Q nếu nhân vật đang ở giữa một chiêu khác.")]
    [SerializeField, Min(0f)] private float inputBufferDuration = 0.5f;

    [Header("Roulette Spin Selection")]
    [Tooltip("Thời gian tính từ lúc Aerial Rave 2 hoặc 3 kết thúc để bấm Q chọn Roulette Spin.")]
    [SerializeField, Min(0f)] private float rouletteSelectionWindow = 0.1f;

    [Header("Action")]
    [SerializeField, Min(0)] private int actionPriority = 40;
    [SerializeField] private bool lockMovement = true;
    [Tooltip("Hệ số gravity trong lúc nhân vật nhích lên.")]
    [SerializeField, Range(0.001f, 1f)] private float aerialGravityBrakeMultiplier = 0.001f;

    [Header("Animator")]
    [SerializeField] private Animator characterAnimator;

    [Header("High Roller")]
    [Tooltip("State riêng cho High Roller; nếu chưa có, dùng state dự phòng bên dưới.")]
    [SerializeField] private string highRollerAnimationState = "High Roller";
    [SerializeField] private string highRollerFallbackAnimationState = "Aerial Attack 2";
    [SerializeField, Min(0.01f)] private float highRollerFallbackDuration = 0.45f;
    [SerializeField] private GameObject highRollerHitbox;
    [SerializeField, Min(0f)] private float highRollerRiseDistance = 0.65f;
    [SerializeField, Min(0f)] private float highRollerRiseDuration = 0.28f;
    [SerializeField, Min(0f)] private float highRollerHitboxStartTime = 0.1f;
    [SerializeField, Min(0f)] private float highRollerHitboxDuration = 0.12f;
    [SerializeField, Min(0)] private int highRollerDamage = 10;
    [SerializeField, Min(0f)] private float highRollerPoiseDamage = 10f;
    [Tooltip("Thời gian dừng game khi High Roller trúng mục tiêu.")]
    [SerializeField, Min(0f)] private float highRollerHitStopDuration = 0.03f;
    [SerializeField, Min(0f)] private float highRollerEnemyLaunchHeight = 0.9f;
    [SerializeField, Min(0f)] private float highRollerEnemyLaunchDuration = 0.22f;
    [Header("High Roller Hit Reaction")]
    [SerializeField] private CrowdControlType highRollerHitReactionType = CrowdControlType.Launch;
    [Tooltip("FMOD event phát ngay khi High Roller bắt đầu; Roulette Spin dùng chung event này và phát thêm lần hai.")]
    [SerializeField] private EventReference highRollerSoundEvent;
    [Tooltip("Thời gian chờ sau High Roller hoặc Roulette Spin trước khi dùng High Roller. Roulette Spin không bị khóa.")]
    [SerializeField, Min(0f)] private float highRollerCooldown = 0.5f;

    [Header("Roulette Spin")]
    [Tooltip("State riêng cho Roulette Spin; nếu chưa có, dùng state dự phòng bên dưới.")]
    [SerializeField] private string rouletteSpinAnimationState = "Roulette Spin";
    [SerializeField] private string rouletteSpinFallbackAnimationState = "Aerial Attack 3";
    [SerializeField, Min(0.01f)] private float rouletteSpinFallbackDuration = 0.65f;
    [SerializeField] private GameObject rouletteSpinHitbox;
    [SerializeField, Min(0f)] private float rouletteSpinRiseDistance = 0.8f;
    [SerializeField, Min(0f)] private float rouletteSpinRiseDuration = 0.38f;
    [SerializeField, Min(0f)] private float firstHitboxStartTime = 0.08f;
    [SerializeField, Min(0f)] private float firstHitboxDuration = 0.1f;
    [SerializeField, Min(0f)] private float secondHitboxStartTime = 0.28f;
    [SerializeField, Min(0f)] private float secondHitboxDuration = 0.1f;
    [SerializeField, Min(0)] private int rouletteSpinDamage = 10;
    [SerializeField, Min(0f)] private float rouletteSpinPoiseDamage = 10f;
    [Tooltip("Thời gian dừng game khi Roulette Spin trúng mục tiêu.")]
    [SerializeField, Min(0f)] private float rouletteSpinHitStopDuration = 0.03f;
    [SerializeField, Min(0f)] private float rouletteSpinEnemyLaunchHeight = 1.2f;
    [SerializeField, Min(0f)] private float rouletteSpinEnemyLaunchDuration = 0.26f;
    [Header("Roulette Spin Hit Reaction")]
    [SerializeField] private CrowdControlType rouletteSpinHitReactionType = CrowdControlType.Launch;
    [Header("Roulette Spin Vertical Pull Scaling")]
    [Tooltip("Hệ số độ cao hất địch khi địch ở thấp hơn người chơi đến mức Y này (enemy Y - player Y).")]
    [SerializeField, Min(0f)] private float rouletteSpinPullMultiplierAtLowest = 1.1f;
    [Tooltip("Hệ số độ cao hất địch khi địch ở cao hơn người chơi đến mức Y này (enemy Y - player Y).")]
    [SerializeField, Min(0f)] private float rouletteSpinPullMultiplierAtHighest = 0.5f;
    [Tooltip("Mốc Y tương đối thấp. Địch ở mức này hoặc thấp hơn dùng hệ số lớn nhất phía trên.")]
    [SerializeField] private float rouletteSpinLowestRelativeHeight = -1f;
    [Tooltip("Mốc Y tương đối cao. Địch ở mức này hoặc cao hơn dùng hệ số nhỏ nhất phía trên.")]
    [SerializeField] private float rouletteSpinHighestRelativeHeight = 1f;
    [Tooltip("Thời điểm phát lần hai của FMOD event, tính từ lúc Roulette Spin bắt đầu. Lần đầu phát ngay khi chiêu ra.")]
    [SerializeField, Min(0f)] private float rouletteSpinSecondSoundTime = 0.28f;

    [Header("Targets")]
    [SerializeField] private LayerMask targetLayers = ~0;

    private readonly Dictionary<GameObject, Collider2D[]> hitboxColliders =
        new Dictionary<GameObject, Collider2D[]>();
    private readonly List<Collider2D> overlapResults = new List<Collider2D>(16);
    private readonly HashSet<int> hitTargetIds = new HashSet<int>();
    private readonly HashSet<string> warnedMissingAnimationStates = new HashSet<string>();

    private Rigidbody2D body;
    private ActionController actionController;
    private PlayerJump playerJump;
    private PlayerAerialRave playerAerialRave;
    private CameraImpulseShake cameraShake;
    private Animator animator;
    private ContactFilter2D targetFilter;

    private MoveType activeMove;
    private long styleMoveUseId;
    private GameObject activeHitbox;
    private int activeHitWindow = -1;
    private bool actionActive;
    private bool hitboxIsActive;
    private float nextHighRollerTime;
    private float activeElapsed;
    private bool rouletteSpinSecondSoundPlayed;
    private float activeAnimationDuration;
    private float riseElapsed;
    private float activeRiseDistance;
    private float activeRiseDuration;
    private float firstWindowStart;
    private float firstWindowDuration;
    private float secondWindowStart;
    private float secondWindowDuration;
    private float activeEnemyLaunchHeight;
    private float activeEnemyLaunchDuration;

    public bool IsActive => actionActive;
    public bool IsRouletteSpinActive => actionActive && activeMove == MoveType.RouletteSpin;

    private void Awake()
    {
        body = GetComponent<Rigidbody2D>();
        actionController = GetComponent<ActionController>();
        playerJump = GetComponent<PlayerJump>();
        playerAerialRave = GetComponent<PlayerAerialRave>();
        cameraShake = GetComponent<CameraImpulseShake>();
        animator = characterAnimator != null ? characterAnimator : GetComponentInChildren<Animator>(true);

        targetFilter = new ContactFilter2D();
        targetFilter.SetLayerMask(~0);
        targetFilter.useTriggers = true;

        CacheHitbox(highRollerHitbox);
        CacheHitbox(rouletteSpinHitbox);
        DisableAllHitboxes();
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
        if (actionActive && actionName != nameof(PlayerHighRollerAndRouletteSpin))
        {
            CancelMove();
        }
    }

    /// <summary>PlayerInput Send Messages callback for the Q/Skill action.</summary>
    public void OnSkill(InputValue value)
    {
        if (HitReceiver.IsHitStopped(this))
        {
            return;
        }

        if (!value.isPressed || actionController == null || actionController.IsGrounded)
        {
            return;
        }

        MoveType selectedMove = ShouldUseRouletteSpin() ? MoveType.RouletteSpin : MoveType.HighRoller;
        ActionRequestResult result = actionController.RequestActionWithBuffer(
            nameof(PlayerHighRollerAndRouletteSpin),
            actionPriority,
            inputBufferDuration,
            () => IsHighRollerOrRouletteSpinRequestValid(selectedMove),
            () => CanStartHighRollerOrRouletteSpinNow(selectedMove),
            () => TryStartMove(selectedMove));

        if (result != ActionRequestResult.Buffered)
        {
            ClearBufferedInput();
        }
    }

    private void Update()
    {
        if (HitReceiver.IsHitStopped(this))
        {
            return;
        }

        if (!actionActive)
        {
            return;
        }

        if (actionController == null ||
            actionController.CurrentActionName != nameof(PlayerHighRollerAndRouletteSpin))
        {
            CancelMove();
            return;
        }

        activeElapsed += Time.deltaTime;
        UpdateMoveSound();
        UpdateHitboxWindow();

        bool riseFinished = activeRiseDuration <= 0f || riseElapsed >= activeRiseDuration;
        bool hitboxesFinished = activeElapsed >= GetLastHitWindowEnd();
        if (activeElapsed >= activeAnimationDuration && hitboxesFinished && riseFinished)
        {
            FinishMove();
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

        MovePlayerUpWithEaseOut();
        if (hitboxIsActive)
        {
            ScanHitbox();
        }
    }

    private bool IsHighRollerOrRouletteSpinRequestValid(MoveType move)
    {
        return isActiveAndEnabled && move != MoveType.None &&
               actionController != null && !actionController.IsGrounded;
    }

    private bool CanStartHighRollerOrRouletteSpinNow(MoveType move)
    {
        return IsHighRollerOrRouletteSpinRequestValid(move) && !actionActive &&
               (move != MoveType.HighRoller || HitReceiver.GetLocalTime(this) >= nextHighRollerTime);
    }

    private bool ShouldUseRouletteSpin()
    {
        if (playerAerialRave == null)
        {
            return false;
        }

        if (playerAerialRave.IsAttacking)
        {
            return IsAerialRaveTwoOrThree(playerAerialRave.CurrentAttackIndex);
        }

        return IsAerialRaveTwoOrThree(playerAerialRave.LastCompletedAttackIndex) &&
               HitReceiver.GetLocalTime(this) - playerAerialRave.LastCompletedAttackTime <= rouletteSelectionWindow;
    }

    private bool IsAerialRaveTwoOrThree(int zeroBasedIndex)
    {
        return zeroBasedIndex == 1 || zeroBasedIndex == 2;
    }

    private bool TryStartMove(MoveType move)
    {
        if (move == MoveType.None ||
            (move == MoveType.HighRoller && HitReceiver.GetLocalTime(this) < nextHighRollerTime) ||
            actionActive || actionController == null ||
            actionController.IsGrounded ||
            !actionController.RequestAction(nameof(PlayerHighRollerAndRouletteSpin), actionPriority, lockMovement))
        {
            return false;
        }

        if (playerJump == null || !playerJump.BeginAerialAttack(aerialGravityBrakeMultiplier))
        {
            actionController.ClearAction(nameof(PlayerHighRollerAndRouletteSpin));
            return false;
        }

        activeMove = move;
        styleMoveUseId = StyleRankSystem.NextMoveUseId();
        actionActive = true;
        activeElapsed = 0f;
        rouletteSpinSecondSoundPlayed = false;
        riseElapsed = 0f;
        activeHitWindow = -1;
        hitTargetIds.Clear();
        DisableAllHitboxes();

        if (move == MoveType.RouletteSpin)
        {
            activeHitbox = rouletteSpinHitbox;
            activeRiseDistance = rouletteSpinRiseDistance;
            activeRiseDuration = rouletteSpinRiseDuration;
            firstWindowStart = firstHitboxStartTime;
            firstWindowDuration = firstHitboxDuration;
            secondWindowStart = secondHitboxStartTime;
            secondWindowDuration = secondHitboxDuration;
            activeEnemyLaunchHeight = rouletteSpinEnemyLaunchHeight;
            activeEnemyLaunchDuration = rouletteSpinEnemyLaunchDuration;
            PlayMoveAnimation(
                rouletteSpinAnimationState,
                rouletteSpinFallbackAnimationState,
                rouletteSpinFallbackDuration);
        }
        else
        {
            activeHitbox = highRollerHitbox;
            activeRiseDistance = highRollerRiseDistance;
            activeRiseDuration = highRollerRiseDuration;
            firstWindowStart = highRollerHitboxStartTime;
            firstWindowDuration = highRollerHitboxDuration;
            secondWindowStart = 0f;
            secondWindowDuration = 0f;
            activeEnemyLaunchHeight = highRollerEnemyLaunchHeight;
            activeEnemyLaunchDuration = highRollerEnemyLaunchDuration;
            PlayMoveAnimation(
                highRollerAnimationState,
                highRollerFallbackAnimationState,
                highRollerFallbackDuration);
        }

        PlayMoveSound();
        body.linearVelocity = new Vector2(0f, body.linearVelocity.y);
        return true;
    }

    private void UpdateMoveSound()
    {
        if (activeMove != MoveType.RouletteSpin || rouletteSpinSecondSoundPlayed ||
            activeElapsed < rouletteSpinSecondSoundTime)
        {
            return;
        }

        rouletteSpinSecondSoundPlayed = true;
        PlayMoveSound();
    }

    private void PlayMoveSound()
    {
        if (!highRollerSoundEvent.IsNull)
        {
            RuntimeManager.PlayOneShot(highRollerSoundEvent, transform.position);
        }
    }

    private void MovePlayerUpWithEaseOut()
    {
        if (activeRiseDistance <= 0f || activeRiseDuration <= 0f ||
            riseElapsed >= activeRiseDuration)
        {
            return;
        }

        float previousProgress = Mathf.Clamp01(riseElapsed / activeRiseDuration);
        riseElapsed = Mathf.Min(riseElapsed + Time.fixedDeltaTime, activeRiseDuration);
        float progress = Mathf.Clamp01(riseElapsed / activeRiseDuration);
        float previousEased = EaseOutCubic(previousProgress);
        float eased = EaseOutCubic(progress);
        float distanceThisStep = activeRiseDistance * (eased - previousEased);
        body.MovePosition(body.position + Vector2.up * distanceThisStep);
    }

    private float EaseOutCubic(float progress)
    {
        float remaining = 1f - progress;
        return 1f - remaining * remaining * remaining;
    }

    private void UpdateHitboxWindow()
    {
        int nextWindow = -1;
        if (firstWindowDuration > 0f && activeElapsed >= firstWindowStart &&
            activeElapsed < firstWindowStart + firstWindowDuration)
        {
            nextWindow = 0;
        }
        else if (secondWindowDuration > 0f && activeElapsed >= secondWindowStart &&
                 activeElapsed < secondWindowStart + secondWindowDuration)
        {
            nextWindow = 1;
        }

        if (nextWindow == activeHitWindow)
        {
            return;
        }

        activeHitWindow = nextWindow;
        hitTargetIds.Clear();
        SetHitboxActive(nextWindow >= 0);
    }

    private float GetLastHitWindowEnd()
    {
        float firstEnd = firstWindowDuration > 0f ? firstWindowStart + firstWindowDuration : 0f;
        float secondEnd = secondWindowDuration > 0f ? secondWindowStart + secondWindowDuration : 0f;
        return Mathf.Max(firstEnd, secondEnd);
    }

    private void SetHitboxActive(bool active)
    {
        bool shouldBeActive = active && activeHitbox != null;
        bool becameActive = shouldBeActive && !hitboxIsActive;
        hitboxIsActive = shouldBeActive;
        if (activeHitbox != null && activeHitbox.activeSelf != hitboxIsActive)
        {
            activeHitbox.SetActive(hitboxIsActive);
        }

        if (becameActive)
        {
            cameraShake?.Play(activeMove == MoveType.RouletteSpin
                ? CameraImpulseShake.ShakeType.RouletteSpin
                : CameraImpulseShake.ShakeType.HighRoller);
        }
    }

    private void ScanHitbox()
    {
        if (activeHitbox == null || !activeHitbox.activeInHierarchy ||
            !hitboxColliders.TryGetValue(activeHitbox, out Collider2D[] sources))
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

                Vector2 targetPosition = target != null ? target.position : other.bounds.center;
                float hitDirection = Mathf.Sign(targetPosition.x - body.position.x);
                CrowdControlType hitReactionType = activeMove == MoveType.RouletteSpin
                    ? rouletteSpinHitReactionType
                    : highRollerHitReactionType;
                float hitStopDuration = activeMove == MoveType.RouletteSpin
                    ? rouletteSpinHitStopDuration
                    : highRollerHitStopDuration;
                int damage = activeMove == MoveType.RouletteSpin
                    ? rouletteSpinDamage
                    : highRollerDamage;
                float poiseDamage = activeMove == MoveType.RouletteSpin
                    ? rouletteSpinPoiseDamage
                    : highRollerPoiseDamage;
                CrowdControl crowdControl = hitReceiver.GetComponentInParent<CrowdControl>();
                float launchHeightMultiplier = GetEnemyLaunchHeightMultiplier(target);
                float targetLaunchHeight = targetPosition.y + activeEnemyLaunchHeight * launchHeightMultiplier;
                hitReceiver.ReceiveHit(new HitInfo(
                    gameObject,
                    damage,
                    poiseDamage,
                    hitDirection,
                    new CrowdControlEffect { type = hitReactionType },
                    1f,
                    hitStopDuration,
                    source,
                    other.bounds.center,
                    styleMoveId: activeMove == MoveType.RouletteSpin
                        ? "RouletteSpin"
                        : "HighRoller",
                    styleMoveUseId: styleMoveUseId),
                    () =>
                    {
                        if (crowdControl != null)
                        {
                            crowdControl.LaunchToHeight(
                                targetLaunchHeight,
                                activeEnemyLaunchDuration,
                                playerJump.FallGravityScale);
                        }
                    });
            }
        }
    }

    private float GetEnemyLaunchHeightMultiplier(Rigidbody2D target)
    {
        if (activeMove != MoveType.RouletteSpin || target == null)
        {
            return 1f;
        }

        float relativeHeight = target.position.y - body.position.y;
        float heightProgress = Mathf.InverseLerp(
            rouletteSpinLowestRelativeHeight,
            rouletteSpinHighestRelativeHeight,
            relativeHeight);
        return Mathf.Lerp(
            rouletteSpinPullMultiplierAtLowest,
            rouletteSpinPullMultiplierAtHighest,
            heightProgress);
    }

    private void CacheHitbox(GameObject hitbox)
    {
        if (hitbox != null && !hitboxColliders.ContainsKey(hitbox))
        {
            hitboxColliders.Add(hitbox, hitbox.GetComponentsInChildren<Collider2D>(true));
        }
    }

    private void DisableAllHitboxes()
    {
        hitboxIsActive = false;
        if (highRollerHitbox != null)
        {
            highRollerHitbox.SetActive(false);
        }

        if (rouletteSpinHitbox != null && rouletteSpinHitbox != highRollerHitbox)
        {
            rouletteSpinHitbox.SetActive(false);
        }
    }

    private void PlayMoveAnimation(string requestedState, string fallbackState, float fallbackDuration)
    {
        activeAnimationDuration = Mathf.Max(0.01f, fallbackDuration);
        if (animator == null || !animator.isActiveAndEnabled)
        {
            return;
        }

        string resolvedState = HasAnimatorState(requestedState) ? requestedState : fallbackState;
        if (!HasAnimatorState(resolvedState))
        {
            WarnMissingAnimationState(requestedState, fallbackState);
            return;
        }

        if (resolvedState != requestedState)
        {
            WarnMissingAnimationState(requestedState, fallbackState);
        }

        int fullPathHash = Animator.StringToHash($"Base Layer.{resolvedState}");
        animator.Play(fullPathHash, 0, 0f);

        float clipLength = FindAnimationClipLength(resolvedState);
        if (clipLength > 0f)
        {
            activeAnimationDuration = clipLength;
        }
    }

    private bool HasAnimatorState(string stateName)
    {
        if (animator == null || string.IsNullOrWhiteSpace(stateName))
        {
            return false;
        }

        int shortNameHash = Animator.StringToHash(stateName);
        int fullPathHash = Animator.StringToHash($"Base Layer.{stateName}");
        return animator.HasState(0, shortNameHash) || animator.HasState(0, fullPathHash);
    }

    private float FindAnimationClipLength(string stateName)
    {
        if (animator == null || animator.runtimeAnimatorController == null)
        {
            return 0f;
        }

        foreach (AnimationClip clip in animator.runtimeAnimatorController.animationClips)
        {
            if (clip != null && clip.name == stateName)
            {
                return clip.length;
            }
        }

        return 0f;
    }

    private void WarnMissingAnimationState(string requestedState, string fallbackState)
    {
        string key = $"{requestedState}|{fallbackState}";
        if (!warnedMissingAnimationStates.Add(key))
        {
            return;
        }

        Debug.LogWarning(
            $"PlayerHighRollerAndRouletteSpin: Không tìm thấy animation state '{requestedState}'; đang dùng '{fallbackState}' nếu có.",
            this);
    }

    private void ClearBufferedInput()
    {
        if (actionController != null)
        {
            actionController.ClearBufferedActionRequest(nameof(PlayerHighRollerAndRouletteSpin));
        }
    }

    private void FinishMove()
    {
        ApplyHighRollerCooldown();
        SetHitboxActive(false);
        DisableAllHitboxes();
        actionActive = false;
        activeMove = MoveType.None;
        activeHitbox = null;
        activeHitWindow = -1;
        hitTargetIds.Clear();

        playerJump.EndAerialAttack(true);
        actionController.ClearAction(nameof(PlayerHighRollerAndRouletteSpin));
        PlayAnimatorState("Fall");
    }

    private void CancelMove()
    {
        ApplyHighRollerCooldown();
        SetHitboxActive(false);
        DisableAllHitboxes();
        actionActive = false;
        activeMove = MoveType.None;
        activeHitbox = null;
        activeHitWindow = -1;
        hitTargetIds.Clear();

        if (playerJump != null)
        {
            playerJump.EndAerialAttack(false);
        }
    }

    private void ApplyHighRollerCooldown()
    {
        if (activeMove == MoveType.HighRoller || activeMove == MoveType.RouletteSpin)
        {
            nextHighRollerTime = HitReceiver.GetLocalTime(this) + highRollerCooldown;
        }
    }

    private void PlayAnimatorState(string stateName)
    {
        if (animator == null || !animator.isActiveAndEnabled || !HasAnimatorState(stateName))
        {
            return;
        }

        animator.Play(Animator.StringToHash($"Base Layer.{stateName}"), 0, 0f);
    }

    private void OnDisable()
    {
        if (actionController != null)
        {
            actionController.ActionStarted -= OnActionStarted;
        }

        DisableAllHitboxes();
        if (actionController != null)
        {
            actionController.ClearAction(nameof(PlayerHighRollerAndRouletteSpin));
        }

        if (playerJump != null && actionActive)
        {
            playerJump.EndAerialAttack(false);
        }

        actionActive = false;
        activeMove = MoveType.None;
        activeHitbox = null;
        activeHitWindow = -1;
        hitTargetIds.Clear();
        ClearBufferedInput();
    }

    private void OnValidate()
    {
        inputBufferDuration = Mathf.Max(0f, inputBufferDuration);
        rouletteSelectionWindow = Mathf.Max(0f, rouletteSelectionWindow);
        highRollerCooldown = Mathf.Max(0f, highRollerCooldown);
        highRollerFallbackDuration = Mathf.Max(0.01f, highRollerFallbackDuration);
        rouletteSpinFallbackDuration = Mathf.Max(0.01f, rouletteSpinFallbackDuration);
        highRollerRiseDistance = Mathf.Max(0f, highRollerRiseDistance);
        highRollerRiseDuration = Mathf.Max(0f, highRollerRiseDuration);
        highRollerHitboxStartTime = Mathf.Max(0f, highRollerHitboxStartTime);
        highRollerHitboxDuration = Mathf.Max(0f, highRollerHitboxDuration);
        highRollerDamage = Mathf.Max(0, highRollerDamage);
        highRollerPoiseDamage = Mathf.Max(0f, highRollerPoiseDamage);
        rouletteSpinRiseDistance = Mathf.Max(0f, rouletteSpinRiseDistance);
        rouletteSpinRiseDuration = Mathf.Max(0f, rouletteSpinRiseDuration);
        firstHitboxStartTime = Mathf.Max(0f, firstHitboxStartTime);
        firstHitboxDuration = Mathf.Max(0f, firstHitboxDuration);
        secondHitboxStartTime = Mathf.Max(firstHitboxStartTime + firstHitboxDuration, secondHitboxStartTime);
        secondHitboxDuration = Mathf.Max(0f, secondHitboxDuration);
        rouletteSpinDamage = Mathf.Max(0, rouletteSpinDamage);
        rouletteSpinPoiseDamage = Mathf.Max(0f, rouletteSpinPoiseDamage);
        rouletteSpinPullMultiplierAtLowest = Mathf.Max(0f, rouletteSpinPullMultiplierAtLowest);
        rouletteSpinPullMultiplierAtHighest = Mathf.Max(0f, rouletteSpinPullMultiplierAtHighest);
        rouletteSpinHighestRelativeHeight = Mathf.Max(
            rouletteSpinLowestRelativeHeight + 0.01f,
            rouletteSpinHighestRelativeHeight);
        rouletteSpinSecondSoundTime = Mathf.Max(0f, rouletteSpinSecondSoundTime);
    }
}

