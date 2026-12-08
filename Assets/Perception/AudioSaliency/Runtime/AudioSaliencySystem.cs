using System;
using System.Collections.Generic;
using UnityEngine;

namespace GameEngineering.Perception.AudioSaliency
{
    /// <summary>
    /// 상태를 가진 실제 구현. static 창구(AudioSaliency)와 분리해 테스트마다 새로 만들 수 있게 했다.
    /// 시간은 생성자에서 받은 시계 함수로 읽는다(EditMode 테스트에서 시간을 직접 넘기기 위함).
    /// </summary>
    public sealed class AudioSaliencySystem
    {
        private sealed class AgentRecord
        {
            public IHearingAgent Agent;
            public AttentionTrace Trace;
            public SaliencyResult LastResult;
            public bool HasLastResult;
            public readonly List<SaliencyResult> RecentPerceived = new();
        }

        private readonly List<AgentRecord> _records = new();
        private readonly Dictionary<string, AgentRecord> _byId = new(StringComparer.Ordinal);
        private readonly List<IHearingAgent> _agentView = new();
        private readonly Func<float> _clock;
        private AudioSaliencyConfig _config;

        /// <summary>범위 안에서 계산된 모든 결과(마스킹 포함). 로그·디버그용.</summary>
        public event Action<SaliencyResult> SoundEvaluated;

        /// <summary>인지 임계값을 넘은 결과만. 2레벨 행동·기억 시스템이 구독할 자리.</summary>
        public event Action<string, SaliencyResult> SoundPerceived;

        /// <summary>Emit이 호출될 때마다(듣는 NPC가 없어도).</summary>
        public event Action<SoundEvent> SoundEmitted;

        public AudioSaliencySystem(AudioSaliencyConfig config, Func<float> clock)
        {
            _config = config != null ? config : AudioSaliencyConfig.CreateDefault();
            _clock = clock ?? (() => 0f);
        }

        public AudioSaliencyConfig Config
        {
            get => _config;
            set => _config = value != null ? value : AudioSaliencyConfig.CreateDefault();
        }

        public float Now => _clock();

        /// <summary>
        /// 위치 → 장소 조회 함수. 소리가 난 장소를 알아내는 데 쓴다(Integration의 AcousticZone이 등록).
        /// 없으면 소리의 출처 장소를 모르는 것으로 보고 듣는 장소를 쓴다.
        /// </summary>
        public Func<Vector3, ZoneProfile> ZoneResolver { get; set; }

        private ZoneProfile ResolveZone(Vector3 position) => ZoneResolver?.Invoke(position);
        public IReadOnlyList<IHearingAgent> Agents => _agentView;

        public bool Register(IHearingAgent agent)
        {
            if (agent == null || string.IsNullOrWhiteSpace(agent.Id))
            {
                Debug.LogWarning("[AudioSaliency] ID가 없는 청취자는 등록할 수 없습니다.");
                return false;
            }

            if (_byId.TryGetValue(agent.Id, out AgentRecord existing))
            {
                if (ReferenceEquals(existing.Agent, agent))
                    return true;
                Debug.LogWarning($"[AudioSaliency] 중복 청취자 ID '{agent.Id}'. 나중에 등록된 쪽은 무시합니다.");
                return false;
            }

            var record = new AgentRecord { Agent = agent };
            _records.Add(record);
            _byId.Add(agent.Id, record);
            _agentView.Add(agent);
            return true;
        }

        public void Unregister(IHearingAgent agent)
        {
            if (agent == null || string.IsNullOrWhiteSpace(agent.Id))
                return;
            if (!_byId.TryGetValue(agent.Id, out AgentRecord record) || !ReferenceEquals(record.Agent, agent))
                return;
            _byId.Remove(agent.Id);
            _records.Remove(record);
            _agentView.Remove(agent);
        }

        /// <summary>① 순수 계산. 습관화·주목도를 바꾸지 않는다.</summary>
        public SaliencyResult Evaluate(in SoundEvent sound, IHearingAgent listener)
        {
            if (listener == null)
                throw new ArgumentNullException(nameof(listener));
            return SaliencyCalculator.Evaluate(
                in sound, listener.Id, listener.EarPosition, listener.CurrentZone,
                ResolveZone(sound.Position), listener.Habituation, _config, _clock());
        }

        /// <summary>② 사건 발생. 범위 안 NPC 판정 + 습관화 갱신 + 주목도 캐시 + 이벤트 발행.</summary>
        /// <returns>NPC별 결과 묶음</returns>
        public SaliencyReport Emit(in SoundEvent sound)
        {
            if (sound.Profile == null)
            {
                Debug.LogWarning("[AudioSaliency] SoundProfile이 없는 소리는 무시합니다.");
                return SaliencyReport.Empty;
            }

            float now = _clock();
            Raise(SoundEmitted, sound);

            float maxDistance = _config.MaxHearingDistance;
            float maxDistanceSqr = maxDistance * maxDistance;
            float tau = _config.AttentionTau;
            SoundProfile profile = sound.Profile;
            float recovery = profile.HabituationRecoverySeconds > 0f
                ? profile.HabituationRecoverySeconds
                : _config.HabituationRecoverySeconds;
            float refractory = _config.HabituationRefractorySeconds;
            ZoneProfile sourceZone = ResolveZone(sound.Position);

            var results = new List<SaliencyResult>();
            int historyLimit = Mathf.Max(1, _config.RecentHistoryPerNpc);
            // 핸들러가 등록/해제를 해도 안전하도록 복사본으로 순회한다.
            AgentRecord[] snapshot = _records.ToArray();
            foreach (AgentRecord record in snapshot)
            {
                IHearingAgent agent = record.Agent;
                if (agent == null)
                    continue;

                Vector3 ear = agent.EarPosition;
                if ((ear - sound.Position).sqrMagnitude > maxDistanceSqr)
                    continue;

                ZoneProfile listenerZone = agent.CurrentZone;
                SaliencyResult result = SaliencyCalculator.Evaluate(
                    in sound, agent.Id, ear, listenerZone, sourceZone, agent.Habituation, _config, now);

                if (result.Audible)
                {
                    agent.Habituation?.Register(
                        profile, SaliencyCalculator.ExpectationZone(listenerZone, sourceZone),
                        now, recovery, refractory);
                    record.Trace.Push(result.Total, now, tau);
                    record.LastResult = result;
                    record.HasLastResult = true;
                }

                results.Add(result);
                if (result.Perceived)
                {
                    record.RecentPerceived.Add(result);
                    while (record.RecentPerceived.Count > historyLimit)
                        record.RecentPerceived.RemoveAt(0);
                }
            }

            // 상태를 모두 갱신한 뒤 이벤트를 보낸다(구독자가 GetCurrentSaliency를 불러도 최신 값).
            foreach (SaliencyResult result in results)
            {
                Raise(SoundEvaluated, result);
                if (result.Perceived)
                    Raise(SoundPerceived, result.ListenerId, result);
            }

            return new SaliencyReport(sound, results);
        }

        /// <summary>③ 시간 감쇠된 현재 청각 주목도(0~1). 중요도 계산기용.</summary>
        public float GetCurrentSaliency(string listenerId)
        {
            if (listenerId == null || !_byId.TryGetValue(listenerId, out AgentRecord record))
                return 0f;
            return record.Trace.Current(_clock(), _config.AttentionTau);
        }

        public bool TryGetLastResult(string listenerId, out SaliencyResult result)
        {
            if (listenerId != null && _byId.TryGetValue(listenerId, out AgentRecord record) && record.HasLastResult)
            {
                result = record.LastResult;
                return true;
            }
            result = default;
            return false;
        }

        /// <summary>
        /// 최근에 인지한 소리(오래된 것부터). windowSeconds 안의 것만. 3레벨 프롬프트용.
        /// </summary>
        public void GetRecentPerceived(string listenerId, float windowSeconds, List<SaliencyResult> output)
        {
            output.Clear();
            if (listenerId == null || !_byId.TryGetValue(listenerId, out AgentRecord record))
                return;
            float now = _clock();
            foreach (SaliencyResult r in record.RecentPerceived)
                if (now - r.EvaluatedAt <= windowSeconds)
                    output.Add(r);
        }

        public bool IsRegistered(string listenerId) =>
            listenerId != null && _byId.ContainsKey(listenerId);

        /// <summary>모든 NPC의 습관화·주목도를 초기화한다(실험 반복용).</summary>
        public void ResetState()
        {
            foreach (AgentRecord record in _records)
            {
                record.Agent?.Habituation?.Clear();
                record.Trace = default;
                record.LastResult = default;
                record.HasLastResult = false;
                record.RecentPerceived.Clear();
            }
        }

        private static void Raise<T>(Action<T> handlers, T arg)
        {
            if (handlers == null) return;
            foreach (Delegate handler in handlers.GetInvocationList())
            {
                try { ((Action<T>)handler)(arg); }
                catch (Exception error) { Debug.LogException(error); }
            }
        }

        private static void Raise<T1, T2>(Action<T1, T2> handlers, T1 a, T2 b)
        {
            if (handlers == null) return;
            foreach (Delegate handler in handlers.GetInvocationList())
            {
                try { ((Action<T1, T2>)handler)(a, b); }
                catch (Exception error) { Debug.LogException(error); }
            }
        }
    }
}
