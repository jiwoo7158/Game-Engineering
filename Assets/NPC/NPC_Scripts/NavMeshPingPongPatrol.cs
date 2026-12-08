using UnityEngine;
using UnityEngine.AI;

public enum NPCEmotion
{
    Default,
    Fear,
    Sad,
    Happy,
    Angry
}

[DisallowMultipleComponent]
[RequireComponent(typeof(NavMeshAgent))]
public sealed class NavMeshPingPongPatrol : MonoBehaviour
{
    [Header("Patrol Points")]
    [SerializeField] private Transform pointA;
    [SerializeField] private Transform pointB;

    [Header("Patrol Settings")]
    [SerializeField, Min(0f)]
    private float waitTime = 1f;

    [SerializeField, Min(0.01f)]
    private float arrivalThreshold = 0.2f;

    [SerializeField, Min(0.1f)]
    private float fearRunSpeed = 4f;

    [Header("Animation")]
    [SerializeField]
    private Animator animator;

    [SerializeField]
    private string speedParameter = "Speed";

    private NavMeshAgent _agent;
    private NPCEmotionState _emotionState;

    private Transform _currentTarget;

    private float _waitTimer;
    private bool _isWaiting;
    private bool _conversationPaused;
    private bool _levelPaused;
    private bool _externalControl;
    private bool _wasStoppedBeforeLevelPause;
    private bool _level2Patrol;
    private bool _midpointRolled;
    private bool _midpointPending;
    private float _midpointRemainingDistance = -1f;
    private float _midpointPauseTimer;
    private bool _level2Retreat;
    private bool _fearRunSpeedApplied;
    private float _speedBeforeFearRun;

    private static readonly int FearRunStateHash = Animator.StringToHash("Fear_Run");
    private int _speedHash;
    private int _emotionHash;
    private int _talkingHash;

    internal Transform PatrolTarget => _currentTarget;
    internal bool IsWaitingAtWaypoint => _isWaiting;
    internal int WaypointArrivalCount { get; private set; }

    internal void SetWaypointWait(float seconds)
    {
        if (_isWaiting)
            _waitTimer = seconds;
    }

    private void Awake()
    {
        _agent = GetComponent<NavMeshAgent>();

        if (animator == null)
        {
            animator = GetComponentInChildren<Animator>();
        }

        _speedHash = Animator.StringToHash(speedParameter);
        _emotionHash = Animator.StringToHash("Emotion");
        _talkingHash = Animator.StringToHash("Talking");
    }

    private void Start()
    {
        _emotionState = GetComponent<NPCEmotionState>();

        if (!ValidateSetup())
            return;

        // 처음에는 A로 이동
        SetTarget(pointA);
    }

    private void Update()
    {
        if (!_agent.isActiveAndEnabled || !_agent.isOnNavMesh)
        {
            SetFearRunSpeed(false);
            return;
        }

        if (!_externalControl)
            UpdateAnimation();

        UpdateFearRunSpeed();

        // Preserve the destination and remaining wait time during dialogue.
        if (_conversationPaused || _levelPaused || _externalControl)
            return;

        if (_isWaiting)
        {
            UpdateWaiting();
            return;
        }

        if (UpdateMidpointPause())
            return;

        CheckArrival();
    }

    private void OnDisable()
    {
        SetFearRunSpeed(false);
    }

    private void UpdateFearRunSpeed()
    {
        if (_conversationPaused || (_levelPaused && !_level2Retreat) || _agent.isStopped ||
            animator == null || !animator.isActiveAndEnabled || animator.runtimeAnimatorController == null)
        {
            SetFearRunSpeed(false);
            return;
        }

        AnimatorStateInfo state = animator.IsInTransition(0)
            ? animator.GetNextAnimatorStateInfo(0)
            : animator.GetCurrentAnimatorStateInfo(0);
        SetFearRunSpeed(state.shortNameHash == FearRunStateHash);
    }

    private void SetFearRunSpeed(bool active)
    {
        if (_fearRunSpeedApplied == active || _agent == null)
            return;

        if (active)
        {
            _speedBeforeFearRun = _agent.speed;
            _agent.speed = fearRunSpeed;
        }
        else
        {
            _agent.speed = _speedBeforeFearRun;
        }

        _fearRunSpeedApplied = active;
    }

    // NPCInteraction owns stopping/restoring the agent itself.
    public void SetConversationPaused(bool paused)
    {
        _conversationPaused = paused;
        if (!_externalControl &&
            _agent != null &&
            _agent.isActiveAndEnabled &&
            _agent.isOnNavMesh)
        {
            UpdateAnimation();
        }
    }

    public void SetLevelPaused(bool paused)
    {
        if (_levelPaused == paused)
            return;

        _levelPaused = paused;

        if (_agent == null ||
            !_agent.isActiveAndEnabled ||
            !_agent.isOnNavMesh)
        {
            return;
        }

        if (paused)
        {
            _wasStoppedBeforeLevelPause = _agent.isStopped;
            _agent.isStopped = true;
        }
        else if (!_conversationPaused)
        {
            _agent.isStopped = _wasStoppedBeforeLevelPause;
        }

        if (!_externalControl)
            UpdateAnimation();
    }

    internal void SetLevel2Patrol(bool active)
    {
        _level2Patrol = active;
        if (active)
            return;

        if (_isWaiting)
            _waitTimer = Mathf.Min(_waitTimer, waitTime);
        if (_midpointPauseTimer <= 0f)
            return;
        _midpointPauseTimer = 0f;
        if (CanUseAgent() && !_conversationPaused && !_levelPaused && !_externalControl && !_isWaiting)
            _agent.isStopped = false;
    }

    internal bool WasStoppedBeforeConversation()
    {
        if (_level2Patrol && _midpointPauseTimer > 0f)
            return false;
        return _level2Patrol && _levelPaused ? _wasStoppedBeforeLevelPause : _agent.isStopped;
    }

    internal bool TryStartLevel2Retreat(Vector3 origin, float duration)
    {
        if (!CanUseAgent() || _agent.isOnOffMeshLink)
            return false;

        Vector3 direction = transform.position - origin;
        direction.y = 0f;
        if (direction.sqrMagnitude < 0.01f)
            direction = -transform.forward;
        direction.Normalize();

        float speed = _emotionState != null && _emotionState.CurrentEmotion == NPCEmotion.Fear
            ? fearRunSpeed : _agent.speed;
        float distance = Mathf.Max(0.5f, speed * duration);
        var filter = new NavMeshQueryFilter { agentTypeID = _agent.agentTypeID, areaMask = _agent.areaMask };
        for (int attempt = 0; attempt < 2; attempt++, distance *= 0.5f)
        {
            Vector3 candidate = transform.position + direction * distance;
            if (!NavMesh.SamplePosition(candidate, out NavMeshHit hit, 0.75f, filter) ||
                Vector3.Dot(hit.position - transform.position, direction) < 0.25f ||
                _agent.Raycast(hit.position, out _) ||
                !_agent.SetDestination(hit.position))
                continue;

            if (_isWaiting || _midpointPauseTimer > 0f)
                _wasStoppedBeforeLevelPause = false;
            _isWaiting = false;
            _midpointPauseTimer = 0f;
            _midpointPending = false;
            _midpointRolled = true;
            _level2Retreat = true;
            _agent.isStopped = false;
            return true;
        }

        return false;
    }

    internal void EndLevel2Retreat()
    {
        if (!_level2Retreat)
            return;

        _level2Retreat = false;
        if (CanUseAgent())
        {
            _agent.isStopped = true;
            _agent.ResetPath();
            RestorePatrolTarget();
        }
    }

    private bool CanUseAgent() => _agent != null && _agent.isActiveAndEnabled && _agent.isOnNavMesh;

    public void SetExternalControl(bool active)
    {
        if (_externalControl == active)
            return;

        _externalControl = active;

        if (!active &&
            _agent != null &&
            _agent.isActiveAndEnabled &&
            _agent.isOnNavMesh)
        {
            UpdateAnimation();
        }
    }

    internal void RestorePatrolTarget()
    {
        SetTarget(_currentTarget != null ? _currentTarget : pointA);
    }

    public void SetAnimationState(NPCEmotion emotion, bool talking)
    {
        if (animator == null)
            return;

        animator.SetInteger(_emotionHash, (int)emotion);
        SetTalkingAnimation(talking);
    }

    internal void SetTalkingAnimation(bool talking)
    {
        if (animator != null)
            animator.SetBool(_talkingHash, talking);
    }

    private void CheckArrival()
    {
        if (_agent.pathPending)
            return;

        float stoppingDistance =
            _agent.stoppingDistance + arrivalThreshold;

        if (_agent.remainingDistance > stoppingDistance)
            return;

        // 아직 거의 움직이는 중이면 기다림
        if (_agent.velocity.sqrMagnitude > 0.01f)
            return;

        StartWaiting();
    }

    private void StartWaiting()
    {
        _isWaiting = true;
        WaypointArrivalCount++;
        _waitTimer = _level2Patrol ? Random.Range(1, 4) : waitTime;

        _agent.isStopped = true;
    }

    private void UpdateWaiting()
    {
        _waitTimer -= Time.deltaTime;

        if (_waitTimer > 0f)
            return;

        _isWaiting = false;
        _agent.isStopped = false;

        SwitchTarget();
    }

    private void SwitchTarget()
    {
        _midpointRolled = false;
        _midpointPending = false;
        _midpointRemainingDistance = -1f;
        if (_currentTarget == pointA)
        {
            SetTarget(pointB);
        }
        else
        {
            SetTarget(pointA);
        }
    }

    private bool UpdateMidpointPause()
    {
        if (!_level2Patrol)
            return false;

        if (_midpointPauseTimer > 0f)
        {
            _midpointPauseTimer -= Time.deltaTime;
            if (_midpointPauseTimer > 0f)
                return true;
            _agent.isStopped = false;
        }

        if (_agent.pathPending || !_agent.hasPath || float.IsInfinity(_agent.remainingDistance))
            return false;

        if (!_midpointRolled)
        {
            _midpointRolled = true;
            _midpointPending = Random.value < 0.25f;
            _midpointRemainingDistance = _agent.remainingDistance * 0.5f;
        }

        if (!_midpointPending || _agent.remainingDistance > _midpointRemainingDistance ||
            _agent.remainingDistance <= _agent.stoppingDistance + arrivalThreshold)
            return false;

        _midpointPending = false;
        _midpointPauseTimer = 1f;
        _agent.isStopped = true;
        return true;
    }

    private void SetTarget(Transform target)
    {
        if (target == null)
            return;

        _currentTarget = target;
        _agent.SetDestination(_currentTarget.position);
    }

    private void UpdateAnimation()
    {
        if (animator == null)
            return;

        float speed = _conversationPaused || _agent.isStopped || (_levelPaused && !_level2Retreat)
            ? 0f
            : _agent.velocity.magnitude;

        animator.SetFloat(_speedHash, speed);

        if (_emotionState != null && !_conversationPaused &&
            !animator.GetBool(_talkingHash))
        {
            animator.SetInteger(_emotionHash, (int)_emotionState.CurrentEmotion);
        }
    }

    private bool ValidateSetup()
    {
        if (pointA == null || pointB == null)
        {
            Debug.LogError(
                $"{name}: Patrol Point A/B가 설정되지 않았습니다.",
                this
            );

            enabled = false;
            return false;
        }

        if (!_agent.isActiveAndEnabled || !_agent.isOnNavMesh)
        {
            Debug.LogError(
                $"{name}: NavMeshAgent가 NavMesh 위에 없습니다.",
                this
            );

            enabled = false;
            return false;
        }

        return true;
    }

    private void OnDrawGizmosSelected()
    {
        if (pointA == null || pointB == null)
            return;

        Gizmos.DrawLine(pointA.position, pointB.position);
        Gizmos.DrawWireSphere(pointA.position, 0.25f);
        Gizmos.DrawWireSphere(pointB.position, 0.25f);
    }
}
