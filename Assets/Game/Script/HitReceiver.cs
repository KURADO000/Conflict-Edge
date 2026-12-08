using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Playables;

/// <summary>
/// Receives confirmed hits and locally freezes the attacker and receiver during hit stop.
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(32000)]
public sealed class HitReceiver : MonoBehaviour
{
    private sealed class HitStopState
    {
        public Transform Root;
        public int RootInstanceId;
        public double EndTime;
        public float GameTimeAtFreezeStart;
        public Rigidbody2D[] Bodies;
        public bool[] WasSimulated;
        public RigidbodyConstraints2D[] BodyConstraints;
        public Vector2[] LinearVelocities;
        public float[] AngularVelocities;
        public Animator[] Animators;
        public float[] AnimatorSpeeds;
    }

    private static readonly Dictionary<int, HitStopState> ActiveHitStops =
        new Dictionary<int, HitStopState>();
    private static readonly Dictionary<int, float> PausedGameTimeByRootId =
        new Dictionary<int, float>();
    private static readonly Dictionary<int, Transform> LocalClockRoots =
        new Dictionary<int, Transform>();
    private static readonly List<int> ExpiredHitStopIds = new List<int>();

    private PlayerDash playerDash;
    private PlayerHitReaction playerHitReaction;
    private Health health;

    public event Action<HitInfo> HitReceived;

    private void Awake()
    {
        playerDash = GetComponentInParent<PlayerDash>();
        playerHitReaction = GetComponentInParent<PlayerHitReaction>();
        health = GetComponent<Health>();
    }

    public bool ReceiveHit(HitInfo hitInfo, Action afterHitReceived = null)
    {
        if (hitInfo == null || !isActiveAndEnabled)
        {
            return false;
        }

        EnemyDeath enemyDeath = GetComponentInParent<EnemyDeath>();
        bool scoreOnlyDuringDeathRecovery = health != null && health.IsDead &&
                                            enemyDeath != null &&
                                            !enemyDeath.IsDeathAnimationPlaying;

        // Keep score-only contacts during a death recovery. Once the death
        // animation begins, EnemyDeath disables this receiver altogether.
        if (health != null && health.IsDead && !scoreOnlyDuringDeathRecovery)
        {
            return false;
        }

        if (playerDash == null)
        {
            playerDash = GetComponentInParent<PlayerDash>();
        }

        if (playerDash != null && playerDash.isActiveAndEnabled && playerDash.IsInvincible)
        {
            return false;
        }

        if (playerHitReaction == null)
        {
            playerHitReaction = GetComponentInParent<PlayerHitReaction>();
        }

        // Player invulnerability is global: obstacle and enemy hits are rejected here.
        if (playerHitReaction != null && playerHitReaction.IsInvulnerable)
        {
            return false;
        }

        HitStopState activeTargetStop = FindActiveHitStop(transform);
        if (activeTargetStop != null)
        {
            RestoreUnitMotion(activeTargetStop);
        }

        hitInfo.CaptureTargetGroundedState(
            !hitInfo.TreatTargetAsAirborne && IsTargetGrounded());

        StyleRankSystem styleRankSystem = StyleRankSystem.Instance;
        if (!string.IsNullOrWhiteSpace(hitInfo.StyleMoveId) && enemyDeath != null)
        {
            if (styleRankSystem != null)
            {
                int level = hitInfo.RegisterStyleMoveOnHit
                    ? styleRankSystem.RegisterMoveUse(hitInfo.StyleMoveId, hitInfo.StyleMoveUseId)
                    : styleRankSystem.GetMoveDebuffLevel(hitInfo.StyleMoveId);
                hitInfo.CaptureStyleDebuffLevel(level);
                float targetMultiplier = styleRankSystem.RegisterMoveTarget(
                    hitInfo.StyleMoveUseId,
                    enemyDeath.GetInstanceID());
                hitInfo.CaptureStyleTargetMultiplier(enemyDeath.GetInstanceID(), targetMultiplier);
            }
        }

        if (scoreOnlyDuringDeathRecovery)
        {
            styleRankSystem?.AwardEnemyDamage(hitInfo, hitInfo.Damage);
            return true;
        }

        HitReceived?.Invoke(hitInfo);

        // A lethal hit can disable this receiver from inside one of the hit
        // callbacks. Do not start hit stop after EnemyDeath has taken ownership
        // of the character's animation and physics.
        if (!isActiveAndEnabled)
        {
            return true;
        }

        afterHitReceived?.Invoke();

        if (!isActiveAndEnabled)
        {
            return true;
        }

        if (activeTargetStop != null)
        {
            FreezeUnitMotion(activeTargetStop);
        }

        BeginHitStop(hitInfo);
        return true;
    }

    private bool IsTargetGrounded()
    {
        JailerAI jailerAI = GetComponent<JailerAI>();
        if (jailerAI != null)
        {
            return jailerAI.IsGroundedNow;
        }

        ActionController actionController = GetComponent<ActionController>();
        return actionController != null && actionController.IsGrounded;
    }

    private void LateUpdate()
    {
        if (ActiveHitStops.Count == 0)
        {
            return;
        }

        double now = Time.realtimeSinceStartupAsDouble;
        ExpiredHitStopIds.Clear();
        foreach (KeyValuePair<int, HitStopState> pair in ActiveHitStops)
        {
            if (pair.Value.Root == null || now >= pair.Value.EndTime)
            {
                ExpiredHitStopIds.Add(pair.Key);
            }
        }

        for (int i = 0; i < ExpiredHitStopIds.Count; i++)
        {
            int instanceId = ExpiredHitStopIds[i];
            if (ActiveHitStops.TryGetValue(instanceId, out HitStopState state))
            {
                RestoreUnit(state);
                ActiveHitStops.Remove(instanceId);
                if (state.Root == null)
                {
                    PausedGameTimeByRootId.Remove(instanceId);
                }
            }
        }

        ExpiredHitStopIds.Clear();
        foreach (KeyValuePair<int, Transform> pair in LocalClockRoots)
        {
            if (pair.Value == null)
            {
                ExpiredHitStopIds.Add(pair.Key);
            }
        }

        for (int i = 0; i < ExpiredHitStopIds.Count; i++)
        {
            PausedGameTimeByRootId.Remove(ExpiredHitStopIds[i]);
            LocalClockRoots.Remove(ExpiredHitStopIds[i]);
        }
    }

    private void BeginHitStop(HitInfo hitInfo)
    {
        if (hitInfo == null)
        {
            return;
        }

        BeginHitStop(hitInfo.Attacker, hitInfo.HitStopDuration);
    }

    /// <summary>Freezes this receiver and the attacking unit without dispatching a second hit event.</summary>
    public void ApplyHitStop(GameObject attacker, float duration)
    {
        if (!isActiveAndEnabled)
        {
            return;
        }

        BeginHitStop(attacker, duration);
    }

    private void BeginHitStop(GameObject attacker, float duration)
    {
        if (duration <= 0f)
        {
            return;
        }

        double endTime = Time.realtimeSinceStartupAsDouble + duration;
        FreezeUnit(FindUnitRoot(attacker), endTime);
        FreezeUnit(transform, endTime);
    }

    private static Transform FindUnitRoot(GameObject participant)
    {
        if (participant == null)
        {
            return null;
        }

        HitReceiver receiver = participant.GetComponent<HitReceiver>();
        if (receiver != null)
        {
            return receiver.transform;
        }

        Rigidbody2D body = participant.GetComponent<Rigidbody2D>();
        return body != null ? body.transform : participant.transform;
    }

    private static void FreezeUnit(Transform root, double endTime)
    {
        if (root == null)
        {
            return;
        }

        int instanceId = root.gameObject.GetInstanceID();
        if (ActiveHitStops.TryGetValue(instanceId, out HitStopState activeState))
        {
            activeState.EndTime = System.Math.Max(activeState.EndTime, endTime);
            return;
        }

        Rigidbody2D[] bodies = root.GetComponentsInChildren<Rigidbody2D>(true);
        bool[] wasSimulated = new bool[bodies.Length];
        RigidbodyConstraints2D[] bodyConstraints = new RigidbodyConstraints2D[bodies.Length];
        Vector2[] linearVelocities = new Vector2[bodies.Length];
        float[] angularVelocities = new float[bodies.Length];
        for (int i = 0; i < bodies.Length; i++)
        {
            if (bodies[i] == null)
            {
                continue;
            }

            wasSimulated[i] = bodies[i].simulated;
            bodyConstraints[i] = bodies[i].constraints;
            linearVelocities[i] = bodies[i].linearVelocity;
            angularVelocities[i] = bodies[i].angularVelocity;
        }

        Animator[] animators = root.GetComponentsInChildren<Animator>(true);
        float[] animatorSpeeds = new float[animators.Length];
        for (int i = 0; i < animators.Length; i++)
        {
            if (animators[i] == null)
            {
                continue;
            }

            animatorSpeeds[i] = animators[i].speed;
            animators[i].speed = 0f;
        }

        ActiveHitStops.Add(instanceId, new HitStopState
        {
            Root = root,
            RootInstanceId = instanceId,
            EndTime = endTime,
            GameTimeAtFreezeStart = Time.time,
            Bodies = bodies,
            WasSimulated = wasSimulated,
            BodyConstraints = bodyConstraints,
            LinearVelocities = linearVelocities,
            AngularVelocities = angularVelocities,
            Animators = animators,
            AnimatorSpeeds = animatorSpeeds
        });

        FreezeUnitMotion(ActiveHitStops[instanceId]);
    }

    private static void RestoreUnit(HitStopState state)
    {
        if (state == null)
        {
            return;
        }

        if (state.Root != null)
        {
            PausedGameTimeByRootId.TryGetValue(state.RootInstanceId, out float pausedGameTime);
            PausedGameTimeByRootId[state.RootInstanceId] =
                pausedGameTime + Mathf.Max(0f, Time.time - state.GameTimeAtFreezeStart);
            LocalClockRoots[state.RootInstanceId] = state.Root;
        }

        RestoreUnitMotion(state);

        for (int i = 0; i < state.Animators.Length; i++)
        {
            if (state.Animators[i] != null)
            {
                state.Animators[i].speed = state.AnimatorSpeeds[i];
            }
        }
    }

    private static void RestoreUnitMotion(HitStopState state)
    {
        for (int i = 0; i < state.Bodies.Length; i++)
        {
            Rigidbody2D body = state.Bodies[i];
            if (body == null || !state.WasSimulated[i])
            {
                continue;
            }

            body.constraints = state.BodyConstraints[i];
            body.linearVelocity = state.LinearVelocities[i];
            body.angularVelocity = state.AngularVelocities[i];
        }
    }

    private static void FreezeUnitMotion(HitStopState state)
    {
        for (int i = 0; i < state.Bodies.Length; i++)
        {
            Rigidbody2D body = state.Bodies[i];
            if (body == null || !state.WasSimulated[i])
            {
                continue;
            }

            state.BodyConstraints[i] = body.constraints;
            state.LinearVelocities[i] = body.linearVelocity;
            state.AngularVelocities[i] = body.angularVelocity;
            body.constraints = RigidbodyConstraints2D.FreezeAll;
        }
    }

    private static HitStopState FindActiveHitStop(Transform participant)
    {
        Transform current = participant;
        while (current != null)
        {
            if (ActiveHitStops.TryGetValue(current.gameObject.GetInstanceID(), out HitStopState state))
            {
                return state;
            }

            current = current.parent;
        }

        return null;
    }

    public static bool IsHitStopped(Component component)
    {
        if (component == null)
        {
            return false;
        }

        Transform current = component.transform;
        while (current != null)
        {
            if (ActiveHitStops.ContainsKey(current.gameObject.GetInstanceID()))
            {
                return true;
            }

            current = current.parent;
        }

        return false;
    }

    /// <summary>Returns a gameplay clock that pauses with this component's hit-stop unit.</summary>
    public static float GetLocalTime(Component component)
    {
        if (component == null)
        {
            return Time.time;
        }

        Transform current = component.transform;
        while (current != null)
        {
            int instanceId = current.gameObject.GetInstanceID();
            PausedGameTimeByRootId.TryGetValue(instanceId, out float pausedGameTime);
            if (ActiveHitStops.TryGetValue(instanceId, out HitStopState activeState))
            {
                pausedGameTime += Mathf.Max(0f, Time.time - activeState.GameTimeAtFreezeStart);
                return Time.time - pausedGameTime;
            }

            if (pausedGameTime > 0f)
            {
                return Time.time - pausedGameTime;
            }

            current = current.parent;
        }

        return Time.time;
    }

    public static void UpdatePlayableGraphHitStop(
        Component owner,
        PlayableGraph graph,
        ref bool isPaused,
        ref double[] rootSpeeds)
    {
        if (!graph.IsValid())
        {
            return;
        }

        bool shouldPause = IsHitStopped(owner);
        if (shouldPause == isPaused)
        {
            if (shouldPause)
            {
                int rootCountWhilePaused = graph.GetRootPlayableCount();
                if (rootSpeeds == null || rootSpeeds.Length < rootCountWhilePaused)
                {
                    Array.Resize(ref rootSpeeds, rootCountWhilePaused);
                }

                for (int i = 0; i < rootCountWhilePaused; i++)
                {
                    Playable root = graph.GetRootPlayable(i);
                    if (root.IsValid() && !Mathf.Approximately((float)root.GetSpeed(), 0f))
                    {
                        rootSpeeds[i] = root.GetSpeed();
                        root.SetSpeed(0d);
                    }
                }
            }

            return;
        }

        int rootCount = graph.GetRootPlayableCount();
        if (shouldPause)
        {
            rootSpeeds = new double[rootCount];
            for (int i = 0; i < rootCount; i++)
            {
                Playable root = graph.GetRootPlayable(i);
                if (root.IsValid())
                {
                    rootSpeeds[i] = root.GetSpeed();
                    root.SetSpeed(0d);
                }
            }
        }
        else if (rootSpeeds != null)
        {
            int count = Mathf.Min(rootCount, rootSpeeds.Length);
            for (int i = 0; i < count; i++)
            {
                Playable root = graph.GetRootPlayable(i);
                if (root.IsValid())
                {
                    root.SetSpeed(rootSpeeds[i]);
                }
            }

            rootSpeeds = null;
        }

        isPaused = shouldPause;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetHitStopState()
    {
        foreach (HitStopState state in ActiveHitStops.Values)
        {
            RestoreUnit(state);
        }

        ActiveHitStops.Clear();
        PausedGameTimeByRootId.Clear();
        LocalClockRoots.Clear();
        ExpiredHitStopIds.Clear();
    }

    public static HitReceiver FindFor(Rigidbody2D targetBody)
    {
        if (targetBody == null)
        {
            return null;
        }

        HitReceiver receiver = targetBody.GetComponentInParent<HitReceiver>();
        return receiver != null && receiver.isActiveAndEnabled ? receiver : null;
    }

    public static HitReceiver FindFor(Collider2D targetCollider)
    {
        if (targetCollider == null)
        {
            return null;
        }

        HitReceiver receiver = FindFor(targetCollider.attachedRigidbody);
        if (receiver == null)
        {
            receiver = targetCollider.GetComponentInParent<HitReceiver>();
        }

        return receiver != null && receiver.isActiveAndEnabled ? receiver : null;
    }

    /// <summary>
    /// Finds a valid attack target. Dynamic bodies remain the normal combat targets,
    /// while BreakableObjects can also be hit when static or without a Rigidbody2D.
    /// </summary>
    public static bool TryFindAttackTarget(
        Collider2D targetCollider,
        Rigidbody2D attackerBody,
        LayerMask allowedDynamicLayers,
        out HitReceiver receiver,
        out Rigidbody2D targetBody,
        out int targetId)
    {
        receiver = null;
        targetBody = targetCollider != null ? targetCollider.attachedRigidbody : null;
        targetId = 0;
        if (targetCollider == null || targetBody == attackerBody)
        {
            return false;
        }

        receiver = FindFor(targetCollider);
        if (receiver == null)
        {
            return false;
        }

        bool isBreakable = receiver.GetComponentInParent<BreakableObject>() != null;
        bool isAllowedDynamicTarget = targetBody != null &&
                                      targetBody.bodyType == RigidbodyType2D.Dynamic &&
                                      (allowedDynamicLayers.value & (1 << targetCollider.gameObject.layer)) != 0;
        if (!isBreakable && !isAllowedDynamicTarget)
        {
            return false;
        }

        targetId = targetBody != null ? targetBody.GetInstanceID() : receiver.GetInstanceID();
        return true;
    }
}

