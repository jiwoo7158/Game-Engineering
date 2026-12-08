using GameEngineering.Perception.AudioSaliency;
using GameEngineering.Perception.AudioSaliency.Integration;
using UnityEngine;

namespace GameEngineering.DemoEval
{
    /// <summary>
    /// 클릭 지점에서 팀원의 소음(PlayerNoiseEvent, 짧고 큰 경적)을 낸다. 원래는 플레이어 위치에서 N키로 내는 소리.
    /// 음원·프로필·볼륨을 비워 두면 씬의 PlayerNoiseEvent(플레이어) 설정을 그대로 쓴다.
    /// </summary>
    [CreateAssetMenu(menuName = "DemoEval/Events/Noise", fileName = "Event_Noise")]
    public sealed class NoiseDemoEvent : SaliencyDemoEventBase
    {
        [Tooltip("비우면 PlayerNoiseEvent의 Noise Clip")]
        [SerializeField] private AudioClip noiseClip;
        [Tooltip("비우면 PlayerNoiseEvent가 쓰는 프로필(지정값 또는 실행 중 만든 기본 프로필)")]
        [SerializeField] private SoundProfile profile;
        [Tooltip("0이면 PlayerNoiseEvent의 Volume")]
        [SerializeField, Range(0f, 1f)] private float volume;
        [Tooltip("소리 높이(지면 기준, m). PlayerNoiseEvent와 같은 1.3m")]
        [SerializeField] private float height = 1.3f;

        public override DemoEventHandle Trigger(Vector3 point, DemoEventContext context)
        {
            AudioClip clip = noiseClip != null
                ? noiseClip
                : ReadTeamField<AudioClip>(typeof(PlayerNoiseEvent), "noiseClip");
            SoundProfile soundProfile = profile != null
                ? profile
                : ReadTeamField<SoundProfile>(typeof(PlayerNoiseEvent), "profile") ??
                  ReadTeamField<SoundProfile>(typeof(PlayerNoiseEvent), "runtimeProfile");
            if (clip == null || soundProfile == null)
            {
                Debug.LogWarning($"[DemoEval] {DisplayName}: 소음 음원이나 SoundProfile을 찾지 못했습니다. " +
                                 "플레이어의 PlayerNoiseEvent 설정을 확인하거나 이벤트 에셋에 지정해 주세요.", this);
                return null;
            }
            float gain = volume > 0f ? volume : ReadTeamFloat(typeof(PlayerNoiseEvent), "volume", 0.6f);

            string sourceId = NextSourceId("DemoNoise");
            SaliencyDemoHandle handle = CreateHandle(point, sourceId);

            // PlayerNoiseEvent의 PlayerNoiseEmitter와 같은 AudioSource 설정
            var emitterObject = new GameObject(sourceId);
            emitterObject.transform.position = point + Vector3.up * height;
            var source = emitterObject.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 1f;
            source.rolloffMode = AudioRolloffMode.Logarithmic;
            source.minDistance = 1f;
            source.maxDistance = 30f;
            source.dopplerLevel = 0f;
            var sound = emitterObject.AddComponent<SaliencySound>();
            sound.SetProfile(soundProfile);
            sound.Play(clip, gain, 0, null);
            Destroy(emitterObject, clip.length + 0.5f);
            return handle;
        }
    }
}
