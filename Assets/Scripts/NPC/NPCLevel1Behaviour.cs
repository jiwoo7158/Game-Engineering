using UnityEngine;

public sealed class NPCLevel1Behaviour : MonoBehaviour, INPCLevelBehaviour
{
    private NavMeshPingPongPatrol _patrol;

    private void Awake()
    {
        _patrol = GetComponent<NavMeshPingPongPatrol>();
    }

    public void Enter()
    {
        if (_patrol == null)
            return;

        _patrol.SetLevelPaused(false);
    }

    public void Exit()
    {
    }

    public void Tick()
    {
    }
}
