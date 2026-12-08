using System.Collections;
using System.Collections.Generic;
using DG.Tweening;
using FMODUnity;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Serialization;

[DisallowMultipleComponent]
public sealed class PlayerBlaster : MonoBehaviour
{
    [Header("Visuals")]
    [SerializeField] private GameObject normalVisual;
    [SerializeField] private GameObject aimVisual;
    [SerializeField] private Camera aimCamera;
    [SerializeField] private Transform headPivot;
    [SerializeField] private Transform handPivot;
    [SerializeField] private Transform firePivot;
    [SerializeField] private Animator headAnimator;
    [SerializeField] private Animator bodyAnimator;
    [SerializeField] private Animator handAnimator;
    [SerializeField] private Animator lowerBodyAnimator;

    [Header("Movement")]
    [Tooltip("Tỷ lệ tốc độ di chuyển ngang khi đang aim so với moveSpeed gốc của PlayerMovement.")]
    [SerializeField, Range(0.05f, 1f)] private float aimingMoveSpeedMultiplier = 0.65f;

    [Header("Targeting")]
    [SerializeField] private GameObject aimVfxPrefab;
    [SerializeField] private LayerMask enemyLayers = 1 << 7;
    [SerializeField] private LayerMask groundLayers = 1 << 8;
    [SerializeField, Min(0f)] private float rotationSpeed = 30f;
    [FormerlySerializedAs("disappearDelay")]
    [SerializeField, Min(0f)] private float postShotDuration = 1f;

    [Header("Instant hit")]
    [SerializeField] private GameObject blasterVfxPrefab;
    [SerializeField, Min(0)] private int damage = 1;
    [SerializeField, Min(0f)] private float poiseDamage = 1f;
    [Header("Air target launch")]
    [Tooltip("Độ cao mục tiêu bị hất lên, tính bằng world units từ vị trí Rigidbody2D hiện tại.")]
    [SerializeField, Min(0f)] private float airTargetLaunchHeight = 0.5f;
    [Tooltip("Thời gian mục tiêu đi từ vị trí hiện tại đến đỉnh hất, tính bằng giây.")]
    [SerializeField, Min(0.01f)] private float airTargetLaunchDuration = 0.25f;

    [Header("Aerial shot")]
    [Tooltip("Mức trọng lực trong nhịp hãm ngắn ngay sau phát bắn trên không.")]
    [SerializeField, Range(0.001f, 1f)] private float shotGravityMultiplier = 0.12f;
    [Tooltip("Thời gian giữ mức hãm mạnh sau khi bắn. Đây không phải bộ đếm 2 giây của thời gian trên không.")]
    [SerializeField, Min(0f)] private float shotGravityGraceDuration = 0.12f;
    [Tooltip("Thời gian hồi gravity từ mức hãm về gravity rơi bình thường.")]
    [SerializeField, Min(0f)] private float shotGravityRecoveryDuration = 0.12f;
    [Tooltip("Giới hạn tốc độ rơi ngay lúc phát bắn hãm lại cú rơi nhanh.")]
    [SerializeField, Min(0.01f)] private float shotMaxFallSpeed = 0.1f;

    [Header("Sound")]
    [Tooltip("FMOD event phát khi AimVFX bắt đầu hiện tại mục tiêu.")]
    [SerializeField] private EventReference aimVfxAppearSound;
    [Tooltip("FMOD event phát tại muzzle khi Blaster khai hỏa.")]
    [SerializeField] private EventReference blasterShotSound;
    [Tooltip("FMOD event phát khi AimVFX bắt đầu biến mất.")]
    [SerializeField] private EventReference aimVfxDisappearSound;

    private static readonly int VisibleId = Animator.StringToHash("Visible");
    private static readonly int MovingForwardId = Animator.StringToHash("IsMovingForward");
    private static readonly int MovingBackwardId = Animator.StringToHash("IsMovingBackward");
    private readonly List<Target> targets = new List<Target>();
    private readonly HashSet<int> seen = new HashSet<int>();
    private Collider2D playerCollider;
    private Rigidbody2D playerBody;
    private PlayerMovement playerMovement;
    private PlayerJump playerJump;
    private PlayerHighTime playerHighTime;
    private ActionController actionController;
    private GameObject marker;
    private Animator markerAnimator;
    private Tween markerRotation;
    private Tween markerDisappearDelay;
    private Transform currentAimPoint;
    private Quaternion headBaseRotation;
    private Quaternion handBaseRotation;
    private Coroutine fireRoutine;
    private bool rightHeld;
    private bool previousRightHeld;
    private bool ignoreRightUntilRelease;
    private bool blasterActive;
    private bool blankShotActive;
    private bool suppressedByAction;
    private bool aimInterruptedByJump;
    private bool jumpBlocksBlaster;
    private bool markerDisappearing;
    private bool lowerWasAirborne;
    private int nextHandFire;
    private int shotsInCurrentStyleMove;
    private long blasterStyleMoveUseId;
    private int facing = 1;

    private sealed class Target
    {
        public Transform root;
        public Transform aimPoint;
        public Collider2D collider;
        public HitReceiver receiver;
        public float distance;
    }

    private void Awake()
    {
        playerCollider = GetComponent<Collider2D>();
        playerBody = GetComponent<Rigidbody2D>();
        playerMovement = GetComponent<PlayerMovement>();
        playerJump = GetComponent<PlayerJump>();
        playerHighTime = GetComponent<PlayerHighTime>();
        actionController = GetComponent<ActionController>();
        ResolveReferences();
        if (aimCamera == null) aimCamera = Camera.main;
        if (enemyLayers.value == 0) enemyLayers = 1 << LayerMask.NameToLayer("Enemy");
        if (groundLayers.value == 0) groundLayers = 1 << LayerMask.NameToLayer("Ground");
        if (headPivot != null) headBaseRotation = headPivot.localRotation;
        if (handPivot != null) handBaseRotation = handPivot.localRotation;
        if (aimVisual != null) aimVisual.SetActive(false);
        if (normalVisual != null) normalVisual.SetActive(true);
    }

    private void OnEnable()
    {
        if (actionController != null) actionController.ActionStarted += HandleActionStarted;
    }

    private void OnDisable()
    {
        if (actionController != null) actionController.ActionStarted -= HandleActionStarted;
        StopFireRoutine();
        markerRotation?.Kill();
        markerDisappearDelay?.Kill();
        if (marker != null) Destroy(marker);
        marker = null;
        blasterActive = false;
        blankShotActive = false;
        rightHeld = false;
        previousRightHeld = false;
        ignoreRightUntilRelease = false;
        suppressedByAction = false;
        aimInterruptedByJump = false;
        jumpBlocksBlaster = false;
        if (aimVisual != null) aimVisual.SetActive(false);
        if (normalVisual != null) normalVisual.SetActive(true);
        if (playerMovement != null) playerMovement.SetAiming(false, 1f, facing);
        RestoreAimPivots();
    }

    public void OnMove(InputValue value)
    {
        // Keep PlayerMovement as the single source of truth even if this
        // component also receives the PlayerInput Send Messages callback.
        if (playerMovement != null) playerMovement.OnMove(value);
    }

    private void Update()
    {
        bool mouseRightPressed = Mouse.current != null && Mouse.current.rightButton.isPressed;

        // This action is polled directly from Mouse.current, outside PlayerInput,
        // so disabling the Player action map does not block it by itself.
        if (Time.timeScale <= 0f)
        {
            ignoreRightUntilRelease = mouseRightPressed;
            rightHeld = false;
            previousRightHeld = false;
            if (blasterActive) InterruptBlaster();
            if (currentAimPoint != null)
            {
                currentAimPoint = null;
                HideMarker(true);
            }
            FinishMarkerWhenHidden();
            return;
        }

        if (ignoreRightUntilRelease)
        {
            rightHeld = false;
            previousRightHeld = false;
            if (!mouseRightPressed)
                ignoreRightUntilRelease = false;
            FinishMarkerWhenHidden();
            return;
        }

        rightHeld = mouseRightPressed;
        if (jumpBlocksBlaster && (playerJump == null || playerJump.IsGrounded))
            jumpBlocksBlaster = false;
        bool blocked = IsBlockedByOtherAction();

        if (blocked)
        {
            if (blasterActive) InterruptBlaster();
            if (rightHeld && (jumpBlocksBlaster ||
                (actionController != null && actionController.CurrentActionName == nameof(PlayerJump))))
            {
                aimInterruptedByJump = true;
            }
            if (rightHeld) suppressedByAction = true;
        }
        else if (suppressedByAction && rightHeld)
        {
            // Keep the aim input latched through the jump, then resume as soon
            // as the ground check reports landing. Jumping cancels Blaster;
            // it must not cancel the held mouse input itself.
            bool waitingForJumpLanding = aimInterruptedByJump &&
                                         playerJump != null &&
                                         !playerJump.IsGrounded;
            if (!waitingForJumpLanding) suppressedByAction = false;
        }

        if (rightHeld)
        {
            RefreshTargets();
            Target selected = ChooseTarget();
            if (selected != null)
            {
                currentAimPoint = selected.aimPoint;
                ShowMarker(currentAimPoint);
                if (!blocked && !suppressedByAction)
                {
                    if (!blasterActive) EnterBlaster();
                    blankShotActive = false;
                    UpdateAimPose(currentAimPoint);
                    UpdateLowerBody();
                }
            }
            else
            {
                HideMarker(true);
                if (blasterActive && !blankShotActive) ExitBlaster();
            }
        }
        else if (previousRightHeld)
        {
            bool shotAfterJumpInterruption = aimInterruptedByJump && currentAimPoint != null;
            bool canShootNormally = !blocked && !suppressedByAction;
            bool canFireBlank = canShootNormally ||
                                (currentAimPoint == null && aimInterruptedByJump && IsOnlyBlockedByJump());
            bool mayShootTarget = canShootNormally || shotAfterJumpInterruption;
            Target releaseTarget = mayShootTarget ? FindCurrentAimTarget() : null;

            if (releaseTarget != null)
            {
                StartMarkerRelease();
                FireShot(releaseTarget);
            }
            else if (canFireBlank)
            {
                // No valid target: the held input stayed completely idle, but
                // release still performs a horizontal blank shot without aim VFX or hit effects.
                markerDisappearDelay?.Kill();
                markerDisappearDelay = null;
                currentAimPoint = null;
                if (markerAnimator != null) HideMarker(true);
                FireShot(null);
            }
            else
            {
                if (currentAimPoint != null) StartMarkerRelease();
                else if (markerAnimator != null) HideMarker(true);
                if (blasterActive) ExitBlaster();
            }
            suppressedByAction = false;
            aimInterruptedByJump = false;
        }

        if (!rightHeld && blasterActive && !blocked && currentAimPoint != null)
        {
            UpdateAimPose(currentAimPoint);
            UpdateLowerBody();
        }

        previousRightHeld = rightHeld;
        FinishMarkerWhenHidden();
    }

    private void LateUpdate()
    {
        if (marker == null) return;
        if (currentAimPoint != null) marker.transform.position = currentAimPoint.position;
        else if (!markerDisappearing)
        {
            markerDisappearDelay?.Kill();
            markerDisappearDelay = null;
            HideMarker(true);
        }
    }

    private bool IsBlockedByOtherAction()
    {
        if (HitReceiver.IsHitStopped(this)) return true;
        if (blankShotActive && !rightHeld &&
            (actionController == null || actionController.CurrentActionName == nameof(PlayerJump)))
            return false;
        if (jumpBlocksBlaster && playerJump != null && !playerJump.IsGrounded) return true;
        if (actionController == null || actionController.CurrentActionName == "Idle") return false;
        if (actionController.CurrentActionName == nameof(PlayerHighTime) &&
            playerHighTime != null && playerHighTime.CanBlasterInterruptAerialFall)
            return false;
        return true;
    }

    private bool IsOnlyBlockedByJump()
    {
        if (HitReceiver.IsHitStopped(this)) return false;

        string actionName = actionController != null ? actionController.CurrentActionName : "Idle";
        bool jumpActive = actionName == nameof(PlayerJump) ||
                          (jumpBlocksBlaster && playerJump != null && !playerJump.IsGrounded);
        if (!jumpActive) return false;
        return actionName == "Idle" || actionName == nameof(PlayerJump);
    }

    private void HandleActionStarted(string actionName)
    {
        if (actionName == "Blaster") return;
        jumpBlocksBlaster = actionName == nameof(PlayerJump);
        aimInterruptedByJump = actionName == nameof(PlayerJump) && rightHeld;
        suppressedByAction = rightHeld;
        if (blasterActive) InterruptBlaster();
    }

    private void InterruptBlaster()
    {
        StopFireRoutine();
        ExitBlaster();
        // The target marker is intentionally independent and continues following the target.
    }

    private void ResolveReferences()
    {
        if (normalVisual == null) normalVisual = FindNamed(transform, "Kade")?.gameObject;
        if (aimVisual == null)
            aimVisual = FindNamed(transform, "AimVisual")?.gameObject ?? FindNamed(transform, "AimVIsual")?.gameObject;
        if (aimVisual == null) return;
        Animator[] animators = aimVisual.GetComponentsInChildren<Animator>(true);
        foreach (Animator candidate in animators)
        {
            string name = candidate.runtimeAnimatorController != null ? candidate.runtimeAnimatorController.name : candidate.gameObject.name;
            if (headAnimator == null && name.IndexOf("Head", System.StringComparison.OrdinalIgnoreCase) >= 0) headAnimator = candidate;
            else if (bodyAnimator == null && name.IndexOf("Body", System.StringComparison.OrdinalIgnoreCase) >= 0 && name.IndexOf("Lower", System.StringComparison.OrdinalIgnoreCase) < 0) bodyAnimator = candidate;
            else if (handAnimator == null && name.IndexOf("Hand", System.StringComparison.OrdinalIgnoreCase) >= 0) handAnimator = candidate;
            else if (lowerBodyAnimator == null && name.IndexOf("Lower", System.StringComparison.OrdinalIgnoreCase) >= 0) lowerBodyAnimator = candidate;
        }
        if (headPivot == null) headPivot = FindNamed(aimVisual.transform, "HeadPivot");
        if (handPivot == null) handPivot = FindNamed(aimVisual.transform, "HandPivot") ?? FindNamed(aimVisual.transform, "AimPivot");
        if (firePivot == null && handPivot != null)
            firePivot = FindNamed(handPivot, "AimPivot") ?? FindNamed(handPivot, "FirePivot") ?? handPivot;

        // Resolve this by the known rig path so another Animator controller
        // with "Lower" in its name cannot be mistaken for the locomotion rig.
        Transform lowerPivot = FindNamed(aimVisual.transform, "LowerPivot");
        Animator rigLowerAnimator = lowerPivot != null
            ? lowerPivot.GetComponentInChildren<Animator>(true)
            : null;
        if (rigLowerAnimator != null) lowerBodyAnimator = rigLowerAnimator;
    }

    private static Transform FindNamed(Transform root, string name)
    {
        foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
            if (child.name == name) return child;
        return null;
    }

    private void RefreshTargets()
    {
        targets.Clear();
        seen.Clear();
        if (aimCamera == null || playerCollider == null) return;
        float cameraDepth = Mathf.Abs(aimCamera.transform.position.z - transform.position.z);
        Vector3 bottomLeft = aimCamera.ViewportToWorldPoint(new Vector3(0f, 0f, cameraDepth));
        Vector3 topRight = aimCamera.ViewportToWorldPoint(new Vector3(1f, 1f, cameraDepth));
        // Include static breakable props even when they are not on the enemy layer.
        Collider2D[] hits = Physics2D.OverlapAreaAll(bottomLeft, topRight, ~0);
        Vector2 origin = playerCollider.bounds.center;
        foreach (Collider2D hit in hits)
        {
            if (hit == null || !hit.enabled || !hit.gameObject.activeInHierarchy) continue;
            HitReceiver receiver = HitReceiver.FindFor(hit);
            bool isBreakable = receiver != null &&
                               receiver.GetComponentInParent<BreakableObject>() != null;
            bool isEnemyLayer = (enemyLayers.value & (1 << hit.gameObject.layer)) != 0;
            if (!isBreakable && !isEnemyLayer) continue;

            Transform root = isBreakable ? receiver.transform : hit.transform;
            while (!isBreakable && root.parent != null &&
                   (enemyLayers.value & (1 << root.parent.gameObject.layer)) != 0)
            {
                root = root.parent;
            }
            if (!seen.Add(root.GetInstanceID())) continue;
            Transform point = FindNamed(root, "AimPoint");
            if (point == null && isBreakable) point = hit.transform;
            if (point == null) continue;
            Vector3 viewport = aimCamera.WorldToViewportPoint(point.position);
            if (viewport.z <= 0f || viewport.x < 0f || viewport.x > 1f || viewport.y < 0f || viewport.y > 1f) continue;
            Collider2D obstruction = Physics2D.Linecast(origin, point.position, groundLayers).collider;
            if (obstruction != null && HitReceiver.FindFor(obstruction) != receiver) continue;
            targets.Add(new Target
            {
                root = root,
                aimPoint = point,
                collider = hit,
                receiver = receiver,
                distance = Vector2.Distance(origin, point.position)
            });
        }
    }

    private Target ChooseTarget()
    {
        if (targets.Count == 0) return null;
        Target nearest = null;
        foreach (Target target in targets)
            if (target.receiver != null && (nearest == null || target.distance < nearest.distance)) nearest = target;
        if (nearest == null || Mouse.current == null) return nearest;
        Vector2 mouse = Mouse.current.position.ReadValue();
        float depth = Mathf.Abs(aimCamera.transform.position.z - transform.position.z);
        Vector3 worldMouse = aimCamera.ScreenToWorldPoint(new Vector3(mouse.x, mouse.y, depth));
        Target closestToPointer = null;
        float pointerDistance = float.PositiveInfinity;
        foreach (Target target in targets)
        {
            if (target.receiver == null) continue;
            float distance = Vector2.Distance(worldMouse, target.aimPoint.position);
            if (distance < pointerDistance) { pointerDistance = distance; closestToPointer = target; }
        }
        float switchRadius = aimCamera.orthographic ? aimCamera.orthographicSize * 0.18f : 1f;
        if (closestToPointer != null && pointerDistance <= switchRadius) return closestToPointer;
        if (currentAimPoint != null)
            foreach (Target target in targets) if (target.aimPoint == currentAimPoint && target.receiver != null) return target;
        return nearest;
    }

    private void ShowMarker(Transform point)
    {
        if (marker == null)
        {
            if (aimVfxPrefab == null) return;
            marker = Instantiate(aimVfxPrefab, point.position, Quaternion.identity);
            markerAnimator = marker.GetComponentInChildren<Animator>(true);
            if (markerAnimator == null)
            {
                Debug.LogError("PlayerBlaster: AimVFX prefab needs an Animator with a Visible bool.", this);
                Destroy(marker); marker = null; return;
            }
            float duration = 360f / Mathf.Max(1f, rotationSpeed);
            markerRotation = marker.transform.DORotate(new Vector3(0f, 0f, 360f), duration, RotateMode.FastBeyond360)
                .SetEase(Ease.Linear).SetLoops(-1, LoopType.Restart).SetUpdate(true);
        }
        markerDisappearDelay?.Kill();
        markerDisappearDelay = null;
        markerDisappearing = false;
        marker.transform.position = point.position;
        if (!markerAnimator.GetBool(VisibleId))
            PlaySound(aimVfxAppearSound, marker.transform.position);
        markerAnimator.SetBool(VisibleId, true);
    }

    private void StartMarkerRelease()
    {
        if (markerAnimator == null) return;
        markerDisappearDelay?.Kill();
        if (postShotDuration <= 0f) { HideMarker(); return; }
        markerDisappearing = false;
        markerDisappearDelay = DOVirtual.DelayedCall(postShotDuration, () =>
        {
            markerDisappearDelay = null;
            if (marker != null) HideMarker();
        }).SetUpdate(true);
    }

    private void HideMarker(bool clearTarget = false)
    {
        markerDisappearDelay?.Kill();
        markerDisappearDelay = null;
        if (clearTarget) currentAimPoint = null;
        if (markerAnimator == null) return;
        if (marker != null && markerAnimator.GetBool(VisibleId))
            PlaySound(aimVfxDisappearSound, marker.transform.position);
        markerAnimator.SetBool(VisibleId, false);
        markerDisappearing = true;
    }

    private void FinishMarkerWhenHidden()
    {
        if (marker == null || !markerDisappearing || markerAnimator == null) return;
        if (markerAnimator.IsInTransition(0) || !markerAnimator.GetCurrentAnimatorStateInfo(0).IsName("Hidden")) return;
        markerRotation?.Kill();
        Destroy(marker);
        marker = null;
        markerAnimator = null;
        currentAimPoint = null;
        markerDisappearing = false;
    }

    private void EnterBlaster(bool lockFacingToAim = true)
    {
        StopFireRoutine();
        blasterActive = true;
        if (normalVisual != null) normalVisual.SetActive(false);
        if (aimVisual != null) aimVisual.SetActive(true);
        if (playerMovement != null)
        {
            if (lockFacingToAim) playerMovement.SetAiming(true, aimingMoveSpeedMultiplier, facing);
            else playerMovement.SetBlankShotMovement(true, aimingMoveSpeedMultiplier);
        }
        if (bodyAnimator != null) PlayState(bodyAnimator, "Idle_Body");
        if (headAnimator != null) PlayState(headAnimator, "Idle_Head");
        if (handAnimator != null) PlayState(handAnimator, "Idle_Hand");
        if (headPivot != null) headBaseRotation = headPivot.localRotation;
        if (handPivot != null) handBaseRotation = handPivot.localRotation;
        lowerWasAirborne = false;
    }

    private void UpdateAimPose(Transform point)
    {
        if (point == null) return;
        Vector2 origin = playerCollider != null ? playerCollider.bounds.center : (Vector2)transform.position;
        float dx = point.position.x - origin.x;
        if (Mathf.Abs(dx) > 0.001f)
        {
            facing = dx >= 0f ? 1 : -1;
            if (playerMovement != null) playerMovement.SetAiming(true, aimingMoveSpeedMultiplier, facing);
            else SetFacingScale(facing);
        }
        AimPivotAt(headPivot, point.position, headBaseRotation);
        AimPivotAt(handPivot, point.position, handBaseRotation);
    }

    private static void AimPivotAt(Transform pivot, Vector3 worldPoint, Quaternion baseRotation)
    {
        if (pivot == null || pivot.parent == null) return;
        Vector3 targetLocal = pivot.parent.InverseTransformPoint(worldPoint);
        Vector2 localDirection = targetLocal - pivot.localPosition;
        if (localDirection.sqrMagnitude < 0.0001f) return;
        float angle = Mathf.Atan2(localDirection.y, localDirection.x) * Mathf.Rad2Deg;
        pivot.localRotation = baseRotation * Quaternion.Euler(0f, 0f, angle);
    }

    private void UpdateLowerBody()
    {
        if (lowerBodyAnimator == null) return;
        float horizontalInput = playerMovement != null ? playerMovement.HorizontalMoveInput : 0f;
        bool moving = Mathf.Abs(horizontalInput) > 0.01f;
        int aimFacing = facing < 0 ? -1 : 1;
        bool forward = moving && horizontalInput * aimFacing > 0f;
        bool backward = moving && horizontalInput * aimFacing < 0f;

        bool airborne = playerJump != null && playerJump.IsAirborne;
        if (airborne)
        {
            lowerBodyAnimator.SetBool(MovingForwardId, false);
            lowerBodyAnimator.SetBool(MovingBackwardId, false);
            if (!lowerWasAirborne || !lowerBodyAnimator.GetCurrentAnimatorStateInfo(0).IsName("Aerial"))
                PlayState(lowerBodyAnimator, "Aerial");
            lowerWasAirborne = true;
            return;
        }
        if (lowerWasAirborne)
        {
            string state = !moving ? "Idle_Lower" : forward ? "Walking" : "Walking Backward";
            PlayState(lowerBodyAnimator, state);
            lowerWasAirborne = false;
        }
        lowerBodyAnimator.SetBool(MovingForwardId, forward);
        lowerBodyAnimator.SetBool(MovingBackwardId, backward);

        // The controller's transitions use these same bools. Synchronize the
        // state as a fallback as well, so a stale Animator state cannot keep
        // playing Walking after the direction has changed to backward.
        string locomotionState = !moving ? "Idle_Lower" : forward ? "Walking" : "Walking Backward";
        AnimatorStateInfo currentState = lowerBodyAnimator.GetCurrentAnimatorStateInfo(0);
        int locomotionHash = Animator.StringToHash("Base Layer." + locomotionState);
        if (lowerBodyAnimator.HasState(0, locomotionHash) &&
            !lowerBodyAnimator.IsInTransition(0) &&
            currentState.fullPathHash != locomotionHash)
        {
            lowerBodyAnimator.Play(locomotionHash, 0, 0f);
        }
    }

    private Target FindCurrentAimTarget()
    {
        if (currentAimPoint == null) return null;

        // Recheck layer, camera bounds, and Ground occlusion on release.
        RefreshTargets();
        Target target = null;
        foreach (Target candidate in targets)
            if (candidate.aimPoint == currentAimPoint && candidate.receiver != null) { target = candidate; break; }
        return target;
    }

    private void FireShot(Target target)
    {
        if (shotsInCurrentStyleMove == 0)
        {
            blasterStyleMoveUseId = StyleRankSystem.NextMoveUseId();
        }

        shotsInCurrentStyleMove++;
        if (shotsInCurrentStyleMove >= 3)
        {
            StyleRankSystem.Instance?.RegisterMoveUse(nameof(PlayerBlaster), blasterStyleMoveUseId);
            shotsInCurrentStyleMove = 0;
        }

        bool hasTarget = target != null && target.aimPoint != null && target.receiver != null;
        // Blank shots use the player's live facing, while aimed shots keep the
        // target-facing behavior used by the existing lock-on path.
        if (!hasTarget) facing = transform.localScale.x < 0f ? -1 : 1;
        if (!blasterActive) EnterBlaster(hasTarget);
        else if (!hasTarget && playerMovement != null)
            playerMovement.SetBlankShotMovement(true, aimingMoveSpeedMultiplier);
        blankShotActive = !hasTarget;
        if (hasTarget) UpdateAimPose(target.aimPoint);
        else RestoreAimPivots();

        bool airborne = playerJump != null && playerJump.IsAirborne;
        if (!airborne) UpdateLowerBody();
        if (airborne && lowerBodyAnimator != null) PlayState(lowerBodyAnimator, "Aerial");
        if (bodyAnimator != null) PlayState(bodyAnimator, "Fire_Body");
        if (headAnimator != null) PlayState(headAnimator, "Fire_Head");
        string handState = nextHandFire == 0 ? "Fire1_Hand" : "Fire2_Hand";
        nextHandFire = 1 - nextHandFire;
        if (handAnimator != null) PlayState(handAnimator, handState);

        Vector3 muzzle = firePivot != null ? firePivot.position : handPivot != null ? handPivot.position : transform.position;
        Vector2 aimDirection = hasTarget
            ? (Vector2)(target.aimPoint.position - muzzle)
            : Vector2.right * (facing < 0 ? -1 : 1);
        if (aimDirection.sqrMagnitude < 0.0001f) aimDirection = Vector2.right * facing;
        float angle = Mathf.Atan2(aimDirection.y, aimDirection.x) * Mathf.Rad2Deg;
        PlaySound(blasterShotSound, muzzle);
        if (blasterVfxPrefab != null)
        {
            GameObject vfx = Instantiate(blasterVfxPrefab, muzzle, Quaternion.Euler(0f, 0f, angle));
            if (vfx.GetComponentInChildren<DestroyVfxAfterAnimation>(true) == null) vfx.AddComponent<DestroyVfxAfterAnimation>();
        }

        if (hasTarget)
        {
            HitInfo hit = new HitInfo(gameObject, damage, poiseDamage, Mathf.Sign(target.aimPoint.position.x - transform.position.x),
                hitStopDuration: 0f,
                targetCenter: target.aimPoint.position,
                isBlasterHit: true,
                styleMoveId: nameof(PlayerBlaster),
                styleMoveUseId: blasterStyleMoveUseId,
                registerStyleMoveOnHit: false);
            if (target.receiver.ReceiveHit(hit) && !hit.TargetWasGroundedAtHit)
            {
                Rigidbody2D targetBody = ResolveTargetRigidbody(target);
                CrowdControl targetCrowdControl = ResolveTargetCrowdControl(target);
                if (targetBody != null && targetBody.bodyType == RigidbodyType2D.Dynamic && targetCrowdControl != null)
                {
                    targetCrowdControl.LaunchToHeight(
                        targetBody.position.y + airTargetLaunchHeight,
                        airTargetLaunchDuration,
                        playerJump != null ? playerJump.FallGravityScale : targetBody.gravityScale);
                }
            }
        }

        if (airborne && playerHighTime != null &&
            playerHighTime.InterruptAerialFallRecoveryForBlaster() && hasTarget)
            UpdateAimPose(target.aimPoint);

        if (airborne && playerJump != null)
        {
            jumpBlocksBlaster = false;
            playerJump.BeginAerialBlasterShot(
                shotGravityMultiplier,
                shotGravityGraceDuration,
                shotGravityRecoveryDuration,
                shotMaxFallSpeed);
        }

        StopFireRoutine();
        fireRoutine = StartCoroutine(FinishFirePose(airborne));
    }

    private static Rigidbody2D ResolveTargetRigidbody(Target target)
    {
        if (target == null) return null;

        if (target.receiver != null)
        {
            Rigidbody2D body = target.receiver.GetComponent<Rigidbody2D>();
            if (body == null) body = target.receiver.GetComponentInParent<Rigidbody2D>();
            if (body == null) body = target.receiver.GetComponentInChildren<Rigidbody2D>();
            if (body != null) return body;
        }

        if (target.root != null)
        {
            Rigidbody2D body = target.root.GetComponent<Rigidbody2D>();
            if (body == null) body = target.root.GetComponentInParent<Rigidbody2D>();
            if (body == null) body = target.root.GetComponentInChildren<Rigidbody2D>();
            if (body != null) return body;
        }

        return target.collider != null ? target.collider.attachedRigidbody : null;
    }

    private static CrowdControl ResolveTargetCrowdControl(Target target)
    {
        if (target == null) return null;
        if (target.receiver != null)
        {
            CrowdControl control = target.receiver.GetComponent<CrowdControl>();
            if (control == null) control = target.receiver.GetComponentInParent<CrowdControl>();
            if (control != null) return control;
        }
        if (target.root != null)
        {
            CrowdControl control = target.root.GetComponent<CrowdControl>();
            if (control == null) control = target.root.GetComponentInParent<CrowdControl>();
            if (control == null) control = target.root.GetComponentInChildren<CrowdControl>();
            if (control != null) return control;
        }
        return target.collider != null ? target.collider.GetComponentInParent<CrowdControl>() : null;
    }

    private IEnumerator FinishFirePose(bool aerialShot)
    {
        yield return null;
        float duration = Mathf.Max(StateLength(bodyAnimator), StateLength(headAnimator), StateLength(handAnimator));
        if (duration > 0f) yield return new WaitForSeconds(duration);
        if (aerialShot)
        {
            fireRoutine = null;
            ExitBlaster();
            yield break;
        }
        if (bodyAnimator != null) PlayState(bodyAnimator, "Idle_Body");
        if (headAnimator != null) PlayState(headAnimator, "Idle_Head");
        if (handAnimator != null) PlayState(handAnimator, "Idle_Hand");
        if (postShotDuration > 0f) yield return new WaitForSeconds(postShotDuration);
        fireRoutine = null;
        if (blankShotActive || !rightHeld || IsBlockedByOtherAction()) ExitBlaster();
    }

    private static float StateLength(Animator animator)
    {
        if (animator == null || !animator.isActiveAndEnabled) return 0f;
        return animator.GetCurrentAnimatorStateInfo(0).length / Mathf.Max(0.01f, animator.speed);
    }

    private static void PlaySound(EventReference soundEvent, Vector3 position)
    {
        if (!soundEvent.IsNull)
            RuntimeManager.PlayOneShot(soundEvent, position);
    }

    private static void PlayState(Animator animator, string state)
    {
        if (animator == null || !animator.isActiveAndEnabled) return;
        int fullHash = Animator.StringToHash("Base Layer." + state);
        int shortHash = Animator.StringToHash(state);
        if (animator.HasState(0, fullHash)) animator.Play(fullHash, 0, 0f);
        else if (animator.HasState(0, shortHash)) animator.Play(shortHash, 0, 0f);
    }

    private void ExitBlaster()
    {
        bool wasBlankShot = blankShotActive;
        blankShotActive = false;
        if (!blasterActive) return;
        blasterActive = false;
        if (aimVisual != null) aimVisual.SetActive(false);
        if (normalVisual != null) normalVisual.SetActive(true);
        if (playerMovement != null)
        {
            if (wasBlankShot)
            {
                facing = transform.localScale.x < 0f ? -1 : 1;
                playerMovement.SetBlankShotMovement(false, 1f);
            }
            else playerMovement.SetAiming(false, 1f, facing);
        }
        RestoreAimPivots();
    }

    private void RestoreAimPivots()
    {
        if (headPivot != null) headPivot.localRotation = headBaseRotation;
        if (handPivot != null) handPivot.localRotation = handBaseRotation;
    }

    private void SetFacingScale(int direction)
    {
        Vector3 scale = transform.localScale;
        scale.x = Mathf.Abs(scale.x) * direction;
        transform.localScale = scale;
    }

    private void StopFireRoutine()
    {
        if (fireRoutine == null) return;
        StopCoroutine(fireRoutine);
        fireRoutine = null;
    }
}
