using System.Collections.Generic;
using UnityEngine;

namespace GameEngineering.Perception.AudioSaliency.Integration
{
    /// <summary>
    /// 기존 공 충돌(ThrowableImpact.ImpactOccurred)을 Saliency로 넘긴다. 팀원 코드는 수정하지 않는다.
    ///
    /// 같은 프레임 끝(LateUpdate)에 ThrowableImpactAudio가 실제로 재생한 AudioSource를 찾아
    /// 그 음원·볼륨·3D 감쇠 설정으로 계산한다. 그래서 오디오 설정이 바뀌어도 자동으로 따라간다.
    /// - 동시 재생 한도 때문에 소리가 재생되지 않았으면 NPC도 듣지 않은 것으로 처리한다.
    /// - 씬에 ThrowableImpactAudio가 없으면 프로필의 수동 dB + 속도 보정으로 계산한다.
    /// 결과의 Sound.Payload에 원본 ThrowableImpact.ImpactInfo가 실린다.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("Audio Saliency/Impact Sound Adapter")]
    public sealed class ImpactSoundAdapter : MonoBehaviour
    {
        [SerializeField] private SoundProfile impactProfile;

        [Header("ThrowableImpactAudio가 없을 때만 사용")]
        [SerializeField, Min(0.1f)] private float fallbackFullVolumeSpeed = 10f;
        [SerializeField, Range(0f, 1f)] private float fallbackQuietVolume = 0.15f;
        [SerializeField, Range(0.01f, 1f)] private float fallbackMaxVolume = 0.8f;

        private readonly List<ThrowableImpact.ImpactInfo> _pending = new();
        private readonly HashSet<AudioSource> _claimed = new();
        private ThrowableImpactAudio _impactAudio;
        private bool _searchedAudio;

        private void OnEnable()
        {
            ThrowableImpact.ImpactOccurred -= OnImpact;
            ThrowableImpact.ImpactOccurred += OnImpact;
        }

        private void OnDisable()
        {
            ThrowableImpact.ImpactOccurred -= OnImpact;
            _pending.Clear();
        }

        private void OnImpact(ThrowableImpact.ImpactInfo info)
        {
            if (!isActiveAndEnabled || impactProfile == null)
                return;
            if (float.IsNaN(info.RelativeSpeed) || float.IsInfinity(info.RelativeSpeed))
                return;
            _pending.Add(info);
        }

        private void LateUpdate()
        {
            if (_pending.Count == 0)
                return;

            if (!_searchedAudio || _impactAudio == null)
            {
                _impactAudio = FindAnyObjectByType<ThrowableImpactAudio>();
                _searchedAudio = true;
            }

            _claimed.Clear();
            foreach (ThrowableImpact.ImpactInfo info in _pending)
            {
                string sourceId = info.Owner != null ? info.Owner.name : "unknown";

                if (_impactAudio != null && _impactAudio.isActiveAndEnabled)
                {
                    AudioSource voice = FindVoice(info.Position);
                    if (voice == null)
                        continue; // 실제로 재생되지 않은 소리(동시 재생 한도 초과)
                    _claimed.Add(voice);
                    AudioSaliency.Report(voice, impactProfile, voice.clip, 1f, sourceId, info.EventId, info);
                }
                else
                {
                    var sound = new SoundEvent(impactProfile, info.Position, info.TimeStamp,
                        FallbackLevelDb(info.RelativeSpeed), sourceId, info.EventId, info);
                    AudioSaliency.Emit(in sound);
                }
            }
            _pending.Clear();
        }

        private AudioSource FindVoice(Vector3 position)
        {
            AudioSource best = null;
            float bestSqr = 0.0025f; // 5cm 이내
            foreach (AudioSource source in _impactAudio.GetComponentsInChildren<AudioSource>())
            {
                if (source == null || !source.isPlaying || source.clip == null || _claimed.Contains(source))
                    continue;
                if (source.time > 0.15f)
                    continue; // 이번 프레임에 시작한 소리만
                float sqr = (source.transform.position - position).sqrMagnitude;
                if (sqr <= bestSqr)
                {
                    bestSqr = sqr;
                    best = source;
                }
            }
            return best;
        }

        private float FallbackLevelDb(float speed)
        {
            float intensity = Mathf.Clamp01(speed / Mathf.Max(0.1f, fallbackFullVolumeSpeed));
            float loud = Mathf.Max(0.01f, fallbackMaxVolume);
            float volume = Mathf.Lerp(Mathf.Min(fallbackQuietVolume, loud), loud, intensity);
            return impactProfile.SourceLevelDb + 20f * Mathf.Log10(Mathf.Max(0.0001f, volume) / loud);
        }
    }
}
