using System;
using System.Collections.Generic;

/// <summary>Deterministic bounded selection; does not modify perception or memories.</summary>
public static class NPCLevelBudget
{
    public readonly struct Candidate
    {
        public readonly int Key;
        public readonly string NpcId;
        public readonly float Priority;
        // Strictly distance-based ranking, without the 20 m DistanceScore saturation or retention bonus.
        public static Candidate ByDistance(int key, string npcId, float metres)
        {
            float priority = float.IsNaN(metres) || float.IsInfinity(metres)
                ? 0f : 1f / (1f + Math.Max(0f, metres));
            return new Candidate(key, npcId, priority, 0f, false);
        }

        public Candidate(int key, string npcId, float score, float incident, bool retained)
        {
            Key = key;
            NpcId = npcId ?? "";
            Priority = Math.Max(NPCImportancePolicy.Clamp01(score), NPCImportancePolicy.Clamp01(incident)) + (retained ? 0.05f : 0f);
        }
    }

    public static void Select(List<Candidate> candidates, int capacity, HashSet<int> selected)
    {
        selected.Clear();
        candidates.Sort((a, b) =>
        {
            int order = b.Priority.CompareTo(a.Priority);
            if (order == 0) order = string.Compare(a.NpcId, b.NpcId, StringComparison.Ordinal);
            return order != 0 ? order : a.Key.CompareTo(b.Key);
        });
        int limit = Math.Max(0, capacity);
        foreach (var candidate in candidates)
        {
            if (selected.Count >= limit) break;
            selected.Add(candidate.Key);
        }
    }
}
