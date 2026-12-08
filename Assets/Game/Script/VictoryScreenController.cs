using System.Globalization;
using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Builds and animates the victory overlay. Attach this to the existing UI/Win object.
/// The display canvas and all text/buttons are created at runtime; motion curves remain
/// editable on this component in the Inspector.
/// </summary>
[DisallowMultipleComponent]
public sealed class VictoryScreenController : MonoBehaviour
{
    [Header("Text and colors")]
    [SerializeField] private TMP_FontAsset fontAsset;
    [SerializeField] private Color titleColor = new Color(0.78f, 0.04f, 0.06f, 1f);
    [SerializeField] private Color bodyColor = new Color(0.92f, 0.88f, 0.88f, 1f);
    [SerializeField] private Color gradeColor = new Color(1f, 0.76f, 0.06f, 1f);
    [SerializeField] private Color panelColor = new Color(0.025f, 0.025f, 0.035f, 0.94f);
    [SerializeField] private Color optionColor = new Color(0.12f, 0.10f, 0.12f, 0.96f);

    [Header("Animation timing")]
    [SerializeField, Min(0f)] private float backgroundFadeDuration = 0.7f;
    [SerializeField, Min(0f)] private float titleFallDuration = 0.8f;
    [SerializeField, Min(0f)] private float statFadeDuration = 0.28f;
    [SerializeField, Min(0f)] private float damageCountDuration = 1.1f;
    [SerializeField, Min(0f)] private float gradePopDuration = 0.7f;
    [SerializeField, Min(0f)] private float optionRiseDuration = 0.5f;
    [SerializeField, Min(0f)] private float optionStagger = 0.12f;
    [SerializeField, Range(0f, 1f)] private float backgroundOpacity = 0.92f;

    [Header("DOTween motion curves")]
    [Tooltip("Mission Completed position curve. Edit the graph to tune the falling/bounce motion.")]
    [SerializeField] private AnimationCurve missionFallCurve = new AnimationCurve(
        new Keyframe(0f, 0f), new Keyframe(0.72f, 1.08f), new Keyframe(1f, 1f));
    [Tooltip("Rank letter scale curve. Values above 1 create a small overshoot.")]
    [SerializeField] private AnimationCurve gradePopCurve = new AnimationCurve(
        new Keyframe(0f, 0f), new Keyframe(0.68f, 1.12f), new Keyframe(1f, 1f));
    [Tooltip("Bottom option position curve. Edit the graph to tune the rise motion.")]
    [SerializeField] private AnimationCurve optionRiseCurve = new AnimationCurve(
        new Keyframe(0f, 0f), new Keyframe(0.8f, 1.04f), new Keyframe(1f, 1f));

    [Header("Rank evaluation")]
    [Tooltip("Damage dealt needed to receive the full damage-dealt portion of the grade.")]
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

    private Canvas displayCanvas;
    private CanvasGroup displayGroup;
    private Image backgroundImage;
    private RectTransform titleRect;
    private CanvasGroup titleGroup;
    private CanvasGroup damageDealtGroup;
    private CanvasGroup damageTakenGroup;
    private TMP_Text damageDealtValue;
    private TMP_Text damageTakenValue;
    private RectTransform gradeRect;
    private CanvasGroup gradeGroup;
    private CanvasGroup gradeCaptionGroup;
    private AnimatedOption[] options;
    private Sequence revealSequence;
    private bool hasWon;
    private bool uiBuilt;
    private long finalDamageDealt;
    private long finalDamageTaken;

    private struct AnimatedOption
    {
        public RectTransform Rect;
        public CanvasGroup Group;
    }

    private void Awake()
    {
        MatchCombatStatistics.BeginRun();

        if (pauseMenu == null)
            pauseMenu = FindFirstObjectByType<PauseMenuController>();
        if (screenFadeTransition == null)
            screenFadeTransition = FindFirstObjectByType<ScreenFadeTransition>();

        BuildUi();
    }

    private void OnDestroy()
    {
        if (revealSequence != null && revealSequence.IsActive())
            revealSequence.Kill();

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

        hasWon = true;
        finalDamageDealt = MatchCombatStatistics.DamageDealt;
        finalDamageTaken = MatchCombatStatistics.DamageTaken;
        float averageStyleRank = StyleRankSystem.Instance != null
            ? StyleRankSystem.Instance.AverageRankDuringRun
            : 0f;
        string grade = EvaluateGrade(finalDamageDealt, finalDamageTaken, averageStyleRank);

        if (pauseMenu == null)
            pauseMenu = FindFirstObjectByType<PauseMenuController>();
        if (pauseMenu != null)
            pauseMenu.PauseForVictory();
        else
            Time.timeScale = 0f;

        if (!uiBuilt)
            BuildUi();

        displayCanvas.gameObject.SetActive(true);
        displayGroup.alpha = 1f;
        displayGroup.interactable = true;
        displayGroup.blocksRaycasts = true;
        damageDealtValue.text = "0";
        damageTakenValue.text = "0";
        gradeRect.GetComponent<TMP_Text>().text = grade;
        PlayRevealSequence();
    }

    private void BuildUi()
    {
        if (uiBuilt)
            return;

        GameObject canvasObject = new GameObject(
            "Victory Screen Canvas",
            typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler),
            typeof(GraphicRaycaster), typeof(CanvasGroup));
        displayCanvas = canvasObject.GetComponent<Canvas>();
        displayCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        displayCanvas.overrideSorting = true;
        displayCanvas.sortingOrder = 100;

        CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        displayGroup = canvasObject.GetComponent<CanvasGroup>();
        displayGroup.alpha = 0f;
        displayGroup.interactable = false;
        displayGroup.blocksRaycasts = false;

        RectTransform canvasRect = canvasObject.GetComponent<RectTransform>();
        Stretch(canvasRect);

        backgroundImage = CreateImage("Background", canvasRect, panelColor);
        Stretch(backgroundImage.rectTransform);
        backgroundImage.color = WithAlpha(panelColor, 0f);
        backgroundImage.raycastTarget = true;

        titleRect = CreateText(
            "Mission Completed", canvasRect, "Mission Completed", 86f,
            titleColor, TextAlignmentOptions.Center).rectTransform;
        SetRect(titleRect, new Vector2(0.1f, 0.77f), new Vector2(0.9f, 0.92f),
            Vector2.zero, Vector2.zero, new Vector2(0.5f, 0.5f));
        titleGroup = AddCanvasGroup(titleRect.gameObject, 0f);

        damageDealtGroup = CreateStatRow(
            canvasRect, "Damage Dealt", "Damage Dealt:", 0.54f, out damageDealtValue);
        damageTakenGroup = CreateStatRow(
            canvasRect, "Damage Taken", "Damage Taken:", 0.39f, out damageTakenValue);

        TMP_Text rankCaption = CreateText(
            "Rank Caption", canvasRect, "MISSION RANK", 30f, bodyColor,
            TextAlignmentOptions.Center);
        SetRect(rankCaption.rectTransform, new Vector2(0.68f, 0.57f), new Vector2(0.94f, 0.67f),
            Vector2.zero, Vector2.zero, new Vector2(0.5f, 0.5f));
        gradeCaptionGroup = AddCanvasGroup(rankCaption.gameObject, 0f);

        TMP_Text gradeText = CreateText(
            "Mission Rank", canvasRect, "D", 220f, gradeColor,
            TextAlignmentOptions.Center);
        gradeRect = gradeText.rectTransform;
        SetRect(gradeRect, new Vector2(0.68f, 0.30f), new Vector2(0.94f, 0.59f),
            Vector2.zero, Vector2.zero, new Vector2(0.5f, 0.5f));
        gradeGroup = AddCanvasGroup(gradeText.gameObject, 0f);
        gradeRect.localScale = Vector3.one * 1.7f;

        options = new AnimatedOption[3];
        options[0] = CreateOption(canvasRect, "Continue", "Continue", 110f, ContinueAfterVictory);
        options[1] = CreateOption(canvasRect, "Restart", "Restart", 335f, RestartLevel);
        options[2] = CreateOption(canvasRect, "Main Menu", "Main Menu", 560f, ReturnToMainMenu);

        uiBuilt = true;
    }

    private void PlayRevealSequence()
    {
        if (revealSequence != null && revealSequence.IsActive())
            revealSequence.Kill();

        backgroundImage.color = WithAlpha(panelColor, 0f);
        titleGroup.alpha = 0f;
        Vector2 titleFinalPosition = titleRect.anchoredPosition;
        titleRect.anchoredPosition = titleFinalPosition + Vector2.up * 150f;
        damageDealtGroup.alpha = 0f;
        damageTakenGroup.alpha = 0f;
        damageDealtValue.text = "0";
        damageTakenValue.text = "0";
        gradeGroup.alpha = 0f;
        gradeCaptionGroup.alpha = 0f;
        gradeRect.localScale = Vector3.one * 1.7f;
        for (int i = 0; i < options.Length; i++)
        {
            options[i].Group.alpha = 0f;
            options[i].Group.interactable = false;
            options[i].Group.blocksRaycasts = false;
            options[i].Rect.anchoredPosition = new Vector2(options[i].Rect.anchoredPosition.x, -45f);
        }

        revealSequence = DOTween.Sequence()
            .SetUpdate(true)
            .SetLink(gameObject, LinkBehaviour.KillOnDestroy);

        revealSequence.Append(backgroundImage.DOFade(backgroundOpacity, backgroundFadeDuration));
        revealSequence.Append(titleGroup.DOFade(1f, statFadeDuration))
            .Join(titleRect.DOAnchorPos(titleFinalPosition, titleFallDuration)
                .SetEase(missionFallCurve));

        revealSequence.AppendInterval(0.2f);
        revealSequence.Append(damageDealtGroup.DOFade(1f, statFadeDuration));
        AppendCount(revealSequence, damageDealtValue, finalDamageDealt);

        revealSequence.AppendInterval(0.18f);
        revealSequence.Append(damageTakenGroup.DOFade(1f, statFadeDuration));
        AppendCount(revealSequence, damageTakenValue, finalDamageTaken);

        revealSequence.AppendInterval(0.2f);
        revealSequence.Append(gradeGroup.DOFade(1f, statFadeDuration))
            .Join(gradeCaptionGroup.DOFade(1f, statFadeDuration))
            .Join(gradeRect.DOScale(Vector3.one, gradePopDuration).SetEase(gradePopCurve));

        for (int i = 0; i < options.Length; i++)
        {
            int optionIndex = i;
            CanvasGroup optionGroup = options[optionIndex].Group;
            revealSequence.AppendInterval(optionStagger);
            revealSequence.Append(optionGroup.DOFade(1f, statFadeDuration)
                    .OnStart(() =>
                    {
                        optionGroup.interactable = true;
                        optionGroup.blocksRaycasts = true;
                    }))
                .Join(options[optionIndex].Rect.DOAnchorPosY(75f, optionRiseDuration)
                    .SetEase(optionRiseCurve));
        }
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

    private CanvasGroup CreateStatRow(
        RectTransform parent, string objectName, string label, float yAnchor,
        out TMP_Text valueText)
    {
        RectTransform row = CreateRect(objectName, parent);
        SetRect(row, new Vector2(0.06f, yAnchor), new Vector2(0.61f, yAnchor + 0.12f),
            Vector2.zero, Vector2.zero, new Vector2(0.5f, 0.5f));

        TMP_Text labelText = CreateText(
            objectName + " Label", row, label, 48f, titleColor,
            TextAlignmentOptions.MidlineLeft);
        SetRect(labelText.rectTransform, new Vector2(0f, 0f), new Vector2(0.72f, 1f),
            Vector2.zero, Vector2.zero, new Vector2(0f, 0.5f));

        valueText = CreateText(
            objectName + " Value", row, "0", 58f, bodyColor,
            TextAlignmentOptions.MidlineRight);
        SetRect(valueText.rectTransform, new Vector2(0.72f, 0f), new Vector2(1f, 1f),
            Vector2.zero, Vector2.zero, new Vector2(1f, 0.5f));

        return AddCanvasGroup(row.gameObject, 0f);
    }

    private AnimatedOption CreateOption(
        RectTransform parent, string objectName, string label, float x, UnityEngine.Events.UnityAction action)
    {
        GameObject buttonObject = new GameObject(
            objectName, typeof(RectTransform), typeof(Image), typeof(Button), typeof(CanvasGroup));
        RectTransform rect = buttonObject.GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        SetRect(rect, new Vector2(0.05f, 0.08f), new Vector2(0.05f, 0.08f),
            new Vector2(210f, 74f), new Vector2(x, 0f), new Vector2(0.5f, 0.5f));
        rect.anchoredPosition = new Vector2(x, -45f);

        Image image = buttonObject.GetComponent<Image>();
        image.color = optionColor;
        Button button = buttonObject.GetComponent<Button>();
        button.targetGraphic = image;
        button.onClick.AddListener(action);

        TMP_Text text = CreateText(
            objectName + " Label", rect, label, 29f, bodyColor,
            TextAlignmentOptions.Center);
        Stretch(text.rectTransform);

        CanvasGroup group = buttonObject.GetComponent<CanvasGroup>();
        group.alpha = 0f;
        group.interactable = false;
        group.blocksRaycasts = false;
        return new AnimatedOption { Rect = rect, Group = group };
    }

    private TMP_Text CreateText(
        string objectName, Transform parent, string text, float fontSize,
        Color color, TextAlignmentOptions alignment)
    {
        GameObject textObject = new GameObject(objectName, typeof(RectTransform), typeof(TextMeshProUGUI));
        RectTransform rect = textObject.GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        TextMeshProUGUI tmp = textObject.GetComponent<TextMeshProUGUI>();
        if (fontAsset != null)
            tmp.font = fontAsset;
        else if (TMP_Settings.defaultFontAsset != null)
            tmp.font = TMP_Settings.defaultFontAsset;
        tmp.text = text;
        tmp.fontSize = fontSize;
        tmp.color = color;
        tmp.alignment = alignment;
        tmp.raycastTarget = false;
        tmp.overflowMode = TextOverflowModes.Ellipsis;
        return tmp;
    }

    private static Image CreateImage(string objectName, Transform parent, Color color)
    {
        GameObject imageObject = new GameObject(objectName, typeof(RectTransform), typeof(Image));
        imageObject.transform.SetParent(parent, false);
        Image image = imageObject.GetComponent<Image>();
        image.color = color;
        return image;
    }

    private static RectTransform CreateRect(string objectName, Transform parent)
    {
        GameObject rectObject = new GameObject(objectName, typeof(RectTransform));
        RectTransform rect = rectObject.GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        return rect;
    }

    private static CanvasGroup AddCanvasGroup(GameObject target, float alpha)
    {
        CanvasGroup group = target.AddComponent<CanvasGroup>();
        group.alpha = alpha;
        group.interactable = false;
        group.blocksRaycasts = false;
        return group;
    }

    private static void SetRect(
        RectTransform rect, Vector2 anchorMin, Vector2 anchorMax,
        Vector2 size, Vector2 position, Vector2 pivot)
    {
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        rect.sizeDelta = size;
        rect.anchoredPosition = position;
        rect.pivot = pivot;
        rect.localScale = Vector3.one;
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.anchoredPosition = Vector2.zero;
        rect.sizeDelta = Vector2.zero;
        rect.localScale = Vector3.one;
    }

    private static Color WithAlpha(Color color, float alpha)
    {
        color.a = alpha;
        return color;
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
        displayGroup.alpha = 0f;
        displayGroup.interactable = false;
        displayGroup.blocksRaycasts = false;
        for (int i = 0; i < options.Length; i++)
        {
            options[i].Group.interactable = false;
            options[i].Group.blocksRaycasts = false;
        }
        if (revealSequence != null && revealSequence.IsActive())
            revealSequence.Kill();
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
