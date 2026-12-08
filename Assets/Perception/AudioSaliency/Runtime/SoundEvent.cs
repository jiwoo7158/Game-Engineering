using System.Threading;
using UnityEngine;

namespace GameEngineering.Perception.AudioSaliency
{
    /// <summary>
    /// 소리 사건 하나. 보통은 직접 만들지 않고 AudioSaliency.Report(audioSource, profile)나
    /// SaliencySound 컴포넌트를 쓴다. 오디오 없이 계산만 하고 싶을 때 직접 만들어 Emit한다.
    /// </summary>
    public readonly struct SoundEvent
    {
        // 기존 공 충돌 EventId(1부터 증가)와 겹치지 않도록 큰 값에서 시작한다.
        private const long AutoIdBase = 1_000_000_000L;
        private static long s_nextAutoId = AutoIdBase;

        public SoundProfile Profile { get; }
        /// <summary>소리가 난 위치(필수).</summary>
        public Vector3 Position { get; }
        public float Time { get; }
        /// <summary>감쇠가 시작되기 전(최소 거리 안) 이 사건의 크기(dB).</summary>
        public float SourceLevelDb { get; }
        /// <summary>거리 감쇠 규칙. 없으면(HasValue=false) 역거리 법칙.</summary>
        public SoundAttenuation Attenuation { get; }
        /// <summary>크기를 어떻게 정했는지(로그용): "auto", "manual", "manual(fallback)", "custom".</summary>
        public string LevelOrigin { get; }
        public string SourceId { get; }
        public long EventId { get; }
        /// <summary>원본 사건 정보(예: 공 충돌 ImpactInfo). 이 모듈은 해석하지 않고 그대로 전달만 한다.</summary>
        public object Payload { get; }

        public string SoundName => Profile != null ? Profile.DisplayName : "Unknown";

        /// <summary>오디오 정보 없이 만드는 사건. sourceLevelDb를 생략하면 프로필의 수동 dB를 쓴다.</summary>
        public SoundEvent(
            SoundProfile profile,
            Vector3 position,
            float time,
            float sourceLevelDb = float.NaN,
            string sourceId = null,
            long eventId = 0,
            object payload = null)
            : this(profile, position, time, sourceLevelDb, default,
                float.IsNaN(sourceLevelDb) ? "manual" : "custom", sourceId, eventId, payload)
        {
        }

        public SoundEvent(
            SoundProfile profile,
            Vector3 position,
            float time,
            float sourceLevelDb,
            SoundAttenuation attenuation,
            string levelOrigin,
            string sourceId = null,
            long eventId = 0,
            object payload = null)
        {
            Profile = profile;
            Position = position;
            Time = time;
            SourceLevelDb = float.IsNaN(sourceLevelDb)
                ? (profile != null ? profile.SourceLevelDb : 0f)
                : sourceLevelDb;
            Attenuation = attenuation;
            LevelOrigin = levelOrigin ?? "";
            SourceId = sourceId ?? string.Empty;
            EventId = eventId != 0 ? eventId : Interlocked.Increment(ref s_nextAutoId);
            Payload = payload;
        }

        internal static void ResetIds() => s_nextAutoId = AutoIdBase;

        /// <summary>외부 시스템(공 충돌 등)이 넘겨준 ID인가. 자동 발급 ID는 AutoIdBase 이상이다.</summary>
        public static bool IsExternalId(long eventId) => eventId > 0 && eventId < AutoIdBase;
    }
}
