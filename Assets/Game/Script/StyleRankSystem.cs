using System;
using System.Collections.Generic;
using FMODUnity;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Tracks the player's total style score and drives the rank meter under HP_Background.
/// Attach this to the gameplay HUD. Score totals persist through rank changes for the
/// current scene; only the meter's visible segment rolls over at each 100 points.
/// </summary>
[DisallowMultipleComponent]
public sealed class StyleRankSystem : MonoBehaviour
{
    private const int FirstRankThreshold = 50;
    private const int PointsPerRank = 100;
    private static long nextMoveUseId;
    private static readonly string[] RankNames = { "D", "C", "B", "A", "S", "SS", "SSS" };

    private sealed class MoveDebuff
    {
        public int Level;
        public int RepeatCount;
        public float RepeatWindowStart;
        public float ExpiresAt;
        public long LastMoveUseId;
    }

    private sealed class MoveTargets
    {
        public readonly Dictionary<int, float> MultipliersByTarget = new Dictionary<int, float>();
        public float ExpiresAt;
    }

    [Header("Style points")]
    [SerializeField, Min(0f)] private float pointsPerDamage = 3f;
    [SerializeField, Min(0f)] private float pointsPerKill = 40f;
    [SerializeField, Min(0f)] private float pointsLostWhenHit = 400f;

    [Header("Inactivity decay")]
    [SerializeField, Min(0f)] private float inactivityBeforeDecay = 3f;
    [SerializeField, Min(0f)] private float decayPointsPerSecond = 15f;
    [SerializeField, Min(0f)] private float inactivityEscalationDelay = 5f;
    [SerializeField, Min(0f)] private float escalatedDecayPointsPerSecond = 40f;

    [Header("Repeated-move debuff")]
    [SerializeField, Min(0.01f)] private float repeatMoveWindow = 1f;
    [SerializeField, Min(0.01f)] private float moveDebuffDuration = 3f;
    [SerializeField, Min(0f)] private float debuffedPointsPerDamage = 1f;

    [Header("UI references")]
    [Tooltip("Nhóm Style rank đã tạo. Để trống sẽ tìm object con tên 'Style rank'.")]
    [SerializeField] private Transform styleRankRoot;
    [Tooltip("Slider hiện có trong UI. Để trống sẽ tìm object con tên 'Slider'.")]
    [SerializeField] private Slider rankMeter;
    [Tooltip("GameObject bao ngoài Slider; dùng để ẩn toàn bộ thanh trước rank D.")]
    [SerializeField] private GameObject rankSliderRoot;
    [Tooltip("Image Fill nếu Slider không tự tham chiếu Fill. Để trống sẽ tìm object con tên 'Fill'.")]
    [SerializeField] private Image rankFill;
    [Tooltip("Kéo các object nhãn theo thứ tự D, C, B, A, S, SS, SSS. Để trống từng ô sẽ tự tìm theo tên.")]
    [SerializeField] private GameObject[] rankObjects = new GameObject[7];

    [Header("Rank up audio")]
    [Tooltip("Chọn FMOD event theo thứ tự D, C, B, A, S, SS, SSS. Chỉ event của rank cuối cùng đạt được phát khi tăng rank.")]
    [SerializeField] private EventReference[] rankUpEvents = new EventReference[7];

    private readonly Dictionary<string, MoveDebuff> moveDebuffs = new Dictionary<string, MoveDebuff>();
    private readonly List<string> recentMoves = new List<string>(2);
    private readonly Dictionary<long, MoveTargets> targetsByMoveUse = new Dictionary<long, MoveTargets>();
    private readonly List<long> expiredMoveUseIds = new List<long>();
    private float totalStyleScore;
    private float lastPositiveScoreTime;
    private float rankTrackedTime;
    private float weightedRankTime;

    public static StyleRankSystem Instance { get; private set; }
    public float TotalStyleScore => totalStyleScore;
    /// <summary>Time-weighted average rank during this scene run (D=1 through SSS=7, unranked=0).</summary>
    public float AverageRankDuringRun => rankTrackedTime > 0f
        ? weightedRankTime / rankTrackedTime
        : CurrentRank;
    public int CurrentRank => Mathf.Clamp(
        totalStyleScore < FirstRankThreshold
            ? 0
            : 1 + Mathf.FloorToInt((totalStyleScore - FirstRankThreshold) / PointsPerRank),
        0,
        7);
    public event Action<float, int> ScoreChanged;

    public static long NextMoveUseId()
    {
        return ++nextMoveUseId;
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Debug.LogWarning("Another StyleRankSystem is already active. Disabling this duplicate.", this);
            enabled = false;
            return;
        }

        Instance = this;
        lastPositiveScoreTime = Time.time;
        ResolveUi();
        RefreshUi();
    }

    private void OnDestroy()
    {
        if (Instance == this)
        {
            Instance = null;
        }
    }

    private void Update()
    {
        float deltaTime = Time.deltaTime;
        if (deltaTime > 0f)
        {
            rankTrackedTime += deltaTime;
            weightedRankTime += CurrentRank * deltaTime;
        }

        PruneExpiredDebuffs();
        PruneExpiredMoveTargets();

        float inactivityDuration = Time.time - lastPositiveScoreTime;
        float currentDecayRate = inactivityDuration >= inactivityEscalationDelay
            ? escalatedDecayPointsPerSecond
            : inactivityDuration >= inactivityBeforeDecay ? decayPointsPerSecond : 0f;
        if (totalStyleScore <= 0f || currentDecayRate <= 0f)
        {
            return;
        }

        float previousScore = totalStyleScore;
        totalStyleScore = Mathf.Max(0f, totalStyleScore - currentDecayRate * Time.deltaTime);
        if (!Mathf.Approximately(previousScore, totalStyleScore))
        {
            RefreshUi();
            ScoreChanged?.Invoke(totalStyleScore, CurrentRank);
        }
    }

    /// <summary>Registers one successful move use and returns its current debuff level.</summary>
    public int RegisterMoveUse(string moveId, long moveUseId)
    {
        if (string.IsNullOrWhiteSpace(moveId))
        {
            return 0;
        }

        PruneExpiredDebuffs();
        if (moveUseId <= 0)
        {
            moveUseId = NextMoveUseId();
        }

        if (!moveDebuffs.TryGetValue(moveId, out MoveDebuff moveState))
        {
            moveState = new MoveDebuff();
            moveDebuffs.Add(moveId, moveState);
        }

        // Each combo chain may hit several enemies. Its shared use ID keeps that
        // single action from being counted once per target.
        if (moveState.LastMoveUseId == moveUseId)
        {
            return moveState.Level;
        }

        bool isDifferentFromRecentTwo = recentMoves.Count >= 2 &&
                                        moveId != recentMoves[0] &&
                                        moveId != recentMoves[1];
        if (isDifferentFromRecentTwo)
        {
            ClearAllDebuffs();
            if (!moveDebuffs.TryGetValue(moveId, out moveState))
            {
                moveState = new MoveDebuff();
                moveDebuffs.Add(moveId, moveState);
            }
        }
        else
        {
            ReduceOtherMoveDebuffs(moveId);
        }

        RememberMove(moveId);
        moveState.LastMoveUseId = moveUseId;
        float now = Time.time;

        if (moveState.Level < 2)
        {
            if (moveState.RepeatCount == 0 || now - moveState.RepeatWindowStart > repeatMoveWindow)
            {
                moveState.RepeatWindowStart = now;
                moveState.RepeatCount = 1;
            }
            else
            {
                moveState.RepeatCount++;
            }

            if (moveState.RepeatCount >= 2)
            {
                moveState.Level++;
                moveState.RepeatCount = 0;
                moveState.RepeatWindowStart = now;
                moveState.ExpiresAt = now + moveDebuffDuration;
            }
        }
        else
        {
            moveState.ExpiresAt = now + moveDebuffDuration;
        }

        return moveState.Level;
    }

    public int GetMoveDebuffLevel(string moveId)
    {
        PruneExpiredDebuffs();
        return GetDebuffLevel(moveId);
    }

    /// <summary>Returns a stable score multiplier for each distinct target in one move use.</summary>
    public float RegisterMoveTarget(long moveUseId, int targetId)
    {
        if (moveUseId <= 0 || targetId == 0)
        {
            return 1f;
        }

        if (!targetsByMoveUse.TryGetValue(moveUseId, out MoveTargets moveTargets))
        {
            moveTargets = new MoveTargets();
            targetsByMoveUse.Add(moveUseId, moveTargets);
        }

        moveTargets.ExpiresAt = Time.time + Mathf.Max(10f, moveDebuffDuration + repeatMoveWindow);
        if (moveTargets.MultipliersByTarget.TryGetValue(targetId, out float existingMultiplier))
        {
            return existingMultiplier;
        }

        int targetIndex = moveTargets.MultipliersByTarget.Count;
        float multiplier = targetIndex switch
        {
            0 => 1f,
            1 => 0.5f,
            2 => 0.25f,
            _ => 0.125f
        };
        moveTargets.MultipliersByTarget.Add(targetId, multiplier);
        return multiplier;
    }

    /// <summary>Scores an accepted player hit using the attack's authored damage.</summary>
    public void AwardEnemyDamage(HitInfo hitInfo, int scoredDamage)
    {
        if (hitInfo == null || scoredDamage <= 0 || string.IsNullOrWhiteSpace(hitInfo.StyleMoveId))
        {
            return;
        }

        if (hitInfo.RegisterStyleMoveOnHit)
        {
            RegisterMoveUse(hitInfo.StyleMoveId, hitInfo.StyleMoveUseId);
        }

        if (!hitInfo.HasStyleDebuffLevelAtHit)
        {
            hitInfo.CaptureStyleDebuffLevel(GetDebuffLevel(hitInfo.StyleMoveId));
        }

        int level = hitInfo.StyleDebuffLevelAtHit;
        float damageRate = level >= 2
            ? 0f
            : level == 1 ? debuffedPointsPerDamage : pointsPerDamage;
        float targetMultiplier = hitInfo.HasStyleTargetMultiplier
            ? hitInfo.StyleTargetMultiplier
            : 1f;
        AddPoints(scoredDamage * damageRate * targetMultiplier);
    }

    /// <summary>Scores a confirmed kill by a player attack.</summary>
    public void AwardEnemyKill(HitInfo hitInfo)
    {
        if (hitInfo != null && !string.IsNullOrWhiteSpace(hitInfo.StyleMoveId))
        {
            // Kill points are independent of move repetition debuffs.
            AddPoints(pointsPerKill);
        }
    }

    /// <summary>Applies the fixed penalty for one damaging hit received by the player.</summary>
    public void ApplyPlayerHitPenalty()
    {
        AddPoints(-pointsLostWhenHit);
    }

    private int GetDebuffLevel(string moveId)
    {
        return moveDebuffs.TryGetValue(moveId, out MoveDebuff state) ? state.Level : 0;
    }

    private void AddPoints(float amount)
    {
        if (Mathf.Approximately(amount, 0f))
        {
            return;
        }

        int previousRank = CurrentRank;
        totalStyleScore = Mathf.Max(0f, totalStyleScore + amount);
        if (amount > 0f)
        {
            lastPositiveScoreTime = Time.time;
        }

        int currentRank = CurrentRank;
        RefreshUi();
        if (currentRank > previousRank)
        {
            QueueRankUpSound(currentRank);
        }

        ScoreChanged?.Invoke(totalStyleScore, currentRank);
    }

    private void QueueRankUpSound(int reachedRank)
    {
        int soundIndex = reachedRank - 1;
        if (rankUpEvents == null || soundIndex < 0 || soundIndex >= rankUpEvents.Length)
        {
            return;
        }

        // Each rank-up gets its own instance so rapid promotions can overlap.
        StartRankUpSound(soundIndex);
    }

    private void StartRankUpSound(int soundIndex)
    {
        if (rankUpEvents == null || soundIndex < 0 || soundIndex >= rankUpEvents.Length)
        {
            return;
        }

        EventReference rankUpEvent = rankUpEvents[soundIndex];
        if (rankUpEvent.IsNull)
        {
            return;
        }

        FMOD.Studio.EventInstance instance;
        try
        {
            instance = RuntimeManager.CreateInstance(rankUpEvent);
        }
        catch (EventNotFoundException)
        {
            RuntimeUtils.DebugLogWarning("[FMOD] Rank-up event not found: " + rankUpEvent);
            return;
        }

        if (!instance.isValid())
        {
            return;
        }

        instance.set3DAttributes(RuntimeUtils.To3DAttributes(transform.position));
        // FMOD channel priorities range from 0 (highest) to 256 (lowest).
        instance.setProperty(FMOD.Studio.EVENT_PROPERTY.CHANNELPRIORITY, 0f);
        FMOD.RESULT startResult = instance.start();
        if (startResult != FMOD.RESULT.OK)
        {
            instance.release();
            Debug.LogWarning($"Could not start FMOD rank-up event: {startResult}", this);
            return;
        }

        // FMOD releases this instance after natural completion; it does not stop playback.
        instance.release();
    }

    private void ReduceOtherMoveDebuffs(string usedMoveId)
    {
        foreach (KeyValuePair<string, MoveDebuff> entry in moveDebuffs)
        {
            if (entry.Key == usedMoveId || entry.Value.Level <= 0)
            {
                continue;
            }

            entry.Value.Level--;
            entry.Value.RepeatCount = 0;
            if (entry.Value.Level == 0)
            {
                entry.Value.ExpiresAt = 0f;
            }
        }
    }

    private void ClearAllDebuffs()
    {
        foreach (MoveDebuff state in moveDebuffs.Values)
        {
            state.Level = 0;
            state.RepeatCount = 0;
            state.ExpiresAt = 0f;
        }
    }

    private void RememberMove(string moveId)
    {
        recentMoves.Add(moveId);
        if (recentMoves.Count > 2)
        {
            recentMoves.RemoveAt(0);
        }
    }

    private void PruneExpiredDebuffs()
    {
        float now = Time.time;
        foreach (MoveDebuff state in moveDebuffs.Values)
        {
            if (state.Level > 0 && now >= state.ExpiresAt)
            {
                state.Level = 0;
                state.RepeatCount = 0;
                state.ExpiresAt = 0f;
            }
        }
    }

    private void PruneExpiredMoveTargets()
    {
        expiredMoveUseIds.Clear();
        float now = Time.time;
        foreach (KeyValuePair<long, MoveTargets> entry in targetsByMoveUse)
        {
            if (now >= entry.Value.ExpiresAt)
            {
                expiredMoveUseIds.Add(entry.Key);
            }
        }

        for (int i = 0; i < expiredMoveUseIds.Count; i++)
        {
            targetsByMoveUse.Remove(expiredMoveUseIds[i]);
        }
    }

    private void ResolveUi()
    {
        if (styleRankRoot == null)
        {
            styleRankRoot = transform.Find("Style rank");
            if (styleRankRoot == null && transform.name == "Style rank")
            {
                styleRankRoot = transform;
            }
        }

        if (styleRankRoot == null && rankMeter == null && rankFill == null)
        {
            Debug.LogWarning("StyleRankSystem needs the existing UI references or a child named 'Style rank'.", this);
        }

        if (rankMeter == null)
        {
            Transform sliderTransform = FindDescendant(styleRankRoot, "Slider");
            if (sliderTransform != null)
            {
                rankMeter = sliderTransform.GetComponent<Slider>();
                if (rankSliderRoot == null)
                {
                    rankSliderRoot = sliderTransform.gameObject;
                }
            }
        }

        if (rankSliderRoot == null && rankMeter != null)
        {
            rankSliderRoot = rankMeter.gameObject;
        }

        if (rankMeter != null)
        {
            rankMeter.minValue = 0f;
            rankMeter.maxValue = 1f;
            rankMeter.interactable = false;
        }

        if (rankFill == null)
        {
            Transform fillTransform = FindDescendant(styleRankRoot, "Fill");
            if (fillTransform != null)
            {
                rankFill = fillTransform.GetComponent<Image>();
            }
        }

        if (rankFill != null && rankMeter == null)
        {
            rankFill.type = Image.Type.Filled;
            rankFill.fillMethod = Image.FillMethod.Vertical;
            rankFill.fillOrigin = (int)Image.OriginVertical.Bottom;
        }
        else if (rankFill != null && rankMeter != null)
        {
            rankMeter.fillRect = rankFill.rectTransform;
        }

        if (rankObjects == null || rankObjects.Length != RankNames.Length)
        {
            Array.Resize(ref rankObjects, RankNames.Length);
        }

        if (rankUpEvents == null || rankUpEvents.Length != RankNames.Length)
        {
            Array.Resize(ref rankUpEvents, RankNames.Length);
        }

        Transform textRoot = FindDescendant(styleRankRoot, "Text");
        for (int i = 0; i < RankNames.Length; i++)
        {
            if (rankObjects[i] == null)
            {
                Transform rankTransform = textRoot != null
                    ? textRoot.Find(RankNames[i])
                    : FindDescendant(styleRankRoot, RankNames[i]);
                if (rankTransform != null)
                {
                    rankObjects[i] = rankTransform.gameObject;
                }
            }

            if (rankObjects[i] == null)
            {
                Debug.LogWarning($"StyleRankSystem could not find rank label '{RankNames[i]}'. Assign it in the Inspector or name the UI object '{RankNames[i]}'.", this);
            }
        }
    }

    private void RefreshUi()
    {
        int rank = CurrentRank;
        // At SSS, show the share of total score earned beyond its 650 point
        // threshold. This makes hit penalties visible even while the rank stays SSS.
        float rankThreshold = rank > 0
            ? FirstRankThreshold + (rank - 1) * PointsPerRank
            : 0f;
        float progress = rank >= 7
            ? totalStyleScore > 0f
                ? Mathf.Clamp01((totalStyleScore - rankThreshold) / totalStyleScore)
                : 0f
            : rank > 0
                ? Mathf.Clamp01((totalStyleScore - rankThreshold) / PointsPerRank)
                : 0f;

        GameObject sliderObject = rankSliderRoot != null
            ? rankSliderRoot
            : rankMeter != null ? rankMeter.gameObject : rankFill != null ? rankFill.gameObject : null;
        if (sliderObject != null && sliderObject.activeSelf != (rank >= 1))
        {
            sliderObject.SetActive(rank >= 1);
        }

        if (rankMeter != null)
        {
            rankMeter.SetValueWithoutNotify(progress);
        }
        else if (rankFill != null)
        {
            rankFill.fillAmount = progress;
        }

        for (int i = 0; i < RankNames.Length; i++)
        {
            if (rankObjects[i] != null)
            {
                rankObjects[i].SetActive(rank == i + 1);
            }
        }
    }

    private static Transform FindDescendant(Transform root, string objectName)
    {
        if (root == null)
        {
            return null;
        }

        foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
        {
            if (child.name == objectName)
            {
                return child;
            }
        }

        return null;
    }

    private void OnValidate()
    {
        pointsPerDamage = Mathf.Max(0f, pointsPerDamage);
        pointsPerKill = Mathf.Max(0f, pointsPerKill);
        pointsLostWhenHit = Mathf.Max(0f, pointsLostWhenHit);
        inactivityBeforeDecay = Mathf.Max(0f, inactivityBeforeDecay);
        decayPointsPerSecond = Mathf.Max(0f, decayPointsPerSecond);
        inactivityEscalationDelay = Mathf.Max(0f, inactivityEscalationDelay);
        escalatedDecayPointsPerSecond = Mathf.Max(0f, escalatedDecayPointsPerSecond);
        repeatMoveWindow = Mathf.Max(0.01f, repeatMoveWindow);
        moveDebuffDuration = Mathf.Max(0.01f, moveDebuffDuration);
        debuffedPointsPerDamage = Mathf.Max(0f, debuffedPointsPerDamage);
        if (rankObjects == null || rankObjects.Length != RankNames.Length)
        {
            Array.Resize(ref rankObjects, RankNames.Length);
        }

        if (rankUpEvents == null || rankUpEvents.Length != RankNames.Length)
        {
            Array.Resize(ref rankUpEvents, RankNames.Length);
        }
    }
}
