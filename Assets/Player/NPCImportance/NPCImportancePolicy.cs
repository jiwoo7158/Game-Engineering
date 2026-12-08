using System;

/// <summary>Pure policy math; no perception, memory, AI calls or scene side effects.</summary>
public static class NPCImportancePolicy
{
    public static float Clamp01(float value) => float.IsNaN(value) ? 0f : Math.Max(0f, Math.Min(1f, value));

    public static float DistanceScore(float distance, float range) =>
        Clamp01(1f - Math.Max(0f, distance) / Math.Max(0.1f, range));

    public static float Score(float distance, float character, float incident,
        float distanceWeight, float characterWeight, float eventWeight)
    {
        float d = Math.Max(0f, distanceWeight);
        float c = Math.Max(0f, characterWeight);
        float e = Math.Max(0f, eventWeight);
        float sum = d + c + e;
        return sum <= 0f ? 0f : Clamp01((Clamp01(distance) * d + Clamp01(character) * c + Clamp01(incident) * e) / sum);
    }

    public static float Decay(float importance, float age, float seconds, float lifetime)
    {
        if (age < 0f || age >= lifetime) return 0f;
        return Clamp01(importance) * (float)Math.Exp(-age / Math.Max(0.1f, seconds));
    }

    public static bool WantsLevel2(bool alreadyLevel2, float score, float incident,
        float promote, float demote, float eventPromote, float eventDemote)
    {
        // Event priority is independent of player distance: distant witnesses can receive processing.
        float scoreThreshold = alreadyLevel2 ? Math.Min(demote, promote) : promote;
        float eventThreshold = alreadyLevel2 ? Math.Min(eventDemote, eventPromote) : eventPromote;
        return score >= scoreThreshold || incident >= eventThreshold;
    }
}
