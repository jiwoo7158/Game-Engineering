using System;
using UnityEngine;

// Place beside NPCInteraction. Set a different ID on every scene instance.
[DisallowMultipleComponent]
public sealed class NPCIdentity : MonoBehaviour
{
    [Tooltip("Stable unique ID, e.g. npc_001. Do not change after storing memories.")]
    [SerializeField] private string npcId = "";
    [SerializeField] private string displayName = "";

    public string Id => npcId;
    public string DisplayName => string.IsNullOrWhiteSpace(displayName)
        ? gameObject.name : displayName;

    private void Awake()
    {
        if (string.IsNullOrWhiteSpace(npcId))
            Debug.LogError($"NPCIdentity: {name} has no NPC ID.", this);
        if (string.IsNullOrWhiteSpace(displayName))
            Debug.LogWarning($"NPCIdentity: {name} has no display name; using GameObject name.", this);
    }

    private void OnValidate()
    {
        npcId = (npcId ?? string.Empty).Trim();
        displayName = (displayName ?? string.Empty).Trim();
    }

    // Manual check only: no per-frame searches. Includes inactive scene NPCs.
    [ContextMenu("Validate Scene NPC IDs")]
    private void ValidateSceneIds()
    {
        var identities = FindObjectsByType<NPCIdentity>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);
        var seen = new System.Collections.Generic.Dictionary<string, NPCIdentity>(
            StringComparer.Ordinal);
        int errors = 0;
        foreach (var identity in identities)
        {
            string id = identity.Id;
            if (string.IsNullOrWhiteSpace(id))
            {
                Debug.LogError($"NPCIdentity: {identity.name} has no NPC ID.", identity);
                errors++;
                continue;
            }
            if (seen.TryGetValue(id, out var other))
            {
                Debug.LogError($"NPCIdentity: Duplicate ID '{id}' on {other.name} and {identity.name}.", identity);
                errors++;
            }
            else seen.Add(id, identity);
        }
        if (errors == 0)
            Debug.Log($"NPCIdentity: Validated {identities.Length} scene NPC IDs; no duplicates or empty IDs.", this);
    }
}
