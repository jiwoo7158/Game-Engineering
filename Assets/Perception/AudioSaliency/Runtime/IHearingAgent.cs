using UnityEngine;

namespace GameEngineering.Perception.AudioSaliency
{
    /// <summary>소리를 듣는 쪽(NPC)이 구현한다. 이 모듈은 NPC의 다른 코드를 알지 못한다.</summary>
    public interface IHearingAgent
    {
        /// <summary>NPCIdentity.Id와 같은 안정적인 문자열 ID.</summary>
        string Id { get; }
        string DisplayName { get; }
        Vector3 EarPosition { get; }
        /// <summary>현재 서 있는 장소. 없으면 null(Config의 기본값 사용).</summary>
        ZoneProfile CurrentZone { get; }
        HabituationState Habituation { get; }
    }
}
