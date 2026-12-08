using System.Collections.Generic;
using GameEngineering.Perception.AudioSaliency;
using UnityEngine;

namespace GameEngineering.Perception.AudioSaliency.Integration
{
    /// <summary>
    /// NPC의 '귀'. 기존 NPC 컴포넌트를 수정하지 않고 옆에 붙인다(또는 AudioSaliencyBootstrap이 자동 부착).
    /// ID는 NPCIdentity가 있으면 그 값을 그대로 쓴다.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("Audio Saliency/Saliency Listener")]
    public sealed class SaliencyListener : MonoBehaviour, IHearingAgent
    {
        private static int s_fallbackCounter;

        [Tooltip("비워 두면 NPCIdentity.Id, 그것도 없으면 오브젝트 이름 기반 ID")]
        [SerializeField] private string overrideId = "";
        [SerializeField] private string overrideName = "";
        [SerializeField, Min(0f)] private float earHeight = 1.6f;

        private const int LegacyHistorySize = 64;

        private readonly HabituationState _habituation = new();
        private readonly Queue<long> _legacyHeardOrder = new();
        private readonly HashSet<long> _legacyHeard = new();
        private NPCIdentity _identity;
        private NPCHearingSensor _legacySensor;
        private NPCLevelController _levelController;
        private string _fallbackId;
        private bool _registered;

        public string Id
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(overrideId)) return overrideId;
                if (_identity != null && !string.IsNullOrWhiteSpace(_identity.Id)) return _identity.Id;
                return _fallbackId;
            }
        }

        public string DisplayName
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(overrideName)) return overrideName;
                if (_identity != null) return _identity.DisplayName;
                return gameObject.name;
            }
        }

        public Vector3 EarPosition => transform.position + Vector3.up * earHeight;
        public ZoneProfile CurrentZone => AcousticZone.FindProfileAt(EarPosition);
        public HabituationState Habituation => _habituation;

        public float CurrentSaliency => AudioSaliency.GetCurrentSaliency(Id);

        /// <summary>읽기 전용: 기존 레벨 컨트롤러가 있으면 현재 레벨 문자열(로그용). 없으면 "-".</summary>
        public string CurrentLevelLabel =>
            _levelController != null ? _levelController.CurrentLevel.ToString() : "-";

        public void SetEarHeight(float height) => earHeight = Mathf.Max(0f, height);

        /// <summary>코드로 만드는 청취자용(테스트 벤치 등). 비활성 상태에서 호출한 뒤 활성화할 것(ID는 등록 시점에 고정).</summary>
        public void Configure(string id, string displayName, float height)
        {
            overrideId = id ?? "";
            overrideName = displayName ?? "";
            earHeight = Mathf.Max(0f, height);
        }

        private void Awake()
        {
            _identity = GetComponent<NPCIdentity>();
            _levelController = GetComponent<NPCLevelController>();
            _legacySensor = GetComponent<NPCHearingSensor>();
            _fallbackId = $"{gameObject.name}#{++s_fallbackCounter}";
        }

        private void OnEnable()
        {
            _registered = AudioSaliency.Register(this);
            if (_legacySensor != null)
            {
                _legacySensor.ImpactHeard -= OnLegacyHeard;
                _legacySensor.ImpactHeard += OnLegacyHeard;
            }
        }

        private void OnDisable()
        {
            if (_registered)
                AudioSaliency.Unregister(this);
            _registered = false;
            if (_legacySensor != null)
                _legacySensor.ImpactHeard -= OnLegacyHeard;
        }

        /// <summary>
        /// 기존 청각 센서(NPCHearingSensor, 반경 판정)도 같은 공 충돌을 '들었다'고 판정했는가.
        /// 공 충돌이 아닌 소리이거나 센서가 없으면 null. 두 판정 기준의 차이를 기록·표시하기 위한 읽기 전용 비교다.
        /// 같은 충돌 이벤트를 두 쪽이 순서 없이 받으므로, 같은 프레임의 LateUpdate 이후에 조회해야 정확하다.
        /// </summary>
        public bool? LegacyHeard(long eventId)
        {
            if (_legacySensor == null || !SoundEvent.IsExternalId(eventId))
                return null;
            return _legacyHeard.Contains(eventId);
        }

        private void OnLegacyHeard(NPCHearingSensor.HeardImpact impact)
        {
            if (impact.EventId <= 0 || !_legacyHeard.Add(impact.EventId))
                return;
            _legacyHeardOrder.Enqueue(impact.EventId);
            while (_legacyHeardOrder.Count > LegacyHistorySize)
                _legacyHeard.Remove(_legacyHeardOrder.Dequeue());
        }

        private void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(0.2f, 0.9f, 1f, 0.9f);
            Gizmos.DrawWireSphere(EarPosition, 0.15f);
        }
    }
}
