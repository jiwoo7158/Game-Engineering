using UnityEngine;

namespace GameEngineering.Perception.AudioSaliency
{
    /// <summary>
    /// 순수 계산. 어떤 상태도 바꾸지 않는다(테스트·디버그·미리보기용).
    /// </summary>
    public static class SaliencyCalculator
    {
        /// <summary>장소 정보가 없어 희귀도로 '예상 밖 정도'를 정했을 때 SourceZoneName에 들어가는 값.</summary>
        public const string RarityLabel = "(no zone: rarity)";

        /// <summary>예상 정도·습관화를 판단할 장소: 소리가 난 장소, 없으면 듣는 장소.</summary>
        public static ZoneProfile ExpectationZone(ZoneProfile listenerZone, ZoneProfile sourceZone) =>
            sourceZone != null ? sourceZone : listenerZone;

        /// <summary>
        /// NPC 위치에서 받은 크기(dB). 사건에 AudioSource 감쇠 정보가 있으면 그 규칙을,
        /// 없으면 역거리 법칙(거리 2배마다 −6dB)을 쓴다.
        /// </summary>
        public static float ReceivedLevelDb(in SoundEvent sound, float distance, float referenceDistance) =>
            sound.SourceLevelDb + SoundAttenuation.GainToDb(sound.Attenuation.Gain(distance, referenceDistance));

        /// <summary>역거리 법칙 기준(오디오 정보 없음) 받은 크기. 테스트·추정용.</summary>
        public static float ReceivedLevelDb(float sourceLevelDb, float distance, float referenceDistance) =>
            sourceLevelDb + SoundAttenuation.GainToDb(default(SoundAttenuation).Gain(distance, referenceDistance));

        /// <summary>주변 소음이 ambientDb인 곳에서 이 소리(역거리 법칙 기준)가 들리는 최대 거리.</summary>
        public static float AudibleRadius(float sourceLevelDb, float ambientDb, AudioSaliencyConfig config)
        {
            float margin = sourceLevelDb - ambientDb - config.MaskingMarginDb;
            if (margin <= 0f)
                return config.ReferenceDistance;
            float radius = config.ReferenceDistance * Mathf.Pow(10f, margin / 20f);
            return Mathf.Min(radius, config.MaxHearingDistance);
        }

        /// <param name="listenerZone">듣는 NPC가 있는 장소. 주변 소음(마스킹) 기준.</param>
        /// <param name="sourceZone">소리가 난 장소. 예상 정도·습관화 구분 기준. null이면 listenerZone을 쓴다.</param>
        public static SaliencyResult Evaluate(
            in SoundEvent sound,
            string listenerId,
            Vector3 earPosition,
            ZoneProfile listenerZone,
            ZoneProfile sourceZone,
            HabituationState habituation,
            AudioSaliencyConfig config,
            float now)
        {
            ZoneProfile zone = listenerZone;
            ZoneProfile expectationZone = ExpectationZone(listenerZone, sourceZone);
            SoundProfile profile = sound.Profile;
            float distance = Vector3.Distance(sound.Position, earPosition);

            // 1) 들리긴 하나? (마스킹)
            float received = ReceivedLevelDb(in sound, distance, config.ReferenceDistance);
            float ambient = zone != null ? zone.AmbientDb : config.DefaultAmbientDb;
            float snr = received - ambient;
            bool audible = profile != null &&
                           distance <= config.MaxHearingDistance &&
                           snr >= config.MaskingMarginDb &&
                           !(config.InaudibleBeyondMaxDistance && sound.Attenuation.IsBeyondLogMaxDistance(distance));

            float loudness = audible ? Mathf.Clamp01(snr / config.LoudnessRangeDb) : 0f;

            // 2) 이상한 소리인가?
            //    장소가 있으면: 소리가 난 장소의 예상 목록 기준(도서관 NPC가 들은 공사장 소리는 '공사장 소리')
            //    장소가 없으면: 소리 자체의 희귀도
            float unexpectedness = expectationZone != null
                ? 1f - Mathf.Clamp01(expectationZone.GetExpectedness(profile))
                : (profile != null ? Mathf.Clamp01(profile.Rarity) : 0.5f);

            // 3) 처음 듣나? (습관화)
            float recovery = profile != null && profile.HabituationRecoverySeconds > 0f
                ? profile.HabituationRecoverySeconds
                : config.HabituationRecoverySeconds;
            float exposure = habituation != null
                ? habituation.GetExposure(profile, expectationZone, now, recovery)
                : 0f;
            float rate = profile != null ? profile.HabituationRate : 0f;
            float novelty = Mathf.Exp(-rate * exposure);

            float suddenness = profile != null ? profile.Suddenness : 0f;

            float weightSum = config.LoudnessWeight + config.UnexpectednessWeight + config.SuddennessWeight;
            float baseScore = weightSum <= 0f
                ? 0f
                : (config.LoudnessWeight * loudness +
                   config.UnexpectednessWeight * unexpectedness +
                   config.SuddennessWeight * suddenness) / weightSum;

            float habituationFactor = config.HabituationFloor + (1f - config.HabituationFloor) * novelty;
            float gate = Mathf.Clamp01((snr - config.MaskingMarginDb) / config.AudibilityRampDb);

            float total = audible ? Mathf.Clamp01(baseScore * habituationFactor * gate) : 0f;
            bool perceived = audible && total >= config.PerceptionThreshold;

            return new SaliencyResult(
                listenerId,
                in sound,
                zone != null ? zone.DisplayName : "(none)",
                expectationZone != null ? expectationZone.DisplayName : RarityLabel,
                distance,
                received,
                ambient,
                snr,
                audible,
                loudness,
                unexpectedness,
                novelty,
                suddenness,
                baseScore,
                habituationFactor,
                total,
                perceived,
                now);
        }
    }
}
