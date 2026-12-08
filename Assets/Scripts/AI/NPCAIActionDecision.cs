using System;

public enum NPCAIActionType
{
    Idle,
    WalkTowardEvent,
    WalkAwayFromEvent,
    TalkInPlace,
    ApproachPlayerAndTalk,
    Patrol,
    Explore,
    ObservePlayer,
    ObserveEvent,
    GreetPlayerInPlace,
    LookAround,
    InspectEventFromNearby,
    RetreatAndObserve,
    ListenToBroadcast
}

public enum NPCAIExpression
{
    None,
    Thought,
    Speech
}

internal enum NPCEventKind
{
    BallImpact,
    Firecracker,
    Horn,
    TownBroadcast,
    BridgeReopen,
    SignalFailure
}

[Serializable]
public sealed class NPCAIActionDecision
{
    internal static readonly NPCAIActionType[] DefaultActions =
    {
        NPCAIActionType.Patrol, NPCAIActionType.LookAround
    };

    public NPCEmotion Emotion { get; }
    public NPCAIActionType Action { get; }
    public string Reason { get; }
    public NPCAIExpression Expression { get; }
    public string Line { get; }

    public NPCAIActionDecision(
        NPCEmotion emotion,
        NPCAIActionType action,
        string reason,
        NPCAIExpression expression = NPCAIExpression.None,
        string line = "")
    {
        Emotion = emotion;
        Action = action;
        Reason = reason ?? string.Empty;
        Line = line?.Trim() ?? string.Empty;
        Expression = Line.Length == 0 ? NPCAIExpression.None : expression;
    }

    public override string ToString()
    {
        return $"Emotion={Emotion}, Action={Action}, Expression={Expression}, Reason={Reason}";
    }

    internal static string GetActionLabel(NPCAIActionType action)
    {
        return action switch
        {
            NPCAIActionType.WalkTowardEvent => "사건에 접근",
            NPCAIActionType.WalkAwayFromEvent => "사건에서 멀어짐",
            NPCAIActionType.ObserveEvent => "제자리에서 사건 방향 바라보기",
            NPCAIActionType.TalkInPlace => "제자리 말하기",
            NPCAIActionType.GreetPlayerInPlace => "제자리에서 플레이어에게 인사",
            NPCAIActionType.ApproachPlayerAndTalk => "플레이어에게 다가가 인사",
            NPCAIActionType.Patrol => "순찰 계속",
            NPCAIActionType.Explore => "주변 둘러보기",
            NPCAIActionType.ObservePlayer => "플레이어 바라보기",
            NPCAIActionType.LookAround => "잠시 멈춰 주변 살피기",
            NPCAIActionType.InspectEventFromNearby => "관찰 지점으로 가서 확인",
            NPCAIActionType.RetreatAndObserve => "물러난 뒤 사건 확인",
            NPCAIActionType.ListenToBroadcast => "잠깐 멈춰 방송 듣기",
            _ => "대기"
        };
    }
}
