using System;
using UnityEngine;

/// <summary>Attach to the ball's Rigidbody root. Reports physical impacts, not audible loudness.</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Rigidbody))]
public sealed class ThrowableImpact : MonoBehaviour
{
    [SerializeField, Min(0f)] private float minImpactSpeed = 1f;
    [SerializeField, Min(0f)] private float eventCooldown = 0.2f;
    [SerializeField] private bool logToConsole = true;

    // One shared event for an AI/perception adapter to subscribe to.
    // Subscribe in OnEnable and unsubscribe in OnDisable. Runs on Unity's main thread.
    // Each ball reports independently; ball-ball collisions can produce two reports.
    public static event Action<ImpactInfo> ImpactOccurred;

    private GameObject owner;
    private static long nextEventId;
    private float nextAllowedTime = float.NegativeInfinity;

    public readonly struct ImpactInfo
    {
        public long EventId { get; }
        public GameObject Source { get; }
        public GameObject Owner { get; }
        public Collider HitCollider { get; }
        public Vector3 Position { get; }
        public Vector3 Normal { get; }
        public float RelativeSpeed { get; }
        public float ImpulseMagnitude { get; }
        public float TimeStamp { get; }

        public ImpactInfo(GameObject source, GameObject owner, Collider hitCollider,
            Vector3 position, Vector3 normal, float relativeSpeed, float impulseMagnitude,
            float timeStamp)
        {
            EventId = ++nextEventId;
            Source = source;
            Owner = owner;
            HitCollider = hitCollider;
            Position = position;
            Normal = normal;
            RelativeSpeed = relativeSpeed;
            ImpulseMagnitude = impulseMagnitude;
            TimeStamp = timeStamp;
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStaticEvent()
    {
        ImpactOccurred = null;
        nextEventId = 0;
    }

    // Call immediately after Instantiate, before the first physics simulation.
    public void Initialize(GameObject thrower)
    {
        owner = thrower;
        nextAllowedTime = float.NegativeInfinity;
    }

    private void OnCollisionEnter(Collision collision)
    {
        // Unity may send collision messages to disabled behaviours.
        if (!isActiveAndEnabled || collision.contactCount == 0) return;
        if (Time.time < nextAllowedTime) return;

        Collider hit = collision.collider;
        if (hit == null) return;
        if (owner != null &&
            (hit.transform == owner.transform || hit.transform.IsChildOf(owner.transform)))
            return;

        float speed = collision.relativeVelocity.magnitude;
        if (speed < minImpactSpeed) return;

        nextAllowedTime = Time.time + eventCooldown;
        ContactPoint contact = collision.GetContact(0);
        var info = new ImpactInfo(gameObject, owner, hit, contact.point, contact.normal,
            speed, collision.impulse.magnitude, Time.time);

        if (logToConsole)
        {
            string ownerName = owner != null ? owner.name : "Unknown (Initialize not called or owner destroyed)";
            Debug.Log($"[ThrowableImpact] Owner={ownerName}, Hit={hit.name}, " +
                $"Position={info.Position:F2}, Speed={speed:F2} m/s, " +
                $"Impulse={info.ImpulseMagnitude:F2} N*s", this);
        }

        // A failed consumer must not prevent audio or another NPC receiving the event.
        var handlers = ImpactOccurred;
        if (handlers == null) return;
        foreach (Action<ImpactInfo> handler in handlers.GetInvocationList())
        {
            try { handler(info); }
            catch (Exception error) { Debug.LogException(error, this); }
        }
    }
}
