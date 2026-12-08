using Unity.Cinemachine;
using UnityEngine;

/// <summary>Inspector controls for combat camera shake, routed through Cinemachine Impulse.</summary>
public sealed class CameraImpulseShake : MonoBehaviour
{
    [Header("Impulse Source")]
    [SerializeField] private CinemachineImpulseSource source;

    [Header("Impact Strength")]
    [SerializeField, Min(0f)] private float normalFinisher = 0.55f;
    [SerializeField, Min(0f)] private float highRoller = 0.6f;
    [SerializeField, Min(0f)] private float highTime = 0.65f;
    [SerializeField, Min(0f)] private float rouletteSpin = 0.55f;
    [SerializeField, Min(0f)] private float helmBreakerLanding = 0.9f;

    public enum ShakeType
    {
        NormalFinisher,
        HighRoller,
        HighTime,
        RouletteSpin,
        HelmBreakerLanding
    }

    private void Awake()
    {
        if (source == null)
        {
            source = GetComponent<CinemachineImpulseSource>();
        }
    }

    public void Play(ShakeType type, float horizontalDirection = 0f)
    {
        if (source != null)
        {
            float strength = type switch
            {
                ShakeType.NormalFinisher => normalFinisher,
                ShakeType.HighRoller => highRoller,
                ShakeType.HighTime => highTime,
                ShakeType.RouletteSpin => rouletteSpin,
                ShakeType.HelmBreakerLanding => helmBreakerLanding,
                _ => 0f
            };

            source.GenerateImpulseAtPositionWithVelocity(
                transform.position,
                new Vector3(horizontalDirection * 0.15f, strength, 0f));
        }
    }
}
