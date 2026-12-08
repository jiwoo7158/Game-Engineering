using UnityEngine;

namespace GameEngineering.Perception.AudioSaliency
{
    public enum ReactionPreview
    {
        None,        // 들리지 않음(마스킹)
        Ignore,      // 들렸지만 인지 임계값 미만
        Glance,      // 인지했지만 반응 임계값 미만: 잠깐 본다
        LookAt,      // 소리 쪽을 바라본다
        Investigate, // 다가가 확인한다
        Avoid,       // 피한 뒤 바라본다
        Flee         // 도망친다
    }

    /// <summary>
    /// "주목도 × 의미" 해석 도우미.
    /// EventImportance·MemoryImportance는 다른 파트가 쓸 수 있는 제안값이다.
    /// SuggestReaction은 디버그 화면·로그 전용 미리보기다. 실제 반응(도망/가만히/다가오기) 결정은 2레벨 행동 담당 코드가 한다.
    /// </summary>
    public static class SaliencyInterpretation
    {
        /// <summary>
        /// 중요도 계산기에 넣을 사건 중요도 제안값: Saliency × (0.5 + 0.5 × max(Threat, Curiosity)).
        /// </summary>
        public static float EventImportance(in SaliencyResult result)
        {
            if (!result.Perceived || result.Profile == null)
                return 0f;
            float meaning = Mathf.Max(result.Profile.Threat, result.Profile.Curiosity);
            return Mathf.Clamp01(result.Total * (0.5f + 0.5f * meaning));
        }

        /// <summary>
        /// 자원 배분용 제안값. Saliency는 "NPC가 알아챘는가"이고 AI LOD는 "플레이어에게 중요한가"이므로,
        /// 플레이어 관련성(거리·화면 노출 등 0~1, 중요도 계산기가 제공)을 곱해 쓴다.
        /// 플레이어가 볼 수 없는 먼 NPC가 크게 놀란 경우 자원이 그쪽으로 새는 것을 막는다.
        /// </summary>
        public static float EventImportance(in SaliencyResult result, float playerRelevance) =>
            Mathf.Clamp01(EventImportance(in result) * Mathf.Clamp01(playerRelevance));

        /// <summary>기억 중요도 제안값: Saliency와 소리 자체의 기억 중요도·위험도를 함께 반영.</summary>
        public static float MemoryImportance(in SaliencyResult result)
        {
            if (!result.Perceived || result.Profile == null)
                return 0f;
            float meaning = Mathf.Max(result.Profile.MemoryImportance, result.Profile.Threat);
            return Mathf.Clamp01(result.Total * (0.4f + 0.6f * meaning));
        }

        /// <summary>디버그 미리보기 전용. 실제 행동 결정에 쓰지 말 것.</summary>
        public static ReactionPreview SuggestReaction(in SaliencyResult result, AudioSaliencyConfig config)
        {
            if (!result.Audible) return ReactionPreview.None;
            if (!result.Perceived) return ReactionPreview.Ignore;
            if (result.Total < config.ReactionThreshold) return ReactionPreview.Glance;

            SoundProfile profile = result.Profile;
            float threat = profile != null ? profile.Threat : 0f;
            float curiosity = profile != null ? profile.Curiosity : 0f;

            if (threat >= 0.7f) return ReactionPreview.Flee;
            if (threat >= 0.4f) return ReactionPreview.Avoid;
            if (curiosity >= 0.5f) return ReactionPreview.Investigate;
            return ReactionPreview.LookAt;
        }
    }
}
