using UnityEngine;

[DisallowMultipleComponent]
[RequireComponent(typeof(Rigidbody2D))]
[DefaultExecutionOrder(90)]
public sealed class EnemyGravity : MonoBehaviour
{
    private const float FallbackGravityMagnitude = 9.81f;

    [Header("Airborne Gravity Recovery")]
    [Tooltip("Tỷ lệ gravity ban đầu sau khi địch kết thúc chuyển động khống chế theo hướng lên.")]
    [SerializeField, Range(0f, 1f)] private float initialFallGravityMultiplier = 0.05f;
    [Tooltip("Thời gian để gravity tăng dần về mức gravity của Player.")]
    [SerializeField, Min(0.01f)] private float fallGravityRampDuration = 0.5f;

    [Header("Gravity Source")]
    [Tooltip("Rigidbody2D của Player dùng làm nguồn gravity tham chiếu. Nếu để trống, script tự tìm PlayerJump trong scene.")]
    [SerializeField] private Rigidbody2D playerGravitySource;

    private Rigidbody2D body;
    private ActionController actionController;
    private PlayerJump playerJumpGravitySource;
    private CrowdControl crowdControl;

    private bool externalGravityControl;
    private bool pendingAirborneGravityRecovery;
    private bool isRecoveringAirborneGravity;
    private float recoveryFallbackGravity;
    private float airborneGravityRecoveryElapsed;
    private float airborneGravityRecoveryTarget;

    private bool isLaunchFallActive;
    private bool useManualLaunchFall;
    private float launchFallGravityScale;
    private float launchFallElapsed;

    private void Awake()
    {
        body = GetComponent<Rigidbody2D>();
        actionController = GetComponent<ActionController>();
        crowdControl = GetComponent<CrowdControl>();
        ResolvePlayerGravitySource();
    }

    private void FixedUpdate()
    {
        if (HitReceiver.IsHitStopped(this))
        {
            return;
        }

        if (body == null || externalGravityControl || isLaunchFallActive || IsCrowdControlActive())
        {
            return;
        }

        StartPendingAirborneGravityRecoveryIfReady();

        if (isRecoveringAirborneGravity)
        {
            if (HasGroundSupport())
            {
                FinishAirborneGravityRecovery();
            }
            else
            {
                UpdateAirborneGravityRecovery();
            }

            return;
        }

        SyncGravityWithPlayer();
    }

    public float GetGravityScaleOr(float fallback, bool forceAirborne = false)
    {
        ResolvePlayerGravitySource();
        if (playerJumpGravitySource != null)
        {
            if (!forceAirborne && HasGroundSupport())
            {
                return 1f;
            }

            return body != null && body.linearVelocity.y > 0.1f
                ? playerJumpGravitySource.UpwardGravityScale
                : playerJumpGravitySource.FallGravityScale;
        }

        return playerGravitySource != null ? playerGravitySource.gravityScale : fallback;
    }

    public void BeginCrowdControlGravityControl()
    {
        externalGravityControl = true;
        CancelAirborneRecovery();
        if (body != null)
        {
            body.gravityScale = 0f;
        }
    }

    public void SetCrowdControlGravityScale(float gravityScale)
    {
        if (externalGravityControl && body != null)
        {
            body.gravityScale = Mathf.Max(0f, gravityScale);
        }
    }

    public void EndCrowdControlGravityControl(
        float fallbackGravity,
        bool releasedIntoAir,
        bool endedWithUpwardMotion)
    {
        externalGravityControl = false;
        recoveryFallbackGravity = fallbackGravity;
        pendingAirborneGravityRecovery = releasedIntoAir && endedWithUpwardMotion;

        if (!pendingAirborneGravityRecovery)
        {
            SyncGravityWithPlayer(fallbackGravity, releasedIntoAir);
        }

        StartPendingAirborneGravityRecoveryIfReady();
    }

    public void BeginLaunchFall(float targetGravityScale)
    {
        externalGravityControl = false;
        CancelAirborneRecovery();
        isLaunchFallActive = true;
        useManualLaunchFall = Mathf.Abs(Physics2D.gravity.y) <= 0.001f;
        launchFallGravityScale = Mathf.Max(0f, targetGravityScale);
        launchFallElapsed = 0f;
        ApplyLaunchFallGravity();
    }

    public void UpdateLaunchFall()
    {
        if (HitReceiver.IsHitStopped(this))
        {
            return;
        }

        if (!isLaunchFallActive || body == null)
        {
            return;
        }

        ApplyLaunchFallGravity();

        if (useManualLaunchFall)
        {
            float gravityMagnitude = Mathf.Max(Mathf.Abs(Physics2D.gravity.y), FallbackGravityMagnitude);
            float gravityMultiplier = launchFallGravityScale * GetFallGravityMultiplier(launchFallElapsed);
            body.linearVelocity = new Vector2(
                body.linearVelocity.x,
                body.linearVelocity.y - gravityMagnitude * gravityMultiplier * Time.fixedDeltaTime);
        }

        launchFallElapsed += Time.fixedDeltaTime;
    }

    public void EndLaunchFall(float fallbackGravity)
    {
        isLaunchFallActive = false;
        useManualLaunchFall = false;
        launchFallElapsed = 0f;
        SyncGravityWithPlayer(fallbackGravity, forceAirborne: false);
    }

    public void CancelAirborneRecovery()
    {
        pendingAirborneGravityRecovery = false;
        isRecoveringAirborneGravity = false;
        airborneGravityRecoveryElapsed = 0f;
    }

    private void StartPendingAirborneGravityRecoveryIfReady()
    {
        if (!isActiveAndEnabled || !pendingAirborneGravityRecovery ||
            externalGravityControl || isLaunchFallActive || IsCrowdControlActive())
        {
            return;
        }

        pendingAirborneGravityRecovery = false;
        if (body == null)
        {
            body = GetComponent<Rigidbody2D>();
        }

        if (body == null || HasGroundSupport())
        {
            isRecoveringAirborneGravity = false;
            SyncGravityWithPlayer(recoveryFallbackGravity, forceAirborne: false);
            return;
        }

        isRecoveringAirborneGravity = true;
        airborneGravityRecoveryElapsed = 0f;
        airborneGravityRecoveryTarget = GetGravityScaleOr(
            recoveryFallbackGravity,
            forceAirborne: true);
        body.gravityScale = airborneGravityRecoveryTarget * initialFallGravityMultiplier;
    }

    private void UpdateAirborneGravityRecovery()
    {
        if (body == null)
        {
            FinishAirborneGravityRecovery();
            return;
        }

        airborneGravityRecoveryElapsed += Time.fixedDeltaTime;
        float progress = Mathf.Clamp01(
            airborneGravityRecoveryElapsed / Mathf.Max(fallGravityRampDuration, 0.01f));
        body.gravityScale = airborneGravityRecoveryTarget *
                            GetFallGravityMultiplier(airborneGravityRecoveryElapsed);

        if (progress >= 1f)
        {
            FinishAirborneGravityRecovery();
        }
    }

    private float GetFallGravityMultiplier(float elapsed)
    {
        float progress = Mathf.Clamp01(elapsed / Mathf.Max(fallGravityRampDuration, 0.01f));
        float easedProgress = progress * progress;
        return Mathf.Lerp(initialFallGravityMultiplier, 1f, easedProgress);
    }

    private void ApplyLaunchFallGravity()
    {
        if (body == null)
        {
            return;
        }

        body.gravityScale = useManualLaunchFall
            ? 0f
            : launchFallGravityScale * GetFallGravityMultiplier(launchFallElapsed);
    }

    private void FinishAirborneGravityRecovery()
    {
        pendingAirborneGravityRecovery = false;
        isRecoveringAirborneGravity = false;
        airborneGravityRecoveryElapsed = 0f;
        SyncGravityWithPlayer(recoveryFallbackGravity, forceAirborne: false);
    }

    private void SyncGravityWithPlayer(float fallback = -1f, bool forceAirborne = false)
    {
        if (body == null || externalGravityControl || isLaunchFallActive)
        {
            return;
        }

        float defaultScale = fallback >= 0f ? fallback : body.gravityScale;
        float targetGravityScale = GetGravityScaleOr(defaultScale, forceAirborne);
        if (!Mathf.Approximately(body.gravityScale, targetGravityScale))
        {
            body.gravityScale = targetGravityScale;
        }
    }

    private void ResolvePlayerGravitySource()
    {
        if (playerGravitySource != null)
        {
            if (playerJumpGravitySource == null)
            {
                playerJumpGravitySource = playerGravitySource.GetComponent<PlayerJump>();
            }

            return;
        }

        playerJumpGravitySource = FindFirstObjectByType<PlayerJump>();
        if (playerJumpGravitySource != null)
        {
            playerGravitySource = playerJumpGravitySource.GetComponent<Rigidbody2D>();
        }
    }

    private bool IsCrowdControlActive()
    {
        return crowdControl != null &&
               (crowdControl.IsBeingLaunched || crowdControl.IsInCrowdControlMotion ||
                crowdControl.IsUnderGrabControl);
    }

    private bool HasGroundSupport()
    {
        if (actionController != null)
        {
            return actionController.IsGrounded;
        }

        return crowdControl != null && crowdControl.HasGroundSupport;
    }

    private void OnValidate()
    {
        initialFallGravityMultiplier = Mathf.Clamp01(initialFallGravityMultiplier);
        fallGravityRampDuration = Mathf.Max(0.01f, fallGravityRampDuration);
    }
}

