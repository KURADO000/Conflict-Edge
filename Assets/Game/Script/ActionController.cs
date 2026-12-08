using System;
using UnityEngine;

public enum ActionRequestResult
{
    Rejected,
    Started,
    Buffered
}

[DefaultExecutionOrder(-100)]
public class ActionController : MonoBehaviour
{
    /// <summary>Raised when an action begins and takes effect on the character.</summary>
    public event Action<string> ActionStarted;
    /// <summary>Raised immediately when the shared ground check detects a landing.</summary>
    public event Action Landed;

    private sealed class BufferedActionRequest
    {
        public string actionName;
        public int priority;
        public float remaining;
        public Func<bool> isStillValid;
        public Func<bool> canStartNow;
        public Func<bool> tryStart;
    }

    [Header("Ground Check")]
    [Tooltip("Empty Transform đặt ở tâm vùng kiểm tra dưới chân.")]
    [SerializeField] private Transform groundCheck;

    [Tooltip("Vùng kiểm tra theo đơn vị world: X là bề rộng các tia, Y là khoảng dò xuống.")]
    [SerializeField] private Vector2 groundCheckSize = new Vector2(1f, 0.1f);

    [Tooltip("Số tia kiểm tra trải đều theo chiều rộng chân. Nhiều tia giúp vẫn nhận đất gần mép platform.")]
    [SerializeField, Min(2)] private int groundRayCount = 5;

    [Tooltip("Phần bề rộng lùi vào mỗi bên để tia không bắt đầu bên trong tường khi nhân vật áp sát tường.")]
    [SerializeField, Min(0f)] private float groundRayInset = 0.05f;

    [Tooltip("Khoảng nới thêm chiều dài tia xuống dưới vùng Ground Check.")]
    [SerializeField, Min(0f)] private float groundRayExtraDistance = 0.05f;

    [Tooltip("Ngưỡng hướng lên của mặt tiếp xúc. 0.65 loại tường đứng nhưng vẫn nhận các mặt dốc vừa phải.")]
    [SerializeField, Range(0f, 1f)] private float minimumGroundNormalY = 0.65f;

    [Tooltip("Các layer được xem là mặt đất.")]
    [SerializeField] private LayerMask groundLayer;

    // Độ ưu tiên của hành động đang chạy
    public int CurrentPriority { get; private set; } = 0;
    
    // Tên hành động đang chạy
    public string CurrentActionName { get; private set; } = "Idle";

    // Cờ báo hiệu xem hành động hiện tại có đang khóa di chuyển ngang hay không
    public bool IsMovementLocked { get; private set; } = false;

    // Khóa hướng nhìn trong suốt một hành động, để mọi skill dùng chung.
    public bool IsFacingLocked { get; private set; } = false;

    private float lockedFacingDirection = 1f;
    private float pendingFacingDirection;
    private bool hasPendingFacingDirection;
    private float movementInputDirection;
    private bool startingBufferedActionRequest;
    private Collider2D bodyCollider;
    private Collider2D temporarilyIgnoredGroundCollider;
    private float temporarilyIgnoredGroundColliderTimer;

    // A single pending action input avoids unexpectedly chaining multiple
    // stale actions after the current action releases ownership.
    private BufferedActionRequest bufferedActionRequest;

    // Kết quả kiểm tra mặt đất
    public bool IsGrounded { get; private set; }
    public LayerMask GroundLayer
    {
        get
        {
            int oneWayPlatformLayer = LayerMask.NameToLayer("OneWayPlatform");
            if (oneWayPlatformLayer < 0)
            {
                return groundLayer;
            }

            return groundLayer | (1 << oneWayPlatformLayer);
        }
    }

    private void Awake()
    {
        bodyCollider = GetComponent<Collider2D>();
        UpdateGroundedState();
    }

    private void Update()
    {
        // Ground transitions still need to be observed during hit stop so
        // landing feedback does not wait for the freeze to end.
        UpdateGroundedState();

        if (HitReceiver.IsHitStopped(this))
        {
            return;
        }

        if (temporarilyIgnoredGroundColliderTimer > 0f)
        {
            temporarilyIgnoredGroundColliderTimer -= Time.deltaTime;
            if (temporarilyIgnoredGroundColliderTimer <= 0f)
            {
                temporarilyIgnoredGroundCollider = null;
            }
        }

        UpdateBufferedActionRequest();
    }

    public void IgnoreGroundColliderTemporarily(Collider2D collider, float duration)
    {
        temporarilyIgnoredGroundCollider = collider;
        temporarilyIgnoredGroundColliderTimer = Mathf.Max(0f, duration);
    }

    private void UpdateGroundedState()
    {
        bool wasGrounded = IsGrounded;
        IsGrounded = false;
        if (groundCheck == null)
        {
            return;
        }

        int rayCount = Mathf.Max(2, groundRayCount);
        float halfWidth = GetGroundRayHalfWidth();
        float rayStartY = groundCheck.position.y + groundCheckSize.y * 0.5f;
        float rayDistance = groundCheckSize.y + groundRayExtraDistance;

        for (int i = 0; i < rayCount; i++)
        {
            float t = i / (float)(rayCount - 1);
            float x = Mathf.Lerp(groundCheck.position.x - halfWidth, groundCheck.position.x + halfWidth, t);
            Vector2 rayOrigin = new Vector2(x, rayStartY);
            RaycastHit2D hit = Physics2D.Raycast(rayOrigin, Vector2.down, rayDistance, GroundLayer);

            if (hit.collider != null && hit.collider != temporarilyIgnoredGroundCollider &&
                hit.normal.y >= minimumGroundNormalY)
            {
                IsGrounded = true;
                break;
            }
        }

        if (!wasGrounded && IsGrounded)
        {
            Landed?.Invoke();
        }
    }

    private void OnCollisionEnter2D(Collision2D collision)
    {
        if (collision == null || collision.collider == null)
        {
            return;
        }

        int otherLayer = collision.collider.gameObject.layer;
        if ((GroundLayer.value & (1 << otherLayer)) == 0)
        {
            return;
        }

        bool hasGroundFacingContact = false;
        for (int i = 0; i < collision.contactCount; i++)
        {
            if (collision.GetContact(i).normal.y < minimumGroundNormalY)
            {
                continue;
            }

            hasGroundFacingContact = true;
            break;
        }

        if (hasGroundFacingContact)
        {
            // A beveled wall corner can produce an upward-facing contact too.
            // Confirm support with the ground rays before reporting a landing.
            UpdateGroundedState();
        }
    }

    private float GetGroundRayHalfWidth()
    {
        if (bodyCollider == null)
        {
            bodyCollider = GetComponent<Collider2D>();
        }

        float rayWidth = groundCheckSize.x;
        if (bodyCollider != null)
        {
            rayWidth = Mathf.Min(rayWidth, bodyCollider.bounds.size.x);
        }

        return Mathf.Max(0f, rayWidth * 0.5f - groundRayInset);
    }

    /// <summary>
    /// Xin phép thực hiện hành động mới.
    /// Trả về true nếu chưa có action hoặc priority mới lớn hơn nghiêm ngặt
    /// priority hiện tại.
    /// Skill mặc định khóa hướng mặt; truyền lockFacing: false cho hành động
    /// không phải skill mà vẫn cho phép quay mặt, chẳng hạn nhảy thường.
    /// </summary>
    public bool RequestAction(
        string actionName,
        int priority,
        bool lockMovement = false,
        bool lockFacing = true)
    {
        if (HitReceiver.IsHitStopped(this))
        {
            return false;
        }

        if (CurrentActionName == "Idle" || priority > CurrentPriority)
        {
            // A newly accepted action owns its own facing intent. Movement
            // input during this action will be queued again by PlayerMovement.
            pendingFacingDirection = 0f;
            hasPendingFacingDirection = false;

            CurrentPriority = priority;
            CurrentActionName = actionName;
            IsMovementLocked = lockMovement;
            IsFacingLocked = lockFacing;

            if (lockFacing)
            {
                CaptureFacingDirection();

                // A buffered action starts after the action that owned control
                // releases it. If that action also locks movement, aim it from
                // the player's current horizontal input instead of stale facing.
                if (startingBufferedActionRequest && lockMovement &&
                    Mathf.Abs(movementInputDirection) > 0.01f)
                {
                    lockedFacingDirection = Mathf.Sign(movementInputDirection);
                    ApplyFacingDirection();
                }
            }

            NotifyActionStarted(actionName);
            return true;
        }

        return false;
    }

    /// <summary>
    /// Try to start an action immediately when its gameplay conditions allow
    /// it and it can interrupt the current action. Otherwise, accept a valid
    /// input into the shared buffer when its buffer duration is positive.
    /// Priority controls interruption only; it does not reject a buffered input.
    /// A newly buffered request replaces the previous queued input, while an immediate
    /// action of another type leaves that input waiting behind it.
    /// The callback should contain the action's usual start logic (including
    /// its RequestAction call). canStartNow checks cooldowns or other start
    /// conditions; isStillValid cancels the request if its gameplay context ends.
    /// </summary>
    public ActionRequestResult RequestActionWithBuffer(
        string actionName,
        int priority,
        float bufferDuration,
        Func<bool> isStillValid,
        Func<bool> canStartNow,
        Func<bool> tryStart)
    {
        if (HitReceiver.IsHitStopped(this) || tryStart == null || isStillValid == null ||
            canStartNow == null || !isStillValid())
        {
            return ActionRequestResult.Rejected;
        }

        bool canInterruptCurrentAction = CurrentActionName == "Idle" || priority > CurrentPriority;
        if (canInterruptCurrentAction && canStartNow() && tryStart())
        {
            // A higher-priority action can start now without discarding a
            // different valid input that is already waiting behind this action.
            ClearBufferedActionRequest(actionName);
            return ActionRequestResult.Started;
        }

        if (bufferDuration <= 0f)
        {
            return ActionRequestResult.Rejected;
        }

        bufferedActionRequest = new BufferedActionRequest
        {
            actionName = actionName,
            priority = priority,
            remaining = bufferDuration,
            isStillValid = isStillValid,
            canStartNow = canStartNow,
            tryStart = tryStart
        };
        return ActionRequestResult.Buffered;
    }

    /// <summary>Discard a pending input owned by a specific action component.</summary>
    public void ClearBufferedActionRequest(string actionName)
    {
        if (bufferedActionRequest != null && bufferedActionRequest.actionName == actionName)
        {
            bufferedActionRequest = null;
        }
    }

    private void UpdateBufferedActionRequest()
    {
        BufferedActionRequest request = bufferedActionRequest;
        if (request == null)
        {
            return;
        }

        if (!request.isStillValid())
        {
            if (bufferedActionRequest == request)
            {
                bufferedActionRequest = null;
            }
            return;
        }

        bool actionIsRunning = CurrentActionName != "Idle";
        if (actionIsRunning && request.priority <= CurrentPriority)
        {
            // Keep a blocked input for the full length of the action that owns
            // control. Its buffer window starts once that action releases.
            return;
        }

        if (!request.canStartNow())
        {
            // A priority blocker pauses the buffer. When priority allows the
            // action, other conditions (such as cooldown) consume its window.
            if (!actionIsRunning || request.priority > CurrentPriority)
            {
                request.remaining -= Time.deltaTime;
                if (request.remaining <= 0f && bufferedActionRequest == request)
                {
                    bufferedActionRequest = null;
                }
            }
            return;
        }

        // Remove before invoking the callback so action-start callbacks can
        // enqueue a fresh request without this one overwriting it afterward.
        bufferedActionRequest = null;
        bool started = TryStartBufferedAction(request.tryStart);

        if (!started && CurrentActionName != request.actionName &&
            request.isStillValid() && bufferedActionRequest == null)
        {
            // Conditions such as a cooldown may have delayed the start. Keep
            // the request for its remaining grace window, pausing only while
            // an equal-or-higher priority action blocks it.
            if (CurrentActionName == "Idle" || request.priority > CurrentPriority)
            {
                request.remaining -= Time.deltaTime;
            }

            if (request.remaining > 0f)
            {
                bufferedActionRequest = request;
            }
        }
    }

    private void NotifyActionStarted(string actionName)
    {
        if (!string.IsNullOrWhiteSpace(actionName))
        {
            ActionStarted?.Invoke(actionName);
        }
    }

    /// <summary>
    /// Báo kết thúc hành động để trả độ ưu tiên về 0 (Idle) và mở khóa di chuyển
    /// </summary>
    public void ClearAction(string actionName)
    {
        if (CurrentActionName == actionName)
        {
            CurrentPriority = 0;
            CurrentActionName = "Idle";
            IsMovementLocked = false;
            IsFacingLocked = false;

            if (hasPendingFacingDirection)
            {
                lockedFacingDirection = pendingFacingDirection;
                ApplyFacingDirection();
            }

            pendingFacingDirection = 0f;
            hasPendingFacingDirection = false;
        }
    }

    /// <summary>
    /// Keeps the latest movement facing intent while an action locks facing,
    /// so it can be applied as soon as that action releases the lock.
    /// Passing zero clears the queued intent.
    /// </summary>
    public void SetPendingFacingDirection(float direction)
    {
        if (!IsFacingLocked)
        {
            return;
        }

        if (Mathf.Approximately(direction, 0f))
        {
            pendingFacingDirection = 0f;
            hasPendingFacingDirection = false;
            return;
        }

        pendingFacingDirection = Mathf.Sign(direction);
        hasPendingFacingDirection = true;
    }

    /// <summary>Stores the latest horizontal movement input for buffered starts.</summary>
    public void SetMovementInputDirection(float direction)
    {
        movementInputDirection = Mathf.Abs(direction) > 0.01f ? Mathf.Sign(direction) : 0f;
    }

    /// <summary>
    /// Runs an action that was delayed by an input buffer. The direction is
    /// resolved at this moment, when the action is actually allowed to begin.
    /// </summary>
    public bool TryStartBufferedAction(Func<bool> tryStart, bool updateCurrentLockedFacing = false)
    {
        if (tryStart == null)
        {
            return false;
        }

        bool wasStartingBufferedActionRequest = startingBufferedActionRequest;
        startingBufferedActionRequest = true;
        try
        {
            if (updateCurrentLockedFacing)
            {
                ApplyBufferedMovementDirectionToCurrentAction();
            }

            return tryStart();
        }
        finally
        {
            startingBufferedActionRequest = wasStartingBufferedActionRequest;
        }
    }

    private void ApplyBufferedMovementDirectionToCurrentAction()
    {
        if (IsMovementLocked && IsFacingLocked && Mathf.Abs(movementInputDirection) > 0.01f)
        {
            lockedFacingDirection = Mathf.Sign(movementInputDirection);
            ApplyFacingDirection();
        }
    }

    /// <summary>
    /// Allows an action such as Dash to lock toward its chosen movement direction
    /// instead of the direction the character was already facing.
    /// </summary>
    public void SetLockedFacingDirection(float direction)
    {
        if (!IsFacingLocked || Mathf.Approximately(direction, 0f))
        {
            return;
        }

        lockedFacingDirection = Mathf.Sign(direction);
        ApplyFacingDirection();
    }

    private void CaptureFacingDirection()
    {
        float facing = Mathf.Sign(transform.localScale.x);
        lockedFacingDirection = Mathf.Approximately(facing, 0f) ? 1f : facing;
    }

    private void LateUpdate()
    {
        if (!HitReceiver.IsHitStopped(this) && IsFacingLocked)
        {
            ApplyFacingDirection();
        }
    }

    private void ApplyFacingDirection()
    {
        Vector3 scale = transform.localScale;
        float magnitude = Mathf.Abs(scale.x);
        scale.x = (magnitude > 0.001f ? magnitude : 1f) * lockedFacingDirection;
        transform.localScale = scale;
    }

    private void OnDrawGizmosSelected()
    {
        if (groundCheck == null)
        {
            return;
        }

        Matrix4x4 previousMatrix = Gizmos.matrix;
        Gizmos.matrix = Matrix4x4.TRS(groundCheck.position, Quaternion.identity, Vector3.one);
        Gizmos.color = Color.gray;
        Gizmos.DrawWireCube(Vector3.zero, groundCheckSize);
        Gizmos.matrix = previousMatrix;

        int rayCount = Mathf.Max(2, groundRayCount);
        float halfWidth = GetGroundRayHalfWidth();
        float rayStartY = groundCheck.position.y + groundCheckSize.y * 0.5f;
        float rayDistance = groundCheckSize.y + groundRayExtraDistance;
        for (int i = 0; i < rayCount; i++)
        {
            float t = i / (float)(rayCount - 1);
            float x = Mathf.Lerp(groundCheck.position.x - halfWidth, groundCheck.position.x + halfWidth, t);
            Vector2 rayOrigin = new Vector2(x, rayStartY);
            RaycastHit2D hit = Physics2D.Raycast(rayOrigin, Vector2.down, rayDistance, GroundLayer);
            bool isWalkableSurface = hit.collider != null && hit.normal.y >= minimumGroundNormalY;

            Gizmos.color = isWalkableSurface ? Color.green : Color.red;
            Gizmos.DrawLine(rayOrigin, rayOrigin + Vector2.down * rayDistance);
        }
    }
}

