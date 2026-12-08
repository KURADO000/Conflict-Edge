using UnityEngine;
using FMODUnity;

/// <summary>
/// Central collection of FMOD events used by Unity UI.
/// Place one in each scene that has UI.
/// </summary>
public class FMODUISounds : MonoBehaviour
{
    public static FMODUISounds Instance { get; private set; }

    [Header("Assign FMOD UI events")]
    [SerializeField] private EventReference hoverEvent;
    [SerializeField] private EventReference confirm1Event;
    [SerializeField] private EventReference confirm2Event;
    [SerializeField] private EventReference playEvent;

    private void Awake()
    {
        Instance = this;
    }

    private void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }

    public void PlayHover() => Play(hoverEvent);
    public void PlayConfirm1() => Play(confirm1Event);
    public void PlayConfirm2() => Play(confirm2Event);
    public void PlayPlay() => Play(playEvent);

    private static void Play(EventReference sound)
    {
        if (!sound.IsNull)
            RuntimeManager.PlayOneShot(sound);
    }
}
