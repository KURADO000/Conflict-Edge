using System;
using System.Globalization;
using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Animates the UI already laid out in the scene. It never creates UI objects.
/// CanvasGroups are found on each referenced object or its immediate parent.
/// </summary>
[DisallowMultipleComponent]
public sealed class VictoryScreenController : MonoBehaviour
{
    private static readonly string[] GradeNames = { "D", "C", "B", "A", "S" };

    [Header("Assign the UI you designed")]
    [SerializeField] private Image winBackground;
    [SerializeField] private TMP_Text missionCompletedText;
    [SerializeField] private TMP_Text damageDealtLabel;
    [SerializeField] private TMP_Text damageDealtValue;
    [SerializeField] private TMP_Text damageTakenLabel;
    [SerializeField] private TMP_Text damageTakenValue;
    [Tooltip("Parent object containing the existing child elements named D, C, B, A and S.")]
    [SerializeField] private Transform rankElementsRoot;
    [SerializeField] private TMP_Text continueOptionText;
    [SerializeField] private TMP_Text restartOptionText;
    [SerializeField] private TMP_Text mainMenuOptionText;

    [Header("Animation timing")]
    [SerializeField, Min(0f)] private float backgroundFadeDuration = 0.7f;
    [SerializeField, Min(0f)] private float titleFallDuration = 0.8f;
    [SerializeField, Min(0f)] private float statFadeDuration = 0.28f;
    [SerializeField, Min(0f)] private float damageCountDuration = 1.1f;
    [SerializeField, Min(0f)] private float gradePopDuration = 0.7f;
    [SerializeField, Min(0f)] private float optionRiseDuration = 0.5f;
    [SerializeField, Min(0f)] private float optionStagger = 0.12f;
    [SerializeField, Min(0f)] private float titleFallDistance = 150f;
    [SerializeField, Min(0f)] private float optionRiseDistance = 90f;
    [SerializeField, Range(0f, 1f)] private float backgroundOpacity = 0.92f;

    [Header("DOTween motion curves")]
    [Tooltip("Mission Completed position curve. Edit the graph to tune the fall and bounce.")]
    [SerializeField] private AnimationCurve missionFallCurve = new AnimationCurve(
        new Keyframe(0f, 0f), new Keyframe(0.72f, 1.08f), new Keyframe(1f, 1f));
    [Tooltip("Rank element scale curve. Values above 1 create a small overshoot.")]
    [SerializeField] private AnimationCurve gradePopCurve = new AnimationCurve(
        new Keyframe(0f, 0f), new Keyframe(0.68f, 1.12f), new Keyframe(1f, 1f));
    [Tooltip("Bottom option position curve. Edit the graph to tune the rise.")]
    [SerializeField] private AnimationCurve optionRiseCurve = new AnimationCurve(
        new Keyframe(0f, 0f), new Keyframe(0.8f, 1.04f), new Keyframe(1f, 1f));

    [Header("Rank evaluation")]
    [Tooltip("Damage dealt needed for the full damage-dealt portion of the grade.")]
    [SerializeField, Min(1f)] private float damageDealtForMaximumScore = 1000f;
    [Tooltip("Damage taken at which the damage-taken portion reaches zero.")]
    [SerializeField, Min(1f)] private float damageTakenForZeroScore = 400f;
    [Tooltip("Average rank value needed for the full style portion. D=1, C=2, B=3, A=4, S=5.")]
    [SerializeField, Min(1f)] private float averageRankForMaximumScore = 5f;
    [SerializeField, Min(0f)] private float damageDealtWeight = 35f;
    [SerializeField, Min(0f)] private float damageTakenWeight = 25f;
    [SerializeField, Min(0f)] private float styleRankWeight = 40f;

    [Header("Optional scene references")]
    [SerializeField] private PauseMenuController pauseMenu;
    [SerializeField] private ScreenFadeTransition screenFadeTransition;

    private sealed class OptionRuntime
    {
        public TMP_Text Text;
        public Button Button;
        public CanvasGroup Group;
        public RectTransform Rect;
        public Vector2 EndPosition;
    }

    private CanvasGroup winPanelGroup;
    private CanvasGroup missionCompletedGroup;
    private CanvasGroup damageDealtLabelGroup;
    private CanvasGroup damageDealtValueGroup;
    private CanvasGroup damageTakenLabelGroup;
    private CanvasGroup damageTakenValueGroup;
    private CanvasGroup rankElementsGroup;
    private OptionRuntime continueOption;
    private OptionRuntime restartOption;
    private OptionRuntime mainMenuOption;
    private readonly GameObject[] gradeElements = new GameObject[5];
    private readonly RectTransform[] gradeRects = new RectTransform[5];
    private readonly Vector3[] gradeEndScales = new Vector3[5];
    private Sequence revealSequence;
    private Vector2 missionTitleEndPosition;
    private int selectedGradeIndex = -1;
    private bool uiReferencesValid;
    private bool hasWon;
    private long finalDamageDealt;
    private long finalDamageTaken;

    private void Awake()
    {
        MatchCombatStatistics.BeginRun();

        if (pauseMenu == null)
            pauseMenu = FindFirstObjectByType<PauseMenuController>();
        if (screenFadeTransition == null)
            screenFadeTransition = FindFirstObjectByType<ScreenFadeTransition>();

        ResolveUiReferences();
        if (!uiReferencesValid)
            return;

        missionTitleEndPosition = missionCompletedText.rectTransform.anchoredPosition;
        for (int i = 0; i < gradeElements.Length; i++)
            gradeEndScales[i] = gradeRects[i].localScale;

        AddOptionListeners(continueOption, ContinueAfterVictory);
        AddOptionListeners(restartOption, RestartLevel);
        AddOptionListeners(mainMenuOption, ReturnToMainMenu);
        SetInitialHiddenState();
    }

    private void OnDestroy()
    {
        if (revealSequence != null && revealSequence.IsActive())
            revealSequence.Kill();

        RemoveOptionListeners(continueOption, ContinueAfterVictory);
        RemoveOptionListeners(restartOption, RestartLevel);
        RemoveOptionListeners(mainMenuOption, ReturnToMainMenu);

        if (hasWon && Time.timeScale == 0f)
        {
            if (pauseMenu != null)
                pauseMenu.ResumeFromVictory();
            else
                Time.timeScale = 1f;
        }
    }

    /// <summary>Called by VictoryTrigger when the player enters its 2D trigger collider.</summary>
    public void ShowVictory()
    {
        if (hasWon)
            return;
        if (!uiReferencesValid)
        {
            Debug.LogError("VictoryScreenController is missing UI references. Assign the objects you designed in the Inspector.", this);
            return;
        }

        hasWon = true;
        finalDamageDealt = MatchCombatStatistics.DamageDealt;
        finalDamageTaken = MatchCombatStatistics.DamageTaken;
        float averageStyleRank = StyleRankSystem.Instance != null
            ? StyleRankSystem.Instance.AverageRankDuringRun
            : 0f;
        string grade = EvaluateGrade(finalDamageDealt, finalDamageTaken, averageStyleRank);
        selectedGradeIndex = Array.IndexOf(GradeNames, grade);
        SetSelectedGrade(selectedGradeIndex);

        if (pauseMenu == null)
            pauseMenu = FindFirstObjectByType<PauseMenuController>();
        if (pauseMenu != null)
            pauseMenu.PauseForVictory();
        else
            Time.timeScale = 0f;

        winPanelGroup.alpha = 1f;
        winPanelGroup.interactable = true;
        winPanelGroup.blocksRaycasts = true;
        damageDealtValue.text = "0";
        damageTakenValue.text = "0";
        PlayRevealSequence();
    }

    private void ResolveUiReferences()
    {
        // The controller lives on the Win root; its CanvasGroup hides the whole panel.
        winPanelGroup = GetComponent<CanvasGroup>();
        missionCompletedGroup = FindCanvasGroup(missionCompletedText != null ? missionCompletedText.transform : null);
        damageDealtLabelGroup = FindCanvasGroup(damageDealtLabel != null ? damageDealtLabel.transform : null);
        damageDealtValueGroup = FindCanvasGroup(damageDealtValue != null ? damageDealtValue.transform : null);
        damageTakenLabelGroup = FindCanvasGroup(damageTakenLabel != null ? damageTakenLabel.transform : null);
        damageTakenValueGroup = FindCanvasGroup(damageTakenValue != null ? damageTakenValue.transform : null);
        rankElementsGroup = FindCanvasGroup(rankElementsRoot);
        continueOption = ResolveOption(continueOptionText);
        restartOption = ResolveOption(restartOptionText);
        mainMenuOption = ResolveOption(mainMenuOptionText);

        bool allGradesFound = ResolveGradeElements();
        uiReferencesValid = winPanelGroup != null && winBackground != null &&
                            missionCompletedText != null && missionCompletedGroup != null &&
                            damageDealtLabel != null && damageDealtLabelGroup != null &&
                            damageDealtValue != null && damageDealtValueGroup != null &&
                            damageTakenLabel != null && damageTakenLabelGroup != null &&
                            damageTakenValue != null && damageTakenValueGroup != null &&
                            rankElementsGroup != null && allGradesFound &&
                            IsOptionValid(continueOption) && IsOptionValid(restartOption) &&
                            IsOptionValid(mainMenuOption);

        if (!uiReferencesValid)
        {
            Debug.LogError(
                "Assign the existing victory UI objects. Add CanvasGroup to the Win root, each text (or its row parent), the rank-elements parent, and each option (or its button parent). The rank parent needs children named D, C, B, A and S.",
                this);
        }
    }

    private CanvasGroup FindCanvasGroup(Transform target)
    {
        if (target == null)
            return null;

        CanvasGroup group = target.GetComponent<CanvasGroup>();
        if (group == null && target.parent != null)
            group = target.parent.GetComponent<CanvasGroup>();

        return group == winPanelGroup ? null : group;
    }

    private OptionRuntime ResolveOption(TMP_Text text)
    {
        if (text == null)
            return null;

        Button button = text.GetComponent<Button>();
        if (button == null)
            button = text.GetComponentInParent<Button>();

        Transform target = button != null ? button.transform : text.transform;
        RectTransform rect = button != null ? button.transform as RectTransform : text.rectTransform;
        return new OptionRuntime
        {
            Text = text,
            Button = button,
            Group = FindCanvasGroup(target),
            Rect = rect,
            EndPosition = rect != null ? rect.anchoredPosition : Vector2.zero
        };
    }

    private static bool IsOptionValid(OptionRuntime option)
    {
        return option != null && option.Group != null && option.Rect != null;
    }

    private bool ResolveGradeElements()
    {
        if (rankElementsRoot == null)
            return false;

        Transform[] descendants = rankElementsRoot.GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < descendants.Length; i++)
        {
            Transform candidate = descendants[i];
            int gradeIndex = Array.IndexOf(GradeNames, candidate.name);
            if (gradeIndex < 0 || candidate == rankElementsRoot)
                continue;

            gradeElements[gradeIndex] = candidate.gameObject;
            gradeRects[gradeIndex] = candidate as RectTransform;
        }

        for (int i = 0; i < gradeElements.Length; i++)
        {
            if (gradeElements[i] == null || gradeRects[i] == null)
            {
                Debug.LogError($"Rank elements parent needs a UI child named '{GradeNames[i]}'.", this);
                return false;
            }
        }

        return true;
    }

    private void SetInitialHiddenState()
    {
        winPanelGroup.alpha = 0f;
        winPanelGroup.interactable = false;
        winPanelGroup.blocksRaycasts = false;
        SetImageAlpha(winBackground, 0f);
        missionCompletedGroup.alpha = 0f;
        SetGroupAlpha(damageDealtLabelGroup, 0f);
        SetGroupAlpha(damageDealtValueGroup, 0f);
        SetGroupAlpha(damageTakenLabelGroup, 0f);
        SetGroupAlpha(damageTakenValueGroup, 0f);
        rankElementsGroup.alpha = 0f;
        damageDealtValue.text = "0";
        damageTakenValue.text = "0";

        HideOption(continueOption);
        HideOption(restartOption);
        HideOption(mainMenuOption);
        SetSelectedGrade(-1);
    }

    private void HideOption(OptionRuntime option)
    {
        option.Group.alpha = 0f;
        option.Group.interactable = false;
        option.Group.blocksRaycasts = false;
        option.Rect.anchoredPosition = option.EndPosition + Vector2.down * optionRiseDistance;
    }

    private void SetSelectedGrade(int selectedIndex)
    {
        for (int i = 0; i < gradeElements.Length; i++)
            gradeElements[i].SetActive(i == selectedIndex);
    }

    private void PlayRevealSequence()
    {
        if (revealSequence != null && revealSequence.IsActive())
            revealSequence.Kill();

        SetImageAlpha(winBackground, 0f);
        missionCompletedGroup.alpha = 0f;
        missionCompletedText.rectTransform.anchoredPosition =
            missionTitleEndPosition + Vector2.up * titleFallDistance;
        SetGroupAlpha(damageDealtLabelGroup, 0f);
        SetGroupAlpha(damageDealtValueGroup, 0f);
        SetGroupAlpha(damageTakenLabelGroup, 0f);
        SetGroupAlpha(damageTakenValueGroup, 0f);
        rankElementsGroup.alpha = 0f;
        gradeRects[selectedGradeIndex].localScale = gradeEndScales[selectedGradeIndex] * 1.7f;
        HideOption(continueOption);
        HideOption(restartOption);
        HideOption(mainMenuOption);

        revealSequence = DOTween.Sequence()
            .SetUpdate(true)
            .SetLink(gameObject, LinkBehaviour.KillOnDestroy);

        revealSequence.Append(winBackground.DOFade(backgroundOpacity, backgroundFadeDuration));
        revealSequence.Append(missionCompletedGroup.DOFade(1f, statFadeDuration))
            .Join(missionCompletedText.rectTransform
                .DOAnchorPos(missionTitleEndPosition, titleFallDuration)
                .SetEase(missionFallCurve));

        revealSequence.AppendInterval(0.2f);
        AppendRowFade(revealSequence, damageDealtLabelGroup, damageDealtValueGroup);
        AppendCount(revealSequence, damageDealtValue, finalDamageDealt);

        revealSequence.AppendInterval(0.18f);
        AppendRowFade(revealSequence, damageTakenLabelGroup, damageTakenValueGroup);
        AppendCount(revealSequence, damageTakenValue, finalDamageTaken);

        revealSequence.AppendInterval(0.2f);
        revealSequence.Append(rankElementsGroup.DOFade(1f, statFadeDuration))
            .Join(gradeRects[selectedGradeIndex].DOScale(gradeEndScales[selectedGradeIndex], gradePopDuration)
                .SetEase(gradePopCurve));

        AppendOption(revealSequence, continueOption);
        AppendOption(revealSequence, restartOption);
        AppendOption(revealSequence, mainMenuOption);
    }

    private void AppendRowFade(Sequence sequence, CanvasGroup labelGroup, CanvasGroup valueGroup)
    {
        sequence.Append(labelGroup.DOFade(1f, statFadeDuration));
        if (valueGroup != labelGroup)
            sequence.Join(valueGroup.DOFade(1f, statFadeDuration));
    }

    private void AppendOption(Sequence sequence, OptionRuntime option)
    {
        CanvasGroup optionGroup = option.Group;
        sequence.AppendInterval(optionStagger);
        sequence.Append(optionGroup.DOFade(1f, statFadeDuration)
                .OnStart(() =>
                {
                    optionGroup.interactable = option.Button != null;
                    optionGroup.blocksRaycasts = true;
                }))
            .Join(option.Rect.DOAnchorPos(option.EndPosition, optionRiseDuration)
                .SetEase(optionRiseCurve));
    }

    private static void AddOptionListeners(OptionRuntime option, UnityEngine.Events.UnityAction action)
    {
        if (option != null && option.Button != null)
            option.Button.onClick.AddListener(action);
    }

    private static void RemoveOptionListeners(OptionRuntime option, UnityEngine.Events.UnityAction action)
    {
        if (option != null && option.Button != null)
            option.Button.onClick.RemoveListener(action);
    }

    private void AppendCount(Sequence sequence, TMP_Text target, long amount)
    {
        float endValue = Mathf.Max(0f, amount);
        sequence.Append(DOTween.To(() => 0f, value => SetCountText(target, value),
                endValue, damageCountDuration)
            .SetEase(Ease.OutCubic)
            .OnComplete(() => target.text = amount.ToString("N0", CultureInfo.InvariantCulture)));
    }

    private string EvaluateGrade(long damageDealt, long damageTaken, float averageStyleRank)
    {
        float dealtPart = Mathf.Clamp01(damageDealt / damageDealtForMaximumScore);
        float takenPart = 1f - Mathf.Clamp01(damageTaken / damageTakenForZeroScore);
        float stylePart = Mathf.Clamp01(averageStyleRank / averageRankForMaximumScore);
        float totalWeight = damageDealtWeight + damageTakenWeight + styleRankWeight;
        if (totalWeight <= 0f)
            return "D";

        float score = (dealtPart * damageDealtWeight +
                       takenPart * damageTakenWeight +
                       stylePart * styleRankWeight) * 100f / totalWeight;
        if (score >= 80f) return "S";
        if (score >= 60f) return "A";
        if (score >= 40f) return "B";
        if (score >= 20f) return "C";
        return "D";
    }

    private static void SetGroupAlpha(CanvasGroup group, float alpha)
    {
        group.alpha = alpha;
    }

    private static void SetImageAlpha(Image image, float alpha)
    {
        Color color = image.color;
        color.a = alpha;
        image.color = color;
    }

    private static void SetCountText(TMP_Text target, float value)
    {
        target.text = Mathf.RoundToInt(value).ToString("N0", CultureInfo.InvariantCulture);
    }

    private void ContinueAfterVictory()
    {
        HideOverlay();
        if (pauseMenu != null)
            pauseMenu.ResumeFromVictory();
        else
            Time.timeScale = 1f;
    }

    private void RestartLevel()
    {
        HideOverlay();
        if (screenFadeTransition != null)
            screenFadeTransition.RestartCurrentScene();
        else
            SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
    }

    private void ReturnToMainMenu()
    {
        HideOverlay();
        if (screenFadeTransition != null)
            screenFadeTransition.LoadMainMenu();
        else
            SceneManager.LoadScene("Main Menu");
    }

    private void HideOverlay()
    {
        winPanelGroup.alpha = 0f;
        winPanelGroup.interactable = false;
        winPanelGroup.blocksRaycasts = false;
        DisableOption(continueOption);
        DisableOption(restartOption);
        DisableOption(mainMenuOption);
        if (revealSequence != null && revealSequence.IsActive())
            revealSequence.Kill();
    }

    private static void DisableOption(OptionRuntime option)
    {
        option.Group.interactable = false;
        option.Group.blocksRaycasts = false;
    }

    private void OnValidate()
    {
        backgroundFadeDuration = Mathf.Max(0f, backgroundFadeDuration);
        titleFallDuration = Mathf.Max(0f, titleFallDuration);
        statFadeDuration = Mathf.Max(0f, statFadeDuration);
        damageCountDuration = Mathf.Max(0f, damageCountDuration);
        gradePopDuration = Mathf.Max(0f, gradePopDuration);
        optionRiseDuration = Mathf.Max(0f, optionRiseDuration);
        optionStagger = Mathf.Max(0f, optionStagger);
        titleFallDistance = Mathf.Max(0f, titleFallDistance);
        optionRiseDistance = Mathf.Max(0f, optionRiseDistance);
        damageDealtForMaximumScore = Mathf.Max(1f, damageDealtForMaximumScore);
        damageTakenForZeroScore = Mathf.Max(1f, damageTakenForZeroScore);
        averageRankForMaximumScore = Mathf.Max(1f, averageRankForMaximumScore);
        if (missionFallCurve == null)
            missionFallCurve = AnimationCurve.Linear(0f, 0f, 1f, 1f);
        if (gradePopCurve == null)
            gradePopCurve = AnimationCurve.Linear(0f, 0f, 1f, 1f);
        if (optionRiseCurve == null)
            optionRiseCurve = AnimationCurve.Linear(0f, 0f, 1f, 1f);
    }
}
