using UnityEngine;

namespace GameEngineering.Perception.AudioSaliency
{
    public static partial class AudioSaliency
    {
        /// <summary>
        /// 이미 재생한(또는 재생할) AudioSource로 소리 사건을 알린다. 크기와 거리 감쇠를 자동 계산한다.
        ///
        ///   audioSource.Play();
        ///   AudioSaliency.Report(audioSource, soundProfile);
        ///
        /// 크기: profile이 AutoFromAudio면 음원 크기(dBFS) + 볼륨 + Config 보정값,
        ///       Manual이거나 음원을 읽을 수 없으면 profile의 수동 dB.
        /// 감쇠: 그 AudioSource의 3D 설정(rolloff, min/max distance, spatial blend)을 그대로 쓴다.
        /// </summary>
        /// <param name="clip">PlayOneShot처럼 source.clip과 다른 클립을 재생했다면 그 클립.</param>
        /// <param name="volumeScale">PlayOneShot의 volumeScale.</param>
        /// <param name="eventId">외부 사건 ID(예: 공 충돌 EventId). 0이면 자동 발급.</param>
        /// <param name="payload">원본 사건 정보. 그대로 결과에 실려 전달된다.</param>
        public static SaliencyReport Report(
            AudioSource source,
            SoundProfile profile,
            AudioClip clip = null,
            float volumeScale = 1f,
            string sourceId = null,
            long eventId = 0,
            object payload = null)
        {
            if (source == null || profile == null)
            {
                Debug.LogWarning("[AudioSaliency] Report: AudioSource 또는 SoundProfile이 비어 있습니다.");
                return SaliencyReport.Empty;
            }

            SoundEvent sound = CreateEvent(source, profile, clip, volumeScale, sourceId, eventId, payload);
            return Emit(in sound);
        }

        /// <summary>Report와 같은 방식으로 사건만 만든다(상태 변경 없음, 미리보기용).</summary>
        public static SoundEvent CreateEvent(
            AudioSource source,
            SoundProfile profile,
            AudioClip clip = null,
            float volumeScale = 1f,
            string sourceId = null,
            long eventId = 0,
            object payload = null)
        {
            AudioClip playedClip = clip != null ? clip : source.clip;
            float levelDb;
            string origin;

            float? dbfs = profile.LevelSource == SoundLevelSource.AutoFromAudio
                ? ClipLoudness.GetDbfs(playedClip)
                : null;

            if (dbfs.HasValue)
            {
                float volume = Mathf.Max(0.00001f, source.volume * Mathf.Max(0f, volumeScale));
                levelDb = Config.CalibrationDb + dbfs.Value + 20f * Mathf.Log10(volume);
                origin = "auto";
            }
            else
            {
                levelDb = profile.SourceLevelDb;
                origin = profile.LevelSource == SoundLevelSource.Manual ? "manual" : "manual(fallback)";
            }

            AnimationCurve curve = source.rolloffMode == AudioRolloffMode.Custom
                ? source.GetCustomCurve(AudioSourceCurveType.CustomRolloff)
                : null;
            var attenuation = new SoundAttenuation(
                source.rolloffMode, source.minDistance, source.maxDistance, source.spatialBlend, curve);

            return new SoundEvent(
                profile,
                source.transform.position,
                Time.time,
                levelDb,
                attenuation,
                origin,
                string.IsNullOrEmpty(sourceId) ? source.gameObject.name : sourceId,
                eventId,
                payload);
        }
    }
}
