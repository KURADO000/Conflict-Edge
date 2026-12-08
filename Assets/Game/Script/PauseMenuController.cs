using System.Collections.Generic;
using DG.Tweening;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Toggles the pause panel from the Player/Pause input action and pauses gameplay.
/// </summary>
public class PauseMenuController : MonoBehaviour
{
    [SerializeField] private GameObject pausePanel;
    [SerializeField] private GameObject optionsPanel;
    [SerializeField] private PlayerInput playerInput;
    [SerializeField] private ScreenFadeTransition screenFadeTransition;
    [SerializeField] private FMODUnity.EventReference escapeSound;
    [SerializeField] private FMODUnity.EventReference pauseSnapshot;

    private InputAction pauseAction;
    private FMOD.Studio.EventInstance pauseSnapshotInstance;
    private bool isPaused;
    private bool isVictoryPaused;
    private readonly List<InputAction> actionsToRestore = new List<InputAction>();

    private void Awake()
    {
        if (pausePanel != null)
            pausePanel.SetActive(false);
        if (optionsPanel != null)
            optionsPanel.SetActive(false);
    }

    private void Start()
    {
        if (playerInput == null)
        {
            Debug.LogError("Assign the Gameplay PlayerInput to PauseMenuController.", this);
            return;
        }

        pauseAction = playerInput.actions.FindAction("Player/Pause", false);
        if (pauseAction == null)
        {
            Debug.LogError("Could not find the Player/Pause action in the assigned Input Actions asset.", this);
            return;
        }

        // PlayerInput owns enabling the action map; this script only listens to it.
        pauseAction.performed += OnPausePerformed;
    }

    private void OnDestroy()
    {
        if (pauseAction != null)
            pauseAction.performed -= OnPausePerformed;

        if (isPaused)
        {
            RestoreGameplayActions();
            Time.timeScale = 1f;
            SetSfxAudioPaused(false);
            StopPauseSnapshot();
            if (isVictoryPaused)
                DOTween.PlayAll();
        }
    }

    private void OnPausePerformed(InputAction.CallbackContext context)
    {
        if (isVictoryPaused)
            return;

        if (!escapeSound.IsNull)
            FMODUnity.RuntimeManager.PlayOneShot(escapeSound);

        if (isPaused && optionsPanel != null && optionsPanel.activeSelf)
        {
            ReturnToPauseMenu();
            return;
        }

        TogglePause();
    }

    public void TogglePause()
    {
        if (isVictoryPaused)
            return;

        if (isPaused)
            ResumeGame();
        else
            PauseGame();
    }

    public void PauseGame()
    {
        PauseGameInternal(true);
    }

    /// <summary>Pauses gameplay for the victory screen without showing the regular pause panel.</summary>
    public void PauseForVictory()
    {
        if (isVictoryPaused)
            return;

        isVictoryPaused = true;
        DOTween.PauseAll();
        PauseGameInternal(false);
    }

    /// <summary>Resumes gameplay after the Continue option on the victory screen.</summary>
    public void ResumeFromVictory()
    {
        if (!isVictoryPaused)
            return;

        isVictoryPaused = false;
        ResumeGame();
        DOTween.PlayAll();
    }

    private void PauseGameInternal(bool showPausePanel)
    {
        if (isPaused)
        {
            if (!showPausePanel && pausePanel != null)
                pausePanel.SetActive(false);
            return;
        }

        isPaused = true;
        DisableGameplayActions();

        if (optionsPanel != null)
            optionsPanel.SetActive(false);
        if (pausePanel != null)
            pausePanel.SetActive(showPausePanel);

        Time.timeScale = 0f;
        SetSfxAudioPaused(true);
        StartPauseSnapshot();
    }

    public void ResumeGame()
    {
        if (!isPaused)
            return;

        isPaused = false;
        isVictoryPaused = false;
        if (pausePanel != null)
            pausePanel.SetActive(false);
        if (optionsPanel != null)
            optionsPanel.SetActive(false);

        RestoreGameplayActions();
        Time.timeScale = 1f;
        SetSfxAudioPaused(false);
        StopPauseSnapshot();
    }

    public void OpenOptions()
    {
        if (!isPaused)
            return;

        if (pausePanel != null)
            pausePanel.SetActive(false);
        if (optionsPanel != null)
            optionsPanel.SetActive(true);
    }

    public void ReturnToPauseMenu()
    {
        if (optionsPanel != null)
            optionsPanel.SetActive(false);
        if (pausePanel != null)
            pausePanel.SetActive(true);
    }

    public void RestartGame()
    {
        if (screenFadeTransition == null)
        {
            Debug.LogError("Assign the Gameplay ScreenFadeTransition to PauseMenuController.", this);
            return;
        }

        screenFadeTransition.RestartCurrentScene();
    }

    public void ReturnToMainMenu()
    {
        if (screenFadeTransition == null)
        {
            Debug.LogError("Assign the Gameplay ScreenFadeTransition to PauseMenuController.", this);
            return;
        }

        screenFadeTransition.LoadMainMenu();
    }

    private void DisableGameplayActions()
    {
        if (playerInput == null || pauseAction == null)
            return;

        InputActionMap playerMap = playerInput.actions.FindActionMap("Player", false);
        if (playerMap == null)
            return;

        actionsToRestore.Clear();
        foreach (InputAction action in playerMap.actions)
        {
            if (action == pauseAction || !action.enabled)
                continue;

            action.Disable();
            actionsToRestore.Add(action);
        }
    }

    private void RestoreGameplayActions()
    {
        foreach (InputAction action in actionsToRestore)
        {
            if (action != null && !action.enabled)
                action.Enable();
        }

        actionsToRestore.Clear();
    }

    private void StartPauseSnapshot()
    {
        if (pauseSnapshot.IsNull)
        {
            Debug.LogWarning("Assign the FMOD Pause snapshot to PauseMenuController.", this);
            return;
        }

        pauseSnapshotInstance = FMODUnity.RuntimeManager.CreateInstance(pauseSnapshot);
        if (!pauseSnapshotInstance.isValid())
        {
            Debug.LogError("Could not create the FMOD Pause snapshot. Check that its bank is loaded.", this);
            return;
        }

        pauseSnapshotInstance.start();
    }

    private void StopPauseSnapshot()
    {
        if (!pauseSnapshotInstance.isValid())
            return;

        pauseSnapshotInstance.stop(FMOD.Studio.STOP_MODE.ALLOWFADEOUT);
        pauseSnapshotInstance.release();
        pauseSnapshotInstance.clearHandle();
    }

    private static void SetSfxAudioPaused(bool paused)
    {
        SetBusPaused("bus:/SFX", paused);
    }

    private static void SetBusPaused(string busPath, bool paused)
    {
        try
        {
            FMODUnity.RuntimeManager.GetBus(busPath).setPaused(paused);
        }
        catch (FMODUnity.BusNotFoundException)
        {
            Debug.LogError($"FMOD bus '{busPath}' was not found. Check the bus path in FMOD Studio.");
        }
    }
}
