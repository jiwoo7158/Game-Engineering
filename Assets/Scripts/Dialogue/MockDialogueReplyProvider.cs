using System;
using System.Collections;
using UnityEngine;

[DisallowMultipleComponent]
public sealed class MockDialogueReplyProvider : DialogueReplyProvider
{
    [SerializeField, Min(0f)] private float delaySeconds = 1f;

    public override IEnumerator RequestReply(
        NPCInteraction npc, string message, Action<string> onReply)
    {
        yield return new WaitForSecondsRealtime(delaySeconds);
        onReply?.Invoke($"[임시 응답] ‘{message}’라고 말씀하셨군요. 아직 AI는 연결되지 않았어요.");
    }
}
