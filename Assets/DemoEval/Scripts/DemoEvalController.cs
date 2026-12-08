using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using GameEngineering.Perception.AudioSaliency;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.InputSystem;
using NPCLevel = INPCLevelBehaviour.NPCLevel;

namespace GameEngineering.DemoEval
{
    /// <summary>
    /// 탑뷰 이벤트 시연·질문 수집 씬의 진입점.
    ///  - 모드 A (AI LOD): 플레이어가 있고 기존 거리 기반 레벨이 동작한다. 우클릭으로 플레이어 이동.
    ///  - 모드 B (레벨 고정): 플레이어를 끄고 모든 NPC를 1/2/3레벨로 고정한다.
    ///  - 좌클릭: 선택한 이벤트를 그 지점에서 발생 → (자동 질문이면) 지연 후 모든 NPC에게 질문 → 결과 팝업.
    /// 이벤트 목록은 Resources/DemoEvents/의 DemoEventDefinition 에셋을 자동으로 읽는다.
    /// 로그는 프로젝트 폴더/Logs/DemoEval/ (버전 관리 제외).
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-100)]
    public sealed class DemoEvalController : MonoBehaviour
    {
        public enum Mode { AiLod, FixedLevel }

        public const string EventResourceFolder = "DemoEvents";

        [Header("References (비우면 자동 탐색)")]
        [SerializeField] private DemoTopDownCamera topDownCamera;
        [SerializeField] private NpcSurveyRunner survey;
        [SerializeField] private GameObject player;

        [Header("Events")]
        [Tooltip("Resources/DemoEvents 외에 추가로 쓸 이벤트")]
        [SerializeField] private List<DemoEventDefinition> extraEvents = new();
        [Tooltip("공을 떨어뜨린 사람 등, 이벤트 주체 이름. 기억에 '○○이 던진 물체가…'로 남는다")]
        [SerializeField] private string instigatorName = "어떤 사람";
        [Tooltip("이벤트 판정(누가 인지했는가)을 이벤트 종료 후 몇 초 뒤에 기록할지")]
        [SerializeField, Min(0f)] private float evaluateAfterSettle = 1f;

        [Header("Mode")]
        [SerializeField] private Mode startMode = Mode.AiLod;
        [SerializeField] private NPCLevel fixedLevel = NPCLevel.Level1;
        [Tooltip("Enable the FinalScene camera switch and keep the player active in fixed-level mode.")]
        [SerializeField] private bool allowThirdPersonView;
        [SerializeField] private bool showModelSetupOnStart;
        [SerializeField] private bool autoAsk = true;
        [Tooltip("이벤트를 일으키기 전에 모든 NPC 기억을 지운다 (이전 질문·답변이 섞이지 않게)")]
        [SerializeField] private bool clearMemoriesBeforeEvent;

        [Header("Input")]
        [SerializeField] private LayerMask clickMask = ~0;
        [SerializeField, Min(1f)] private float clickDistance = 2000f;

        [Header("Display")]
        [SerializeField] private bool showUi = true;
        [SerializeField] private bool showNpcLabels = true;
        [Tooltip("UI 크기 배율. 화면 높이 720 기준으로 자동 조절한 뒤 곱한다")]
        [SerializeField, Range(0.5f, 2f)] private float uiScale = 1f;
        [SerializeField] private Color markerColor = new(1f, 0.35f, 0.1f);
        [SerializeField] private Color ringColor = new(1f, 0.8f, 0.2f);
        [Tooltip("인지 범위 원 안쪽 채움 투명도")]
        [SerializeField, Range(0f, 0.6f)] private float ringFillAlpha = 0.14f;

        private readonly List<DemoEventDefinition> _events = new();
        private readonly List<Rect> _uiRects = new();
        private DemoSessionLog _log;
        private int _selectedEvent;
        private bool _showDialogueEvaluation;
        private bool _withDialogueContext = true;
        private int _dialogueTargetIndex;
        private NPCInteraction[] _dialogueTargets;
        private Vector3[] _dialogueStartPositions;
        private DialogueContextEvaluation _dialogueEvaluation;
        private GameObject _eventPreview;
        private int _eventSequence;
        private Mode _mode;
        private bool _thirdPerson;
        private CinemachineBrain _thirdPersonBrain;
        private PlayerDistanceLevelController _levelAllocator;
        private PlayerInteraction _playerInteraction;
        private PlayerGreetingCoordinator _greetingCoordinator;
        private TaskCompletionSource<bool> _startupSelection;
        private Task _startupLoad;
        private LocalQwen.DeviceMode _startupDevice;
        private LocalQwen.Backend _startupBackend;
        private string _startupLayers;
        private bool _startupFallback;
        private string _startupError;
        private Vector2 _startupScroll;
        private float _previousTimeScale;
        private bool _previousInteractionEnabled;
        private GameObject _instigator;
        private static readonly string[] DeviceOptions = { "자동", "CPU", "GPU" };
        private static readonly string[] BackendOptions = { "자동", "Vulkan", "CUDA" };
        private DemoGroundOverlay _marker;
        private DemoGroundOverlay _ring;
        private Vector3 _markerPoint;
        private bool _markerVisible;
        private DemoEventRecord _lastRecord;
        private bool _panelCollapsed;
        private Vector2 _controlsScroll;
        private bool _diagnosticsTabSelected;
        private DemoDiagnosticsPanel _diagnosticsPanel;
        private bool _showResults;
        private Vector2 _resultScroll;
        private string _questionDraft;
        private string _notice = "";
        private float _noticeUntil;
        private float _guiScale = 1f;
        private bool _stylesReady;
        private GUIStyle _title, _section, _label, _small, _button, _selectedButton, _box, _npcLabel, _answer, _textField, _toggle, _warn;
        private GUIStyle _resultRowLabel;

        public Mode CurrentMode => _mode;
        public IReadOnlyList<DemoEventDefinition> Events => _events;

        private void Awake()
        {
            if (topDownCamera == null) topDownCamera = FindFirstObjectByType<DemoTopDownCamera>();
            if (survey == null) survey = FindFirstObjectByType<NpcSurveyRunner>();
            if (player == null)
            {
                PlayerDistanceLevelController distance =
                    FindFirstObjectByType<PlayerDistanceLevelController>(FindObjectsInactive.Include);
                if (distance != null)
                    player = distance.gameObject;
            }
            if (player != null)
            {
                _levelAllocator = player.GetComponent<PlayerDistanceLevelController>();
                _playerInteraction = player.GetComponent<PlayerInteraction>();
                _greetingCoordinator = player.GetComponent<PlayerGreetingCoordinator>();
            }

            if (showModelSetupOnStart)
                PrepareModelSetup();

            _log = new DemoSessionLog();
            if (survey != null)
            {
                survey.Log = _log;
                survey.Completed += OnSurveyCompleted;
            }

            LoadEvents();
            _instigator = new GameObject(string.IsNullOrWhiteSpace(instigatorName) ? "어떤 사람" : instigatorName.Trim());
            _instigator.transform.SetParent(transform, false);
        }

        private void Start()
        {
            if (topDownCamera != null)
            {
                topDownCamera.IsPointerBlocked = IsOverUi;
                topDownCamera.FollowTarget = player != null ? player.transform : null;
            }
            if (allowThirdPersonView && topDownCamera != null && topDownCamera.Camera != null)
                _thirdPersonBrain = topDownCamera.Camera.GetComponent<CinemachineBrain>();
            SetThirdPersonView(false);
            _questionDraft = survey != null ? survey.Question : string.Empty;
            _diagnosticsPanel = new DemoDiagnosticsPanel(FindFirstObjectByType<AIMetricsRecorder>());
            SetMode(startMode);
            if (allowThirdPersonView && showModelSetupOnStart)
            {
                _dialogueTargets = NpcSurveyRunner.FindNpcs().ToArray();
                _dialogueStartPositions = _dialogueTargets.Select(npc => npc.transform.position).ToArray();
            }
        }

        private void OnDestroy()
        {
            EndModelSetup();
            _dialogueEvaluation?.Dispose();
            _diagnosticsPanel?.Dispose();
            if (survey != null)
                survey.Completed -= OnSurveyCompleted;
            if (_log != null)
            {
                if (_log.HasContent)
                {
                    string path = _log.ExportReport();
                    Debug.Log($"[DemoEval] 세션 보고서 저장: {path}");
                }
                _log.Dispose();
            }
            ClearEventPreview();
            _lastRecord?.Handle?.Dispose();
            _marker?.Destroy();
            _ring?.Destroy();
        }

        private void OnDisable() => _diagnosticsPanel?.Update(false);

        private void PrepareModelSetup()
        {
            _startupSelection = LocalQwen.DeferStartup();
            if (_startupSelection == null)
                return;

            var provider = survey != null ? survey.Provider as LocalQwenDialogueReplyProvider : null;
            if (provider == null)
                provider = FindFirstObjectByType<LocalQwenDialogueReplyProvider>(FindObjectsInactive.Include);
            var settings = provider != null
                ? provider.InferenceSettings
                : (Mode: LocalQwen.DeviceMode.Auto, Backend: LocalQwen.Backend.Auto, Layers: -1, CpuFallback: true);
            _startupDevice = settings.Mode;
            _startupBackend = settings.Backend;
            _startupLayers = settings.Layers.ToString();
            _startupFallback = settings.CpuFallback;

            _previousTimeScale = Time.timeScale;
            Time.timeScale = 0f;
            if (topDownCamera != null)
                topDownCamera.InputEnabled = false;
            if (_playerInteraction != null)
            {
                _previousInteractionEnabled = _playerInteraction.enabled;
                _playerInteraction.enabled = false;
            }
        }

        private void EndModelSetup()
        {
            if (_startupSelection == null)
                return;

            LocalQwen.ReleaseStartup(_startupSelection);
            _startupSelection = null;
            Time.timeScale = _previousTimeScale;
            if (topDownCamera != null)
                topDownCamera.InputEnabled = true;
            if (_playerInteraction != null)
                _playerInteraction.enabled = _previousInteractionEnabled;
            GUIUtility.keyboardControl = 0;
        }

        private void StartModelLoad()
        {
            if (_startupSelection == null || _startupLoad != null)
                return;

            int layers = 0;
            if (_startupDevice != LocalQwen.DeviceMode.CPU &&
                (!int.TryParse(_startupLayers, out layers) || layers < -1 ||
                 (_startupDevice == LocalQwen.DeviceMode.GPU && layers == 0)))
            {
                _startupError = "GPU 레이어 수를 확인하세요. -1은 전체, 양수는 지정한 개수입니다. 자동 모드에서는 0으로 CPU를 선택할 수 있습니다.";
                return;
            }

            _startupError = null;
            GUIUtility.keyboardControl = 0;
            _startupLoad = LocalQwen.LoadConfiguredModelAsync(_startupSelection,
                _startupDevice, _startupBackend, layers, _startupFallback);
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            if (hasFocus && (!allowThirdPersonView || _playerInteraction == null || !_playerInteraction.IsTalking))
                SetPlayerLook(_thirdPerson);
        }

        // ───────── 이벤트 목록 ─────────

        public void LoadEvents()
        {
            _events.Clear();
            _events.AddRange(Resources.LoadAll<DemoEventDefinition>(EventResourceFolder));
            foreach (DemoEventDefinition extra in extraEvents)
                if (extra != null && !_events.Contains(extra))
                    _events.Add(extra);
            _events.Sort((a, b) => a.Order != b.Order
                ? a.Order.CompareTo(b.Order)
                : string.CompareOrdinal(a.DisplayName, b.DisplayName));
            _selectedEvent = Mathf.Clamp(_selectedEvent, 0, Mathf.Max(0, _events.Count - 1));
            if (_events.Count == 0)
                Debug.LogWarning($"[DemoEval] 이벤트가 없습니다. Resources/{EventResourceFolder}/에 DemoEventDefinition 에셋을 넣어 주세요.", this);
        }

        // ───────── 모드 ─────────

        public void SetMode(Mode mode)
        {
            _mode = mode;
            if (topDownCamera != null)
                topDownCamera.KeyboardPanEnabled = !allowThirdPersonView && mode == Mode.FixedLevel;
            if (allowThirdPersonView)
            {
                if (player != null && !player.activeSelf)
                    player.SetActive(true);
                _levelAllocator?.SetFixedProcessingLevel(mode == Mode.FixedLevel ? fixedLevel : (NPCLevel?)null);
                return;
            }

            if (mode == Mode.AiLod)
            {
                if (player != null && !player.activeSelf)
                    player.SetActive(true);
                SetPlayerLook(false);
            }
            else
            {
                if (player != null && player.activeSelf)
                    player.SetActive(false);
                ApplyFixedLevel(fixedLevel);
            }
        }

        public void ApplyFixedLevel(NPCLevel level)
        {
            fixedLevel = level;
            if (_mode != Mode.FixedLevel)
                return;
            if (allowThirdPersonView && _levelAllocator != null)
            {
                _levelAllocator.SetFixedProcessingLevel(level);
                return;
            }
            foreach (NPCLevelController npc in FindObjectsByType<NPCLevelController>(FindObjectsSortMode.None))
                if (npc != null && npc.isActiveAndEnabled)
                    npc.SetLevel(level);
        }

        private string ModeLabel => _mode == Mode.AiLod ? "AI_LOD" : $"FIXED_{fixedLevel}";

        private void SetThirdPersonView(bool active)
        {
            if (active && _thirdPersonBrain == null)
                return;
            if (allowThirdPersonView && _playerInteraction != null && _playerInteraction.IsTalking)
                return;

            _thirdPerson = active;
            GUIUtility.keyboardControl = 0;
            if (_thirdPersonBrain != null)
            {
                topDownCamera.enabled = !active;
                _thirdPersonBrain.enabled = active;
                if (active)
                {
                    _marker?.Hide();
                    _ring?.Hide();
                    topDownCamera.Camera.orthographic = false;
                    _thirdPersonBrain.ResetState();
                }
                else
                {
                    topDownCamera.ResumeView();
                }
            }
            SetPlayerLook(active);
        }

        // ───────── 입력 ─────────

        private void Update()
        {
            if (_startupSelection != null)
            {
                if (_startupLoad?.IsCompleted == true)
                {
                    Task completed = _startupLoad;
                    _startupLoad = null;
                    if (completed.IsCompletedSuccessfully)
                        EndModelSetup();
                    else
                        _startupError = completed.Exception?.GetBaseException().Message ?? "모델 로드가 취소되었습니다.";
                }
                return;
            }

            bool tabbed = !_thirdPerson && UsesTabbedLayout(Screen.width / GetGuiScale());
            _diagnosticsPanel?.Update(showUi, !tabbed || _diagnosticsTabSelected);
            Keyboard keyboard = Keyboard.current;
            if (allowThirdPersonView && keyboard != null && keyboard.f4Key.wasPressedThisFrame)
            {
                SetThirdPersonView(!_thirdPerson);
                return;
            }

            bool typing = GUIUtility.keyboardControl != 0;
            if (keyboard != null && !typing)
            {
                if (!_thirdPerson && keyboard.tabKey.wasPressedThisFrame && _events.Count > 0)
                    SelectEvent((_selectedEvent + 1) % _events.Count);
                if (keyboard.mKey.wasPressedThisFrame)
                    SetMode(_mode == Mode.AiLod ? Mode.FixedLevel : Mode.AiLod);
                if (_mode == Mode.FixedLevel)
                {
                    if (keyboard.f1Key.wasPressedThisFrame) ApplyFixedLevel(NPCLevel.Level1);
                    if (keyboard.f2Key.wasPressedThisFrame) ApplyFixedLevel(NPCLevel.Level2);
                    if (keyboard.f3Key.wasPressedThisFrame) ApplyFixedLevel(NPCLevel.Level3);
                }
                if (!_thirdPerson && keyboard.gKey.wasPressedThisFrame) AskNow();
                if (!_thirdPerson && keyboard.rKey.wasPressedThisFrame) _showResults = !_showResults;
                if (keyboard.escapeKey.wasPressedThisFrame) _showResults = false;
                if (keyboard.hKey.wasPressedThisFrame) showUi = !showUi;
            }

            if (_thirdPerson)
                return;

            UpdatePerceptionRing();
            Mouse mouse = Mouse.current;
            if (mouse == null || ViewCamera() == null)
                return;
            Vector2 screen = mouse.position.ReadValue();
            if (IsOverUi(screen))
                return;

            if (mouse.leftButton.wasPressedThisFrame && TryGetGroundPoint(screen, out Vector3 point))
                TriggerSelectedEvent(point);
            else if (mouse.rightButton.wasPressedThisFrame && (allowThirdPersonView || _mode == Mode.AiLod) &&
                     TryGetGroundPoint(screen, out point))
                MovePlayer(point);
        }

        public void SelectEvent(int index)
        {
            if (index < 0 || index >= _events.Count || (survey != null && survey.IsRunning))
                return;

            ClearEventPreview();
            _selectedEvent = index;
            _eventPreview = _events[index].CreateSelectionPreview();
        }

        private void ClearEventPreview()
        {
            if (_eventPreview == null)
                return;

            _eventPreview.SetActive(false);
            Destroy(_eventPreview);
            _eventPreview = null;
        }

        public bool TriggerSelectedEvent(Vector3 point)
        {
            if (_startupSelection != null || _thirdPerson || _events.Count == 0 || _dialogueEvaluation != null)
                return false;
            if (survey != null && survey.IsRunning)
            {
                ShowNotice("질문 수집 중에는 새 이벤트를 발생시킬 수 없습니다");
                return false;
            }

            DemoEventDefinition definition = _events[_selectedEvent];
            if (definition.RequiresSelectionPreview && _eventPreview == null)
            {
                ShowNotice("이벤트를 다시 선택해 준비 오브젝트를 설치하세요");
                return false;
            }

            if (clearMemoriesBeforeEvent)
                ClearAllMemories();

            DemoEventRecord record = _log.CaptureBeforeEvent(ModeLabel);

            DemoEventHandle handle;
            try
            {
                handle = definition.Trigger(point, new DemoEventContext(_instigator, player));
            }
            catch (Exception error)
            {
                Debug.LogException(error, definition);
                return false;
            }
            if (handle == null)
            {
                ShowNotice("이 씬에서는 선택한 이벤트를 실행할 수 없습니다");
                return false;
            }

            ClearEventPreview();
            _lastRecord?.Handle?.Dispose();
            handle.Sequence = ++_eventSequence;
            _log.AttachEvent(record, handle, point);
            _lastRecord = record;
            _showResults = false;
            ShowMarker(handle.Point);
            StartCoroutine(EvaluateWhenSettled(record));
            Debug.Log($"[DemoEval] 이벤트 #{handle.Sequence} {definition.DisplayName} @ {point:F1} ({ModeLabel})", this);
            survey?.RegisterEvent(record, autoAsk);
            return true;
        }

        private IEnumerator EvaluateWhenSettled(DemoEventRecord record)
        {
            while (record.Handle != null && !record.Handle.IsSettled)
                yield return null;
            yield return new WaitForSeconds(evaluateAfterSettle);
            _log.EvaluateEvent(record);
        }

        public void AskNow()
        {
            if (_dialogueEvaluation == null && _startupSelection == null && !_thirdPerson && survey != null && survey.StartSurvey(ModeLabel, false))
                _showResults = false;
        }

        public void ClearAllMemories()
        {
            int count = 0;
            foreach (NPCMemoryStore store in FindObjectsByType<NPCMemoryStore>(FindObjectsSortMode.None))
            {
                if (store == null)
                    continue;
                store.ClearMemories();
                count++;
            }
            // 소리는 기억이 아니라 AudioSaliency의 '최근 인지한 소리'(프롬프트 주변 소리 블록, 최근 60초)에 남는다.
            // 그것까지 비워야 NPC가 이전 사건을 말하지 않는다. 습관화(같은 소리에 익숙해짐)도 함께 초기화된다.
            AudioSaliency.ResetState();
            _log.Note($"NPC {count}명 기억 삭제 + 최근 소리·습관화 초기화");
            ShowNotice($"NPC {count}명의 기억과 최근 소리를 지웠습니다");
        }

        public void ExportReport()
        {
            if (!_log.HasContent)
            {
                ShowNotice("기록할 내용이 없습니다");
                return;
            }
            string path = _log.ExportReport();
            ShowNotice($"보고서 저장: {System.IO.Path.GetFileName(path)}");
            Debug.Log($"[DemoEval] 보고서 저장: {path}", this);
        }

        public void OpenLogFolder()
        {
            System.IO.Directory.CreateDirectory(_log.Folder);
            Application.OpenURL("file:///" + _log.Folder.Replace('\\', '/'));
        }

        private void OnSurveyCompleted()
        {
            _showResults = true;
            _resultScroll = Vector2.zero;
        }

        private bool TryGetGroundPoint(Vector2 screen, out Vector3 point)
        {
            point = default;
            Ray ray = ViewCamera().ScreenPointToRay(screen);
            if (!Physics.Raycast(ray, out RaycastHit hit, clickDistance, clickMask, QueryTriggerInteraction.Ignore))
                return false;
            point = hit.point;
            return true;
        }

        private void MovePlayer(Vector3 point)
        {
            if (player == null || !player.activeInHierarchy)
                return;
            CharacterController characterController = player.GetComponent<CharacterController>();
            bool wasEnabled = characterController != null && characterController.enabled;
            if (characterController != null) characterController.enabled = false;
            player.transform.position = point;
            if (characterController != null) characterController.enabled = wasEnabled;
        }

        private Camera ViewCamera() => topDownCamera != null && topDownCamera.Camera != null
            ? topDownCamera.Camera
            : UnityEngine.Camera.main;

        private void SetPlayerLook(bool thirdPerson)
        {
            if (player != null)
            {
                foreach (StarterAssets.StarterAssetsInputs inputs in
                         player.GetComponentsInChildren<StarterAssets.StarterAssetsInputs>(true))
                {
                    inputs.cursorLocked = thirdPerson;
                    inputs.cursorInputForLook = thirdPerson;
                    inputs.LookInput(Vector2.zero);
                }
            }
            Cursor.lockState = thirdPerson ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !thirdPerson;
        }

        private bool IsOverUi(Vector2 screen)
        {
            if (_startupSelection != null)
                return true;
            if (!showUi)
                return false;
            var guiPoint = new Vector2(screen.x, Screen.height - screen.y) / Mathf.Max(0.01f, _guiScale);
            return _uiRects.Any(rect => rect.Contains(guiPoint));
        }

        private void ShowNotice(string text)
        {
            _notice = text;
            _noticeUntil = Time.unscaledTime + 3f;
        }

        // ───────── 지면 표시 (이벤트 지점, 인지 범위) ─────────

        private void ShowMarker(Vector3 point)
        {
            _markerPoint = point;
            _markerVisible = true;
        }

        // 화면 크기(카메라 확대 정도)에 맞춰 선 두께를 정한다.
        private float ScreenMetres(float fractionOfHeight)
        {
            Camera camera = ViewCamera();
            float halfHeight = camera != null && camera.orthographic ? camera.orthographicSize : 15f;
            return Mathf.Max(0.05f, halfHeight * 2f * fractionOfHeight);
        }

        private void UpdatePerceptionRing()
        {
            _marker ??= new DemoGroundOverlay("DemoEval Event Marker", 2);
            _ring ??= new DemoGroundOverlay("DemoEval Perception Area", 0);

            if (_markerVisible)
                _marker.Show(_markerPoint, ScreenMetres(0.012f), markerColor, 0.9f, ScreenMetres(0.004f));
            else
                _marker.Hide();

            DemoEventHandle handle = _lastRecord?.Handle;
            if (handle?.Definition != null &&
                handle.Definition.TryGetPerceptionArea(handle, out Vector3 center, out float radius) && radius > 0f)
                _ring.Show(center, radius, ringColor, ringFillAlpha, ScreenMetres(0.004f));
            else
                _ring.Hide();
        }

        // ───────── 화면 ─────────

        private void EnsureStyles()
        {
            if (_stylesReady)
                return;
            _stylesReady = true;
            _title = DemoGui.With(GUI.skin.label, 17, false, FontStyle.Bold);
            _title.normal.textColor = DemoGui.PrimaryText;
            _section = DemoGui.With(GUI.skin.label, 13, true, FontStyle.Bold);
            _section.normal.textColor = DemoGui.Accent;
            _label = DemoGui.With(GUI.skin.label, 13, true);
            _label.normal.textColor = DemoGui.PrimaryText;
            _small = DemoGui.With(GUI.skin.label, 12, true);
            _small.normal.textColor = DemoGui.SecondaryText;
            _label.richText = _small.richText = false;
            _resultRowLabel = new GUIStyle(_label) { richText = true };
            _warn = DemoGui.With(GUI.skin.label, 12, true, FontStyle.Bold);
            _warn.normal.textColor = new Color(1f, 0.55f, 0.4f);
            _answer = DemoGui.With(GUI.skin.label, 12, true);
            _answer.normal.textColor = new Color(1f, 0.95f, 0.75f);
            _button = DemoGui.Button(GUI.skin.button, false);
            _selectedButton = DemoGui.Button(GUI.skin.button, true);
            _box = new GUIStyle(GUI.skin.box) { normal = { background = DemoGui.Solid(new Color(0.04f, 0.045f, 0.052f, 0.94f)) } };
            _box.padding = new RectOffset(10, 10, 8, 8);
            _npcLabel = DemoGui.With(GUI.skin.label, 12, false, FontStyle.Bold);
            _npcLabel.alignment = TextAnchor.LowerCenter;
            _textField = DemoGui.With(GUI.skin.textField, 13);
            _textField.richText = false;
            _textField.fixedHeight = 28f;
            _toggle = DemoGui.With(GUI.skin.toggle, 12);
        }

        private float GetGuiScale() => Mathf.Clamp(Screen.height / 720f, 0.75f, 2f) * uiScale;

        private bool UsesTabbedLayout(float guiWidth) =>
            allowThirdPersonView && (guiWidth < 900f || Screen.width < 900);

        private void OnGUI()
        {
            if (Event.current.type == EventType.Repaint || !showUi)
                _uiRects.Clear();
            if (!showUi && _startupSelection == null)
                return;
            EnsureStyles();
            _guiScale = GetGuiScale();
            Matrix4x4 previous = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(_guiScale, _guiScale, 1f));
            float width = Screen.width / _guiScale;
            float height = Screen.height / _guiScale;

            if (_startupSelection != null)
            {
                DrawModelSetup(width, height);
                GUI.matrix = previous;
                return;
            }

            bool tabbed = !_thirdPerson && UsesTabbedLayout(width);
            if (_thirdPerson)
            {
                string mode = _mode == Mode.AiLod ? "자동 배정" : $"레벨 {LevelNumber(fixedLevel)} 고정";
                var hint = new Rect(12f, 12f, Mathf.Min(360f, width * 0.48f), 57f);
                GUI.Box(hint, GUIContent.none, _box);
                GUI.Label(new Rect(hint.x + 10f, hint.y + 5f, hint.width - 20f, hint.height - 10f),
                    $"NPC {mode} · 탑뷰로 전환 [F4]\nNPC 레벨 방식 전환 [M] · 고정 레벨 선택 [F1~F3]", _label);
            }
            else
            {
                if (showNpcLabels)
                    DrawWorldLabels();
                if (tabbed)
                    DrawPanelTabs(width);
                if (!tabbed || !_diagnosticsTabSelected)
                    DrawControlPanel(width, height, tabbed);
                DrawProgress(width, tabbed);
            }

            if (_diagnosticsPanel != null && (!tabbed || _diagnosticsTabSelected))
                AddUiRect(_diagnosticsPanel.Draw(width, height, _thirdPerson, _box, _title, _section, _label, _small, _button, tabbed));
            if (!_thirdPerson && _showResults)
                DrawResultPopup(width, height, tabbed);
            GUI.matrix = previous;
        }

        private void DrawModelSetup(float width, float height)
        {
            DemoGui.Fill(new Rect(0f, 0f, width, height), new Color(0f, 0f, 0f, 0.58f));
            float panelWidth = Mathf.Min(500f, width - 24f);
            float panelHeight = Mathf.Min(450f, height - 24f);
            GUILayout.BeginArea(new Rect((width - panelWidth) * 0.5f, (height - panelHeight) * 0.5f,
                panelWidth, panelHeight), _box);
            GUILayout.Label("Qwen 추론 장치 설정", _title);
            _startupScroll = GUILayout.BeginScrollView(_startupScroll);
            GUILayout.Label(LocalQwen.ModelFileName, _small);
            GUILayout.Label("테스트를 시작할 추론 장치를 선택하세요.", _label);
            GUILayout.Space(8f);

            GUI.enabled = _startupLoad == null;
            GUILayout.Label("실행 장치", _section);
            _startupDevice = (LocalQwen.DeviceMode)DrawSetupOptions((int)_startupDevice, DeviceOptions);
            if (_startupDevice != LocalQwen.DeviceMode.CPU)
            {
                GUILayout.Label("GPU 백엔드", _section);
                _startupBackend = (LocalQwen.Backend)DrawSetupOptions((int)_startupBackend, BackendOptions);
                GUILayout.Label(_startupDevice == LocalQwen.DeviceMode.Auto
                    ? "GPU 레이어 수 (-1: 전체, 양수: 지정, 0: CPU)"
                    : "GPU 레이어 수 (-1: 전체, 양수: 지정)", _label);
                _startupLayers = GUILayout.TextField(_startupLayers, 6, _textField);
                _startupFallback = GUILayout.Toggle(_startupFallback, "GPU 실패 시 CPU로 실행", _toggle);
            }
            GUILayout.Space(12f);
            if (GUILayout.Button(_startupLoad == null ? "모델 로드 및 테스트 시작" : "모델 로드 중…", _selectedButton))
                StartModelLoad();
            GUI.enabled = true;
            if (!string.IsNullOrEmpty(_startupError))
                GUILayout.Label(_startupError, _warn);
            GUILayout.Label("실행 장치를 바꾸려면 테스트를 종료했다가 다시 시작하세요.", _small);
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        private int DrawSetupOptions(int selection, string[] options)
        {
            GUILayout.BeginHorizontal();
            for (int index = 0; index < options.Length; index++)
                if (GUILayout.Button(options[index], index == selection ? _selectedButton : _button))
                    selection = index;
            GUILayout.EndHorizontal();
            return selection;
        }

        private void DrawPanelTabs(float width)
        {
            var bounds = new Rect(12f, 12f, Mathf.Min(380f, width - 24f), 42f);
            AddUiRect(bounds);
            GUILayout.BeginArea(bounds, _box);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("테스트 조작", _diagnosticsTabSelected ? _button : _selectedButton))
                _diagnosticsTabSelected = false;
            if (GUILayout.Button("성능 및 AI", _diagnosticsTabSelected ? _selectedButton : _button))
                _diagnosticsTabSelected = true;
            GUILayout.EndHorizontal();
            GUILayout.EndArea();
        }

        private void DrawControlPanel(float screenWidth, float screenHeight, bool tabbed)
        {
            float panelWidth = tabbed ? Mathf.Min(380f, screenWidth - 24f) : Mathf.Min(300f, screenWidth * 0.42f);
            float top = tabbed ? 60f : 12f;
            var bounds = new Rect(12f, top, panelWidth, _panelCollapsed ? 67f : screenHeight - top - 12f);
            AddUiRect(bounds);
            GUILayout.BeginArea(bounds, _box);

            GUILayout.BeginHorizontal();
            GUILayout.Label("NPC 테스트", _title);
            if (GUILayout.Button(_panelCollapsed ? "+" : "−", _button, GUILayout.Width(26f)))
                _panelCollapsed = !_panelCollapsed;
            GUILayout.EndHorizontal();

            if (!_panelCollapsed)
            {
                _controlsScroll = GUILayout.BeginScrollView(_controlsScroll);
                DrawPanelBody();
                GUILayout.EndScrollView();
            }
            else if (survey != null)
                GUILayout.Label(survey.Status, _small);

            GUILayout.EndArea();
        }

        private void DrawPanelBody()
        {
            if (_thirdPersonBrain != null && GUILayout.Button("3인칭으로 전환 [F4]", _button))
                SetThirdPersonView(true);

            GUILayout.Label("NPC 레벨 배정 [M]", _section);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("자동 배정", _mode == Mode.AiLod ? _selectedButton : _button)) SetMode(Mode.AiLod);
            if (GUILayout.Button("레벨 고정", _mode == Mode.FixedLevel ? _selectedButton : _button)) SetMode(Mode.FixedLevel);
            GUILayout.EndHorizontal();
            if (_mode == Mode.FixedLevel)
            {
                GUILayout.BeginHorizontal();
                foreach (NPCLevel level in new[] { NPCLevel.Level1, NPCLevel.Level2, NPCLevel.Level3 })
                    if (GUILayout.Button($"레벨 {LevelNumber(level)}", fixedLevel == level ? _selectedButton : _button))
                        ApplyFixedLevel(level);
                GUILayout.EndHorizontal();
            }
            if (showModelSetupOnStart && _greetingCoordinator != null)
            {
                _greetingCoordinator.EnableLevel2AiThoughts = GUILayout.Toggle(
                    _greetingCoordinator.EnableLevel2AiThoughts, "레벨 2 AI 생각·인사말", _toggle);
            }

            GUILayout.Space(8f);
            GUILayout.Label("사건 발생", _section);
            GUILayout.Label("사건을 선택한 뒤 맵에서 발생 위치를 클릭하세요.", _small);
            for (int index = 0; index < _events.Count; index++)
            {
                if (GUILayout.Button((index == _selectedEvent ? "▶ " : "") + _events[index].DisplayName,
                        index == _selectedEvent ? _selectedButton : _button))
                    SelectEvent(index);
            }
            if (_events.Count == 0)
                GUILayout.Label($"Resources/{EventResourceFolder}/에 이벤트 에셋 없음", _warn);

            GUILayout.Space(8f);
            GUILayout.Label("NPC에게 질문", _section);
            string edited = GUILayout.TextField(_questionDraft ?? string.Empty, _textField);
            if (edited != _questionDraft)
            {
                _questionDraft = edited;
                if (survey != null) survey.Question = edited;
            }
            if (Event.current.type == EventType.MouseDown && !GUILayoutUtility.GetLastRect().Contains(Event.current.mousePosition))
                GUIUtility.keyboardControl = 0;

            if (survey != null)
            {
                GUILayout.BeginHorizontal();
                autoAsk = GUILayout.Toggle(autoAsk, "사건 후 자동 질문", _toggle, GUILayout.Width(120f));
                GUILayout.Label($"{survey.DelaySeconds:0}초 뒤", _small, GUILayout.Width(52f));
                survey.DelaySeconds = Mathf.Round(GUILayout.HorizontalSlider(survey.DelaySeconds, 0f, 30f));
                GUILayout.EndHorizontal();
            }
            clearMemoriesBeforeEvent = GUILayout.Toggle(clearMemoriesBeforeEvent, " 이벤트 전 기억 삭제", _toggle);

            GUILayout.BeginHorizontal();
            GUI.enabled = survey != null && !survey.IsRunning;
            if (GUILayout.Button("지금 질문 [G]", _button)) AskNow();
            GUI.enabled = true;
            if (GUILayout.Button("답변 보기 [R]", _showResults ? _selectedButton : _button)) _showResults = !_showResults;
            GUILayout.EndHorizontal();

            GUILayout.Space(8f);
            DrawDialogueEvaluation();
            GUILayout.Label("기록 관리", _section);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("보고서 저장", _button)) ExportReport();
            if (GUILayout.Button("저장 폴더 열기", _button)) OpenLogFolder();
            GUILayout.EndHorizontal();
            GUI.enabled = survey == null || !survey.IsRunning;
            if (GUILayout.Button("NPC 기억 지우기", _button)) ClearAllMemories();
            GUI.enabled = true;

            if (survey != null)
                GUILayout.Label(survey.Status, _label);
            if (Time.unscaledTime < _noticeUntil)
                GUILayout.Label(_notice, _warn);
            GUILayout.Label(allowThirdPersonView || _mode == Mode.AiLod
                ? "좌클릭 사건 배치 · 우클릭 플레이어 이동 · WASD 이동 · 1 거리 영역 · H 패널 숨김"
                : "좌클릭 사건 배치 · F1~F3 고정 레벨 선택 · WASD/방향키 카메라 이동 · H 패널 숨김", _small);
            GUILayout.Label("카메라: 휠·-/= 확대/축소 · 가운데 드래그 이동 · Z 전체 보기" +
                            (allowThirdPersonView || _mode == Mode.AiLod ? " · V 플레이어 따라가기" : ""), _small);
        }

        private void DrawDialogueEvaluation()
        {
            if (_dialogueTargets == null || _dialogueTargets.Length == 0)
                return;

            _showDialogueEvaluation = GUILayout.Toggle(_showDialogueEvaluation, " 3인칭 대화 맥락 테스트", _toggle);
            if (!_showDialogueEvaluation)
                return;

            NPCInteraction target = _dialogueTargets[_dialogueTargetIndex];
            DemoSessionLog.FillIdentity(target, out string id, out string name);
            if (_dialogueEvaluation != null)
            {
                GUILayout.Label($"대상: {name} ({id})", _small);
                GUILayout.Label(_lastRecord.Handle.IsSettled
                    ? "F4로 3인칭 전환 → 대상 NPC에게 E로 대화 → 아래 질문 입력"
                    : "사건이 끝난 뒤 대상 NPC와 대화하세요.", _small);
                GUILayout.Label(System.IO.Path.GetFileName(_dialogueEvaluation.Path), _small);
            }
            else
            {
                if (GUILayout.Button($"대상: {name} ({id}) ↻", _button))
                    _dialogueTargetIndex = (_dialogueTargetIndex + 1) % _dialogueTargets.Length;
                _withDialogueContext = GUILayout.Toggle(_withDialogueContext, " 앞선 문답 있음", _toggle);
                GUILayout.Label("새 Play 세션마다 한 조건을 실행하세요. 위에서 사건을 선택하세요.", _small);
                if (GUILayout.Button("선택한 사건으로 테스트 준비", _button))
                    StartDialogueEvaluation();
            }

            if (_events.Count == 0)
                return;
            string eventAsset = _dialogueEvaluation != null ? _lastRecord.Handle.Definition.name : _events[_selectedEvent].name;
            var questions = eventAsset switch
            {
                "Event_BallDrop" => ("방금 무슨 소리 들었어?", "아까 말한 소리는 어디서 났어?"),
                "Event_Firecracker" => ("방금 무슨 소리 들었어?", "아까 말한 소리는 가까이서 났어?"),
                "Event_Noise" => ("방금 어떤 소리가 났어?", "아까 말한 소리는 길게 났어, 짧게 났어?"),
                "Event_TownBroadcast" => ("방송에서 무슨 얘기를 했어?", "아까 말한 곳이 몇 시에 닫는다고 했어?"),
                "Event_BridgeReopen" => ("다리에서 무슨 일이 있었어?", "아까 말한 곳은 지금 건널 수 있어?"),
                "Event_SignalFailure" => ("교차로에서 뭘 봤어?", "아까 말한 게 지금도 꺼져 있어?"),
                _ => ("방금 무슨 일이 있었어?", "그 일에 대해 더 알려줘.")
            };
            if (_withDialogueContext)
                GUILayout.Label("첫 질문: " + questions.Item1, _small);
            GUILayout.Label((_withDialogueContext ? "후속 질문: " : "첫 질문: ") + questions.Item2, _small);
        }

        private void StartDialogueEvaluation()
        {
            if (_lastRecord != null || _events.Count == 0 || (survey != null && survey.IsRunning))
            {
                ShowNotice("대화 테스트는 사건을 실행하지 않은 새 Play 세션에서 시작하세요.");
                return;
            }

            NPCInteraction target = _dialogueTargets[_dialogueTargetIndex];
            Vector3 targetAtEvent = target.transform.position;
            Vector3 point = _dialogueStartPositions[_dialogueTargetIndex];
            string eventAsset = _events[_selectedEvent].name;
            if (eventAsset == "Event_BallDrop" || eventAsset == "Event_Firecracker" || eventAsset == "Event_Noise")
                point += Vector3.right * 2f;
            if (Physics.Raycast(point + Vector3.up * 2f, Vector3.down, out RaycastHit ground,
                    8f, clickMask, QueryTriggerInteraction.Ignore))
                point = ground.point;

            ClearAllMemories();
            SelectEvent(_selectedEvent);
            bool ask = autoAsk;
            autoAsk = false;
            bool triggered = TriggerSelectedEvent(point);
            autoAsk = ask;
            if (!triggered)
                return;

            try
            {
                _dialogueEvaluation = new DialogueContextEvaluation(target,
                    _withDialogueContext ? "with_context" : "without_context",
                    _lastRecord.Handle.Definition.DisplayName, ModeLabel, _lastRecord.Handle.Point, targetAtEvent);
            }
            catch (System.IO.IOException error)
            {
                ShowNotice("대화 CSV를 열 수 없습니다. " + error.Message);
            }
            catch (System.UnauthorizedAccessException error)
            {
                ShowNotice("대화 CSV를 열 수 없습니다. " + error.Message);
            }
        }

        private void DrawProgress(float screenWidth, bool tabbed)
        {
            if (survey == null || !survey.IsRunning)
                return;
            float width = tabbed ? Mathf.Min(260f, screenWidth - 416f) : 260f;
            if (width < 120f)
                return;
            var rect = new Rect(tabbed ? screenWidth - width - 12f : (screenWidth - width) * 0.5f, 8f, width, 24f);
            AddUiRect(rect);
            GUI.Box(rect, GUIContent.none, _box);
            if (survey.Total > 0)
            {
                var fill = new Rect(rect.x + 2f, rect.yMax - 4f, (rect.width - 4f) * survey.Progress / survey.Total, 2f);
                GUI.DrawTexture(fill, Texture2D.whiteTexture);
            }
            GUI.Label(new Rect(rect.x + 8f, rect.y + 3f, rect.width - 16f, 18f), survey.Status, _label);
        }

        private void DrawResultPopup(float screenWidth, float screenHeight, bool tabbed)
        {
            if (survey == null)
                return;
            float sideWidth = Mathf.Min(300f, screenWidth * 0.42f) + 24f;
            float centerWidth = tabbed ? 0f : screenWidth - sideWidth - Mathf.Min(312f, screenWidth * 0.43f) - 24f;
            float width = Mathf.Min(560f, centerWidth >= 360f ? centerWidth : screenWidth - 24f);
            float height = Mathf.Min(360f, screenHeight - 60f);
            float x = tabbed ? (screenWidth - width) * 0.5f
                : centerWidth >= 360f ? sideWidth + (centerWidth - width) * 0.5f : 12f;
            var rect = new Rect(x, (screenHeight - height) * 0.5f, width, height);
            AddUiRect(rect);

            GUILayout.BeginArea(rect, _box);
            SurveyRow first = survey.LatestRows.FirstOrDefault();
            GUILayout.BeginHorizontal();
            string heading = first == null ? "질문 결과 없음"
                : first.HasEvent ? $"이벤트 #{first.EventSequence} {first.EventName} · {first.Mode}"
                : $"이벤트 없이 질문 · {first.Mode}";
            GUILayout.Label(heading, _title);
            if (GUILayout.Button("닫기 (R)", _button, GUILayout.Width(64f)))
                _showResults = false;
            GUILayout.EndHorizontal();

            if (first != null)
            {
                DemoEventRecord record = first.HasEvent && _lastRecord != null && _lastRecord.Sequence == first.EventSequence
                    ? _lastRecord : null;
                if (record != null && record.Evaluated)
                {
                    string summary = $"인지해야 함 {record.ExpectedCount}명 · 실제 인지 {record.PerceivedCount}명";
                    GUILayout.Label(record.MismatchCount == 0 ? summary + " · 판정 모두 일치" : summary + $" · ⚠ 불일치 {record.MismatchCount}명",
                        record.MismatchCount == 0 ? _small : _warn);
                }
                GUILayout.Label($"Q. {first.Question}", _small);
            }

            _resultScroll = GUILayout.BeginScrollView(_resultScroll);
            foreach (SurveyRow row in survey.LatestRows)
            {
                GUILayout.Space(4f);
                string level = row.LevelAtEvent == row.LevelAtQuestion || string.IsNullOrEmpty(row.LevelAtEvent)
                    ? row.LevelAtQuestion : $"{row.LevelAtEvent}→{row.LevelAtQuestion}";
                string distance = row.Distance >= 0f ? $" · {row.Distance:0.0}m" : "";
                string perception = row.HasPerception
                    ? $" · 인지 {(row.Perceived ? "O" : "X")}" + (row.Expected == row.Perceived ? "" : " ⚠")
                    : "";
                GUILayout.Label($"<b>{row.NpcName}</b>  {level}{distance}{perception} · 새 기억 {row.NewMemoryCount} · {row.LatencySeconds:0.0}s" +
                                (row.Status == "ok" ? "" : $" · {row.Status}"), _resultRowLabel);
                GUILayout.Label(string.IsNullOrEmpty(row.Answer) ? "(답변 없음)" : row.Answer, _answer);
                if (row.HasEvent)
                {
                    string evidence = "근거: " + (row.HasEvidence
                        ? string.Join(" · ", new[]
                        {
                            row.EvidenceMemoryCount > 0 ? $"기억 {row.EvidenceMemoryCount}" : null,
                            row.EvidenceSoundCount > 0 ? $"소리 '{row.EvidenceSounds}'" : null
                        }.Where(part => part != null))
                        : "없음 (기억·주변 소리 모두 비어 있음)");
                    if (row.PriorEvidenceCount > 0)
                        evidence += $" / 이전 사건: {row.PriorEvidence}";
                    if (!string.IsNullOrEmpty(row.Suspicion))
                        evidence += $"  ⚠ {row.Suspicion}";
                    GUILayout.Label(evidence, string.IsNullOrEmpty(row.Suspicion) ? _small : _warn);
                }
            }
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        private void DrawWorldLabels()
        {
            Camera camera = ViewCamera();
            if (camera == null)
                return;

            foreach (NPCLevelController npc in FindObjectsByType<NPCLevelController>(FindObjectsSortMode.None))
            {
                if (npc == null || !npc.isActiveAndEnabled)
                    continue;
                if (!TryWorldToGui(camera, npc.transform.position + Vector3.up * 2.2f, out Vector2 point))
                    continue;
                DemoSessionLog.FillIdentity(npc, out string id, out string name);
                string mark = "";
                NpcEventRecord perception = _lastRecord != null && _lastRecord.Evaluated
                    ? _lastRecord.Npcs.FirstOrDefault(entry => entry.NpcName == name) : null;
                if (perception != null && perception.HasPerception)
                    mark = (perception.Perceived ? " ●" : " ○") + (perception.Match ? "" : "!");
                _npcLabel.normal.textColor = LevelColor(npc.CurrentLevel);
                GUI.Label(new Rect(point.x - 70f, point.y - 18f, 140f, 18f), $"{name} L{LevelNumber(npc.CurrentLevel)}{mark}", _npcLabel);
                string aiStatus = _diagnosticsPanel?.NpcStatus(id);
                if (aiStatus != null)
                {
                    _npcLabel.normal.textColor = DemoGui.PrimaryText;
                    float textWidth = Mathf.Min(245f, _npcLabel.CalcSize(new GUIContent(aiStatus)).x + 10f);
                    var badge = new Rect(point.x - textWidth * 0.5f, point.y + 1f, textWidth, 18f);
                    if (Event.current.type == EventType.Repaint)
                        DemoGui.Fill(badge, new Color(0.04f, 0.045f, 0.052f, 0.90f));
                    GUI.Label(badge, aiStatus, _npcLabel);
                }
            }

            DemoEventHandle handle = _lastRecord?.Handle;
            if (handle?.Definition != null &&
                handle.Definition.TryGetPerceptionArea(handle, out Vector3 center, out float radius) && radius > 0f &&
                TryWorldToGui(camera, center + Vector3.forward * radius, out Vector2 edge))
            {
                _npcLabel.normal.textColor = ringColor;
                GUI.Label(new Rect(edge.x - 70f, edge.y - 18f, 140f, 18f), $"인지 범위 {radius:0.#}m", _npcLabel);
            }
        }

        // OnGUI는 한 프레임에 여러 번 불린다. 레이아웃이 확정된 Repaint 때의 영역만 클릭 차단에 쓴다.
        private void AddUiRect(Rect rect)
        {
            if (Event.current.type == EventType.Repaint)
                _uiRects.Add(rect);
        }

        private bool TryWorldToGui(Camera camera, Vector3 world, out Vector2 point)
        {
            Vector3 screen = camera.WorldToScreenPoint(world);
            point = new Vector2(screen.x, Screen.height - screen.y) / _guiScale;
            return screen.z > 0f;
        }

        private static int LevelNumber(NPCLevel level) => level switch
        {
            NPCLevel.Level1 => 1,
            NPCLevel.Level2 => 2,
            NPCLevel.Level3 => 3,
            _ => 0
        };

        private static Color LevelColor(NPCLevel level) => level switch
        {
            NPCLevel.Level1 => new Color(1f, 0.45f, 0.45f),
            NPCLevel.Level2 => new Color(1f, 0.9f, 0.35f),
            NPCLevel.Level3 => new Color(0.45f, 1f, 0.5f),
            _ => Color.white
        };
    }
}
