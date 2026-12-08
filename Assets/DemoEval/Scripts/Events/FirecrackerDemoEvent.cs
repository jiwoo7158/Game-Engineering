using GameEngineering.Perception.AudioSaliency;
using UnityEngine;

namespace GameEngineering.DemoEval
{
    /// <summary>
    /// 클릭 지점에 팀원의 폭죽(PlayerFirecrackerProjectile)을 놓는다. 심지가 타면 터지면서 AudioSaliency로 소리를 알린다.
    /// 음원·프로필·볼륨을 비워 두면 씬의 PlayerFirecrackerEvent(플레이어) 설정을 그대로 쓴다.
    /// </summary>
    [CreateAssetMenu(menuName = "DemoEval/Events/Firecracker", fileName = "Event_Firecracker")]
    public sealed class FirecrackerDemoEvent : SaliencyDemoEventBase
    {
        [Tooltip("비우면 PlayerFirecrackerEvent의 Explosion Clip")]
        [SerializeField] private AudioClip explosionClip;
        [Tooltip("비우면 PlayerFirecrackerEvent의 Profile, 그것도 없으면 Resources/PlayerEvents/Sound_Firecracker")]
        [SerializeField] private SoundProfile profile;
        [Tooltip("0이면 PlayerFirecrackerEvent의 Volume")]
        [SerializeField, Range(0f, 1f)] private float volume;
        [Tooltip("0이면 PlayerFirecrackerEvent의 Fuse Seconds")]
        [SerializeField, Min(0f)] private float fuseSeconds;

        public override DemoEventHandle Trigger(Vector3 point, DemoEventContext context)
        {
            AudioClip clip = explosionClip != null
                ? explosionClip
                : ReadTeamField<AudioClip>(typeof(PlayerFirecrackerEvent), "explosionClip");
            SoundProfile soundProfile = profile != null
                ? profile
                : ReadTeamField<SoundProfile>(typeof(PlayerFirecrackerEvent), "profile") ??
                  Resources.Load<SoundProfile>("PlayerEvents/Sound_Firecracker");
            if (clip == null || soundProfile == null)
            {
                Debug.LogWarning($"[DemoEval] {DisplayName}: 폭죽 음원이나 SoundProfile을 찾지 못했습니다. 이벤트 에셋에 지정해 주세요.", this);
                return null;
            }
            float gain = volume > 0f ? volume : ReadTeamFloat(typeof(PlayerFirecrackerEvent), "volume", 0.7f);
            float fuse = fuseSeconds > 0f ? fuseSeconds : ReadTeamFloat(typeof(PlayerFirecrackerEvent), "fuseSeconds", 1.2f);

            string sourceId = NextSourceId("DemoFirecracker");
            SaliencyDemoHandle handle = CreateHandle(point, sourceId);

            // PlayerFirecrackerEvent가 던질 때와 같은 구성. 던지지 않고 클릭 지점에 놓는다.
            GameObject projectile = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            projectile.name = sourceId;
            projectile.transform.position = point + Vector3.up * 0.1f;
            projectile.transform.localScale = Vector3.one * 0.14f;
            var body = projectile.AddComponent<Rigidbody>();
            body.mass = 0.1f;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            projectile.AddComponent<PlayerFirecrackerProjectile>().Initialize(clip, soundProfile, Mathf.Max(0.1f, fuse), gain, true);
            return handle;
        }
    }
}
