using System.Collections.Generic;
using UnityEngine;

namespace GameEngineering.Perception.AudioSaliency
{
    /// <summary>
    /// NPC 한 명의 익숙함. 키는 (소리 종류, 출처 장소)다. 공사장에서 나는 우당탕에 익숙해져도
    /// 도서관에서 처음 나는 우당탕에는 그대로 놀란다.
    /// 들을 때마다 노출량 h가 1 늘고, 시간이 지나면 h·exp(−Δt/recovery)로 서서히 잊는다.
    /// 짧은 시간 안의 연속 소리(공이 여러 번 튀는 소리 등)는 refractory 구간 동안 한 번으로 센다.
    /// </summary>
    public sealed class HabituationState
    {
        private struct Entry
        {
            public float Exposure;
            public float Time;
            public float LastCountedTime;
        }

        private readonly Dictionary<(SoundProfile sound, ZoneProfile context), Entry> _entries = new();

        public int TrackedCount => _entries.Count;

        /// <summary>현재 시각 기준 노출량(상태를 바꾸지 않음). context는 소리의 출처 장소(없으면 null).</summary>
        public float GetExposure(SoundProfile sound, ZoneProfile context, float now, float recoverySeconds)
        {
            if (sound == null || !_entries.TryGetValue((sound, context), out Entry entry))
                return 0f;

            float elapsed = Mathf.Max(0f, now - entry.Time);
            if (recoverySeconds <= 0f)
                return entry.Exposure;
            return entry.Exposure * Mathf.Exp(-elapsed / recoverySeconds);
        }

        /// <summary>
        /// 한 번 들었음을 기록한다. 마지막으로 센 시각에서 refractorySeconds가 지나지 않았으면
        /// 같은 사건의 연속(튀는 소리 등)으로 보고 노출량을 늘리지 않는다.
        /// </summary>
        public void Register(SoundProfile sound, ZoneProfile context, float now, float recoverySeconds,
            float refractorySeconds = 0f)
        {
            if (sound == null)
                return;

            var key = (sound, context);
            bool exists = _entries.TryGetValue(key, out Entry previous);
            if (exists && refractorySeconds > 0f && now - previous.LastCountedTime < refractorySeconds)
                return;

            float current = GetExposure(sound, context, now, recoverySeconds);
            _entries[key] = new Entry { Exposure = current + 1f, Time = now, LastCountedTime = now };
        }

        public void Clear() => _entries.Clear();
    }

    /// <summary>
    /// 시간에 따라 식는 주목도. 모든 사건이 같은 τ로 식으므로 "지금 가장 큰 값" 하나만 들고 있으면
    /// 최근 사건들의 감쇠 최댓값과 같다.
    /// </summary>
    public struct AttentionTrace
    {
        public float Peak;
        public float PeakTime;

        public float Current(float now, float tau)
        {
            if (Peak <= 0f)
                return 0f;
            float elapsed = Mathf.Max(0f, now - PeakTime);
            return Peak * Mathf.Exp(-elapsed / Mathf.Max(0.0001f, tau));
        }

        public void Push(float value, float now, float tau)
        {
            if (value >= Current(now, tau))
            {
                Peak = value;
                PeakTime = now;
            }
        }
    }
}
