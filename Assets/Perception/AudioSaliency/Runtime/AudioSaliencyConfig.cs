using UnityEngine;

namespace GameEngineering.Perception.AudioSaliency
{
    /// <summary>
    /// 가중치·임계값·시간 상수. 정답이 아니라 초기값이며 테스트로 조정한다.
    ///
    /// Total = Base × HabituationFactor × AudibilityGate
    ///   Base              = (wL·RelativeLoudness + wU·Unexpectedness + wS·Suddenness) / (wL+wU+wS)
    ///   HabituationFactor = floor + (1 − floor)·Novelty,  Novelty = exp(−λ·h)
    ///   AudibilityGate    = clamp01(SNR / audibilityRampDb)
    ///
    /// 장소(AcousticZone)는 선택 사항이다.
    ///   주변 소음   : 듣는 NPC가 있는 장소 → 없으면 defaultAmbientDb
    ///   예상 밖 정도: 소리가 난 장소 → 듣는 장소 → 없으면 소리의 희귀도(rarity)
    /// </summary>
    [CreateAssetMenu(menuName = "Audio Saliency/Config", fileName = "AudioSaliencyConfig")]
    public sealed class AudioSaliencyConfig : ScriptableObject
    {
        [Header("Weights (합이 1이 아니어도 자동 정규화)")]
        [SerializeField, Min(0f)] private float loudnessWeight = 0.45f;
        [SerializeField, Min(0f)] private float unexpectednessWeight = 0.35f;
        [SerializeField, Min(0f)] private float suddennessWeight = 0.20f;

        [Header("Loudness (dB)")]
        [Tooltip("자동 계산 보정값: 음원의 디지털 크기(dBFS)를 게임 내 dB로 바꿀 때 더하는 값. 0 dBFS(최대 크기)의 소리가 볼륨 1에서 이 dB가 된다")]
        [SerializeField, Range(40f, 160f)] private float calibrationDb = 100f;
        [Tooltip("주변 소음보다 이만큼 크면 RelativeLoudness = 1")]
        [SerializeField, Min(1f)] private float loudnessRangeDb = 30f;
        [Tooltip("SNR이 이 값보다 작으면 못 들은 것(마스킹)")]
        [SerializeField] private float maskingMarginDb = 0f;
        [Tooltip("SNR 0 → 이 값까지 점수를 서서히 열어 준다")]
        [SerializeField, Min(0.01f)] private float audibilityRampDb = 6f;
        [Tooltip("AudioSource 정보 없이 Emit한 소리의 기준 거리(이 거리 안에서는 감쇠 없음)")]
        [SerializeField, Min(0.01f)] private float referenceDistance = 1f;
        [Tooltip("이 거리 밖의 NPC는 계산하지 않는다(비용 상한)")]
        [SerializeField, Min(1f)] private float maxHearingDistance = 80f;
        [Tooltip("켜면 Logarithmic 감쇠 소리는 AudioSource Max Distance 밖에서 들리지 않음으로 처리한다(Linear와 같은 규칙). " +
                 "끄면 Unity 오디오와 똑같이 Max Distance 밖에서도 그 크기가 유지된다(작은 Max Distance가 더 멀리 인지되는 역전이 생길 수 있음)")]
        [SerializeField] private bool inaudibleBeyondMaxDistance = true;

        [Header("장소가 없을 때")]
        [Tooltip("장소 정보가 없을 때 쓰는 전역 주변 소음(dB)")]
        [SerializeField, Range(0f, 130f)] private float defaultAmbientDb = 50f;

        [Header("Habituation")]
        [Tooltip("완전히 익숙해져도 남는 반응 비율")]
        [SerializeField, Range(0f, 1f)] private float habituationFloor = 0.2f;
        [SerializeField, Min(0.1f)] private float habituationRecoverySeconds = 30f;
        [Tooltip("이 시간 안에 같은 종류·같은 출처의 소리가 다시 나면 습관화에서는 한 번으로 센다(공이 튀는 소리 등)")]
        [SerializeField, Min(0f)] private float habituationRefractorySeconds = 1f;

        [Header("Attention decay")]
        [Tooltip("현재 주목도가 1/e로 식는 시간(초)")]
        [SerializeField, Min(0.1f)] private float attentionTau = 10f;

        [Header("Thresholds")]
        [SerializeField, Range(0f, 1f)] private float perceptionThreshold = 0.25f;
        [SerializeField, Range(0f, 1f)] private float reactionThreshold = 0.5f;

        [Header("Recent history (3레벨 프롬프트용)")]
        [SerializeField, Min(1)] private int recentHistoryPerNpc = 8;

        public float LoudnessWeight => loudnessWeight;
        public float UnexpectednessWeight => unexpectednessWeight;
        public float SuddennessWeight => suddennessWeight;
        public float CalibrationDb => calibrationDb;
        public float LoudnessRangeDb => loudnessRangeDb;
        public float MaskingMarginDb => maskingMarginDb;
        public float AudibilityRampDb => audibilityRampDb;
        public float ReferenceDistance => referenceDistance;
        public float MaxHearingDistance => maxHearingDistance;
        public bool InaudibleBeyondMaxDistance => inaudibleBeyondMaxDistance;
        public float DefaultAmbientDb => defaultAmbientDb;
        public float HabituationFloor => habituationFloor;
        public float HabituationRecoverySeconds => habituationRecoverySeconds;
        public float HabituationRefractorySeconds => habituationRefractorySeconds;
        public float AttentionTau => attentionTau;
        public float PerceptionThreshold => perceptionThreshold;
        public float ReactionThreshold => reactionThreshold;
        public int RecentHistoryPerNpc => recentHistoryPerNpc;

        /// <summary>
        /// 실행 중 조정용(테스트 벤치 슬라이더 등). 에셋을 직접 바꾸지 않도록 Instantiate한 복사본에만 쓸 것.
        /// </summary>
        public void SetDefaultAmbientDb(float value) => defaultAmbientDb = Mathf.Clamp(value, 0f, 130f);

        public static AudioSaliencyConfig CreateDefault()
        {
            var config = CreateInstance<AudioSaliencyConfig>();
            config.name = "AudioSaliencyConfig (Default)";
            return config;
        }
    }
}
