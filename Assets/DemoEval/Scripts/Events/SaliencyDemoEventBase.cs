using System;
using System.Collections.Generic;
using System.Reflection;
using GameEngineering.Perception.AudioSaliency;
using GameEngineering.Perception.AudioSaliency.Integration;
using UnityEngine;

namespace GameEngineering.DemoEval
{
    /// <summary>
    /// AudioSaliency로 알리는 소리 이벤트(폭죽, 소음 등)의 공통 부분.
    /// 인지 판정: Saliency가 '인지함'으로 계산했는가(should_perceive) vs OnSoundPerceived가 실제로 그 NPC에게 전달됐는가(perceived).
    /// 인지 범위 원: 처음 듣는 청취자가 인지하는 최대 거리를 AudioSaliency.Evaluate(상태 변경 없음)로 추정한다.
    /// AudioSaliency는 최근 인지 기록을 제공한다. 폭죽과 경적의 사건 기억은 NPCEmotionState에서 저장한다.
    /// </summary>
    public abstract class SaliencyDemoEventBase : DemoEventDefinition
    {
        [Tooltip("소리가 안 나면 이 시간 뒤 끝난 것으로 본다(초)")]
        [SerializeField, Min(0.5f)] private float maxWaitSeconds = 5f;

        private static int s_sourceCounter;

        /// <summary>이 이벤트가 낼 소리의 고유 SourceId. SaliencySound가 붙은 오브젝트 이름으로 쓴다.</summary>
        protected static string NextSourceId(string prefix) => $"{prefix}_{++s_sourceCounter}";

        /// <summary>소리를 내기 전에 만들어야 결과를 놓치지 않는다(Saliency 이벤트는 재생 즉시 발생).</summary>
        protected SaliencyDemoHandle CreateHandle(Vector3 point, string sourceId) =>
            new(this, point, sourceId, maxWaitSeconds);

        public override bool TryGetPerceptionArea(DemoEventHandle handle, out Vector3 center, out float radius)
        {
            center = handle != null ? handle.Point : default;
            radius = 0f;
            if (handle is not SaliencyDemoHandle sound || !sound.HasSound)
                return false;
            center = sound.Sound.Position;
            radius = sound.EstimatedRadius;
            return radius > 0f;
        }

        public override bool TryEvaluatePerception(DemoEventHandle handle, Component npc, out PerceptionResult result)
        {
            result = new PerceptionResult { Distance = -1f };
            if (handle is not SaliencyDemoHandle sound || npc == null)
                return false;
            string id = ListenerIdOf(npc);
            if (string.IsNullOrEmpty(id) || !AudioSaliency.IsActiveFor(id))
                return false; // 이 NPC는 Saliency 청취자가 아님 → 판정 불가

            if (sound.Results.TryGetValue(id, out SaliencyResult evaluated))
            {
                result.Expected = evaluated.Perceived;
                result.Distance = evaluated.Distance;
            }
            result.Perceived = sound.PerceivedIds.Contains(id);
            return true;
        }

        public override string DescribeNpc(DemoEventHandle handle, Component npc)
        {
            if (handle is not SaliencyDemoHandle sound)
                return string.Empty;
            if (!sound.HasSound)
                return "소리 없음";
            string id = ListenerIdOf(npc);
            if (string.IsNullOrEmpty(id) || !AudioSaliency.IsActiveFor(id))
                return "Saliency 청취자 아님 (씬에 AudioSaliency 필요)";
            if (!sound.Results.TryGetValue(id, out SaliencyResult result))
                return "범위 밖";
            return result.Audible
                ? $"Saliency {result.Total:0.00} (임계 {AudioSaliency.Config.PerceptionThreshold:0.00}) · SNR {result.SnrDb:0}dB"
                : $"묻힘 (SNR {result.SnrDb:0}dB)";
        }

        internal static string ListenerIdOf(Component npc)
        {
            if (npc == null)
                return string.Empty;
            if (npc.TryGetComponent(out SaliencyListener listener))
                return listener.Id;
            return npc.TryGetComponent(out NPCIdentity identity) ? identity.Id : string.Empty;
        }

        /// <summary>팀원 이벤트 컴포넌트(플레이어에 붙은 것)의 private 설정값을 읽는다. 없으면 default.</summary>
        protected static T ReadTeamField<T>(Type componentType, string fieldName) where T : class
        {
            UnityEngine.Object component = FindFirstObjectByType(componentType, FindObjectsInactive.Include);
            if (component == null)
                return null;
            FieldInfo field = componentType.GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            return field?.GetValue(component) as T;
        }

        protected static float ReadTeamFloat(Type componentType, string fieldName, float fallback)
        {
            UnityEngine.Object component = FindFirstObjectByType(componentType, FindObjectsInactive.Include);
            FieldInfo field = componentType.GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            return component != null && field?.GetValue(component) is float value ? value : fallback;
        }
    }

    /// <summary>Saliency 소리 이벤트 1건. SourceId로 자기 소리의 결과만 모은다.</summary>
    public sealed class SaliencyDemoHandle : DemoEventHandle
    {
        private const float ProbeEarHeight = 1.6f;

        private readonly string _sourceId;
        private readonly float _maxWait;
        private float _soundTime = -1f;
        private float _radius = -1f;
        private bool _subscribed;

        public readonly Dictionary<string, SaliencyResult> Results = new(StringComparer.Ordinal);
        public readonly HashSet<string> PerceivedIds = new(StringComparer.Ordinal);
        public SoundEvent Sound { get; private set; }
        public bool HasSound => _soundTime >= 0f;

        public SaliencyDemoHandle(DemoEventDefinition definition, Vector3 point, string sourceId, float maxWait)
            : base(definition, point)
        {
            _sourceId = sourceId;
            _maxWait = maxWait;
            AudioSaliency.OnSoundEmitted += OnEmitted;
            AudioSaliency.OnSoundEvaluated += OnEvaluated;
            AudioSaliency.OnSoundPerceived += OnPerceived;
            _subscribed = true;
        }

        public override bool IsSettled => HasSound
            ? Time.time >= _soundTime + Definition.SettleSeconds
            : Time.time >= TriggeredAt + _maxWait;

        /// <summary>처음 듣는 청취자가 인지하는 최대 거리(m). 소리가 난 뒤 한 번 계산.</summary>
        public float EstimatedRadius
        {
            get
            {
                if (_radius < 0f && HasSound)
                    _radius = EstimateRadius(Sound);
                return Mathf.Max(0f, _radius);
            }
        }

        private void OnEmitted(SoundEvent sound)
        {
            if (sound.SourceId != _sourceId || HasSound)
                return;
            Sound = sound;
            _soundTime = Time.time;
        }

        private void OnEvaluated(SaliencyResult result)
        {
            if (result.Sound.SourceId != _sourceId)
                return;
            if (!HasSound)
            {
                Sound = result.Sound;
                _soundTime = Time.time;
            }
            Results[result.ListenerId] = result;
        }

        private void OnPerceived(string listenerId, SaliencyResult result)
        {
            if (result.Sound.SourceId == _sourceId)
                PerceivedIds.Add(listenerId);
        }

        public override void Dispose()
        {
            if (!_subscribed)
                return;
            AudioSaliency.OnSoundEmitted -= OnEmitted;
            AudioSaliency.OnSoundEvaluated -= OnEvaluated;
            AudioSaliency.OnSoundPerceived -= OnPerceived;
            _subscribed = false;
        }

        // 8방향으로 가상의 청취자를 놓고 이분 탐색. 장소(소음)가 방향마다 다를 수 있어 가장 먼 값을 쓴다.
        private static float EstimateRadius(SoundEvent sound)
        {
            float maxDistance = Mathf.Max(1f, AudioSaliency.Config.MaxHearingDistance);
            float best = 0f;
            for (int direction = 0; direction < 8; direction++)
            {
                float angle = direction * Mathf.PI / 4f;
                var axis = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                if (!PerceivedAt(sound, axis, 0.5f))
                    continue;
                if (PerceivedAt(sound, axis, maxDistance))
                    return maxDistance;
                float low = 0.5f, high = maxDistance;
                for (int step = 0; step < 18; step++)
                {
                    float middle = (low + high) * 0.5f;
                    if (PerceivedAt(sound, axis, middle)) low = middle;
                    else high = middle;
                }
                best = Mathf.Max(best, low);
            }
            return best;
        }

        private static bool PerceivedAt(SoundEvent sound, Vector3 axis, float distance)
        {
            var probe = new ProbeAgent(sound.Position + axis * distance + Vector3.up * ProbeEarHeight);
            return AudioSaliency.Evaluate(in sound, probe).Perceived;
        }

        private sealed class ProbeAgent : IHearingAgent
        {
            public ProbeAgent(Vector3 ear)
            {
                EarPosition = ear;
                CurrentZone = AcousticZone.FindProfileAt(ear);
            }

            public string Id => "__demo_probe__";
            public string DisplayName => "probe";
            public Vector3 EarPosition { get; }
            public ZoneProfile CurrentZone { get; }
            public HabituationState Habituation { get; } = new();
        }
    }
}
