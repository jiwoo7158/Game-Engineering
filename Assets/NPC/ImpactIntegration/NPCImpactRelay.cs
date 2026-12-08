using System;
using System.Collections.Generic;
using UnityEngine;

namespace GameEngineering.ImpactIntegration
{
    public interface INPCImpactReceiver
    {
        void ReceiveImpact(NPCHearingSensor.HeardImpact impact);
    }

    [DisallowMultipleComponent, RequireComponent(typeof(NPCHearingSensor))]
    public sealed class NPCImpactRelay : MonoBehaviour
    {
        [SerializeField, Min(1)] private int capacity = 32;
        private readonly List<NPCHearingSensor.HeardImpact> recent = new();
        public IReadOnlyList<NPCHearingSensor.HeardImpact> RecentImpacts => recent.AsReadOnly();
        private NPCHearingSensor sensor;
        private void Awake() => sensor = GetComponent<NPCHearingSensor>();
        private void OnEnable()
        {
            sensor.ImpactHeard -= OnHeard;
            sensor.ImpactHeard += OnHeard;
        }
        private void OnDisable() => sensor.ImpactHeard -= OnHeard;
        private void OnHeard(NPCHearingSensor.HeardImpact impact)
        {
            if (!isActiveAndEnabled || impact.EventId <= 0) return;
            foreach (var previous in recent)
                if (previous.EventId == impact.EventId) return;
            recent.Add(impact);
            while (recent.Count > Mathf.Max(1, capacity)) recent.RemoveAt(0);
            // Local adapters only: an NPC cannot receive another NPC's perception.
            foreach (var component in GetComponents<MonoBehaviour>())
            {
                if (component == null || !component.isActiveAndEnabled ||
                    component is not INPCImpactReceiver receiver) continue;
                try { receiver.ReceiveImpact(impact); }
                catch (Exception error) { Debug.LogException(error, component); }
            }
        }
    }
}
