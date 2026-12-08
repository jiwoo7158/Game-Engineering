using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.AI;

namespace GameEngineering.DemoEval
{
    [CreateAssetMenu(menuName = "DemoEval/Events/Map Memory Event")]
    public sealed class MapMemoryDemoEvent : DemoEventDefinition
    {
        private enum EventKind { Broadcast, BridgeReopen, SignalFailure }

        [SerializeField] private EventKind kind;
        [SerializeField, Min(0.1f)] private float witnessRadius = 12f;

        private static long lastMemoryEventId;

        public override DemoEventHandle Trigger(Vector3 point, DemoEventContext context)
        {
            if (kind == EventKind.Broadcast)
                return new MemoryHandle(this, point, null);

            string targetName = kind == EventKind.BridgeReopen ? "Bridge" : "Traffic Light";
            MeshRenderer target = FindTarget(targetName, kind == EventKind.BridgeReopen ? Vector3.zero : point);
            if (target == null)
            {
                Debug.LogWarning($"[DemoEval] {targetName} 오브젝트가 있는 새 맵 씬에서 실행하세요.", this);
                return null;
            }

            Vector3 center = target.bounds.center;
            center.y = target.bounds.min.y;
            return new MemoryHandle(this, center, target);
        }

        public override bool RequiresSelectionPreview => kind == EventKind.BridgeReopen;

        public override GameObject CreateSelectionPreview()
        {
            if (kind != EventKind.BridgeReopen)
                return null;

            MeshRenderer bridge = FindTarget("Bridge", Vector3.zero);
            return bridge != null ? MemoryHandle.CreateBarrier(bridge) : null;
        }

        private static MeshRenderer FindTarget(string targetName, Vector3 point)
        {
            return FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None)
                .Where(renderer => renderer.gameObject.name.Trim() == targetName)
                .OrderBy(renderer => HorizontalDistance(renderer.bounds.center, point))
                .FirstOrDefault();
        }

        public override bool TryGetPerceptionArea(DemoEventHandle handle, out Vector3 center, out float radius)
        {
            center = handle.Point;
            radius = witnessRadius;
            return kind != EventKind.Broadcast;
        }

        public override bool TryEvaluatePerception(DemoEventHandle handle, Component npc, out PerceptionResult result)
        {
            var memory = (MemoryHandle)handle;
            return memory.Perceptions.TryGetValue(npc.GetInstanceID(), out result);
        }

        public override string DescribeNpc(DemoEventHandle handle, Component npc)
        {
            var memory = (MemoryHandle)handle;
            return memory.Perceptions.TryGetValue(npc.GetInstanceID(), out PerceptionResult result)
                ? $"EventId={memory.EventId}, 예상={result.Expected}, 기억={result.Perceived}, 일치={result.Match}"
                : "판정 없음";
        }

        private static float HorizontalDistance(Vector3 first, Vector3 second)
        {
            Vector3 offset = first - second;
            offset.y = 0f;
            return offset.magnitude;
        }

        private sealed class MemoryHandle : DemoEventHandle
        {
            private const float MaxBridgeHappiness = 25f;
            private const float SignalConcernRadius = 4f;
            private const float MaxSignalFear = 25f;

            private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
            private static readonly int ColorProperty = Shader.PropertyToID("_Color");
            private readonly MapMemoryDemoEvent definition;
            private readonly MeshRenderer signal;
            private MaterialPropertyBlock originalSignalProperties;
            private bool disposed;

            public Dictionary<int, PerceptionResult> Perceptions { get; } = new();
            public long EventId { get; }

            public MemoryHandle(MapMemoryDemoEvent definition, Vector3 point, MeshRenderer target)
                : base(definition, point)
            {
                this.definition = definition;
                switch (definition.kind)
                {
                    case EventKind.BridgeReopen:
                        EventId = Record("다리 차단물이 치워졌다. 지금은 다리를 건널 수 있다.");
                        break;
                    case EventKind.SignalFailure:
                        signal = target;
                        EventId = Record("교차로의 신호등이 꺼져 고장 난 것을 직접 봤다.");
                        break;
                    default:
                        EventId = Record("마을 전체 안내 방송을 들었다. 오늘 마을 창고는 오후 6시에 문을 닫는다는 공지였다.");
                        break;
                }
            }

            public override bool IsSettled
            {
                get
                {
                    if (disposed)
                        return true;
                    if (signal != null && originalSignalProperties == null)
                        DarkenSignal();
                    return base.IsSettled;
                }
            }

            public override void Dispose()
            {
                disposed = true;
                if (signal != null && originalSignalProperties != null)
                    signal.SetPropertyBlock(originalSignalProperties);
            }

            private void DarkenSignal()
            {
                originalSignalProperties = new MaterialPropertyBlock();
                signal.GetPropertyBlock(originalSignalProperties);
                var darkProperties = new MaterialPropertyBlock();
                signal.GetPropertyBlock(darkProperties);
                darkProperties.SetColor(BaseColor, Color.gray * 0.25f);
                darkProperties.SetColor(ColorProperty, Color.gray * 0.25f);
                signal.SetPropertyBlock(darkProperties);
            }

            private long Record(string content)
            {
                long eventId = --lastMemoryEventId;
                bool global = definition.kind == EventKind.Broadcast;
                NPCEventKind eventKind = definition.kind switch
                {
                    EventKind.BridgeReopen => NPCEventKind.BridgeReopen,
                    EventKind.SignalFailure => NPCEventKind.SignalFailure,
                    _ => NPCEventKind.TownBroadcast
                };
                foreach (NPCInteraction npc in NpcSurveyRunner.FindNpcs())
                {
                    float distance = HorizontalDistance(npc.transform.position, Point);
                    bool expected = global || distance <= definition.witnessRadius;
                    bool perceived = false;
                    float emotionChange = 0f;
                    if (expected && !global && npc.TryGetComponent(out NPCEmotionState emotionState) &&
                        emotionState.isActiveAndEnabled)
                    {
                        if (definition.kind == EventKind.BridgeReopen)
                        {
                            float proximity = 1f - Mathf.Clamp01(distance / definition.witnessRadius);
                            emotionChange = emotionState.AddEventEmotion(NPCEmotion.Happy, MaxBridgeHappiness * proximity);
                        }
                        else if (distance < SignalConcernRadius)
                        {
                            float proximity = 1f - Mathf.Clamp01(distance / SignalConcernRadius);
                            emotionChange = emotionState.AddEventEmotion(NPCEmotion.Fear, MaxSignalFear * proximity);
                        }
                    }

                    if (expected && npc.TryGetComponent(out NPCMemoryStore store))
                    {
                        float sentiment = (definition.kind == EventKind.SignalFailure ? -emotionChange : emotionChange) / 100f;
                        string observation = global ? content : $"{content} 사건 위치까지 {distance:0.0}m이다.";
                        store.AddEventWithEmotionChange(NPCMemoryType.Fact, observation, "", eventId,
                            0.9f, sentiment, emotionChange, global ? (Vector3?)null : Point);
                        perceived = store.Memories.Any(memory => memory.EventId == eventId);
                        if (perceived && npc.TryGetComponent(out NPCLevel2Behaviour level2))
                            level2.ReactToMapEvent(content);
                        if (perceived && npc.TryGetComponent(out NPCLevel3Behaviour level3))
                        {
                            level3.RequestEventDecision(eventId, eventKind, content, global ? (Vector3?)null : Point,
                                global ? -1f : distance, emotionChange: emotionChange);
                        }
                    }
                    Perceptions[npc.GetInstanceID()] = new PerceptionResult
                    {
                        Expected = expected,
                        Perceived = perceived,
                        Distance = global ? -1f : distance
                    };
                }
                return eventId;
            }

            public static GameObject CreateBarrier(MeshRenderer bridge)
            {
                Bounds bounds = bridge.localBounds;
                Transform target = bridge.transform;
                Vector3 deck = target.TransformPoint(bounds.center);
                Vector3 widthX = target.TransformVector(Vector3.right * bounds.size.x);
                Vector3 widthZ = target.TransformVector(Vector3.forward * bounds.size.z);
                widthX.y = 0f;
                widthZ.y = 0f;
                Vector3 across = widthX.sqrMagnitude < widthZ.sqrMagnitude ? widthX : widthZ;

                GameObject block = GameObject.CreatePrimitive(PrimitiveType.Cube);
                block.name = "DemoEval Bridge Closure";
                block.transform.SetPositionAndRotation(
                    new Vector3(deck.x, bridge.bounds.center.y, deck.z),
                    Quaternion.FromToRotation(Vector3.right, across.normalized));
                block.transform.localScale = new Vector3(Mathf.Max(across.magnitude, 1f), bridge.bounds.size.y + 1f, 0.45f);

                var properties = new MaterialPropertyBlock();
                properties.SetColor(BaseColor, new Color(0.95f, 0.27f, 0.04f));
                properties.SetColor(ColorProperty, new Color(0.95f, 0.27f, 0.04f));
                block.GetComponent<Renderer>().SetPropertyBlock(properties);
                var obstacle = block.AddComponent<NavMeshObstacle>();
                obstacle.size = Vector3.one;
                obstacle.carving = true;
                return block;
            }
        }
    }
}
