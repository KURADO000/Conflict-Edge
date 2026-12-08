using FMODUnity;
using DG.Tweening;
using UnityEngine;
using UnityEngine.InputSystem;

[RequireComponent(typeof(Rigidbody2D))]
[RequireComponent(typeof(ActionController))]
public class PlayerJump : MonoBehaviour
{
    private const int MinimumApexEaseOutSteps = 3;
    private const string LedgeClimbActionName = "PlayerLedgeClimb";
    private const string AirWallJumpActionName = "PlayerAirWallJump";
    private const int LedgeClimbActionPriority = int.MaxValue;

    private struct LedgeClimbPlan
    {
        public Vector2 colliderOffset;
        public Vector2 colliderSize;
        public Vector2 verticalTarget;
        public Vector2 finalPosition;
        public Vector2 curveControlPoint1;
        public Vector2 curveControlPoint2;
    }

    [Header("Jump Height & Force")]
    [Tooltip("Chiều cao TỐI ĐA cho phép (tính từ điểm nhảy)")]
    [SerializeField] private float maxJumpHeight = 3f;

    [Tooltip("Lực bật nảy ban đầu. Nếu quá lớn so với trần nhảy, script sẽ tự giới hạn để còn đủ bước vật lý cho easing ở đỉnh.")]
    [SerializeField] private float jumpForce = 18f;

    [Tooltip("Mức giảm tốc khi tiến gần trần nhảy. 0.5 tương đương giảm tốc đều; càng cao thì càng nhẹ ở điểm cuối.")]
    [SerializeField, Range(0.5f, 0.95f)] private float apexEaseOutExponent = 0.55f;

    [Header("Gravity Multipliers")]
    [Tooltip("Trọng lực khi đang bay lên")]
    [SerializeField] private float upwardGravity = 2.5f;

    [Tooltip("Trọng lực khi rơi xuống")]
    [SerializeField] private float fallGravity = 5.5f;

    [Header("Aerial Attack Gravity")]
    [Tooltip("Khoảng thời gian tính từ lúc rời mặt đất mà đòn đánh trên không được hãm trọng lực tối đa.")]
    [SerializeField, Min(0f)] private float aerialAttackGravityGraceDuration = 2f;

    [Tooltip("Khi đòn trên không còn đang chạy, thời gian để mức hãm hồi dần về bình thường sau khoảng grace ở trên.")]
    [SerializeField, Min(0f)] private float aerialAttackGravityRecoveryDuration = 2f;

    [Tooltip("Giới hạn tốc độ rơi tối đa khi một đòn trên không đang hãm trọng lực.")]
    [SerializeField, Min(0.01f)] private float aerialAttackMaxFallSpeed = 0.1f;

    [Header("Priority & Constraints")]
    [Tooltip("Độ ưu tiên của Nhảy (Mặc định: 20)")]
    [SerializeField] private int jumpPriority = 20;

    [Tooltip("Tick vào đây nếu muốn chiêu này KHÓA DI CHUYỂN của nhân vật (Mặc định: bỏ tick để cho phép Air Control)")]
    [SerializeField] private bool lockMovement = false;

    [Header("Jump Buffer & Coyote Time")]
    [Tooltip("Khoảng thời gian (giây) cho phép bấm nhảy TRƯỚC KHÍ chạm đất")]
    [SerializeField] private float jumpBufferTime = 0.15f;

    [Tooltip("Khoảng thời gian (giây) cho phép bấm nhảy SAU KHÍ rời khỏi mặt đất (Coyote Time)")]
    [SerializeField] private float coyoteTime = 0.15f;

    [Header("Drop Through One-Way Platforms")]
    [Tooltip("Thời gian bỏ qua va chạm với platform khi nhấn xuống + nhảy.")]
    [SerializeField, Min(0.05f)] private float dropThroughDuration = 0.3f;

    [Header("Air Wall Jump")]
    [Tooltip("Cho phép bấm nhảy một lần nữa khi đang trên không và cạnh nhân vật chạm tường.")]
    [SerializeField] private bool enableAirWallJump = true;

    [Tooltip("Lực bật theo trục Y của cú nhảy trên không. Để 0 sẽ dùng Jump Force hiện tại.")]
    [SerializeField, Min(0f)] private float airWallJumpForce = 0f;

    [Tooltip("Khoảng dò ngang từ cạnh collider nhân vật đến tường.")]
    [SerializeField, Min(0f)] private float wallProbeDistance = 0.12f;

    [Tooltip("Khoảng lùi điểm bắt đầu tia vào trong collider để tia không xuất phát bên trong tường.")]
    [SerializeField, Min(0f)] private float wallProbeStartInset = 0.02f;

    [Tooltip("Ngưỡng pháp tuyến ngang để phân biệt mặt tường với mặt sàn hoặc dốc.")]
    [SerializeField, Range(0.1f, 1f)] private float minimumWallNormalX = 0.7f;

    [Tooltip("Tỷ lệ chiều cao tính từ đáy collider tạo thành vùng được phép chạm tường để nhảy tường.")]
    [SerializeField, Range(0.05f, 0.6f)] private float wallJumpContactHeightFromBottom = 0.2f;

    [Tooltip("Số tia đặt bên trong vùng thấp này để dò tường.")]
    [SerializeField, Min(1)] private int wallProbeCount = 3;

    [Header("Ledge Grab & Climb")]
    [Tooltip("Bật bám mép khi đang trên không, chạm mép và giữ hướng di chuyển về phía mép đó.")]
    [SerializeField] private bool enableLedgeClimb = true;

    [Tooltip("Độ cao mép so với đỉnh collider khi bắt đầu bám. 0.3 tương đương mép nằm 30% chiều cao tính từ trên xuống.")]
    [SerializeField, Range(0.05f, 0.9f)] private float ledgeContactHeightFromTop = 0.3f;

    [Tooltip("Tỷ lệ thân cần nhô lên trên mặt mép sau pha bay thẳng đứng, trước khi bắt đầu đi theo cung.")]
    [SerializeField, Range(0.1f, 0.99f)] private float ledgeVerticalRiseFraction = 0.8f;

    [Tooltip("Sai lệch tối đa giữa cao độ mép dự kiến và mặt trên thực tế, tính theo chiều cao collider.")]
    [SerializeField, Range(0.01f, 0.3f)] private float ledgeTopHeightTolerance = 0.08f;

    [Tooltip("Lùi tia dò xuống dưới vùng cao độ mép cho phép để chắc chắn tia gặp mặt đứng thay vì đúng góc vuông.")]
    [SerializeField, Min(0f)] private float ledgeSideProbeBelowTop = 0.05f;

    [Tooltip("Khoảng đưa tia dò mặt trên vào phía trong platform tính từ cạnh đứng.")]
    [SerializeField, Min(0f)] private float ledgeTopProbeInset = 0.05f;

    [Tooltip("Ngưỡng pháp tuyến hướng lên để xác nhận tia dò đã chạm mặt trên có thể đứng được.")]
    [SerializeField, Range(0.1f, 1f)] private float minimumLedgeTopNormalY = 0.65f;

    [Tooltip("Khoảng hở thêm giữa collider nhân vật và cạnh platform tại vị trí đáp trên mép.")]
    [SerializeField, Min(0f)] private float ledgeLandingInset = 0.12f;

    [Tooltip("Khoảng hở nhỏ giữa đáy collider và mặt platform khi kết thúc leo.")]
    [SerializeField, Min(0f)] private float ledgeLandingClearance = 0.02f;

    [Tooltip("Tốc độ pha đầu đi thẳng lên theo trục Y.")]
    [SerializeField, Min(0.01f)] private float ledgeVerticalSpeed = 5f;

    [Tooltip("Thời lượng pha đi theo cung vào vị trí đứng trên platform.")]
    [SerializeField, Min(0.01f)] private float ledgeCurveDuration = 0.35f;

    [Tooltip("Độ vồng thêm của đường cong, tính theo tỷ lệ chiều cao collider.")]
    [SerializeField, Range(0f, 1f)] private float ledgeCurveHeightFraction = 0.25f;

    [Header("Animation")]
    [Tooltip("Animator của nhân vật. Nếu để trống, script sẽ tự tìm Animator trong Player hoặc các object con.")]
    [SerializeField] private Animator characterAnimator;

    [Tooltip("Trigger được gọi đúng một lần khi nhân vật thực sự nhảy.")]
    [SerializeField] private string jumpTriggerParameter = "Jump";

    [Tooltip("Bool báo nhân vật đang rơi. Dùng cho trường hợp nhảy hoặc bước khỏi vực.")]
    [SerializeField] private string fallingBoolParameter = "isFalling";

    [Tooltip("Bool báo nhân vật đang đứng trên mặt đất.")]
    [SerializeField] private string groundedBoolParameter = "isGrounded";

    [Tooltip("Float truyền vận tốc theo trục Y sang Animator.")]
    [SerializeField] private string verticalVelocityParameter = "verticalVelocity";

    [Header("Sound")]
    [Tooltip("FMOD event phát khi cú nhảy bắt đầu.")]
    [SerializeField] private EventReference jumpSoundEvent;

    [Tooltip("Ngưỡng vận tốc Y để xác định đang rơi hoặc đang bay lên.")]
    [SerializeField] private float animationVelocityThreshold = 0.1f;

    private Rigidbody2D rb;
    private RigidbodyType2D ledgeOriginalBodyType;
    private Sequence ledgeClimbSequence;
    private Collider2D bodyCollider;
    private ActionController actionController;
    private CrowdControl crowdControl;
    private Animator animator;
    private float jumpBufferCounter;
    private float coyoteTimeCounter;
    private bool jumpActionBuffered;
    private bool airWallJumpAvailable = true;
    private bool isLedgeClimbing;
    private float moveInputDirection;
    private float verticalMoveInput;
    private Collider2D dropThroughPlatform;
    private float dropThroughTimer;
    private bool isJumping;
    private bool hasLeftGroundSinceJumpStart;
    private bool isHighTimeLaunch;
    private bool isApexEaseOutActive;
    private bool apexEaseOutCompleted;
    private bool hasAerialAttackGravityEffect;
    private bool aerialAttackAnimationActive;
    private bool forceFallAnimation;
    private bool crowdControlGravityControlled;
    private bool crowdControlLaunchFall;
    private float startY;
    private float apexEaseOutInitialVelocity;
    private float airborneDuration;
    private float aerialAttackGravityMultiplier = 1f;
    private float shotGravityBrakeMultiplier = 1f;
    private bool shotGravityBrakeActive;
    private float shotGravityGraceTimer;
    private float shotGravityRecoveryElapsed;
    private float shotGravityBrakeRecoveryDuration;

    public bool IsGrounded => actionController != null && actionController.IsGrounded;
    public bool IsAirborne => !IsGrounded ||
                              (rb != null && Mathf.Abs(rb.linearVelocity.y) > animationVelocityThreshold);
    public bool IsShotGravityBrakeActive => shotGravityBrakeActive;
    public bool IsJumping => isJumping;
    public bool IsApexEaseOutActive => isApexEaseOutActive;
    public bool IsFalling => !isLedgeClimbing && !aerialAttackAnimationActive &&
                             (forceFallAnimation || CheckIsFalling());
    public float MaxJumpHeight => maxJumpHeight;
    public float FallGravityScale => fallGravity;
    public float UpwardGravityScale => upwardGravity;
    /// <summary>
    /// Normal gravity for the player's current vertical state, excluding the
    /// temporary gravity brake used while performing an aerial attack.
    /// </summary>
    public float NormalGravityScale
    {
        get
        {
            float verticalVelocity = rb != null ? rb.linearVelocity.y : 0f;
            if (verticalVelocity < -0.1f)
            {
                return fallGravity;
            }

            if (crowdControlLaunchFall)
            {
                return fallGravity;
            }

            if (verticalVelocity > 0.1f)
            {
                return upwardGravity;
            }

            if (isJumping && apexEaseOutCompleted)
            {
                return fallGravity;
            }

            return 1f;
        }
    }
    public bool IsHighTimeLaunch => isHighTimeLaunch;

    /// <summary>
    /// Time a regular jump takes to reach its configured height limit from rest.
    /// Uses the eased ascent duration when launch speed would otherwise overshoot
    /// the configured height.
    /// </summary>
    public float TimeToJumpApexFromGround
    {
        get
        {
            if (ShouldUseApexEaseOut(jumpForce, maxJumpHeight))
            {
                float initialVelocity = GetApexEaseOutInitialVelocity(jumpForce, maxJumpHeight);
                return GetApexEaseOutDuration(maxJumpHeight, maxJumpHeight, initialVelocity);
            }

            float gravity = Mathf.Abs(Physics2D.gravity.y * upwardGravity);
            if (gravity <= 0.001f)
            {
                return 0f;
            }

            float velocity = Mathf.Max(0f, jumpForce);
            float remainingHeight = Mathf.Max(0f, maxJumpHeight);
            float discriminant = velocity * velocity - 2f * gravity * remainingHeight;
            if (discriminant <= 0f)
            {
                return velocity / gravity;
            }

            return (velocity - Mathf.Sqrt(discriminant)) / gravity;
        }
    }

    /// <summary>
    /// Remaining ascent time until this jump reaches its configured height limit.
    /// Returns zero if the jump is no longer moving upward.
    /// </summary>
    public float TimeToJumpApex
    {
        get
        {
            if (!isJumping || rb == null || rb.linearVelocity.y <= 0f)
            {
                return 0f;
            }

            float remainingHeight = maxJumpHeight - (rb.position.y - startY);
            if (remainingHeight <= 0f)
            {
                return 0f;
            }

            if (isApexEaseOutActive)
            {
                return GetApexEaseOutDuration(
                    remainingHeight,
                    maxJumpHeight,
                    apexEaseOutInitialVelocity);
            }

            float gravity = Mathf.Abs(Physics2D.gravity.y * upwardGravity);
            if (gravity <= 0.001f)
            {
                return 0f;
            }

            float velocity = rb.linearVelocity.y;
            float discriminant = velocity * velocity - 2f * gravity * remainingHeight;
            if (discriminant <= 0f)
            {
                return velocity / gravity;
            }

            return (velocity - Mathf.Sqrt(discriminant)) / gravity;
        }
    }

    private void Awake()
    {
        rb = GetComponent<Rigidbody2D>();
        bodyCollider = GetComponent<Collider2D>();
        actionController = GetComponent<ActionController>();
        crowdControl = GetComponent<CrowdControl>();
        animator = ResolveCharacterAnimator();
    }

    private void OnEnable()
    {
        if (actionController == null) actionController = GetComponent<ActionController>();
        if (actionController != null)
        {
            actionController.ActionStarted += HandleActionStarted;
        }
    }

    private void HandleActionStarted(string actionName)
    {
        if (actionName == nameof(PlayerJump) || actionName == LedgeClimbActionName ||
            !IsAirborne || !isJumping) return;

        // A higher-priority action takes ownership of the current jump. When
        // it ends, the character resumes in a normal fall state.
        isJumping = false;
        hasLeftGroundSinceJumpStart = false;
        isHighTimeLaunch = false;
        isApexEaseOutActive = false;
        apexEaseOutCompleted = false;
        apexEaseOutInitialVelocity = 0f;
        if (rb != null && rb.linearVelocity.y > 0f)
            rb.linearVelocity = new Vector2(rb.linearVelocity.x, 0f);
        jumpBufferCounter = 0f;
        jumpActionBuffered = false;
        coyoteTimeCounter = 0f;
        hasAerialAttackGravityEffect = false;
        aerialAttackGravityMultiplier = 1f;
        aerialAttackAnimationActive = false;
        ClearShotGravityBrake();
        forceFallAnimation = true;
        ResetAnimatorTriggerIfAvailable(jumpTriggerParameter);
        ApplyDynamicGravity();
    }

    private Animator ResolveCharacterAnimator()
    {
        if (characterAnimator != null)
        {
            return characterAnimator;
        }

        return GetComponentInChildren<Animator>(true);
    }

    public void OnJump(InputValue value)
    {
        if (HitReceiver.IsHitStopped(this))
        {
            return;
        }

        if (value.isPressed)
        {
            if (verticalMoveInput < -0.5f && TryDropThroughOneWayPlatform())
            {
                return;
            }

            jumpBufferCounter = jumpBufferTime;
            jumpActionBuffered = false;
        }
    }

    public void OnMove(InputValue value)
    {
        Vector2 moveInput = value.Get<Vector2>();
        moveInputDirection = moveInput.x;
        verticalMoveInput = moveInput.y;
    }

    private bool TryDropThroughOneWayPlatform()
    {
        if (!IsGrounded || bodyCollider == null || actionController == null)
        {
            return false;
        }

        int platformLayer = LayerMask.NameToLayer("OneWayPlatform");
        if (platformLayer < 0)
        {
            return false;
        }

        Bounds bounds = bodyCollider.bounds;
        Vector2 rayOrigin = new Vector2(bounds.center.x, bounds.center.y);
        RaycastHit2D hit = Physics2D.Raycast(
            rayOrigin,
            Vector2.down,
            bounds.extents.y + 0.2f,
            1 << platformLayer);

        if (hit.collider == null || hit.normal.y < minimumLedgeTopNormalY)
        {
            return false;
        }

        dropThroughPlatform = hit.collider;
        dropThroughTimer = Mathf.Max(0.05f, dropThroughDuration);
        Physics2D.IgnoreCollision(bodyCollider, dropThroughPlatform, true);
        actionController.IgnoreGroundColliderTemporarily(dropThroughPlatform, dropThroughTimer);

        jumpBufferCounter = 0f;
        jumpActionBuffered = false;
        coyoteTimeCounter = 0f;
        isJumping = false;
        isHighTimeLaunch = false;
        isApexEaseOutActive = false;
        apexEaseOutCompleted = false;
        apexEaseOutInitialVelocity = 0f;
        forceFallAnimation = true;
        rb.gravityScale = fallGravity;
        rb.linearVelocity = new Vector2(rb.linearVelocity.x, -Mathf.Max(2f, animationVelocityThreshold));
        UpdateAnimationState();
        return true;
    }

    private void Update()
    {
        if (HitReceiver.IsHitStopped(this))
        {
            return;
        }

        bool isGrounded = IsGrounded;
        bool endedJumpOnLanding = false;

        if (isLedgeClimbing)
        {
            // Keep Jump buffered for the duration of this uninterruptible move.
            UpdateAnimationState();
            return;
        }

        // Đếm ngược Coyote Time: Nếu ở dưới đất thì hồi đầy, nếu rời mặt đất thì bắt đầu đếm lùi
        if (isGrounded)
        {
            airborneDuration = 0f;
            if (!isJumping)
            {
                airWallJumpAvailable = true;
            }
            ClearShotGravityBrake();
            hasAerialAttackGravityEffect = false;
            aerialAttackGravityMultiplier = 1f;
            aerialAttackAnimationActive = false;
            forceFallAnimation = false;
            coyoteTimeCounter = coyoteTime;
        }
        else
        {
            airborneDuration += Time.deltaTime;
            coyoteTimeCounter -= Time.deltaTime;
            if (isJumping)
            {
                hasLeftGroundSinceJumpStart = true;
            }
        }

        // A jump only ends after the player has actually left the ground and
        // the ground probe detects support again. Wall-corner contacts can
        // raise ActionController.Landed without a real landing.
        if (isJumping && hasLeftGroundSinceJumpStart && isGrounded &&
            rb.linearVelocity.y <= animationVelocityThreshold)
        {
            EndJump();
            endedJumpOnLanding = true;
        }

        // Đếm ngược Jump Buffer
        if (jumpBufferCounter > 0)
        {
            jumpBufferCounter -= Time.deltaTime;
        }

        if (jumpActionBuffered && !IsJumpRequestValid())
        {
            actionController.ClearBufferedActionRequest(nameof(PlayerJump));
            jumpActionBuffered = false;
        }

        if (IsAirborne && TryStartLedgeClimb())
        {
            UpdateAnimationState();
            return;
        }

        // Prefer the wall-assisted vertical jump when airborne beside a wall.
        if (jumpBufferCounter > 0f && !isGrounded && !jumpActionBuffered && enableAirWallJump &&
            airWallJumpAvailable && HasWallContact())
        {
            TryExecuteAirWallJump();
        }
        // Otherwise keep the normal grounded/coyote jump behavior.
        else if (jumpBufferCounter > 0f && coyoteTimeCounter > 0f && !isJumping && !jumpActionBuffered)
        {
            TryExecuteJump();
        }

        UpdateAnimationState();
        if (endedJumpOnLanding)
        {
            RestoreGroundedJumpPose();
        }
    }

    private void FixedUpdate()
    {
        if (dropThroughTimer > 0f)
        {
            dropThroughTimer -= Time.fixedDeltaTime;
            if (dropThroughTimer <= 0f)
            {
                RestoreDropThroughCollision();
            }
        }

        if (HitReceiver.IsHitStopped(this))
        {
            return;
        }

        if (isLedgeClimbing)
        {
            return;
        }

        UpdateShotGravityBrakeTimers();

        // CrowdControl owns scripted position changes. PlayerJump remains the
        // gravity owner and resumes it during a CrowdControl launch fall.
        if (crowdControlGravityControlled ||
            (crowdControl != null &&
             (crowdControl.IsInCrowdControlMotion || crowdControl.IsUnderGrabControl ||
              (crowdControl.IsBeingLaunched && !crowdControl.IsFallingAfterLaunch))))
        {
            return;
        }

        if (isJumping && isApexEaseOutActive)
        {
            UpdateApexEaseOut();
            ApplyDynamicGravity();
            return;
        }

        if (isJumping && rb.linearVelocity.y > 0)
        {
            float currentHeight = transform.position.y - startY;
            if (currentHeight >= maxJumpHeight)
            {
                rb.linearVelocity = new Vector2(rb.linearVelocity.x, 0f);
            }
        }

        ApplyDynamicGravity();
    }

    private bool TryStartLedgeClimb()
    {
        if (!enableLedgeClimb || bodyCollider == null || actionController == null ||
            Mathf.Abs(moveInputDirection) <= 0.01f)
        {
            return false;
        }

        float direction = Mathf.Sign(moveInputDirection);
        if (!TryBuildLedgeClimbPlan(direction, out LedgeClimbPlan plan) ||
            !IsLedgeClimbPathClear(plan, rb.position))
        {
            return false;
        }

        if (!actionController.RequestAction(
                LedgeClimbActionName,
                LedgeClimbActionPriority,
                lockMovement: true,
                lockFacing: true))
        {
            return false;
        }

        actionController.SetLockedFacingDirection(direction);
        if (jumpActionBuffered)
        {
            jumpBufferCounter = Mathf.Max(jumpBufferCounter, jumpBufferTime);
        }

        ledgeOriginalBodyType = rb.bodyType;
        actionController.ClearBufferedActionRequest(nameof(PlayerJump));
        actionController.ClearBufferedActionRequest(AirWallJumpActionName);
        jumpActionBuffered = false;

        isLedgeClimbing = true;
        isJumping = false;
        isHighTimeLaunch = false;
        isApexEaseOutActive = false;
        apexEaseOutCompleted = false;
        apexEaseOutInitialVelocity = 0f;
        hasAerialAttackGravityEffect = false;
        aerialAttackGravityMultiplier = 1f;
        aerialAttackAnimationActive = false;
        forceFallAnimation = false;
        coyoteTimeCounter = 0f;
        ClearShotGravityBrake();

        rb.linearVelocity = Vector2.zero;
        rb.angularVelocity = 0f;
        rb.bodyType = RigidbodyType2D.Kinematic;
        rb.gravityScale = 0f;
        StartLedgeClimbTween(plan);
        return true;
    }

    private bool TryBuildLedgeClimbPlan(float direction, out LedgeClimbPlan plan)
    {
        plan = default;
        if (bodyCollider == null || actionController == null || actionController.GroundLayer.value == 0)
        {
            return false;
        }

        Bounds bounds = bodyCollider.bounds;
        float bodyHeight = Mathf.Max(0.01f, bounds.size.y);
        float expectedTopY = bounds.max.y - bodyHeight * ledgeContactHeightFromTop;
        float topTolerance = Mathf.Max(0.01f, bodyHeight * ledgeTopHeightTolerance);
        float sideProbeY = expectedTopY - topTolerance - ledgeSideProbeBelowTop;
        Vector2 directionVector = Vector2.right * direction;
        float sideStartX = direction > 0f
            ? bounds.max.x - wallProbeStartInset
            : bounds.min.x + wallProbeStartInset;
        Vector2 sideOrigin = new Vector2(sideStartX, sideProbeY);
        RaycastHit2D wallHit = Physics2D.Raycast(
            sideOrigin,
            directionVector,
            wallProbeDistance + wallProbeStartInset,
            actionController.GroundLayer);

        if (wallHit.collider == null ||
            Vector2.Dot(wallHit.normal, -directionVector) < minimumWallNormalX)
        {
            return false;
        }

        float edgeX = wallHit.point.x;
        float topProbeX = edgeX + direction * ledgeTopProbeInset;
        Vector2 topRayOrigin = new Vector2(topProbeX, expectedTopY + topTolerance);
        RaycastHit2D topHit = Physics2D.Raycast(
            topRayOrigin,
            Vector2.down,
            topTolerance * 2f + 0.02f,
            actionController.GroundLayer);

        if (topHit.collider == null || topHit.normal.y < minimumLedgeTopNormalY ||
            Mathf.Abs(topHit.point.y - expectedTopY) > topTolerance)
        {
            return false;
        }

        Vector2 colliderOffset = (Vector2)bounds.center - rb.position;
        float riseFraction = Mathf.Max(ledgeVerticalRiseFraction, ledgeContactHeightFromTop);
        float desiredRaisedTopY = topHit.point.y + bodyHeight * riseFraction;
        float raisedTopY = Mathf.Max(bounds.max.y, desiredRaisedTopY);
        Vector2 verticalTargetBoundsCenter = new Vector2(
            bounds.center.x,
            raisedTopY - bounds.extents.y);
        Vector2 finalBoundsCenter = new Vector2(
            edgeX + direction * (bounds.extents.x + ledgeLandingInset),
            topHit.point.y + bounds.extents.y + Mathf.Max(0.05f, ledgeLandingClearance));

        Vector2 verticalTarget = verticalTargetBoundsCenter - colliderOffset;
        Vector2 finalPosition = finalBoundsCenter - colliderOffset;
        float curveHeight = bodyHeight * ledgeCurveHeightFraction;
        float controlY = Mathf.Max(verticalTarget.y, finalPosition.y) + curveHeight;

        plan = new LedgeClimbPlan
        {
            colliderOffset = colliderOffset,
            colliderSize = bounds.size,
            verticalTarget = verticalTarget,
            finalPosition = finalPosition,
            curveControlPoint1 = new Vector2(verticalTarget.x, controlY),
            curveControlPoint2 = new Vector2(
                finalPosition.x - direction * (bounds.extents.x * 1.2f + ledgeLandingInset),
                controlY)
        };

        return true;
    }

    private bool IsLedgeClimbPathClear(LedgeClimbPlan plan, Vector2 startPosition)
    {
        Vector2 checkSize = plan.colliderSize * 0.9f;
        if (!IsLinearLedgePathClear(
                startPosition,
                plan.verticalTarget,
                plan.colliderOffset,
                checkSize))
        {
            return false;
        }

        if (IsLedgePositionBlocked(
                plan.finalPosition,
                plan.colliderOffset,
                plan.colliderSize * 0.98f))
        {
            return false;
        }

        const int curveSamples = 12;
        for (int i = 1; i <= curveSamples; i++)
        {
            float t = i / (float)curveSamples;
            Vector2 position = EvaluateLedgeCurve(
                plan.verticalTarget,
                plan.curveControlPoint1,
                plan.curveControlPoint2,
                plan.finalPosition,
                t);

            if (IsLedgePositionBlocked(position, plan.colliderOffset, checkSize))
            {
                return false;
            }
        }

        return true;
    }

    private void StartLedgeClimbTween(LedgeClimbPlan plan)
    {
        StopLedgeClimbTween();

        Vector2 startPosition = rb.position;
        float verticalDuration = Vector2.Distance(startPosition, plan.verticalTarget) /
                                 Mathf.Max(0.01f, ledgeVerticalSpeed);

        ledgeClimbSequence = DOTween.Sequence()
            .SetUpdate(UpdateType.Fixed)
            .SetLink(gameObject)
            .Append(
                rb.DOMove(plan.verticalTarget, Mathf.Max(0.01f, verticalDuration))
                    .SetEase(Ease.Linear))
            .Append(
                DOTween.To(
                        () => 0f,
                        progress =>
                        {
                            if (rb != null && isLedgeClimbing)
                            {
                                rb.MovePosition(EvaluateLedgeCurve(
                                    plan.verticalTarget,
                                    plan.curveControlPoint1,
                                    plan.curveControlPoint2,
                                    plan.finalPosition,
                                    progress));
                            }
                        },
                        1f,
                        Mathf.Max(0.01f, ledgeCurveDuration))
                    .SetEase(Ease.Linear))
            // Wait for the last Kinematic MovePosition to reach the body before
            // restoring dynamic physics at the landing position.
            .AppendInterval(Time.fixedDeltaTime)
            .OnComplete(() =>
            {
                ledgeClimbSequence = null;
                if (!isActiveAndEnabled || !isLedgeClimbing || rb == null)
                {
                    return;
                }

                rb.position = plan.finalPosition;
                rb.linearVelocity = Vector2.zero;
                rb.angularVelocity = 0f;
                FinishLedgeClimb();
            });
    }

    private void StopLedgeClimbTween()
    {
        if (ledgeClimbSequence != null)
        {
            ledgeClimbSequence.Kill();
            ledgeClimbSequence = null;
        }
    }

    private bool IsLinearLedgePathClear(
        Vector2 startPosition,
        Vector2 endPosition,
        Vector2 colliderOffset,
        Vector2 checkSize)
    {
        float distance = Vector2.Distance(startPosition, endPosition);
        int samples = Mathf.Max(1, Mathf.CeilToInt(distance / Mathf.Max(0.1f, checkSize.y * 0.15f)));

        for (int i = 1; i <= samples; i++)
        {
            Vector2 position = Vector2.Lerp(startPosition, endPosition, i / (float)samples);
            if (IsLedgePositionBlocked(position, colliderOffset, checkSize))
            {
                return false;
            }
        }

        return true;
    }

    private bool IsLedgePositionBlocked(Vector2 bodyPosition, Vector2 colliderOffset, Vector2 checkSize)
    {
        return Physics2D.OverlapBox(
                   bodyPosition + colliderOffset,
                   checkSize,
                   0f,
                   actionController.GroundLayer) != null;
    }

    private static Vector2 EvaluateLedgeCurve(
        Vector2 start,
        Vector2 control1,
        Vector2 control2,
        Vector2 end,
        float t)
    {
        float oneMinusT = 1f - t;
        return oneMinusT * oneMinusT * oneMinusT * start +
               3f * oneMinusT * oneMinusT * t * control1 +
               3f * oneMinusT * t * t * control2 +
               t * t * t * end;
    }

    private void FinishLedgeClimb()
    {
        isLedgeClimbing = false;
        StopLedgeClimbTween();
        isJumping = false;
        isHighTimeLaunch = false;
        isApexEaseOutActive = false;
        apexEaseOutCompleted = false;
        apexEaseOutInitialVelocity = 0f;
        forceFallAnimation = false;
        startY = rb.position.y;

        if (actionController != null)
        {
            actionController.ClearAction(LedgeClimbActionName);
        }

        if (rb != null)
        {
            rb.bodyType = ledgeOriginalBodyType;
            rb.linearVelocity = Vector2.zero;
            rb.angularVelocity = 0f;
        }

        RestoreGroundedJumpPose();
        ApplyDynamicGravity();
    }

    private bool HasWallContact()
    {
        return HasWallContact(-1f, out _) || HasWallContact(1f, out _);
    }

    private bool HasWallContact(float direction, out RaycastHit2D wallHit)
    {
        wallHit = default;
        if (bodyCollider == null || actionController == null || actionController.GroundLayer.value == 0)
        {
            return false;
        }

        Bounds bounds = bodyCollider.bounds;
        Vector2 directionVector = Vector2.right * direction;
        float startX = direction > 0f
            ? bounds.max.x - wallProbeStartInset
            : bounds.min.x + wallProbeStartInset;
        int probeCount = Mathf.Max(1, wallProbeCount);

        for (int i = 0; i < probeCount; i++)
        {
            Vector2 origin = new Vector2(
                startX,
                GetWallJumpProbeY(bounds, i, probeCount));
            RaycastHit2D hit = Physics2D.Raycast(
                origin,
                directionVector,
                wallProbeDistance + wallProbeStartInset,
                actionController.GroundLayer);

            if (hit.collider != null &&
                Vector2.Dot(hit.normal, -directionVector) >= minimumWallNormalX)
            {
                wallHit = hit;
                return true;
            }
        }

        return false;
    }

    private float GetWallJumpProbeY(Bounds bounds, int probeIndex, int probeCount)
    {
        float contactBandHeight = bounds.size.y * wallJumpContactHeightFromBottom;
        float bandFraction = probeCount == 1
            ? 0.5f
            : Mathf.Lerp(0.1f, 0.9f, probeIndex / (float)(probeCount - 1));
        return bounds.min.y + contactBandHeight * bandFraction;
    }

    private void TryExecuteAirWallJump()
    {
        if (actionController == null || !IsAirWallJumpRequestValid())
        {
            return;
        }

        // The ordinary jump already owns PlayerJump while airborne, so the
        // extra vertical jump can relaunch it without asking for the same action twice.
        if (actionController.CurrentActionName == nameof(PlayerJump))
        {
            TryExecuteAirWallJumpImmediately();
            return;
        }

        ActionRequestResult result = actionController.RequestActionWithBuffer(
            AirWallJumpActionName,
            jumpPriority,
            jumpBufferTime,
            IsAirWallJumpRequestValid,
            IsAirWallJumpRequestValid,
            TryExecuteAirWallJumpImmediately);

        if (result == ActionRequestResult.Rejected)
        {
            actionController.ClearBufferedActionRequest(AirWallJumpActionName);
        }
    }

    private bool IsAirWallJumpRequestValid()
    {
        return isActiveAndEnabled && enableAirWallJump && !isLedgeClimbing &&
               !IsGrounded && airWallJumpAvailable && jumpBufferCounter > 0f && HasWallContact();
    }

    private bool TryExecuteAirWallJumpImmediately()
    {
        if (!IsAirWallJumpRequestValid())
        {
            return false;
        }

        if (actionController.CurrentActionName != nameof(PlayerJump) &&
            !actionController.RequestAction(nameof(PlayerJump), jumpPriority, lockMovement, lockFacing: false))
        {
            return false;
        }

        airWallJumpAvailable = false;
        BeginJump(false, airWallJumpForce > 0f ? airWallJumpForce : jumpForce);
        return true;
    }

    public void BeginCrowdControlGravityControl()
    {
        crowdControlGravityControlled = true;
        crowdControlLaunchFall = false;
        isJumping = false;
        isHighTimeLaunch = false;
        isApexEaseOutActive = false;
        apexEaseOutCompleted = false;
        hasAerialAttackGravityEffect = false;
        aerialAttackGravityMultiplier = 1f;
        aerialAttackAnimationActive = false;
        forceFallAnimation = false;
        if (actionController != null)
        {
            actionController.ClearAction(nameof(PlayerJump));
        }

        if (rb != null)
        {
            rb.gravityScale = 0f;
        }
    }

    public void SetCrowdControlGravityScale(float gravityScale)
    {
        if (crowdControlGravityControlled && rb != null)
        {
            rb.gravityScale = Mathf.Max(0f, gravityScale);
        }
    }

    public void EndCrowdControlGravityControl(float releaseVerticalVelocity, bool endedWithUpwardMotion)
    {
        crowdControlGravityControlled = false;
        crowdControlLaunchFall = false;
        forceFallAnimation = !endedWithUpwardMotion &&
                             releaseVerticalVelocity < -animationVelocityThreshold;
        ApplyDynamicGravity();
    }

    public void BeginCrowdControlLaunchFall()
    {
        crowdControlGravityControlled = false;
        crowdControlLaunchFall = true;
        isJumping = false;
        isHighTimeLaunch = false;
        isApexEaseOutActive = false;
        apexEaseOutCompleted = false;
        ApplyDynamicGravity();
    }

    public void EndCrowdControlLaunchFall()
    {
        crowdControlGravityControlled = false;
        crowdControlLaunchFall = false;
        ApplyDynamicGravity();
    }

    private void TryExecuteJump()
    {
        if (actionController == null)
        {
            return;
        }

        ActionRequestResult result = actionController.RequestActionWithBuffer(
            nameof(PlayerJump),
            jumpPriority,
            jumpBufferTime,
            IsJumpRequestValid,
            IsJumpRequestValid,
            TryExecuteJumpImmediately);

        if (result == ActionRequestResult.Buffered)
        {
            jumpBufferCounter = 0f;
            jumpActionBuffered = true;
        }
        else if (result == ActionRequestResult.Started)
        {
            jumpActionBuffered = false;
        }
    }

    private bool IsJumpRequestValid()
    {
        return isActiveAndEnabled && !isLedgeClimbing && !isJumping && coyoteTimeCounter > 0f &&
               (jumpBufferCounter > 0f || jumpActionBuffered);
    }

    private bool TryExecuteJumpImmediately()
    {
        if (!IsJumpRequestValid() ||
            !actionController.RequestAction(nameof(PlayerJump), jumpPriority, lockMovement, lockFacing: false))
        {
            return false;
        }

        ExecuteJump();
        return true;
    }

    private void ExecuteJump()
    {
        BeginJump(false, jumpForce);
    }

    /// <summary>
    /// Starts High Time's launch with the normal jump's force, gravity, height
    /// limit, and shared apex easing, while leaving the aerial attack in control
    /// of the rising animation.
    /// </summary>
    public void BeginHighTimeJump()
    {
        BeginJump(true, jumpForce);
    }

    private void BeginJump(bool highTimeLaunch, float launchForce)
    {
        isJumping = true;
        hasLeftGroundSinceJumpStart = false;
        isHighTimeLaunch = highTimeLaunch;
        startY = rb.position.y;
        isApexEaseOutActive = ShouldUseApexEaseOut(launchForce, maxJumpHeight);
        apexEaseOutCompleted = false;
        apexEaseOutInitialVelocity = isApexEaseOutActive
            ? GetApexEaseOutInitialVelocity(launchForce, maxJumpHeight)
            : 0f;
        airborneDuration = 0f;
        hasAerialAttackGravityEffect = false;
        aerialAttackGravityMultiplier = 1f;
        ClearShotGravityBrake();
        aerialAttackAnimationActive = false;
        forceFallAnimation = false;
        
        // Triệt tiêu ngay bộ đếm để không bị lặp đòn nhảy
        jumpBufferCounter = 0f;
        jumpActionBuffered = false;
        coyoteTimeCounter = 0f;

        rb.linearVelocity = new Vector2(
            rb.linearVelocity.x,
            isApexEaseOutActive ? apexEaseOutInitialVelocity : launchForce);
        if (!jumpSoundEvent.IsNull)
        {
            RuntimeManager.PlayOneShot(jumpSoundEvent, transform.position);
        }
        if (isApexEaseOutActive)
        {
            // The eased speed curve owns the final ascent; gravity resumes as
            // soon as the configured apex is reached.
            rb.gravityScale = 0f;
        }

        if (highTimeLaunch)
        {
            // The aerial attack clip covers the launch. Clear any buffered Jump
            // trigger so the Animator can transition directly to Fall afterward.
            ResetAnimatorTriggerIfAvailable(jumpTriggerParameter);
        }
        else
        {
            // Normal jumps keep their existing Jump animation behavior.
            SetAnimatorTriggerIfAvailable(jumpTriggerParameter);
        }
    }

    private void EndJump()
    {
        isJumping = false;
        hasLeftGroundSinceJumpStart = false;
        isHighTimeLaunch = false;
        isApexEaseOutActive = false;
        apexEaseOutCompleted = false;
        apexEaseOutInitialVelocity = 0f;

        if (actionController != null)
        {
            actionController.ClearAction(nameof(PlayerJump));
        }
    }

    private void RestoreGroundedJumpPose()
    {
        if (animator == null || actionController == null || isJumping || isLedgeClimbing ||
            actionController.CurrentActionName != "Idle")
        {
            return;
        }

        ResetAnimatorTriggerIfAvailable(jumpTriggerParameter);
        bool isMoving = HasAnimatorParameter("isMoving", AnimatorControllerParameterType.Bool) &&
                        animator.GetBool("isMoving");
        int destinationState = Animator.StringToHash(
            isMoving ? "Base Layer.Run" : "Base Layer.Idle");
        if (!animator.HasState(0, destinationState))
        {
            destinationState = Animator.StringToHash("Base Layer.Idle");
        }

        if (animator.HasState(0, destinationState))
        {
            animator.Play(destinationState, 0, 0f);
        }
    }

    private void ApplyDynamicGravity()
    {
        if (isLedgeClimbing)
        {
            rb.gravityScale = 0f;
            return;
        }

        if (crowdControlGravityControlled)
        {
            rb.gravityScale = 0f;
            return;
        }

        float baseGravity = isApexEaseOutActive ? 0f : NormalGravityScale;

        float attackGravityMultiplier = 1f;
        if (hasAerialAttackGravityEffect)
        {
            float recoveryProgress = 0f;
            if (airborneDuration > aerialAttackGravityGraceDuration)
            {
                recoveryProgress = aerialAttackGravityRecoveryDuration <= 0f
                    ? 1f
                    : Mathf.Clamp01((airborneDuration - aerialAttackGravityGraceDuration) /
                                   aerialAttackGravityRecoveryDuration);
            }

            attackGravityMultiplier = Mathf.Lerp(aerialAttackGravityMultiplier, 1f, recoveryProgress);
        }

        float shotGravityMultiplier = 1f;
        if (shotGravityBrakeActive && shotGravityGraceTimer > 0f)
        {
            shotGravityMultiplier = shotGravityBrakeMultiplier;
        }
        else if (shotGravityBrakeActive && shotGravityBrakeRecoveryDuration > 0f)
        {
            float recoveryProgress = Mathf.Clamp01(shotGravityRecoveryElapsed / shotGravityBrakeRecoveryDuration);
            shotGravityMultiplier = Mathf.Lerp(shotGravityBrakeMultiplier, 1f, recoveryProgress);
        }

        // If another aerial move already has a stronger brake, keep the
        // stronger effect instead of multiplying the two and over-braking.
        rb.gravityScale = baseGravity * Mathf.Min(attackGravityMultiplier, shotGravityMultiplier);
    }

    /// <summary>
    /// Resets the airborne projectile gravity grace period when a projectile
    /// actually leaves the muzzle. This does not claim an action or change the
    /// jump animation state.
    /// </summary>
    public void ApplyShotGravityBrake(
        float gravityMultiplier,
        float graceDuration,
        float recoveryDuration,
        float maxFallSpeed)
    {
        if (rb == null || !IsAirborne || crowdControlGravityControlled || isLedgeClimbing)
        {
            return;
        }

        shotGravityBrakeMultiplier = Mathf.Clamp(gravityMultiplier, 0.001f, 1f);
        shotGravityBrakeActive = true;
        shotGravityGraceTimer = Mathf.Max(0f, graceDuration);
        shotGravityRecoveryElapsed = 0f;
        shotGravityBrakeRecoveryDuration = Mathf.Max(0f, recoveryDuration);

        // Hand off from the special zero-gravity apex easing to the gravity
        // brake requested by this shot, while leaving the jump's vertical
        // velocity intact.
        if (isApexEaseOutActive)
        {
            isApexEaseOutActive = false;
            apexEaseOutInitialVelocity = 0f;
        }

        if (rb.linearVelocity.y < 0f)
        {
            float fallLimit = Mathf.Max(0.01f, maxFallSpeed);
            rb.linearVelocity = new Vector2(rb.linearVelocity.x, Mathf.Max(rb.linearVelocity.y, -fallLimit));
        }

        ApplyDynamicGravity();
    }

    private void UpdateShotGravityBrakeTimers()
    {
        if (!shotGravityBrakeActive) return;

        if (shotGravityGraceTimer > 0f)
        {
            shotGravityGraceTimer = Mathf.Max(0f, shotGravityGraceTimer - Time.fixedDeltaTime);
            return;
        }

        if (shotGravityBrakeRecoveryDuration <= 0f)
        {
            ClearShotGravityBrake();
            return;
        }

        shotGravityRecoveryElapsed = Mathf.Min(
            shotGravityBrakeRecoveryDuration,
            shotGravityRecoveryElapsed + Time.fixedDeltaTime);
        if (shotGravityRecoveryElapsed >= shotGravityBrakeRecoveryDuration)
            ClearShotGravityBrake();
    }

    private void ClearShotGravityBrake()
    {
        shotGravityBrakeActive = false;
        shotGravityBrakeMultiplier = 1f;
        shotGravityGraceTimer = 0f;
        shotGravityRecoveryElapsed = 0f;
        shotGravityBrakeRecoveryDuration = 0f;
    }

    private void UpdateApexEaseOut()
    {
        float targetHeight = Mathf.Max(0f, maxJumpHeight);
        float currentHeight = rb.position.y - startY;
        float remainingHeight = targetHeight - currentHeight;
        float heightTolerance = Mathf.Max(0.000001f, Mathf.Min(0.001f, targetHeight * 0.001f));

        if (remainingHeight <= heightTolerance)
        {
            rb.position = new Vector2(rb.position.x, startY + targetHeight);
            StopJumpAscent(false);
            return;
        }

        if (rb.linearVelocity.y <= 0f && currentHeight > heightTolerance)
        {
            // Hand the body back to normal gravity if something stopped the
            // ascent before it reached the configured apex.
            StopJumpAscent(true);
            return;
        }

        float heightProgressRemaining = Mathf.Clamp01(remainingHeight / targetHeight);
        float easedVelocity = apexEaseOutInitialVelocity *
                              Mathf.Pow(heightProgressRemaining, Mathf.Clamp(apexEaseOutExponent, 0.5f, 0.95f));

        // Limit the last physics step to the remaining distance so extreme
        // speed-to-height ratios cannot overshoot the apex.
        float maxStepVelocity = remainingHeight / Mathf.Max(Time.fixedDeltaTime, 0.001f);
        rb.linearVelocity = new Vector2(rb.linearVelocity.x, Mathf.Min(easedVelocity, maxStepVelocity));
    }

    private void OnCollisionEnter2D(Collision2D collision)
    {
        if (HitReceiver.IsHitStopped(this))
        {
            return;
        }

        HandleCeilingCollision(collision);
    }

    private void OnCollisionStay2D(Collision2D collision)
    {
        if (HitReceiver.IsHitStopped(this))
        {
            return;
        }

        HandleCeilingCollision(collision);
    }

    private void HandleCeilingCollision(Collision2D collision)
    {
        if (!isJumping || collision == null)
        {
            return;
        }

        // Only solid Ground surfaces should stop the jump when hit from below.
        // OneWayPlatform contacts must not cancel upward movement here.
        if (collision.gameObject.layer != LayerMask.NameToLayer("Ground"))
        {
            return;
        }

        for (int i = 0; i < collision.contactCount; i++)
        {
            if (collision.GetContact(i).normal.y < -0.5f)
            {
                StopJumpAscent(true);
                return;
            }
        }
    }

    private void StopJumpAscent(bool forceFallPose)
    {
        if (rb.linearVelocity.y > 0f)
        {
            rb.linearVelocity = new Vector2(rb.linearVelocity.x, 0f);
        }

        isApexEaseOutActive = false;
        apexEaseOutCompleted = true;
        apexEaseOutInitialVelocity = 0f;

        if (forceFallPose && !isHighTimeLaunch && !IsGrounded)
        {
            forceFallAnimation = true;
        }

        ApplyDynamicGravity();
    }

    private bool ShouldUseApexEaseOut(float launchVelocity, float targetHeight)
    {
        if (launchVelocity <= 0f || targetHeight <= 0f)
        {
            return false;
        }

        float gravity = Mathf.Abs(Physics2D.gravity.y * upwardGravity);
        if (gravity <= 0.001f)
        {
            return true;
        }

        float naturalApexHeight = launchVelocity * launchVelocity / (2f * gravity);
        return naturalApexHeight > targetHeight;
    }

    private float GetApexEaseOutInitialVelocity(float configuredVelocity, float targetHeight)
    {
        float easeOutExponent = Mathf.Clamp(apexEaseOutExponent, 0.5f, 0.95f);
        float minimumEaseDuration = Mathf.Max(Time.fixedDeltaTime, 0.001f) * MinimumApexEaseOutSteps;
        float maxVelocityForEaseDuration = targetHeight /
                                           ((1f - easeOutExponent) * minimumEaseDuration);

        // Keep enough physics steps for the easing to remain visible even when
        // the configured launch speed is extreme for a very short jump.
        return Mathf.Min(configuredVelocity, maxVelocityForEaseDuration);
    }

    private float GetApexEaseOutDuration(float remainingHeight, float totalEaseHeight, float initialVelocity)
    {
        if (remainingHeight <= 0f || totalEaseHeight <= 0f || initialVelocity <= 0f)
        {
            return 0f;
        }

        float easeOutExponent = Mathf.Clamp(apexEaseOutExponent, 0.5f, 0.95f);
        float remainingProgress = Mathf.Clamp01(remainingHeight / totalEaseHeight);
        return totalEaseHeight / (initialVelocity * (1f - easeOutExponent)) *
               Mathf.Pow(remainingProgress, 1f - easeOutExponent);
    }

    /// <summary>
    /// Called after an aerial action has acquired action priority. Stops upward
    /// motion, interrupts the jump state, and starts this attack's gravity brake.
    /// Returns false if the character has already landed.
    /// </summary>
    public bool BeginAerialAttack(float gravityBrakeMultiplier)
    {
        return BeginAerialAttackInternal(gravityBrakeMultiplier, true);
    }

    /// <summary>
    /// Stops upward motion for an aerial Blaster shot and applies its short,
    /// independent shot-gravity brake before returning to the normal fall.
    /// </summary>
    public bool BeginAerialBlasterShot(
        float gravityBrakeMultiplier,
        float graceDuration,
        float recoveryDuration,
        float maxFallSpeed)
    {
        if (IsGrounded || rb == null)
        {
            return false;
        }

        // A Blaster shot is a brief projectile-style brake, not a full aerial
        // attack. Keep the normal airborne timer untouched so gravity returns
        // to the ordinary fall as soon as the short shot brake recovers.
        hasAerialAttackGravityEffect = false;
        aerialAttackGravityMultiplier = 1f;
        aerialAttackAnimationActive = false;
        isApexEaseOutActive = false;
        apexEaseOutCompleted = false;
        apexEaseOutInitialVelocity = 0f;
        isJumping = false;
        isHighTimeLaunch = false;
        jumpBufferCounter = 0f;
        coyoteTimeCounter = 0f;
        forceFallAnimation = true;

        if (rb.linearVelocity.y > 0f)
            rb.linearVelocity = new Vector2(rb.linearVelocity.x, 0f);

        ApplyShotGravityBrake(
            gravityBrakeMultiplier,
            graceDuration,
            recoveryDuration,
            maxFallSpeed);

        if (actionController != null && actionController.CurrentActionName == nameof(PlayerJump))
            actionController.ClearAction(nameof(PlayerJump));

        ResetAnimatorTriggerIfAvailable(jumpTriggerParameter);
        return true;
    }

    private bool BeginAerialAttackInternal(float gravityBrakeMultiplier, bool ownsAerialAnimation)
    {
        if (IsGrounded || rb == null)
        {
            return false;
        }

        float requestedMultiplier = Mathf.Clamp(gravityBrakeMultiplier, 0.001f, 1f);
        aerialAttackGravityMultiplier = requestedMultiplier;

        hasAerialAttackGravityEffect = true;
        aerialAttackAnimationActive = ownsAerialAnimation;
        forceFallAnimation = !ownsAerialAnimation;
        isApexEaseOutActive = false;
        apexEaseOutCompleted = false;
        apexEaseOutInitialVelocity = 0f;

        float verticalVelocity = rb.linearVelocity.y;
        if (verticalVelocity > 0f)
        {
            verticalVelocity = 0f;
        }
        else
        {
            // Gravity reduction affects acceleration, not existing fall speed.
            // Cap downward velocity on each hit so an attack can brake a fast fall.
            verticalVelocity = Mathf.Max(verticalVelocity, -aerialAttackMaxFallSpeed);
        }

        rb.linearVelocity = new Vector2(rb.linearVelocity.x, verticalVelocity);
        ApplyDynamicGravity();

        isJumping = false;
        isHighTimeLaunch = false;
        jumpBufferCounter = 0f;
        coyoteTimeCounter = 0f;

        if (actionController != null &&
            actionController.CurrentActionName == nameof(PlayerJump))
        {
            actionController.ClearAction(nameof(PlayerJump));
        }

        ResetAnimatorTriggerIfAvailable(jumpTriggerParameter);
        return true;
    }

    /// <summary>
    /// Ends aerial attack animation ownership and restores normal gravity.
    /// A normally completed aerial attack also requests the fall pose.
    /// </summary>
    public void EndAerialAttack(bool returnToFallAnimation = true)
    {
        aerialAttackAnimationActive = false;
        forceFallAnimation = returnToFallAnimation && !IsGrounded;
        hasAerialAttackGravityEffect = false;
        aerialAttackGravityMultiplier = 1f;

        // Restore gravity as soon as the attack ends instead of carrying the
        // brake through the rest of the fall.
        if (rb != null)
        {
            ApplyDynamicGravity();
        }
    }

    private void UpdateAnimationState()
    {
        if (animator == null)
        {
            return;
        }

        bool isFalling = !isLedgeClimbing && !aerialAttackAnimationActive &&
                         (forceFallAnimation || CheckIsFalling());

        SetAnimatorBoolIfAvailable(groundedBoolParameter, IsGrounded && !isLedgeClimbing);
        SetAnimatorBoolIfAvailable(fallingBoolParameter, isFalling);
        SetAnimatorFloatIfAvailable(verticalVelocityParameter, isLedgeClimbing ? 0f : rb.linearVelocity.y);
    }

    private bool CheckIsFalling()
    {
        return !IsGrounded && rb.linearVelocity.y < -animationVelocityThreshold;
    }

    private bool HasAnimatorParameter(string parameterName, AnimatorControllerParameterType parameterType)
    {
        if (animator == null || string.IsNullOrWhiteSpace(parameterName))
        {
            return false;
        }

        foreach (AnimatorControllerParameter parameter in animator.parameters)
        {
            if (parameter.name == parameterName && parameter.type == parameterType)
            {
                return true;
            }
        }

        return false;
    }

    private void SetAnimatorTriggerIfAvailable(string parameterName)
    {
        if (HasAnimatorParameter(parameterName, AnimatorControllerParameterType.Trigger))
        {
            animator.ResetTrigger(parameterName);
            animator.SetTrigger(parameterName);
        }
    }

    private void ResetAnimatorTriggerIfAvailable(string parameterName)
    {
        if (HasAnimatorParameter(parameterName, AnimatorControllerParameterType.Trigger))
        {
            animator.ResetTrigger(parameterName);
        }
    }

    private void SetAnimatorBoolIfAvailable(string parameterName, bool value)
    {
        if (HasAnimatorParameter(parameterName, AnimatorControllerParameterType.Bool))
        {
            animator.SetBool(parameterName, value);
        }
    }

    private void SetAnimatorFloatIfAvailable(string parameterName, float value)
    {
        if (HasAnimatorParameter(parameterName, AnimatorControllerParameterType.Float))
        {
            animator.SetFloat(parameterName, value);
        }
    }

    private void OnDrawGizmosSelected()
    {
        Collider2D selectedBodyCollider = bodyCollider != null ? bodyCollider : GetComponent<Collider2D>();
        ActionController selectedActionController = actionController != null
            ? actionController
            : GetComponent<ActionController>();
        if (selectedBodyCollider == null)
        {
            return;
        }

        Bounds bounds = selectedBodyCollider.bounds;
        int probeCount = Mathf.Max(1, wallProbeCount);
        float probeLength = wallProbeDistance + wallProbeStartInset;
        float contactBandHeight = bounds.size.y * wallJumpContactHeightFromBottom;
        bool canQueryGround = selectedActionController != null &&
                              selectedActionController.GroundLayer.value != 0;

        Gizmos.color = Color.magenta;
        Gizmos.DrawWireCube(
            new Vector3(bounds.center.x, bounds.min.y + contactBandHeight * 0.5f, bounds.center.z),
            new Vector3(bounds.size.x, contactBandHeight, 0f));

        for (int sideIndex = 0; sideIndex < 2; sideIndex++)
        {
            float direction = sideIndex == 0 ? -1f : 1f;
            Vector2 directionVector = Vector2.right * direction;
            float startX = direction > 0f
                ? bounds.max.x - wallProbeStartInset
                : bounds.min.x + wallProbeStartInset;

            for (int i = 0; i < probeCount; i++)
            {
                Vector2 origin = new Vector2(
                    startX,
                    GetWallJumpProbeY(bounds, i, probeCount));
                RaycastHit2D hit = canQueryGround
                    ? Physics2D.Raycast(
                        origin,
                        directionVector,
                        probeLength,
                        selectedActionController.GroundLayer)
                    : default;
                bool isWall = hit.collider != null &&
                              Vector2.Dot(hit.normal, -directionVector) >= minimumWallNormalX;

                Gizmos.color = isWall ? Color.green : Color.yellow;
                Gizmos.DrawLine(origin, origin + directionVector * probeLength);
            }
        }

        float ledgeProbeY = bounds.max.y - bounds.size.y * ledgeContactHeightFromTop;
        Gizmos.color = Color.cyan;
        Gizmos.DrawLine(
            new Vector2(bounds.min.x, ledgeProbeY),
            new Vector2(bounds.max.x, ledgeProbeY));
    }

    private void OnDisable()
    {
        RestoreDropThroughCollision();

        if (actionController != null)
        {
            actionController.ActionStarted -= HandleActionStarted;
        }
        if (actionController != null)
        {
            actionController.ClearBufferedActionRequest(nameof(PlayerJump));
            actionController.ClearBufferedActionRequest(AirWallJumpActionName);
            actionController.ClearAction(LedgeClimbActionName);
        }

        if (isLedgeClimbing && rb != null)
        {
            StopLedgeClimbTween();
            rb.bodyType = ledgeOriginalBodyType;
            rb.linearVelocity = Vector2.zero;
            rb.angularVelocity = 0f;
        }
        isLedgeClimbing = false;
        airWallJumpAvailable = true;
        EndJump();
        hasAerialAttackGravityEffect = false;
        aerialAttackGravityMultiplier = 1f;
        ClearShotGravityBrake();
        aerialAttackAnimationActive = false;
        forceFallAnimation = false;
        crowdControlGravityControlled = false;
        crowdControlLaunchFall = false;
        airborneDuration = 0f;
        jumpBufferCounter = 0f;
        jumpActionBuffered = false;
        hasLeftGroundSinceJumpStart = false;

        if (rb != null)
        {
            rb.gravityScale = 1f;
        }
    }

    private void RestoreDropThroughCollision()
    {
        if (dropThroughPlatform != null && bodyCollider != null)
        {
            Physics2D.IgnoreCollision(bodyCollider, dropThroughPlatform, false);
        }

        dropThroughPlatform = null;
        dropThroughTimer = 0f;
    }
}

