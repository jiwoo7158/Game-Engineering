using System;
using UnityEngine;

namespace GameEngineering.DemoEval
{
    /// <summary>
    /// 탑뷰 시연 씬에서 클릭으로 발생시킬 수 있는 이벤트 하나.
    ///
    /// 새 이벤트 추가 방법
    ///  1) 프리팹으로 만든 이벤트: 코드 없이 SpawnPrefabDemoEvent 에셋을 만들고 프리팹만 지정한다.
    ///  2) 그 밖의 이벤트: 이 클래스를 상속해 Trigger()만 구현하고, [CreateAssetMenu]로 에셋을 만든다.
    ///  에셋은 Assets/DemoEval/Resources/DemoEvents/ 폴더에 두면 실행 시 자동으로 목록에 올라간다.
    /// </summary>
    public abstract class DemoEventDefinition : ScriptableObject
    {
        [Tooltip("목록에 표시할 이름. 비우면 에셋 이름")]
        [SerializeField] private string displayName = "";

        [Tooltip("평가용 정답: 실제로 일어난 일 (CSV에 그대로 기록)")]
        [SerializeField, TextArea] private string groundTruth = "";

        [Tooltip("목록 순서 (작을수록 위)")]
        [SerializeField] private int order;

        [Tooltip("Trigger 후 이벤트가 '끝났다'고 보는 시간(초). 질문 지연 시간은 이 시점부터 센다")]
        [SerializeField, Min(0f)] private float settleSeconds = 0.5f;

        public string DisplayName => string.IsNullOrWhiteSpace(displayName) ? name : displayName;
        public string GroundTruth => groundTruth ?? string.Empty;
        public int Order => order;
        public float SettleSeconds => settleSeconds;

        /// <summary>클릭한 지점(지면)에서 이벤트를 일으킨다. 반환한 핸들로 종료 여부와 결과를 추적한다.</summary>
        public abstract DemoEventHandle Trigger(Vector3 point, DemoEventContext context);

        /// <summary>이벤트 실행 전에 시연 씬에 놓을 준비 오브젝트.</summary>
        public virtual bool RequiresSelectionPreview => false;
        public virtual GameObject CreateSelectionPreview() => null;

        /// <summary>
        /// (선택) NPC별로 이벤트 고유 정보를 CSV '이벤트별 정보' 칸에 남긴다.
        /// 예: 공 충돌을 8m 센서가 감지했는지. 구현하지 않으면 빈칸.
        /// </summary>
        public virtual string DescribeNpc(DemoEventHandle handle, Component npc) => string.Empty;

        /// <summary>
        /// (선택) 이 이벤트를 인지할 수 있는 범위. 탑뷰에 원으로 그려진다.
        /// center는 실제 사건 위치(예: 공이 처음 부딪힌 곳), radius는 인지 가능 거리(예: 청취 반경).
        /// </summary>
        public virtual bool TryGetPerceptionArea(DemoEventHandle handle, out Vector3 center, out float radius)
        {
            center = default;
            radius = 0f;
            return false;
        }

        /// <summary>
        /// (선택) NPC별 인지 판정. Expected = 규칙상 인지해야 하는가, Perceived = 실제로 인지했는가.
        /// 구현하면 로그에 '인지 판정 일치 여부'가 남는다. 구현하지 않으면 빈칸.
        /// </summary>
        public virtual bool TryEvaluatePerception(DemoEventHandle handle, Component npc, out PerceptionResult result)
        {
            result = default;
            return false;
        }
    }

    /// <summary>NPC 한 명의 이벤트 인지 판정.</summary>
    public struct PerceptionResult
    {
        /// <summary>규칙상 인지해야 하는가 (예: 청취 반경 안에 있었는가)</summary>
        public bool Expected;
        /// <summary>실제로 인지했는가 (예: 청각 센서가 감지했는가)</summary>
        public bool Perceived;
        /// <summary>판정에 쓴 거리(m). 모르면 음수</summary>
        public float Distance;

        public bool Match => Expected == Perceived;
    }

    /// <summary>발생한 이벤트 1건. 이벤트별로 상속해 상태를 더 담을 수 있다.</summary>
    public class DemoEventHandle : IDisposable
    {
        public DemoEventDefinition Definition { get; }
        public Vector3 Point { get; }
        public float TriggeredAt { get; }
        public int Sequence { get; internal set; }

        public DemoEventHandle(DemoEventDefinition definition, Vector3 point)
        {
            Definition = definition;
            Point = point;
            TriggeredAt = Time.time;
        }

        /// <summary>이벤트가 끝났는지. 기본은 Trigger 후 SettleSeconds가 지나면 끝.</summary>
        public virtual bool IsSettled =>
            Time.time >= TriggeredAt + (Definition != null ? Definition.SettleSeconds : 0f);

        /// <summary>질문 수집이 끝난 뒤 호출된다. 구독 해제 등 정리용.</summary>
        public virtual void Dispose() { }
    }

    /// <summary>이벤트가 쓸 수 있는 씬 정보.</summary>
    public sealed class DemoEventContext
    {
        /// <summary>이벤트를 일으킨 주체(예: 공을 떨어뜨린 '어떤 사람'). 씬에 보이지 않는 빈 오브젝트.</summary>
        public GameObject Instigator { get; }

        /// <summary>현재 씬의 플레이어(모드 B에서는 비활성일 수 있음).</summary>
        public GameObject Player { get; }

        public DemoEventContext(GameObject instigator, GameObject player)
        {
            Instigator = instigator;
            Player = player;
        }
    }
}
