using System;
using System.Collections.Generic;
using FMODUnity;
using UnityEngine;
using UnityEngine.InputSystem;

[DisallowMultipleComponent]
[RequireComponent(typeof(Rigidbody2D))]
[RequireComponent(typeof(ActionController))]
[RequireComponent(typeof(PlayerJump))]
public class PlayerAerialRave : MonoBehaviour
{
    private const int AttackCount = 3;

    [Serializable]
    public class AttackData
    {
        [Header("Animation")]
        [Tooltip("Tên state trong Animator. Nếu state chưa tồn tại, script dùng state đánh trên không đầu tiên hợp lệ.")]
        public string animationState = "Attack 1";

        [Tooltip("Thời gian dự phòng khi Animator/state không khả dụng.")]
        [Min(0.01f)]
        public float attackDuration = 0.45f;

        [Header("VFX")]
        [Tooltip("Prefab VFX chỉ được spawn khi đòn này bắt đầu.")]
        public GameObject vfxPrefab;

        [Tooltip("Độ trễ tính từ lúc bắt đầu đòn.")]
        [Min(0f)]
        public float vfxDelay;

        [Tooltip("Offset theo world unit từ vị trí nhân vật; X tự đảo theo hướng quay.")]
        public Vector3 vfxOffset;

        [Header("Combo Timing")]
        [Tooltip("Khoảng tối thiểu giữa hai hit; input sớm được buffer tới khi hết cooldown.")]
        [Min(0f)]
        public float cooldown = 0.4f;

        [Tooltip("Khoảng thời gian nhận input nối đòn sau cooldown.")]
        [Min(0f)]
        public float comboWindow = 0.8f;

        [Header("Air Gravity Brake")]
        [Tooltip("Hệ số nhân gravity khi hãm. 0.001 nghĩa là còn 0.1% gravity bình thường; giới hạn tốc độ rơi và thời gian hồi được cấu hình trong PlayerJump.")]
        [Range(0.001f, 1f)]
        public float gravityBrakeMultiplier = 0.001f;

        [Header("Hitbox")]
        [Tooltip("Hitbox của đòn. Có thể dùng chung hitbox giữa các đòn.")]
        public GameObject hitbox;

        [Tooltip("Thời điểm bật hitbox tính từ lúc bắt đầu đòn.")]
        [Min(0f)]
        public float hitboxStartTime = 0.12f;

        [Tooltip("Thời gian hitbox được bật.")]
        [Min(0f)]
        public float hitboxDuration = 0.1f;

        [Header("Damage")]
        [Min(0)]
        public int damage = 10;

        [Tooltip("Chỉ lưu thông số cho hệ thống poise sau này, chưa được xử lý.")]
        [Min(0f)]
        public float poiseDamage;

        [Header("Hit Stop")]
        [Tooltip("Thời gian dừng game khi đòn này trúng mục tiêu.")]
        [Min(0f)]
        public float hitStopDuration = 0.03f;

        [Header("Crowd Control")]
        [Tooltip("Hiệu ứng khống chế gửi kèm hit qua HitReceiver; CrowdControl xử lý nếu có trên mục tiêu.")]
        public CrowdControlEffect crowdControl = new CrowdControlEffect();
    }

    [Header("Combo")]
    [SerializeField] private AttackData[] attacks = new AttackData[AttackCount];

    [Tooltip("Input bấm sớm được giữ tới khi hết cooldown. Buffer bị xóa khi chạm đất.")]
    [SerializeField, Min(0f)] private float inputBufferTime = 0.18f;

    [Header("Action Priority")]
    [SerializeField] private int attackPriority = 25;
    [SerializeField] private bool lockMovement = true;

    [Header("Animator")]
    [Tooltip("Animator nhân vật; nếu để trống, script tự tìm trong Player.")]
    [SerializeField] private Animator characterAnimator;
    [SerializeField] private string fallAnimationState = "Fall";
    [SerializeField] private string idleAnimationState = "Idle";
    [SerializeField, Min(0f)] private float animationTransitionDuration = 0.03f;

    [Header("Audio")]
    [Tooltip("FMOD event phát khi bắt đầu mỗi nhát Aerial Rave, bất kể hitbox có trúng mục tiêu hay không.")]
    [SerializeField] private EventReference aerialRaveSlashEvent;

    [Header("Hit Targets")]
    [SerializeField] private LayerMask crowdControlTargetLayers = ~0;

    private readonly HashSet<string> warnedMissingAnimationStates = new HashSet<string>();
    private readonly HashSet<int> crowdControlHitTargetIds = new HashSet<int>();
    private readonly List<Collider2D> crowdControlOverlapResults = new List<Collider2D>(16);
    private readonly Dictionary<GameObject, Collider2D[]> crowdControlHitboxColliders =
        new Dictionary<GameObject, Collider2D[]>();

    private Rigidbody2D rb;
    private ActionController actionController;
    private PlayerJump playerJump;
    private Animator animator;
    private ContactFilter2D crowdControlTargetFilter;
    private AttackData currentAttack;
    private int currentAttackIndex = -1;
    private long currentStyleMoveUseId;
    private int currentAnimationHash;
    private int currentAnimationFullPathHash;
    private string currentAnimationStateName;
    private float animationWatchdog;
    private float attackElapsed;
    private float bufferedInputRemaining;
    private bool comboRestartPending;
    private float lastCompletedAttackTime = float.NegativeInfinity;
    private bool hasValidAttackAnimation;
    private bool animationStateStarted;
    private bool hitboxIsActive;
    private float attackFacing = 1f;

    public bool IsAttacking { get; private set; }
    public int CurrentAttackIndex => currentAttackIndex;
    public int LastCompletedAttackIndex { get; private set; } = -1;
    public float LastCompletedAttackTime => lastCompletedAttackTime;
    public int CurrentDamage { get; private set; }
    public float CurrentPoiseDamage { get; private set; }
    public GameObject CurrentHitbox => currentAttack != null ? currentAttack.hitbox : null;
    public AttackData CurrentAttack => currentAttack;

    private void Awake()
    {
        EnsureAttackSlots();

        rb = GetComponent<Rigidbody2D>();
        actionController = GetComponent<ActionController>();
        playerJump = GetComponent<PlayerJump>();
        animator = ResolveCharacterAnimator();

        crowdControlTargetFilter = new ContactFilter2D();
        crowdControlTargetFilter.SetLayerMask(~0);
        crowdControlTargetFilter.useTriggers = true;
        CacheCrowdControlHitboxColliders();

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

    private void Update()
    {
        if (HitReceiver.IsHitStopped(this))
        {
            return;
        }

        if (actionController == null || actionController.IsGrounded)
        {
            CancelForLanding();
            return;
        }

        if (currentAttack == null)
        {
            return;
        }

        if (IsAttacking && actionController.CurrentActionName != nameof(PlayerAerialRave))
        {
            // A higher-priority action, such as enemy hit control, took ownership.
            CancelAttack();
            return;
        }

        attackElapsed += Time.deltaTime;

        if (bufferedInputRemaining > 0f)
        {
            bufferedInputRemaining -= Time.deltaTime;
            if (IsComboWindowOpen())
            {
                StartBufferedAttack(GetNextAttackIndex());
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

        UpdateHitbox();
        ScanHitboxForHits();
        if (HasAttackAnimationFinished())
        {
            FinishCurrentAttackAnimation();
            if (!IsComboChainActive())
            {
                FinishCombo();
            }
        }
    }

    /// <summary>
    /// PlayerInput Send Messages callback. Ground attacks ignore this same input
    /// while airborne; this component owns the press until the player lands.
    /// </summary>
    public void OnAttack(InputValue value)
    {
        if (HitReceiver.IsHitStopped(this))
        {
            return;
        }

        if (!value.isPressed)
        {
            return;
        }

        if (actionController == null || actionController.IsGrounded)
        {
            ClearBufferedInput();
            return;
        }

        if (!IsAttacking && currentAttack == null)
        {
            actionController.RequestActionWithBuffer(
                nameof(PlayerAerialRave),
                attackPriority,
                inputBufferTime,
                IsAerialRaveStartRequestValid,
                IsAerialRaveStartRequestValid,
                () => StartAttack(0));
            return;
        }

        HandleAttackInput();
    }

    private void HandleAttackInput()
    {
        if (currentAttack == null)
        {
            StartAttack(0);
            return;
        }

        if (attackElapsed < currentAttack.cooldown)
        {
            float timeUntilCooldownEnds = currentAttack.cooldown - attackElapsed;
            bufferedInputRemaining = Mathf.Max(inputBufferTime, timeUntilCooldownEnds + Time.deltaTime);
            return;
        }

        if (IsComboWindowOpen())
        {
            StartAttack(GetNextAttackIndex());
        }
        else
        {
            StartAttack(0);
        }
    }

    private bool StartBufferedAttack(int attackIndex)
    {
        return actionController != null
            ? actionController.TryStartBufferedAction(() => StartAttack(attackIndex), updateCurrentLockedFacing: true)
            : StartAttack(attackIndex);
    }

    private int GetNextAttackIndex()
    {
        if (comboRestartPending)
        {
            return 0;
        }

        return currentAttackIndex >= 0 && currentAttackIndex < attacks.Length - 1
            ? currentAttackIndex + 1
            : 0;
    }

    private bool IsAerialRaveStartRequestValid()
    {
        return isActiveAndEnabled && actionController != null && !actionController.IsGrounded &&
               !IsAttacking && currentAttack == null;
    }

    private void OnActionStarted(string actionName)
    {
        if (actionName == nameof(PlayerAerialRave))
        {
            return;
        }

        ClearComboInputBuffer();

        LastCompletedAttackIndex = -1;
        lastCompletedAttackTime = float.NegativeInfinity;

        if (IsAttacking && actionController != null &&
            actionController.CurrentActionName == nameof(PlayerAerialRave))
        {
            // A concurrent action such as unlocked movement resets progression,
            // while the current hit is allowed to finish normally.
            comboRestartPending = true;
            return;
        }

        if (IsAttacking)
        {
            CancelAttack();
        }
        else
        {
            FinishCombo();
        }
    }

    private bool IsComboChainActive()
    {
        return currentAttack != null &&
               attackElapsed <= currentAttack.cooldown + currentAttack.comboWindow;
    }

    private bool IsComboWindowOpen()
    {
        if (currentAttack == null)
        {
            return false;
        }

        float windowStart = currentAttack.cooldown;
        float windowEnd = windowStart + currentAttack.comboWindow;
        return attackElapsed >= windowStart && attackElapsed <= windowEnd;
    }

    private bool StartAttack(int attackIndex)
    {
        if (actionController == null || actionController.IsGrounded ||
            attacks == null || attackIndex < 0 || attackIndex >= attacks.Length)
        {
            return false;
        }

        bool continuingOwnedCombo = IsAttacking &&
                                    actionController.CurrentActionName == nameof(PlayerAerialRave);
        if (!continuingOwnedCombo &&
            !actionController.RequestAction(nameof(PlayerAerialRave), attackPriority, lockMovement))
        {
            return false;
        }

        if (!continuingOwnedCombo)
        {
            currentStyleMoveUseId = StyleRankSystem.NextMoveUseId();
        }

        AttackData nextAttack = attacks[attackIndex];
        if (playerJump != null && !playerJump.BeginAerialAttack(nextAttack.gravityBrakeMultiplier))
        {
            if (actionController.CurrentActionName == nameof(PlayerAerialRave))
            {
                actionController.ClearAction(nameof(PlayerAerialRave));
            }

            return false;
        }

        DisableAllHitboxes();

        currentAttack = nextAttack;
        currentAttackIndex = attackIndex;
        comboRestartPending = false;
        crowdControlHitTargetIds.Clear();
        attackElapsed = 0f;
        ClearBufferedInput();
        animationStateStarted = false;
        hasValidAttackAnimation = false;
        currentAnimationHash = 0;
        currentAnimationFullPathHash = 0;
        currentAnimationStateName = null;
        animationWatchdog = 0f;
        IsAttacking = true;

        CurrentDamage = currentAttack.damage;
        CurrentPoiseDamage = currentAttack.poiseDamage;

        float facing = Mathf.Sign(transform.localScale.x);
        attackFacing = Mathf.Approximately(facing, 0f) ? 1f : facing;
        rb.linearVelocity = new Vector2(0f, rb.linearVelocity.y);

        ScheduleAttackVfx(currentAttack);

        if (!aerialRaveSlashEvent.IsNull)
        {
            RuntimeManager.PlayOneShot(aerialRaveSlashEvent, transform.position);
        }

        hasValidAttackAnimation = PlayAttackAnimation(currentAttack.animationState, attackIndex);
        return true;
    }

    private void ScheduleAttackVfx(AttackData attack)
    {
        if (attack == null || attack.vfxPrefab == null)
        {
            return;
        }

        Vector3 offset = new Vector3(
            attack.vfxOffset.x * attackFacing,
            attack.vfxOffset.y,
            attack.vfxOffset.z);
        Vector3 spawnPosition = transform.position + offset;

        if (attack.vfxDelay <= 0f)
        {
            SpawnAttackVfx(attack.vfxPrefab, spawnPosition, attackFacing);
            return;
        }

        StartCoroutine(SpawnAttackVfxAfterDelay(
            attack.vfxPrefab,
            spawnPosition,
            attackFacing,
            attack.vfxDelay));
    }

    private System.Collections.IEnumerator SpawnAttackVfxAfterDelay(
        GameObject prefabToSpawn,
        Vector3 spawnPosition,
        float facing,
        float delay)
    {
        float elapsed = 0f;
        while (elapsed < delay)
        {
            if (!HitReceiver.IsHitStopped(this))
            {
                elapsed += Time.deltaTime;
            }

            yield return null;
        }

        SpawnAttackVfx(prefabToSpawn, spawnPosition, facing);
    }

    private void SpawnAttackVfx(
        GameObject prefabToSpawn,
        Vector3 spawnPosition,
        float facing)
    {
        if (prefabToSpawn == null)
        {
            return;
        }

        GameObject effect = Instantiate(prefabToSpawn, spawnPosition, Quaternion.identity);
        Vector3 effectScale = effect.transform.localScale;
        effectScale.x *= facing;
        effect.transform.localScale = effectScale;
    }

    private bool HasAttackAnimationFinished()
    {
        if (!hasValidAttackAnimation || animator == null || !animator.isActiveAndEnabled)
        {
            return attackElapsed >= Mathf.Max(0.01f, currentAttack.attackDuration);
        }

        AnimatorStateInfo currentState = animator.GetCurrentAnimatorStateInfo(0);
        if (IsCurrentAttackState(currentState))
        {
            animationStateStarted = true;
            return currentState.normalizedTime >= 1f || attackElapsed >= animationWatchdog;
        }

        if (animator.IsInTransition(0))
        {
            AnimatorStateInfo nextState = animator.GetNextAnimatorStateInfo(0);
            if (IsCurrentAttackState(nextState))
            {
                animationStateStarted = true;
                return nextState.normalizedTime >= 1f || attackElapsed >= animationWatchdog;
            }
        }

        if (animationStateStarted)
        {
            return true;
        }

        return attackElapsed >= animationWatchdog;
    }

    private bool IsCurrentAttackState(AnimatorStateInfo state)
    {
        return state.shortNameHash == currentAnimationHash ||
               state.fullPathHash == currentAnimationFullPathHash;
    }

    private float GetAnimationClipLength(string stateName)
    {
        if (animator == null || animator.runtimeAnimatorController == null || string.IsNullOrWhiteSpace(stateName))
        {
            return 0f;
        }

        foreach (AnimationClip clip in animator.runtimeAnimatorController.animationClips)
        {
            if (clip != null && string.Equals(clip.name, stateName, StringComparison.Ordinal))
            {
                return clip.length;
            }
        }

        return 0f;
    }

    private bool PlayAttackAnimation(string requestedState, int attackIndex)
    {
        if (animator == null || !animator.isActiveAndEnabled)
        {
            Debug.LogWarning("PlayerAerialRave: Không tìm thấy Animator đang hoạt động trên nhân vật.", this);
            return false;
        }

        string resolvedState = requestedState;
        if (!HasAnimatorState(resolvedState))
        {
            resolvedState = FindFallbackAttackState();
            if (string.IsNullOrWhiteSpace(resolvedState))
            {
                Debug.LogError(
                    $"PlayerAerialRave: Không tìm thấy state '{requestedState}' (đòn {attackIndex + 1}) và không có state attack dự phòng trong Animator '{animator.name}'.",
                    this);
                return false;
            }

            string missingStateKey = $"{attackIndex}:{requestedState}";
            if (warnedMissingAnimationStates.Add(missingStateKey))
            {
                Debug.LogWarning(
                    $"PlayerAerialRave: Không tìm thấy state '{requestedState}' (đòn {attackIndex + 1}) trong Animator '{animator.name}'; đang dùng '{resolvedState}' làm fallback.",
                    this);
            }
        }

        currentAnimationHash = Animator.StringToHash(resolvedState);
        currentAnimationFullPathHash = Animator.StringToHash($"Base Layer.{resolvedState}");
        currentAnimationStateName = resolvedState;
        float clipLength = GetAnimationClipLength(currentAnimationStateName);
        animationWatchdog = Mathf.Max(1f, clipLength > 0f ? clipLength * 2f + 0.25f : 2f);

        animator.Play(currentAnimationFullPathHash, 0, 0f);
        return true;
    }

    private string FindFallbackAttackState()
    {
        if (attacks != null)
        {
            foreach (AttackData attack in attacks)
            {
                if (attack != null && HasAnimatorState(attack.animationState))
                {
                    return attack.animationState;
                }
            }
        }

        const string defaultAttackState = "Attack 1";
        return HasAnimatorState(defaultAttackState) ? defaultAttackState : null;
    }

    private bool HasAnimatorState(string stateName)
    {
        return !string.IsNullOrWhiteSpace(stateName) &&
               animator != null &&
               (animator.HasState(0, Animator.StringToHash(stateName)) ||
                animator.HasState(0, Animator.StringToHash($"Base Layer.{stateName}")));
    }

    private Animator ResolveCharacterAnimator()
    {
        if (characterAnimator != null)
        {
            return characterAnimator;
        }

        Animator[] childAnimators = GetComponentsInChildren<Animator>(true);
        foreach (Animator candidate in childAnimators)
        {
            if (candidate != null)
            {
                return candidate;
            }
        }

        Debug.LogWarning("PlayerAerialRave: Không tìm thấy Animator nhân vật. Hãy gán Animator vào ô Character Animator.", this);
        return null;
    }

    private void UpdateHitbox()
    {
        if (currentAttack == null || currentAttack.hitbox == null)
        {
            return;
        }

        bool shouldBeActive = currentAttack.hitboxDuration > 0f &&
                              attackElapsed >= currentAttack.hitboxStartTime &&
                              attackElapsed < currentAttack.hitboxStartTime + currentAttack.hitboxDuration;

        if (shouldBeActive != hitboxIsActive)
        {
            currentAttack.hitbox.SetActive(shouldBeActive);
            hitboxIsActive = shouldBeActive;
        }
    }

    private void CacheCrowdControlHitboxColliders()
    {
        if (attacks == null)
        {
            return;
        }

        foreach (AttackData attack in attacks)
        {
            if (attack == null || attack.hitbox == null ||
                crowdControlHitboxColliders.ContainsKey(attack.hitbox))
            {
                continue;
            }

            crowdControlHitboxColliders.Add(
                attack.hitbox,
                attack.hitbox.GetComponentsInChildren<Collider2D>(true));
        }
    }

    private void ScanHitboxForHits()
    {
        if (currentAttack == null || currentAttack.hitbox == null ||
            !currentAttack.hitbox.activeInHierarchy ||
            !crowdControlHitboxColliders.TryGetValue(currentAttack.hitbox, out Collider2D[] sources))
        {
            return;
        }

        foreach (Collider2D source in sources)
        {
            if (source == null || !source.enabled || !source.gameObject.activeInHierarchy)
            {
                continue;
            }

            crowdControlOverlapResults.Clear();
            source.Overlap(crowdControlTargetFilter, crowdControlOverlapResults);

            foreach (Collider2D other in crowdControlOverlapResults)
            {
                if (other == null)
                {
                    continue;
                }

                if (!HitReceiver.TryFindAttackTarget(
                        other,
                        rb,
                        crowdControlTargetLayers,
                        out HitReceiver hitReceiver,
                        out _,
                        out int targetId) ||
                    !crowdControlHitTargetIds.Add(targetId))
                {
                    continue;
                }

                hitReceiver.ReceiveHit(new HitInfo(
                    gameObject,
                    currentAttack.damage,
                    currentAttack.poiseDamage,
                    attackFacing,
                    currentAttack.crowdControl,
                    1f,
                    currentAttack.hitStopDuration,
                    source,
                    other.bounds.center,
                    isLightAttack: currentAttack.crowdControl != null &&
                                   currentAttack.crowdControl.type == CrowdControlType.Light,
                    styleMoveId: nameof(PlayerAerialRave),
                    styleMoveUseId: currentStyleMoveUseId));
            }
        }
    }

    private void FinishCurrentAttackAnimation()
    {
        DisableAllHitboxes();
        IsAttacking = false;
        LastCompletedAttackIndex = currentAttackIndex;
        lastCompletedAttackTime = HitReceiver.GetLocalTime(this);
        CurrentDamage = 0;
        CurrentPoiseDamage = 0f;
        rb.linearVelocity = new Vector2(0f, rb.linearVelocity.y);

        if (actionController != null)
        {
            actionController.ClearAction(nameof(PlayerAerialRave));
        }

        if (playerJump != null)
        {
            playerJump.EndAerialAttack(true);
        }

        PlayAnimatorState(fallAnimationState);
    }

    private void FinishCombo()
    {
        DisableAllHitboxes();
        currentAttack = null;
        currentAttackIndex = -1;
        comboRestartPending = false;
        CurrentDamage = 0;
        CurrentPoiseDamage = 0f;
        ClearComboInputBuffer();
        crowdControlHitTargetIds.Clear();
    }

    private void CancelAttack()
    {
        DisableAllHitboxes();
        IsAttacking = false;
        currentAttack = null;
        currentAttackIndex = -1;
        comboRestartPending = false;
        LastCompletedAttackIndex = -1;
        lastCompletedAttackTime = float.NegativeInfinity;
        CurrentDamage = 0;
        CurrentPoiseDamage = 0f;
        ClearComboInputBuffer();
        crowdControlHitTargetIds.Clear();

        if (playerJump != null)
        {
            playerJump.EndAerialAttack(false);
        }

        // A higher-priority action owns ActionController and its animation.
    }

    private void CancelForLanding()
    {
        bool hadAerialAction = IsAttacking || currentAttack != null ||
                               bufferedInputRemaining > 0f || LastCompletedAttackIndex >= 0;
        bool ownedAction = actionController != null &&
                           actionController.CurrentActionName == nameof(PlayerAerialRave);

        if (!hadAerialAction && !ownedAction)
        {
            return;
        }

        DisableAllHitboxes();
        IsAttacking = false;
        currentAttack = null;
        currentAttackIndex = -1;
        comboRestartPending = false;
        LastCompletedAttackIndex = -1;
        lastCompletedAttackTime = float.NegativeInfinity;
        CurrentDamage = 0;
        CurrentPoiseDamage = 0f;
        ClearBufferedInput();
        crowdControlHitTargetIds.Clear();

        if (ownedAction)
        {
            actionController.ClearAction(nameof(PlayerAerialRave));
        }

        if (playerJump != null)
        {
            playerJump.EndAerialAttack(false);
        }

        if (ownedAction || actionController == null || actionController.CurrentActionName == "Idle")
        {
            PlayAnimatorState(idleAnimationState);
        }
    }

    private void PlayAnimatorState(string stateName)
    {
        if (animator == null || string.IsNullOrWhiteSpace(stateName) || !HasAnimatorState(stateName))
        {
            return;
        }

        int fullPathHash = Animator.StringToHash($"Base Layer.{stateName}");
        animator.CrossFadeInFixedTime(fullPathHash, animationTransitionDuration, 0, 0f);
    }

    private void ClearBufferedInput()
    {
        ClearComboInputBuffer();
        if (actionController != null)
        {
            actionController.ClearBufferedActionRequest(nameof(PlayerAerialRave));
        }
    }

    private void ClearComboInputBuffer()
    {
        bufferedInputRemaining = 0f;
    }

    private void DisableAllHitboxes()
    {
        hitboxIsActive = false;
        if (attacks == null)
        {
            return;
        }

        foreach (AttackData attack in attacks)
        {
            if (attack != null && attack.hitbox != null)
            {
                attack.hitbox.SetActive(false);
            }
        }
    }

    private void OnDisable()
    {
        if (actionController != null)
        {
            actionController.ActionStarted -= OnActionStarted;
        }

        DisableAllHitboxes();
        if (actionController != null &&
            actionController.CurrentActionName == nameof(PlayerAerialRave))
        {
            actionController.ClearAction(nameof(PlayerAerialRave));
        }

        if (playerJump != null)
        {
            playerJump.EndAerialAttack(false);
        }

        IsAttacking = false;
        currentAttack = null;
        currentAttackIndex = -1;
        comboRestartPending = false;
        LastCompletedAttackIndex = -1;
        lastCompletedAttackTime = float.NegativeInfinity;
        CurrentDamage = 0;
        CurrentPoiseDamage = 0f;
        ClearBufferedInput();
        crowdControlHitTargetIds.Clear();
    }

    private void OnValidate()
    {
        EnsureAttackSlots();
    }

    private void EnsureAttackSlots()
    {
        if (attacks == null)
        {
            attacks = new AttackData[AttackCount];
        }
        else if (attacks.Length != AttackCount)
        {
            Array.Resize(ref attacks, AttackCount);
        }

        for (int i = 0; i < attacks.Length; i++)
        {
            if (attacks[i] == null)
            {
                attacks[i] = new AttackData();
            }

            if (string.IsNullOrWhiteSpace(attacks[i].animationState))
            {
                attacks[i].animationState = "Attack 1";
            }

            if (attacks[i].crowdControl == null)
            {
                attacks[i].crowdControl = new CrowdControlEffect();
            }
        }
    }
}

