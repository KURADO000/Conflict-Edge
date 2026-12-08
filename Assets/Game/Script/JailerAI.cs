using System;
using System.Collections.Generic;
using DG.Tweening;
using FMODUnity;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

[DisallowMultipleComponent]
[DefaultExecutionOrder(1)]
[RequireComponent(typeof(Rigidbody2D))]
public sealed class JailerAI : MonoBehaviour
{
    private enum InitialFacingDirection
    {
        Left,
        Right
    }

    private enum IdleBehavior
    {
        StandStill,
        Patrol
    }

    private enum CrowdControlRecoveryState
    {
        None,
        WaitingForLanding,
        HoldingRecoveryPose,
        GettingUp
    }

    [Header("Animations")]
    [SerializeField] private AnimationClip idleStandAnimation;
    [SerializeField] private AnimationClip idleWalkingAnimation;
    [SerializeField] private AnimationClip attackAnimation;
    [SerializeField] private AnimationClip runAnimation;
    [SerializeField] private AnimationClip combatWalkingAnimation;
    [SerializeField] private AnimationClip walkingBackwardAnimation;

    [Header("Crowd Control Recovery")]
    [Tooltip("Animation chạy khi Jailer chạm đất sau khống chế. Nếu ngắn hơn Duration, sẽ giữ ở frame cuối.")]
    [SerializeField] private AnimationClip crowdControlRecoveryAnimation;
    [Tooltip("Thời gian Jailer bị khóa sau khi chạm đất. Sau đó mới phát animation đứng dậy.")]
    [SerializeField, Min(0f)] private float crowdControlRecoveryDuration = 1f;
    [Tooltip("Animation đứng dậy sau khi hết thời gian hồi phục.")]
    [SerializeField] private AnimationClip crowdControlGetUpAnimation;

    [Header("Player Detection")]
    [Tooltip("Layer Player của dự án hiện là layer 6.")]
    [SerializeField] private LayerMask playerLayers = 1 << 6;
    [SerializeField] private Transform detectionOrigin;
    [Tooltip("Kích thước đầy đủ X/Y của vùng OverlapBox.")]
    [SerializeField] private Vector2 detectionBoxSize = new Vector2(14f, 14f);
    [Tooltip("Độ lệch tâm hộp so với Detection Origin. X tự đổi phía theo hướng Jailer đang nhìn.")]
    [SerializeField] private Vector2 detectionBoxOffset;
    [Tooltip("Khoảng cách tối đa trước khi Jailer quên Player. Nên bao phủ vùng phát hiện để tránh bật/tắt đuổi liên tục.")]
    [SerializeField, Min(0.1f)] private float loseTargetRadius = 10f;

    [Header("Movement")]
    [SerializeField, Min(0f)] private float runSpeed = 5f;
    [Tooltip("Jailer dừng chạy khi đã tới gần Player.")]
    [SerializeField, Min(0f)] private float stopDistance = 1.25f;
    [SerializeField] private IdleBehavior idleBehavior = IdleBehavior.StandStill;
    [SerializeField, Min(0f)] private float idlePatrolRange = 2f;
    [SerializeField, Min(0f)] private float idleMoveSpeed = 1.5f;

    [Header("Attack")]
    [Tooltip("Thời gian giữa hai lần bắt đầu tấn công. Jailer khởi đầu với đòn sẵn sàng.")]
    [SerializeField, Min(0f)] private float attackCooldown = 5f;
    [Tooltip("FMOD event phát khi Jailer bắt đầu animation Attack.")]
    [SerializeField] private EventReference attackSoundEvent;
    [Tooltip("Độ trễ tính từ lúc clip Attack bắt đầu. Đặt bằng Attack Hitbox Start Time để âm thanh khớp lúc hitbox bật.")]
    [SerializeField, Min(0f)] private float attackSoundDelay = 0.25f;
    [Tooltip("Tỷ lệ hồi chiêu được giảm nếu Crowd Control ngắt đòn. 0.5 = chỉ phải chờ nửa thời gian hồi chiêu.")]
    [SerializeField, Range(0f, 1f)] private float cooldownReductionOnCrowdControl = 0.5f;
    [Tooltip("BoxCollider2D riêng làm hitbox. Đặt Is Trigger và gắn ở object con phía trước Jailer.")]
    [SerializeField] private Collider2D attackHitboxCollider;
    [Tooltip("Thời điểm bật hitbox, tính bằng giây từ lúc clip Attack bắt đầu.")]
    [SerializeField, Min(0f)] private float attackHitboxStartTime = 0.45f;
    [Tooltip("Thời gian hitbox duy trì sau khi được bật.")]
    [SerializeField, Min(0f)] private float attackHitboxDuration = 0.15f;
    [SerializeField, Min(0)] private int attackDamage = 10;
    [SerializeField, Min(0f)] private float attackPoiseDamage = 10f;
    [Tooltip("Thời gian hit stop truyền cho Player khi đòn trúng.")]
    [SerializeField, Min(0f)] private float attackHitStopDuration;

    [Header("Starting Direction")]
    [Tooltip("Chọn hướng nhìn và hướng tuần tra ban đầu. Sprite gốc của Jailer hướng trái.")]
    [SerializeField] private InitialFacingDirection initialFacingDirection = InitialFacingDirection.Left;
    [SerializeField] private SpriteRenderer characterSpriteRenderer;

    [Header("Lost Target")]
    [Tooltip("Thời gian Jailer chờ sau khi mất dấu Player rồi mới quay về điểm xuất phát.")]
    [SerializeField, Min(0f)] private float lostTargetReturnDelay = 2f;
    [SerializeField, Min(0.01f)] private float returnToSpawnTolerance = 0.1f;

    [Header("Enemy Health Bar")]
    [Tooltip("CanvasGroup trên Canvas HP nổi của Jailer. Chỉ alpha được thay đổi; sát thương vẫn do Health xử lý.")]
    [SerializeField] private CanvasGroup enemyHealthBarCanvasGroup;
    [Tooltip("Thời gian thanh máu giữ nguyên độ hiện sau lần cuối bị Player gây sát thương.")]
    [SerializeField, Min(0f)] private float enemyHealthBarVisibleDuration = 3f;
    [Tooltip("Thời gian mờ dần sau khi hết thời gian hiển thị.")]
    [SerializeField, Min(0f)] private float enemyHealthBarFadeOutDuration = 0.2f;

    [Header("Wall and Ledge Checks")]
    [Tooltip("Collider thân dùng để xác định mép trước của Jailer khi dò tường.")]
    [SerializeField] private Collider2D bodyCollider;
    [Tooltip("Empty đặt dưới chân Jailer. Dùng để biết Jailer hiện đang đứng trên mặt đất.")]
    [SerializeField] private Transform groundCheck;
    [SerializeField] private Vector2 groundCheckSize = new Vector2(0.5f, 0.12f);
    [Tooltip("Layer địa hình như Ground. Layer OneWayPlatform được thêm tự động.")]
    [SerializeField] private LayerMask terrainLayers = 1 << 8;
    [SerializeField, Min(0f)] private float wallProbeDistance = 0.08f;
    [SerializeField, Min(0f)] private float ledgeLookAhead = 0.15f;
    [SerializeField, Min(0f)] private float ledgeProbeStartHeight = 0.12f;
    [SerializeField, Min(0.01f)] private float ledgeProbeDistance = 0.45f;

    private Rigidbody2D body;
    private CrowdControl crowdControl;
    private JailerHitReaction hitReaction;
    private HitReceiver hitReceiver;
    private Sequence enemyHealthBarSequence;
    private Transform playerTarget;
    private Animator characterAnimator;
    private AnimationClip activeAnimationClip;
    private AnimationClipPlayable animationPlayable;
    private PlayableGraph animationGraph;
    private bool loopActiveAnimation;
    private float moveDirection;
    private float movementSpeed;
    private float facingDirection = 1f;
    private float patrolDirection = 1f;
    private float lostTargetElapsed;
    private Vector2 spawnPosition;
    private bool isAttacking;
    private float attackAnimationElapsed;
    private float attackCooldownRemaining;
    private bool attackHasHit;
    private bool attackSoundPlayed;
    private bool hasEverDetectedPlayer;
    private bool isReturningToSpawn;
    private bool warnedMissingRunAnimation;
    private bool warnedMissingIdleWalkingAnimation;
    private bool warnedMissingAttackAnimation;
    private bool warnedMissingAnimator;
    private bool animationGraphHitStopPaused;
    private bool shouldFacePlayerAfterHit;
    private CrowdControlRecoveryState crowdControlRecoveryState;
    private float crowdControlRecoveryElapsed;
    private bool isDeathRecovery;
    private Action deathRecoveryCompleted;
    private float deathRecoveryDuration;

    public bool IsGroundedNow => IsGrounded();

    /// <summary>Turns this enemy toward the player without changing its current AI target.</summary>
    public void FacePlayerFromBreak(Transform target)
    {
        if (target == null || !isActiveAndEnabled)
        {
            return;
        }

        EnemyDeath enemyDeath = GetComponent<EnemyDeath>();
        if (enemyDeath != null && enemyDeath.IsDying)
        {
            return;
        }

        Health health = GetComponent<Health>();
        if (health != null && (health.IsDead || health.IsDeathPending))
        {
            return;
        }

        float horizontalDelta = target.position.x - transform.position.x;
        if (Mathf.Abs(horizontalDelta) > 0.01f)
        {
            facingDirection = Mathf.Sign(horizontalDelta);
            UpdateFacing();
        }
    }

    private LayerMask WalkableTerrainLayers
    {
        get
        {
            int oneWayPlatformLayer = LayerMask.NameToLayer("OneWayPlatform");
            return oneWayPlatformLayer < 0
                ? terrainLayers
                : terrainLayers | (1 << oneWayPlatformLayer);
        }
    }

    private double[] animationGraphRootSpeeds;
    private Vector3 attackHitboxInitialLocalPosition;
    private Quaternion attackHitboxInitialLocalRotation = Quaternion.identity;
    private Vector2 attackHitboxInitialOffset;
    private ContactFilter2D attackHitboxContactFilter;
    private readonly List<Collider2D> attackHitboxOverlapResults = new List<Collider2D>(16);
    private readonly ContactPoint2D[] groundContactBuffer = new ContactPoint2D[16];

    private void Awake()
    {
        body = GetComponent<Rigidbody2D>();
        crowdControl = GetComponent<CrowdControl>();
        hitReaction = GetComponent<JailerHitReaction>();
        hitReceiver = GetComponent<HitReceiver>();
        spawnPosition = body.position;
        attackHitboxContactFilter = ContactFilter2D.noFilter;
        attackHitboxContactFilter.useTriggers = true;
        if (attackHitboxCollider != null)
        {
            attackHitboxInitialLocalPosition = attackHitboxCollider.transform.localPosition;
            attackHitboxInitialLocalRotation = attackHitboxCollider.transform.localRotation;
            attackHitboxInitialOffset = attackHitboxCollider.offset;
        }

        SetAttackHitboxEnabled(false);
        if (attackHitboxCollider != null && !attackHitboxCollider.isTrigger)
        {
            Debug.LogWarning("JailerAI: Bật Is Trigger cho Attack Hitbox Collider để nhận va chạm với Player.", this);
        }

        facingDirection = initialFacingDirection == InitialFacingDirection.Left ? -1f : 1f;
        patrolDirection = facingDirection;

        if (bodyCollider == null)
        {
            bodyCollider = GetComponent<Collider2D>();
        }

        if (characterSpriteRenderer == null)
        {
            characterSpriteRenderer = GetComponentInChildren<SpriteRenderer>(true);
        }

        characterAnimator = characterSpriteRenderer != null
            ? characterSpriteRenderer.GetComponent<Animator>()
            : null;
        if (characterAnimator == null)
        {
            characterAnimator = GetComponentInChildren<Animator>(true);
        }

        UpdateFacing();
    }

    private void Update()
    {
        attackCooldownRemaining = Mathf.Max(0f, attackCooldownRemaining - Time.deltaTime);
        HitReceiver.UpdatePlayableGraphHitStop(
            this,
            animationGraph,
            ref animationGraphHitStopPaused,
            ref animationGraphRootSpeeds);

        if (HitReceiver.IsHitStopped(this))
        {
            moveDirection = 0f;
            movementSpeed = 0f;
            return;
        }

        bool recoveryCanRunOnGround = CanRunCrowdControlRecoveryOnGround();
        if (crowdControl != null && crowdControl.IsCrowdControlActive && !recoveryCanRunOnGround)
        {
            if (isAttacking)
            {
                InterruptAttackByCrowdControl();
            }

            moveDirection = 0f;
            movementSpeed = 0f;
            StopAnimationPlayback();
            return;
        }

        if (hitReaction != null && hitReaction.IsReactionActive)
        {
            if (isAttacking)
            {
                InterruptAttackByCrowdControl();
            }

            moveDirection = 0f;
            movementSpeed = 0f;
            StopAnimationPlayback();
            return;
        }

        FacePlayerAfterHitIfReady();

        if (UpdateCrowdControlRecovery())
        {
            return;
        }

        if (!IsGrounded())
        {
            // Leave airborne movement and animation entirely to the active skill/reaction.
            if (isAttacking)
            {
                CancelAttackWithoutCooldownReduction();
            }

            moveDirection = 0f;
            movementSpeed = 0f;
            StopAnimationPlayback();
            return;
        }

        UpdateAnimationLoop();

        if (isAttacking)
        {
            UpdateAttackAnimation();
            return;
        }

        UpdatePlayerTarget();

        if (playerTarget != null)
        {
            hasEverDetectedPlayer = true;
            lostTargetElapsed = 0f;
            isReturningToSpawn = false;
            UpdateChaseBehavior();
            return;
        }

        if (hasEverDetectedPlayer)
        {
            lostTargetElapsed += Time.deltaTime;
            if (lostTargetElapsed >= lostTargetReturnDelay)
            {
                isReturningToSpawn = true;
            }
        }

        if (isReturningToSpawn)
        {
            UpdateReturnToSpawnBehavior();
        }
        else if (hasEverDetectedPlayer)
        {
            StopAndPlay(idleStandAnimation);
        }
        else
        {
            UpdateIdleBehavior();
        }
    }

    private void FixedUpdate()
    {
        if (HitReceiver.IsHitStopped(this) || body == null)
        {
            return;
        }

        bool recoveryCanRunOnGround = CanRunCrowdControlRecoveryOnGround();
        if (crowdControl != null && crowdControl.IsCrowdControlActive && !recoveryCanRunOnGround)
        {
            return;
        }

        if (crowdControlRecoveryState != CrowdControlRecoveryState.None)
        {
            if (crowdControl == null || !crowdControl.IsCrowdControlActive)
            {
                body.linearVelocity = new Vector2(0f, body.linearVelocity.y);
            }
            return;
        }

        if (!IsGrounded())
        {
            return;
        }

        if (hitReaction != null && hitReaction.IsReactionActive)
        {
            body.linearVelocity = new Vector2(0f, body.linearVelocity.y);
            return;
        }

        body.linearVelocity = new Vector2(moveDirection * movementSpeed, body.linearVelocity.y);
    }

    private void LateUpdate()
    {
        // JailerHitReaction can finish its airborne reaction later in Update than
        // JailerAI. Catch that same-frame transition before rendering so a
        // fast landing never shows the ordinary standing pose for a frame.
        if (HitReceiver.IsHitStopped(this) ||
            hitReaction != null && hitReaction.IsReactionActive ||
            !CanRunCrowdControlRecoveryOnGround())
        {
            return;
        }

        BeginCrowdControlRecoveryOnGround();
    }

    private bool IsGrounded()
    {
        if (body == null || body.linearVelocity.y > 0.1f)
        {
            return false;
        }

        int contactCount = body.GetContacts(groundContactBuffer);
        for (int i = 0; i < contactCount; i++)
        {
            ContactPoint2D contact = groundContactBuffer[i];
            if (contact.normal.y > 0.5f &&
                (IsInTerrainLayer(contact.collider) || IsInTerrainLayer(contact.otherCollider)))
            {
                return true;
            }
        }

        return false;
    }

    private bool IsInTerrainLayer(Collider2D collider)
    {
        return collider != null &&
               (WalkableTerrainLayers.value & (1 << collider.gameObject.layer)) != 0;
    }

    private void UpdateChaseBehavior()
    {
        float horizontalDelta = playerTarget.position.x - transform.position.x;
        if (Mathf.Abs(horizontalDelta) > 0.01f)
        {
            facingDirection = Mathf.Sign(horizontalDelta);
            UpdateFacing();
        }

        if (Mathf.Abs(horizontalDelta) <= stopDistance)
        {
            moveDirection = 0f;
            movementSpeed = 0f;
            if (attackCooldownRemaining <= 0f)
            {
                StartAttack();
            }
            else
            {
                PlayAnimation(idleStandAnimation, loop: true);
            }

            return;
        }

        float desiredDirection = Mathf.Sign(horizontalDelta);

        if (desiredDirection != 0f && !CanMoveInDirection(desiredDirection))
        {
            desiredDirection = 0f;
        }

        moveDirection = desiredDirection;
        movementSpeed = runSpeed;
        PlayAnimation(moveDirection != 0f ? runAnimation : idleStandAnimation, loop: true);
    }

    private void StartAttack()
    {
        if (crowdControlRecoveryState != CrowdControlRecoveryState.None)
        {
            SetAttackHitboxEnabled(false);
            return;
        }

        isAttacking = true;
        attackAnimationElapsed = 0f;
        attackHasHit = false;
        attackSoundPlayed = false;
        SetAttackHitboxEnabled(false);
        moveDirection = 0f;
        movementSpeed = 0f;

        if (attackAnimation == null && !warnedMissingAttackAnimation)
        {
            warnedMissingAttackAnimation = true;
            Debug.LogWarning("JailerAI: Hãy gán Attack Animation trong Inspector.", this);
        }

        PlayAnimation(attackAnimation, loop: false);
        TryPlayAttackSound();

        if (attackAnimation == null || attackAnimation.length <= 0f)
        {
            FinishAttack();
        }
    }

    private void UpdateAttackAnimation()
    {
        moveDirection = 0f;
        movementSpeed = 0f;
        PlayAnimation(attackAnimation, loop: false);

        if (attackAnimation == null || attackAnimation.length <= 0f)
        {
            FinishAttack();
            return;
        }

        attackAnimationElapsed += Time.deltaTime;
        TryPlayAttackSound();
        UpdateAttackHitboxWindow();
        ScanAttackHitbox();
        if (attackAnimationElapsed >= attackAnimation.length)
        {
            FinishAttack();
        }
    }

    private void UpdateAttackHitboxWindow()
    {
        bool isWithinHitWindow = attackHitboxDuration > 0f &&
                                 attackAnimationElapsed >= attackHitboxStartTime &&
                                 attackAnimationElapsed < attackHitboxStartTime + attackHitboxDuration;
        SetAttackHitboxEnabled(isWithinHitWindow);
    }

    private void TryPlayAttackSound()
    {
        if (attackSoundPlayed || attackAnimationElapsed < attackSoundDelay)
        {
            return;
        }

        attackSoundPlayed = true;
        if (!attackSoundEvent.IsNull)
        {
            RuntimeManager.PlayOneShot(attackSoundEvent, transform.position);
        }
    }

    private void ScanAttackHitbox()
    {
        if (!isAttacking || attackHasHit || attackHitboxCollider == null || !attackHitboxCollider.enabled)
        {
            return;
        }

        attackHitboxOverlapResults.Clear();
        int overlapCount = attackHitboxCollider.Overlap(
            attackHitboxContactFilter,
            attackHitboxOverlapResults);
        for (int i = 0; i < overlapCount; i++)
        {
            TryHitPlayer(attackHitboxOverlapResults[i]);
            if (attackHasHit)
            {
                return;
            }
        }
    }

    private void TryHitPlayer(Collider2D other)
    {
        if (!isAttacking || attackHasHit || attackHitboxCollider == null ||
            !attackHitboxCollider.enabled || other == null)
        {
            return;
        }

        PlayerMovement playerMovement = other.GetComponentInParent<PlayerMovement>();
        int targetLayer = other.attachedRigidbody != null
            ? other.attachedRigidbody.gameObject.layer
            : other.gameObject.layer;
        bool isInPlayerLayer = (playerLayers.value & (1 << targetLayer)) != 0;
        if (playerMovement == null && !isInPlayerLayer)
        {
            return;
        }

        HitReceiver receiver = HitReceiver.FindFor(other);
        if (receiver == null || receiver.transform == transform)
        {
            return;
        }

        attackHasHit = receiver.ReceiveHit(new HitInfo(
            gameObject,
            attackDamage,
            attackPoiseDamage,
            facingDirection,
            hitStopDuration: attackHitStopDuration,
            attackHitbox: attackHitboxCollider,
            targetCenter: other.bounds.center));
    }

    private void FinishAttack()
    {
        isAttacking = false;
        attackAnimationElapsed = 0f;
        attackCooldownRemaining = attackCooldown;
        SetAttackHitboxEnabled(false);
    }

    private void InterruptAttackByCrowdControl()
    {
        isAttacking = false;
        attackAnimationElapsed = 0f;
        attackCooldownRemaining = attackCooldown * (1f - cooldownReductionOnCrowdControl);
        SetAttackHitboxEnabled(false);
        moveDirection = 0f;
        movementSpeed = 0f;
    }

    private void CancelAttackWithoutCooldownReduction()
    {
        isAttacking = false;
        attackAnimationElapsed = 0f;
        attackCooldownRemaining = attackCooldown;
        SetAttackHitboxEnabled(false);
    }

    private void SetAttackHitboxEnabled(bool enabled)
    {
        if (attackHitboxCollider != null)
        {
            attackHitboxCollider.enabled = enabled;
        }
    }

    private void UpdateIdleBehavior()
    {
        if (idleBehavior == IdleBehavior.StandStill || idlePatrolRange <= 0f || idleMoveSpeed <= 0f)
        {
            StopAndPlay(idleStandAnimation);
            return;
        }

        float patrolEndX = spawnPosition.x + patrolDirection * idlePatrolRange;
        float distanceToEndInDirection = (patrolEndX - body.position.x) * patrolDirection;
        float turnThreshold = Mathf.Max(0.01f, idleMoveSpeed * Time.fixedDeltaTime);
        if (distanceToEndInDirection <= turnThreshold)
        {
            patrolDirection = -patrolDirection;
        }

        if (!CanMoveInDirection(patrolDirection))
        {
            float oppositeDirection = -patrolDirection;
            if (!CanMoveInDirection(oppositeDirection))
            {
                StopAndPlay(idleStandAnimation);
                return;
            }

            patrolDirection = oppositeDirection;
        }

        facingDirection = patrolDirection;
        UpdateFacing();
        moveDirection = patrolDirection;
        movementSpeed = idleMoveSpeed;
        PlayAnimation(idleWalkingAnimation, loop: true);
    }

    private void UpdateReturnToSpawnBehavior()
    {
        float horizontalDelta = spawnPosition.x - body.position.x;
        if (Mathf.Abs(horizontalDelta) <= returnToSpawnTolerance)
        {
            FinishReturningToSpawn();
            return;
        }

        float returnDirection = Mathf.Sign(horizontalDelta);
        if (!CanMoveInDirection(returnDirection))
        {
            StopAndPlay(idleStandAnimation);
            return;
        }

        facingDirection = returnDirection;
        UpdateFacing();
        moveDirection = returnDirection;
        movementSpeed = idleMoveSpeed;
        PlayAnimation(idleWalkingAnimation, loop: true);
    }

    private void FinishReturningToSpawn()
    {
        isReturningToSpawn = false;
        hasEverDetectedPlayer = false;
        lostTargetElapsed = 0f;
        moveDirection = 0f;
        movementSpeed = 0f;

        if (idleBehavior == IdleBehavior.Patrol)
        {
            // Resume patrol from the direction faced on arrival, not the startup setting.
            patrolDirection = facingDirection;
        }
        else
        {
            // Stand-still idle returns to its configured startup facing direction.
            facingDirection = initialFacingDirection == InitialFacingDirection.Left ? -1f : 1f;
            UpdateFacing();
        }

        PlayAnimation(idleStandAnimation, loop: true);
    }

    private void StopAndPlay(AnimationClip clip)
    {
        moveDirection = 0f;
        movementSpeed = 0f;
        PlayAnimation(clip, loop: true);
    }

    private void UpdatePlayerTarget()
    {
        if (playerTarget != null)
        {
            if (playerTarget.gameObject.activeInHierarchy &&
                Vector2.Distance(transform.position, playerTarget.position) <= loseTargetRadius)
            {
                return;
            }

            playerTarget = null;
        }

        Vector2 detectionCenter = GetDetectionCenter();
        Collider2D detectedCollider = Physics2D.OverlapBox(
            detectionCenter,
            detectionBoxSize,
            0f,
            playerLayers);
        if (detectedCollider == null)
        {
            return;
        }

        PlayerMovement playerMovement = detectedCollider.GetComponentInParent<PlayerMovement>();
        if (playerMovement != null)
        {
            playerTarget = playerMovement.transform;
        }
        else if (detectedCollider.attachedRigidbody != null)
        {
            playerTarget = detectedCollider.attachedRigidbody.transform;
        }
        else
        {
            playerTarget = detectedCollider.transform;
        }
    }

    private bool CanMoveInDirection(float direction)
    {
        if (terrainLayers.value == 0)
        {
            return true;
        }

        Vector2 directionVector = Vector2.right * direction;

        if (bodyCollider != null && wallProbeDistance > 0f)
        {
            Bounds bounds = bodyCollider.bounds;
            Vector2 wallOrigin = new Vector2(
                bounds.center.x + direction * (bounds.extents.x + 0.02f),
                bounds.center.y);

            if (Physics2D.Raycast(wallOrigin, directionVector, wallProbeDistance, terrainLayers).collider != null)
            {
                return false;
            }
        }

        // Only stop at a ledge when currently supported by ground; this still allows
        // normal horizontal movement while the enemy is airborne.
        if (groundCheck != null && IsGroundedAtCheck())
        {
            Vector2 ledgeOrigin = (Vector2)groundCheck.position +
                                  new Vector2(direction * ledgeLookAhead, ledgeProbeStartHeight);
            if (Physics2D.Raycast(
                    ledgeOrigin,
                    Vector2.down,
                    ledgeProbeDistance,
                    WalkableTerrainLayers).collider == null)
            {
                return false;
            }
        }

        return true;
    }

    private bool IsGroundedAtCheck()
    {
        return groundCheck != null &&
               Physics2D.OverlapBox(
                   groundCheck.position,
                   groundCheckSize,
                   0f,
                   WalkableTerrainLayers) != null;
    }

    private Vector2 GetDetectionCenter()
    {
        Vector2 origin = detectionOrigin != null ? detectionOrigin.position : transform.position;
        float direction = Application.isPlaying
            ? facingDirection
            : initialFacingDirection == InitialFacingDirection.Left ? -1f : 1f;
        return origin + new Vector2(detectionBoxOffset.x * direction, detectionBoxOffset.y);
    }

    private void UpdateFacing()
    {
        UpdateAttackHitboxFacing();

        if (characterSpriteRenderer == null)
        {
            return;
        }

        // The Jailer renderer's current unflipped appearance faces right, so flip for Left.
        characterSpriteRenderer.flipX = facingDirection < 0f;
    }

    private void UpdateAttackHitboxFacing()
    {
        if (attackHitboxCollider == null || attackHitboxCollider.transform == transform)
        {
            return;
        }

        Transform hitboxTransform = attackHitboxCollider.transform;
        Vector3 localPosition = hitboxTransform.localPosition;
        localPosition.x = Mathf.Abs(attackHitboxInitialLocalPosition.x) * facingDirection;
        hitboxTransform.localPosition = localPosition;

        attackHitboxCollider.offset = new Vector2(
            attackHitboxInitialOffset.x,
            attackHitboxInitialOffset.y * (facingDirection < 0f ? -1f : 1f));

        Vector3 initialEulerAngles = attackHitboxInitialLocalRotation.eulerAngles;
        initialEulerAngles.z = facingDirection < 0f
            ? 180f - initialEulerAngles.z
            : initialEulerAngles.z;
        hitboxTransform.localRotation = Quaternion.Euler(initialEulerAngles);
    }

    private void PlayAnimation(AnimationClip clip, bool loop)
    {
        if (activeAnimationClip == clip && animationGraph.IsValid())
        {
            return;
        }

        StopAnimationPlayback();
        activeAnimationClip = clip;

        if (clip == null || characterAnimator == null || !characterAnimator.isActiveAndEnabled)
        {
            if (moveDirection != 0f && (characterAnimator == null || !characterAnimator.isActiveAndEnabled))
            {
                if (!warnedMissingAnimator)
                {
                    warnedMissingAnimator = true;
                    Debug.LogWarning("JailerAI: Không tìm thấy Animator đang hoạt động trên Jailer.", this);
                }
            }
            else if (clip == null && moveDirection != 0f)
            {
                bool isChasing = playerTarget != null && !isReturningToSpawn;
                if (isChasing && !warnedMissingRunAnimation)
                {
                    warnedMissingRunAnimation = true;
                    Debug.LogWarning("JailerAI: Hãy gán Run Animation trong Inspector.", this);
                }
                else if (!isChasing && !warnedMissingIdleWalkingAnimation)
                {
                    warnedMissingIdleWalkingAnimation = true;
                    Debug.LogWarning("JailerAI: Hãy gán Idle Walking Animation để tuần tra/quay về.", this);
                }
            }

            return;
        }

        animationGraph = PlayableGraph.Create($"JailerAI_{clip.name}");
        animationGraph.SetTimeUpdateMode(DirectorUpdateMode.GameTime);

        AnimationClipPlayable playable = AnimationClipPlayable.Create(animationGraph, clip);
        playable.SetApplyFootIK(false);
        playable.SetApplyPlayableIK(false);
        animationPlayable = playable;
        loopActiveAnimation = loop;

        AnimationPlayableOutput output = AnimationPlayableOutput.Create(
            animationGraph,
            "JailerAI",
            characterAnimator);
        output.SetSourcePlayable(playable);
        animationGraph.Play();
    }

    private void StopAnimationPlayback()
    {
        if (animationGraph.IsValid())
        {
            animationGraph.Destroy();
        }

        animationPlayable = default;
        loopActiveAnimation = false;
        activeAnimationClip = null;
    }

    private void OnEnable()
    {
        if (hitReceiver == null)
        {
            hitReceiver = GetComponent<HitReceiver>();
        }

        if (hitReceiver != null)
        {
            hitReceiver.HitReceived += HandlePlayerHit;
            hitReceiver.HitReceived += HandleCrowdControlRecoveryHit;
        }

        KillEnemyHealthBarSequence();
        if (enemyHealthBarCanvasGroup != null)
        {
            enemyHealthBarCanvasGroup.alpha = 0f;
            enemyHealthBarCanvasGroup.interactable = false;
            enemyHealthBarCanvasGroup.blocksRaycasts = false;
        }
    }

    private void UpdateAnimationLoop()
    {
        if (!loopActiveAnimation || !animationGraph.IsValid() ||
            !animationPlayable.IsValid() || activeAnimationClip == null || activeAnimationClip.length <= 0f)
        {
            return;
        }

        double clipLength = activeAnimationClip.length;
        double currentTime = animationPlayable.GetTime();
        if (currentTime >= clipLength)
        {
            animationPlayable.SetTime(currentTime % clipLength);
        }
    }

    private void OnDisable()
    {
        if (hitReceiver != null)
        {
            hitReceiver.HitReceived -= HandlePlayerHit;
            hitReceiver.HitReceived -= HandleCrowdControlRecoveryHit;
        }

        KillEnemyHealthBarSequence();
        if (enemyHealthBarCanvasGroup != null)
        {
            enemyHealthBarCanvasGroup.alpha = 0f;
        }

        if (isAttacking)
        {
            CancelAttackWithoutCooldownReduction();
        }
        else
        {
            SetAttackHitboxEnabled(false);
        }

        StopAnimationPlayback();
        crowdControlRecoveryState = CrowdControlRecoveryState.None;
        crowdControlRecoveryElapsed = 0f;
        isDeathRecovery = false;
        deathRecoveryCompleted = null;
        deathRecoveryDuration = 0f;
        bool crowdControlActive = crowdControl != null && crowdControl.IsCrowdControlActive;
        bool hitReactionActive = hitReaction != null && hitReaction.IsReactionActive;
        if (body != null && !crowdControlActive && !hitReactionActive)
        {
            body.linearVelocity = new Vector2(0f, body.linearVelocity.y);
        }
    }

    private void HandlePlayerHit(HitInfo hitInfo)
    {
        if (!isActiveAndEnabled || hitInfo == null || !WasHitByPlayer(hitInfo.Attacker))
        {
            return;
        }

        Transform attackerTransform = ResolvePlayerTransform(hitInfo.Attacker);
        if (attackerTransform != null)
        {
            playerTarget = attackerTransform;
            hasEverDetectedPlayer = true;
            lostTargetElapsed = 0f;
            isReturningToSpawn = false;
            shouldFacePlayerAfterHit = true;
        }

        if (enemyHealthBarCanvasGroup == null)
        {
            return;
        }

        KillEnemyHealthBarSequence();
        enemyHealthBarCanvasGroup.alpha = 1f;

        enemyHealthBarSequence = DOTween.Sequence()
            .SetLink(enemyHealthBarCanvasGroup.gameObject);

        if (enemyHealthBarVisibleDuration > 0f)
        {
            enemyHealthBarSequence.AppendInterval(enemyHealthBarVisibleDuration);
        }

        if (enemyHealthBarFadeOutDuration > 0f)
        {
            enemyHealthBarSequence.Append(
                enemyHealthBarCanvasGroup.DOFade(0f, enemyHealthBarFadeOutDuration));
        }
        else
        {
            enemyHealthBarSequence.AppendCallback(() =>
            {
                if (enemyHealthBarCanvasGroup != null)
                {
                    enemyHealthBarCanvasGroup.alpha = 0f;
                }
            });
        }
    }

    private void FacePlayerAfterHitIfReady()
    {
        if (!shouldFacePlayerAfterHit || crowdControl != null && crowdControl.IsCrowdControlActive)
        {
            return;
        }

        if (playerTarget == null || !playerTarget.gameObject.activeInHierarchy)
        {
            shouldFacePlayerAfterHit = false;
            return;
        }

        float horizontalDelta = playerTarget.position.x - transform.position.x;
        if (Mathf.Abs(horizontalDelta) > 0.01f)
        {
            facingDirection = Mathf.Sign(horizontalDelta);
            UpdateFacing();
        }

        shouldFacePlayerAfterHit = false;
    }

    private Transform ResolvePlayerTransform(GameObject attacker)
    {
        if (attacker == null)
        {
            return null;
        }

        PlayerMovement playerMovement = attacker.GetComponentInParent<PlayerMovement>();
        if (playerMovement != null)
        {
            return playerMovement.transform;
        }

        Transform current = attacker.transform;
        while (current != null)
        {
            if ((playerLayers.value & (1 << current.gameObject.layer)) != 0)
            {
                return current;
            }

            current = current.parent;
        }

        return null;
    }

    private void HandleCrowdControlRecoveryHit(HitInfo hitInfo)
    {
        if (!isActiveAndEnabled || hitInfo == null)
        {
            return;
        }

        CrowdControlEffect effect = hitInfo.CrowdControl;
        bool hasNonLightCrowdControl = effect != null && effect.type != CrowdControlType.Light;
        bool isLightHitWhileAirborne = !hitInfo.TargetWasGroundedAtHit &&
            (hitInfo.IsLightAttack || hitInfo.IsProjectileHit || hitInfo.IsBlasterHit ||
             (effect != null && effect.type == CrowdControlType.Light));
        bool qualifiesForLandingRecovery = hasNonLightCrowdControl || isLightHitWhileAirborne;

        // Keep waiting through chained hits and crowd controls in the air. A hit
        // only interrupts the timed recovery pose or the get-up animation.
        if (crowdControlRecoveryState == CrowdControlRecoveryState.HoldingRecoveryPose ||
            crowdControlRecoveryState == CrowdControlRecoveryState.GettingUp)
        {
            crowdControlRecoveryState = CrowdControlRecoveryState.None;
            crowdControlRecoveryElapsed = 0f;
            StopAnimationPlayback();
            return;
        }

        if (!qualifiesForLandingRecovery ||
            crowdControlRecoveryState == CrowdControlRecoveryState.WaitingForLanding)
        {
            return;
        }

        crowdControlRecoveryState = CrowdControlRecoveryState.WaitingForLanding;
        crowdControlRecoveryElapsed = 0f;
        moveDirection = 0f;
        movementSpeed = 0f;
        if (isAttacking)
        {
            InterruptAttackByCrowdControl();
        }

        StopAnimationPlayback();
    }

    private bool UpdateCrowdControlRecovery()
    {
        if (crowdControlRecoveryState == CrowdControlRecoveryState.None)
        {
            return false;
        }

        moveDirection = 0f;
        movementSpeed = 0f;
        if (isAttacking)
        {
            InterruptAttackByCrowdControl();
        }
        SetAttackHitboxEnabled(false);

        switch (crowdControlRecoveryState)
        {
            case CrowdControlRecoveryState.WaitingForLanding:
                if (!CanRunCrowdControlRecoveryOnGround())
                {
                    StopAnimationPlayback();
                    return true;
                }

                BeginCrowdControlRecoveryOnGround();
                return true;

            case CrowdControlRecoveryState.HoldingRecoveryPose:
                crowdControlRecoveryElapsed += Time.deltaTime;
                if (crowdControlRecoveryAnimation != null &&
                    animationGraph.IsValid() && animationPlayable.IsValid() &&
                    animationPlayable.GetTime() >= crowdControlRecoveryAnimation.length)
                {
                    animationPlayable.SetTime(Mathf.Max(0f, crowdControlRecoveryAnimation.length - 0.0001f));
                    animationPlayable.SetSpeed(0d);
                }

                float recoveryDuration = isDeathRecovery
                    ? deathRecoveryDuration
                    : crowdControlRecoveryDuration;
                if (crowdControlRecoveryElapsed >= recoveryDuration)
                {
                    if (isDeathRecovery)
                    {
                        Action completed = deathRecoveryCompleted;
                        deathRecoveryCompleted = null;
                        isDeathRecovery = false;
                        deathRecoveryDuration = 0f;
                        crowdControlRecoveryState = CrowdControlRecoveryState.None;
                        crowdControlRecoveryElapsed = 0f;
                        if (crowdControlRecoveryAnimation != null &&
                            animationGraph.IsValid() && animationPlayable.IsValid())
                        {
                            animationPlayable.SetTime(Mathf.Max(0f, crowdControlRecoveryAnimation.length - 0.0001f));
                            animationPlayable.SetSpeed(0d);
                        }

                        completed?.Invoke();
                        return true;
                    }

                    crowdControlRecoveryState = CrowdControlRecoveryState.GettingUp;
                    crowdControlRecoveryElapsed = 0f;
                    StopAnimationPlayback();
                    PlayAnimation(crowdControlGetUpAnimation, false);
                }
                return true;

            case CrowdControlRecoveryState.GettingUp:
                crowdControlRecoveryElapsed += Time.deltaTime;
                if (crowdControlGetUpAnimation == null ||
                    crowdControlRecoveryElapsed >= crowdControlGetUpAnimation.length)
                {
                    crowdControlRecoveryState = CrowdControlRecoveryState.None;
                    crowdControlRecoveryElapsed = 0f;
                    attackCooldownRemaining = 1f;
                    if (crowdControlGetUpAnimation != null &&
                        animationGraph.IsValid() && animationPlayable.IsValid())
                    {
                        animationPlayable.SetTime(Mathf.Max(0f, crowdControlGetUpAnimation.length - 0.0001f));
                        animationPlayable.SetSpeed(0d);
                    }

                    // Keep the final get-up pose for this render frame before
                    // normal AI can replace the playable or start an attack.
                    return true;
                }
                return true;

            default:
                crowdControlRecoveryState = CrowdControlRecoveryState.None;
                crowdControlRecoveryElapsed = 0f;
                return false;
        }
    }

    private bool CanRunCrowdControlRecoveryOnGround()
    {
        return crowdControlRecoveryState != CrowdControlRecoveryState.None &&
               IsGrounded() &&
               (crowdControl == null ||
                (!crowdControl.IsBeingLaunched &&
                 !crowdControl.IsUnderGrabControl));
    }

    private void BeginCrowdControlRecoveryOnGround()
    {
        if (crowdControlRecoveryState != CrowdControlRecoveryState.WaitingForLanding ||
            !CanRunCrowdControlRecoveryOnGround())
        {
            return;
        }

        crowdControlRecoveryState = CrowdControlRecoveryState.HoldingRecoveryPose;
        crowdControlRecoveryElapsed = 0f;
        StopAnimationPlayback();
        PlayAnimation(crowdControlRecoveryAnimation, false);
    }

    public bool BeginDeathRecovery(Action onCompleted)
    {
        if (!isActiveAndEnabled || !IsGrounded())
        {
            return false;
        }

        isDeathRecovery = true;
        deathRecoveryCompleted = onCompleted;
        deathRecoveryDuration = Mathf.Max(
            crowdControlRecoveryDuration,
            crowdControlRecoveryAnimation != null ? crowdControlRecoveryAnimation.length : 0f);
        crowdControlRecoveryState = CrowdControlRecoveryState.HoldingRecoveryPose;
        crowdControlRecoveryElapsed = 0f;
        moveDirection = 0f;
        movementSpeed = 0f;
        SetAttackHitboxEnabled(false);
        StopAnimationPlayback();
        PlayAnimation(crowdControlRecoveryAnimation, false);
        return true;
    }

    private bool WasHitByPlayer(GameObject attacker)
    {
        if (attacker == null)
        {
            return false;
        }

        Transform current = attacker.transform;
        while (current != null)
        {
            if ((playerLayers.value & (1 << current.gameObject.layer)) != 0)
            {
                return true;
            }

            current = current.parent;
        }

        return false;
    }

    private void KillEnemyHealthBarSequence()
    {
        if (enemyHealthBarSequence != null && enemyHealthBarSequence.IsActive())
        {
            enemyHealthBarSequence.Kill();
        }

        enemyHealthBarSequence = null;
    }

    private void OnValidate()
    {
        detectionBoxSize = new Vector2(
            Mathf.Max(0.1f, detectionBoxSize.x),
            Mathf.Max(0.1f, detectionBoxSize.y));
        Vector2 halfBoxSize = detectionBoxSize * 0.5f;
        float minimumLoseTargetRadius = halfBoxSize.magnitude + detectionBoxOffset.magnitude;
        loseTargetRadius = Mathf.Max(minimumLoseTargetRadius, loseTargetRadius);
        runSpeed = Mathf.Max(0f, runSpeed);
        stopDistance = Mathf.Max(0f, stopDistance);
        idlePatrolRange = Mathf.Max(0f, idlePatrolRange);
        idleMoveSpeed = Mathf.Max(0f, idleMoveSpeed);
        lostTargetReturnDelay = Mathf.Max(0f, lostTargetReturnDelay);
        returnToSpawnTolerance = Mathf.Max(0.01f, returnToSpawnTolerance);
        groundCheckSize = new Vector2(Mathf.Max(0f, groundCheckSize.x), Mathf.Max(0f, groundCheckSize.y));
        wallProbeDistance = Mathf.Max(0f, wallProbeDistance);
        ledgeLookAhead = Mathf.Max(0f, ledgeLookAhead);
        ledgeProbeStartHeight = Mathf.Max(0f, ledgeProbeStartHeight);
        ledgeProbeDistance = Mathf.Max(0.01f, ledgeProbeDistance);
        attackCooldown = Mathf.Max(0f, attackCooldown);
        attackSoundDelay = Mathf.Max(0f, attackSoundDelay);
        cooldownReductionOnCrowdControl = Mathf.Clamp01(cooldownReductionOnCrowdControl);
        attackDamage = Mathf.Max(0, attackDamage);
        attackPoiseDamage = Mathf.Max(0f, attackPoiseDamage);
        attackHitboxStartTime = Mathf.Max(0f, attackHitboxStartTime);
        attackHitboxDuration = Mathf.Max(0f, attackHitboxDuration);
        attackHitStopDuration = Mathf.Max(0f, attackHitStopDuration);
        crowdControlRecoveryDuration = Mathf.Max(0f, crowdControlRecoveryDuration);
        enemyHealthBarVisibleDuration = Mathf.Max(0f, enemyHealthBarVisibleDuration);
        enemyHealthBarFadeOutDuration = Mathf.Max(0f, enemyHealthBarFadeOutDuration);
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.yellow;
        Gizmos.DrawWireCube(GetDetectionCenter(), detectionBoxSize);

        if (attackHitboxCollider != null &&
            (!Application.isPlaying || attackHitboxCollider.enabled))
        {
            Gizmos.color = new Color(1f, 0.15f, 0.15f, 0.85f);
            Matrix4x4 previousGizmoMatrix = Gizmos.matrix;
            if (attackHitboxCollider is BoxCollider2D boxCollider)
            {
                Gizmos.matrix = boxCollider.transform.localToWorldMatrix;
                Gizmos.DrawWireCube(boxCollider.offset, boxCollider.size);
            }
            else
            {
                Bounds hitboxBounds = attackHitboxCollider.bounds;
                Gizmos.DrawWireCube(hitboxBounds.center, hitboxBounds.size);
            }

            Gizmos.matrix = previousGizmoMatrix;
        }

        Vector2 patrolCenter = Application.isPlaying ? spawnPosition : (Vector2)transform.position;
        Vector2 patrolStart = patrolCenter + Vector2.left * idlePatrolRange;
        Vector2 patrolEnd = patrolCenter + Vector2.right * idlePatrolRange;
        Gizmos.color = new Color(1f, 0.65f, 0f);
        Gizmos.DrawLine(patrolStart, patrolEnd);
        Gizmos.DrawWireSphere(patrolCenter, 0.06f);

        if (groundCheck != null)
        {
            Gizmos.color = IsGroundedAtCheck() ? Color.green : Color.red;
            Gizmos.DrawWireCube(groundCheck.position, groundCheckSize);

            float direction = moveDirection != 0f ? Mathf.Sign(moveDirection) : facingDirection;
            Vector2 ledgeOrigin = (Vector2)groundCheck.position +
                                  new Vector2(direction * ledgeLookAhead, ledgeProbeStartHeight);
            Gizmos.DrawLine(ledgeOrigin, ledgeOrigin + Vector2.down * ledgeProbeDistance);
        }

        if (bodyCollider != null)
        {
            Bounds bounds = bodyCollider.bounds;
            float direction = moveDirection != 0f ? Mathf.Sign(moveDirection) : facingDirection;
            Vector2 wallOrigin = new Vector2(
                bounds.center.x + direction * (bounds.extents.x + 0.02f),
                bounds.center.y);
            Gizmos.color = Color.cyan;
            Gizmos.DrawLine(wallOrigin, wallOrigin + Vector2.right * direction * wallProbeDistance);
        }
    }
}
