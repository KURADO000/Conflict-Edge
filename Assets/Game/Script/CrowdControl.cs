using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Serialization;

public enum CrowdControlMotionType
{
    None,
    Straight,
    Arc
}

public enum CrowdControlType
{
    Light = 0,
    Knockback = 1,
    Launch = 2,
    Dunk = 4,
    Grab = 5
}

[Serializable]
public sealed class CrowdControlEffect
{
    [Header("Reaction")]
    public CrowdControlType type = CrowdControlType.Light;

    [Tooltip("Animation phản ứng của mục tiêu cho riêng đòn grab này. Nếu bỏ trống, JailerHitReaction dùng clip Grab mặc định.")]
    public AnimationClip grabTargetAnimation;

    [Header("Motion")]
    public CrowdControlMotionType motionType = CrowdControlMotionType.None;

    [Tooltip("Khoảng cách ngang tới điểm kết thúc; hướng trái/phải lấy theo hướng tấn công.")]
    [Min(0f)] public float horizontalDistance;

    [Tooltip("Độ dời Y tại điểm kết thúc; số dương là lên, số âm là xuống. Với Arc, mục tiêu bay từ điểm đầu tới điểm cuối này.")]
    public float verticalDistance;

    [Tooltip("Độ cao đỉnh cung so với điểm đầu, chỉ dùng khi Motion Type là Arc. Nên cao hơn Vertical Distance.")]
    [Min(0f)] public float arcHeight;

    [Tooltip("Vị trí đỉnh cung theo tiến độ từ 0 đến 1. Ví dụ 0.3 là đỉnh nằm ở 30% quãng ngang.")]
    [Range(0.01f, 0.99f)] public float arcPeakProgress = 0.5f;

    [Tooltip("Thời gian thực hiện chuyển động. Có thể khác Action Lock Duration.")]
    [Min(0f)] public float motionDuration = 0.25f;

    [Header("Ground Contact Follow-up")]
    [Tooltip("Quãng trượt ngang sau khi một chuyển động đi xuống chạm mặt đất. Hướng trượt lấy theo hướng đánh.")]
    [Min(0f)] public float groundSlideDistance;

    [Tooltip("Thời gian thực hiện pha trượt ngang sau khi chạm đất.")]
    [Min(0f)] public float groundSlideDuration = 0.12f;

    [Tooltip("Thời gian tối đa chờ chạm đất sau khi hoàn tất chuyển động đi xuống.")]
    [Min(0.01f)] public float groundContactWaitTimeout = 1.5f;

    [Header("Action Lock")]
    [Tooltip("Thời gian mục tiêu không thể hành động sau khi trúng đòn.")]
    [Min(0f)] public float actionLockDuration;

    public bool HasEffect => motionType != CrowdControlMotionType.None || actionLockDuration > 0f;
}

[DisallowMultipleComponent]
[RequireComponent(typeof(Rigidbody2D), typeof(HitReceiver))]
[DefaultExecutionOrder(100)]
public class CrowdControl : MonoBehaviour
{
    private const int CrowdControlActionPriority = int.MaxValue;

    [Header("Crowd Control Momentum")]
    [Tooltip("Tốc độ ngang tối đa tiếp tục mang theo sau khi quỹ đạo khống chế kết thúc.")]
    [SerializeField, Min(0f)] private float maxHorizontalCrowdControlSpeed = 4f;
    [Tooltip("Tốc độ đi xuống tối đa lấy từ điểm cuối của quỹ đạo khống chế. Gravity vẫn tác động bình thường sau đó.")]
    [SerializeField, Min(0f)] private float maxDownwardCrowdControlSpeed = 3f;
    [Tooltip("Thời gian thành phần quán tính X/Y từ khống chế giảm đều về 0. Gravity bình thường vẫn cộng dồn trong thời gian này.")]
    [FormerlySerializedAs("downwardCrowdControlMomentumDuration")]
    [FormerlySerializedAs("horizontalCrowdControlMomentumDuration")]
    [SerializeField, Min(0f)] private float crowdControlMomentumDuration = 0.12f;

    [Header("Control Resistance")]
    [Tooltip("0 = không kháng, 1 = miễn đẩy ngang.")]
    [SerializeField, Range(0f, 1f)] private float knockbackResistance;
    [Tooltip("0 = không kháng, 1 = miễn hất theo trục Y.")]
    [SerializeField, Range(0f, 1f)] private float launchResistance;
    [Tooltip("0 = không kháng, 1 = miễn khóa hành động.")]
    [SerializeField, Range(0f, 1f)] private float stunResistance;
    private Rigidbody2D body;
    private ActionController actionController;
    private PlayerJump playerJump;
    private EnemyGravity enemyGravity;
    private HitReceiver hitReceiver;
    private bool isBeingLaunched;
    private bool isFallingAfterLaunch;
    private float originalGravityScale;
    private RigidbodyConstraints2D originalConstraints;
    private float launchDuration;
    private float launchElapsed;
    private float launchStartY;
    private float targetApexY;
    private float targetFallGravityScale;
    private bool isApplyingEffectMotion;
    private CrowdControlMotionType effectMotionType;
    private bool hasSavedControlledBodyState;
    private float controlledOriginalGravityScale;
    private RigidbodyConstraints2D controlledOriginalConstraints;
    private Vector2 effectMotionStart;
    private float effectHorizontalDistance;
    private float effectVerticalDistance;
    private float effectArcHeight;
    private float effectArcPeakProgress;
    private float effectMotionDuration;
    private float effectMotionElapsed;
    private float effectMotionFacing = 1f;
    private float effectGroundSlideDistance;
    private float effectGroundSlideDuration;
    private float effectGroundContactWaitTimeout;
    private float effectGroundContactWaitElapsed;
    private bool isWaitingForGroundContact;
    private bool isSlidingAfterGroundContact;
    private readonly HashSet<Collider2D> groundSupportColliders = new HashSet<Collider2D>();
    private bool isApplyingCrowdControlMomentum;
    private Vector2 crowdControlMomentumInitialVelocity;
    private float crowdControlMomentumElapsed;
    private float actionLockRemaining;
    private MonoBehaviour grabControlOwner;
    private bool isUnderGrabControl;
    private bool ownsActionControllerLock;

    public bool IsBeingLaunched => isBeingLaunched;
    public bool IsFallingAfterLaunch => isFallingAfterLaunch;
    public bool IsInCrowdControlMotion => isApplyingEffectMotion;
    public bool IsUnderGrabControl => isUnderGrabControl;
    public bool IsActionLocked => actionLockRemaining > 0f || isBeingLaunched ||
                                  isApplyingEffectMotion || isUnderGrabControl;
    public bool IsCrowdControlActive => IsActionLocked || isApplyingCrowdControlMomentum;
    public bool HasGroundSupport => HasGroundSupportInternal();
    public float ActionLockRemaining => actionLockRemaining;
    public float KnockbackResistance => knockbackResistance;
    public float LaunchResistance => launchResistance;
    public float StunResistance => stunResistance;

    private void Awake()
    {
        body = GetComponent<Rigidbody2D>();
        actionController = GetComponent<ActionController>();
        hitReceiver = GetComponent<HitReceiver>();
        playerJump = GetComponent<PlayerJump>();
        enemyGravity = GetComponent<EnemyGravity>();
    }

    private void OnEnable()
    {
        if (hitReceiver == null)
        {
            hitReceiver = GetComponent<HitReceiver>();
        }

        if (hitReceiver != null)
        {
            hitReceiver.HitReceived += HandleHitReceived;
        }
    }

    private void HandleHitReceived(HitInfo hitInfo)
    {
        if (!isActiveAndEnabled || hitInfo == null ||
            hitInfo.CrowdControl == null || !hitInfo.CrowdControl.HasEffect)
        {
            return;
        }

        ApplyCrowdControl(
            hitInfo.CrowdControl,
            hitInfo.Direction,
            hitInfo.CrowdControlMultiplier);
    }

    /// <summary>Moves a target to a configured apex; its gravity owner handles the fall.</summary>
    public bool LaunchToHeight(float apexY, float timeToApex, float playerFallGravityScale)
    {
        if (body == null)
        {
            body = GetComponent<Rigidbody2D>();
        }

        if (body == null || body.bodyType != RigidbodyType2D.Dynamic || isUnderGrabControl)
        {
            return false;
        }

        float startY = body.position.y;
        float height = apexY - startY;

        // Mục tiêu vốn đã cao hơn đỉnh yêu cầu thì không kéo xuống.
        if (height <= 0.001f)
        {
            return false;
        }

        // A new launch replaces any non-grab crowd-control motion. Grab
        // control is protected and rejected above.
        InterruptNonGrabMotion();

        originalGravityScale = GetGravityScaleOr(body.gravityScale);
        originalConstraints = body.constraints;
        body.linearVelocity = new Vector2(0f, body.linearVelocity.y);
        body.constraints |= RigidbodyConstraints2D.FreezePositionX;
        launchStartY = startY;
        targetApexY = apexY;
        launchElapsed = 0f;
        targetFallGravityScale = Mathf.Max(0f, playerFallGravityScale);
        isFallingAfterLaunch = false;

        float fixedStep = Mathf.Max(Time.fixedDeltaTime, 0.001f);
        // Đồng bộ đỉnh với một physics tick để tránh dừng lệch thời điểm.
        float requestedDuration = Mathf.Max(0f, timeToApex);
        launchDuration = Mathf.Max(fixedStep, Mathf.Ceil(requestedDuration / fixedStep) * fixedStep);

        // Tự điều khiển quỹ đạo hất lên để gravity không làm yếu hoặc cộng dồn
        // với lực khống chế. Gravity được trả lại ở đỉnh khi bắt đầu pha rơi.
        BeginExternalGravityControl();
        SetExternalGravityScale(0f);
        body.linearVelocity = Vector2.zero;

        isBeingLaunched = true;
        return true;
    }

    private void FixedUpdate()
    {
        if (HitReceiver.IsHitStopped(this))
        {
            return;
        }

        if (actionLockRemaining > 0f)
        {
            actionLockRemaining = Mathf.Max(0f, actionLockRemaining - Time.fixedDeltaTime);
        }

        RefreshActionControllerLock();

        if (isUnderGrabControl)
        {
            if (grabControlOwner == null || !grabControlOwner.isActiveAndEnabled)
            {
                EndGrabControlInternal(Vector2.zero, 0f);
            }
            else
            {
                return;
            }
        }

        if (isApplyingEffectMotion)
        {
            if (isWaitingForGroundContact)
            {
                SetExternalGravityScale(GetGravityScaleOr(
                    controlledOriginalGravityScale,
                    forceAirborne: true));
                UpdateCrowdControlMomentum();
                effectGroundContactWaitElapsed += Time.fixedDeltaTime;
                if (effectGroundContactWaitElapsed >= effectGroundContactWaitTimeout)
                {
                    FinishEffectMotion(keepCurrentVelocity: true);
                }

                return;
            }

            UpdateEffectMotion();
            return;
        }

        if (!isBeingLaunched)
        {
            UpdateCrowdControlMomentum();
            return;
        }

        // Keep other movement scripts from restoring horizontal momentum mid-launch.
        body.linearVelocity = new Vector2(0f, body.linearVelocity.y);

        if (isFallingAfterLaunch)
        {
            UpdateFall();
            return;
        }

        UpdateManualArc();
    }

    /// <summary>
    /// Applies a configured displacement and/or action lock. Distances and lock
    /// duration are reduced by the matching resistance values on this enemy.
    /// </summary>
    public bool ApplyCrowdControl(CrowdControlEffect effect, float direction)
    {
        return ApplyCrowdControl(effect, direction, 1f);
    }

    /// <summary>
    /// Applies crowd control while scaling its horizontal displacement. The
    /// multiplier lets an individual attack adjust its knockback distance.
    /// </summary>
    public bool ApplyCrowdControl(
        CrowdControlEffect effect,
        float direction,
        float horizontalDistanceMultiplier)
    {
        if (effect == null || !effect.HasEffect || isUnderGrabControl)
        {
            return false;
        }

        if (body == null)
        {
            body = GetComponent<Rigidbody2D>();
        }

        if (body == null || body.bodyType != RigidbodyType2D.Dynamic)
        {
            return false;
        }

        float horizontalMultiplier = 1f - Mathf.Clamp01(knockbackResistance);
        float verticalMultiplier = 1f - Mathf.Clamp01(launchResistance);
        float lockMultiplier = 1f - Mathf.Clamp01(stunResistance);

        float effectiveHorizontalDistance = Mathf.Max(0f, effect.horizontalDistance) *
                                            Mathf.Max(0f, horizontalDistanceMultiplier) *
                                            horizontalMultiplier;
        float effectiveVerticalDistance = effect.verticalDistance * verticalMultiplier;
        float effectiveArcHeight = Mathf.Max(0f, effect.arcHeight) * verticalMultiplier;
        float effectiveGroundSlideDistance = Mathf.Max(0f, effect.groundSlideDistance) * horizontalMultiplier;
        bool hasRequestedMotion = effect.motionType != CrowdControlMotionType.None &&
                                  effect.motionDuration > 0f;
        bool hasDisplacement = hasRequestedMotion &&
                               (effectiveHorizontalDistance > 0.001f ||
                                Mathf.Abs(effectiveVerticalDistance) > 0.001f ||
                                (effect.motionType == CrowdControlMotionType.Arc && effectiveArcHeight > 0.001f));
        float effectiveActionLock = Mathf.Max(0f, effect.actionLockDuration) * lockMultiplier;

        // Fully resisted effects do not interrupt the crowd control already in progress.
        if (!hasDisplacement && effectiveActionLock <= 0f)
        {
            return true;
        }

        // Even a stun-only effect interrupts an active trajectory. The new
        // effect then owns motion, or leaves the target stopped under its lock.
        InterruptNonGrabMotion();
        actionLockRemaining = Mathf.Max(actionLockRemaining, effectiveActionLock);

        if (!hasDisplacement)
        {
            body.linearVelocity = Vector2.zero;
            RefreshActionControllerLock();
            return true;
        }

        float facing = Mathf.Sign(direction);
        if (Mathf.Approximately(facing, 0f))
        {
            facing = 1f;
        }

        effectMotionStart = body.position;
        effectMotionType = effect.motionType;
        effectHorizontalDistance = effectiveHorizontalDistance * facing;
        effectVerticalDistance = effectiveVerticalDistance;
        effectArcHeight = effect.motionType == CrowdControlMotionType.Arc
            ? Mathf.Max(effectiveArcHeight, effectiveVerticalDistance + 0.001f)
            : 0f;
        effectArcPeakProgress = Mathf.Clamp(effect.arcPeakProgress, 0.01f, 0.99f);
        effectMotionDuration = Mathf.Max(Time.fixedDeltaTime, effect.motionDuration);
        effectMotionElapsed = 0f;
        effectMotionFacing = facing;
        effectGroundSlideDistance = effectiveGroundSlideDistance;
        effectGroundSlideDuration = Mathf.Max(Time.fixedDeltaTime, effect.groundSlideDuration);
        effectGroundContactWaitTimeout = Mathf.Max(Time.fixedDeltaTime, effect.groundContactWaitTimeout);
        effectGroundContactWaitElapsed = 0f;
        isWaitingForGroundContact = false;
        isSlidingAfterGroundContact = false;
        SaveAndPrepareBodyForControlledMotion();
        isApplyingEffectMotion = true;
        RefreshActionControllerLock();
        return true;
    }

    /// <summary>
    /// Starts a grab. Its owner may move the target with SetGrabControlPosition
    /// and release it with EndGrabControl.
    /// </summary>
    public bool TryBeginGrabControl(MonoBehaviour owner, float actionLockDuration = 0f)
    {
        if (body == null)
        {
            body = GetComponent<Rigidbody2D>();
        }

        if (owner == null || isUnderGrabControl || body == null ||
            body.bodyType != RigidbodyType2D.Dynamic)
        {
            return false;
        }

        // A grab takes over any existing non-grab launch or trajectory.
        InterruptNonGrabMotion();
        SaveAndPrepareBodyForControlledMotion();
        grabControlOwner = owner;
        isUnderGrabControl = true;
        float effectiveLock = Mathf.Max(0f, actionLockDuration);
        actionLockRemaining = Mathf.Max(actionLockRemaining, effectiveLock);
        RefreshActionControllerLock();
        return true;
    }

    /// <summary>Moves a grabbed target only when called by the owner that acquired control.</summary>
    public bool SetGrabControlPosition(MonoBehaviour owner, Vector2 worldPosition)
    {
        if (!isUnderGrabControl || owner == null || grabControlOwner != owner || body == null)
        {
            return false;
        }

        body.MovePosition(worldPosition);
        return true;
    }

    /// <summary>Releases a scripted grab and optionally applies a throw velocity.</summary>
    public bool EndGrabControl(
        MonoBehaviour owner,
        Vector2 releaseVelocity,
        float recoveryLockDuration = 0f)
    {
        if (!isUnderGrabControl || owner == null || grabControlOwner != owner)
        {
            return false;
        }

        EndGrabControlInternal(releaseVelocity, recoveryLockDuration);
        return true;
    }

    public float GetEffectiveGrabDuration(float baseDuration)
    {
        return Mathf.Max(0f, baseDuration);
    }

    private void UpdateEffectMotion()
    {
        if (body == null)
        {
            FinishEffectMotion();
            return;
        }

        effectMotionElapsed = Mathf.Min(effectMotionElapsed + Time.fixedDeltaTime, effectMotionDuration);
        float progress = Mathf.Clamp01(effectMotionElapsed / effectMotionDuration);
        float endX = effectMotionStart.x + effectHorizontalDistance;
        float nextY;
        if (effectMotionType == CrowdControlMotionType.Arc)
        {
            nextY = effectMotionStart.y + EvaluateAsymmetricArc(
                progress,
                effectArcPeakProgress,
                effectArcHeight,
                effectVerticalDistance);
        }
        else
        {
            nextY = effectMotionStart.y + effectVerticalDistance * progress;
        }

        body.MovePosition(new Vector2(Mathf.Lerp(effectMotionStart.x, endX, progress), nextY));

        if (effectMotionElapsed >= effectMotionDuration)
        {
            bool shouldSlideAfterGroundContact = effectGroundSlideDistance > 0.001f &&
                                                 effectVerticalDistance < -0.001f &&
                                                 !isSlidingAfterGroundContact;
            if (shouldSlideAfterGroundContact)
            {
                // If the diagonal path ends before reaching the floor, let
                // physics carry the target down while retaining CC ownership.
                isWaitingForGroundContact = true;
                effectGroundContactWaitElapsed = 0f;
                SetExternalGravityScale(GetGravityScaleOr(
                    controlledOriginalGravityScale,
                    forceAirborne: true));
                Vector2 terminalVelocity = GetEffectMotionEndVelocity();
                float downwardSpeed = crowdControlMomentumDuration > 0f
                    ? Mathf.Min(Mathf.Max(0f, -terminalVelocity.y), maxDownwardCrowdControlSpeed)
                    : 0f;
                body.linearVelocity = new Vector2(0f, -downwardSpeed);
                BeginCrowdControlMomentum(new Vector2(terminalVelocity.x, -downwardSpeed));
            }
            else
            {
                FinishEffectMotion(preserveTerminalVelocity: true);
            }
        }
    }

    private bool TryBeginGroundSlide(Collision2D collision)
    {
        if (!isApplyingEffectMotion || isSlidingAfterGroundContact ||
            effectGroundSlideDistance <= 0.001f || effectVerticalDistance >= -0.001f)
        {
            return false;
        }

        for (int i = 0; i < collision.contactCount; i++)
        {
            if (collision.GetContact(i).normal.y <= 0.5f)
            {
                continue;
            }

            isWaitingForGroundContact = false;
            isSlidingAfterGroundContact = true;
            effectGroundContactWaitElapsed = 0f;
            CancelCrowdControlMomentum();
            effectMotionStart = body.position;
            effectHorizontalDistance = effectGroundSlideDistance * effectMotionFacing;
            effectVerticalDistance = 0f;
            effectMotionType = CrowdControlMotionType.Straight;
            effectMotionDuration = effectGroundSlideDuration;
            effectMotionElapsed = 0f;
            body.linearVelocity = Vector2.zero;
            body.angularVelocity = 0f;
            SetExternalGravityScale(0f);
            return true;
        }

        return false;
    }

    private static float EvaluateAsymmetricArc(
        float progress,
        float peakProgress,
        float peakHeight,
        float endHeight)
    {
        float safePeak = Mathf.Clamp(peakProgress, 0.01f, 0.99f);
        if (progress <= safePeak)
        {
            float normalized = progress / safePeak;
            return peakHeight * (2f * normalized - normalized * normalized);
        }

        float fallProgress = (progress - safePeak) / (1f - safePeak);
        return Mathf.Lerp(peakHeight, endHeight, fallProgress * fallProgress);
    }

    private void SaveAndPrepareBodyForControlledMotion()
    {
        if (body == null || hasSavedControlledBodyState)
        {
            return;
        }

        controlledOriginalGravityScale = GetGravityScaleOr(body.gravityScale);
        controlledOriginalConstraints = body.constraints;
        hasSavedControlledBodyState = true;

        body.linearVelocity = Vector2.zero;
        body.angularVelocity = 0f;
        BeginExternalGravityControl();
        body.constraints &= ~(RigidbodyConstraints2D.FreezePositionX |
                              RigidbodyConstraints2D.FreezePositionY);
        body.constraints |= RigidbodyConstraints2D.FreezeRotation;
    }

    private void RestoreControlledBodyState(Vector2 releaseVelocity, bool endedWithUpwardMotion)
    {
        bool releasedIntoAir = !HasGroundSupportInternal() &&
                               (Mathf.Abs(releaseVelocity.y) > 0.001f || endedWithUpwardMotion);
        if (body != null)
        {
            body.linearVelocity = Vector2.zero;
            body.angularVelocity = 0f;
            if (hasSavedControlledBodyState)
            {
                body.constraints = controlledOriginalConstraints;
            }

            body.linearVelocity = releaseVelocity;
        }

        if (hasSavedControlledBodyState)
        {
            if (playerJump != null)
            {
                playerJump.EndCrowdControlGravityControl(
                    releaseVelocity.y,
                    endedWithUpwardMotion);
            }
            else if (enemyGravity != null)
            {
                enemyGravity.EndCrowdControlGravityControl(
                    controlledOriginalGravityScale,
                    releasedIntoAir,
                    endedWithUpwardMotion);
            }
            else if (body != null)
            {
                body.gravityScale = controlledOriginalGravityScale;
            }
        }

        hasSavedControlledBodyState = false;
    }

    private void FinishEffectMotion(
        bool preserveTerminalVelocity = false,
        bool keepCurrentVelocity = false)
    {
        Vector2 releaseVelocity = Vector2.zero;
        if (preserveTerminalVelocity && body != null && !HasGroundSupportInternal())
        {
            Vector2 terminalVelocity = GetEffectMotionEndVelocity();
            if (crowdControlMomentumDuration > 0f && maxHorizontalCrowdControlSpeed > 0f)
            {
                releaseVelocity.x = Mathf.Clamp(
                    terminalVelocity.x,
                    -maxHorizontalCrowdControlSpeed,
                    maxHorizontalCrowdControlSpeed);
            }

            float terminalVerticalSpeed = terminalVelocity.y;
            if (crowdControlMomentumDuration > 0f &&
                maxDownwardCrowdControlSpeed > 0f &&
                terminalVerticalSpeed < -0.001f)
            {
                releaseVelocity.y = -Mathf.Min(
                    -terminalVerticalSpeed,
                    maxDownwardCrowdControlSpeed);
            }
        }
        else if (keepCurrentVelocity && body != null)
        {
            releaseVelocity = body.linearVelocity;
        }

        isApplyingEffectMotion = false;
        effectMotionElapsed = 0f;
        isWaitingForGroundContact = false;
        isSlidingAfterGroundContact = false;
        effectGroundContactWaitElapsed = 0f;
        bool endedWithUpwardMotion = keepCurrentVelocity
            ? releaseVelocity.y > 0.001f
            : GetEffectMotionEndVerticalSpeed() > 0.001f;
        RestoreControlledBodyState(releaseVelocity, endedWithUpwardMotion);
        if (preserveTerminalVelocity && releaseVelocity.sqrMagnitude > 0.000001f)
        {
            BeginCrowdControlMomentum(releaseVelocity);
        }

        RefreshActionControllerLock();
    }

    private void InterruptNonGrabMotion()
    {
        enemyGravity?.CancelAirborneRecovery();
        CancelCrowdControlMomentum();

        if (isApplyingEffectMotion)
        {
            FinishEffectMotion();
        }

        if (isBeingLaunched)
        {
            // Unlike landing, interruption should discard the launch momentum
            // before restoring gravity and the body's original constraints.
            if (body != null)
            {
                body.linearVelocity = Vector2.zero;
            }

            RestoreGravity();
        }
    }

    private void EndGrabControlInternal(Vector2 releaseVelocity, float recoveryLockDuration)
    {
        isUnderGrabControl = false;
        grabControlOwner = null;
        RestoreControlledBodyState(releaseVelocity, releaseVelocity.y > 0.001f);

        float effectiveLock = Mathf.Max(0f, recoveryLockDuration) *
                              (1f - Mathf.Clamp01(stunResistance));
        actionLockRemaining = Mathf.Max(actionLockRemaining, effectiveLock);
        RefreshActionControllerLock();
    }

    private void RefreshActionControllerLock()
    {
        bool shouldLockActions = actionLockRemaining > 0f || isApplyingEffectMotion || isUnderGrabControl;
        if (shouldLockActions)
        {
            if (actionController == null)
            {
                actionController = GetComponent<ActionController>();
            }

            if (actionController != null)
            {
                ownsActionControllerLock = actionController.CurrentActionName == nameof(CrowdControl) ||
                    actionController.RequestAction(
                        nameof(CrowdControl),
                        CrowdControlActionPriority,
                        true,
                        lockFacing: false);
            }

            return;
        }

        if (ownsActionControllerLock && actionController != null)
        {
            actionController.ClearAction(nameof(CrowdControl));
        }

        ownsActionControllerLock = false;
    }

    private float GetGravityScaleOr(float fallback, bool forceAirborne = false)
    {
        if (playerJump != null)
        {
            return playerJump.NormalGravityScale;
        }

        if (enemyGravity != null)
        {
            return enemyGravity.GetGravityScaleOr(fallback, forceAirborne);
        }

        return body != null ? body.gravityScale : fallback;
    }

    private void BeginExternalGravityControl()
    {
        if (playerJump != null)
        {
            playerJump.BeginCrowdControlGravityControl();
        }
        else if (enemyGravity != null)
        {
            enemyGravity.BeginCrowdControlGravityControl();
        }
        else if (body != null)
        {
            body.gravityScale = 0f;
        }
    }

    private void SetExternalGravityScale(float gravityScale)
    {
        if (playerJump != null)
        {
            playerJump.SetCrowdControlGravityScale(gravityScale);
        }
        else if (enemyGravity != null)
        {
            enemyGravity.SetCrowdControlGravityScale(gravityScale);
        }
        else if (body != null)
        {
            body.gravityScale = Mathf.Max(0f, gravityScale);
        }
    }

    private bool HasGroundSupportInternal()
    {
        if (actionController != null)
        {
            return actionController.IsGrounded;
        }

        return groundSupportColliders.Count > 0;
    }

    private float GetEffectMotionEndVerticalSpeed()
    {
        float duration = Mathf.Max(effectMotionDuration, Time.fixedDeltaTime);
        if (effectMotionType == CrowdControlMotionType.Straight)
        {
            return effectVerticalDistance / duration;
        }

        if (effectMotionType != CrowdControlMotionType.Arc)
        {
            return 0f;
        }

        float sampleStep = Mathf.Min(Time.fixedDeltaTime, duration);
        float previousProgress = Mathf.Clamp01(1f - sampleStep / duration);
        float previousY = EvaluateAsymmetricArc(
            previousProgress,
            effectArcPeakProgress,
            effectArcHeight,
            effectVerticalDistance);
        float endY = EvaluateAsymmetricArc(
            1f,
            effectArcPeakProgress,
            effectArcHeight,
            effectVerticalDistance);
        return (endY - previousY) / Mathf.Max(sampleStep, 0.001f);
    }

    private Vector2 GetEffectMotionEndVelocity()
    {
        float duration = Mathf.Max(effectMotionDuration, Time.fixedDeltaTime);
        return new Vector2(
            effectHorizontalDistance / duration,
            GetEffectMotionEndVerticalSpeed());
    }

    private void BeginCrowdControlMomentum(Vector2 requestedVelocity)
    {
        CancelCrowdControlMomentum();
        if (body == null || HasGroundSupportInternal() || crowdControlMomentumDuration <= 0f)
        {
            return;
        }

        Vector2 velocity = new Vector2(
            Mathf.Clamp(
                requestedVelocity.x,
                -maxHorizontalCrowdControlSpeed,
                maxHorizontalCrowdControlSpeed),
            -Mathf.Min(
                Mathf.Max(0f, -requestedVelocity.y),
                maxDownwardCrowdControlSpeed));
        if (velocity.sqrMagnitude <= 0.000001f)
        {
            return;
        }

        isApplyingCrowdControlMomentum = true;
        crowdControlMomentumInitialVelocity = velocity;
        crowdControlMomentumElapsed = 0f;
        body.linearVelocity = velocity;
    }

    private void UpdateCrowdControlMomentum()
    {
        if (!isApplyingCrowdControlMomentum)
        {
            return;
        }

        if (body == null)
        {
            CancelCrowdControlMomentum();
            return;
        }

        if (HasGroundSupportInternal())
        {
            body.linearVelocity = new Vector2(0f, body.linearVelocity.y);
            CancelCrowdControlMomentum();
            return;
        }

        float duration = Mathf.Max(crowdControlMomentumDuration, 0.001f);
        float previousRemaining = 1f - Mathf.Clamp01(crowdControlMomentumElapsed / duration);
        Vector2 previousMomentum = crowdControlMomentumInitialVelocity * previousRemaining;
        crowdControlMomentumElapsed = Mathf.Min(
            crowdControlMomentumElapsed + Time.fixedDeltaTime,
            duration);
        float currentRemaining = 1f - Mathf.Clamp01(crowdControlMomentumElapsed / duration);
        Vector2 currentMomentum = crowdControlMomentumInitialVelocity * currentRemaining;
        Vector2 velocityCorrection = currentMomentum - previousMomentum;

        // Do not let removing the temporary X component reverse the target's
        // horizontal direction or removing downward momentum launch it upward.
        if (velocityCorrection.x < 0f)
        {
            velocityCorrection.x = Mathf.Max(velocityCorrection.x, -Mathf.Max(0f, body.linearVelocity.x));
        }
        else if (velocityCorrection.x > 0f)
        {
            velocityCorrection.x = Mathf.Min(velocityCorrection.x, Mathf.Max(0f, -body.linearVelocity.x));
        }

        if (velocityCorrection.y > 0f)
        {
            velocityCorrection.y = Mathf.Min(velocityCorrection.y, Mathf.Max(0f, -body.linearVelocity.y));
        }

        body.linearVelocity += velocityCorrection;

        if (crowdControlMomentumElapsed >= duration)
        {
            CancelCrowdControlMomentum();
        }
    }

    private void CancelCrowdControlMomentum()
    {
        isApplyingCrowdControlMomentum = false;
        crowdControlMomentumInitialVelocity = Vector2.zero;
        crowdControlMomentumElapsed = 0f;
    }

    private void UpdateManualArc()
    {
        launchElapsed = Mathf.Min(launchElapsed + Time.fixedDeltaTime, launchDuration);
        float progress = Mathf.Clamp01(launchElapsed / launchDuration);
        float arcProgress = 2f * progress - progress * progress;
        float nextY = launchStartY + (targetApexY - launchStartY) * arcProgress;
        float nextX = body.position.x;
        body.MovePosition(new Vector2(nextX, nextY));

        if (launchElapsed >= launchDuration)
        {
            BeginFallAtApex();
        }
    }

    private void BeginFallAtApex()
    {
        body.position = new Vector2(body.position.x, targetApexY);
        body.linearVelocity = new Vector2(body.linearVelocity.x, 0f);
        isFallingAfterLaunch = true;
        if (playerJump != null)
        {
            playerJump.BeginCrowdControlLaunchFall();
        }
        else if (enemyGravity != null)
        {
            enemyGravity.BeginLaunchFall(targetFallGravityScale);
        }
        else if (body != null)
        {
            body.gravityScale = targetFallGravityScale;
        }
    }

    private void UpdateFall()
    {
        if (playerJump != null)
        {
            // PlayerJump remains the sole owner of Player gravity.
            return;
        }

        if (enemyGravity != null)
        {
            enemyGravity.UpdateLaunchFall();
            return;
        }

        if (body != null)
        {
            body.gravityScale = targetFallGravityScale;
        }
    }

    private void OnCollisionEnter2D(Collision2D collision)
    {
        UpdateGroundSupportContacts(collision);
        TryBeginGroundSlide(collision);
        TryFinishOnLanding(collision);
    }

    private void OnCollisionStay2D(Collision2D collision)
    {
        UpdateGroundSupportContacts(collision);
        TryBeginGroundSlide(collision);
        TryFinishOnLanding(collision);
    }

    private void OnCollisionExit2D(Collision2D collision)
    {
        groundSupportColliders.Remove(collision.collider);
    }

    private void UpdateGroundSupportContacts(Collision2D collision)
    {
        bool hasUpwardSupport = false;
        for (int i = 0; i < collision.contactCount; i++)
        {
            if (collision.GetContact(i).normal.y > 0.5f)
            {
                hasUpwardSupport = true;
                break;
            }
        }

        if (hasUpwardSupport)
        {
            groundSupportColliders.Add(collision.collider);
            if (isApplyingCrowdControlMomentum)
            {
                CancelCrowdControlMomentum();
                if (body != null)
                {
                    body.linearVelocity = new Vector2(0f, body.linearVelocity.y);
                }
            }
        }
        else
        {
            groundSupportColliders.Remove(collision.collider);
        }
    }

    private void TryFinishOnLanding(Collision2D collision)
    {
        if (!isFallingAfterLaunch || body == null || body.linearVelocity.y > 0.1f)
        {
            return;
        }

        for (int i = 0; i < collision.contactCount; i++)
        {
            if (collision.GetContact(i).normal.y > 0.5f)
            {
                body.linearVelocity = new Vector2(body.linearVelocity.x, 0f);
                RestoreGravity();
                return;
            }
        }
    }

    private void RestoreGravity()
    {
        if (body != null)
        {
            // Clear momentum before restoring the original constraints, so the
            // enemy does not slide away on the landing frame.
            body.linearVelocity = new Vector2(0f, body.linearVelocity.y);
            body.constraints = originalConstraints;
        }

        if (playerJump != null)
        {
            playerJump.EndCrowdControlLaunchFall();
        }
        else if (enemyGravity != null)
        {
            enemyGravity.EndLaunchFall(originalGravityScale);
        }
        else if (body != null)
        {
            body.gravityScale = originalGravityScale;
        }

        isBeingLaunched = false;
        isFallingAfterLaunch = false;
    }

    private void OnDisable()
    {
        if (hitReceiver != null)
        {
            hitReceiver.HitReceived -= HandleHitReceived;
        }

        if (isBeingLaunched)
        {
            RestoreGravity();
        }

        if (isApplyingEffectMotion)
        {
            FinishEffectMotion();
        }

        if (isUnderGrabControl)
        {
            EndGrabControlInternal(Vector2.zero, 0f);
        }

        actionLockRemaining = 0f;
        enemyGravity?.CancelAirborneRecovery();
        CancelCrowdControlMomentum();
        groundSupportColliders.Clear();
        RefreshActionControllerLock();
    }

    private void OnValidate()
    {
        knockbackResistance = Mathf.Clamp01(knockbackResistance);
        launchResistance = Mathf.Clamp01(launchResistance);
        stunResistance = Mathf.Clamp01(stunResistance);
        maxHorizontalCrowdControlSpeed = Mathf.Max(0f, maxHorizontalCrowdControlSpeed);
        maxDownwardCrowdControlSpeed = Mathf.Max(0f, maxDownwardCrowdControlSpeed);
        crowdControlMomentumDuration = Mathf.Max(0f, crowdControlMomentumDuration);
    }
}

