using UnityEngine;

/// <summary>
/// Data describing one confirmed contact from an attack hitbox.
/// A hit may carry damage, crowd control, both, or neither.
/// </summary>
public sealed class HitInfo
{
    public GameObject Attacker { get; }
    public int Damage { get; }
    public float PoiseDamage { get; }
    public float Direction { get; }
    public CrowdControlEffect CrowdControl { get; }
    public float CrowdControlMultiplier { get; }
    public float HitStopDuration { get; }
    public Collider2D AttackHitbox { get; }
    public Vector2 TargetCenter { get; }
    public bool HasTargetCenter { get; }
    public bool IsProjectileHit { get; }
    public bool IsLightAttack { get; }
    public bool IsBlasterHit { get; }
    public bool IsObstacleHit { get; }
    public string StyleMoveId { get; }
    public long StyleMoveUseId { get; }
    public bool RegisterStyleMoveOnHit { get; }
    public int StyleDebuffLevelAtHit { get; private set; }
    public bool HasStyleDebuffLevelAtHit { get; private set; }
    public int StyleTargetId { get; private set; }
    public float StyleTargetMultiplier { get; private set; } = 1f;
    public bool HasStyleTargetMultiplier { get; private set; }
    public bool SuppressHitSound { get; }
    public bool SuppressOnHitVfx { get; }
    public bool SuppressReactionAnimation { get; }
    public AnimationClip ReactionAnimationOverride { get; }
    public bool TreatTargetAsAirborne { get; }
    public bool HoldReactionUntilCrowdControlEnds { get; }
    public bool TargetWasGroundedAtHit { get; private set; }

    public HitInfo(
        GameObject attacker,
        int damage,
        float poiseDamage,
        float direction,
        CrowdControlEffect crowdControl = null,
        float crowdControlMultiplier = 1f,
        float hitStopDuration = 0f,
        Collider2D attackHitbox = null,
        Vector2? targetCenter = null,
        bool isProjectileHit = false,
        bool isLightAttack = false,
        bool isBlasterHit = false,
        bool suppressHitSound = false,
        bool suppressOnHitVfx = false,
        bool suppressReactionAnimation = false,
        AnimationClip reactionAnimationOverride = null,
        bool treatTargetAsAirborne = false,
        bool holdReactionUntilCrowdControlEnds = false,
        bool isObstacleHit = false,
        string styleMoveId = null,
        long styleMoveUseId = 0,
        bool registerStyleMoveOnHit = true)
    {
        Attacker = attacker;
        Damage = Mathf.Max(0, damage);
        PoiseDamage = Mathf.Max(0f, poiseDamage);
        Direction = Mathf.Approximately(direction, 0f) ? 1f : Mathf.Sign(direction);
        CrowdControl = crowdControl;
        CrowdControlMultiplier = Mathf.Max(0f, crowdControlMultiplier);
        HitStopDuration = Mathf.Max(0f, hitStopDuration);
        AttackHitbox = attackHitbox;
        TargetCenter = targetCenter.GetValueOrDefault();
        HasTargetCenter = targetCenter.HasValue;
        IsProjectileHit = isProjectileHit;
        IsLightAttack = isLightAttack;
        IsBlasterHit = isBlasterHit;
        IsObstacleHit = isObstacleHit;
        StyleMoveId = styleMoveId;
        StyleMoveUseId = styleMoveUseId;
        RegisterStyleMoveOnHit = registerStyleMoveOnHit;
        SuppressHitSound = suppressHitSound;
        SuppressOnHitVfx = suppressOnHitVfx;
        SuppressReactionAnimation = suppressReactionAnimation;
        ReactionAnimationOverride = reactionAnimationOverride;
        TreatTargetAsAirborne = treatTargetAsAirborne;
        HoldReactionUntilCrowdControlEnds = holdReactionUntilCrowdControlEnds;
    }

    internal void CaptureTargetGroundedState(bool isGrounded)
    {
        TargetWasGroundedAtHit = isGrounded;
    }

    internal void CaptureStyleDebuffLevel(int level)
    {
        StyleDebuffLevelAtHit = Mathf.Clamp(level, 0, 2);
        HasStyleDebuffLevelAtHit = true;
    }

    internal void CaptureStyleTargetMultiplier(int targetId, float multiplier)
    {
        StyleTargetId = targetId;
        StyleTargetMultiplier = Mathf.Clamp01(multiplier);
        HasStyleTargetMultiplier = true;
    }
}

