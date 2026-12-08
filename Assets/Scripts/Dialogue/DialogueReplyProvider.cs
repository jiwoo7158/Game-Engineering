using System;
using System.Collections;
using UnityEngine;

// Implement this adapter on Unity's main thread when connecting the team's AI.
// Keep NPC memory and AI decisions in the team's own implementation.
public abstract class DialogueReplyProvider : MonoBehaviour
{
    public abstract IEnumerator RequestReply(
        NPCInteraction npc, string message, Action<string> onReply);
}
