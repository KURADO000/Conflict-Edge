using UnityEngine;
using FMODUnity;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;

/// <summary>
/// Opens the Options panel over the main menu and optionally connects
/// the Music slider to the menu FMOD event volume.
/// </summary>
public class MainMenuUIController : MonoBehaviour
{
    [Header("Options panel")]
    [SerializeField] private GameObject optionsPanel;

    [Header("Optional menu music volume control")]
    [SerializeField] private EventReference menuMusicEvent;
    [Header("Options close sound")]
    [SerializeField] private EventReference escapeOptionsSound;

    private FMOD.Studio.EventInstance musicInstance;
    private InputAction cancelAction;

    private void Awake()
    {
        if (optionsPanel != null)
            optionsPanel.SetActive(false);
    }

    private void Start()
    {
        InputSystemUIInputModule uiInputModule =
            EventSystem.current != null
                ? EventSystem.current.currentInputModule as InputSystemUIInputModule
                : null;

        if (uiInputModule != null && uiInputModule.cancel != null)
        {
            cancelAction = uiInputModule.cancel.action;
            if (cancelAction != null)
                cancelAction.performed += OnUICancelPerformed;
        }

        if (menuMusicEvent.IsNull)
            return;

        musicInstance = RuntimeManager.CreateInstance(menuMusicEvent);
        if (!musicInstance.isValid())
        {
            Debug.LogError("FMOD could not create the Main Menu music event. Check that its bank is loaded.", this);
            return;
        }

        musicInstance.setVolume(1f);
        musicInstance.start();
    }

    private void OnDestroy()
    {
        if (cancelAction != null)
            cancelAction.performed -= OnUICancelPerformed;

        StopMenuMusic();
    }

    private void OnUICancelPerformed(InputAction.CallbackContext context)
    {
        if (optionsPanel != null && optionsPanel.activeSelf)
            CloseOptionsWithEscapeSound();
    }

    private void Update()
    {
        if (optionsPanel == null || !optionsPanel.activeSelf || Keyboard.current == null)
            return;

        if (Keyboard.current.escapeKey.wasPressedThisFrame)
            CloseOptionsWithEscapeSound();
    }

    private void CloseOptionsWithEscapeSound()
    {
        if (optionsPanel == null || !optionsPanel.activeSelf)
            return;

        CloseOptions();
        if (!escapeOptionsSound.IsNull)
            RuntimeManager.PlayOneShot(escapeOptionsSound);
    }

    public void StopMenuMusic()
    {
        if (musicInstance.isValid())
        {
            musicInstance.stop(FMOD.Studio.STOP_MODE.ALLOWFADEOUT);
            musicInstance.release();
            musicInstance.clearHandle();
        }
    }

    public void OpenOptions()
    {
        if (optionsPanel != null)
            optionsPanel.SetActive(true);
    }

    public void CloseOptions()
    {
        if (optionsPanel != null)
            optionsPanel.SetActive(false);
    }

    public void ToggleOptions()
    {
        if (optionsPanel != null)
            optionsPanel.SetActive(!optionsPanel.activeSelf);
    }

}
