using UnityEngine;

namespace GameEngineering.Perception.AudioSaliency.Integration
{
    /// <summary>
    /// 이벤트에 소리를 붙이는 가장 쉬운 방법. 이벤트 오브젝트에 붙이고 Play()를 호출하면
    /// 소리 재생 + 크기 자동 계산 + Saliency 계산을 한 번에 한다.
    ///
    ///   SaliencyReport report = GetComponent&lt;SaliencySound&gt;().Play();
    ///
    /// 음원은 SoundProfile의 Clips(또는 Resources 폴더)에서 고른다. 비어 있으면 AudioSource.clip을 쓴다.
    /// 3D 감쇠는 이 오브젝트의 AudioSource 설정을 따른다(Inspector에서 조정).
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(AudioSource))]
    [AddComponentMenu("Audio Saliency/Saliency Sound")]
    public sealed class SaliencySound : MonoBehaviour
    {
        [SerializeField] private SoundProfile profile;
        [Tooltip("켜면 오브젝트가 활성화될 때 자동 재생(이벤트 프리팹을 생성해서 쓰는 경우)")]
        [SerializeField] private bool playOnEnable;
        [Tooltip("비우면 오브젝트 이름")]
        [SerializeField] private string sourceId = "";

        private AudioSource _source;
        private bool _warnedNoClip;

        public SoundProfile Profile => profile;
        public SaliencyReport LastReport { get; private set; } = SaliencyReport.Empty;

        public AudioSource Source
        {
            get
            {
                if (_source == null)
                {
                    _source = GetComponent<AudioSource>();
                    _source.playOnAwake = false;
                }
                return _source;
            }
        }

        private void Reset()
        {
            AudioSource source = GetComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 1f;
            source.rolloffMode = AudioRolloffMode.Logarithmic;
            source.minDistance = 1f;
            source.maxDistance = 50f;
        }

        private void OnEnable()
        {
            if (playOnEnable && Application.isPlaying)
                Play();
        }

        public void SetProfile(SoundProfile value) => profile = value;

        /// <summary>현재 위치에서 재생하고 Saliency를 계산한다.</summary>
        public SaliencyReport Play() => Play(null, 1f, 0, null);

        /// <param name="eventId">외부 사건 ID(있으면). 0이면 자동 발급.</param>
        /// <param name="payload">원본 사건 정보(있으면). 결과에 그대로 실려 전달된다.</param>
        public SaliencyReport Play(AudioClip clipOverride, float volumeScale, long eventId, object payload)
        {
            if (profile == null)
            {
                Debug.LogWarning($"[AudioSaliency] {name}: SoundProfile이 비어 있습니다.", this);
                return SaliencyReport.Empty;
            }

            AudioClip clip = clipOverride != null ? clipOverride : profile.PickClip();
            if (clip == null)
                clip = Source.clip;

            float scale = Mathf.Max(0f, volumeScale) * profile.PlaybackVolume;
            if (clip != null)
                Source.PlayOneShot(clip, scale);
            else if (!_warnedNoClip)
            {
                _warnedNoClip = true;
                Debug.Log($"[AudioSaliency] {profile.DisplayName}: 재생할 음원이 없어 소리 없이 계산만 합니다(수동 dB 사용).", this);
            }

            LastReport = AudioSaliency.Report(Source, profile, clip, scale,
                string.IsNullOrEmpty(sourceId) ? name : sourceId, eventId, payload);
            return LastReport;
        }
    }
}
