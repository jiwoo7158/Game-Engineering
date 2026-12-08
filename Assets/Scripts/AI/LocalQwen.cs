using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

public static class LocalQwen
{
    public enum DeviceMode
    {
        Auto,
        CPU,
        GPU
    }

    public enum Backend
    {
        Auto,
        Vulkan,
        CUDA
    }

    private const string ModelName = "Qwen3-4B-Q4_K_M";
    public const string ModelFileName = ModelName + ".gguf";
    public const int ModelFileCount = 2;

    private const int ContextSize = 2048;
    private const int OutputBufferSize = 1024 * 1024;
    public const float ActionDecisionIntervalSeconds = 10f;
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static bool initialized;
    private static string runtimeInfo;
    private static TaskCompletionSource<bool> startupSelection;

    internal sealed class ContextLimitException : InvalidOperationException
    {
        internal ContextLimitException(string message) : base(message) { }
    }

    public static Task InitializeAsync()
    {
        return InitializeAsync(DeviceMode.Auto, Backend.Auto, -1, true);
    }

    internal static TaskCompletionSource<bool> DeferStartup()
    {
        if (Volatile.Read(ref initialized))
            return null;

        var selection = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Volatile.Write(ref startupSelection, selection);
        return selection;
    }

    internal static async Task LoadConfiguredModelAsync(TaskCompletionSource<bool> selection,
        DeviceMode deviceMode, Backend backend, int gpuLayerCount, bool fallbackToCPU)
    {
        if (selection == null || selection != Volatile.Read(ref startupSelection))
            throw new InvalidOperationException("The model setup is no longer active.");

        await InitializeCoreAsync(deviceMode, backend, gpuLayerCount, fallbackToCPU).ConfigureAwait(false);
        selection.TrySetResult(true);
    }

    internal static void ReleaseStartup(TaskCompletionSource<bool> selection)
    {
        if (selection != null && Interlocked.CompareExchange(ref startupSelection, null, selection) == selection)
            selection.TrySetCanceled();
    }

    internal static async Task InitializeForRequestAsync(QwenRequestContext request)
    {
        long id = QwenDiagnostics.Enqueue(request);
        try
        {
            await InitializeAsync();
        }
        catch
        {
            QwenDiagnostics.Complete(id, failed: true);
            throw;
        }
    }

    public static async Task InitializeAsync(
        DeviceMode deviceMode,
        Backend preferredBackend,
        int gpuLayerCount,
        bool fallbackToCPU)
    {
        var selection = Volatile.Read(ref startupSelection);
        if (selection != null)
            await selection.Task.ConfigureAwait(false);

        await InitializeCoreAsync(deviceMode, preferredBackend, gpuLayerCount, fallbackToCPU).ConfigureAwait(false);
    }

    private static async Task InitializeCoreAsync(
        DeviceMode deviceMode,
        Backend preferredBackend,
        int gpuLayerCount,
        bool fallbackToCPU)
    {
        if (gpuLayerCount < -1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(gpuLayerCount),
                "GPU layer count must be -1 (all), 0 (CPU), or a positive number.");
        }

        await Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (initialized)
            {
                QwenDiagnostics.SetModel(QwenDiagnostics.ModelState.Ready, runtimeInfo);
                AIMetricsRecorder.NotifyModelInitialized();
                return;
            }

            QwenDiagnostics.SetModel(QwenDiagnostics.ModelState.Loading);
            string modelPath = GetModelPath();
            if (!File.Exists(modelPath))
            {
                throw new FileNotFoundException("Qwen GGUF model was not found.", modelPath);
            }

            int threadCount = Math.Max(1, SystemInfo.processorCount);
            string backendDirectory = GetNativePluginDirectory();
            int result = await Task.Run(() => Native.qwen_initialize(
                    modelPath,
                    backendDirectory,
                    ContextSize,
                    threadCount,
                    (int)deviceMode,
                    (int)preferredBackend,
                    gpuLayerCount,
                    fallbackToCPU ? 1 : 0))
                .ConfigureAwait(false);
            if (result != 0)
            {
                throw new InvalidOperationException(GetNativeError("Failed to initialize LocalQwen."));
            }

            runtimeInfo = GetNativeString(Native.qwen_get_runtime_info(), "Unknown backend");
            Volatile.Write(ref initialized, true);
            QwenDiagnostics.SetModel(QwenDiagnostics.ModelState.Ready, runtimeInfo);
            Debug.Log($"LocalQwen initialized: {runtimeInfo}");
            AIMetricsRecorder.NotifyModelInitialized();
        }
        catch
        {
            QwenDiagnostics.SetModel(QwenDiagnostics.ModelState.Failed);
            throw;
        }
        finally
        {
            Gate.Release();
        }
    }

    public static async Task<string> GenerateAsync(
        string systemPrompt,
        string characterPrompt,
        string userPrompt,
        int maxTokens = 128,
        QwenRequestContext requestContext = null)
    {
        if (string.IsNullOrWhiteSpace(userPrompt))
        {
            QwenDiagnostics.CancelWait(requestContext?.RequestId ?? 0);
            throw new ArgumentException("User prompt cannot be empty.", nameof(userPrompt));
        }
        if (maxTokens <= 0)
        {
            QwenDiagnostics.CancelWait(requestContext?.RequestId ?? 0);
            throw new ArgumentOutOfRangeException(nameof(maxTokens), "maxTokens must be greater than zero.");
        }

        long diagnosticsId = QwenDiagnostics.Enqueue(requestContext);
        await Gate.WaitAsync().ConfigureAwait(false);
        int requestId = 0;
        bool succeeded = false;
        try
        {
            if (!initialized)
            {
                throw new InvalidOperationException("Call LocalQwen.InitializeAsync() before GenerateAsync().");
            }

            requestId = AIMetricsRecorder.BeginRequest();

            (string Response, int PromptTokens, int GeneratedTokens) generation = await Task.Run(() =>
            {
                byte[] output = new byte[OutputBufferSize];
                string formattedSystemPrompt = CombineSystemAndCharacterPrompt(systemPrompt, characterPrompt);
                int byteCount, promptTokens, generatedTokens;
                QwenDiagnostics.Start(diagnosticsId);
                try
                {
                    byteCount = Native.qwen_generate(formattedSystemPrompt, userPrompt, maxTokens,
                        output, output.Length, out promptTokens, out generatedTokens);
                }
                finally
                {
                    QwenDiagnostics.StopTiming(diagnosticsId);
                }
                if (byteCount < 0)
                {
                    string error = GetNativeError("LocalQwen generation failed.");
                    // qwen_generate returns -9 when the tokenized prompt and answer exceed n_ctx.
                    if (byteCount == -9)
                        throw new ContextLimitException(error);
                    throw new InvalidOperationException(error);
                }

                return (
                    Encoding.UTF8.GetString(output, 0, byteCount),
                    promptTokens,
                    generatedTokens);
            }).ConfigureAwait(false);

            if (requestId != 0)
            {
                AIMetricsRecorder.EndRequest(
                    requestId,
                    true,
                    generation.PromptTokens,
                    generation.GeneratedTokens,
                    null);
            }

            succeeded = true;
            return generation.Response;
        }
        catch (Exception exception)
        {
            if (requestId != 0)
            {
                AIMetricsRecorder.EndRequest(
                    requestId,
                    false,
                    0,
                    0,
                    exception.GetBaseException().Message);
            }
            throw;
        }
        finally
        {
            QwenDiagnostics.Complete(diagnosticsId, !succeeded);
            Gate.Release();
        }
    }

    public static async Task<NPCMemoryEntry> CompressMemoriesAsync(
        IReadOnlyList<NPCMemoryEntry> memories, QwenRequestContext requestContext = null)
    {
        List<NPCMemoryEntry> validMemories = GetValidMemories(memories);
        string response = await GenerateAsync(
            "NPC의 이전 대화에서 실제로 나눈 주제와 발언만 한 문장으로 요약한다. " +
            "NPC가 답변에서 생성한 내용은 과거 발언으로 다루고, 실제 사건이나 확인된 사실로 바꾸지 않는다. " +
            "입력에 없는 내용이나 모순을 해결하기 위한 추측을 추가하지 않는다. 제목 없이 한국어로 답한다.",
            string.Empty,
            BuildMemoryPrompt(validMemories, false),
            128, requestContext).ConfigureAwait(false);

        string content = response.Trim();
        if (content.Length == 0 || content.Length > 320 || content.IndexOfAny(new[] { '\r', '\n' }) >= 0)
        {
            throw new InvalidOperationException("Qwen did not return a short, single-line memory summary.");
        }

        DateTime latestSourceTime = validMemories[0].CreatedUtc;
        foreach (NPCMemoryEntry memory in validMemories)
            if (memory.CreatedUtc > latestSourceTime)
                latestSourceTime = memory.CreatedUtc;

        return new NPCMemoryEntry(
            NPCMemoryType.DialogueSummary,
            content,
            GetRelatedEntityId(validMemories),
            0,
            GetAverageImportance(validMemories),
            GetAverageSentiment(validMemories),
            GetCombinedTags(validMemories),
            createdUtc: latestSourceTime);
    }

    public static async Task<string> GeneratePersonaAsync(
        IReadOnlyList<NPCMemoryEntry> memories, QwenRequestContext requestContext = null)
    {
        List<NPCMemoryEntry> validMemories = GetValidMemories(memories);
        validMemories.Sort((left, right) => right.Importance.CompareTo(left.Importance));

        string response = await GenerateAsync(
            "너는 게임 NPC가 기억을 바탕으로 상대 인물을 어떻게 인식하는지 정리한다. " +
            "플레이어의 발화나 직접 관측한 행동을 근거로 추정한다. 질문은 그 질문을 했다는 정보로만 해석한다. " +
            "중요도가 높은 기억을 더 강하게 반영하고, 확인되지 않은 사실은 만들지 않는다. " +
            "설명이나 제목 없이 상대 인물에 대한 페르소나를 한국어 한 문장으로만 출력한다.",
            string.Empty,
            BuildMemoryPrompt(validMemories, true),
            96, requestContext).ConfigureAwait(false);

        string persona = response.Trim();
        if (persona.Length == 0)
        {
            throw new InvalidOperationException("Qwen returned an empty persona.");
        }

        return persona;
    }

    public static async Task<NPCAIActionDecision> DecideActionAsync(
        IReadOnlyList<NPCMemoryEntry> memories,
        NPCEmotionValues emotions,
        string characterPrompt = "",
        string situation = "",
        IReadOnlyList<NPCAIActionType> allowedActions = null,
        QwenRequestContext requestContext = null)
    {
        if (emotions == null)
        {
            throw new ArgumentNullException(nameof(emotions));
        }

        List<NPCMemoryEntry> validMemories = GetValidMemories(memories, false);
        if (allowedActions == null || allowedActions.Count == 0)
            allowedActions = NPCAIActionDecision.DefaultActions;
        var actions = new string[allowedActions.Count];
        bool isGreetingDecision = false;
        for (int index = 0; index < actions.Length; index++)
        {
            actions[index] = NPCAIActionDecision.GetActionLabel(allowedActions[index]);
            if (allowedActions[index] is NPCAIActionType.GreetPlayerInPlace or NPCAIActionType.ApproachPlayerAndTalk)
                isGreetingDecision = true;
        }

        string currentSituation = string.IsNullOrWhiteSpace(situation)
            ? "순찰 중이다. 새로 인지한 사건은 없다."
            : situation;
        string actionGuidance = isGreetingDecision
            ? "인사가 자연스러우면 허용된 인사 행동을 고른다. 인사를 고르면 표현=말하기로 하고 상대에게 직접 건네는 인사를 쓴다. "
            : "하던 일과 새 관측을 비교해 목적을 고른다. 사건이 위험하면 가능한 선택지 중 물러나기를 우선한다. ";
        string response = await GenerateAsync(
            "너는 게임 NPC다. 현재 상황과 감정에 어울리는 행동 목적 하나를 선택한다. " +
            actionGuidance +
            "직접 인지하지 않은 사실이나 아직 끝내지 않은 행동을 단정하지 않는다. " +
            "표현할 필요가 없으면 표현=없음과 빈 문구를 쓴다. 생각은 속말, 말하기는 자연스러운 대사 한 문장으로 쓴다. " +
            "첫 줄은 감정=기본|공포|슬픔|기쁨|화남 중 하나, " +
            $"둘째 줄은 행동={string.Join("|", actions)} 중 하나, " +
            "셋째 줄은 표현=없음|생각|말하기 중 하나, 넷째 줄은 문구=, 다섯째 줄은 이유=로 출력한다.",
            characterPrompt,
            BuildSituationPrompt(validMemories, emotions, null, actionDecision: true) + "\n현재 상황: " + currentSituation.Trim(),
            128, requestContext).ConfigureAwait(false);

        try
        {
            return ParseActionDecision(response);
        }
        catch (FormatException)
        {
            QwenDiagnostics.ReportOutcome(requestContext?.RequestId ?? 0, "행동 응답 해석 실패", failed: true);
            throw;
        }
    }

    public static async Task<string> GenerateThoughtAsync(
        IReadOnlyList<NPCMemoryEntry> memories,
        NPCEmotionValues emotions,
        string currentAction = "",
        string characterPrompt = "",
        QwenRequestContext requestContext = null)
    {
        if (emotions == null)
        {
            throw new ArgumentNullException(nameof(emotions));
        }

        List<NPCMemoryEntry> validMemories = GetValidMemories(memories, false);
        string response = await GenerateAsync(
            "너는 게임 NPC의 머릿속 생각을 만든다. " +
            "현재 감정, 기억, 수행 중인 행동만 참고하고 기억에 없는 사실은 만들지 않는다. " +
            "UI에 표시할 수 있도록 설명이나 따옴표 없이 짧은 한국어 한 문장만 출력한다.",
            characterPrompt,
            BuildSituationPrompt(validMemories, emotions, currentAction),
            64, requestContext).ConfigureAwait(false);

        string thought = CleanPromptText(response);
        if (thought.Length == 0)
        {
            throw new InvalidOperationException("Qwen returned an empty thought.");
        }

        return thought;
    }

    public static void Shutdown()
    {
        Gate.Wait();
        try
        {
            if (!initialized)
            {
                return;
            }

            Native.qwen_shutdown();
            Volatile.Write(ref initialized, false);
            runtimeInfo = null;
            QwenDiagnostics.SetModel(QwenDiagnostics.ModelState.Unloaded);
        }
        finally
        {
            Gate.Release();
        }
    }

    public static string GetModelFileName(int part)
    {
        return ModelFileCount == 1
            ? ModelFileName
            : FormattableString.Invariant($"{ModelName}-{part:D5}-of-{ModelFileCount:D5}.gguf");
    }

    private static string GetModelPath()
    {
        string fileName = GetModelFileName(1);
#if UNITY_EDITOR
        return Path.GetFullPath(Path.Combine(Application.dataPath, "AI", "Qwen", fileName));
#else
        return Path.GetFullPath(Path.Combine(Application.dataPath, "..", "AI", "Qwen", fileName));
#endif
    }

    private static string CombineSystemAndCharacterPrompt(
        string systemPrompt,
        string characterPrompt)
    {
        string system = systemPrompt?.Trim() ?? string.Empty;
        string character = characterPrompt?.Trim() ?? string.Empty;

        if (character.Length == 0)
        {
            return system;
        }
        if (system.Length == 0)
        {
            return character;
        }

        return system + "\n\n[캐릭터 페르소나]\n" + character;
    }

    private static List<NPCMemoryEntry> GetValidMemories(
        IReadOnlyList<NPCMemoryEntry> memories,
        bool requireMemory = true)
    {
        if (memories == null)
        {
            throw new ArgumentNullException(nameof(memories));
        }

        var validMemories = new List<NPCMemoryEntry>(memories.Count);
        for (int index = 0; index < memories.Count; index++)
        {
            if (memories[index] != null)
            {
                validMemories.Add(memories[index]);
            }
        }

        if (requireMemory && validMemories.Count == 0)
        {
            throw new ArgumentException("At least one memory is required.", nameof(memories));
        }

        return validMemories;
    }

    private static string BuildMemoryPrompt(
        IReadOnlyList<NPCMemoryEntry> memories,
        bool includeImportanceInstruction)
    {
        var builder = new StringBuilder();
        builder.Append(includeImportanceInstruction
            ? "다음 기억 전체를 중요도 순서대로 참고해 상대 인물을 한 문장으로 정리해."
            : "다음 기억들을 하나의 짧은 기억으로 압축해.");

        for (int index = 0; index < memories.Count; index++)
        {
            NPCMemoryEntry memory = memories[index];
            builder.Append("\n")
                .Append(index + 1)
                .Append(". [유형:")
                .Append(memory.Type)
                .Append(", 대상:")
                .Append(memory.RelatedEntityId)
                .Append(", 중요도:")
                .Append(memory.Importance.ToString("0.00"))
                .Append(", 감정:")
                .Append(memory.Sentiment.ToString("0.00"))
                .Append("] ")
                .Append(CleanPromptText(includeImportanceInstruction && memory.Type == NPCMemoryType.Dialogue
                    ? NPCMemoryStore.GetPlayerText(memory)
                    : memory.Content));

            if (!includeImportanceInstruction && memory.Tags.Count > 0)
            {
                builder.Append(" / 태그:");
                for (int tagIndex = 0; tagIndex < memory.Tags.Count; tagIndex++)
                {
                    if (tagIndex > 0)
                    {
                        builder.Append(',');
                    }
                    builder.Append(memory.Tags[tagIndex]);
                }
            }
        }

        return builder.ToString();
    }

    private static string BuildSituationPrompt(
        IReadOnlyList<NPCMemoryEntry> memories,
        NPCEmotionValues emotions,
        string currentAction,
        bool actionDecision = false)
    {
        var builder = new StringBuilder();
        builder.Append("현재 감정 수치(0~100): ")
            .Append("공포=").Append(emotions.Fear.ToString("0.0"))
            .Append(", 슬픔=").Append(emotions.Sadness.ToString("0.0"))
            .Append(", 기쁨=").Append(emotions.Happiness.ToString("0.0"))
            .Append(", 화남=").Append(emotions.Anger.ToString("0.0"));

        if (!string.IsNullOrWhiteSpace(currentAction))
        {
            builder.Append("\n현재 행동: ").Append(CleanPromptText(currentAction));
        }

        builder.Append("\n관련 기억:");
        for (int index = 0; index < memories.Count; index++)
        {
            NPCMemoryEntry memory = memories[index];
            string content = CleanPromptText(actionDecision && memory.Type == NPCMemoryType.Dialogue
                ? NPCMemoryStore.GetPlayerText(memory) : memory.Content);
            if (actionDecision && content.Length > 180)
                content = content.Substring(0, 180);
            builder.Append("\n- [")
                .Append(actionDecision && memory.Type == NPCMemoryType.Dialogue ? "과거 플레이어 발언, " : "")
                .Append("중요도:")
                .Append(memory.Importance.ToString("0.00"))
                .Append(", 감정:")
                .Append(memory.Sentiment.ToString("0.00"))
                .Append("] ")
                .Append(content);
        }

        return builder.ToString();
    }

    private static NPCAIActionDecision ParseActionDecision(string response)
    {
        NPCEmotion? emotion = null;
        NPCAIActionType? action = null;
        string reason = string.Empty;
        NPCAIExpression expression = NPCAIExpression.None;
        string spokenLine = string.Empty;
        string[] lines = (response ?? string.Empty).Split(
            new[] { '\r', '\n' },
            StringSplitOptions.RemoveEmptyEntries);

        foreach (string rawLine in lines)
        {
            string line = rawLine.Trim();
            if (line.StartsWith("감정=", StringComparison.Ordinal))
            {
                emotion = ParseDecisionEmotion(line.Substring(3).Trim());
            }
            else if (line.StartsWith("행동=", StringComparison.Ordinal))
            {
                action = ParseDecisionAction(line.Substring(3).Trim());
            }
            else if (line.StartsWith("이유=", StringComparison.Ordinal))
            {
                reason = line.Substring(3).Trim();
            }
            else if (line.StartsWith("표현=", StringComparison.Ordinal))
            {
                expression = line.Substring(3).Trim() switch
                {
                    "생각" => NPCAIExpression.Thought,
                    "말하기" => NPCAIExpression.Speech,
                    _ => NPCAIExpression.None
                };
            }
            else if (line.StartsWith("문구=", StringComparison.Ordinal))
            {
                spokenLine = line.Substring(3).Trim().Trim('"', '“', '”');
            }
        }

        if (!emotion.HasValue || !action.HasValue)
        {
            throw new FormatException(
                "Qwen action response did not contain a valid emotion and action. " +
                $"Response: {CleanPromptText(response)}");
        }

        return new NPCAIActionDecision(emotion.Value, action.Value, reason, expression, spokenLine);
    }

    private static NPCEmotion? ParseDecisionEmotion(string value)
    {
        return value switch
        {
            "기본" => NPCEmotion.Default,
            "공포" => NPCEmotion.Fear,
            "슬픔" => NPCEmotion.Sad,
            "기쁨" => NPCEmotion.Happy,
            "화남" => NPCEmotion.Angry,
            _ => null
        };
    }

    private static NPCAIActionType? ParseDecisionAction(string value)
    {
        return value switch
        {
            "대기" => NPCAIActionType.Idle,
            "사건에 접근" => NPCAIActionType.WalkTowardEvent,
            "사건에서 멀어짐" => NPCAIActionType.WalkAwayFromEvent,
            "제자리 말하기" => NPCAIActionType.TalkInPlace,
            "순찰 계속" => NPCAIActionType.Patrol,
            "주변 둘러보기" => NPCAIActionType.Explore,
            "플레이어 바라보기" => NPCAIActionType.ObservePlayer,
            "제자리에서 사건 방향 바라보기" => NPCAIActionType.ObserveEvent,
            "제자리에서 플레이어에게 인사" => NPCAIActionType.GreetPlayerInPlace,
            "플레이어에게 다가가 인사" => NPCAIActionType.ApproachPlayerAndTalk,
            "플레이어에게 인사" => NPCAIActionType.ApproachPlayerAndTalk,
            "플레이어에게 접근 후 말하기" => NPCAIActionType.ApproachPlayerAndTalk,
            "잠시 멈춰 주변 살피기" => NPCAIActionType.LookAround,
            "관찰 지점으로 가서 확인" => NPCAIActionType.InspectEventFromNearby,
            "물러난 뒤 사건 확인" => NPCAIActionType.RetreatAndObserve,
            "잠깐 멈춰 방송 듣기" => NPCAIActionType.ListenToBroadcast,
            _ => null
        };
    }

    private static string CleanPromptText(string value)
    {
        return string.IsNullOrWhiteSpace(value)
            ? string.Empty
            : value.Replace('\r', ' ').Replace('\n', ' ').Trim();
    }

    private static string GetRelatedEntityId(IReadOnlyList<NPCMemoryEntry> memories)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        string mostFrequent = string.Empty;
        int highestCount = 0;

        foreach (NPCMemoryEntry memory in memories)
        {
            string entityId = memory.RelatedEntityId;
            if (string.IsNullOrWhiteSpace(entityId))
            {
                continue;
            }

            counts.TryGetValue(entityId, out int count);
            count++;
            counts[entityId] = count;
            if (count > highestCount)
            {
                highestCount = count;
                mostFrequent = entityId;
            }
        }

        return mostFrequent;
    }

    private static float GetAverageImportance(IReadOnlyList<NPCMemoryEntry> memories)
    {
        float total = 0f;
        foreach (NPCMemoryEntry memory in memories)
        {
            total += memory.Importance;
        }
        return total / memories.Count;
    }

    private static float GetAverageSentiment(IReadOnlyList<NPCMemoryEntry> memories)
    {
        float total = 0f;
        foreach (NPCMemoryEntry memory in memories)
        {
            total += memory.Sentiment;
        }
        return total / memories.Count;
    }

    private static string[] GetCombinedTags(IReadOnlyList<NPCMemoryEntry> memories)
    {
        var tags = new List<string>(8);
        foreach (NPCMemoryEntry memory in memories)
        {
            IReadOnlyList<string> sourceTags = memory.Type == NPCMemoryType.Dialogue
                ? NPCMemoryStore.ExtractTags(NPCMemoryStore.GetPlayerText(memory))
                : memory.Tags;
            foreach (string tag in sourceTags)
            {
                if (string.IsNullOrWhiteSpace(tag) || tags.Contains(tag))
                {
                    continue;
                }

                tags.Add(tag);
                if (tags.Count == 8)
                {
                    return tags.ToArray();
                }
            }
        }

        return tags.ToArray();
    }

    private static string GetNativePluginDirectory()
    {
#if UNITY_EDITOR
        return Path.GetFullPath(Path.Combine(Application.dataPath, "AI", "Qwen", "Plugins", "x86_64"));
#else
        return Path.GetFullPath(Path.Combine(Application.dataPath, "Plugins", "x86_64"));
#endif
    }

    private static string GetNativeError(string fallback)
    {
        return GetNativeString(Native.qwen_get_last_error(), fallback);
    }

    private static string GetNativeString(IntPtr pointer, string fallback)
    {
        if (pointer == IntPtr.Zero)
        {
            return fallback;
        }

        int length = 0;
        while (Marshal.ReadByte(pointer, length) != 0)
        {
            length++;
        }

        if (length == 0)
        {
            return fallback;
        }

        byte[] bytes = new byte[length];
        Marshal.Copy(pointer, bytes, 0, length);
        return Encoding.UTF8.GetString(bytes);
    }

    private static class Native
    {
        [DllImport("LocalQwen", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int qwen_initialize(
            [MarshalAs(UnmanagedType.LPUTF8Str)] string modelPath,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string backendDirectory,
            int contextSize,
            int threadCount,
            int deviceMode,
            int preferredBackend,
            int gpuLayerCount,
            int fallbackToCPU);

        [DllImport("LocalQwen", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int qwen_generate(
            [MarshalAs(UnmanagedType.LPUTF8Str)] string systemPrompt,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string userPrompt,
            int maxTokens,
            [Out] byte[] output,
            int outputCapacity,
            out int promptTokens,
            out int generatedTokens);

        [DllImport("LocalQwen", CallingConvention = CallingConvention.Cdecl)]
        internal static extern void qwen_shutdown();

        [DllImport("LocalQwen", CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr qwen_get_last_error();

        [DllImport("LocalQwen", CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr qwen_get_runtime_info();
    }
}
