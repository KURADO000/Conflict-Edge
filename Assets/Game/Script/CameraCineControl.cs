using Unity.Cinemachine;
using UnityEngine;

namespace ConflictEdge.CameraSystem
{
    /// <summary>
    /// Adds turn-specific horizontal follow behavior to a Cinemachine Camera.
    /// Cinemachine remains responsible for the rest of the camera state.
    /// </summary>
    [DefaultExecutionOrder(-100)]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(CinemachineCamera))]
    [RequireComponent(typeof(CinemachinePositionComposer))]
    [AddComponentMenu("Cinemachine/Extensions/Camera Turn Follow")]
    public sealed class CameraCineControl : CinemachineExtension
    {
        [Header("Target")]
        [Tooltip("Để trống để dùng Tracking Target của Cinemachine Camera.")]
        [SerializeField] private Transform target;

        [Header("Horizontal Framing")]
        [Tooltip("Player ở phía trước màn hình theo hướng nhìn. 0.6 nghĩa là 40% khi nhìn phải và 60% khi nhìn trái.")]
        [Range(0.5f, 0.9f)]
        [SerializeField] private float forwardScreenPercent = 0.6f;

        [Header("Turn Follow")]
        [Tooltip("Quãng đường Player đi theo hướng mới trước khi camera bắt đầu dịch X.")]
        [Min(0f)]
        [SerializeField] private float turnDelayDistance = 1f;

        [Tooltip("Quãng đường để camera chuyển dần tới vị trí X mới sau khi hết Turn Delay.")]
        [Min(0f)]
        [SerializeField] private float recenterDistance = 10f;

        [Tooltip("Giảm Turn Delay và Recenter Distance nếu Player đã gần vị trí màn hình đích.")]
        [SerializeField] private bool scaleTurnDistancesByScreenCorrection = true;

        [Tooltip("Tắt dead zone ngang của Position Composer để giữ đúng vị trí X trái/phải. Dead zone dọc không đổi.")]
        [SerializeField] private bool disableHorizontalDeadZone = true;

        private CinemachinePositionComposer positionComposer;
        private bool initialized;
        private bool turnBlendActive;
        private int currentFacing = 1;
        private float turnStartPlayerX;
        private float turnStartCameraX;
        private float turnDelayForCurrentTurn;
        private float recenterDistanceForCurrentTurn;
        private float lastControlledCameraX;

        protected override void Awake()
        {
            base.Awake();

            positionComposer = GetComponent<CinemachinePositionComposer>();

            if (target == null && ComponentOwner != null)
            {
                target = ComponentOwner.Follow;
            }

            if (target == null)
            {
                PlayerMovement playerMovement = FindFirstObjectByType<PlayerMovement>();
                if (playerMovement != null)
                {
                    target = playerMovement.transform;
                }
            }

            if (target == null || positionComposer == null)
            {
                Debug.LogError("Camera cần Tracking Target và Cinemachine Position Composer.", this);
                enabled = false;
                return;
            }

            currentFacing = GetFacingDirection();
            ApplyFacingComposition(currentFacing);
        }

        private void OnValidate()
        {
            forwardScreenPercent = Mathf.Clamp(forwardScreenPercent, 0.5f, 0.9f);
            turnDelayDistance = Mathf.Max(0f, turnDelayDistance);
            recenterDistance = Mathf.Max(0f, recenterDistance);
        }

        protected override void PostPipelineStageCallback(
            CinemachineVirtualCameraBase vcam,
            CinemachineCore.Stage stage,
            ref CameraState state,
            float deltaTime)
        {
            if (stage != CinemachineCore.Stage.Body || target == null || positionComposer == null)
            {
                return;
            }

            int facing = GetFacingDirection();
            float composerCameraX = state.RawPosition.x;

            if (deltaTime < 0f || !initialized)
            {
                currentFacing = facing;
                turnBlendActive = false;
                ApplyFacingComposition(facing);
                lastControlledCameraX = composerCameraX;
                initialized = true;
                return;
            }

            bool beganTurnThisFrame = false;
            if (facing != currentFacing)
            {
                BeginTurn(facing, state);
                beganTurnThisFrame = true;
            }

            float controlledCameraX = composerCameraX;
            if (turnBlendActive)
            {
                if (beganTurnThisFrame)
                {
                    controlledCameraX = turnStartCameraX;
                }
                else
                {
                    float distanceMovedInNewDirection =
                        (target.position.x - turnStartPlayerX) * currentFacing;

                    if (distanceMovedInNewDirection < turnDelayForCurrentTurn)
                    {
                        controlledCameraX = turnStartCameraX;
                    }
                    else
                    {
                        float distanceAfterDelay = distanceMovedInNewDirection - turnDelayForCurrentTurn;
                        float progress = recenterDistanceForCurrentTurn > 0.0001f
                            ? Mathf.Clamp01(distanceAfterDelay / recenterDistanceForCurrentTurn)
                            : 1f;
                        float blend = Mathf.SmoothStep(0f, 1f, progress);
                        controlledCameraX = Mathf.Lerp(turnStartCameraX, composerCameraX, blend);

                        if (progress >= 1f)
                        {
                            turnBlendActive = false;
                        }
                    }
                }

                // Preserve all Cinemachine corrections and modify only the world X position.
                state.PositionCorrection += Vector3.right * (controlledCameraX - state.RawPosition.x);
            }

            lastControlledCameraX = controlledCameraX;
        }

        private void BeginTurn(int newFacing, CameraState state)
        {
            currentFacing = newFacing;
            turnStartPlayerX = target.position.x;
            turnStartCameraX = lastControlledCameraX;

            float delayScale = scaleTurnDistancesByScreenCorrection
                ? GetScreenCorrectionScale(newFacing, state)
                : 1f;

            turnDelayForCurrentTurn = turnDelayDistance * delayScale;
            recenterDistanceForCurrentTurn = recenterDistance * delayScale;
            turnBlendActive = turnDelayForCurrentTurn > 0.0001f ||
                              recenterDistanceForCurrentTurn > 0.0001f;

            ApplyFacingComposition(newFacing);
        }

        private float GetScreenCorrectionScale(int facing, CameraState state)
        {
            float viewWidth = GetViewWidth(state);
            float fullTurnScreenShift = Mathf.Abs(2f * forwardScreenPercent - 1f);
            if (viewWidth <= 0.0001f || fullTurnScreenShift <= 0.0001f)
            {
                return 0f;
            }

            float playerScreenX = 0.5f +
                                  (target.position.x - turnStartCameraX) / viewWidth;
            float desiredScreenX = facing > 0
                ? 1f - forwardScreenPercent
                : forwardScreenPercent;
            float correctionNeeded = Mathf.Abs(playerScreenX - desiredScreenX);

            return Mathf.Clamp01(correctionNeeded / fullTurnScreenShift);
        }

        private float GetViewWidth(CameraState state)
        {
            if (state.Lens.Orthographic)
            {
                return state.Lens.OrthographicSize * 2f * state.Lens.Aspect;
            }

            Vector3 cameraForward = state.GetCorrectedOrientation() * Vector3.forward;
            float depth = Vector3.Dot(target.position - state.RawPosition, cameraForward);
            float halfHeight = Mathf.Max(0f, depth) *
                               Mathf.Tan(state.Lens.FieldOfView * 0.5f * Mathf.Deg2Rad);
            return halfHeight * 2f * state.Lens.Aspect;
        }

        private void ApplyFacingComposition(int facing)
        {
            ScreenComposerSettings composition = positionComposer.Composition;
            composition.ScreenPosition.x = facing > 0
                ? 0.5f - forwardScreenPercent
                : forwardScreenPercent - 0.5f;

            if (disableHorizontalDeadZone)
            {
                composition.DeadZone.Size.x = 0f;
            }

            positionComposer.Composition = composition;
        }

        private int GetFacingDirection()
        {
            return target.localScale.x < 0f ? -1 : 1;
        }
    }
}
