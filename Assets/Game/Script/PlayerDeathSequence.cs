using DG.Tweening;
using FMODUnity;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

/// <summary>
/// Plays the player's death presentation from a scene object outside the Player hierarchy.
/// The gameplay root is deactivated after its visual/Animator branch is detached, so enemies
/// lose their target while the death pose remains visible above the death-screen canvas.
/// </summary>
[DisallowMultipleComponent]
public sealed class PlayerDeathSequence : MonoBehaviour
{
    private const string DeathTriggerName = "IsDead";

    [Header("Player")]
    [SerializeField] private Health playerHealth;
    [SerializeField] private GameObject playerRoot;
    [SerializeField] private Animator playerAnimator;
    [Tooltip("Gán object visual cao nhất dưới Player, thường là Kade. Script sẽ tách nó ra để giữ hình chết sau khi tắt Player.")]
    [SerializeField] private Transform playerVisualRoot;
    [SerializeField, Min(1)] private int detachedVisualSortingOrder = 100;
    [SerializeField, Range(0, 31)] private int detachedVisualLayer = 0;

    [Header("Death Screen UI")]
    [SerializeField] private Canvas deathCanvas;
    [SerializeField] private Image blackBackground;
    [SerializeField] private TMP_Text youDiedText;
    [SerializeField] private TMP_Text restartButtonText;
    [SerializeField] private TMP_Text mainMenuButtonText;
    [Tooltip("HUD gameplay cần ẩn sau khi chết, ví dụ UI/HUD.")]
    [SerializeField] private GameObject gameplayHud;
    [SerializeField] private int deathCanvasSortingOrder = 10;

    [Header("Death Audio")]
    [Tooltip("StudioEventEmitter của nhạc gameplay. Stop() dùng Allow Fadeout đã bật trên emitter.")]
    [SerializeField] private StudioEventEmitter currentBgmEmitter;
    [SerializeField] private EventReference deathSoundOne;
    [SerializeField] private EventReference deathSoundTwo;

    [Header("DOTween Sequence")]
    [SerializeField, Min(0f)] private float backgroundFadeDuration = 0.65f;
    [SerializeField, Min(0f)] private float titleFallDuration = 0.75f;
    [SerializeField, Min(0f)] private float buttonsDelay = 0.1f;
    [SerializeField, Min(0f)] private float buttonsFadeDuration = 0.4f;
    [SerializeField, Min(0f)] private float titleStartPadding = 40f;
    [Tooltip("Đồ thị tiến độ rơi. Giá trị vượt quá 1 tạo độ nảy nhẹ trước khi chữ dừng lại.")]
    [SerializeField] private AnimationCurve titleFallCurve = new AnimationCurve(
        new Keyframe(0f, 0f, 0f, 2.8f),
        new Keyframe(0.72f, 1.06f, 0.25f, -0.8f),
        new Keyframe(0.88f, 0.97f, -0.15f, 0.45f),
        new Keyframe(1f, 1f, 0f, 0f));

    private CanvasGroup titleGroup;
    private CanvasGroup restartButtonGroup;
    private CanvasGroup mainMenuButtonGroup;
    private Sequence deathSequence;
    private bool sequenceStarted;

    private void Awake()
    {
        ResolvePlayerReferences();
        ResolveUiReferences();
        PrepareUiForDeath();
    }

    private void OnEnable()
    {
        if (playerHealth == null)
        {
            return;
        }

        playerHealth.Died += HandlePlayerDied;
        if (playerHealth.IsDead)
        {
            HandlePlayerDied(playerHealth, null);
        }
    }

    private void OnDisable()
    {
        if (playerHealth != null)
        {
            playerHealth.Died -= HandlePlayerDied;
        }

        KillDeathSequence();
    }

    private void ResolvePlayerReferences()
    {
        if (playerRoot == null && playerHealth != null)
        {
            playerRoot = playerHealth.gameObject;
        }

        if (playerRoot == null)
        {
            playerRoot = GameObject.Find("Player");
        }

        if (playerHealth == null && playerRoot != null)
        {
            playerHealth = playerRoot.GetComponent<Health>();
        }

        if (playerAnimator == null && playerRoot != null)
        {
            playerAnimator = playerRoot.GetComponentInChildren<Animator>(true);
        }

        if (playerVisualRoot == null && playerAnimator != null && playerRoot != null)
        {
            playerVisualRoot = playerAnimator.transform;
            while (playerVisualRoot.parent != null &&
                   playerVisualRoot.parent != playerRoot.transform)
            {
                playerVisualRoot = playerVisualRoot.parent;
            }
        }

        if (gameplayHud == null)
        {
            gameplayHud = GameObject.Find("UI/HUD");
        }
    }

    private void ResolveUiReferences()
    {
        if (deathCanvas == null)
        {
            deathCanvas = GetComponent<Canvas>();
        }

        Transform uiRoot = deathCanvas != null ? deathCanvas.transform : transform;

        if (blackBackground == null)
        {
            Image[] images = uiRoot.GetComponentsInChildren<Image>(true);
            float largestArea = -1f;
            foreach (Image image in images)
            {
                if (image == null || image.transform == uiRoot)
                {
                    continue;
                }

                Rect rect = image.rectTransform.rect;
                float area = rect.width * rect.height;
                if (area > largestArea)
                {
                    largestArea = area;
                    blackBackground = image;
                }
            }
        }

        TMP_Text[] texts = uiRoot.GetComponentsInChildren<TMP_Text>(true);
        if (youDiedText == null)
        {
            youDiedText = FindText(texts, "YOU DIED");
        }

        if (restartButtonText == null)
        {
            restartButtonText = FindText(texts, "Restart");
        }

        if (mainMenuButtonText == null)
        {
            mainMenuButtonText = FindText(texts, "Main Menu");
        }

        titleGroup = GetOrAddCanvasGroup(FindVisualRoot(youDiedText));
        restartButtonGroup = GetOrAddCanvasGroup(FindVisualRoot(restartButtonText));
        mainMenuButtonGroup = GetOrAddCanvasGroup(FindVisualRoot(mainMenuButtonText));
    }

    private static TMP_Text FindText(TMP_Text[] texts, string expectedText)
    {
        foreach (TMP_Text text in texts)
        {
            if (text != null && string.Equals(text.text.Trim(), expectedText))
            {
                return text;
            }
        }

        return null;
    }

    private static Transform FindVisualRoot(TMP_Text text)
    {
        if (text == null)
        {
            return null;
        }

        Button button = text.GetComponentInParent<Button>(true);
        return button != null ? button.transform : text.transform;
    }

    private static CanvasGroup GetOrAddCanvasGroup(Transform target)
    {
        if (target == null)
        {
            return null;
        }

        CanvasGroup group = target.GetComponent<CanvasGroup>();
        return group != null ? group : target.gameObject.AddComponent<CanvasGroup>();
    }

    private void PrepareUiForDeath()
    {
        if (deathCanvas != null)
        {
            deathCanvas.overrideSorting = true;
            deathCanvas.sortingOrder = deathCanvasSortingOrder;
            if (deathCanvas.renderMode == RenderMode.ScreenSpaceCamera &&
                deathCanvas.worldCamera == null)
            {
                deathCanvas.worldCamera = Camera.main;
            }
        }

        if (blackBackground != null)
        {
            blackBackground.gameObject.SetActive(true);
            blackBackground.raycastTarget = false;
            RectTransform backgroundRect = blackBackground.rectTransform;
            backgroundRect.anchorMin = Vector2.zero;
            backgroundRect.anchorMax = Vector2.one;
            backgroundRect.offsetMin = Vector2.zero;
            backgroundRect.offsetMax = Vector2.zero;
            Color color = Color.black;
            color.a = 0f;
            blackBackground.color = color;
        }

        SetGroupVisible(titleGroup, false);
        SetGroupVisible(restartButtonGroup, false);
        SetGroupVisible(mainMenuButtonGroup, false);
    }

    private void HandlePlayerDied(Health deadHealth, HitInfo fatalHitInfo)
    {
        if (sequenceStarted)
        {
            return;
        }

        sequenceStarted = true;

        if (playerRoot == null && deadHealth != null)
        {
            playerRoot = deadHealth.gameObject;
        }

        if (playerAnimator == null && playerRoot != null)
        {
            playerAnimator = playerRoot.GetComponentInChildren<Animator>(true);
        }

        if (playerAnimator != null)
        {
            if (HasAnimatorTrigger(playerAnimator, DeathTriggerName))
            {
                playerAnimator.SetTrigger(DeathTriggerName);
            }
            else
            {
                Debug.LogError(
                    $"PlayerDeathSequence: Animator không có Trigger '{DeathTriggerName}'.",
                    playerAnimator);
            }
        }

        StopCurrentBgm();
        PlayDeathSounds();

        DetachDeathVisual();

        // Move both the UI and manager out if either was placed under Player.
        if (playerRoot != null && deathCanvas != null &&
            deathCanvas.transform.IsChildOf(playerRoot.transform))
        {
            deathCanvas.transform.SetParent(null, true);
        }

        if (playerRoot != null && transform.IsChildOf(playerRoot.transform))
        {
            transform.SetParent(null, true);
        }

        if (gameplayHud != null)
        {
            gameplayHud.SetActive(false);
        }

        if (playerRoot != null)
        {
            playerRoot.SetActive(false);
        }

        PlayDeathUiSequence();
    }

    private void StopCurrentBgm()
    {
        if (currentBgmEmitter == null)
        {
            currentBgmEmitter = FindCurrentBgmEmitter();
        }

        if (currentBgmEmitter != null)
        {
            currentBgmEmitter.Stop();
        }
        else
        {
            Debug.LogWarning(
                "PlayerDeathSequence: Không tìm thấy StudioEventEmitter BGM. Gán emitter vào Current Bgm Emitter.",
                this);
        }

        // If a breakable has replaced the regular BGM, stop that FMOD instance as well.
        BreakableBgmController.StopReplacementBgm();
    }

    private static StudioEventEmitter FindCurrentBgmEmitter()
    {
        StudioEventEmitter[] emitters = FindObjectsByType<StudioEventEmitter>(FindObjectsSortMode.None);
        foreach (StudioEventEmitter emitter in emitters)
        {
            if (emitter == null)
            {
                continue;
            }

            if (emitter.gameObject.name == "BGM")
            {
                return emitter;
            }

#if UNITY_EDITOR
            if (emitter.EventReference.Path == "event:/BGM Start")
            {
                return emitter;
            }
#endif
        }

        return null;
    }

    private void PlayDeathSounds()
    {
        Vector3 position = playerRoot != null ? playerRoot.transform.position : transform.position;
        PlayDeathSound(deathSoundOne, position);
        PlayDeathSound(deathSoundTwo, position);
    }

    private void PlayDeathSound(EventReference sound, Vector3 position)
    {
        if (!sound.IsNull)
        {
            RuntimeManager.PlayOneShot(sound, position);
        }
    }

    private void DetachDeathVisual()
    {
        if (playerRoot == null)
        {
            return;
        }

        if (playerVisualRoot == null && playerAnimator != null)
        {
            playerVisualRoot = playerAnimator.transform;
            while (playerVisualRoot.parent != null &&
                   playerVisualRoot.parent != playerRoot.transform)
            {
                playerVisualRoot = playerVisualRoot.parent;
            }
        }

        if (playerVisualRoot == null || playerVisualRoot == playerRoot.transform ||
            !playerVisualRoot.IsChildOf(playerRoot.transform))
        {
            Debug.LogWarning(
                "PlayerDeathSequence: Gán Player Visual Root (ví dụ Kade) để giữ sprite chết khi tắt Player.",
                this);
            return;
        }

        playerVisualRoot.SetParent(null, true);
        SetLayerRecursively(playerVisualRoot, detachedVisualLayer);

        Collider2D[] colliders = playerVisualRoot.GetComponentsInChildren<Collider2D>(true);
        foreach (Collider2D collider in colliders)
        {
            if (collider != null)
            {
                collider.enabled = false;
            }
        }

        Rigidbody2D[] rigidbodies = playerVisualRoot.GetComponentsInChildren<Rigidbody2D>(true);
        foreach (Rigidbody2D body in rigidbodies)
        {
            if (body != null)
            {
                body.simulated = false;
            }
        }

        ApplyDeathVisualSorting(playerVisualRoot);
    }

    private void ApplyDeathVisualSorting(Transform visualRoot)
    {
        int sortingLayer = deathCanvas != null ? deathCanvas.sortingLayerID : 0;
        SortingGroup[] sortingGroups = visualRoot.GetComponentsInChildren<SortingGroup>(true);
        if (sortingGroups.Length > 0)
        {
            foreach (SortingGroup group in sortingGroups)
            {
                if (group == null)
                {
                    continue;
                }

                group.sortingLayerID = sortingLayer;
                group.sortingOrder = Mathf.Max(group.sortingOrder, detachedVisualSortingOrder);
            }
        }

        SpriteRenderer[] renderers = visualRoot.GetComponentsInChildren<SpriteRenderer>(true);
        foreach (SpriteRenderer renderer in renderers)
        {
            if (renderer == null)
            {
                continue;
            }

            renderer.sortingLayerID = sortingLayer;
            renderer.sortingOrder = Mathf.Max(renderer.sortingOrder, detachedVisualSortingOrder);
        }
    }

    private static void SetLayerRecursively(Transform root, int layer)
    {
        root.gameObject.layer = layer;
        foreach (Transform child in root)
        {
            SetLayerRecursively(child, layer);
        }
    }

    private static bool HasAnimatorTrigger(Animator animator, string parameterName)
    {
        foreach (AnimatorControllerParameter parameter in animator.parameters)
        {
            if (parameter.type == AnimatorControllerParameterType.Trigger &&
                parameter.name == parameterName)
            {
                return true;
            }
        }

        return false;
    }

    private void PlayDeathUiSequence()
    {
        if (deathCanvas != null && deathCanvas.renderMode == RenderMode.ScreenSpaceOverlay)
        {
            Debug.LogWarning(
                "PlayerDeathSequence: Đặt Death Canvas thành Screen Space - Camera để sprite Player có thể render trên nền UI.",
                this);
        }

        if (blackBackground != null)
        {
            blackBackground.gameObject.SetActive(true);
            Color color = Color.black;
            color.a = 0f;
            blackBackground.color = color;
        }

        if (youDiedText != null)
        {
            youDiedText.gameObject.SetActive(true);
        }

        deathSequence = DOTween.Sequence()
            .SetUpdate(true)
            .SetLink(gameObject, LinkBehaviour.KillOnDestroy);

        if (blackBackground != null)
        {
            deathSequence.Append(
                blackBackground.DOFade(1f, backgroundFadeDuration)
                    .SetEase(Ease.InOutSine));
        }

        if (youDiedText != null && titleGroup != null)
        {
            RectTransform titleRect = youDiedText.rectTransform;
            Vector2 endPosition = titleRect.anchoredPosition;
            RectTransform canvasRect = deathCanvas != null
                ? deathCanvas.transform as RectTransform
                : titleRect.parent as RectTransform;
            float canvasHeight = canvasRect != null ? canvasRect.rect.height : Screen.height;
            Vector2 startPosition = endPosition + Vector2.up *
                (canvasHeight * 0.5f + titleRect.rect.height * 0.5f + titleStartPadding);

            deathSequence.AppendCallback(() =>
            {
                titleGroup.alpha = 1f;
                titleRect.anchoredPosition = startPosition;
            });
            deathSequence.Append(
                titleRect.DOAnchorPos(endPosition, titleFallDuration)
                    .SetEase(titleFallCurve));
        }

        if (buttonsDelay > 0f)
        {
            deathSequence.AppendInterval(buttonsDelay);
        }

        bool hasRestartButton = restartButtonGroup != null;
        bool hasMainMenuButton = mainMenuButtonGroup != null;
        if (hasRestartButton)
        {
            deathSequence.Append(
                restartButtonGroup.DOFade(1f, buttonsFadeDuration)
                    .SetEase(Ease.OutSine));
        }

        if (hasMainMenuButton)
        {
            Tween mainMenuFade = mainMenuButtonGroup.DOFade(1f, buttonsFadeDuration)
                .SetEase(Ease.OutSine);
            if (hasRestartButton)
            {
                deathSequence.Join(mainMenuFade);
            }
            else
            {
                deathSequence.Append(mainMenuFade);
            }
        }

        deathSequence.AppendCallback(EnableDeathButtons);
    }

    private void EnableDeathButtons()
    {
        EnableGroupInteraction(restartButtonGroup);
        EnableGroupInteraction(mainMenuButtonGroup);
    }

    private static void SetGroupVisible(CanvasGroup group, bool visible)
    {
        if (group == null)
        {
            return;
        }

        group.alpha = visible ? 1f : 0f;
        group.interactable = visible;
        group.blocksRaycasts = visible;
    }

    private static void EnableGroupInteraction(CanvasGroup group)
    {
        if (group == null)
        {
            return;
        }

        group.alpha = 1f;
        group.interactable = true;
        group.blocksRaycasts = true;
    }

    private void KillDeathSequence()
    {
        if (deathSequence != null && deathSequence.IsActive())
        {
            deathSequence.Kill();
        }

        deathSequence = null;
    }

    private void OnValidate()
    {
        backgroundFadeDuration = Mathf.Max(0f, backgroundFadeDuration);
        titleFallDuration = Mathf.Max(0f, titleFallDuration);
        buttonsDelay = Mathf.Max(0f, buttonsDelay);
        buttonsFadeDuration = Mathf.Max(0f, buttonsFadeDuration);
        detachedVisualSortingOrder = Mathf.Max(1, detachedVisualSortingOrder);
    }
}
