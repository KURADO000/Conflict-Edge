using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Fades from black when the scene opens, then fades to black before loading
/// the next scene. Put this component on the full-screen black UI image.
/// </summary>
public class ScreenFadeTransition : MonoBehaviour
{
    [SerializeField] private CanvasGroup fadeCanvasGroup;
    [SerializeField, Min(0f)] private float fadeDuration = 0.8f;
    [SerializeField, Min(0f)] private float initialFadeDelay = 0f;
    [SerializeField] private string sceneToLoad = "SampleScene";
    [SerializeField] private MainMenuUIController menuMusicController;

    private bool isTransitioning;

    private void Awake()
    {
        if (fadeCanvasGroup == null)
            fadeCanvasGroup = GetComponent<CanvasGroup>();

        if (fadeCanvasGroup == null)
        {
            Debug.LogError("ScreenFadeTransition needs a CanvasGroup on the black screen object.", this);
            enabled = false;
            return;
        }

        // Start fully black so the scene is hidden before the first rendered frame.
        fadeCanvasGroup.alpha = 1f;
        fadeCanvasGroup.interactable = true;
        fadeCanvasGroup.blocksRaycasts = true;
    }

    private IEnumerator Start()
    {
        // Runs in both Main Menu and the gameplay scene, revealing each scene.
        if (initialFadeDelay > 0f)
            yield return new WaitForSecondsRealtime(initialFadeDelay);

        yield return FadeTo(0f);
    }

    /// <summary>Connect this method to the Play button's On Click event.</summary>
    public void OnPlay()
    {
        BeginTransition(sceneToLoad);
    }

    public void RestartCurrentScene()
    {
        BeginTransition(SceneManager.GetActiveScene().name);
    }

    public void LoadMainMenu()
    {
        BeginTransition("Main Menu");
    }

    private void BeginTransition(string targetScene)
    {
        if (!isTransitioning)
            StartCoroutine(LoadSceneWithFade(targetScene));
    }

    private IEnumerator LoadSceneWithFade(string targetScene)
    {
        isTransitioning = true;

        if (string.IsNullOrWhiteSpace(targetScene))
        {
            Debug.LogError("The target scene name is empty.", this);
            isTransitioning = false;
            yield break;
        }

        if (menuMusicController != null)
            menuMusicController.StopMenuMusic();

        yield return FadeTo(1f);
        SceneManager.LoadScene(targetScene);
    }

    private IEnumerator FadeTo(float targetAlpha)
    {
        fadeCanvasGroup.blocksRaycasts = true;
        fadeCanvasGroup.interactable = true;

        float startAlpha = fadeCanvasGroup.alpha;
        float elapsed = 0f;

        if (fadeDuration <= 0f)
        {
            fadeCanvasGroup.alpha = targetAlpha;
        }
        else
        {
            while (elapsed < fadeDuration)
            {
                elapsed += Time.unscaledDeltaTime;
                float progress = Mathf.Clamp01(elapsed / fadeDuration);
                fadeCanvasGroup.alpha = Mathf.Lerp(startAlpha, targetAlpha, progress);
                yield return null;
            }

            fadeCanvasGroup.alpha = targetAlpha;
        }

        bool keepBlocking = targetAlpha > 0.01f;
        fadeCanvasGroup.blocksRaycasts = keepBlocking;
        fadeCanvasGroup.interactable = keepBlocking;
    }
}
