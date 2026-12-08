using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Keeps Music/SFX slider values in memory for the current Play session and
/// applies them to FMOD buses in whichever scene is currently loaded.
/// </summary>
public class SessionFMODAudioSettings : MonoBehaviour
{
    [SerializeField] private Slider musicSlider;
    [SerializeField] private Slider sfxSlider;
    [SerializeField] private string musicBusPath = "bus:/Music";
    [SerializeField] private string sfxBusPath = "bus:/SFX";
    [SerializeField] private string uiBusPath = "bus:/UI";

    private static float musicVolume = 0.8f;
    private static float sfxVolume = 0.8f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetForNewPlaySession()
    {
        musicVolume = 0.8f;
        sfxVolume = 0.8f;
    }

    private void Start()
    {
        if (musicSlider != null)
        {
            musicSlider.SetValueWithoutNotify(ToSliderValue(musicVolume, musicSlider));
            musicSlider.onValueChanged.AddListener(SetMusicVolume);
        }

        if (sfxSlider != null)
        {
            sfxSlider.SetValueWithoutNotify(ToSliderValue(sfxVolume, sfxSlider));
            sfxSlider.onValueChanged.AddListener(SetSfxVolume);
        }

        ApplyBusVolume(musicBusPath, musicVolume);
        ApplyBusVolume(sfxBusPath, sfxVolume);
        ApplyBusVolume(uiBusPath, sfxVolume);
    }

    private void OnDestroy()
    {
        if (musicSlider != null)
            musicSlider.onValueChanged.RemoveListener(SetMusicVolume);
        if (sfxSlider != null)
            sfxSlider.onValueChanged.RemoveListener(SetSfxVolume);
    }

    private void SetMusicVolume(float value)
    {
        musicVolume = Normalize(value, musicSlider);
        ApplyBusVolume(musicBusPath, musicVolume);
    }

    private void SetSfxVolume(float value)
    {
        sfxVolume = Normalize(value, sfxSlider);
        ApplyBusVolume(sfxBusPath, sfxVolume);
        ApplyBusVolume(uiBusPath, sfxVolume);
    }

    private static float Normalize(float value, Slider slider)
    {
        if (slider == null || slider.maxValue <= slider.minValue)
            return Mathf.Clamp01(value);
        return Mathf.InverseLerp(slider.minValue, slider.maxValue, value);
    }

    private static float ToSliderValue(float normalized, Slider slider)
    {
        return Mathf.Lerp(slider.minValue, slider.maxValue, normalized);
    }

    private void ApplyBusVolume(string path, float volume)
    {
        if (string.IsNullOrWhiteSpace(path))
            return;

        try
        {
            FMODUnity.RuntimeManager.GetBus(path).setVolume(volume);
        }
        catch (FMODUnity.BusNotFoundException)
        {
            Debug.LogError($"FMOD bus '{path}' was not found. Set the correct bus path on SessionFMODAudioSettings.", this);
        }
    }
}
