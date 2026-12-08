using System;
using UnityEngine;

// NPCIdentity와 같은 NPC 오브젝트에 부착합니다.
[DisallowMultipleComponent]
[RequireComponent(typeof(NPCIdentity))]
public sealed class NPCHearingSensor : MonoBehaviour
{
    [Header("Hearing")]
    [SerializeField, Min(0.1f)]
    private float hearingRadius = 8f;

    [Header("Debug")]
    [SerializeField]
    private bool logHeardImpacts = true;

    private NPCIdentity _identity;

    // 이 NPC가 감지한 사건만 전달합니다.
    // 팀원의 AI는 해당 NPC 센서의 이벤트를 구독하면 됩니다.
    public event Action<HeardImpact> ImpactHeard;

    public readonly struct HeardImpact
    {
        public readonly long EventId;
        public readonly ThrowableImpact.ImpactInfo Impact;
        public readonly string ListenerId;
        public readonly string ListenerName;
        public readonly Vector3 Position;
        public readonly float Distance;
        public readonly float HeardAt;

        public HeardImpact(ThrowableImpact.ImpactInfo impact, string listenerId,
            string listenerName, float distance, float heardAt)
            : this(listenerId, listenerName, impact.Position, distance, heardAt)
        {
            EventId = impact.EventId;
            Impact = impact;
        }

        public HeardImpact(
            string listenerId,
            string listenerName,
            Vector3 position,
            float distance,
            float heardAt)
        {
            EventId = 0;
            Impact = default;
            ListenerId = listenerId;
            ListenerName = listenerName;
            Position = position;
            Distance = distance;
            HeardAt = heardAt;
        }
    }

    private void Awake()
    {
        _identity = GetComponent<NPCIdentity>();
    }

    private void OnEnable()
    {
        // 중복 구독 방지
        ThrowableImpact.ImpactOccurred -= OnImpact;
        ThrowableImpact.ImpactOccurred += OnImpact;
    }

    private void OnDisable()
    {
        ThrowableImpact.ImpactOccurred -= OnImpact;
    }

    private void OnImpact(ThrowableImpact.ImpactInfo info)
    {
        if (!isActiveAndEnabled || _identity == null)
            return;

        if (string.IsNullOrWhiteSpace(_identity.Id))
            return;

        Vector3 offset = info.Position - transform.position;
        float distanceSquared = offset.sqrMagnitude;

        if (float.IsNaN(distanceSquared) ||
            float.IsInfinity(distanceSquared))
        {
            return;
        }

        float radius = Mathf.Max(0.1f, hearingRadius);

        if (distanceSquared > radius * radius)
            return;

        float distance = Mathf.Sqrt(distanceSquared);

        var heardImpact = new HeardImpact(
            info,
            _identity.Id,
            _identity.DisplayName,

            distance,
            Time.time
        );

        if (logHeardImpacts)
        {
            Debug.Log(
                $"[NPCHearing] " +
                $"NPC={heardImpact.ListenerName} " +
                $"ID={heardImpact.ListenerId} " +
                $"Distance={heardImpact.Distance:F1}m " +
                $"Position={heardImpact.Position}",
                this
            );
        }

        var handlers = ImpactHeard;
        if (handlers == null) return;
        foreach (Action<HeardImpact> handler in handlers.GetInvocationList())
        {
            try { handler(heardImpact); }
            catch (Exception error) { Debug.LogException(error, this); }
        }
    }

    private void OnValidate()
    {
        if (float.IsNaN(hearingRadius) ||
            float.IsInfinity(hearingRadius))
        {
            hearingRadius = 8f;
        }

        hearingRadius = Mathf.Max(0.1f, hearingRadius);
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.cyan;
        Gizmos.DrawWireSphere(
            transform.position,
            Mathf.Max(0.1f, hearingRadius)
        );
    }
}