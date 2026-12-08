using GameEngineering.Perception.AudioSaliency;
using UnityEngine;
using UnityEngine.InputSystem;

namespace GameEngineering.Perception.AudioSaliency.Integration
{
    /// <summary>
    /// 고정 위치 테스트 음원. 키를 누르거나 일정 간격으로 소리를 재생하고 같은 순간 AudioSaliency.Emit을 호출한다.
    /// 실험을 반복할 때 "같은 위치·같은 소리"를 보장하기 위한 용도.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("Audio Saliency/Saliency Sound Emitter")]
    public sealed class SaliencySoundEmitter : MonoBehaviour
    {
        [SerializeField] private SoundProfile profile;
        [SerializeField] private Key triggerKey = Key.None;

        [Header("Auto Repeat (습관화 실험용)")]
        [SerializeField] private bool autoRepeat;
        [SerializeField, Min(0.2f)] private float repeatInterval = 4f;
        [SerializeField, Min(0f)] private float repeatJitter = 0.5f;

        [Header("Playback")]
        [SerializeField] private bool playAudio = true;
        [SerializeField, Min(1f)] private float audioMaxDistance = 50f;

        private AudioSource _source;
        private float _nextRepeatTime;
        private bool _warnedNoClip;

        public SoundProfile Profile => profile;
        public Key TriggerKey => triggerKey;
        public float LastEmitTime { get; private set; } = float.NegativeInfinity;

        private void Awake()
        {
            _source = gameObject.AddComponent<AudioSource>();
            _source.playOnAwake = false;
            _source.spatialBlend = 1f;
            _source.rolloffMode = AudioRolloffMode.Logarithmic;
            _source.minDistance = 1f;
            _source.maxDistance = audioMaxDistance;
            _source.dopplerLevel = 0f;
        }

        private void OnEnable()
        {
            _nextRepeatTime = Time.time + repeatInterval;
        }

        private void Update()
        {
            if (triggerKey != Key.None && Keyboard.current != null && Keyboard.current[triggerKey].wasPressedThisFrame)
                Emit();

            if (autoRepeat && Time.time >= _nextRepeatTime)
            {
                Emit();
                _nextRepeatTime = Time.time + repeatInterval + Random.Range(-repeatJitter, repeatJitter);
            }
        }

        [ContextMenu("Emit Now")]
        public void Emit()
        {
            if (profile == null)
            {
                Debug.LogWarning($"[AudioSaliency] {name}: SoundProfile이 비어 있습니다.", this);
                return;
            }

            AudioClip clip = profile.PickClip();
            float scale = profile.PlaybackVolume;
            if (playAudio && Application.isPlaying && clip != null)
                _source.PlayOneShot(clip, scale);
            else if (clip == null && !_warnedNoClip)
            {
                _warnedNoClip = true;
                Debug.Log($"[AudioSaliency] {profile.DisplayName}: 재생할 음원이 없어 소리 없이 계산만 합니다(수동 dB). " +
                          $"Resources/{profile.ResourcesFolder} 폴더에 음원을 넣으세요.", this);
            }

            LastEmitTime = Time.time;
            AudioSaliency.Report(_source, profile, clip, scale, name);
        }

        private void OnDrawGizmos()
        {
            Gizmos.color = new Color(1f, 0.3f, 0.3f, 0.9f);
            Gizmos.DrawSphere(transform.position, 0.25f);
        }

        private void OnDrawGizmosSelected()
        {
            if (profile == null)
                return;
            AudioSaliencyConfig config = AudioSaliency.Config;
            float radius = SaliencyCalculator.AudibleRadius(profile.SourceLevelDb, config.DefaultAmbientDb, config);
            Gizmos.color = new Color(1f, 0.3f, 0.3f, 0.6f);
            Gizmos.DrawWireSphere(transform.position, radius);
        }
    }
}
