using System.Collections.Generic;
using UnityEngine;

public sealed class NPCDistanceZone : MonoBehaviour
{
    [SerializeField] private Renderer zoneRenderer;

    private readonly HashSet<NPCLevelController> _npcs = new();

    public bool Contains(NPCLevelController npc)
    {
        return _npcs.Contains(npc);
    }

    public void SetVisible(bool visible)
    {
        if (zoneRenderer != null)
            zoneRenderer.enabled = visible;
    }

    private void OnTriggerEnter(Collider other)
    {
        NPCLevelController npc = other.GetComponentInParent<NPCLevelController>();
        if (npc != null)
            _npcs.Add(npc);
    }

    private void OnTriggerExit(Collider other)
    {
        NPCLevelController npc = other.GetComponentInParent<NPCLevelController>();
        if (npc != null)
            _npcs.Remove(npc);
    }
}
