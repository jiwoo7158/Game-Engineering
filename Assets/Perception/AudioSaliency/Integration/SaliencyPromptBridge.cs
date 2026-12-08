using System.Collections.Generic;
using UnityEngine;

namespace GameEngineering.Perception.AudioSaliency.Integration
{
    /// <summary>
    /// 3레벨 대화 프롬프트에 넣을 소리 블록을 NPC 컴포넌트 기준으로 만든다.
    /// Saliency가 꺼진 씬(청취자 미등록)이면 빈 문자열 → 기존 프롬프트와 완전히 같다.
    /// 프롬프트에 들어간 기억과 같은 사건(EventId)은 빼서 중복을 막는다.
    /// </summary>
    public static class SaliencyPromptBridge
    {
        public static string DescribeFor(
            Component npc, string question, IReadOnlyList<NPCMemoryEntry> memories)
        {
            var sounds = GetPromptSounds(npc, question, memories, out bool heardNoRecentSounds);
            return sounds.Count > 0
                ? SaliencyPrompt.Build(sounds, AudioSaliency.System.Now)
                : heardNoRecentSounds ? SaliencyPrompt.NoSoundText : string.Empty;
        }

        internal static List<SaliencyResult> GetPromptSounds(
            Component npc, string question, IReadOnlyList<NPCMemoryEntry> memories, out bool heardNoRecentSounds)
        {
            var sounds = new List<SaliencyResult>();
            heardNoRecentSounds = false;
            if (!NPCMemoryStore.UsesSoundContext(question) || npc == null ||
                !npc.TryGetComponent(out NPCIdentity identity) || string.IsNullOrEmpty(identity.Id))
                return sounds;

            string npcId = npc.TryGetComponent(out SaliencyListener listener) ? listener.Id : identity.Id;
            if (!AudioSaliency.IsActiveFor(npcId))
                return sounds;

            AudioSaliency.GetRecentPerceived(npcId, SaliencyPrompt.DefaultWindowSeconds, sounds);
            heardNoRecentSounds = sounds.Count == 0;
            var includedEventIds = new HashSet<long>();
            foreach (NPCMemoryEntry memory in memories)
            {
                if (memory.EventId != 0)
                    includedEventIds.Add(memory.EventId);
            }

            for (int index = sounds.Count - 1; index >= 0; index--)
            {
                SaliencyResult sound = sounds[index];
                string description = sound.Profile != null ? sound.Profile.PromptDescription : sound.Sound.SoundName;
                if (!NPCMemoryStore.MatchesSoundTopic(question, description) || !includedEventIds.Add(sound.Sound.EventId))
                    sounds.RemoveAt(index);
            }
            if (sounds.Count > SaliencyPrompt.DefaultMaxItems)
                sounds.RemoveRange(0, sounds.Count - SaliencyPrompt.DefaultMaxItems);
            return sounds;
        }
    }
}
