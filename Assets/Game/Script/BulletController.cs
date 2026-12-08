using UnityEngine;
using UnityEngine.Rendering;

[DisallowMultipleComponent]
[RequireComponent(typeof(Rigidbody2D), typeof(Collider2D))]
public sealed class BulletController : MonoBehaviour
{
    [Header("Projectile")]
    [SerializeField, Min(0.1f)] private float speed = 20f;
    [SerializeField, Min(0.05f)] private float lifetime = 3f;
    [SerializeField, Min(0)] private int damage = 1;
    [SerializeField, Min(0f)] private float poiseDamage = 1f;
    [SerializeField, Min(0f)] private float hitStopDuration = 0.03f;
    [SerializeField] private LayerMask collisionLayers = ~0;

    private Rigidbody2D body;
    private Collider2D projectileCollider;
    private TrailRenderer trail;
    private Vector2 direction = Vector2.right;
    private GameObject attacker;
    private float elapsed;
    private bool launched;
    private bool despawning;

    public float Speed
    {
        get => speed;
        set => speed = Mathf.Max(0.1f, value);
    }

    private void Awake()
    {
        body = GetComponent<Rigidbody2D>();
        projectileCollider = GetComponent<Collider2D>();
        trail = GetComponent<TrailRenderer>();
        body.bodyType = RigidbodyType2D.Kinematic;
        body.gravityScale = 0f;
        body.linearDamping = 0f;
        body.angularDamping = 0f;
        body.collisionDetectionMode = CollisionDetectionMode2D.Continuous;
        body.interpolation = RigidbodyInterpolation2D.Interpolate;
        body.useFullKinematicContacts = true;
        projectileCollider.isTrigger = true;

        // Keep this tiny projectile visible over the character and tilemap even
        // when their SpriteRenderers share the same sorting layer.
        int vfxSortingLayerId = SortingLayer.NameToID("VFX");
        Renderer[] renderers = GetComponentsInChildren<Renderer>(true);
        foreach (Renderer targetRenderer in renderers)
        {
            if (vfxSortingLayerId != 0) targetRenderer.sortingLayerID = vfxSortingLayerId;
            if (targetRenderer.sortingOrder < 10) targetRenderer.sortingOrder = 10;
        }

        // Aseprite-generated prefabs can wrap their SpriteRenderer in a
        // SortingGroup. In that case the group's order controls visibility
        // against the character, regardless of the child renderer's order.
        SortingGroup[] sortingGroups = GetComponentsInChildren<SortingGroup>(true);
        foreach (SortingGroup sortingGroup in sortingGroups)
        {
            if (vfxSortingLayerId != 0) sortingGroup.sortingLayerID = vfxSortingLayerId;
            if (sortingGroup.sortingOrder < 10) sortingGroup.sortingOrder = 10;
        }
    }

    public void Launch(Vector2 launchDirection, GameObject source, int damageOverride = -1,
        float poiseDamageOverride = -1f, float hitStopOverride = -1f)
    {
        direction = launchDirection.sqrMagnitude > 0.0001f ? launchDirection.normalized : Vector2.right;
        attacker = source;
        if (damageOverride >= 0) damage = damageOverride;
        if (poiseDamageOverride >= 0f) poiseDamage = poiseDamageOverride;
        if (hitStopOverride >= 0f) hitStopDuration = hitStopOverride;
        float angle = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg;
        transform.rotation = Quaternion.Euler(0f, 0f, angle);
        body.position = transform.position;
        if (trail != null)
        {
            trail.Clear();
            trail.emitting = true;
        }
        launched = true;
    }

    private void FixedUpdate()
    {
        if (!despawning && launched)
            body.MovePosition(body.position + direction * speed * Time.fixedDeltaTime);
    }

    private void Update()
    {
        if (despawning) return;
        elapsed += Time.deltaTime;
        if (elapsed >= lifetime) Despawn();
    }

    private void OnTriggerEnter2D(Collider2D other) => HandleCollision(other);
    private void OnCollisionEnter2D(Collision2D collision) => HandleCollision(collision.collider);

    private void HandleCollision(Collider2D other)
    {
        if (despawning || other == null || IsPartOfAttacker(other)) return;
        if ((collisionLayers.value & (1 << other.gameObject.layer)) == 0) return;

        HitReceiver receiver = HitReceiver.FindFor(other);
        // Ignore attack ranges, camera zones and other non-damage triggers;
        // otherwise one can consume the projectile before it reaches a target.
        if (receiver == null && other.isTrigger) return;

        if (receiver != null)
        {
            HitInfo hitInfo = new HitInfo(attacker, damage, poiseDamage, direction.x,
                hitStopDuration: hitStopDuration,
                attackHitbox: projectileCollider,
                targetCenter: other.bounds.center,
                isProjectileHit: true);
            receiver.ReceiveHit(hitInfo);
        }

        // The projectile is consumed by its first non-owner collider, including level geometry.
        Despawn();
    }

    private bool IsPartOfAttacker(Collider2D other)
    {
        if (attacker == null) return false;
        Transform otherTransform = other.transform;
        return otherTransform == attacker.transform || otherTransform.IsChildOf(attacker.transform);
    }

    private void Despawn()
    {
        if (despawning) return;
        despawning = true;
        if (projectileCollider != null) projectileCollider.enabled = false;
        if (body != null) body.simulated = false;
        if (trail != null)
        {
            trail.emitting = false;
            Destroy(gameObject, Mathf.Max(0.05f, trail.time));
        }
        else Destroy(gameObject);
    }
}
