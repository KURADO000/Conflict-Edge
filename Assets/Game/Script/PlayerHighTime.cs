using System.Collections;
using System.Collections.Generic;
using FMODUnity;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.InputSystem;
using UnityEngine.Playables;

[DefaultExecutionOrder(10)]
[DisallowMultipleComponent]
[RequireComponent(typeof(Rigidbody2D))]
[RequireComponent(typeof(ActionController))]
[RequireComponent(typeof(PlayerJump))]
public class PlayerHighTime : MonoBehaviour
{
    private enum MovePhase
    {
        Idle,
        Startup,
        FollowUp,
        AirRecovery
    }

    [Header("Action")]
    [SerializeField] private int actionPriority = 30;
    [SerializeField] private bool lockMovement = true;

    [Header("Input Buffer")]
    [Tooltip("Thời gian giữ lệnh High Time sau khi action đang chạy nhả quyền.")]
    [SerializeField, Min(0f)] private float inputBufferDuration = 0.15f;

    [Header("Startup Movement")]
    [Tooltip("Quãng nhích về phía trước trong animation Startup.")]
    [SerializeField, Min(0f)] private float startupMoveDistance = 0.35f;
    [Tooltip("Thời gian thực hiện quãng nhích Startup.")]
    [SerializeField, Min(0f)] private float startupMoveDuration = 0.1f;

    [Header("Character Animations")]
    [Tooltip("Animator nhân vật; chỉ animation của High Time được phát qua Animator này.")]
    [SerializeField] private Animator characterAnimator;
    [Tooltip("Clip chạy đủ một lượt ngay sau khi bấm Q.")]
    [SerializeField] private AnimationClip startupAnimation;
    [Tooltip("Clip dùng nếu nhả Q trước khi startup kết thúc.")]
    [SerializeField] private AnimationClip groundAnimation;
    [Tooltip("Clip dùng nếu vẫn giữ Q khi startup kết thúc.")]
    [SerializeField] private AnimationClip aerialAnimation;
    [SerializeField, Min(0.01f)] private float startupFallbackDuration = 0.4f;
    [SerializeField, Min(0.01f)] private float groundFallbackDuration = 0.4f;
    [SerializeField, Min(0.01f)] private float aerialFallbackDuration = 0.4f;

    [Header("Sound")]
    [Tooltip("FMOD event dùng chung cho High Time Ground và Aerial; phát ngay khi bấm Q được nhận.")]
    [SerializeField] private EventReference highTimeSoundEvent;

    [Header("Aerial VFX")]
    [Tooltip("Prefab chỉ được spawn khi High Time chuyển sang biến thể Aerial.")]
    [SerializeField] private GameObject aerialVfxPrefab;
    [Tooltip("Độ trễ tính từ lúc bắt đầu animation Aerial.")]
    [SerializeField, Min(0f)] private float aerialVfxDelay;
    [Tooltip("Offset theo world unit từ vị trí nhân vật; X tự đảo theo hướng quay của nhân vật.")]
    [SerializeField] private Vector3 aerialVfxOffset;
    [Tooltip("Thời gian tồn tại dự phòng nếu prefab không có Animator Clip.")]
    [SerializeField, Min(0.01f)] private float aerialVfxLifetimeFallback = 0.5f;

    [Header("Ground VFX")]
    [Tooltip("Prefab chỉ được spawn khi High Time chuyển sang biến thể Ground.")]
    [SerializeField] private GameObject groundVfxPrefab;
    [Tooltip("Độ trễ tính từ lúc bắt đầu animation Ground.")]
    [SerializeField, Min(0f)] private float groundVfxDelay;
    [Tooltip("Offset theo world unit từ vị trí nhân vật; X tự đảo theo hướng quay của nhân vật.")]
    [SerializeField] private Vector3 groundVfxOffset;
    [Tooltip("Thời gian tồn tại dự phòng nếu prefab không có Animator Clip.")]
    [SerializeField, Min(0.01f)] private float groundVfxLifetimeFallback = 0.5f;

    [Header("Hitbox")]
    [Tooltip("Hitbox riêng của High Time. Không dùng chung hitbox đánh thường.")]
    [SerializeField] private GameObject hitbox;
    [SerializeField, Min(0f)] private float hitboxStartTime = 0.08f;
    [SerializeField, Min(0f)] private float hitboxActiveDuration = 0.14f;
    [SerializeField, Min(0)] private int damage = 10;
    [SerializeField, Min(0f)] private float poiseDamage = 10f;
    [Tooltip("Thời gian dừng game khi High Time trúng mục tiêu.")]
    [SerializeField, Min(0f)] private float hitStopDuration = 0.03f;
    [SerializeField] private LayerMask targetLayers = ~0;
    [Header("Hit Reaction")]
    [SerializeField] private CrowdControlType hitReactionType = CrowdControlType.Launch;

    private readonly List<Collider2D> hitboxColliders = new List<Collider2D>(4);
    private readonly List<Collider2D> overlapResults = new List<Collider2D>(16);
    private readonly HashSet<int> hitTargetIds = new HashSet<int>();

    private Rigidbody2D body;
    private ActionController actionController;
    private PlayerJump playerJump;
    private PlayerInput playerInput;
    private InputAction highTimeInput;
    private ContactFilter2D targetFilter;
    private PlayableGraph animationGraph;
    private CameraImpulseShake cameraShake;
    private AnimationClipPlayable animationPlayable;
    private bool animationGraphHitStopPaused;
    private double[] animationGraphRootSpeeds;
    private MovePhase phase;
    private bool actionActive;
    private long styleMoveUseId;
    private bool buttonHeld;
    private bool aerialVariant;
    private bool playerLaunched;
    private bool hitboxActive;
    private bool followUpAnimationFinished;
    private float followUpElapsed;
    private float startupMoveElapsed;
    private float startupDirection;
    private float animationElapsed;
    private float activeAnimationDuration;
    private float playerApexY;

    public bool IsActive => actionActive;
    public bool IsAerialVariant => aerialVariant;
    public bool CanBlasterInterruptAerialFall =>
        actionActive && (phase == MovePhase.FollowUp || phase == MovePhase.AirRecovery) &&
        aerialVariant && playerLaunched &&
        body != null && actionController != null &&
        actionController.CurrentActionName == nameof(PlayerHighTime) &&
        !actionController.IsGrounded && body.linearVelocity.y < -0.01f;

    public bool InterruptAerialFallRecoveryForBlaster()
    {
        if (!CanBlasterInterruptAerialFall)
        {
            return false;
        }

        SetHitboxActive(false);
        StopAnimationPlayback();
        actionActive = false;
        phase = MovePhase.Idle;
        buttonHeld = false;
        aerialVariant = false;
        playerLaunched = false;
        hitTargetIds.Clear();
        actionController.ClearAction(nameof(PlayerHighTime));
        return true;
    }

    private void Awake()
    {
        body = GetComponent<Rigidbody2D>();
        cameraShake = GetComponent<CameraImpulseShake>();
        actionController = GetComponent<ActionController>();
        playerJump = GetComponent<PlayerJump>();
        playerInput = GetComponent<PlayerInput>();
        CacheHighTimeInput();

        targetFilter = new ContactFilter2D();
        targetFilter.SetLayerMask(~0);
        targetFilter.useTriggers = true;

        if (hitbox != null)
        {
            hitboxColliders.AddRange(hitbox.GetComponentsInChildren<Collider2D>(true));
            hitbox.SetActive(false);
        }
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
        if (actionActive && actionName != nameof(PlayerHighTime))
        {
            CancelHighTime();
        }
    }

    /// <summary>
    /// Input System Send Messages callback for the dedicated HighTime action (Q).
    /// Releasing Q never skips the startup clip; it only selects the ground follow-up.
    /// </summary>
    public void OnHighTime(InputValue value)
    {
        if (HitReceiver.IsHitStopped(this))
        {
            return;
        }

        if (value.isPressed)
        {
            if (actionActive && phase == MovePhase.Startup)
            {
                // A fresh press during Startup still means the player is holding Q
                // for the Ground/Aerial follow-up choice.
                buttonHeld = true;
                return;
            }

            // Q is shared with High Roller and Roulette Spin while airborne. Do not keep that
            // press buffered for High Time, or it would fire again after landing.
            if (actionController != null && !actionController.IsGrounded)
            {
                actionController.ClearBufferedActionRequest(nameof(PlayerHighTime));
                return;
            }

            // Start the shared sound directly from the press callback, before the
            // action request starts the Startup animation or gets buffered.
            PlayHighTimeSound();
            RequestHighTime();
        }
        else
        {
            buttonHeld = false;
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
            return;
        }

        if (!actionActive)
        {
            return;
        }

        if (actionController.CurrentActionName != nameof(PlayerHighTime))
        {
            CancelHighTime();
            return;
        }

        switch (phase)
        {
            case MovePhase.Startup:
                UpdateButtonHeldFromInput();
                if (IsAnimationFinished())
                {
                    BeginFollowUp(buttonHeld);
                }
                break;

            case MovePhase.FollowUp:
            {
                followUpElapsed += Time.deltaTime;
                UpdateHitboxWindow();

                if (!followUpAnimationFinished && IsAnimationFinished())
                {
                    followUpAnimationFinished = true;
                    StopAnimationPlayback();
                }

                bool hitboxWindowFinished = hitbox == null || hitboxActiveDuration <= 0f ||
                                            followUpElapsed >= hitboxStartTime + hitboxActiveDuration;
                if (followUpAnimationFinished && hitboxWindowFinished)
                {
                    SetHitboxActive(false);
                    if (aerialVariant && playerLaunched)
                    {
                        phase = MovePhase.AirRecovery;
                    }
                    else
                    {
                        FinishHighTime();
                    }
                }
                break;
            }

            case MovePhase.AirRecovery:
                if (actionController.IsGrounded && body.linearVelocity.y <= 0.1f)
                {
                    FinishHighTime();
                }
                break;
        }
    }

    private void FixedUpdate()
    {
        if (HitReceiver.IsHitStopped(this))
        {
            return;
        }

        if (actionActive && phase == MovePhase.Startup)
        {
            MoveDuringStartup();
        }

        ClampPlayerAtApex();

        if (!actionActive && playerLaunched && actionController.IsGrounded && body.linearVelocity.y <= 0.1f)
        {
            playerLaunched = false;
        }

        if (!actionActive || phase != MovePhase.FollowUp || !hitboxActive)
        {
            return;
        }

        ScanHitbox();
    }

    private ActionRequestResult RequestHighTime()
    {
        if (actionController == null)
        {
            return ActionRequestResult.Rejected;
        }

        return actionController.RequestActionWithBuffer(
            nameof(PlayerHighTime),
            actionPriority,
            inputBufferDuration,
            IsHighTimeRequestValid,
            CanStartHighTimeNow,
            TryStartHighTimeImmediately);
    }

    private void PlayHighTimeSound()
    {
        if (!highTimeSoundEvent.IsNull)
        {
            RuntimeManager.PlayOneShot(highTimeSoundEvent, transform.position);
        }
    }

    private bool IsHighTimeRequestValid()
    {
        return isActiveAndEnabled && actionController != null && actionController.IsGrounded;
    }

    private bool CanStartHighTimeNow()
    {
        return IsHighTimeRequestValid() && !actionActive;
    }

    private bool TryStartHighTimeImmediately()
    {
        if (!CanStartHighTimeNow() ||
            !actionController.RequestAction(nameof(PlayerHighTime), actionPriority, lockMovement))
        {
            return false;
        }

        actionActive = true;
        styleMoveUseId = StyleRankSystem.NextMoveUseId();
        phase = MovePhase.Startup;
        buttonHeld = true;
        aerialVariant = false;
        playerLaunched = false;
        playerApexY = body.position.y + playerJump.MaxJumpHeight;
        followUpElapsed = 0f;
        startupMoveElapsed = 0f;
        startupDirection = Mathf.Sign(transform.localScale.x);
        if (Mathf.Approximately(startupDirection, 0f))
        {
            startupDirection = 1f;
        }
        hitTargetIds.Clear();
        SetHitboxActive(false);

        // High Time owns the whole move; stop existing horizontal momentum at startup.
        body.linearVelocity = new Vector2(0f, body.linearVelocity.y);
        PlayAnimation(startupAnimation, startupFallbackDuration);
        return true;
    }

    private void CacheHighTimeInput()
    {
        if (playerInput == null)
        {
            playerInput = GetComponent<PlayerInput>();
        }

        if (playerInput != null && playerInput.actions != null)
        {
            // PlayerInput may create its runtime action copy after this component's Awake.
            highTimeInput = playerInput.actions.FindAction("HighTime", false);
        }
    }

    private void UpdateButtonHeldFromInput()
    {
        CacheHighTimeInput();
        if (highTimeInput != null)
        {
            // Poll the action while Startup is running so tap/hold selection does
            // not depend on PlayerInput sending a canceled callback.
            buttonHeld = highTimeInput.IsPressed();
        }
    }

    private void BeginFollowUp(bool useAerialVariant)
    {
        aerialVariant = useAerialVariant;
        phase = MovePhase.FollowUp;
        followUpElapsed = 0f;
        followUpAnimationFinished = false;

        if (aerialVariant)
        {
            // Holding Q through Startup commits to the aerial version and launches
            // the player even if the hitbox has not overlapped an enemy yet.
            LaunchPlayer();
            ScheduleAerialVfx();
            PlayAnimation(aerialAnimation, aerialFallbackDuration);
        }
        else
        {
            ScheduleGroundVfx();
            PlayAnimation(groundAnimation, groundFallbackDuration);
        }
    }

    private void UpdateHitboxWindow()
    {
        bool shouldBeActive = hitbox != null && hitboxActiveDuration > 0f &&
                              followUpElapsed >= hitboxStartTime &&
                              followUpElapsed < hitboxStartTime + hitboxActiveDuration;
        SetHitboxActive(shouldBeActive);
    }

    private void MoveDuringStartup()
    {
        if (startupMoveDistance <= 0f || startupMoveDuration <= 0f ||
            startupMoveElapsed >= startupMoveDuration)
        {
            return;
        }

        float previousElapsed = startupMoveElapsed;
        startupMoveElapsed = Mathf.Min(
            startupMoveElapsed + Time.fixedDeltaTime,
            startupMoveDuration);

        float elapsedThisStep = startupMoveElapsed - previousElapsed;
        float distanceThisStep = startupMoveDistance * elapsedThisStep / startupMoveDuration;
        body.MovePosition(body.position + Vector2.right * (startupDirection * distanceThisStep));
    }

    private void SetHitboxActive(bool active)
    {
        bool shouldBeActive = active && hitbox != null;
        bool becameActive = shouldBeActive && !hitboxActive;
        hitboxActive = shouldBeActive;

        if (hitbox != null && hitbox.activeSelf != shouldBeActive)
        {
            hitbox.SetActive(shouldBeActive);
        }

        if (becameActive)
        {
            cameraShake?.Play(CameraImpulseShake.ShakeType.HighTime);
        }
    }

    private void ScheduleAerialVfx()
    {
        ScheduleVfx(aerialVfxPrefab, aerialVfxDelay, aerialVfxOffset, aerialVfxLifetimeFallback);
    }

    private void ScheduleGroundVfx()
    {
        ScheduleVfx(groundVfxPrefab, groundVfxDelay, groundVfxOffset, groundVfxLifetimeFallback);
    }

    private void ScheduleVfx(GameObject prefab, float delay, Vector3 configuredOffset, float lifetimeFallback)
    {
        if (prefab == null)
        {
            return;
        }

        float facing = Mathf.Approximately(startupDirection, 0f) ? 1f : startupDirection;
        Vector3 offset = new Vector3(configuredOffset.x * facing, configuredOffset.y, configuredOffset.z);
        Vector3 spawnPosition = transform.position + offset;

        if (delay <= 0f)
        {
            SpawnVfx(prefab, spawnPosition, facing, lifetimeFallback);
            return;
        }

        StartCoroutine(SpawnVfxAfterDelay(prefab, spawnPosition, facing, delay, lifetimeFallback));
    }

    private IEnumerator SpawnVfxAfterDelay(
        GameObject prefabToSpawn,
        Vector3 spawnPosition,
        float facing,
        float delay,
        float lifetimeFallback)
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

        SpawnVfx(prefabToSpawn, spawnPosition, facing, lifetimeFallback);
    }

    private void SpawnVfx(GameObject prefabToSpawn, Vector3 spawnPosition, float facing, float lifetimeFallback)
    {
        if (prefabToSpawn == null)
        {
            return;
        }

        GameObject effect = Instantiate(prefabToSpawn, spawnPosition, Quaternion.identity);

        Vector3 vfxScale = effect.transform.localScale;
        vfxScale.x *= facing;
        effect.transform.localScale = vfxScale;

        Destroy(effect, GetVfxLifetime(effect, lifetimeFallback));
    }

    private float GetVfxLifetime(GameObject effect, float lifetimeFallback)
    {
        Animator[] animators = effect.GetComponentsInChildren<Animator>(true);
        float longestClipLength = 0f;
        for (int i = 0; i < animators.Length; i++)
        {
            RuntimeAnimatorController controller = animators[i].runtimeAnimatorController;
            if (controller == null)
            {
                continue;
            }

            AnimationClip[] clips = controller.animationClips;
            for (int clipIndex = 0; clipIndex < clips.Length; clipIndex++)
            {
                if (clips[clipIndex] != null)
                {
                    longestClipLength = Mathf.Max(longestClipLength, clips[clipIndex].length);
                }
            }
        }

        return longestClipLength > 0f ? longestClipLength : lifetimeFallback;
    }

    private void ScanHitbox()
    {
        if (hitboxColliders.Count == 0)
        {
            return;
        }

        for (int i = 0; i < hitboxColliders.Count; i++)
        {
            Collider2D source = hitboxColliders[i];
            if (source == null || !source.enabled || !source.gameObject.activeInHierarchy)
            {
                continue;
            }

            overlapResults.Clear();
            source.Overlap(targetFilter, overlapResults);

            for (int overlapIndex = 0; overlapIndex < overlapResults.Count; overlapIndex++)
            {
                Collider2D other = overlapResults[overlapIndex];
                if (other == null)
                {
                    continue;
                }

                if (!HitReceiver.TryFindAttackTarget(
                        other,
                        body,
                        targetLayers,
                        out HitReceiver hitReceiver,
                        out Rigidbody2D target,
                        out int targetId) ||
                    !hitTargetIds.Add(targetId))
                {
                    continue;
                }

                RegisterHit(target, hitReceiver, source, other);
            }
        }
    }

    private void RegisterHit(
        Rigidbody2D target,
        HitReceiver hitReceiver,
        Collider2D attackHitbox,
        Collider2D targetCollider)
    {
        Vector2 targetPosition = target != null ? target.position : targetCollider.bounds.center;
        float hitDirection = Mathf.Sign(targetPosition.x - body.position.x);
        float targetCeiling = playerApexY;
        float timeToApex = aerialVariant
            ? playerJump.TimeToJumpApex
            : playerJump.TimeToJumpApexFromGround;
        timeToApex = Mathf.Max(timeToApex, Time.fixedDeltaTime);
        CrowdControl enemyCrowdControl = hitReceiver.GetComponentInParent<CrowdControl>();
        hitReceiver.ReceiveHit(new HitInfo(
            gameObject,
            damage,
            poiseDamage,
            hitDirection,
            new CrowdControlEffect { type = hitReactionType },
            1f,
            hitStopDuration,
            attackHitbox,
            targetCollider.bounds.center,
            styleMoveId: nameof(PlayerHighTime),
            styleMoveUseId: styleMoveUseId),
            () =>
            {
                // Both variants use the same jump-height ceiling. In the Ground version
                // the player stays planted; only the enemy is launched toward this point.
                if (enemyCrowdControl != null)
                {
                    enemyCrowdControl.LaunchToHeight(
                        targetCeiling,
                        timeToApex,
                        playerJump.FallGravityScale);
                }
            });

    }

    private void LaunchPlayer()
    {
        playerLaunched = true;
        float startY = body.position.y;
        playerApexY = startY + playerJump.MaxJumpHeight;
        playerJump.BeginHighTimeJump();
    }

    private void ClampPlayerAtApex()
    {
        if (!actionActive || !playerLaunched || actionController == null ||
            actionController.CurrentActionName != nameof(PlayerHighTime))
        {
            return;
        }

        // PlayerJump owns the shared ease-out profile while the launch is
        // approaching its apex; avoid a second clamp cutting that profile short.
        if (playerJump != null && playerJump.IsApexEaseOutActive)
        {
            return;
        }

        float step = Time.fixedDeltaTime;
        float gravity = Physics2D.gravity.y * body.gravityScale;
        float predictedY = body.position.y + body.linearVelocity.y * step + 0.5f * gravity * step * step;

        if (body.position.y >= playerApexY || (body.linearVelocity.y > 0f && predictedY >= playerApexY))
        {
            body.position = new Vector2(body.position.x, playerApexY);
            if (body.linearVelocity.y > 0f)
            {
                body.linearVelocity = new Vector2(body.linearVelocity.x, 0f);
            }
        }
    }

    private void PlayAnimation(AnimationClip clip, float fallbackDuration)
    {
        StopAnimationPlayback();
        animationElapsed = 0f;
        activeAnimationDuration = clip != null && clip.length > 0f
            ? clip.length
            : Mathf.Max(0.01f, fallbackDuration);

        if (clip == null || characterAnimator == null || !characterAnimator.isActiveAndEnabled)
        {
            return;
        }

        animationGraph = PlayableGraph.Create($"PlayerHighTime_{clip.name}");
        animationGraph.SetTimeUpdateMode(DirectorUpdateMode.GameTime);

        animationPlayable = AnimationClipPlayable.Create(animationGraph, clip);
        animationPlayable.SetApplyFootIK(false);
        animationPlayable.SetApplyPlayableIK(false);

        AnimationPlayableOutput output = AnimationPlayableOutput.Create(
            animationGraph,
            "PlayerHighTime",
            characterAnimator);
        output.SetSourcePlayable(animationPlayable);
        animationGraph.Play();
    }

    private bool IsAnimationFinished()
    {
        animationElapsed += Time.deltaTime;
        return animationElapsed >= activeAnimationDuration;
    }

    private void StopAnimationPlayback()
    {
        if (animationGraph.IsValid())
        {
            animationGraph.Destroy();
        }
    }

    private void FinishHighTime()
    {
        SetHitboxActive(false);
        StopAnimationPlayback();
        actionActive = false;
        phase = MovePhase.Idle;
        buttonHeld = false;
        aerialVariant = false;
        playerLaunched = false;
        hitTargetIds.Clear();

        actionController.ClearAction(nameof(PlayerHighTime));
        PlayIdleAnimation();
    }

    private void CancelHighTime()
    {
        SetHitboxActive(false);
        StopAnimationPlayback();
        actionActive = false;
        phase = MovePhase.Idle;
        buttonHeld = false;
        aerialVariant = false;
        playerLaunched = false;
        hitTargetIds.Clear();
        // The action was preempted; leave ActionController ownership to the new action.
    }

    private void PlayIdleAnimation()
    {
        if (characterAnimator == null || !characterAnimator.isActiveAndEnabled ||
            !characterAnimator.HasState(0, Animator.StringToHash("Base Layer.Idle")))
        {
            return;
        }

        characterAnimator.Play(Animator.StringToHash("Base Layer.Idle"), 0, 0f);
    }

    private void OnDisable()
    {
        if (actionController != null)
        {
            actionController.ActionStarted -= OnActionStarted;
            actionController.ClearBufferedActionRequest(nameof(PlayerHighTime));
        }

        SetHitboxActive(false);
        StopAnimationPlayback();

        if (actionController != null)
        {
            actionController.ClearAction(nameof(PlayerHighTime));
        }

        actionActive = false;
        phase = MovePhase.Idle;
        playerLaunched = false;
        buttonHeld = false;
    }
}

