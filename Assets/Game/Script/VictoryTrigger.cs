using UnityEngine;

/// <summary>
/// Put this on the goal's 2D trigger collider. The player's PlayerMovement component
/// is used as the preferred identity check; the Player tag is also accepted.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Collider2D))]
public sealed class VictoryTrigger : MonoBehaviour
{
    [SerializeField] private VictoryScreenController victoryScreen;
    [SerializeField] private string playerTag = "Player";

    private bool hasTriggered;

    private void Reset()
    {
        Collider2D targetCollider = GetComponent<Collider2D>();
        if (targetCollider != null)
            targetCollider.isTrigger = true;
    }

    private void Awake()
    {
        if (victoryScreen == null)
            victoryScreen = FindFirstObjectByType<VictoryScreenController>();

        Collider2D targetCollider = GetComponent<Collider2D>();
        if (targetCollider != null && !targetCollider.isTrigger)
        {
            Debug.LogWarning("VictoryTrigger needs its Collider2D set to Is Trigger.", this);
        }
    }

    private void OnTriggerEnter2D(Collider2D other)
    {
        if (hasTriggered || other == null || !IsPlayer(other))
            return;

        if (victoryScreen == null)
            victoryScreen = FindFirstObjectByType<VictoryScreenController>();
        if (victoryScreen == null)
        {
            Debug.LogError("VictoryTrigger could not find a VictoryScreenController.", this);
            return;
        }

        hasTriggered = true;
        victoryScreen.ShowVictory();
    }

    private bool IsPlayer(Collider2D other)
    {
        if (other.GetComponentInParent<PlayerMovement>() != null)
            return true;

        return !string.IsNullOrWhiteSpace(playerTag) && other.CompareTag(playerTag);
    }
}
