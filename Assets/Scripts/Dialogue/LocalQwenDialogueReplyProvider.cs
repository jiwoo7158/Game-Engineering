using System;
using GameEngineering.DemoEval;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

[DisallowMultipleComponent]
public sealed class LocalQwenDialogueReplyProvider : DialogueReplyProvider
{
    private const int RecentConversationTurnLimit = 3;

    [SerializeField, TextArea]
    private string systemPrompt =
        "너는 게임 속 NPC다. 플레이어에게 짧고 자연스럽게 한국어로 답한다. " +
        "첫 줄에는 반드시 [감정:기본], [감정:공포], [감정:슬픔], " +
        "[감정:기쁨], [감정:화남] 중 하나를 쓰고, 다음 줄에 실제 답변만 쓴다.";

    [SerializeField, Min(1)] private int maxTokens = 128;

    [Header("Inference Device")]
    [SerializeField] private LocalQwen.DeviceMode deviceMode = LocalQwen.DeviceMode.Auto;
    [SerializeField] private LocalQwen.Backend preferredBackend = LocalQwen.Backend.Auto;
    [SerializeField, Min(-1)] private int gpuLayerCount = -1;
    [SerializeField] private bool fallbackToCPU = true;

    private Task _initializationTask;
    private readonly List<(string Player, string Reply, NPCMemoryEntry Memory)> _conversationTurns = new();
    private NPCInteraction _conversationNpc;
    private int _conversationVersion;

    internal (LocalQwen.DeviceMode Mode, LocalQwen.Backend Backend, int Layers, bool CpuFallback) InferenceSettings =>
        (deviceMode, preferredBackend, gpuLayerCount, fallbackToCPU);

    private void Awake()
    {
        _initializationTask = InitializeQwenAsync();
    }

    public override IEnumerator RequestReply(
        NPCInteraction npc,
        string message,
        Action<string> onReply)
    {
        return RequestReply(npc, message, onReply, playReplyPresentation: true, survey: false);
    }

    internal IEnumerator RequestSurveyReply(
        NPCInteraction npc, string message, Action<string> onReply, bool playReplyPresentation)
    {
        return RequestReply(npc, message, onReply, playReplyPresentation, survey: true);
    }

    internal IEnumerator RequestMeasuredReply(NPCInteraction npc, string message, Action<string> onReply)
    {
        return RequestReply(npc, message, onReply, playReplyPresentation: true, survey: false, measuring: true);
    }

    private IEnumerator RequestReply(
        NPCInteraction npc,
        string message,
        Action<string> onReply,
        bool playReplyPresentation,
        bool survey,
        bool measuring = false)
    {
        bool hasConversation = !survey && npc != null && npc.IsTalking;
        if (hasConversation && _conversationNpc != npc)
        {
            ClearConversationContext();
            _conversationNpc = npc;
            npc.ConversationEnded += ClearConversationContext;
        }
        int conversationVersion = _conversationVersion;
        using var evaluation = hasConversation && !measuring
            ? DialogueContextEvaluation.Begin(npc, conversationVersion, message) : null;
        var requestContext = QwenRequestContext.ForNpc(npc, survey ? "설문 답변" : "대화 답변",
            survey ? "NPC 설문" : measuring ? "자동 성능 측정" : "플레이어");
        long trackedRequest = QwenDiagnostics.Enqueue(requestContext);

        _initializationTask ??= InitializeQwenAsync();

        while (!_initializationTask.IsCompleted)
        {
            yield return null;
        }

        if (_initializationTask.IsFaulted)
        {
            QwenDiagnostics.Complete(trackedRequest, failed: true);
            evaluation?.Complete("initialization_failed");
            ReportFailure(_initializationTask.Exception, onReply);
            yield break;
        }
        if (_initializationTask.IsCanceled)
        {
            QwenDiagnostics.CancelWait(trackedRequest);
            yield break;
        }

        if (hasConversation && conversationVersion != _conversationVersion)
        {
            QwenDiagnostics.CancelWait(trackedRequest);
            yield break;
        }

        NPCMemoryStore memoryStore = npc != null ? npc.GetComponent<NPCMemoryStore>() : null;
        var turns = hasConversation
            ? GetRecentTurns(message)
            : null;
        var memories = GetPromptMemories(memoryStore, message, turns);
        int trimBatch = 1;
        Task<string> generationTask;
        while (true)
        {
            string prompt = BuildSystemPrompt(npc, memoryStore, message, survey, memories, turns);
            evaluation?.SetPrompt(prompt, turns?.Count ?? 0, memories.Count);
            generationTask = LocalQwen.GenerateAsync(
                prompt, string.Empty, message, maxTokens,
                requestContext);

            while (!generationTask.IsCompleted)
                yield return null;

            if (hasConversation && conversationVersion != _conversationVersion)
                yield break;

            if (generationTask.IsCanceled)
                yield break;
            if (!generationTask.IsFaulted)
                break;

            if (!survey && generationTask.Exception.GetBaseException() is LocalQwen.ContextLimitException)
            {
                if (memories.Count > 0)
                {
                    int removeCount = Math.Min(trimBatch, memories.Count);
                    memories.RemoveRange(memories.Count - removeCount, removeCount);
                }
                else if (turns != null && turns.Count > 0)
                    turns.RemoveRange(0, Math.Min(trimBatch, turns.Count));
                else
                {
                    evaluation?.Complete("context_limit");
                    ReportFailure(generationTask.Exception, onReply);
                    yield break;
                }

                trimBatch = Math.Min(trimBatch * 2, 8);
                continue;
            }

            evaluation?.Complete("generation_failed");
            ReportFailure(generationTask.Exception, onReply);
            yield break;
        }

        string reply = ParseReply(
            generationTask.Result,
            out NPCEmotion emotion);

        NPCMemoryEntry savedMemory = !survey && memoryStore != null
            ? memoryStore.StoreDialogue(message, reply, GetSentiment(emotion))
            : null;
        if (hasConversation && !string.IsNullOrWhiteSpace(reply))
        {
            if (_conversationTurns.Count == RecentConversationTurnLimit)
                _conversationTurns.RemoveAt(0);
            _conversationTurns.Add((message, reply, savedMemory));
        }

        if (playReplyPresentation && npc != null &&
            npc.TryGetComponent(out NPCLevel3Behaviour level3))
        {
            float talkDuration = Mathf.Clamp(reply.Length * 0.05f, 1.5f, 5f);
            level3.PlayReply(emotion, talkDuration);
        }

        evaluation?.Complete(string.IsNullOrWhiteSpace(reply) ? "empty" : "ok", reply);
        onReply?.Invoke(reply);
    }

    private Task InitializeQwenAsync()
    {
        return LocalQwen.InitializeAsync(
            deviceMode,
            preferredBackend,
            gpuLayerCount,
            fallbackToCPU);
    }

    internal string BuildSurveySystemPrompt(NPCInteraction npc, string message)
    {
        var store = npc != null ? npc.GetComponent<NPCMemoryStore>() : null;
        return BuildSystemPrompt(npc, store, message, survey: true,
            GetPromptMemories(store, message, turns: null), turns: null);
    }

    private void ClearConversationContext()
    {
        if (_conversationNpc != null)
            _conversationNpc.ConversationEnded -= ClearConversationContext;
        _conversationNpc = null;
        _conversationTurns.Clear();
        _conversationVersion++;
    }

    private static List<NPCMemoryEntry> GetPromptMemories(
        NPCMemoryStore store, string message,
        IReadOnlyList<(string Player, string Reply, NPCMemoryEntry Memory)> turns)
    {
        if (store == null)
            return new List<NPCMemoryEntry>();
        if (turns == null || turns.Count == 0)
            return new List<NPCMemoryEntry>(store.Retrieve(message));

        var sessionMemoryIds = new HashSet<string>();
        foreach (var turn in turns)
            if (turn.Memory != null)
                sessionMemoryIds.Add(turn.Memory.MemoryId);
        return new List<NPCMemoryEntry>(store.Retrieve(message, -1, sessionMemoryIds));
    }

    private string BuildSystemPrompt(
        NPCInteraction npc, NPCMemoryStore store, string message, bool survey, IReadOnlyList<NPCMemoryEntry> memories,
        IReadOnlyList<(string Player, string Reply, NPCMemoryEntry Memory)> turns)
    {
        string npcName = npc != null && npc.TryGetComponent(out NPCIdentity identity)
            ? identity.DisplayName
            : "NPC";

        var prompt = new StringBuilder();
        prompt.Append(systemPrompt)
            .Append("\n너의 이름은 ")
            .Append(npcName)
            .Append("이다.");

        string characterPrompt = npc != null ? npc.CharacterPrompt : null;
        string impression = store?.GeneratedPlayerImpression;
        if (characterPrompt == impression && !string.IsNullOrWhiteSpace(impression))
            characterPrompt = store.AuthoredCharacterPrompt;
        if (!string.IsNullOrWhiteSpace(characterPrompt))
            prompt.Append("\n[캐릭터 설정]\n").Append(characterPrompt);
        if (!string.IsNullOrWhiteSpace(impression))
            prompt.Append("\n[플레이어에 대한 추정 인상. 사실로 단정하지 말 것]\n").Append(impression);

        if (memories.Count > 0)
        {
            prompt.Append("\n[현재 질문과 관련된 기억]");
            foreach (NPCMemoryEntry memory in memories)
            {
                string source = memory.Type switch
                {
                    NPCMemoryType.Dialogue => "과거 대화 인용",
                    NPCMemoryType.DialogueSummary => "과거 대화 요약",
                    _ when memory.EventId != 0 || memory.Type == NPCMemoryType.PlayerAction => "사건 관측",
                    _ => "출처 미확인 기억"
                };
                prompt.Append("\n- (")
                    .Append(source)
                    .Append(", ")
                    .Append(RelativeTime(memory.CreatedUtc))
                    .Append(") ")
                    .Append(memory.Content.Replace('\r', ' ').Replace('\n', ' '));
            }
        }

        string soundContext = GameEngineering.Perception.AudioSaliency.Integration.SaliencyPromptBridge.DescribeFor(npc, message, memories);
        if (!string.IsNullOrEmpty(soundContext))
            prompt.Append('\n').Append(soundContext);

        if (turns != null && turns.Count > 0)
        {
            prompt.Append("\n[현재 대화의 문답: 오래된 순서부터]");
            foreach (var turn in turns)
            {
                prompt.Append("\n플레이어: ").Append(turn.Player);
                if (turn.Reply != null)
                    prompt.Append("\nNPC가 이전에 한 말: ").Append(turn.Reply);
            }
        }

        prompt.Append("\n[답변 규칙] 마지막 사용자 질문에 짧고 자연스럽게 답해라. " +
            "이전 NPC 발언, 대화 요약, 출처 미확인 기억을 실제 사건의 증거로 삼지 마라. " +
            "사건을 묻는다면 본 것과 들은 것을 구분하고, 관측에 없는 원인이나 수치를 지어내지 마라. " +
            "과거 대사는 질문이 그 발언을 묻는 경우에만 인용해라.");
        if (survey)
        {
            prompt.Append(" 지금의 상태에는 가장 최근 관측을 사용하고, 사건의 근거가 부족하면 모른다고 말해라.");
        }
        else
        {
            prompt.Append(" 대상이 불분명하면 짧게 되물어라. 사건에 관한 근거가 부족하면 느낀 척하지 말고 모른다고 알려라.");
        }

        return prompt.ToString();
    }

    private static bool IsFollowUp(string message)
    {
        string question = message?.Trim() ?? string.Empty;
        return question.Contains("그거") || question.Contains("그건") || question.Contains("그게") ||
            question.Contains("그 일") || question.Contains("그 사람") || question.Contains("그때") ||
            question.Contains("아까 말한") || question.Contains("뭐라고 했") ||
            question.Contains("좀 더") || question.Contains("더 자세") ||
            question.TrimEnd('?', '!', '.') is "왜" or "어떻게" or "그래서";
    }

    private List<(string Player, string Reply, NPCMemoryEntry Memory)> GetRecentTurns(string message)
    {
        if (IsFollowUp(message))
            return new List<(string Player, string Reply, NPCMemoryEntry Memory)>(_conversationTurns);

        // Keep player-supplied information available across topic changes without replaying NPC answers.
        var statements = new List<(string Player, string Reply, NPCMemoryEntry Memory)>();
        foreach (var turn in _conversationTurns)
        {
            string player = turn.Player.Trim();
            bool selfReport = player.StartsWith("나는 ") || player.StartsWith("난 ") ||
                player.StartsWith("저는 ") || player.StartsWith("내 이름") || player.StartsWith("제 이름");
            if (selfReport && !player.Contains("?") && !player.Contains("뭐") && !player.Contains("뭘") &&
                !player.Contains("어떤") && !player.Contains("말해줘"))
                statements.Add((turn.Player, null, turn.Memory));
        }
        return statements;
    }

    private static string RelativeTime(DateTime createdUtc)
    {
        double minutes = Math.Max(0.0, (DateTime.UtcNow - createdUtc).TotalMinutes);
        if (minutes < 1.0)
            return "방금";
        if (minutes < 60.0)
            return $"약 {Math.Round(minutes)}분 전";
        return $"약 {Math.Round(minutes / 60.0)}시간 전";
    }

    private static float GetSentiment(NPCEmotion emotion)
    {
        return emotion switch
        {
            NPCEmotion.Happy => 0.5f,
            NPCEmotion.Fear => -0.4f,
            NPCEmotion.Sad => -0.5f,
            NPCEmotion.Angry => -0.7f,
            _ => 0f
        };
    }

    private static string ParseReply(
        string generatedText,
        out NPCEmotion emotion)
    {
        emotion = NPCEmotion.Default;

        if (string.IsNullOrWhiteSpace(generatedText))
            return string.Empty;

        string reply = generatedText.Trim();
        string emotionTag;
        int contentStart;

        if (reply.StartsWith("[", StringComparison.Ordinal))
        {
            int closingBracket = reply.IndexOf(']');
            if (closingBracket < 0)
                return reply;

            emotionTag = reply.Substring(1, closingBracket - 1).Trim();
            contentStart = closingBracket + 1;
        }
        else
        {
            int lineEnd = reply.IndexOfAny(new[] { '\r', '\n' });
            if (lineEnd < 0)
                return reply;

            emotionTag = reply.Substring(0, lineEnd).Trim();
            contentStart = lineEnd;
        }

        int colonIndex = emotionTag.IndexOf(':');
        if (colonIndex < 0 ||
            !emotionTag.Substring(0, colonIndex).Trim().Equals("감정", StringComparison.Ordinal))
        {
            return reply;
        }

        string emotionName = emotionTag.Substring(colonIndex + 1).Trim();
        NPCEmotion parsedEmotion = emotionName switch
        {
            "공포" => NPCEmotion.Fear,
            "슬픔" => NPCEmotion.Sad,
            "기쁨" => NPCEmotion.Happy,
            "화남" => NPCEmotion.Angry,
            "기본" => NPCEmotion.Default,
            _ => (NPCEmotion)(-1)
        };

        if ((int)parsedEmotion < 0)
            return reply;

        emotion = parsedEmotion;
        return reply.Substring(contentStart).Trim();
    }

    private void ReportFailure(Exception exception, Action<string> onReply)
    {
        Exception error = exception?.GetBaseException();
        Debug.LogException(error ?? new Exception("LocalQwen request failed."), this);
        onReply?.Invoke("지금은 대답하기 어렵군.");
    }

    private void OnDisable()
    {
        ClearConversationContext();
    }

    private void OnApplicationQuit()
    {
        LocalQwen.Shutdown();
    }
}
