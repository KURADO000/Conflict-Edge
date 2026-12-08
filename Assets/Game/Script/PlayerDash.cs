using DG.Tweening;
using FMODUnity;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.InputSystem;
using UnityEngine.Playables;

[RequireComponent(typeof(Rigidbody2D))]
[RequireComponent(typeof(ActionController))]
[RequireComponent(typeof(PlayerMovement))]
public class PlayerDash : MonoBehaviour
{
    [Header("Dash Distance & Speed")]
    [Tooltip("Khoảng cách lướt cố định (đơn vị: Unit)")]
    [SerializeField] private float dashDistance = 4f;

    [Tooltip("Tốc độ thực hiện dash")]
    [SerializeField] private float dashSpeed = 18f;

    [Header("Dash Timing")]
    [Tooltip("Thời gian đứng yên ở đầu Dash. Khoảng này nằm trong cùng hành động và animation của Dash.")]
    [SerializeField, Min(0f)] private float dashStartDelay = 0.1f;

    [Header("Dash Movement Curve")]
    [Tooltip("Đồ thị tiến độ dash theo thời gian: trục X là thời gian, trục Y là quãng đường đã đi (0–1).")]
    [SerializeField] private AnimationCurve dashMovementCurve = new AnimationCurve(
        new Keyframe(0f, 0f, 0f, 2.5f),
        new Keyframe(1f, 1f, 0f, 0f));

    [Tooltip("Thời gian bất tử (i-Frame)")]
    [SerializeField] private float iFrameDuration = 0.2f;

    [Tooltip("Thời gian chờ sau khi dash kết thúc")]
    [SerializeField] private float dashCooldown = 0.4f;

    [Header("Post Dash Slow")]
    [Tooltip("Tốc độ di chuyển sau dash theo tỷ lệ tốc độ gốc (0.5 = 50%)")]
    [SerializeField, Range(0f, 1f)] private float postDashSpeedMultiplier = 0.5f;

    [Tooltip("Thời gian giảm tốc sau khi dash kết thúc")]
    [SerializeField, Min(0f)] private float postDashSlowDuration = 0.5f;

    [Header("Animation")]
    [Tooltip("Kéo thả trực tiếp animation dash vào đây. Clip được phát một lần, không cần tạo Animator State.")]
    [SerializeField] private AnimationClip dashAnimation;

    [Header("Sound")]
    [Tooltip("Âm thanh phát ngay khi Dash bắt đầu.")]
    [SerializeField] private EventReference dashSoundEvent;

    [Header("Input Buffer")]
    [SerializeField, Min(0f)] private float inputBufferDuration = 0.5f;

    [Header("Priority & Constraints")]
    [Tooltip("Độ ưu tiên của dash (Mặc định: 80)")]
    [SerializeField] private int dashPriority = 80;

    [Tooltip("Tick vào đây nếu muốn chiêu này KHÓA DI CHUYỂN của nhân vật")]
    [SerializeField] private bool lockMovement = true;

    public bool IsDashing { get; private set; }
    public bool IsInvincible { get; private set; }
    public bool IsInDashStartup { get; private set; }

    private Rigidbody2D rb;
    private ActionController actionController;
    private Animator animator;
    private PlayerMovement playerMovement;
    private PlayableGraph animationGraph;
    private bool animationGraphHitStopPaused;
    private double[] animationGraphRootSpeeds;

    private Vector2 moveInput;
    private float iFrameTimer;
    private float cooldownTimer;
    private float dashDirection;
    private float dashActionDuration;
    private Tween dashTween;

    private void Awake()
    {
        rb = GetComponent<Rigidbody2D>();
        actionController = GetComponent<ActionController>();
        playerMovement = GetComponent<PlayerMovement>();
        animator = GetComponentInChildren<Animator>(true);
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
        if (HitReceiver.IsHitStopped(this))
        {
            return;
        }

        if (IsDashing && actionName != nameof(PlayerDash))
        {
            EndDash();
        }
    }

    public void OnMove(InputValue value)
    {
        moveInput = value.Get<Vector2>();
    }

    public void OnDash(InputValue value)
    {
        if (!HitReceiver.IsHitStopped(this) && value.isPressed)
        {
            RequestDash();
        }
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
            if (dashTween != null && dashTween.IsActive() && dashTween.IsPlaying())
            {
                dashTween.Pause();
            }

            return;
        }

        if (IsDashing && dashTween != null && dashTween.IsActive() && !dashTween.IsPlaying())
        {
            dashTween.Play();
        }

        if (cooldownTimer > 0) cooldownTimer -= Time.deltaTime;

        // Xử lý đếm lùi thời gian i-Frame
        if (IsInvincible)
        {
            iFrameTimer -= Time.deltaTime;

            if (iFrameTimer <= 0)
            {
                IsInvincible = false;
            }
        }

    }

    private void RequestDash()
    {
        if (HitReceiver.IsHitStopped(this) || actionController == null)
        {
            return;
        }

        actionController.RequestActionWithBuffer(
            nameof(PlayerDash),
            dashPriority,
            inputBufferDuration,
            IsDashRequestValid,
            CanStartDashNow,
            TryStartDashImmediately);
    }

    private bool IsDashRequestValid()
    {
        return isActiveAndEnabled && actionController != null && actionController.IsGrounded;
    }

    private bool CanStartDashNow()
    {
        return IsDashRequestValid() && !IsDashing && cooldownTimer <= 0f;
    }

    private bool TryStartDashImmediately()
    {
        if (!CanStartDashNow())
        {
            return false;
        }

        float direction = Mathf.Abs(moveInput.x) > 0.1f
            ? Mathf.Sign(moveInput.x)
            : Mathf.Sign(transform.localScale.x);
        if (Mathf.Approximately(direction, 0f))
        {
            direction = 1f;
        }

        if (!actionController.RequestAction(nameof(PlayerDash), dashPriority, lockMovement))
        {
            return false;
        }

        actionController.SetLockedFacingDirection(direction);
        StartDash(direction);
        return true;
    }

    private void StartDash(float direction)
    {
        IsDashing = true;
        IsInvincible = iFrameDuration > 0f;

        dashDirection = direction;
        float distance = Mathf.Max(0f, dashDistance);
        float delayDuration = Mathf.Max(0f, dashStartDelay);
        float movementDuration = Mathf.Max(distance / Mathf.Max(dashSpeed, 0.1f), 0.01f);
        dashActionDuration = delayDuration + movementDuration;
        IsInDashStartup = delayDuration > 0f;

        iFrameTimer = Mathf.Max(0f, iFrameDuration);

        // Remove any leftover horizontal motion so the startup phase is stationary.
        rb.linearVelocity = new Vector2(0f, rb.linearVelocity.y);
        PlayDashSound();
        PlayDashAnimation();
        StartDashMovement(distance, delayDuration, movementDuration);
    }

    private void PlayDashSound()
    {
        if (!dashSoundEvent.IsNull)
        {
            RuntimeManager.PlayOneShot(dashSoundEvent, transform.position);
        }
    }

    private void StartDashMovement(float distance, float delayDuration, float movementDuration)
    {
        if (dashMovementCurve == null || dashMovementCurve.length == 0)
        {
            dashMovementCurve = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);
        }

        float targetX = rb.position.x + dashDirection * distance;
        Sequence dashSequence = DOTween.Sequence()
            .SetUpdate(UpdateType.Fixed);

        if (delayDuration > 0f)
        {
            dashSequence
                .AppendInterval(delayDuration)
                .AppendCallback(() => IsInDashStartup = false);
        }

        dashSequence.Append(
            rb.DOMoveX(targetX, movementDuration)
                .SetEase(dashMovementCurve));

        dashTween = dashSequence.OnComplete(() =>
        {
            dashTween = null;
            EndDash();
        });
    }

    private void PlayDashAnimation()
    {
        StopDashAnimation();

        if (dashAnimation == null || animator == null || !animator.isActiveAndEnabled)
        {
            return;
        }

        animationGraph = PlayableGraph.Create($"PlayerDash_{dashAnimation.name}");
        animationGraph.SetTimeUpdateMode(DirectorUpdateMode.GameTime);

        AnimationClipPlayable playable = AnimationClipPlayable.Create(animationGraph, dashAnimation);
        playable.SetApplyFootIK(false);
        playable.SetApplyPlayableIK(false);
        if (dashAnimation.length > 0f && dashActionDuration > 0f)
        {
            playable.SetSpeed(dashAnimation.length / dashActionDuration);
        }

        AnimationPlayableOutput output = AnimationPlayableOutput.Create(
            animationGraph,
            "PlayerDash",
            animator);
        output.SetSourcePlayable(playable);
        animationGraph.Play();
    }

    private void StopDashAnimation()
    {
        if (animationGraph.IsValid())
        {
            animationGraph.Destroy();
        }

        animationGraphHitStopPaused = false;
        animationGraphRootSpeeds = null;
    }

    private void EndDash(bool applyPostDashSlow = true)
    {
        if (!IsDashing) return;

        if (dashTween != null)
        {
            dashTween.Kill();
            dashTween = null;
        }

        StopDashAnimation();

        IsDashing = false;
        IsInDashStartup = false;
        cooldownTimer = dashCooldown;

        rb.linearVelocity = new Vector2(0f, rb.linearVelocity.y);

        if (actionController != null) actionController.ClearAction(nameof(PlayerDash));

        if (applyPostDashSlow && playerMovement != null)
        {
            playerMovement.ApplyTemporarySpeedMultiplier(postDashSpeedMultiplier, postDashSlowDuration);
        }
    }

    private void OnDisable()
    {
        if (actionController != null)
        {
            actionController.ActionStarted -= OnActionStarted;
            actionController.ClearBufferedActionRequest(nameof(PlayerDash));
        }

        StopDashAnimation();
        EndDash(applyPostDashSlow: false);
        IsInvincible = false;
        iFrameTimer = 0f;
    }
}

