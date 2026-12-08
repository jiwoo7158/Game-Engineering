using System;
using UnityEngine;
using UnityEngine.AI;

[DisallowMultipleComponent]
[RequireComponent(typeof(NavMeshAgent), typeof(NavMeshPingPongPatrol))]
public sealed class NPCInteraction : MonoBehaviour
{
    [SerializeField, Min(1f)]
    private float turnSpeed = 360f;

    [Header("AI Persona")]
    [SerializeField, TextArea]
    private string characterPrompt;

    private NavMeshAgent _agent;
    private NavMeshPingPongPatrol _patrol;
    private Transform _playerTransform;

    private bool _isTalking;
    private bool _wasStopped;
    private bool _previousUpdateRotation;

    // PlayerInteraction에서 NPC의 대화 상태를 확인할 때 사용
    public bool IsTalking => _isTalking;
    public string CharacterPrompt => characterPrompt;
    public event Action ConversationEnded;

    public void SetCharacterPrompt(string value)
    {
        characterPrompt = value?.Trim() ?? string.Empty;
    }

    private void Awake()
    {
        _agent = GetComponent<NavMeshAgent>();
        _patrol = GetComponent<NavMeshPingPongPatrol>();
    }

    // 대화 시작에 성공하면 true, 시작할 수 없으면 false 반환
    public bool StartConversation(Transform player)
    {
        if (_isTalking || !isActiveAndEnabled || player == null)
            return false;

        if (_agent == null ||
            !_agent.isActiveAndEnabled ||
            !_agent.isOnNavMesh)
        {
            Debug.LogWarning(
                $"{name}: NavMeshAgent가 활성화되어 있고 NavMesh 위에 있어야 합니다.",
                this
            );
            return false;
        }

        // 대화가 끝났을 때 복구할 상태 저장
        _wasStopped = _patrol.WasStoppedBeforeConversation();
        _previousUpdateRotation = _agent.updateRotation;

        _playerTransform = player;
        _isTalking = true;

        // 순찰 판단과 대기 타이머 정지
        _patrol.SetConversationPaused(true);

        // 이동 정지 및 경로 방향으로의 자동 회전 해제
        _agent.isStopped = true;
        _agent.velocity = Vector3.zero;
        _agent.updateRotation = false;

        return true;
    }

    private void Update()
    {
        if (!_isTalking)
            return;

        // 대화 상대가 사라지거나 이동 컴포넌트가 비활성화되면 종료
        if (_playerTransform == null ||
            !_playerTransform.gameObject.activeInHierarchy ||
            _agent == null ||
            !_agent.isActiveAndEnabled ||
            !_agent.isOnNavMesh)
        {
            EndConversation();
            return;
        }

        // 높이 차이를 무시하고 플레이어 방향으로 몸을 돌림
        Vector3 direction =
            _playerTransform.position - transform.position;

        direction.y = 0f;

        if (direction.sqrMagnitude < 0.0001f)
            return;

        Quaternion targetRotation =
            Quaternion.LookRotation(direction, Vector3.up);

        transform.rotation = Quaternion.RotateTowards(
            transform.rotation,
            targetRotation,
            turnSpeed * Time.deltaTime
        );
    }

    public void EndConversation()
    {
        if (!_isTalking)
            return;

        _isTalking = false;
        _playerTransform = null;

        // 대화 전 이동·회전 상태 복구
        if (_agent != null)
        {
            _agent.updateRotation = _previousUpdateRotation;

            if (_agent.isActiveAndEnabled && _agent.isOnNavMesh)
                _agent.isStopped = _wasStopped;
        }

        // 기존 목적지와 남은 대기 시간을 이어서 사용
        if (_patrol != null)
            _patrol.SetConversationPaused(false);

        ConversationEnded?.Invoke();
    }

    private void OnDisable()
    {
        // 대화 중 스크립트가 꺼져도 정지 상태가 남지 않도록 정리
        EndConversation();
    }
}
