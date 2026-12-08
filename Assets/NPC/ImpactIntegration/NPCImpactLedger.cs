using System.Collections.Generic;
using System.Collections.ObjectModel;
using UnityEngine;

namespace GameEngineering.ImpactIntegration
{
    // Debug ledger, not an AI memory store. NPC AI reads its own relay only.
    [DisallowMultipleComponent]
    public sealed class NPCImpactLedger : MonoBehaviour
    {
        public sealed class Entry
        {
            public ThrowableImpact.ImpactInfo Impact { get; }
            private readonly Dictionary<string, NPCHearingSensor.HeardImpact> listeners = new();
            public IReadOnlyDictionary<string, NPCHearingSensor.HeardImpact> Listeners { get; }
            internal Entry(ThrowableImpact.ImpactInfo impact)
            {
                Impact = impact;
                Listeners = new ReadOnlyDictionary<string, NPCHearingSensor.HeardImpact>(listeners);
            }
            internal void Add(NPCHearingSensor.HeardImpact heard) => listeners.TryAdd(heard.ListenerId, heard);
        }
        [SerializeField, Min(1)] private int capacity = 100;
        private readonly List<Entry> entries = new();
        private readonly HashSet<NPCHearingSensor> sensors = new();
        public IReadOnlyList<Entry> RecentEvents => entries.AsReadOnly();
        private void OnEnable()
        {
            ThrowableImpact.ImpactOccurred += OnImpact;
            RefreshSensors();
        }
        // Call after spawning NPCs. No per-frame searches.
        public void RefreshSensors()
        {
            if (!isActiveAndEnabled) return;
            foreach (var sensor in FindObjectsByType<NPCHearingSensor>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (sensors.Add(sensor)) sensor.ImpactHeard += OnHeard;
        }
        private void OnDisable()
        {
            ThrowableImpact.ImpactOccurred -= OnImpact;
            foreach (var sensor in sensors)
                if (sensor != null) sensor.ImpactHeard -= OnHeard;
            sensors.Clear();
        }
        private Entry GetOrAdd(ThrowableImpact.ImpactInfo impact)
        {
            foreach (var entry in entries)
                if (entry.Impact.EventId == impact.EventId) return entry;
            var created = new Entry(impact);
            entries.Add(created);
            while (entries.Count > Mathf.Max(1, capacity)) entries.RemoveAt(0);
            return created;
        }
        private void OnImpact(ThrowableImpact.ImpactInfo impact) => GetOrAdd(impact);
        private void OnHeard(NPCHearingSensor.HeardImpact heard)
        {
            if (heard.EventId > 0) GetOrAdd(heard.Impact).Add(heard);
        }
        [ContextMenu("Log Recent Impact Summary")]
        private void LogSummary()
        {
            foreach (var entry in entries)
                Debug.Log($"Event={entry.Impact.EventId} HeardBy={entry.Listeners.Count} " +
                    string.Join(", ", entry.Listeners.Keys), this);
        }
    }
}
