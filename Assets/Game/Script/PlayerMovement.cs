using FMOD.Studio;
using FMODUnity;
using UnityEngine;
using UnityEngine.InputSystem;

[RequireComponent(typeof(Rigidbody2D))]
[RequireComponent(typeof(ActionController))]
public class PlayerMovement : MonoBehaviour
{
    [Header("Movement")]
    [Tooltip("Tốc độ di chuyển ngang")]
    public float moveSpeed = 5f;

    [Header("Step Assist")]
    [Tooltip("Cho phép tự bước qua gờ thấp khi đang đứng đất và đi ngang.")]
    [SerializeField] private bool enableStepAssist = true;
    [Tooltip("Độ cao tối đa của gờ có thể bước lên, tính theo world unit.")]
    [SerializeField, Min(0f)] private float maxStepHeight = 0.05f;
    [Tooltip("Khoảng nới thêm cho tia dò phía trước bàn chân.")]
    [SerializeField, Min(0f)] private float stepProbePadding = 0.04f;
    [Tooltip("Khe hở nhỏ phía trên mặt gờ sau khi bước lên.")]
    [SerializeField, Min(0f)] private float stepClearance = 0.02f;

    [Header("Movement Sound")]
    [Tooltip("FMOD event loop phát khi nhân vật đang chạy; event sẽ dừng khi ngừng di chuyển.")]
    [SerializeField] private EventReference movementSoundEvent;
    [Tooltip("FMOD event phát khi nhân vật chạm đất sau khi ở trên không.")]
    [SerializeField] private EventReference landingSoundEvent;

    private Rigidbody2D rb;
    private Collider2D bodyCollider;
    private readonly RaycastHit2D[] stepCastHits = new RaycastHit2D[16];
    private ActionController actionController;
    private PlayerDash playerDash;
    private float moveInput;
    private float verticalMoveInput;
    private float temporarySpeedMultiplier = 1f;
    private float temporarySpeedMultiplierTimer;
    private bool aimFacingOverride;
    private float aimSpeedMultiplier = 1f;
    [Tooltip("Animator của Kade. Nếu để trống, script sẽ tự tìm Animator trong Player.")]
    [SerializeField] private Animator characterAnimator;
    private Animator animator;
    private EventInstance movementSoundInstance;

    /// <summary>Horizontal input shared with aim and other movement visuals.</summary>
    public float HorizontalMoveInput => moveInput;

    private void Awake()
    {
        rb = GetComponent<Rigidbody2D>();
        bodyCollider = GetComponent<Collider2D>();
        actionController = GetComponent<ActionController>();
        playerDash = GetComponent<PlayerDash>();

        animator = ResolveCharacterAnimator();

        PhysicsMaterial2D noFriction = new PhysicsMaterial2D("PlayerNoFriction")
        {
            friction = 0f,
            bounciness = 0f
        };
        rb.sharedMaterial = noFriction;
    }

    private void OnEnable()
    {
        if (actionController == null)
        {
            actionController = GetComponent<ActionController>();
        }

        if (actionController != null)
        {
            actionController.Landed += PlayLandingSound;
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

        Debug.LogWarning("PlayerMovement: Không tìm thấy Animator nhân vật. Hãy gán Kade Animator vào ô Character Animator.", this);
        return null;
    }

    private bool IsCharacterAnimatorCandidate(Animator candidate)
    {
        return candidate != null;
    }

    public void OnMove(InputValue value)
    {
        Vector2 input = value.Get<Vector2>();
        moveInput = input.x;
        verticalMoveInput = input.y;
        if (actionController != null)
        {
            actionController.SetMovementInputDirection(moveInput);
        }

        if (!HitReceiver.IsHitStopped(this) && actionController != null && actionController.IsFacingLocked)
        {
            actionController.SetPendingFacingDirection(moveInput);
        }
    }

    private void Update()
    {
        if (HitReceiver.IsHitStopped(this))
        {
            StopMovementSound();
            return;
        }

        if (temporarySpeedMultiplierTimer > 0f)
        {
            temporarySpeedMultiplierTimer -= Time.deltaTime;
            if (temporarySpeedMultiplierTimer <= 0f)
            {
                temporarySpeedMultiplier = 1f;
            }
        }

        bool movementLocked = actionController != null && actionController.IsMovementLocked;
        bool isMoving = !movementLocked && Mathf.Abs(moveInput) > 0.01f;
        bool shouldPlayMovementSound = isMoving && actionController != null && actionController.IsGrounded &&
                                       Mathf.Abs(rb.linearVelocity.x) > 0.05f &&
                                       (playerDash == null || !playerDash.IsDashing);

        if (shouldPlayMovementSound)
        {
            StartMovementSound();
        }
        else
        {
            StopMovementSound();
        }

        if (animator != null)
        {
            animator.SetBool("isMoving", isMoving);
        }

        // Queue the latest direction while an action owns facing. The
        // ActionController applies it immediately when that action ends.
        bool facingLocked = actionController != null && actionController.IsFacingLocked;
        if (aimFacingOverride)
        {
            // Aiming owns the character's facing direction, so horizontal
            // movement must not flip the whole character away from the cursor.
        }
        else if (facingLocked)
        {
            actionController.SetPendingFacingDirection(moveInput);
        }
        else
        {
            // Lật sprite theo hướng di chuyển
            if (moveInput > 0.01f)
                transform.localScale = new Vector3(Mathf.Abs(transform.localScale.x), transform.localScale.y, transform.localScale.z);
            else if (moveInput < -0.01f)
                transform.localScale = new Vector3(-Mathf.Abs(transform.localScale.x), transform.localScale.y, transform.localScale.z);
        }
    }

    private void FixedUpdate()
    {
        if (HitReceiver.IsHitStopped(this))
        {
            return;
        }

        if ((actionController != null && actionController.IsMovementLocked) ||
            (playerDash != null && playerDash.IsInDashStartup))
        {
            return;
        }

        // Di chuyển là input liên tục, không xin priority từ ActionController.
        // Các hành động chỉ cần bật IsMovementLocked khi muốn chặn input ngang.
        float horizontalSpeed = moveInput * moveSpeed * temporarySpeedMultiplier * aimSpeedMultiplier;
        if (Mathf.Abs(horizontalSpeed) > 0.01f)
        {
            TryStepUp(Mathf.Sign(horizontalSpeed), horizontalSpeed);
        }

        rb.linearVelocity = new Vector2(horizontalSpeed, rb.linearVelocity.y);
    }

    private bool TryStepUp(float direction, float horizontalSpeed)
    {
        if (!enableStepAssist || maxStepHeight <= 0f || bodyCollider == null ||
            actionController == null || rb.linearVelocity.y > 0.05f || rb.linearVelocity.y < -0.5f ||
            verticalMoveInput < -0.5f ||
            (playerDash != null && (playerDash.IsDashing || playerDash.IsInDashStartup)))
        {
            return false;
        }

        Bounds bounds = bodyCollider.bounds;
        float contactOffset = Mathf.Max(0.005f, Physics2D.defaultContactOffset);
        if (!actionController.IsGrounded && !HasNearbyStepSupport(bounds, contactOffset))
        {
            return false;
        }

        float probeDistance = Mathf.Abs(horizontalSpeed) * Time.fixedDeltaTime +
                              contactOffset * 2f + stepProbePadding;

        ContactFilter2D stepFilter = new ContactFilter2D();
        stepFilter.SetLayerMask(actionController.GroundLayer);
        stepFilter.useTriggers = false;
        int hitCount = bodyCollider.Cast(
            Vector2.right * direction,
            stepFilter,
            stepCastHits,
            probeDistance);

        RaycastHit2D obstruction = default;
        for (int i = 0; i < hitCount; i++)
        {
            if (stepCastHits[i].collider != null && stepCastHits[i].normal.x * direction < -0.5f)
            {
                obstruction = stepCastHits[i];
                break;
            }
        }

        // Only react to a near-vertical face. Floor contacts and slopes remain
        // under the normal Rigidbody2D movement/grounding behavior.
        if (obstruction.collider == null)
        {
            return false;
        }

        float surfaceProbeInset = contactOffset * 2f;
        float surfaceProbeSpacing = contactOffset * 2f + 0.01f;
        Vector2 surfaceRayOrigin = new Vector2(0f,
            bounds.min.y + maxStepHeight + stepClearance + contactOffset * 2f);
        float surfaceRayDistance = maxStepHeight + stepClearance + contactOffset * 4f;
        RaycastHit2D surface = default;
        for (int i = 0; i < 3; i++)
        {
            surfaceRayOrigin.x = obstruction.point.x + direction * (surfaceProbeInset + surfaceProbeSpacing * i);
            RaycastHit2D candidate = Physics2D.Raycast(
                surfaceRayOrigin,
                Vector2.down,
                surfaceRayDistance,
                actionController.GroundLayer);

            if (candidate.collider == null || candidate.normal.y < 0.65f)
            {
                continue;
            }

            float candidateHeight = candidate.point.y - bounds.min.y;
            if (candidateHeight >= -contactOffset * 2f && candidateHeight <= maxStepHeight)
            {
                surface = candidate;
                break;
            }
        }

        if (surface.collider == null)
        {
            return false;
        }

        float heightDifference = surface.point.y - bounds.min.y;
        if (heightDifference < -contactOffset * 2f || heightDifference > maxStepHeight)
        {
            return false;
        }

        float rise = Mathf.Max(heightDifference + stepClearance, contactOffset * 2f);
        float forwardDistance = Mathf.Max(Mathf.Abs(horizontalSpeed) * Time.fixedDeltaTime, contactOffset * 2f);
        Vector2 destinationCenter = new Vector2(
            bounds.center.x + direction * forwardDistance,
            bounds.center.y + rise);
        Vector2 clearanceSize = new Vector2(
            Mathf.Max(0.01f, bounds.size.x - contactOffset * 2f),
            Mathf.Max(0.01f, bounds.size.y - stepClearance * 2f));

        // Do not lift into a ceiling or another solid part of the level.
        Collider2D blockingCollider = Physics2D.OverlapBox(
            destinationCenter,
            clearanceSize,
            0f,
            actionController.GroundLayer);
        if (blockingCollider != null)
        {
            return false;
        }

        rb.position += Vector2.up * rise;
        if (rb.linearVelocity.y < 0f)
        {
            rb.linearVelocity = new Vector2(rb.linearVelocity.x, 0f);
        }

        return true;
    }

    private bool HasNearbyStepSupport(Bounds bounds, float contactOffset)
    {
        float rayY = bounds.min.y + contactOffset * 2f;
        float rayDistance = contactOffset * 4f + stepClearance;
        float leftX = bounds.min.x + contactOffset * 2f;
        float rightX = bounds.max.x - contactOffset * 2f;

        for (int i = 0; i < 3; i++)
        {
            float t = i * 0.5f;
            Vector2 origin = new Vector2(Mathf.Lerp(leftX, rightX, t), rayY);
            RaycastHit2D support = Physics2D.Raycast(
                origin,
                Vector2.down,
                rayDistance,
                actionController.GroundLayer);

            if (support.collider != null && support.normal.y >= 0.65f)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Locks facing toward the aim target while keeping the normal move speed.</summary>
    public void SetAiming(bool aiming, float facingDirection)
    {
        SetAiming(aiming, 1f, facingDirection);
    }

    /// <summary>Locks facing and applies the selected aim movement speed multiplier.</summary>
    public void SetAiming(bool aiming, float speedMultiplier, float facingDirection)
    {
        aimFacingOverride = aiming;
        aimSpeedMultiplier = aiming ? Mathf.Clamp01(speedMultiplier) : 1f;

        if (!aiming || Mathf.Abs(facingDirection) <= 0.01f)
        {
            return;
        }

        float xScale = Mathf.Abs(transform.localScale.x) * Mathf.Sign(facingDirection);
        transform.localScale = new Vector3(xScale, transform.localScale.y, transform.localScale.z);
    }

    /// <summary>Applies Blaster's reduced speed without locking facing to an aim target.</summary>
    public void SetBlankShotMovement(bool active, float speedMultiplier)
    {
        aimFacingOverride = false;
        aimSpeedMultiplier = active ? Mathf.Clamp01(speedMultiplier) : 1f;
    }

    public void ApplyTemporarySpeedMultiplier(float multiplier, float duration)
    {
        if (duration <= 0f)
        {
            temporarySpeedMultiplier = 1f;
            temporarySpeedMultiplierTimer = 0f;
            return;
        }

        temporarySpeedMultiplier = Mathf.Clamp01(multiplier);
        temporarySpeedMultiplierTimer = duration;
    }

    private void StartMovementSound()
    {
        if (movementSoundEvent.IsNull || movementSoundInstance.isValid())
        {
            return;
        }

        movementSoundInstance = RuntimeManager.CreateInstance(movementSoundEvent);
        RuntimeManager.AttachInstanceToGameObject(movementSoundInstance, gameObject, rb);
        movementSoundInstance.start();
    }

    private void StopMovementSound()
    {
        if (!movementSoundInstance.isValid())
        {
            return;
        }

        movementSoundInstance.stop(FMOD.Studio.STOP_MODE.ALLOWFADEOUT);
        movementSoundInstance.release();
        movementSoundInstance = default;
    }

    private void PlayLandingSound()
    {
        if (!landingSoundEvent.IsNull)
        {
            RuntimeManager.PlayOneShot(landingSoundEvent, transform.position);
        }
    }

    private void OnDisable()
    {
        if (actionController != null)
        {
            actionController.Landed -= PlayLandingSound;
        }

        StopMovementSound();

        // Khi đang bị khóa, để hành động hiện tại tự quản lý vận tốc ngang.
        if (rb != null && (actionController == null || !actionController.IsMovementLocked))
        {
            rb.linearVelocity = new Vector2(0f, rb.linearVelocity.y);
        }
    }
}

