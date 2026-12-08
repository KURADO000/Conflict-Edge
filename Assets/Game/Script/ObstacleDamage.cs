using System.Collections.Generic;
using UnityEngine;

/// <summary>Damages the Player on contact and starts the shared damage-invulnerability window.</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Collider2D))]
public sealed class ObstacleDamage : MonoBehaviour
{
    [Header("Damage")]
    [SerializeField, Min(1)] private int damage = 10;

    [Header("Player Invulnerability")]
    [Tooltip("Thời gian Player miễn mọi sát thương, gồm obstacle và enemy, sau khi trúng obstacle này.")]
    [SerializeField, Min(0.01f)] private float immunityDuration = 1f;
    [Tooltip("Số lần chớp hoàn chỉnh mỗi giây trong thời gian miễn nhiễm.")]
    [SerializeField, Min(0.1f)] private float blinkFrequencyHz = 8f;

    private Collider2D obstacleCollider;
    private readonly List<Collider2D> overlappingColliders = new List<Collider2D>(4);

    private void Awake()
    {
        obstacleCollider = GetComponent<Collider2D>();
    }

    private void Update()
    {
        // Poll active contacts as well as using physics callbacks. This still retries
        // after invulnerability expires when a resting Rigidbody2D stops sending Stay.
        for (int i = overlappingColliders.Count - 1; i >= 0; i--)
        {
            Collider2D other = overlappingColliders[i];
            if (other == null || !other.enabled || !other.gameObject.activeInHierarchy)
            {
                overlappingColliders.RemoveAt(i);
                continue;
            }

            TryDamagePlayer(other);
        }
    }

    private void OnCollisionEnter2D(Collision2D collision)
    {
        if (collision != null)
        {
            TrackContact(collision.collider);
            TryDamagePlayer(collision.collider);
        }
    }

    private void OnCollisionStay2D(Collision2D collision)
    {
        if (collision != null)
        {
            TrackContact(collision.collider);
            TryDamagePlayer(collision.collider);
        }
    }

    private void OnTriggerEnter2D(Collider2D other)
    {
        TrackContact(other);
        TryDamagePlayer(other);
    }

    private void OnTriggerStay2D(Collider2D other)
    {
        TrackContact(other);
        TryDamagePlayer(other);
    }

    private void OnCollisionExit2D(Collision2D collision)
    {
        if (collision != null)
        {
            overlappingColliders.Remove(collision.collider);
        }
    }

    private void OnTriggerExit2D(Collider2D other)
    {
        overlappingColliders.Remove(other);
    }

    private void TrackContact(Collider2D other)
    {
        if (other != null && !overlappingColliders.Contains(other))
        {
            overlappingColliders.Add(other);
        }
    }

    private void TryDamagePlayer(Collider2D playerCollider)
    {
        if (playerCollider == null)
        {
            return;
        }

        HitReceiver receiver = HitReceiver.FindFor(playerCollider);
        if (receiver == null)
        {
            return;
        }

        // PlayerMovement identifies the player, so this obstacle script cannot damage enemies.
        PlayerMovement player = receiver.GetComponent<PlayerMovement>();
        if (player == null)
        {
            player = receiver.GetComponentInParent<PlayerMovement>();
        }

        if (player == null)
        {
            return;
        }

        PlayerHitReaction playerHitReaction = player.GetComponent<PlayerHitReaction>();
        if (playerHitReaction != null && playerHitReaction.IsInvulnerable)
        {
            return;
        }

        float direction = player.transform.position.x - transform.position.x;
        Vector2 hitPosition = playerCollider.bounds.center;
        HitInfo hitInfo = new HitInfo(
            gameObject,
            damage,
            0f,
            direction,
            hitStopDuration: 0f,
            attackHitbox: obstacleCollider,
            targetCenter: hitPosition,
            suppressReactionAnimation: true,
            isObstacleHit: true);

        // PlayerHitReaction plays the usual white flash, hit sound and on-hit VFX.
        if (receiver.ReceiveHit(hitInfo))
        {
            if (playerHitReaction != null)
            {
                playerHitReaction.BeginInvulnerability(immunityDuration, blinkFrequencyHz);
            }
            else
            {
                Debug.LogWarning(
                    "Player received obstacle damage, but PlayerHitReaction is missing. " +
                    "Add it to enable obstacle immunity and blinking.",
                    player);
            }
        }
    }

    private void OnValidate()
    {
        damage = Mathf.Max(1, damage);
        immunityDuration = Mathf.Max(0.01f, immunityDuration);
        blinkFrequencyHz = Mathf.Max(0.1f, blinkFrequencyHz);
    }
}
