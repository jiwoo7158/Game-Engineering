using UnityEngine;

namespace GameEngineering.DemoEval
{
    /// <summary>
    /// 코드 없이 쓰는 범용 이벤트: 클릭 지점에 프리팹을 생성한다.
    /// 생성되면 스스로 동작하는 이벤트(Awake/OnEnable/Start에서 사건 발생)를 그대로 연결할 때 쓴다.
    /// </summary>
    [CreateAssetMenu(menuName = "DemoEval/Events/Spawn Prefab", fileName = "Event_SpawnPrefab")]
    public sealed class SpawnPrefabDemoEvent : DemoEventDefinition
    {
        [SerializeField] private GameObject prefab;
        [Tooltip("지면에서 띄울 높이(m)")]
        [SerializeField] private float heightOffset;
        [Tooltip("생성 후 삭제까지 시간(초). 0이면 삭제하지 않음")]
        [SerializeField, Min(0f)] private float lifetime = 20f;

        public override DemoEventHandle Trigger(Vector3 point, DemoEventContext context)
        {
            if (prefab == null)
            {
                Debug.LogWarning($"[DemoEval] {DisplayName}: 프리팹이 비어 있습니다.", this);
                return null;
            }

            GameObject instance = Instantiate(prefab, point + Vector3.up * heightOffset, Quaternion.identity);
            if (lifetime > 0f)
                Destroy(instance, lifetime);
            return new DemoEventHandle(this, point);
        }
    }
}
