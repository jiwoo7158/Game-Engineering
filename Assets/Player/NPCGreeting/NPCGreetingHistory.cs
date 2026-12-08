using System;
using System.Collections.Generic;

/// <summary>Session encounter state; not an LLM/semantic memory store.</summary>
public sealed class NPCGreetingHistory
{
    private sealed class Encounter
    {
        public bool Met;
        public float LastInteraction;
        public float NextGreetingAt = float.NegativeInfinity;
        public float LastObserved = float.NegativeInfinity;
        public float OutsideSince = float.NaN;
        public bool Departed;
        public bool ReturnReady;
        public bool EncounterAttempted;
    }

    private readonly Dictionary<string, Encounter> encounters = new(StringComparer.Ordinal);
    private readonly Dictionary<string, float> retryAt = new(StringComparer.Ordinal);

    private Encounter Get(string id)
    {
        if (!encounters.TryGetValue(id, out var entry)) encounters[id] = entry = new Encounter();
        return entry;
    }

    public bool HasMet(string id) => !string.IsNullOrWhiteSpace(id) &&
        encounters.TryGetValue(id, out var entry) && entry.Met;

    public bool HasAttemptedEncounter(string id) => encounters.TryGetValue(id, out var entry) && entry.EncounterAttempted;

    public void MarkEncounterAttempt(string id) => Get(id).EncounterAttempted = true;

    public void MarkInteracted(string id, float now)
    {
        if (string.IsNullOrWhiteSpace(id)) return;
        var entry = Get(id);
        entry.Met = true;
        entry.LastInteraction = now;
        entry.ReturnReady = false;
        entry.Departed = false;
        entry.OutsideSince = float.NaN;
    }

    /// <summary>
    /// Departure requires sustained distance beyond exitRadius; return requires entering enterRadius.
    /// Returning before cooldown ends does not enable a delayed greeting while standing still.
    /// </summary>
    public void Observe(string id, float distance, float now, float enterRadius, float exitRadius,
        float minimumAwaySeconds, float revisitCooldown, float maximumObservationGap)
    {
        if (string.IsNullOrWhiteSpace(id) || float.IsNaN(distance) || float.IsInfinity(distance)) return;
        var entry = Get(id);
        if (now < entry.LastObserved || now - entry.LastObserved > maximumObservationGap)
        {
            entry.OutsideSince = float.NaN;
            entry.Departed = false;
            entry.ReturnReady = false;
        }
        entry.LastObserved = now;
        float inner = Math.Max(0.5f, enterRadius);
        float outer = Math.Max(inner + 0.5f, exitRadius);
        if (distance >= outer)
        {
            entry.ReturnReady = false;
            if (float.IsNaN(entry.OutsideSince)) entry.OutsideSince = now;
            if (now - entry.OutsideSince >= Math.Max(0f, minimumAwaySeconds))
            {
                entry.Departed = true;
                entry.EncounterAttempted = false;
            }
        }
        else
        {
            entry.OutsideSince = float.NaN;
            if (distance <= inner && entry.Departed)
            {
                entry.ReturnReady = now - entry.LastInteraction >= Math.Max(0f, revisitCooldown);
                entry.Departed = false;
            }
        }
    }

    public string OfferBlockReason(string id, float now)
    {
        if (string.IsNullOrWhiteSpace(id)) return "NPC ID 없음";
        if (encounters.TryGetValue(id, out var timing) && now < timing.NextGreetingAt)
            return "해당 NPC 인사 간격 대기";
        if (encounters.TryGetValue(id, out var entry) && entry.Met && !entry.ReturnReady)
            return "이미 만난 NPC: 이탈/재방문 조건 대기";
        if (retryAt.TryGetValue(id, out float until) && now < until) return "이전 시도 취소 후 재시도 대기";
        return null;
    }

    public bool CanOffer(string id, float now) => OfferBlockReason(id, now) == null;

    public bool MarkShown(string id, float now, float gap)
    {
        if (!CanOffer(id, now)) return false;
        MarkInteracted(id, now);
        retryAt.Remove(id);
        Get(id).NextGreetingAt = now + Math.Max(0f, gap);
        return true;
    }

    public void Defer(string id, float now, float delay)
    {
        if (!string.IsNullOrWhiteSpace(id)) retryAt[id] = now + Math.Max(0f, delay);
    }
}
