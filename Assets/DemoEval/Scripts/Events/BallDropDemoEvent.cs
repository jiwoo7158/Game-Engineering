using System.Collections.Generic;
using System.Reflection;
using GameEngineering.ImpactIntegration;
using UnityEngine;

namespace GameEngineering.DemoEval
{
    /// <summary>
    /// 클릭 지점 바로 위에서 기존 공 프리팹(ThrowableImpact)을 떨어뜨린다.
    /// 충돌 이후는 팀 기존 경로 그대로: 충돌음, 청각 센서(반경 8m), 2레벨 반응, NPC 기억 저장.
    /// 인지 판정: 충돌 순간 NPC가 센서 반경 안에 있었는가(Expected) vs 센서가 실제로 감지했는가(Perceived).
    /// </summary>
    [CreateAssetMenu(menuName = "DemoEval/Events/Ball Drop", fileName = "Event_BallDrop")]
    public sealed class BallDropDemoEvent : DemoEventDefinition
    {
        private const float DefaultHearingRadius = 8f;
        private static readonly FieldInfo HearingRadiusField =
            typeof(NPCHearingSensor).GetField("hearingRadius", BindingFlags.Instance | BindingFlags.NonPublic);

        [Tooltip("ThrowableImpact가 붙은 공 프리팹 (PlayerThrow와 같은 것)")]
        [SerializeField] private Rigidbody ballPrefab;
        [Tooltip("공을 놓는 높이(지면 기준, m)")]
        [SerializeField, Min(0.1f)] private float dropHeight = 1.5f;
        [Tooltip("지면에 닿을 때의 속도(m/s). 충돌음 크기와 기억 중요도가 이 값을 따른다 (10 = 최대 볼륨)")]
        [SerializeField, Min(1f)] private float impactSpeed = 8f;
        [Tooltip("공 삭제까지 시간(초)")]
        [SerializeField, Min(1f)] private float lifetime = 10f;
        [Tooltip("충돌이 안 나면 이 시간 뒤 끝난 것으로 본다(초)")]
        [SerializeField, Min(0.5f)] private float maxWaitForImpact = 4f;

        public override DemoEventHandle Trigger(Vector3 point, DemoEventContext context)
        {
            if (ballPrefab == null)
            {
                Debug.LogWarning($"[DemoEval] {DisplayName}: 공 프리팹이 비어 있습니다.", this);
                return null;
            }

            Rigidbody ball = Instantiate(ballPrefab, point + Vector3.up * dropHeight, Quaternion.identity);
            float radius = 0f;
            foreach (Collider collider in ball.GetComponentsInChildren<Collider>())
                radius = Mathf.Max(radius, collider.bounds.extents.y);
            ball.position = point + Vector3.up * (dropHeight + radius);
            ball.transform.position = ball.position;

            if (ball.TryGetComponent(out ThrowableImpact impact))
                impact.Initialize(context?.Instigator);
            else
                Debug.LogWarning($"[DemoEval] {ballPrefab.name}에 ThrowableImpact가 없어 NPC가 사건을 감지하지 못합니다.", this);

            // 낙하 높이에서 목표 충돌 속도가 되도록 초기 속도를 정한다.
            float gravity = Mathf.Max(0.01f, -Physics.gravity.y);
            float startSpeed = Mathf.Sqrt(Mathf.Max(0f, impactSpeed * impactSpeed - 2f * gravity * dropHeight));
            ball.linearVelocity = Vector3.down * startSpeed;

            Destroy(ball.gameObject, lifetime);
            return new BallDropHandle(this, point, ball.gameObject, maxWaitForImpact);
        }

        public override bool TryGetPerceptionArea(DemoEventHandle handle, out Vector3 center, out float radius)
        {
            center = handle != null ? handle.Point : default;
            radius = 0f;
            if (handle is not BallDropHandle ball)
                return false;
            center = ball.HasImpact ? ball.FirstImpactPosition : ball.Point;
            radius = ball.MaxHearingRadius;
            return radius > 0f;
        }

        public override bool TryEvaluatePerception(DemoEventHandle handle, Component npc, out PerceptionResult result)
        {
            result = new PerceptionResult { Distance = -1f };
            if (handle is not BallDropHandle ball || npc == null ||
                !npc.TryGetComponent(out NPCHearingSensor sensor))
                return false;

            if (ball.Expectations.TryGetValue(sensor, out Expectation expectation))
            {
                result.Expected = expectation.Expected;
                result.Distance = expectation.Distance;
            }

            if (npc.TryGetComponent(out NPCImpactRelay relay))
            {
                foreach (NPCHearingSensor.HeardImpact heard in relay.RecentImpacts)
                {
                    if (ball.ImpactEventIds.Contains(heard.EventId))
                    {
                        result.Perceived = true;
                        break;
                    }
                }
            }
            return true;
        }

        public override string DescribeNpc(DemoEventHandle handle, Component npc)
        {
            if (handle is not BallDropHandle ball || npc == null)
                return string.Empty;
            if (!ball.HasImpact)
                return "충돌 없음";
            if (!npc.TryGetComponent(out NPCImpactRelay relay))
                return "센서 정보 없음";

            int heard = 0;
            foreach (NPCHearingSensor.HeardImpact heardImpact in relay.RecentImpacts)
                if (ball.ImpactEventIds.Contains(heardImpact.EventId))
                    heard++;
            return $"충돌 {ball.ImpactEventIds.Count}회 중 센서 감지 {heard}회";
        }

        internal static float HearingRadiusOf(NPCHearingSensor sensor)
        {
            if (sensor == null || HearingRadiusField == null)
                return DefaultHearingRadius;
            return Mathf.Max(0.1f, (float)HearingRadiusField.GetValue(sensor));
        }

        private struct Expectation
        {
            public bool Expected;
            public float Distance;
        }

        private sealed class BallDropHandle : DemoEventHandle
        {
            private readonly GameObject _ball;
            private readonly float _maxWait;
            private readonly NPCHearingSensor[] _sensors;
            private float _firstImpactTime = -1f;
            private bool _subscribed;

            public readonly HashSet<long> ImpactEventIds = new();
            public readonly Dictionary<NPCHearingSensor, Expectation> Expectations = new();
            public Vector3 FirstImpactPosition { get; private set; }
            public bool HasImpact => _firstImpactTime >= 0f;
            public float MaxHearingRadius { get; }

            public BallDropHandle(DemoEventDefinition definition, Vector3 point, GameObject ball, float maxWait)
                : base(definition, point)
            {
                _ball = ball;
                _maxWait = maxWait;
                _sensors = FindObjectsByType<NPCHearingSensor>(FindObjectsSortMode.None);
                foreach (NPCHearingSensor sensor in _sensors)
                    MaxHearingRadius = Mathf.Max(MaxHearingRadius, HearingRadiusOf(sensor));
                if (_sensors.Length == 0)
                    MaxHearingRadius = DefaultHearingRadius;
                ThrowableImpact.ImpactOccurred += OnImpact;
                _subscribed = true;
            }

            public override bool IsSettled => HasImpact
                ? Time.time >= _firstImpactTime + Definition.SettleSeconds
                : Time.time >= TriggeredAt + _maxWait;

            private void OnImpact(ThrowableImpact.ImpactInfo info)
            {
                if (_ball == null || info.Source != _ball)
                    return;
                ImpactEventIds.Add(info.EventId);
                if (!HasImpact)
                {
                    _firstImpactTime = Time.time;
                    FirstImpactPosition = info.Position;
                }

                // 센서와 같은 방식(충돌 위치 ↔ NPC 위치 3D 거리, 반경 비교)으로 '들어야 하는가'를 계산한다.
                foreach (NPCHearingSensor sensor in _sensors)
                {
                    if (sensor == null)
                        continue;
                    float distance = Vector3.Distance(info.Position, sensor.transform.position);
                    bool inRange = sensor.isActiveAndEnabled && distance <= HearingRadiusOf(sensor);
                    if (Expectations.TryGetValue(sensor, out Expectation previous))
                    {
                        previous.Expected |= inRange;
                        previous.Distance = Mathf.Min(previous.Distance, distance);
                        Expectations[sensor] = previous;
                    }
                    else
                    {
                        Expectations[sensor] = new Expectation { Expected = inRange, Distance = distance };
                    }
                }
            }

            public override void Dispose()
            {
                if (!_subscribed)
                    return;
                ThrowableImpact.ImpactOccurred -= OnImpact;
                _subscribed = false;
            }
        }
    }
}
