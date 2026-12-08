public interface INPCLevelBehaviour
{
    public enum NPCLevel
    {
        Level1,
        Level2,
        Level3
    }

    void Enter();
    void Exit();
    void Tick();
}
