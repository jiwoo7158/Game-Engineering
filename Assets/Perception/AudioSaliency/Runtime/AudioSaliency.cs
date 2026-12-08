using System;
using System.Collections.Generic;
using UnityEngine;

namespace GameEngineering.Perception.AudioSaliency
{
    /// <summary>
    /// 협업용 공개 API(얇은 static 창구). 내부 상태는 AudioSaliencySystem 인스턴스가 가진다.
    ///
    ///   Report              : 재생한 AudioSource로 소리를 알림 — 크기·감쇠 자동 계산 (AudioSaliency.Audio.cs)
    ///   Emit                : 오디오 없이 위치·크기만으로 소리를 알림
    ///   Evaluate            : 순수 계산(상태 변경 없음) — 테스트·디버그
    ///   GetCurrentSaliency  : 중요도 계산기가 호출 — 시간 감쇠된 현재 주목도(0~1)
    ///   OnSoundPerceived    : 인지 임계값을 넘었을 때만 — 2레벨 행동·기억 시스템이 구독
    /// </summary>
    public static partial class AudioSaliency
    {
        private static AudioSaliencySystem s_system;
        private static Func<Vector3, ZoneProfile> s_zoneResolver;

        public static event Action<string, SaliencyResult> OnSoundPerceived;
        public static event Action<SaliencyResult> OnSoundEvaluated;
        public static event Action<SoundEvent> OnSoundEmitted;

        public static AudioSaliencySystem System
        {
            get
            {
                if (s_system == null)
                    CreateSystem(null);
                return s_system;
            }
        }

        public static AudioSaliencyConfig Config => System.Config;
        public static IReadOnlyList<IHearingAgent> Agents => System.Agents;

        /// <summary>설정 에셋을 지정한다. null이면 코드 기본값.</summary>
        public static void Configure(AudioSaliencyConfig config)
        {
            if (s_system == null)
                CreateSystem(config);
            else
                s_system.Config = config;
        }

        public static bool Register(IHearingAgent agent) => System.Register(agent);
        public static void Unregister(IHearingAgent agent) => s_system?.Unregister(agent);

        public static SaliencyResult Evaluate(in SoundEvent sound, IHearingAgent listener) =>
            System.Evaluate(in sound, listener);

        /// <summary>오디오 없이 계산만 할 때. 보통은 Report(audioSource, profile)를 쓴다.</summary>
        public static SaliencyReport Emit(in SoundEvent sound) => System.Emit(in sound);

        /// <summary>Saliency가 이 씬에서 동작 중이고 해당 NPC가 등록돼 있는가.</summary>
        public static bool IsActiveFor(string npcId) => s_system != null && s_system.IsRegistered(npcId);

        public static void GetRecentPerceived(string npcId, float windowSeconds, List<SaliencyResult> output)
        {
            if (s_system == null) { output.Clear(); return; }
            s_system.GetRecentPerceived(npcId, windowSeconds, output);
        }

        public static float GetCurrentSaliency(string npcId) => s_system?.GetCurrentSaliency(npcId) ?? 0f;

        public static bool TryGetLastResult(string npcId, out SaliencyResult result)
        {
            if (s_system != null)
                return s_system.TryGetLastResult(npcId, out result);
            result = default;
            return false;
        }

        public static void ResetState() => s_system?.ResetState();

        /// <summary>위치 → 장소 조회 함수를 등록한다(소리가 난 장소 판정용). AcousticZone이 자동 등록.</summary>
        public static void SetZoneResolver(Func<Vector3, ZoneProfile> resolver)
        {
            s_zoneResolver = resolver;
            if (s_system != null)
                s_system.ZoneResolver = resolver;
        }

        private static void CreateSystem(AudioSaliencyConfig config)
        {
            s_system = new AudioSaliencySystem(config, () => Time.time) { ZoneResolver = s_zoneResolver };
            s_system.SoundPerceived += (id, result) => OnSoundPerceived?.Invoke(id, result);
            s_system.SoundEvaluated += result => OnSoundEvaluated?.Invoke(result);
            s_system.SoundEmitted += sound => OnSoundEmitted?.Invoke(sound);
        }

        // Enter Play Mode 설정과 관계없이 플레이마다 static 상태를 비운다(팀 코드와 같은 방식).
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            s_system = null;
            s_zoneResolver = null;
            OnSoundPerceived = null;
            OnSoundEvaluated = null;
            OnSoundEmitted = null;
            SoundEvent.ResetIds();
        }
    }
}
