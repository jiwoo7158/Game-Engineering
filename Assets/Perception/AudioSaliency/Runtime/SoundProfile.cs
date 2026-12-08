using UnityEngine;

namespace GameEngineering.Perception.AudioSaliency
{
    public enum SoundLevelSource
    {
        /// <summary>재생하는 AudioSource의 음원 크기(RMS)·볼륨으로 자동 계산. 오디오 정보가 없으면 Manual 값 사용.</summary>
        AutoFromAudio,
        /// <summary>sourceLevelDb를 그대로 사용(볼륨 무시). 감쇠는 AudioSource가 있으면 그 설정을 따른다.</summary>
        Manual
    }

    /// <summary>
    /// 소리 한 종류의 정적 정보. Saliency 계산 입력(크기·돌발성·희귀도·습관화)과
    /// 행동 쪽에서 해석할 의미 정보(Threat·Curiosity), 프롬프트용 설명을 담는다.
    /// </summary>
    [CreateAssetMenu(menuName = "Audio Saliency/Sound Profile", fileName = "Sound_New")]
    public sealed class SoundProfile : ScriptableObject
    {
        [SerializeField] private string displayName = "";

        [Tooltip("3레벨 AI 프롬프트에 들어갈 소리 설명. 예: 큰 충돌음, 사람들 발소리. 비우면 displayName 사용")]
        [SerializeField] private string promptDescription = "";

        [Header("Level (크기)")]
        [SerializeField] private SoundLevelSource levelSource = SoundLevelSource.AutoFromAudio;
        [Tooltip("Manual이거나 오디오 정보가 없을 때 쓰는 기준 크기(dB, 1m/최소 거리 안). 예: 일상 60, 공 85, 우당탕 110, 총성 140")]
        [SerializeField, Range(0f, 160f)] private float sourceLevelDb = 80f;

        [Header("Saliency 입력")]
        [Tooltip("돌발성. 갑자기 터지는 소리일수록 1, 서서히 이어지는 소리일수록 0")]
        [SerializeField, Range(0f, 1f)] private float suddenness = 0.5f;
        [Tooltip("희귀도. 장소 정보가 없을 때 '예상 밖 정도'로 쓴다. 총성 1(드묾) ~ 발소리 0.1(흔함)")]
        [SerializeField, Range(0f, 1f)] private float rarity = 0.5f;

        [Header("Habituation (습관화)")]
        [Tooltip("한 번 들을 때마다 익숙해지는 속도 λ. 클수록 빨리 무뎌진다. 위험한 소리는 작게.")]
        [SerializeField, Min(0f)] private float habituationRate = 0.5f;
        [Tooltip("익숙함이 1/e로 줄어드는 시간(초). 0이면 AudioSaliencyConfig 기본값 사용")]
        [SerializeField, Min(0f)] private float habituationRecoverySeconds = 0f;

        [Header("Meaning (Saliency 계산에는 사용하지 않음, 행동 쪽에서 해석)")]
        [SerializeField, Range(0f, 1f)] private float threat = 0f;
        [SerializeField, Range(0f, 1f)] private float curiosity = 0f;
        [SerializeField, Range(0f, 1f)] private float memoryImportance = 0.5f;

        [Header("Playback (SaliencySound·테스트용 재생)")]
        [Tooltip("비어 있으면 Resources/<resourcesFolder> 안의 AudioClip을 자동으로 불러온다")]
        [SerializeField] private AudioClip[] clips = new AudioClip[0];
        [SerializeField] private string resourcesFolder = "";
        [SerializeField, Range(0f, 1f)] private float playbackVolume = 1f;

        [System.NonSerialized] private AudioClip[] _loadedClips;

        public string DisplayName => string.IsNullOrWhiteSpace(displayName) ? name : displayName;
        public string PromptDescription => string.IsNullOrWhiteSpace(promptDescription) ? DisplayName : promptDescription;
        public SoundLevelSource LevelSource => levelSource;
        public float SourceLevelDb => sourceLevelDb;
        public float Suddenness => suddenness;
        public float Rarity => rarity;
        public float HabituationRate => habituationRate;
        public float HabituationRecoverySeconds => habituationRecoverySeconds;
        public float Threat => threat;
        public float Curiosity => curiosity;
        public float MemoryImportance => memoryImportance;
        public float PlaybackVolume => playbackVolume;
        public string ResourcesFolder => resourcesFolder;

        /// <summary>재생할 클립을 하나 고른다. 없으면 null.</summary>
        public AudioClip PickClip()
        {
            AudioClip[] pool = clips != null && clips.Length > 0 ? clips : LoadFromResources();
            if (pool == null || pool.Length == 0)
                return null;
            return pool[Random.Range(0, pool.Length)];
        }

        private AudioClip[] LoadFromResources()
        {
            if (_loadedClips != null || string.IsNullOrWhiteSpace(resourcesFolder))
                return _loadedClips;
            _loadedClips = Resources.LoadAll<AudioClip>(resourcesFolder);
            return _loadedClips;
        }

        /// <summary>테스트·런타임 생성용.</summary>
        public static SoundProfile CreateRuntime(
            string name,
            float sourceLevelDb,
            float suddenness,
            float habituationRate,
            float threat = 0f,
            float curiosity = 0f,
            float recoverySeconds = 0f,
            float rarity = 0.5f,
            SoundLevelSource levelSource = SoundLevelSource.Manual,
            string promptDescription = "")
        {
            var profile = CreateInstance<SoundProfile>();
            profile.name = name;
            profile.displayName = name;
            profile.promptDescription = promptDescription ?? "";
            profile.levelSource = levelSource;
            profile.sourceLevelDb = sourceLevelDb;
            profile.suddenness = Mathf.Clamp01(suddenness);
            profile.rarity = Mathf.Clamp01(rarity);
            profile.habituationRate = Mathf.Max(0f, habituationRate);
            profile.habituationRecoverySeconds = Mathf.Max(0f, recoverySeconds);
            profile.threat = Mathf.Clamp01(threat);
            profile.curiosity = Mathf.Clamp01(curiosity);
            return profile;
        }

        private void OnValidate()
        {
            _loadedClips = null;
        }
    }
}
