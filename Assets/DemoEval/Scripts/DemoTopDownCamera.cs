using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.InputSystem;

namespace GameEngineering.DemoEval
{
    /// <summary>
    /// 2D에 가까운 고정 탑뷰. 기존 카메라 조작 스크립트(FreeCamera, Cinemachine)는 이 씬에서만 끈다.
    /// 범위(기본 NpcArea): NPC 현재 위치 + 순찰 지점(A/B)으로 이동 범위를 자동 측정하고,
    /// 실행 중 NPC가 범위 밖으로 나가면 범위를 넓혀 다시 맞춘다.
    /// 자유 조작: 휠 = 커서 기준 확대/축소, 가운데 버튼 드래그 = 이동, -/= = 확대/축소,
    /// (KeyboardPanEnabled일 때) WASD·방향키 = 이동, Z = 자동 맞춤으로 복귀, V = 플레이어 따라가기.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class DemoTopDownCamera : MonoBehaviour
    {
        public enum FitMode { NpcArea, NavMesh, Manual }

        private static readonly FieldInfo PointAField =
            typeof(NavMeshPingPongPatrol).GetField("pointA", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo PointBField =
            typeof(NavMeshPingPongPatrol).GetField("pointB", BindingFlags.Instance | BindingFlags.NonPublic);

        [SerializeField] private Camera targetCamera;
        [SerializeField] private FitMode fitMode = FitMode.NpcArea;
        [Tooltip("NPC 이동 범위 바깥으로 더 보여 줄 거리(m). 청취 반경 정도가 적당")]
        [SerializeField, Min(0f)] private float padding = 3f;
        [Tooltip("NpcArea: NPC가 범위 밖으로 나가면 범위를 넓힌다")]
        [SerializeField] private bool expandWhenNpcLeaves = true;
        [Tooltip("최소 화면 범위(한 변, m)")]
        [SerializeField, Min(2f)] private float minimumSize = 14f;
        [Tooltip("90 = 바로 위에서 내려다봄")]
        [SerializeField, Range(45f, 90f)] private float pitch = 90f;
        [Tooltip("화면 위쪽이 가리킬 방향(도)")]
        [SerializeField] private float yaw;
        [SerializeField] private bool orthographic = true;
        [SerializeField, Min(0.1f)] private float smoothTime = 0.6f;
        [SerializeField] private Bounds manualBounds = new(Vector3.zero, new Vector3(60f, 10f, 60f));

        [Header("Free Control")]
        [SerializeField] private bool allowFreeControl = true;
        [Tooltip("휠 한 칸당 확대/축소 비율")]
        [SerializeField, Range(0.5f, 0.98f)] private float wheelZoomStep = 0.88f;
        [Tooltip("키보드 이동 속도 (화면 높이의 몇 배/초)")]
        [SerializeField, Min(0.1f)] private float keyboardPanSpeed = 0.8f;
        [SerializeField, Min(0.5f)] private float minOrthographicSize = 3f;
        [Tooltip("자동 맞춤 크기의 몇 배까지 축소할 수 있는지")]
        [SerializeField, Min(1f)] private float maxZoomOutFactor = 4f;

        private Bounds _area;
        private bool _hasArea;
        private float _currentSize;
        private Vector3 _currentPosition;
        private float _sizeVelocity;
        private Vector3 _positionVelocity;
        private float _nextTrackTime;
        private bool _snap = true;
        private bool _manual;
        private Vector3 _manualCenter;
        private float _manualSize;
        private bool _panning;
        private float _fitSize = 10f;

        /// <summary>UI 위에서는 휠·드래그를 무시하도록 컨트롤러가 지정한다.</summary>
        public Func<Vector2, bool> IsPointerBlocked { get; set; }
        internal bool InputEnabled { get; set; } = true;
        /// <summary>WASD·방향키 이동 허용 (플레이어가 없는 모드에서만 켠다).</summary>
        public bool KeyboardPanEnabled { get; set; }
        /// <summary>따라갈 대상 (V로 켜고 끔).</summary>
        public Transform FollowTarget { get; set; }
        public bool Following { get; private set; }
        public bool IsManual => _manual;

        public Camera Camera => targetCamera;
        /// <summary>현재 보여 주는 범위(여백 포함 전).</summary>
        public Bounds Area => _area;

        private void Awake()
        {
            if (targetCamera == null)
                targetCamera = Camera.main;
        }

        private void Start() => Apply();

        internal void ResumeView()
        {
            _panning = false;
            if (!_manual)
                _snap = true;
        }

        [ContextMenu("Apply")]
        public void Apply()
        {
            if (targetCamera == null)
                return;
            DisableCameraDrivers();
            _hasArea = false;
            _area = ComputeBounds();
            _hasArea = true;
            _snap = true;
            _manual = false;
            Following = false;
        }

        /// <summary>자유 조작을 끝내고 자동 맞춤으로 돌아간다.</summary>
        public void ResetView()
        {
            _manual = false;
            Following = false;
            _positionVelocity = Vector3.zero;
            _sizeVelocity = 0f;
        }

        private void Update()
        {
            // 첫 화면이 잡히기 전(_snap)에는 조작을 받지 않는다.
            if (!allowFreeControl || !InputEnabled || targetCamera == null || !_hasArea || _snap)
                return;
            Mouse mouse = Mouse.current;
            Keyboard keyboard = Keyboard.current;
            bool typing = GUIUtility.keyboardControl != 0;

            if (mouse != null)
            {
                Vector2 pointer = mouse.position.ReadValue();
                bool blocked = IsPointerBlocked != null && IsPointerBlocked(pointer);

                float scroll = mouse.scroll.ReadValue().y;
                if (!blocked && Mathf.Abs(scroll) > 0.01f)
                {
                    // Windows는 한 칸 = 120, 정규화 설정이면 한 칸 = 1. 둘 다 '칸 수'로 바꾼다.
                    float notches = Mathf.Abs(scroll) >= 10f ? scroll / 120f : scroll;
                    ZoomAt(pointer, Mathf.Pow(wheelZoomStep, notches));
                }

                if (mouse.middleButton.wasPressedThisFrame && !blocked)
                    _panning = true;
                if (!mouse.middleButton.isPressed)
                    _panning = false;
                if (_panning)
                {
                    Vector2 delta = mouse.delta.ReadValue();
                    if (delta.sqrMagnitude > 0f)
                        PanScreen(-delta);
                }
            }

            if (keyboard == null || typing)
                return;

            if (keyboard.zKey.wasPressedThisFrame)
                ResetView();
            if (keyboard.vKey.wasPressedThisFrame && FollowTarget != null)
            {
                EnterManual();
                Following = !Following;
            }

            float zoomInput = 0f;
            if (keyboard.equalsKey.isPressed || keyboard.numpadPlusKey.isPressed) zoomInput -= 1f;
            if (keyboard.minusKey.isPressed || keyboard.numpadMinusKey.isPressed) zoomInput += 1f;
            if (zoomInput != 0f)
                ZoomAt(new Vector2(Screen.width * 0.5f, Screen.height * 0.5f), Mathf.Exp(zoomInput * 1.5f * Time.unscaledDeltaTime));

            if (KeyboardPanEnabled)
            {
                Vector2 move = Vector2.zero;
                if (keyboard.wKey.isPressed || keyboard.upArrowKey.isPressed) move.y += 1f;
                if (keyboard.sKey.isPressed || keyboard.downArrowKey.isPressed) move.y -= 1f;
                if (keyboard.dKey.isPressed || keyboard.rightArrowKey.isPressed) move.x += 1f;
                if (keyboard.aKey.isPressed || keyboard.leftArrowKey.isPressed) move.x -= 1f;
                if (move != Vector2.zero)
                {
                    float speed = keyboardPanSpeed * Screen.height * (keyboard.leftShiftKey.isPressed ? 2.5f : 1f);
                    PanScreen(move.normalized * speed * Time.unscaledDeltaTime);
                }
            }
        }

        private void EnterManual()
        {
            if (_manual)
                return;
            _manual = true;
            _manualCenter = _currentPosition;
            _manualSize = _currentSize;
        }

        // 화면 픽셀 이동량만큼 지면에서 카메라 중심을 옮긴다.
        private void PanScreen(Vector2 pixels)
        {
            EnterManual();
            Following = false;
            float worldPerPixel = 2f * _manualSize / Mathf.Max(1, Screen.height);
            Vector3 right = Quaternion.Euler(0f, yaw, 0f) * Vector3.right;
            Vector3 up = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
            _manualCenter += (right * pixels.x + up * pixels.y) * worldPerPixel;
        }

        // 커서 아래 지점이 고정되도록 확대/축소한다.
        private void ZoomAt(Vector2 pointer, float factor)
        {
            EnterManual();
            float maxSize = Mathf.Max(_fitSize * maxZoomOutFactor, minOrthographicSize * 2f);
            float newSize = Mathf.Clamp(_manualSize * factor, minOrthographicSize, maxSize);
            if (!Following && TryGroundPoint(pointer, out Vector3 anchor))
            {
                float ratio = newSize / Mathf.Max(0.001f, _manualSize);
                Vector3 offset = _manualCenter - anchor;
                offset.y = 0f;
                _manualCenter = anchor + offset * ratio + Vector3.up * (_manualCenter.y - anchor.y);
            }
            _manualSize = newSize;
        }

        private bool TryGroundPoint(Vector2 pointer, out Vector3 point)
        {
            Ray ray = targetCamera.ScreenPointToRay(pointer);
            var plane = new Plane(Vector3.up, new Vector3(0f, _manualCenter.y, 0f));
            if (plane.Raycast(ray, out float enter))
            {
                point = ray.GetPoint(enter);
                return true;
            }
            point = default;
            return false;
        }

        private void LateUpdate()
        {
            if (targetCamera == null || !_hasArea)
                return;

            if (fitMode == FitMode.NpcArea && expandWhenNpcLeaves && Time.time >= _nextTrackTime)
            {
                _nextTrackTime = Time.time + 0.5f;
                foreach (NPCInteraction npc in FindObjectsByType<NPCInteraction>(FindObjectsSortMode.None))
                    if (npc != null && npc.isActiveAndEnabled)
                        _area.Encapsulate(npc.transform.position);
            }

            ComputeFrame(out Vector3 targetPosition, out Quaternion rotation, out float targetSize);
            _fitSize = targetSize;
            if (_manual)
            {
                if (Following && FollowTarget != null && FollowTarget.gameObject.activeInHierarchy)
                {
                    Vector3 follow = FollowTarget.position;
                    _manualCenter = Vector3.Lerp(_manualCenter, new Vector3(follow.x, _manualCenter.y, follow.z),
                        1f - Mathf.Exp(-6f * Time.unscaledDeltaTime));
                }
                _currentPosition = _manualCenter;
                _currentSize = _manualSize;
            }
            else if (_snap)
            {
                _snap = false;
                _currentPosition = targetPosition;
                _currentSize = targetSize;
            }
            else
            {
                _currentPosition = Vector3.SmoothDamp(_currentPosition, targetPosition, ref _positionVelocity, smoothTime);
                _currentSize = Mathf.SmoothDamp(_currentSize, targetSize, ref _sizeVelocity, smoothTime);
            }

            targetCamera.orthographic = orthographic;
            float distance = Mathf.Max(_area.size.y, 10f) + 100f;
            if (orthographic)
                targetCamera.orthographicSize = _currentSize;
            else
                distance = _currentSize / Mathf.Tan(targetCamera.fieldOfView * 0.5f * Mathf.Deg2Rad) + _area.extents.y;

            Vector3 center = _currentPosition;
            targetCamera.transform.SetPositionAndRotation(center - rotation * Vector3.forward * distance, rotation);
            targetCamera.nearClipPlane = 0.3f;
            targetCamera.farClipPlane = Mathf.Max(1000f, distance * 3f);
        }

        private void ComputeFrame(out Vector3 center, out Quaternion rotation, out float halfSize)
        {
            Bounds framed = _area;
            if (fitMode != FitMode.Manual)
                framed.Expand(new Vector3(padding * 2f, 0f, padding * 2f));
            Vector3 size = framed.size;
            size.x = Mathf.Max(size.x, minimumSize);
            size.z = Mathf.Max(size.z, minimumSize);

            center = framed.center;
            rotation = Quaternion.Euler(pitch, yaw, 0f);
            float halfX = size.x * 0.5f;
            float halfZ = size.z * 0.5f;
            float radians = yaw * Mathf.Deg2Rad;
            float screenHalfWidth = Mathf.Abs(Mathf.Cos(radians)) * halfX + Mathf.Abs(Mathf.Sin(radians)) * halfZ;
            float screenHalfDepth = Mathf.Abs(Mathf.Sin(radians)) * halfX + Mathf.Abs(Mathf.Cos(radians)) * halfZ;
            float screenHalfHeight = screenHalfDepth * Mathf.Sin(pitch * Mathf.Deg2Rad);
            halfSize = Mathf.Max(screenHalfHeight, screenHalfWidth / Mathf.Max(0.1f, targetCamera.aspect));
        }

        private Bounds ComputeBounds()
        {
            switch (fitMode)
            {
                case FitMode.Manual:
                    return manualBounds;
                case FitMode.NavMesh:
                    NavMeshTriangulation triangulation = NavMesh.CalculateTriangulation();
                    if (triangulation.vertices != null && triangulation.vertices.Length > 0)
                    {
                        var navBounds = new Bounds(triangulation.vertices[0], Vector3.zero);
                        foreach (Vector3 vertex in triangulation.vertices)
                            navBounds.Encapsulate(vertex);
                        return navBounds;
                    }
                    return NpcAreaBounds();
                default:
                    return NpcAreaBounds();
            }
        }

        /// <summary>NPC 현재 위치 + 순찰 지점 A/B. NPC가 없으면 수동 범위.</summary>
        private Bounds NpcAreaBounds()
        {
            var points = new List<Vector3>();
            foreach (NPCInteraction npc in FindObjectsByType<NPCInteraction>(FindObjectsSortMode.None))
            {
                if (npc == null)
                    continue;
                points.Add(npc.transform.position);
                if (npc.TryGetComponent(out NavMeshPingPongPatrol patrol))
                {
                    AddPatrolPoint(points, PointAField, patrol);
                    AddPatrolPoint(points, PointBField, patrol);
                }
            }
            if (points.Count == 0)
                return manualBounds;

            var bounds = new Bounds(points[0], Vector3.zero);
            foreach (Vector3 point in points)
                bounds.Encapsulate(point);
            return bounds;
        }

        private static void AddPatrolPoint(List<Vector3> points, FieldInfo field, NavMeshPingPongPatrol patrol)
        {
            if (field?.GetValue(patrol) is Transform point && point != null)
                points.Add(point.position);
        }

        private void DisableCameraDrivers()
        {
            foreach (Behaviour behaviour in targetCamera.GetComponents<Behaviour>())
            {
                if (behaviour == null || behaviour == targetCamera || behaviour == this)
                    continue;
                string typeName = behaviour.GetType().Name;
                if (typeName.Contains("Cinemachine", StringComparison.Ordinal) ||
                    behaviour is FreeCameraController)
                {
                    behaviour.enabled = false;
                }
            }
        }

        private void OnDrawGizmosSelected()
        {
            Gizmos.color = Color.cyan;
            Bounds bounds = fitMode == FitMode.Manual || !_hasArea ? manualBounds : _area;
            Gizmos.DrawWireCube(bounds.center, bounds.size);
        }
    }
}
