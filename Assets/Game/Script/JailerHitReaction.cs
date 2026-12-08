using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using UnityEngine.Serialization;
using FMODUnity;
#if UNITY_EDITOR
using UnityEditor;
#endif

/// <summary>Jailer's shared hit feedback plus its crowd-control and Blaster reactions.</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(HitReceiver))]
public sealed class JailerHitReaction : HitReactionBase
{
    private const int LegacyJuggleReactionValue = 3;

    [Header("Animator")]
    [Tooltip("Animator receiving reactions. If empty, searches this object and its children.")]
    [SerializeField] private Animator characterAnimator;

    [Header("Crowd Control Reactions")]
    [Tooltip("Number of projectile hits needed before playing Light Reaction.")]
    [SerializeField, Min(1)] private int projectileHitsPerLightReaction = 1;
    [SerializeField] private AnimationClip lightReaction;
    [SerializeField] private AnimationClip knockbackReaction;
    [SerializeField] private AnimationClip launchReaction;
    [FormerlySerializedAs("juggleReaction")]
    [Tooltip("Light-Air animation used for Light hits while airborne.")]
    [SerializeField] private AnimationClip lightAirReaction;
    [SerializeField] private AnimationClip dunkReaction;
    [SerializeField] private AnimationClip grabReaction;

    [Header("Blaster Hit Feedback")]
    [Tooltip("Dedicated VFX for PlayerBlaster hits; the normal On Hit prefab is not used.")]
    [SerializeField] private GameObject blasterOnHitVfxPrefab;
    [Tooltip("FMOD event played when the Jailer is hit by PlayerBlaster.")]
    [SerializeField] private EventReference blasterHitSoundEvent;

    private ActionController actionController;
    private CrowdControl crowdControl;
    private PlayableGraph animationGraph;
    private AnimationClipPlayable animationPlayable;
    private readonly ContactPoint2D[] groundContactBuffer = new ContactPoint2D[16];
    private float reactionElapsed;
    private float reactionDuration;
    private bool holdFinalPoseUntilGrounded;
    private bool holdFinalPoseUntilCrowdControlEnds;
    private bool isHoldingFinalPose;
    private bool animationGraphHitStopPaused;
    private double[] animationGraphRootSpeeds;
    private int projectileHitCount;

    public bool IsReactionActive => animationGraph.IsValid();

    protected override void Awake()
    {
        base.Awake();
        actionController = GetComponent<ActionController>();
        crowdControl = GetComponent<CrowdControl>();
        if (characterAnimator == null)
        {
            characterAnimator = GetComponentInChildren<Animator>(true);
        }
    }

    protected override void OnEnable()
    {
        base.OnEnable();
#if UNITY_EDITOR
        EditorApplication.playModeStateChanged += HandlePlayModeStateChanged;
#endif
    }

    protected override void HandleHitReceived(HitInfo hitInfo)
    {
        bool isBlasterHit = hitInfo.IsBlasterHit;
        bool isProjectileHit = hitInfo.IsProjectileHit || isBlasterHit;

        if (isBlasterHit)
        {
            if (!hitInfo.SuppressHitSound || !hitInfo.SuppressOnHitVfx)
            {
                StartWhiteFlash();
            }

            if (!hitInfo.SuppressHitSound)
            {
                PlayBlasterHitSound();
            }

            if (!hitInfo.SuppressOnHitVfx)
            {
                SpawnBlasterOnHitVfx(hitInfo);
            }
        }

        if (hitInfo.SuppressReactionAnimation)
        {
            if (!isProjectileHit)
            {
                projectileHitCount = 0;
            }

            if (!isBlasterHit)
            {
                StartWhiteFlash();
                if (!hitInfo.SuppressHitSound)
                {
                    PlayHitSound();
                }

                if (!hitInfo.SuppressOnHitVfx)
                {
                    SpawnOnHitVfx(
                        hitInfo.AttackHitbox,
                        hitInfo.HasTargetCenter ? hitInfo.TargetCenter : (Vector2?)null);
                }
            }

            return;
        }

        if (isProjectileHit && !hitInfo.TargetWasGroundedAtHit)
        {
            projectileHitCount = 0;
            if (isBlasterHit)
            {
                PlayReaction(lightAirReaction != null ? lightAirReaction : lightReaction);
            }
            else
            {
                StartWhiteFlash();
                PlayReaction(
                    CrowdControlType.Light,
                    lightAirReaction,
                    !hitInfo.SuppressHitSound,
                    hitInfo.AttackHitbox,
                    hitInfo.HasTargetCenter ? hitInfo.TargetCenter : (Vector2?)null,
                    !hitInfo.SuppressOnHitVfx);
            }

            return;
        }

        if (isProjectileHit)
        {
            projectileHitCount++;
            if (projectileHitCount < Mathf.Max(1, projectileHitsPerLightReaction))
            {
                return;
            }

            projectileHitCount = 0;
        }
        else
        {
            projectileHitCount = 0;
        }

        if (isBlasterHit)
        {
            PlayReaction(lightReaction);
            return;
        }

        StartWhiteFlash();

        CrowdControlEffect effect = hitInfo.CrowdControl;
        CrowdControlType reactionType = effect != null ? effect.type : CrowdControlType.Light;
        AnimationClip reactionOverride = hitInfo.ReactionAnimationOverride;
        if (reactionOverride == null && reactionType == CrowdControlType.Grab && effect != null)
        {
            reactionOverride = effect.grabTargetAnimation;
        }

        PlayReaction(
            reactionType,
            reactionOverride,
            !hitInfo.SuppressHitSound,
            hitInfo.AttackHitbox,
            hitInfo.HasTargetCenter ? hitInfo.TargetCenter : (Vector2?)null,
            !hitInfo.SuppressOnHitVfx,
            hitInfo.HoldReactionUntilCrowdControlEnds);
    }

    private void SpawnBlasterOnHitVfx(HitInfo hitInfo)
    {
        if (blasterOnHitVfxPrefab == null)
        {
            return;
        }

        Vector2 center = hitInfo.HasTargetCenter ? hitInfo.TargetCenter : GetCharacterCenter(null);
        GameObject vfx = Instantiate(
            blasterOnHitVfxPrefab,
            new Vector3(center.x, center.y, transform.position.z),
            Quaternion.identity);
        if (vfx.GetComponentInChildren<DestroyVfxAfterAnimation>(true) == null)
        {
            vfx.AddComponent<DestroyVfxAfterAnimation>();
        }
    }

    protected override void Update()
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

        base.Update();

        if (!animationGraph.IsValid())
        {
            return;
        }

        if (!isHoldingFinalPose)
        {
            if (!IsGrounded())
            {
                holdFinalPoseUntilGrounded = true;
            }

            reactionElapsed += Time.deltaTime;
            if (reactionElapsed < reactionDuration)
            {
                return;
            }

            bool crowdControlActive = holdFinalPoseUntilCrowdControlEnds &&
                crowdControl != null && crowdControl.IsCrowdControlActive;
            if (!crowdControlActive && (!holdFinalPoseUntilGrounded || IsGrounded()))
            {
                StopReaction();
                return;
            }

            animationPlayable.SetTime(Mathf.Max(0f, reactionDuration - 0.0001f));
            animationPlayable.SetSpeed(0d);
            isHoldingFinalPose = true;
        }

        if (isHoldingFinalPose)
        {
            bool crowdControlActive = holdFinalPoseUntilCrowdControlEnds &&
                crowdControl != null && crowdControl.IsCrowdControlActive;
            bool stillAirborne = holdFinalPoseUntilGrounded && !IsGrounded();
            if (!crowdControlActive && !stillAirborne)
            {
                StopReaction();
            }
        }
    }

    public void PlayReaction(
        CrowdControlType reactionType,
        AnimationClip reactionOverride = null,
        bool playHitSound = true,
        Collider2D attackHitbox = null,
        Vector2? targetCenter = null,
        bool spawnOnHitVfx = true,
        bool holdUntilCrowdControlEnds = false)
    {
        if (playHitSound)
        {
            PlayHitSound();
        }

        if (spawnOnHitVfx)
        {
            SpawnOnHitVfx(attackHitbox, targetCenter);
        }

        if ((int)reactionType == LegacyJuggleReactionValue)
        {
            reactionType = CrowdControlType.Light;
        }

        AnimationClip reaction = reactionOverride;
        if (reaction == null && reactionType == CrowdControlType.Light && !IsGrounded())
        {
            reaction = lightAirReaction;
        }

        PlayReaction(
            reaction != null ? reaction : GetReaction(reactionType),
            holdUntilCrowdControlEnds);
    }

    private void PlayBlasterHitSound()
    {
        if (!blasterHitSoundEvent.IsNull)
        {
            RuntimeManager.PlayOneShot(blasterHitSoundEvent, transform.position);
        }
    }

    private AnimationClip GetReaction(CrowdControlType reactionType)
    {
        switch (reactionType)
        {
            case CrowdControlType.Knockback:
                return knockbackReaction;
            case CrowdControlType.Launch:
                return launchReaction;
            case CrowdControlType.Dunk:
                return dunkReaction;
            case CrowdControlType.Grab:
                return grabReaction;
            case CrowdControlType.Light:
            default:
                return lightReaction;
        }
    }

    private void PlayReaction(AnimationClip clip, bool holdUntilCrowdControlEnds = false)
    {
        StopReaction();
        if (clip == null || characterAnimator == null || !characterAnimator.isActiveAndEnabled)
        {
            return;
        }

        animationGraph = PlayableGraph.Create($"JailerHitReaction_{clip.name}");
        animationGraph.SetTimeUpdateMode(DirectorUpdateMode.GameTime);
        reactionElapsed = 0f;
        reactionDuration = Mathf.Max(0.01f, clip.length);
        holdFinalPoseUntilGrounded = false;
        holdFinalPoseUntilCrowdControlEnds = holdUntilCrowdControlEnds;

        animationPlayable = AnimationClipPlayable.Create(animationGraph, clip);
        animationPlayable.SetApplyFootIK(false);
        animationPlayable.SetApplyPlayableIK(false);

        AnimationPlayableOutput output = AnimationPlayableOutput.Create(
            animationGraph,
            "JailerHitReaction",
            characterAnimator);
        output.SetSourcePlayable(animationPlayable);
        animationGraph.Play();
    }

    private bool IsGrounded()
    {
        if (crowdControl != null &&
            (crowdControl.IsBeingLaunched || crowdControl.IsUnderGrabControl))
        {
            return false;
        }

        if (body != null && body.linearVelocity.y > 0.1f)
        {
            return false;
        }

        if (actionController != null && actionController.IsGrounded)
        {
            return true;
        }

        if (crowdControl != null && crowdControl.HasGroundSupport)
        {
            return true;
        }

        if (body == null)
        {
            return false;
        }

        int contactCount = body.GetContacts(groundContactBuffer);
        for (int i = 0; i < contactCount; i++)
        {
            if (groundContactBuffer[i].normal.y > 0.5f)
            {
                return true;
            }
        }

        return false;
    }

    private void StopReaction()
    {
        if (animationGraph.IsValid())
        {
            animationGraph.Destroy();
        }

        animationGraph = default;
        animationPlayable = default;
        reactionElapsed = 0f;
        reactionDuration = 0f;
        holdFinalPoseUntilGrounded = false;
        holdFinalPoseUntilCrowdControlEnds = false;
        isHoldingFinalPose = false;
    }

    protected override void OnDisable()
    {
#if UNITY_EDITOR
        EditorApplication.playModeStateChanged -= HandlePlayModeStateChanged;
#endif
        base.OnDisable();
        StopReaction();
    }

#if UNITY_EDITOR
    private void HandlePlayModeStateChanged(PlayModeStateChange state)
    {
        if (state == PlayModeStateChange.ExitingPlayMode)
        {
            StopReaction();
        }
    }
#endif
}
