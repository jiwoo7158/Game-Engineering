using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.AI;

[DisallowMultipleComponent]
public sealed class NPCLevel3Behaviour : MonoBehaviour, INPCLevelBehaviour
{
    [Header("AI Action")]
    [SerializeField, Min(1f)]
    private float decisionIntervalSeconds = LocalQwen.ActionDecisionIntervalSeconds;

    [SerializeField, Min(0.5f)] private float walkAwayDistance = 5f;
    [SerializeField, Min(0.1f)] private float arrivalThreshold = 0.3f;
    [SerializeField, Min(0.1f)] private float autonomousTalkDuration = 3f;
    [SerializeField, Min(0.1f)] private float thoughtDisplayDuration = 5f;
    [SerializeField, Min(0f)] private float dialogueEmotionIncrease = 30f;

    private NavMeshPingPongPatrol _patrol;
    private NavMeshAgent _agent;
    private Animator _animator;
    private NPCEmotionUI _emotionUI;
    private NPCInteraction _interaction;
    private NPCMemoryStore _memoryStore;
    private NPCEmotionState _emotionState;

    private sealed class ActionRequest
    {
        public ActionRequest(string description, NPCAIActionType[] allowedActions, Vector3? position = null,
            PlayerGreetingCoordinator greeting = null, Transform player = null, long eventId = 0,
            string memoryQuery = "", bool urgent = false, float standOff = 0f, int waypointArrival = 0)
        {
            Description = description;
            AllowedActions = allowedActions;
            Position = position;
            Greeting = greeting;
            Player = player;
            EventId = eventId;
            MemoryQuery = memoryQuery;
            Urgent = urgent;
            StandOff = standOff;
            WaypointArrival = waypointArrival;
            CreatedAt = Time.time;
        }

        public string Description { get; }
        public NPCAIActionType[] AllowedActions { get; }
        public Vector3? Position { get; }
        public PlayerGreetingCoordinator Greeting { get; }
        public Transform Player { get; }
        public long EventId { get; }
        public string MemoryQuery { get; }
        public bool Urgent { get; }
        public float StandOff { get; }
        public int WaypointArrival { get; }
        public float CreatedAt { get; }
        public QwenRequestContext Diagnostics { get; set; }
    }

    private const float ShortPauseSeconds = 2.5f;
    private const float MoveTimeoutSeconds = 8f;
    private const float GreetingStopDistance = 2.5f;
    private const float EventDecisionLifetime = 20f;
    private const float WaypointDecisionWait = 2f;
    private static readonly NPCAIActionType[] InspectEventActions =
    {
        NPCAIActionType.Patrol, NPCAIActionType.ObserveEvent, NPCAIActionType.InspectEventFromNearby
    };
    private static readonly NPCAIActionType[] AvoidEventActions =
    {
        NPCAIActionType.RetreatAndObserve, NPCAIActionType.ObserveEvent
    };
    private static readonly NPCAIActionType[] CheckSoundActions =
    {
        NPCAIActionType.Patrol, NPCAIActionType.ObserveEvent
    };
    private static readonly NPCAIActionType[] HornActions =
    {
        NPCAIActionType.Patrol, NPCAIActionType.ObserveEvent, NPCAIActionType.RetreatAndObserve
    };
    private static readonly NPCAIActionType[] StartledActions =
    {
        NPCAIActionType.ObserveEvent, NPCAIActionType.RetreatAndObserve, NPCAIActionType.Patrol
    };
    private static readonly NPCAIActionType[] BroadcastActions =
    {
        NPCAIActionType.Patrol, NPCAIActionType.ListenToBroadcast
    };
    private static readonly NPCAIActionType[] WaypointActions =
    {
        NPCAIActionType.Patrol, NPCAIActionType.Idle, NPCAIActionType.LookAround
    };
    private static readonly NPCAIActionType[] PatrolInterestActions =
    {
        NPCAIActionType.Patrol, NPCAIActionType.ObserveEvent, NPCAIActionType.Explore
    };
    private static readonly NPCAIActionType[] CloseEncounterActions =
    {
        NPCAIActionType.Patrol, NPCAIActionType.GreetPlayerInPlace
    };
    private static readonly NPCAIActionType[] DistantEncounterActions =
    {
        NPCAIActionType.Patrol, NPCAIActionType.ApproachPlayerAndTalk
    };
    private readonly Queue<long> _recentEventIds = new();
    private ActionRequest _pendingRequest;
    private ActionRequest _decisionRequest;
    private ActionRequest _activeEncounter;
    private ActionRequest _activeRequest;
    private ActionRequest _deferredEvent;
    private bool _discardDecisionResult;
    private bool _greetingShown;

    private Task<NPCAIActionDecision> _decisionTask;
    private NPCAIActionDecision _currentDecision;
    private bool _expressionPending;
    private NPCAIActionType _activeAction;
    private NPCAIActionType _previousGoal;
    private int _lastWaypointArrival;
    private float _decisionTimer;
    private float _actionTimer;
    private float _talkTimer;
    private NPCEmotion _currentEmotion;
    private bool _levelActive;
    private bool _ownsMovement;
    private bool _savedHasPath;
    private bool _savedWasStopped;
    private Vector3 _savedDestination;
    private Vector3 _movementDestination;
    private Vector3 _observedEventPosition;
    private Vector3 _lookAroundForward;

    private static readonly int SpeedHash = Animator.StringToHash("Speed");
    private static readonly int EmotionHash = Animator.StringToHash("Emotion");
    private static readonly int TalkingHash = Animator.StringToHash("Talking");

    public NPCAIActionDecision CurrentDecision => _currentDecision;
    public bool IsDecisionPending => _decisionTask != null && !_decisionTask.IsCompleted;

    private void Awake()
    {
        _patrol = GetComponent<NavMeshPingPongPatrol>();
        _agent = GetComponent<NavMeshAgent>();
        _animator = GetComponentInChildren<Animator>();
        _emotionUI = GetComponent<NPCEmotionUI>();
        _interaction = GetComponent<NPCInteraction>();
        _memoryStore = GetComponent<NPCMemoryStore>();
        _emotionState = GetComponent<NPCEmotionState>();

        if (_emotionState == null)
        {
            _emotionState = gameObject.AddComponent<NPCEmotionState>();
        }
    }

    public void Enter()
    {
        _levelActive = true;
        _currentEmotion = _emotionState != null
            ? _emotionState.CurrentEmotion
            : NPCEmotion.Default;
        _activeAction = NPCAIActionType.Patrol;
        _previousGoal = NPCAIActionType.Patrol;
        _talkTimer = 0f;
        _decisionTimer = 0f;
        SetAnimationState(_currentEmotion, false);
    }

    public void Exit()
    {
        _levelActive = false;
        _pendingRequest = null;
        _activeEncounter = null;
        _activeRequest = null;
        _deferredEvent = null;
        _greetingShown = false;
        _discardDecisionResult = _decisionTask != null;
        _expressionPending = false;
        _talkTimer = 0f;
        _activeAction = NPCAIActionType.Patrol;
        _emotionState?.ResumeDecay();
        ReleaseMovementControl();
        SetAnimationState(NPCEmotion.Default, false);
        _emotionUI?.HideEmotion();
    }

    public void Tick()
    {
        if (!_levelActive)
        {
            return;
        }

        bool isPlayerConversation = _interaction != null && _interaction.IsTalking;
        if (isPlayerConversation)
        {
            _pendingRequest = null;
            _activeEncounter = null;
            _activeRequest = null;
            _deferredEvent = null;
            _expressionPending = false;
            _greetingShown = false;
            _activeAction = NPCAIActionType.Patrol;
            if (_decisionTask != null)
            {
                _discardDecisionResult = true;
                CompleteDecisionIfReady();
            }
            _emotionState?.PauseDecay();
            ReleaseMovementControl();
            UpdateTalkTimer();
            return;
        }

        _emotionState?.ResumeDecay();
        CompleteDecisionIfReady();
        if (!_levelActive)
            return;
        UpdateCurrentAction();
        if (!_levelActive)
            return;
        UpdateMovementAnimation();

        _decisionTimer -= Time.deltaTime;
        if (_decisionTask != null || _activeEncounter != null)
            return;

        if (_pendingRequest == null && _deferredEvent != null && _activeAction == NPCAIActionType.Patrol)
        {
            _pendingRequest = _deferredEvent;
            _deferredEvent = null;
        }

        ActionRequest request = _pendingRequest;
        _pendingRequest = null;
        if (request != null && !IsRequestCurrent(request))
            request = null;
        if (request == null)
        {
            if (_activeAction != NPCAIActionType.Patrol)
                return;
            bool justArrived = _patrol != null && _patrol.IsWaitingAtWaypoint &&
                _patrol.WaypointArrivalCount != _lastWaypointArrival;
            if (!justArrived && _decisionTimer > 0f)
                return;
            request = BuildPatrolRequest(justArrived);
        }

        _decisionRequest = request;
        _discardDecisionResult = false;
        _decisionTimer = Mathf.Max(1f, decisionIntervalSeconds);
        _decisionTask = RequestDecisionAsync(request);
    }

    internal void RequestEventDecision(long eventId, NPCEventKind kind, string situation, Vector3? position,
        float distance, float intensity = 0f, float threat = 0f, float emotionChange = 0f, bool repeated = false)
    {
        if (!_levelActive || (_interaction != null && _interaction.IsTalking) ||
            eventId == 0 || _recentEventIds.Contains(eventId))
            return;

        RememberEvent(eventId);

        bool urgent = kind switch
        {
            NPCEventKind.Firecracker => distance <= 6f ||
                (distance <= 10f && intensity >= 0.65f && (threat >= 0.6f || emotionChange >= 30f)),
            NPCEventKind.SignalFailure => distance < 4f,
            _ => false
        };
        string observedDistance = distance >= 0f ? $"{distance:0.0}m" : "마을 전체 안내";
        string signal = kind switch
        {
            NPCEventKind.BallImpact => $"충돌 강도 {intensity:0.00}/1",
            NPCEventKind.Horn or NPCEventKind.Firecracker => $"인지 강도 {intensity:0.00}/1, 위협도 {threat:0.00}/1",
            _ => ""
        };
        string emotion = kind switch
        {
            NPCEventKind.TownBroadcast => "변화 없음",
            NPCEventKind.BridgeReopen => $"기쁨 +{emotionChange:0.0}",
            NPCEventKind.Horn when repeated => $"화남 +{emotionChange:0.0}",
            _ => $"공포 +{emotionChange:0.0}"
        };
        string context = $"{situation}\n인지 거리: {observedDistance}. 이번 사건으로 인한 감정 변화: {emotion}.";
        if (signal.Length > 0)
            context += $" {signal}.";
        if (kind == NPCEventKind.Horn)
            context += repeated ? " 최근 경적이 반복됐다." : " 최근에 반복해서 들은 경적은 아니다.";

        bool startled = kind == NPCEventKind.Firecracker && emotionChange >= 20f;

        string query = kind switch
        {
            NPCEventKind.BallImpact => "공 충돌",
            NPCEventKind.Firecracker => "폭죽",
            NPCEventKind.Horn => "경적",
            NPCEventKind.TownBroadcast => "안내 방송",
            NPCEventKind.BridgeReopen => "다리",
            _ => "신호등"
        };
        float standOff = kind == NPCEventKind.SignalFailure ? 5f : 2.5f;
        NPCAIActionType[] actions = GetEventActions(kind, position.HasValue, urgent, startled || repeated);
        if (position is Vector3 source)
        {
            if (Array.IndexOf(actions, NPCAIActionType.RetreatAndObserve) >= 0 &&
                !TryGetAwayPosition(source, out _))
            {
                actions = Array.FindAll(actions, action => action != NPCAIActionType.RetreatAndObserve);
                context += " 물러날 수 있는 가까운 이동 경로가 없다.";
            }
            if (Array.IndexOf(actions, NPCAIActionType.InspectEventFromNearby) >= 0 &&
                !TryGetObservationPosition(source, standOff, out _))
            {
                actions = Array.FindAll(actions, action => action != NPCAIActionType.InspectEventFromNearby);
            }
        }
        var request = new ActionRequest(context, actions, position,
            eventId: eventId, memoryQuery: query, urgent: urgent, standOff: standOff);
        PlayerGreetingCoordinator greeting =
            _activeEncounter?.Greeting ?? _pendingRequest?.Greeting ?? _decisionRequest?.Greeting;
        if (!urgent && (greeting != null || _pendingRequest?.Urgent == true ||
            (!_discardDecisionResult && _decisionRequest?.Urgent == true) || _activeRequest?.Urgent == true))
        {
            _deferredEvent = request;
            return;
        }

        greeting?.EndEncounter(this);
        if (_levelActive)
            QueueDecision(request);
    }

    private static NPCAIActionType[] GetEventActions(
        NPCEventKind kind, bool hasPosition, bool urgent, bool startled)
    {
        if (kind == NPCEventKind.TownBroadcast)
            return BroadcastActions;
        if (!hasPosition)
            return NPCAIActionDecision.DefaultActions;

        if (urgent)
            return AvoidEventActions;

        return kind switch
        {
            NPCEventKind.Horn => startled ? StartledActions : HornActions,
            NPCEventKind.Firecracker => startled ? StartledActions : CheckSoundActions,
            _ => InspectEventActions
        };
    }

    internal bool RequestPlayerEncounter(PlayerGreetingCoordinator greeting, Transform player, bool returning)
    {
        if (!_levelActive || greeting == null || player == null || _activeEncounter != null ||
            _activeRequest?.Urgent == true ||
            _pendingRequest != null || (_decisionRequest != null && !_discardDecisionResult) ||
            (_interaction != null && _interaction.IsTalking))
            return false;

        float distance = Vector3.Distance(transform.position, player.position);
        string visit = returning ? "다시 만난" : "처음 만난";
        bool withinGreetingDistance = distance <= GreetingStopDistance;
        if (!withinGreetingDistance && !TryGetGreetingDestination(player.position, out _))
            return false;

        QueueDecision(new ActionRequest(
            $"{visit} 플레이어와 시야가 트인 곳에서 마주쳤다. 현재 거리는 {distance:0.0}m다. " +
            (withinGreetingDistance ? "현재 위치에서 인사할 수 있다." : "인사할 수 있는 거리까지 이동할 경로가 있다."),
            withinGreetingDistance ? CloseEncounterActions : DistantEncounterActions,
            greeting: greeting, player: player, memoryQuery: returning ? "플레이어" : ""));
        return true;
    }

    internal void CancelPlayerEncounter(PlayerGreetingCoordinator greeting)
    {
        if (_pendingRequest?.Greeting == greeting)
            _pendingRequest = null;
        if (_decisionRequest?.Greeting == greeting)
            _discardDecisionResult = true;
        if (_activeEncounter?.Greeting != greeting)
            return;

        _activeEncounter = null;
        _greetingShown = false;
        if (_levelActive && (_interaction == null || !_interaction.IsTalking))
            ResumePatrol();
    }

    private void QueueDecision(ActionRequest request)
    {
        _pendingRequest = request;
        _discardDecisionResult = _decisionTask != null;
    }

    private void RememberEvent(long eventId)
    {
        _recentEventIds.Enqueue(eventId);
        if (_recentEventIds.Count > 16)
            _recentEventIds.Dequeue();
    }

    private ActionRequest BuildPatrolRequest(bool justArrived)
    {
        if (justArrived)
        {
            _lastWaypointArrival = _patrol.WaypointArrivalCount;
            _patrol.SetWaypointWait(WaypointDecisionWait);
            return new ActionRequest("순찰 지점에 막 도착했다. 다음 지점으로 이동할지 잠깐 머물지 정한다.",
                WaypointActions, memoryQuery: "최근 무슨 일이 있었어", waypointArrival: _lastWaypointArrival);
        }

        NPCMemoryEntry interest = null;
        if (_memoryStore != null)
        {
            DateTime cutoff = DateTime.UtcNow.AddSeconds(-60);
            foreach (NPCMemoryEntry memory in _memoryStore.Memories)
            {
                if (memory != null && memory.EventId != 0 && !_recentEventIds.Contains(memory.EventId) &&
                    memory.HasPosition && memory.CreatedUtc >= cutoff &&
                    (memory.Position - transform.position).sqrMagnitude <= 64f &&
                    (interest == null || memory.CreatedUtc > interest.CreatedUtc))
                    interest = memory;
            }
        }

        if (interest != null)
        {
            RememberEvent(interest.EventId);
            float distance = Vector3.Distance(transform.position, interest.Position);
            return new ActionRequest($"순찰 경로 근처 {distance:0.0}m에 최근 인지한 위치가 있다. 기억: {interest.Content}",
                TryGetObservationPosition(interest.Position, 5f, out _) ? PatrolInterestActions : CheckSoundActions,
                interest.Position, eventId: interest.EventId, standOff: 5f);
        }

        return new ActionRequest("순찰 중이다. 주변에서 새로 확인할 사건이나 대상은 없다.",
            NPCAIActionDecision.DefaultActions, memoryQuery: "최근 무슨 일이 있었어");
    }

    private bool IsRequestCurrent(ActionRequest request)
    {
        if (request.WaypointArrival != 0)
            return _patrol != null && _patrol.IsWaitingAtWaypoint &&
                _patrol.WaypointArrivalCount == request.WaypointArrival;

        return request.EventId == 0 || Time.time - request.CreatedAt <= EventDecisionLifetime;
    }

    public void PlayReply(NPCEmotion emotion, float duration)
    {
        _currentEmotion = emotion;
        _talkTimer = Mathf.Max(0.1f, duration);

        if (emotion != NPCEmotion.Default)
        {
            _emotionState?.AddEmotion(emotion, dialogueEmotionIncrease);
        }

        SetAnimationState(_currentEmotion, true);
        _emotionUI?.ShowEmotion(GetEmotionLabel(_currentEmotion), _talkTimer);
    }

    private async Task<NPCAIActionDecision> RequestDecisionAsync(ActionRequest request)
    {
        var memories = new List<NPCMemoryEntry>(3);
        if (_memoryStore != null && request.Greeting != null && request.MemoryQuery.Length > 0)
        {
            var history = _memoryStore.Memories;
            for (int index = history.Count - 1; index >= 0 && memories.Count < 2; index--)
            {
                NPCMemoryEntry memory = history[index];
                if (memory != null && memory.RelatedEntityId == "player" &&
                    (memory.Type == NPCMemoryType.Dialogue || memory.Type == NPCMemoryType.PlayerAction))
                    memories.Add(memory);
            }
        }
        else if (_memoryStore != null && request.MemoryQuery.Length > 0)
        {
            foreach (NPCMemoryEntry memory in _memoryStore.Retrieve(request.MemoryQuery, 4))
            {
                if (request.EventId != 0 && memory.EventId == request.EventId)
                    continue;
                memories.Add(memory);
                if (memories.Count == 3)
                    break;
            }
        }
        NPCEmotionValues emotions = _emotionState != null
            ? _emotionState.Values
            : new NPCEmotionValues();

        string characterPrompt = _interaction != null
            ? _interaction.CharacterPrompt
            : string.Empty;

        string action = NPCAIActionDecision.GetActionLabel(_activeAction);
        string previous = NPCAIActionDecision.GetActionLabel(_previousGoal);
        Transform waypoint = _patrol != null ? _patrol.PatrolTarget : null;
        string route = waypoint == null ? "" :
            $" 순찰 목적지는 {waypoint.name}, 현재 거리 {Vector3.Distance(transform.position, waypoint.position):0.0}m.";
        string situation = $"{request.Description}\n현재 행동: {action}. 직전 목적: {previous}.{route}";
        string work = request.Greeting != null ? "플레이어에게 인사할지 결정" :
            request.WaypointArrival != 0 ? "순찰 지점에서 다음 행동 결정" :
            request.EventId == 0 ? "순찰 행동 결정" :
            request.MemoryQuery.Length == 0 ? "순찰 중 관심 지점 확인 여부 결정" : request.MemoryQuery + " 반응 결정";
        request.Diagnostics = QwenRequestContext.ForNpc(this, work);
        await LocalQwen.InitializeForRequestAsync(request.Diagnostics);
        return await LocalQwen.DecideActionAsync(
            memories,
            emotions,
            characterPrompt,
            situation,
            request.AllowedActions,
            request.Diagnostics);
    }

    private void CompleteDecisionIfReady()
    {
        if (_decisionTask == null || !_decisionTask.IsCompleted)
        {
            return;
        }

        Task<NPCAIActionDecision> completedTask = _decisionTask;
        _decisionTask = null;
        ActionRequest request = _decisionRequest;
        _decisionRequest = null;
        bool discard = _discardDecisionResult;
        _discardDecisionResult = false;

        if (completedTask.IsFaulted)
        {
            Exception error = completedTask.Exception?.GetBaseException();
            Debug.LogException(
                error ?? new Exception("Level 3 AI action decision failed."),
                this);
        }

        if (discard || !IsRequestCurrent(request))
        {
            QwenDiagnostics.ReportOutcome(request.Diagnostics?.RequestId ?? 0, "상황이 바뀌어 결과를 적용하지 않음");
            return;
        }

        NPCAIActionDecision decision = completedTask.Status == TaskStatus.RanToCompletion
            ? completedTask.Result : null;
        if (decision == null)
        {
            if (!request.Urgent)
            {
                request.Greeting?.EndEncounter(this);
                return;
            }

            decision = new NPCAIActionDecision(_emotionState != null ? _emotionState.CurrentEmotion : NPCEmotion.Default,
                request.AllowedActions[0], "사건에서 안전한 위치를 먼저 확보한다.");
        }

        NPCAIActionType[] allowedActions = request.AllowedActions;
        NPCAIActionType selectedAction = Array.IndexOf(allowedActions, decision.Action) >= 0
            ? decision.Action
            : allowedActions[0];
        _currentDecision = selectedAction == decision.Action
            ? decision
            : new NPCAIActionDecision(decision.Emotion, selectedAction, "현재 상황에서 가능한 행동을 선택했다.");
        _previousGoal = selectedAction;
        ApplyDecision(request);
        string outcome = NPCAIActionDecision.GetActionLabel(selectedAction);
        if (_activeAction != selectedAction)
            outcome += $" → {NPCAIActionDecision.GetActionLabel(_activeAction)}";
        QwenDiagnostics.ReportOutcome(request.Diagnostics?.RequestId ?? 0, outcome);
        Debug.Log($"{name}: Level 3 AI action - {decision}; ValidatedAction={selectedAction}; AppliedAction={_activeAction}", this);
    }

    private void PresentExpression()
    {
        if (!_expressionPending)
            return;

        _expressionPending = false;
        if (_currentDecision.Expression == NPCAIExpression.Speech)
        {
            if (_activeAction == NPCAIActionType.Patrol)
                BeginStationaryAction(NPCAIActionType.TalkInPlace, autonomousTalkDuration);
            _talkTimer = Mathf.Max(0.1f, autonomousTalkDuration);
            _actionTimer = Mathf.Max(_actionTimer, _talkTimer);
            SetAnimationState(_currentEmotion, true);
            _emotionUI?.ShowEmotion($"“{_currentDecision.Line}”", _talkTimer);
            return;
        }

        _emotionUI?.ShowEmotion($"생각 · {_currentDecision.Line}", thoughtDisplayDuration);
    }

    private void ApplyDecision(ActionRequest request)
    {
        NPCAIActionType action = _currentDecision.Action;
        _currentEmotion = _currentDecision.Emotion;
        _talkTimer = 0f;
        _expressionPending = _currentDecision.Expression != NPCAIExpression.None;
        _emotionUI?.HideEmotion();

        if (request.Greeting != null)
        {
            ApplyEncounterDecision(action, request);
            return;
        }

        _activeRequest = request;
        if (request.WaypointArrival != 0)
            _patrol.SetWaypointWait(0f);
        if (request.Position is Vector3 observedPosition)
            _observedEventPosition = observedPosition;

        switch (action)
        {
            case NPCAIActionType.InspectEventFromNearby:
            case NPCAIActionType.Explore:
            case NPCAIActionType.RetreatAndObserve:
            case NPCAIActionType.WalkAwayFromEvent:
                if (TryBeginObservationMove(action, request))
                    return;
                _expressionPending = false;
                BeginObservation();
                return;

            case NPCAIActionType.ObserveEvent:
                BeginObservation();
                return;

            case NPCAIActionType.LookAround:
                _lookAroundForward = transform.forward;
                BeginStationaryAction(action, ShortPauseSeconds);
                break;

            case NPCAIActionType.Idle:
            case NPCAIActionType.ListenToBroadcast:
                BeginStationaryAction(action, ShortPauseSeconds);
                break;

            default:
                ResumePatrol(keepExpression: true);
                break;
        }
        PresentExpression();
    }

    private void ApplyEncounterDecision(NPCAIActionType action, ActionRequest request)
    {
        if ((action is NPCAIActionType.GreetPlayerInPlace or NPCAIActionType.ApproachPlayerAndTalk) &&
            request.Greeting.CanContinueEncounter(this) && request.Player != null)
        {
            _activeEncounter = request;
            if (IsNearEncounterPlayer())
            {
                AcquireMovementControl();
                _activeAction = NPCAIActionType.GreetPlayerInPlace;
                PresentEncounterGreeting();
                return;
            }
            if (action == NPCAIActionType.ApproachPlayerAndTalk &&
                TryGetGreetingDestination(request.Player.position, out Vector3 destination) && BeginMove(action, destination))
                return;
            _activeEncounter = null;
        }

        ResumePatrol();
        request.Greeting.EndEncounter(this);
    }

    private void UpdateCurrentAction()
    {
        if (_activeAction == NPCAIActionType.Patrol)
            return;

        if (_activeEncounter != null)
        {
            UpdatePlayerEncounter();
            return;
        }

        _actionTimer -= Time.deltaTime;
        if (_talkTimer > 0f)
            UpdateTalkTimer();
        if (_activeAction == NPCAIActionType.ObserveEvent)
            FacePosition(_observedEventPosition);
        else if (_activeAction == NPCAIActionType.LookAround)
        {
            float angle = _actionTimer > ShortPauseSeconds * 0.5f ? -50f : 50f;
            FacePosition(transform.position + Quaternion.Euler(0f, angle, 0f) * _lookAroundForward);
        }

        bool moving = _activeAction == NPCAIActionType.Explore ||
                      _activeAction == NPCAIActionType.InspectEventFromNearby ||
                      _activeAction == NPCAIActionType.RetreatAndObserve ||
                      _activeAction == NPCAIActionType.WalkAwayFromEvent;
        if (moving)
        {
            if (HasReachedDestination())
                BeginObservation();
            else if (_actionTimer <= 0f || MovementFailed())
            {
                _expressionPending = false;
                BeginObservation();
            }
            return;
        }
        if (_actionTimer <= 0f)
            ResumePatrol();
    }

    private void BeginObservation()
    {
        if (_activeRequest?.Position.HasValue != true)
        {
            ResumePatrol();
            return;
        }

        BeginStationaryAction(NPCAIActionType.ObserveEvent, ShortPauseSeconds);
        FacePosition(_observedEventPosition);
        PresentExpression();
    }

    private bool TryBeginObservationMove(NPCAIActionType action, ActionRequest request)
    {
        if (request.Position is not Vector3 position)
            return false;

        if (action is NPCAIActionType.RetreatAndObserve or NPCAIActionType.WalkAwayFromEvent)
            return TryGetAwayPosition(position, out Vector3 retreat) && BeginMove(action, retreat);

        return TryGetObservationPosition(position, request.StandOff, out Vector3 target) && BeginMove(action, target);
    }

    private bool TryGetObservationPosition(Vector3 position, float standOff, out Vector3 target)
    {
        target = default;
        Vector3 offset = transform.position - position;
        offset.y = 0f;
        return offset.magnitude > standOff + 0.5f &&
            TryGetDirectNavMeshPoint(position + offset.normalized * standOff, out target) &&
            Vector3.Distance(position, target) >= standOff - 0.5f;
    }

    private void UpdatePlayerEncounter()
    {
        if (_activeEncounter.Player == null)
        {
            FinishPlayerEncounter();
            return;
        }
        if (_greetingShown)
        {
            FaceEncounterPlayer();
            UpdateTalkTimer();
            return;
        }

        _actionTimer -= Time.deltaTime;
        if (_actionTimer <= 0f)
        {
            FinishPlayerEncounter();
            return;
        }
        if (IsNearEncounterPlayer())
            PresentEncounterGreeting();
        else if (MovementFailed())
            FinishPlayerEncounter();
        else if (HasReachedDestination() &&
            (!TryGetGreetingDestination(_activeEncounter.Player.position, out Vector3 destination) ||
                !SetDestination(destination)))
        {
            FinishPlayerEncounter();
        }
    }

    private bool IsNearEncounterPlayer()
    {
        return Vector3.Distance(transform.position, _activeEncounter.Player.position) <= GreetingStopDistance;
    }

    private void PresentEncounterGreeting()
    {
        string line = _currentDecision.Expression == NPCAIExpression.Speech ? _currentDecision.Line : "";
        if (!_ownsMovement || !_activeEncounter.Greeting.TryShowEncounterGreeting(this, line))
        {
            FinishPlayerEncounter();
            return;
        }
        _greetingShown = true;
        _talkTimer = Mathf.Max(0.1f, autonomousTalkDuration);
        StopAgent();
        FaceEncounterPlayer();
        SetAnimationState(_currentEmotion, true);
    }

    private void FaceEncounterPlayer()
    {
        FacePosition(_activeEncounter.Player.position);
    }

    private void FacePosition(Vector3 position)
    {
        Vector3 direction = position - transform.position;
        direction.y = 0f;
        if (direction.sqrMagnitude > 0.0001f)
            transform.rotation = Quaternion.RotateTowards(
                transform.rotation, Quaternion.LookRotation(direction), 240f * Time.deltaTime);
    }

    private void FinishPlayerEncounter()
    {
        PlayerGreetingCoordinator greeting = _activeEncounter?.Greeting;
        _activeEncounter = null;
        _greetingShown = false;
        ResumePatrol();
        greeting?.EndEncounter(this);
    }

    public void PrepareForPlayerConversation()
    {
        if (_levelActive && (_interaction == null || !_interaction.IsTalking))
            ResumePatrol();
    }

    private void ResumePatrol(bool keepExpression = false)
    {
        _activeAction = NPCAIActionType.Patrol;
        _activeRequest = null;
        if (!keepExpression)
            _expressionPending = false;
        _talkTimer = 0f;
        ReleaseMovementControl();
        SetAnimationState(_emotionState != null ? _emotionState.CurrentEmotion : _currentEmotion, false);
    }

    private void BeginStationaryAction(NPCAIActionType action, float duration)
    {
        AcquireMovementControl();
        _activeAction = action;
        _actionTimer = Mathf.Max(0.1f, duration);
        _talkTimer = 0f;
        StopAgent();
        SetAnimationState(_currentEmotion, false);
    }

    private bool BeginMove(NPCAIActionType action, Vector3 destination)
    {
        AcquireMovementControl();
        if (!_ownsMovement || !SetDestination(destination))
            return false;
        _activeAction = action;
        _actionTimer = MoveTimeoutSeconds;
        return true;
    }

    private bool SetDestination(Vector3 destination)
    {
        if (!CanUseAgent())
            return false;

        var filter = new NavMeshQueryFilter { agentTypeID = _agent.agentTypeID, areaMask = _agent.areaMask };
        if (!NavMesh.SamplePosition(destination, out NavMeshHit hit, 2f, filter) ||
            !_agent.SetDestination(hit.position))
            return false;

        _movementDestination = hit.position;
        _agent.isStopped = false;
        SetAnimationState(_currentEmotion, false);
        return true;
    }

    private bool TryGetAwayPosition(Vector3 eventPosition, out Vector3 result)
    {
        Vector3 awayDirection = transform.position - eventPosition;
        awayDirection.y = 0f;
        if (awayDirection.sqrMagnitude < 0.01f)
        {
            awayDirection = -transform.forward;
        }

        awayDirection.Normalize();
        float distance = Mathf.Max(0.5f, walkAwayDistance);
        for (int attempt = 0; attempt < 2; attempt++, distance *= 0.5f)
        {
            Vector3 candidate = transform.position + awayDirection * distance;
            if (TryGetDirectNavMeshPoint(candidate, out result) &&
                Vector3.Dot(result - transform.position, awayDirection) >= 0.5f)
                return true;
        }

        result = default;
        return false;
    }

    private bool TryGetDirectNavMeshPoint(Vector3 candidate, out Vector3 point)
    {
        point = default;
        if (!CanUseAgent() || _agent.isOnOffMeshLink)
            return false;

        var filter = new NavMeshQueryFilter { agentTypeID = _agent.agentTypeID, areaMask = _agent.areaMask };
        if (!NavMesh.SamplePosition(candidate, out NavMeshHit hit, 0.75f, filter) ||
            _agent.Raycast(hit.position, out _))
            return false;

        point = hit.position;
        return true;
    }

    private bool TryGetGreetingDestination(Vector3 playerPosition, out Vector3 point)
    {
        point = default;
        if (!CanUseAgent())
            return false;

        Vector3 fromPlayer = transform.position - playerPosition;
        fromPlayer.y = 0f;
        Vector3 candidate = playerPosition + fromPlayer.normalized * (GreetingStopDistance - 0.6f);
        var filter = new NavMeshQueryFilter { agentTypeID = _agent.agentTypeID, areaMask = _agent.areaMask };
        if (!NavMesh.SamplePosition(candidate, out NavMeshHit hit, 1f, filter) ||
            Vector3.Distance(hit.position, playerPosition) > GreetingStopDistance)
            return false;

        var path = new NavMeshPath();
        if (!_agent.CalculatePath(hit.position, path) || path.status != NavMeshPathStatus.PathComplete)
            return false;

        point = hit.position;
        return true;
    }

    private bool HasReachedDestination()
    {
        if (!CanUseAgent() || _agent.pathPending)
        {
            return false;
        }

        float stoppingDistance = _agent.stoppingDistance + Mathf.Max(0.05f, arrivalThreshold);
        if (_agent.hasPath)
            return _agent.remainingDistance <= stoppingDistance;

        Vector3 difference = _movementDestination - transform.position;
        difference.y = 0f;
        return difference.sqrMagnitude <= stoppingDistance * stoppingDistance;
    }

    private bool MovementFailed()
    {
        return !CanUseAgent() ||
               (!_agent.pathPending && _agent.pathStatus != NavMeshPathStatus.PathComplete);
    }

    private void AcquireMovementControl()
    {
        if (_ownsMovement || !CanUseAgent())
        {
            return;
        }

        _savedHasPath = _agent.hasPath || _agent.pathPending;
        _savedDestination = _agent.destination;
        _savedWasStopped = _agent.isStopped;
        _patrol?.SetExternalControl(true);
        _ownsMovement = true;
        StopAgent();
    }

    private void ReleaseMovementControl()
    {
        if (!_ownsMovement)
        {
            return;
        }

        bool isPlayerConversation = _interaction != null && _interaction.IsTalking;
        if (CanUseAgent() && _savedHasPath)
        {
            _agent.SetDestination(_savedDestination);
        }
        else if (CanUseAgent())
        {
            _agent.ResetPath();
            _patrol?.RestorePatrolTarget();
        }

        _patrol?.SetExternalControl(false);

        if (CanUseAgent() && !isPlayerConversation)
        {
            _agent.isStopped = _savedWasStopped;
        }

        _ownsMovement = false;
    }

    private void StopAgent()
    {
        if (!CanUseAgent())
        {
            return;
        }

        _agent.isStopped = true;
        _agent.velocity = Vector3.zero;
    }

    private bool CanUseAgent()
    {
        return _agent != null &&
               _agent.isActiveAndEnabled &&
               _agent.isOnNavMesh;
    }

    private void UpdateTalkTimer()
    {
        if (_talkTimer <= 0f)
        {
            return;
        }

        _talkTimer -= Time.unscaledDeltaTime;
        if (_talkTimer <= 0f)
        {
            SetAnimationState(_currentEmotion, false);
        }
    }

    private void UpdateMovementAnimation()
    {
        if (!_levelActive || !_ownsMovement || _animator == null)
        {
            return;
        }

        float speed = CanUseAgent() && !_agent.isStopped
            ? _agent.velocity.magnitude
            : 0f;
        _animator.SetFloat(SpeedHash, speed);
    }

    private void SetAnimationState(NPCEmotion emotion, bool talking)
    {
        if (_patrol != null)
        {
            _patrol.SetAnimationState(emotion, talking);
            return;
        }

        if (_animator == null)
        {
            return;
        }

        _animator.SetInteger(EmotionHash, (int)emotion);
        _animator.SetBool(TalkingHash, talking);
    }

    private static string GetEmotionLabel(NPCEmotion emotion)
    {
        return emotion switch
        {
            NPCEmotion.Fear => "\uACF5\uD3EC",
            NPCEmotion.Sad => "\uC2AC\uD514",
            NPCEmotion.Happy => "\uAE30\uC068",
            NPCEmotion.Angry => "\uD654\uB0A8",
            _ => "\uAE30\uBCF8"
        };
    }

}
