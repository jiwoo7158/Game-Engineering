using System;
using System.Collections.Generic;
using UnityEngine;

public enum NPCMemoryType
{
    Dialogue,
    Impact,
    PlayerAction,
    Fact,
    Sound,
    DialogueSummary
}

[Serializable]
public sealed class NPCMemoryEntry
{
    [SerializeField] private string memoryId;
    [SerializeField] private NPCMemoryType type;
    [SerializeField, TextArea] private string content;
    [SerializeField] private string relatedEntityId;
    [SerializeField] private long eventId;
    [SerializeField] private long createdUtcTicks;
    [SerializeField, Range(0f, 1f)] private float importance;
    [SerializeField, Range(-1f, 1f)] private float sentiment;
    [SerializeField] private bool hasPosition;
    [SerializeField] private Vector3 position;
    [SerializeField] private string[] tags;

    public string MemoryId => memoryId;
    public NPCMemoryType Type => type;
    public string Content => content;
    public string RelatedEntityId => relatedEntityId;
    public long EventId => eventId;
    public DateTime CreatedUtc => new(createdUtcTicks, DateTimeKind.Utc);
    public float Importance => importance;
    public float Sentiment => sentiment;
    public bool HasPosition => hasPosition;
    public Vector3 Position => position;
    public IReadOnlyList<string> Tags => tags;

    public NPCMemoryEntry(
        NPCMemoryType type,
        string content,
        string relatedEntityId,
        long eventId,
        float importance,
        float sentiment,
        string[] tags,
        Vector3? position = null,
        DateTime? createdUtc = null)
    {
        memoryId = Guid.NewGuid().ToString("N");
        this.type = type;
        this.content = content ?? string.Empty;
        this.relatedEntityId = relatedEntityId ?? string.Empty;
        this.eventId = eventId;
        createdUtcTicks = (createdUtc ?? DateTime.UtcNow).Ticks;
        this.importance = Mathf.Clamp01(importance);
        this.sentiment = Mathf.Clamp(sentiment, -1f, 1f);
        this.tags = tags ?? Array.Empty<string>();
        hasPosition = position.HasValue;
        this.position = position.GetValueOrDefault();
    }
}
