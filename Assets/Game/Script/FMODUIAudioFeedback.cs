using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// Plays the same hover sound for pointer hover and keyboard/gamepad selection.
/// Click sounds are intentionally left to each Button's On Click event.
/// </summary>
public class FMODUIAudioFeedback : MonoBehaviour,
    IPointerEnterHandler,
    ISelectHandler
{
    [SerializeField] private bool playHoverSound = true;

    public void OnPointerEnter(PointerEventData eventData)
    {
        if (playHoverSound)
            FMODUISounds.Instance?.PlayHover();
    }

    public void OnSelect(BaseEventData eventData)
    {
        if (playHoverSound)
            FMODUISounds.Instance?.PlayHover();
    }
}
