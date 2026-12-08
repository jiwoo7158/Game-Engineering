using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

public sealed class NPCLevel2Behaviour : MonoBehaviour, INPCLevelBehaviour
{
    [SerializeField, Min(0.1f)] private float reactionDuration = 2f;
    [SerializeField, Min(1f)] private float turnSpeed = 240f;
    [SerializeField, Min(0.1f)] private float thoughtDisplayDuration = 5f;

    private NavMeshPingPongPatrol _patrol;
    private NPCHearingSensor _hearingSensor;
    private NPCEmotionState _emotionState;
    private NPCEmotionUI _emotionUI;
    private NPCMemoryStore _memoryStore;
    private NPCInteraction _interaction;
    private Transform _greetingPlayer;
    private Task<string> _thoughtTask;
    private Vector3 _lookPosition;
    private float _reactionTimer;
    private float _lookAfterRetreat;
    private int _reactionPriority;
    private bool _retreating;
    private bool _lookAtSource;
    private bool _levelActive;
    private bool _discardThought;
    private bool _showingThought;

    internal bool IsGreeting { get; private set; }
    internal bool CanStartGreeting => CanReact() && _reactionPriority == 0 && !IsGreeting;

    private void Awake()
    {
        _patrol = GetComponent<NavMeshPingPongPatrol>();
        _hearingSensor = GetComponent<NPCHearingSensor>();
        _emotionState = GetComponent<NPCEmotionState>();
        _emotionUI = GetComponent<NPCEmotionUI>();
        _memoryStore = GetComponent<NPCMemoryStore>();
        _interaction = GetComponent<NPCInteraction>();
    }

    public void Enter()
    {
        _levelActive = true;

        if (_hearingSensor != null)
            _hearingSensor.ImpactHeard += OnImpactHeard;

        _patrol?.SetLevelPaused(false);
        _patrol?.SetLevel2Patrol(true);
    }

    public void Exit()
    {
        _levelActive = false;
        _discardThought = _thoughtTask != null;

        if (_hearingSensor != null)
            _hearingSensor.ImpactHeard -= OnImpactHeard;

        EndGreeting();
        StopReaction();
        _patrol?.SetLevel2Patrol(false);
        HideThought();
    }

    public void Tick()
    {
        if (!PlayerGreetingCoordinator.Level2AiThoughtsEnabled)
        {
            _discardThought = _thoughtTask != null;
            HideThought();
        }
        CompleteThoughtIfReady();

        if (IsGreeting)
        {
            if (CanReact() && _greetingPlayer != null)
                FacePosition(_greetingPlayer.position);
            else
                EndGreeting();
            return;
        }

        if (_reactionPriority == 0)
            return;

        if (!_retreating && _lookAtSource)
            FacePosition(_lookPosition);

        _reactionTimer -= Time.deltaTime;
        if (_reactionTimer > 0f)
            return;

        if (_retreating && _lookAfterRetreat > 0f)
        {
            _patrol?.EndLevel2Retreat();
            _retreating = false;
            _reactionTimer = _lookAfterRetreat;
            return;
        }

        StopReaction();
    }

    internal bool BeginGreeting(Transform player)
    {
        if (!CanStartGreeting || player == null)
            return false;

        IsGreeting = true;
        _greetingPlayer = player;
        _patrol?.SetLevelPaused(true);
        _patrol?.SetTalkingAnimation(true);
        return true;
    }

    internal void EndGreeting()
    {
        if (!IsGreeting)
            return;

        IsGreeting = false;
        _greetingPlayer = null;
        _patrol?.SetTalkingAnimation(false);
        _patrol?.SetLevelPaused(false);
    }

    private void FacePosition(Vector3 position)
    {
        Vector3 direction = position - transform.position;
        direction.y = 0f;
        if (direction.sqrMagnitude > 0.0001f)
            transform.rotation = Quaternion.RotateTowards(transform.rotation,
                Quaternion.LookRotation(direction), turnSpeed * Time.deltaTime);
    }

    private void OnImpactHeard(NPCHearingSensor.HeardImpact impact)
    {
        BeginReaction(impact.Position, reactionDuration, priority: 1);
        TryGenerateEventThought(
            $"{impact.Distance:0.0}m 거리의 {impact.Position} 위치에서 " +
            "물체 충돌 소리를 들었다.");
    }

    internal void ReactToMapEvent(string situation)
    {
        BeginReaction(null, 1f, priority: 1);
        TryGenerateEventThought(situation);
    }

    internal void ReactToHorn(Vector3 position, string situation)
    {
        if (_emotionState != null && _emotionState.CurrentEmotion == NPCEmotion.Angry)
            BeginReaction(position, 1f, priority: 2);
        else
            BeginReaction(position, 1f, priority: 2, retreat: true);

        TryGenerateEventThought(situation);
    }

    internal void ReactToFirecracker(Vector3 position, float fearIncrease, string situation)
    {
        bool afraid = _emotionState != null && _emotionState.CurrentEmotion == NPCEmotion.Fear;
        if (afraid && fearIncrease > 20f)
        {
            bool strongReaction = fearIncrease >= 30f;
            BeginReaction(position, strongReaction ? 2f : 1f, priority: 3,
                retreat: true, waitAfterRetreat: 1f, faceAfterRetreat: !strongReaction);
        }
        else if (fearIncrease > 20f)
            BeginReaction(position, 1f, priority: 3);
        else if (afraid)
            BeginReaction(null, 1f, priority: 3);

        TryGenerateEventThought(situation);
    }

    private void BeginReaction(Vector3? position, float duration, int priority,
        bool retreat = false, float waitAfterRetreat = 0f, bool faceAfterRetreat = true)
    {
        if (!CanReact() || priority < _reactionPriority)
            return;

        EndGreeting();
        _patrol?.EndLevel2Retreat();
        _patrol?.SetLevelPaused(true);
        _reactionPriority = priority;
        _lookPosition = position.GetValueOrDefault();
        _retreating = retreat && _patrol != null && _patrol.TryStartLevel2Retreat(_lookPosition, duration);
        _lookAtSource = position.HasValue && (!retreat || !_retreating || faceAfterRetreat);
        _lookAfterRetreat = waitAfterRetreat;
        _reactionTimer = _retreating ? duration : duration + waitAfterRetreat;
    }

    private bool CanReact() => _levelActive && isActiveAndEnabled &&
        (_interaction == null || !_interaction.IsTalking);

    private void TryGenerateEventThought(string situation)
    {
        if (!CanReact() || !PlayerGreetingCoordinator.Level2AiThoughtsEnabled ||
            _thoughtTask != null || string.IsNullOrWhiteSpace(situation))
        {
            return;
        }

        _discardThought = false;
        _thoughtTask = GenerateEventThoughtAsync(situation);
    }

    private async Task<string> GenerateEventThoughtAsync(string situation)
    {
        IReadOnlyList<NPCMemoryEntry> memories = _memoryStore != null
            ? new List<NPCMemoryEntry>(_memoryStore.Memories)
            : Array.Empty<NPCMemoryEntry>();
        NPCEmotionValues emotions = _emotionState?.Values ?? new NPCEmotionValues();
        string characterPrompt = _interaction != null
            ? _interaction.CharacterPrompt
            : string.Empty;
        var requestContext = QwenRequestContext.ForNpc(this, "사건에 대한 생각 생성");
        await LocalQwen.InitializeForRequestAsync(requestContext);
        return await LocalQwen.GenerateThoughtAsync(
            memories,
            emotions,
            situation,
            characterPrompt,
            requestContext);
    }

    private void CompleteThoughtIfReady()
    {
        if (_thoughtTask == null || !_thoughtTask.IsCompleted)
            return;

        Task<string> completedTask = _thoughtTask;
        _thoughtTask = null;

        if (completedTask.IsFaulted)
        {
            Exception error = completedTask.Exception?.GetBaseException();
            Debug.LogException(
                error ?? new Exception("Level 2 event thought generation failed."),
                this);
            return;
        }

        if (completedTask.IsCanceled || _discardThought || !CanReact())
            return;

        string thought = completedTask.Result;
        if (string.IsNullOrWhiteSpace(thought))
            return;

        _showingThought = true;
        _emotionUI?.ShowEmotion(thought.Trim(), thoughtDisplayDuration);
    }

    private void StopReaction()
    {
        if (_reactionPriority == 0)
            return;

        _reactionPriority = 0;
        _retreating = false;
        _patrol?.EndLevel2Retreat();
        _patrol?.SetLevelPaused(false);
    }

    private void HideThought()
    {
        if (!_showingThought)
            return;
        _showingThought = false;
        _emotionUI?.HideEmotion();
    }

    private void OnDisable() => Exit();
}
