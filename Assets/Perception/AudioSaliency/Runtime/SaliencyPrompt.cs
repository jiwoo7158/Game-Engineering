using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace GameEngineering.Perception.AudioSaliency
{
    /// <summary>
    /// 3레벨 AI 프롬프트에 넣을 "주변 소리" 블록을 만든다.
    /// - Saliency가 동작하지 않는 씬(청취자 미등록): 빈 문자열 → 프롬프트 변화 없음
    /// - 최근에 인지한 소리가 없음: "특별히 들은 소리 없음" 한 줄(환각 방지)
    /// - 있음: 최대 2개를 짧은 항목으로
    /// 이미 기억에 들어간 사건은 프롬프트에서 중복을 피할 수 있다.
    /// </summary>
    public static class SaliencyPrompt
    {
        public const float DefaultWindowSeconds = 60f;
        public const int DefaultMaxItems = 2;

        private static readonly List<SaliencyResult> s_buffer = new();

        /// <param name="excludeEventIds">이미 기억 블록에 들어간 사건 ID(중복 방지). null 가능.</param>
        public static string Describe(
            string npcId,
            ICollection<long> excludeEventIds = null,
            int maxItems = DefaultMaxItems,
            float windowSeconds = DefaultWindowSeconds)
        {
            if (string.IsNullOrEmpty(npcId) || !AudioSaliency.IsActiveFor(npcId))
                return string.Empty;

            AudioSaliency.GetRecentPerceived(npcId, windowSeconds, s_buffer);
            return Build(s_buffer, AudioSaliency.System.Now, excludeEventIds, maxItems);
        }

        /// <summary>최근에 인지한 소리가 없을 때 넣는 문장(환각 방지).</summary>
        public const string NoSoundText =
            "[주변 소리] 최근 1분 동안 인지한 소리 없음.";

        /// <summary>
        /// 결과 목록으로 블록을 만든다(테스트용으로 분리).
        /// 목록이 비어 있으면 NoSoundText, 소리는 있지만 모두 기억 블록에 이미 있으면 빈 문자열.
        /// 문장이 아니라 짧은 항목으로 써서, 모델이 그대로 읽어 말하지 않게 한다.
        /// </summary>
        public static string Build(
            IReadOnlyList<SaliencyResult> recentOldestFirst,
            float now,
            ICollection<long> excludeEventIds = null,
            int maxItems = DefaultMaxItems)
        {
            if (recentOldestFirst == null || recentOldestFirst.Count == 0)
                return NoSoundText;
            if (maxItems <= 0)
                return string.Empty;

            var picked = new List<SaliencyResult>(maxItems);
            for (int i = recentOldestFirst.Count - 1; i >= 0 && picked.Count < maxItems; i--)
            {
                SaliencyResult r = recentOldestFirst[i];
                if (excludeEventIds != null && excludeEventIds.Contains(r.Sound.EventId))
                    continue;
                picked.Add(r);
            }
            if (picked.Count == 0)
                return string.Empty;

            var sb = new StringBuilder();
            sb.Append("[주변 소리 (네가 직접 들은 것)]");
            for (int i = picked.Count - 1; i >= 0; i--) // 오래된 것부터
            {
                SaliencyResult r = picked[i];
                sb.Append("\n- ")
                    .Append(TimePhrase(now - r.EvaluatedAt)).Append(", ")
                    .Append(DistancePhrase(r.Distance)).Append(", ")
                    .Append(r.Profile != null ? r.Profile.PromptDescription : r.Sound.SoundName)
                    .Append(" (").Append(IntensityPhrase(r.Total)).Append(')');
            }
            return sb.ToString();
        }

        public static string TimePhrase(float secondsAgo)
        {
            if (secondsAgo < 5f) return "방금";
            int rounded = Mathf.Max(10, Mathf.RoundToInt(secondsAgo / 10f) * 10);
            return $"약 {rounded}초 전";
        }

        public static string DistancePhrase(float meters)
        {
            int m = Mathf.Max(1, Mathf.RoundToInt(meters));
            if (meters <= 5f) return $"가까이(약 {m}m)";
            if (meters <= 15f) return $"조금 떨어진 곳(약 {m}m)";
            return $"멀리(약 {m}m)";
        }

        /// <summary>
        /// 소리가 얼마나 주의를 끌었는지. 감정 이름처럼 보이면 모델이 감정 태그([감정:…])에 그대로 써서
        /// 태그 파싱이 깨지므로(예: [감정:신경 쓰임]) 감정어가 아닌 '귀에 들어온 정도'로 쓴다.
        /// </summary>
        public static string IntensityPhrase(float total)
        {
            if (total >= 0.7f) return "주의가 확 쏠림";
            if (total >= 0.45f) return "귀에 들어옴";
            return "어렴풋이 들림";
        }
    }
}
