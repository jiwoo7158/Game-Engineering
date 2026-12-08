using System.Collections.Generic;
using GameEngineering.Perception.AudioSaliency;
using UnityEngine;
using UnityEngine.Rendering;

namespace GameEngineering.Perception.AudioSaliency.Integration
{
    /// <summary>
    /// 장소 영역(공사장·도서관 등). BoxCollider 범위 안에 귀가 있는 NPC는 이 ZoneProfile을 쓴다.
    /// 물리 트리거를 쓰지 않고, 소리가 날 때 위치로 직접 조회한다(NPC에 Rigidbody 불필요, Raycast 간섭 없음).
    /// 겹치면 priority가 큰 쪽이 이긴다.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(BoxCollider))]
    [AddComponentMenu("Audio Saliency/Acoustic Zone")]
    public sealed class AcousticZone : MonoBehaviour
    {
        private static readonly List<AcousticZone> s_active = new();

        [SerializeField] private ZoneProfile profile;
        [SerializeField] private int priority;

        [Header("Debug Visual")]
        [SerializeField] private Color color = new(1f, 0.6f, 0.1f, 0.25f);
        [SerializeField] private bool showFloorVisual = true;
        [Tooltip("바닥 표시를 그릴 월드 높이(y). 판정 박스는 위아래로 넉넉하게 두고, 표시만 바닥에 깐다.")]
        [SerializeField] private float floorHeight = 0.05f;

        private BoxCollider _box;
        private GameObject _visual;

        public ZoneProfile Profile => profile;

        /// <summary>코드로 만드는 영역용(테스트 벤치 등). 비활성 상태에서 호출한 뒤 활성화할 것.</summary>
        public void Configure(ZoneProfile zoneProfile, Color tint, int zonePriority = 0)
        {
            profile = zoneProfile;
            color = tint;
            priority = zonePriority;
        }
        public int Priority => priority;
        public Color Color => color;
        public static IReadOnlyList<AcousticZone> Active => s_active;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => s_active.Clear();

        private void Awake()
        {
            _box = GetComponent<BoxCollider>();
            // 콜라이더는 Scene 뷰에서 크기를 편집하는 핸들로만 쓴다.
            // 물리에 참여하면 기존 상호작용 Raycast를 가로막을 수 있으므로 끈다(범위 판정은 직접 계산).
            _box.isTrigger = true;
            _box.enabled = false;
        }

        private void OnEnable()
        {
            if (!s_active.Contains(this))
                s_active.Add(this);
            // 소리가 난 장소를 계산 코어가 알 수 있도록 조회 함수를 등록한다(여러 번 호출해도 같음).
            AudioSaliency.SetZoneResolver(FindProfileAt);
        }

        private void OnDisable()
        {
            s_active.Remove(this);
        }

        private void Start()
        {
            if (showFloorVisual)
                CreateFloorVisual();
        }

        public bool Contains(Vector3 worldPosition)
        {
            if (_box == null)
                _box = GetComponent<BoxCollider>();
            if (_box == null)
                return false;

            Vector3 local = transform.InverseTransformPoint(worldPosition) - _box.center;
            Vector3 half = _box.size * 0.5f;
            return Mathf.Abs(local.x) <= half.x &&
                   Mathf.Abs(local.y) <= half.y &&
                   Mathf.Abs(local.z) <= half.z;
        }

        /// <summary>위치에 해당하는 영역. 없으면 null.</summary>
        public static AcousticZone FindAt(Vector3 worldPosition)
        {
            AcousticZone best = null;
            foreach (AcousticZone zone in s_active)
            {
                if (zone == null || zone.profile == null || !zone.Contains(worldPosition))
                    continue;
                if (best == null || zone.priority > best.priority)
                    best = zone;
            }
            return best;
        }

        public static ZoneProfile FindProfileAt(Vector3 worldPosition)
        {
            AcousticZone zone = FindAt(worldPosition);
            return zone != null ? zone.profile : null;
        }

        public Vector3 LabelPosition
        {
            get
            {
                if (_box == null) _box = GetComponent<BoxCollider>();
                Vector3 center = transform.TransformPoint(_box.center);
                return new Vector3(center.x, floorHeight + 2.5f, center.z);
            }
        }

        private void CreateFloorVisual()
        {
            if (_visual != null)
                return;

            _visual = GameObject.CreatePrimitive(PrimitiveType.Quad);
            _visual.name = "ZoneFloorVisual";
            Collider quadCollider = _visual.GetComponent<Collider>();
            if (quadCollider != null)
                Destroy(quadCollider);

            Transform t = _visual.transform;
            t.SetParent(transform, false);
            t.localRotation = Quaternion.Euler(90f, 0f, 0f);
            t.localScale = new Vector3(_box.size.x, _box.size.z, 1f);
            Vector3 center = transform.TransformPoint(_box.center);
            t.position = new Vector3(center.x, floorHeight, center.z);

            Renderer quadRenderer = _visual.GetComponent<Renderer>();
            Material material = CreateTransparentMaterial(color);
            if (material != null)
                quadRenderer.sharedMaterial = material;
            quadRenderer.shadowCastingMode = ShadowCastingMode.Off;
            quadRenderer.receiveShadows = false;
        }

        private static Material CreateTransparentMaterial(Color tint)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader != null)
            {
                var material = new Material(shader);
                material.SetFloat("_Surface", 1f);
                material.SetFloat("_Blend", 0f);
                material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                material.SetFloat("_ZWrite", 0f);
                material.SetOverrideTag("RenderType", "Transparent");
                material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                material.renderQueue = (int)RenderQueue.Transparent;
                material.SetColor("_BaseColor", tint);
                return material;
            }

            shader = Shader.Find("Sprites/Default");
            if (shader == null)
                return null;
            var fallback = new Material(shader) { color = tint };
            return fallback;
        }

        private void OnDrawGizmos()
        {
            BoxCollider box = _box != null ? _box : GetComponent<BoxCollider>();
            if (box == null)
                return;
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.color = new Color(color.r, color.g, color.b, Mathf.Min(0.12f, color.a));
            Gizmos.DrawCube(box.center, box.size);
            Gizmos.color = new Color(color.r, color.g, color.b, 1f);
            Gizmos.DrawWireCube(box.center, box.size);
        }
    }
}
