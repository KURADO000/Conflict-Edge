using System;
using System.Collections.Generic;
using DG.Tweening;
using FMODUnity;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.InputSystem;
using UnityEngine.Playables;

[DisallowMultipleComponent]
[RequireComponent(typeof(Rigidbody2D))]
[RequireComponent(typeof(ActionController))]
public class PlayerNormalAttack : MonoBehaviour
{
    private const int AttackCount = 5;

    [Serializable]
    public class AttackData
    {
        [Header("Animation")]
        [Tooltip("Kéo Animation Clip của đòn đánh vào đây. Nếu để trống, đòn dùng thời gian dự phòng bên dưới.")]
        public AnimationClip animationClip;

        [Tooltip("Thời gian dùng khi chưa gán Animation Clip hoặc Animator không khả dụng.")]
        [Min(0.01f)]
        public float attackDuration = 0.45f;

        [Header("Combo Timing")]
        [Tooltip("Khoảng tối thiểu giữa lúc bắt đầu hai hit liên tiếp; input sớm được buffer đến khi hết cooldown")]
        [Min(0f)]
        public float cooldown = 0.4f;

        [Tooltip("Khoảng thời gian nhận input nối đòn sau cooldown")]
        [Min(0f)]
        public float comboWindow = 1f;

        [Header("Attack Movement")]
        [Tooltip("Khoảng cách nhân vật lướt trong đòn này")]
        [Min(0f)]
        public float movementDistance = 0.5f;

        [Tooltip("Thời gian thực hiện quãng lướt")]
        [Min(0f)]
        public float movementDuration = 0.12f;

        [Tooltip("Đồ thị nhịp tăng/giảm tốc cho chuyển động của đòn này. Chỉnh trực tiếp trên Inspector.")]
        public AnimationCurve movementEase = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);

        [Header("Hitbox")]
        [Tooltip("Hitbox con của Player. Để trống nếu đòn này chưa có hitbox")]
        public GameObject hitbox;

        [Tooltip("Thời điểm bật hitbox tính từ lúc bắt đầu đòn")]
        [Min(0f)]
        public float hitboxStartTime = 0.12f;

        [Tooltip("Thời gian hitbox được bật")]
        [Min(0f)]
        public float hitboxDuration = 0.1f;

        [Header("Damage")]
        [Min(0)]
        public int damage = 10;

        [Tooltip("Chỉ lưu thông số cho hệ thống poise sau này, chưa được xử lý")]
        [Min(0f)]
        public float poiseDamage;

        [Header("Hit Stop")]
        [Tooltip("Thời gian dừng game khi đòn này trúng mục tiêu.")]
        [Min(0f)]
        public float hitStopDuration = 0.03f;

        [Header("Close-Range Knockback")]
        [Tooltip("Mức tăng tối đa của quãng đẩy khi đứng gần mục tiêu; 0.7 = tăng tối đa 70%.")]
        [Range(0f, 2f)]
        public float closeRangeKnockbackBonus = 0.7f;

        [Header("Crowd Control")]
        [Tooltip("Hiệu ứng khống chế gửi kèm hit qua HitReceiver; CrowdControl xử lý nếu có trên mục tiêu.")]
        public CrowdControlEffect crowdControl = new CrowdControlEffect();
    }

    [Header("Combo")]
    [SerializeField] private AttackData[] attacks = new AttackData[AttackCount];

    [Tooltip("Input bấm sớm được giữ lại đến khi hết cooldown")]
    [SerializeField] private float inputBufferTime = 0.18f;

    [Tooltip("Thời gian giữ input đánh thường nếu một action cùng/cao priority đang chạy")]
    [SerializeField, Min(0f)] private float blockedActionBufferTime = 0.5f;

    [Header("Action Priority")]
    [SerializeField] private int attackPriority = 50;
    [SerializeField] private bool lockMovement = true;

    [Header("Close-Range Knockback Scaling")]
    [Tooltip("Từ khoảng cách này trở xuống, đòn nhận mức tăng đẩy tối đa.")]
    [SerializeField, Min(0f)] private float closeRangeFullBonusDistance = 1.5f;
    [Tooltip("Từ khoảng cách này trở lên, đòn không được tăng thêm lực đẩy.")]
    [SerializeField, Min(0f)] private float closeRangeNoBonusDistance = 4f;

    [Header("Animator")]
    [Tooltip("Kéo Animator của Kade vào đây nếu muốn chỉ định rõ. Nếu để trống, script tự tìm Animator trong Player.")]
    [SerializeField] private Animator characterAnimator;
    [SerializeField] private string idleAnimationState = "Idle";
    [SerializeField] private float animationTransitionDuration = 0.03f;

    [Header("Audio")]
    [Tooltip("FMOD event phát khi bắt đầu 4 đòn normal đầu tiên, bất kể hitbox có trúng mục tiêu hay không.")]
    [SerializeField] private EventReference normalSlashEvent;
    [Tooltip("FMOD event dành riêng cho đòn normal thứ 5 (finisher). Để trống cho tới khi có âm thanh riêng.")]
    [SerializeField] private EventReference normalFinisherEvent;

    [Header("Hit Targets")]
    [SerializeField] private LayerMask crowdControlTargetLayers = ~0;

    private Rigidbody2D rb;
    private ActionController actionController;
    private CameraImpulseShake cameraShake;
    private Animator animator;
    private PlayableGraph animationGraph;
    private bool hasValidAttackAnimation;
    private readonly HashSet<int> warnedMissingAttackAnimations = new HashSet<int>();
    private readonly HashSet<int> crowdControlHitTargetIds = new HashSet<int>();
    private readonly List<Collider2D> crowdControlOverlapResults = new List<Collider2D>(16);
    private readonly Dictionary<GameObject, Collider2D[]> crowdControlHitboxColliders =
        new Dictionary<GameObject, Collider2D[]>();
    private ContactFilter2D crowdControlTargetFilter;

    private AttackData currentAttack;
    private int currentAttackIndex = -1;
    private long currentStyleMoveUseId;
    private float attackElapsed;
    private Tween movementTween;
    private float bufferedInputRemaining;
    private bool comboRestartPending;
    private bool hitboxIsActive;
    private bool animationGraphHitStopPaused;
    private bool movementTweenPausedForHitStop;
    private double[] animationGraphRootSpeeds;
    private Vector2 attackDirection;

    public bool IsAttacking { get; private set; }
    public Animator CharacterAnimator => animator;
    public int CurrentAttackIndex => currentAttackIndex;
    public int CurrentDamage { get; private set; }
    public float CurrentPoiseDamage { get; private set; }
    public GameObject CurrentHitbox => currentAttack != null ? currentAttack.hitbox : null;
    public AttackData CurrentAttack => currentAttack;

    private void Awake()
    {
        EnsureAttackSlots();

        rb = GetComponent<Rigidbody2D>();
        actionController = GetComponent<ActionController>();
        cameraShake = GetComponent<CameraImpulseShake>();
        animator = ResolveCharacterAnimator();

        crowdControlTargetFilter = new ContactFilter2D();
        // Query every layer, then preserve the configured enemy mask in
        // TryFindAttackTarget while also allowing breakables on Default/other layers.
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
        HitReceiver.UpdatePlayableGraphHitStop(
            this,
            animationGraph,
            ref animationGraphHitStopPaused,
            ref animationGraphRootSpeeds);
        bool isHitStopped = HitReceiver.IsHitStopped(this);
        UpdateAttackMovementHitStop(isHitStopped);
        if (isHitStopped)
        {
            return;
        }

        // Ground attacks never retain an input that could become an aerial hit
        // after leaving the floor; the aerial attack component owns airborne input.
        if (actionController != null && !actionController.IsGrounded)
        {
            bufferedInputRemaining = 0f;
        }

        if (currentAttack == null)
        {
            if (bufferedInputRemaining > 0f)
            {
                bufferedInputRemaining -= Time.deltaTime;

                StartBufferedAttack(0);
            }

            return;
        }

        if (IsAttacking && actionController != null &&
            actionController.CurrentActionName != nameof(PlayerNormalAttack))
        {
            // Một hành động ưu tiên cao hơn đã chiếm quyền.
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
    /// Được Unity Input System gọi khi action Attack phát sinh.
    /// Input được buffer qua cooldown; trong cửa sổ combo, đòn kế tiếp bắt đầu ngay.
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

        if (actionController != null && !actionController.IsGrounded)
        {
            bufferedInputRemaining = 0f;
            return;
        }

        if (!IsAttacking && currentAttack == null)
        {
            if (actionController == null)
            {
                StartAttack(0);
                return;
            }

            actionController.RequestActionWithBuffer(
                nameof(PlayerNormalAttack),
                attackPriority,
                blockedActionBufferTime,
                IsNormalAttackBufferValid,
                () => true,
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

        // Inputs during cooldown are remembered and execute as soon as the
        // combo becomes legal, even when the cooldown is longer than the
        // normal input-buffer duration.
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
            // The combo timer expired. The cooldown is over, so this input
            // starts a fresh basic attack instead of being dropped.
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

    private void OnActionStarted(string actionName)
    {
        if (HitReceiver.IsHitStopped(this))
        {
            return;
        }

        if (actionName == nameof(PlayerNormalAttack))
        {
            return;
        }

        bufferedInputRemaining = 0f;

        if (IsAttacking && actionController != null &&
            actionController.CurrentActionName == nameof(PlayerNormalAttack))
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

    private bool IsNormalAttackBufferValid()
    {
        return isActiveAndEnabled && actionController != null && actionController.IsGrounded &&
               !IsAttacking && currentAttack == null;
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
        if ((actionController != null && !actionController.IsGrounded) ||
            attacks == null || attackIndex < 0 || attackIndex >= attacks.Length)
        {
            return false;
        }

        bool continuingOwnedCombo = IsAttacking &&
            (actionController == null ||
             actionController.CurrentActionName == nameof(PlayerNormalAttack));

        // Các hit nối tiếp trước khi animation kết thúc vẫn thuộc hành động đang
        // giữ quyền; sau animation, combo xin lại quyền trước khi đánh tiếp.
        if (!continuingOwnedCombo && actionController != null &&
            !actionController.RequestAction(nameof(PlayerNormalAttack), attackPriority, lockMovement))
        {
            return false;
        }

        if (!continuingOwnedCombo)
        {
            currentStyleMoveUseId = StyleRankSystem.NextMoveUseId();
        }

        DisableAllHitboxes();

        currentAttack = attacks[attackIndex];
        currentAttackIndex = attackIndex;
        crowdControlHitTargetIds.Clear();
        attackElapsed = 0f;
        bufferedInputRemaining = 0f;
        comboRestartPending = false;
        hasValidAttackAnimation = false;
        IsAttacking = true;

        CurrentDamage = currentAttack.damage;
        CurrentPoiseDamage = currentAttack.poiseDamage;

        float facing = Mathf.Sign(transform.localScale.x);
        attackDirection = new Vector2(Mathf.Approximately(facing, 0f) ? 1f : facing, 0f);

        // Dừng vận tốc ngang cũ để đòn đánh tự kiểm soát chuyển động.
        rb.linearVelocity = new Vector2(0f, rb.linearVelocity.y);
        StartAttackMovement();

        PlayAttackSound(attackIndex == AttackCount - 1 ? normalFinisherEvent : normalSlashEvent);

        hasValidAttackAnimation = PlayAttackAnimation(currentAttack.animationClip, attackIndex);
        return true;
    }

    private void PlayAttackSound(EventReference eventReference)
    {
        if (!eventReference.IsNull)
        {
            RuntimeManager.PlayOneShot(eventReference, transform.position);
        }
    }

    private bool HasAttackAnimationFinished()
    {
        if (!hasValidAttackAnimation || animator == null || !animator.isActiveAndEnabled)
        {
            return attackElapsed >= Mathf.Max(0.01f, currentAttack.attackDuration);
        }

        return attackElapsed >= Mathf.Max(0.01f, currentAttack.animationClip.length);
    }

    private bool PlayAttackAnimation(AnimationClip clip, int attackIndex)
    {
        StopAttackAnimation();

        if (clip == null)
        {
            if (warnedMissingAttackAnimations.Add(attackIndex))
            {
                Debug.LogWarning(
                    $"PlayerNormalAttack: Chưa gán Animation Clip cho đòn {attackIndex + 1}; đang dùng thời gian dự phòng.",
                    this);
            }

            return false;
        }

        if (animator == null || !animator.isActiveAndEnabled)
        {
            Debug.LogWarning("PlayerNormalAttack: Không tìm thấy Animator đang hoạt động trên nhân vật.", this);
            return false;
        }

        animationGraph = PlayableGraph.Create($"PlayerNormalAttack_{clip.name}");
        animationGraph.SetTimeUpdateMode(DirectorUpdateMode.GameTime);

        AnimationClipPlayable animationPlayable = AnimationClipPlayable.Create(animationGraph, clip);
        animationPlayable.SetApplyFootIK(false);
        animationPlayable.SetApplyPlayableIK(false);

        AnimationPlayableOutput output = AnimationPlayableOutput.Create(
            animationGraph,
            "PlayerNormalAttack",
            animator);
        output.SetSourcePlayable(animationPlayable);
        animationGraph.Play();
        return true;
    }

    private void StopAttackAnimation()
    {
        if (animationGraph.IsValid())
        {
            animationGraph.Destroy();
        }
    }

    private Animator ResolveCharacterAnimator()
    {
        if (IsCharacterAnimatorCandidate(characterAnimator))
        {
            return characterAnimator;
        }

        Animator[] childAnimators = GetComponentsInChildren<Animator>(true);
        foreach (Animator candidate in childAnimators)
        {
            if (IsCharacterAnimatorCandidate(candidate))
            {
                return candidate;
            }
        }

        Debug.LogWarning("PlayerNormalAttack: Không tìm thấy Animator nhân vật. Hãy gán Kade Animator vào ô Character Animator.", this);
        return null;
    }

    private bool IsCharacterAnimatorCandidate(Animator candidate)
    {
        return candidate != null;
    }

    private void StartAttackMovement()
    {
        StopAttackMovement();

        if (currentAttack == null || currentAttack.movementDistance <= 0f ||
            currentAttack.movementDuration <= 0f)
        {
            return;
        }

        Vector2 targetPosition = rb.position + attackDirection * currentAttack.movementDistance;
        movementTween = rb.DOMove(targetPosition, currentAttack.movementDuration)
            .SetEase(currentAttack.movementEase ?? AnimationCurve.Linear(0f, 0f, 1f, 1f))
            .SetUpdate(UpdateType.Fixed)
            .SetLink(gameObject);
        movementTweenPausedForHitStop = false;
    }

    private void UpdateAttackMovementHitStop(bool isHitStopped)
    {
        if (movementTween == null || !movementTween.IsActive())
        {
            movementTween = null;
            movementTweenPausedForHitStop = false;
            return;
        }

        if (isHitStopped && !movementTweenPausedForHitStop)
        {
            movementTween.Pause();
            movementTweenPausedForHitStop = true;
        }
        else if (!isHitStopped && movementTweenPausedForHitStop)
        {
            movementTween.Play();
            movementTweenPausedForHitStop = false;
        }
    }

    private void StopAttackMovement()
    {
        if (movementTween != null)
        {
            if (movementTween.IsActive())
            {
                movementTween.Kill();
            }

            movementTween = null;
            movementTweenPausedForHitStop = false;
        }
    }

    private void UpdateHitbox()
    {
        if (currentAttack == null || currentAttack.hitbox == null)
        {
            return;
        }

        bool shouldBeActive =
            currentAttack.hitboxDuration > 0f &&
            attackElapsed >= currentAttack.hitboxStartTime &&
            attackElapsed < currentAttack.hitboxStartTime + currentAttack.hitboxDuration;

        if (shouldBeActive != hitboxIsActive)
        {
            currentAttack.hitbox.SetActive(shouldBeActive);
            hitboxIsActive = shouldBeActive;

            if (shouldBeActive && currentAttackIndex == AttackCount - 1)
            {
                cameraShake?.Play(CameraImpulseShake.ShakeType.NormalFinisher, attackDirection.x);
            }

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
                        out Rigidbody2D target,
                        out int targetId) ||
                    !crowdControlHitTargetIds.Add(targetId))
                {
                    continue;
                }

                float knockbackMultiplier = GetCloseRangeKnockbackMultiplier(currentAttack, target);
                hitReceiver.ReceiveHit(new HitInfo(
                    gameObject,
                    currentAttack.damage,
                    currentAttack.poiseDamage,
                    attackDirection.x,
                    currentAttack.crowdControl,
                    knockbackMultiplier,
                    currentAttack.hitStopDuration,
                    source,
                    other.bounds.center,
                    isLightAttack: true,
                    styleMoveId: nameof(PlayerNormalAttack),
                    styleMoveUseId: currentStyleMoveUseId));
            }
        }
    }

    private float GetCloseRangeKnockbackMultiplier(AttackData attack, Rigidbody2D target)
    {
        if (attack == null || target == null || attack.closeRangeKnockbackBonus <= 0f)
        {
            return 1f;
        }

        // Normal attacks move targets horizontally, so use the horizontal
        // center-to-center distance to determine how much extra displacement applies.
        float distance = Mathf.Abs(target.position.x - rb.position.x);
        float range = Mathf.Max(closeRangeNoBonusDistance - closeRangeFullBonusDistance, 0.001f);
        float proximity = Mathf.Clamp01((closeRangeNoBonusDistance - distance) / range);
        proximity = proximity * proximity * (3f - 2f * proximity);

        return 1f + attack.closeRangeKnockbackBonus * proximity;
    }

    private void FinishCurrentAttackAnimation()
    {
        DisableAllHitboxes();
        StopAttackMovement();
        StopAttackAnimation();

        IsAttacking = false;
        CurrentDamage = 0;
        CurrentPoiseDamage = 0f;

        rb.linearVelocity = new Vector2(0f, rb.linearVelocity.y);

        if (actionController != null)
        {
            actionController.ClearAction(nameof(PlayerNormalAttack));
        }

        // PlayerMovement sẽ tiếp tục quyết định Idle hay Run dựa trên isMoving.
        PlayAnimatorState(idleAnimationState);
    }

    private void FinishCombo()
    {
        DisableAllHitboxes();
        currentAttack = null;
        currentAttackIndex = -1;
        comboRestartPending = false;
        CurrentDamage = 0;
        CurrentPoiseDamage = 0f;
        bufferedInputRemaining = 0f;
        crowdControlHitTargetIds.Clear();
    }

    private void CancelAttack()
    {
        DisableAllHitboxes();
        StopAttackMovement();
        StopAttackAnimation();

        IsAttacking = false;
        currentAttack = null;
        currentAttackIndex = -1;
        comboRestartPending = false;
        CurrentDamage = 0;
        CurrentPoiseDamage = 0f;
        bufferedInputRemaining = 0f;
        crowdControlHitTargetIds.Clear();

        // Không gọi ClearAction ở đây: quyền hiện thuộc về hành động khác.
    }

    private void PlayAnimatorState(string stateName)
    {
        if (animator == null || string.IsNullOrWhiteSpace(stateName))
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
            actionController.ClearBufferedActionRequest(nameof(PlayerNormalAttack));
        }

        DisableAllHitboxes();
        StopAttackMovement();
        StopAttackAnimation();

        if (actionController != null)
        {
            actionController.ClearAction(nameof(PlayerNormalAttack));
        }

        IsAttacking = false;
        currentAttack = null;
        currentAttackIndex = -1;
        comboRestartPending = false;
        CurrentDamage = 0;
        CurrentPoiseDamage = 0f;
        bufferedInputRemaining = 0f;
        crowdControlHitTargetIds.Clear();
    }

    private void OnValidate()
    {
        EnsureAttackSlots();
        closeRangeFullBonusDistance = Mathf.Max(0f, closeRangeFullBonusDistance);
        closeRangeNoBonusDistance = Mathf.Max(
            closeRangeFullBonusDistance + 0.01f,
            closeRangeNoBonusDistance);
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

            if (attacks[i].movementEase == null)
            {
                attacks[i].movementEase = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);
            }

            if (attacks[i].crowdControl == null)
            {
                attacks[i].crowdControl = new CrowdControlEffect();
            }
        }
    }

}

