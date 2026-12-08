using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using GameEngineering.ImpactIntegration;
using UnityEngine;

[DisallowMultipleComponent]
[RequireComponent(typeof(NPCIdentity), typeof(NPCImpactRelay))]
public sealed class NPCMemoryStore : MonoBehaviour, INPCImpactReceiver
{
    private static readonly string[][] EventTopics =
    {
        new[] { "폭죽", "불꽃놀이", "펑 소리", "펑 하는", "펑 터", "폭발음" },
        new[] { "경적", "클랙슨", "빵 소리", "소음" },
        new[] { "공 충돌", "공 떨어", "공 던", "공이 부딪", "공이 떨어", "충돌", "쿵 소리" },
        new[] { "안내 방송", "마을 방송", "방송", "공지", "창고" },
        new[] { "다리", "통행 재개", "차단물" },
        new[] { "신호등", "교차로" }
    };

    private static readonly HashSet<string> GenericQueryWords = new()
    {
        "방금", "지금", "현재", "최근", "최근에", "아까", "전에", "이전에", "오늘", "어제",
        "무슨", "뭐가", "뭐야", "어떤", "무엇", "무엇을", "그거", "그게", "그건", "그때",
        "한번", "하나", "하나만", "하나를", "짧게", "말해", "말해줘", "알려줘", "설명해줘",
        "너는", "네가", "가장", "좋아하는", "싫어하는", "하고", "싶은", "했던", "있어",
        "있었어", "있었는지", "있는지", "일이", "일을", "어떻게", "했는지"
    };

    [Header("Storage")]
    [SerializeField, Min(1)] private int maxMemories = 100;

    [Header("Retrieval")]
    [SerializeField, Min(1)] private int defaultResultCount = 5;
    [SerializeField, Min(1)] private int cacheCapacity = 8;
    [SerializeField, Range(0f, 1f)] private float relevanceWeight = 0.5f;
    [SerializeField, Range(0f, 1f)] private float importanceWeight = 0.3f;
    [SerializeField, Range(0f, 1f)] private float recencyWeight = 0.2f;

    [Tooltip("최근에 무슨 일이 있었는지 묻는 질문의 사건 검색 범위(분)")]
    [SerializeField, Min(0f)] private float recentCandidateMinutes = 3f;

    [Header("Emotion Importance")]
    [Tooltip("Maximum importance added when the received emotion change reaches 100.")]
    [SerializeField, Range(0f, 1f)] private float maxEmotionImportanceBonus = 0.4f;

    [Header("Compression")]
    [SerializeField, Min(2)] private int compressionThreshold = 10;
    [SerializeField, Min(1)] private int compressionTargetCount = 8;
    [SerializeField, Min(2)] private int minimumCompressionCount = 3;
    [SerializeField, Min(2)] private int maximumCompressionCount = 5;
    [SerializeField, Range(0f, 1f)] private float compressionMaxImportance = 0.6f;
    [SerializeField, Min(0f)] private float compressionMinAgeMinutes = 5f;
    [SerializeField, Min(0)] private int protectedRecentCount = 3;

    [SerializeField] private List<NPCMemoryEntry> memories = new();

    private readonly Dictionary<string, List<NPCMemoryEntry>> retrievalCache = new();
    private readonly Queue<string> cacheOrder = new();
    private NPCIdentity identity;
    private NPCInteraction interaction;
    private Task<string> personaGenerationTask;
    private bool personaRefreshPending;
    private bool discardPersonaResult;
    private Task<NPCMemoryEntry> compressionTask;
    private readonly List<NPCMemoryEntry> compressionSourceMemories = new();
    private bool compressionPending;
    private float nextCompressionAttemptTime;
    private int memoryVersion;

    public IReadOnlyList<NPCMemoryEntry> Memories => memories;
    public int MemoryVersion => memoryVersion;
    internal string GeneratedPlayerImpression { get; private set; }
    internal string AuthoredCharacterPrompt { get; private set; }

    private void Awake()
    {
        identity = GetComponent<NPCIdentity>();
        interaction = GetComponent<NPCInteraction>();
        AuthoredCharacterPrompt = interaction != null ? interaction.CharacterPrompt : null;
    }

    private void OnEnable()
    {
        if (interaction != null)
            interaction.ConversationEnded += OnConversationEnded;
    }

    private void OnDisable()
    {
        if (interaction != null)
            interaction.ConversationEnded -= OnConversationEnded;
    }

    public void AddDialogue(string playerMessage, string npcReply, float sentiment = 0f)
    {
        StoreDialogue(playerMessage, npcReply, sentiment);
    }

    internal NPCMemoryEntry StoreDialogue(
        string playerMessage, string npcReply, float sentiment, float emotionChange = 0f)
    {
        if (string.IsNullOrWhiteSpace(playerMessage) || string.IsNullOrWhiteSpace(npcReply))
            return null;

        string content = $"플레이어: {CleanText(playerMessage)} / {identity.DisplayName}: {CleanText(npcReply)}";
        float baseImportance = ContainsImportantDialogueWord(playerMessage) ? 0.8f : 0.45f;

        var memory = new NPCMemoryEntry(
            NPCMemoryType.Dialogue,
            content,
            "player",
            0,
            CalculateImportanceFromEmotion(baseImportance, emotionChange),
            sentiment,
            ExtractTags(playerMessage));
        AddMemory(memory);
        return memory;
    }

    public void AddDialogueWithEmotionChange(
        string playerMessage,
        string npcReply,
        float sentiment,
        float emotionChange)
    {
        StoreDialogue(playerMessage, npcReply, sentiment, emotionChange);
    }

    public void AddEventWithEmotionChange(
        NPCMemoryType type,
        string content,
        string relatedEntityId,
        long eventId,
        float baseImportance,
        float sentiment,
        float emotionChange,
        Vector3? position = null)
    {
        if (string.IsNullOrWhiteSpace(content))
            return;
        if (eventId != 0 && ContainsEvent(eventId))
            return;

        string cleanedContent = CleanText(content);
        float importance = CalculateImportanceFromEmotion(baseImportance, emotionChange);

        AddMemory(new NPCMemoryEntry(
            type,
            cleanedContent,
            relatedEntityId,
            eventId,
            importance,
            sentiment,
            ExtractTags(cleanedContent),
            position));
    }

    public float CalculateImportanceFromEmotion(float baseImportance, float emotionChange)
    {
        float normalizedChange = Mathf.Clamp01(Mathf.Abs(emotionChange) / 100f);
        return Mathf.Clamp01(
            Mathf.Clamp01(baseImportance) +
            normalizedChange * maxEmotionImportanceBonus);
    }

    public void AddFact(
        string content,
        string relatedEntityId = "",
        float importance = 0.5f,
        float sentiment = 0f,
        long eventId = 0,
        Vector3? position = null)
    {
        AddEventWithEmotionChange(NPCMemoryType.Fact, content, relatedEntityId,
            eventId, importance, sentiment, 0f, position);
    }

    private void Update()
    {
        CompleteMemoryCompressionIfReady();
        CompletePersonaRefreshIfReady();
        TryStartDeferredWork();
    }

    public void ReceiveImpact(NPCHearingSensor.HeardImpact impact)
    {
        if (impact.EventId <= 0 || ContainsEvent(impact.EventId))
            return;

        string ownerName = impact.Impact.Owner != null
            ? impact.Impact.Owner.name
            : "알 수 없는 대상";
        string hitName = impact.Impact.HitCollider != null
            ? impact.Impact.HitCollider.name
            : "알 수 없는 물체";

        string content =
            $"{ownerName}이 던진 물체가 {hitName}에 충돌하는 소리를 " +
            $"{impact.Distance:0.0}m 거리에서 들었다.";

        float importance = Mathf.Clamp01(
            0.3f +
            impact.Impact.RelativeSpeed / 20f +
            impact.Impact.ImpulseMagnitude / 50f);

        AddMemory(new NPCMemoryEntry(
            NPCMemoryType.Impact,
            content,
            ownerName,
            impact.EventId,
            importance,
            -0.3f,
            ExtractTags($"충돌 소리 {ownerName} {hitName}"),
            impact.Position));
    }

    private void OnConversationEnded()
    {
        if (!Application.isPlaying || !isActiveAndEnabled || memories.Count == 0)
            return;

        personaRefreshPending = true;
        ScheduleCompressionIfNeeded();
    }

    private void StartPersonaRefresh()
    {
        personaRefreshPending = false;
        discardPersonaResult = false;
        var playerMemories = memories.FindAll(memory => memory != null &&
            (memory.Type == NPCMemoryType.PlayerAction ||
                (memory.Type == NPCMemoryType.Dialogue && GetPlayerText(memory).Length > 0)));
        if (playerMemories.Count > 0)
            personaGenerationTask = LocalQwen.GeneratePersonaAsync(playerMemories,
                QwenRequestContext.ForNpc(this, "플레이어에 대한 인상 정리"));
    }

    private void CompletePersonaRefreshIfReady()
    {
        if (personaGenerationTask == null || !personaGenerationTask.IsCompleted)
            return;

        Task<string> completedTask = personaGenerationTask;
        personaGenerationTask = null;

        if (completedTask.IsFaulted)
        {
            Exception error = completedTask.Exception?.GetBaseException();
            Debug.LogException(
                error ?? new Exception("NPC persona generation failed."),
                this);
        }
        else if (!completedTask.IsCanceled && !discardPersonaResult && interaction != null)
        {
            GeneratedPlayerImpression = completedTask.Result;
            interaction.SetCharacterPrompt(GeneratedPlayerImpression);
        }

    }

    private void TryStartDeferredWork()
    {
        if (!Application.isPlaying || !isActiveAndEnabled)
            return;
        if (interaction != null && interaction.IsTalking)
            return;
        if (compressionTask != null || personaGenerationTask != null)
            return;

        if (compressionPending && Time.unscaledTime >= nextCompressionAttemptTime)
        {
            if (TryStartMemoryCompression())
                return;

            nextCompressionAttemptTime = Time.unscaledTime + 5f;
        }

        if (personaRefreshPending && memories.Count > 0)
            StartPersonaRefresh();
    }

    private void ScheduleCompressionIfNeeded()
    {
        if (memories.Count > Mathf.Max(2, compressionThreshold))
            compressionPending = true;
    }

    private bool TryStartMemoryCompression()
    {
        List<NPCMemoryEntry> candidates = SelectCompressionCandidates();
        if (candidates.Count < Mathf.Max(2, minimumCompressionCount))
            return false;

        compressionSourceMemories.Clear();
        compressionSourceMemories.AddRange(candidates);

        compressionPending = false;
        compressionTask = CompressSelectedMemoriesAsync(candidates);
        return true;
    }

    private async Task<NPCMemoryEntry> CompressSelectedMemoriesAsync(
        IReadOnlyList<NPCMemoryEntry> selectedMemories)
    {
        var requestContext = QwenRequestContext.ForNpc(this, "오래된 대화 기억 압축");
        await LocalQwen.InitializeForRequestAsync(requestContext);
        return await LocalQwen.CompressMemoriesAsync(selectedMemories, requestContext);
    }

    private void CompleteMemoryCompressionIfReady()
    {
        if (compressionTask == null || !compressionTask.IsCompleted)
            return;
        if (interaction != null && interaction.IsTalking)
            return;

        Task<NPCMemoryEntry> completedTask = compressionTask;
        compressionTask = null;

        if (completedTask.IsFaulted)
        {
            Exception error = completedTask.Exception?.GetBaseException();
            Debug.LogException(
                error ?? new Exception("NPC memory compression failed."),
                this);
            compressionSourceMemories.Clear();
            return;
        }

        if (completedTask.IsCanceled || completedTask.Result == null || compressionSourceMemories.Count < 2 ||
            !compressionSourceMemories.TrueForAll(memories.Contains))
        {
            compressionSourceMemories.Clear();
            return;
        }

        memories.RemoveAll(compressionSourceMemories.Contains);
        AddMemory(completedTask.Result);
        compressionSourceMemories.Clear();
    }

    private List<NPCMemoryEntry> SelectCompressionCandidates()
    {
        int threshold = Mathf.Max(2, compressionThreshold);
        int target = Mathf.Clamp(compressionTargetCount, 1, threshold - 1);
        int minimum = Mathf.Max(2, minimumCompressionCount);
        int maximum = Mathf.Max(minimum, maximumCompressionCount);
        if (memories.Count <= threshold)
            return new List<NPCMemoryEntry>();

        var newest = new List<NPCMemoryEntry>();
        foreach (NPCMemoryEntry memory in memories)
        {
            if (memory != null)
                newest.Add(memory);
        }
        newest.Sort((left, right) => right.CreatedUtc.CompareTo(left.CreatedUtc));
        var protectedIds = new HashSet<string>();
        int protectCount = Mathf.Min(Mathf.Max(0, protectedRecentCount), newest.Count);
        for (int index = 0; index < protectCount; index++)
            protectedIds.Add(newest[index].MemoryId);

        DateTime now = DateTime.UtcNow;
        var eligible = new List<NPCMemoryEntry>();
        foreach (NPCMemoryEntry memory in memories)
        {
            if (memory == null || memory.Type != NPCMemoryType.Dialogue ||
                protectedIds.Contains(memory.MemoryId))
                continue;
            if (memory.Importance > compressionMaxImportance)
                continue;
            if ((now - memory.CreatedUtc).TotalMinutes < compressionMinAgeMinutes)
                continue;
            if (!IsRoutineDialogue(GetPlayerText(memory)))
                continue;
            eligible.Add(memory);
        }

        eligible.Sort((left, right) =>
        {
            int importanceComparison = left.Importance.CompareTo(right.Importance);
            return importanceComparison != 0
                ? importanceComparison
                : left.CreatedUtc.CompareTo(right.CreatedUtc);
        });

        int requiredInputCount = memories.Count - target + 1;
        int selectionCount = Mathf.Min(
            eligible.Count,
            Mathf.Clamp(requiredInputCount, minimum, maximum));
        if (selectionCount < minimum)
            return new List<NPCMemoryEntry>();

        return eligible.GetRange(0, selectionCount);
    }

    public IReadOnlyList<NPCMemoryEntry> Retrieve(string query, int maxResults = -1)
    {
        return Retrieve(query, maxResults, null);
    }

    internal IReadOnlyList<NPCMemoryEntry> Retrieve(
        string query, int maxResults, HashSet<string> excludedIds)
    {
        int resultCount = maxResults > 0 ? maxResults : defaultResultCount;
        string normalizedQuery = Normalize(query);
        DateTime now = DateTime.UtcNow;
        // Freshness affects eligibility and ranking even if no memory has changed.
        string cacheKey = excludedIds == null
            ? $"{memoryVersion}:{now.Ticks / (10 * TimeSpan.TicksPerSecond)}:{resultCount}:{normalizedQuery}"
            : null;
        if (cacheKey != null && retrievalCache.TryGetValue(cacheKey, out List<NPCMemoryEntry> cached))
            return cached;

        string[] queryTerms = Array.FindAll(Tokenize(normalizedQuery),
            term => term.Length >= 2 && !GenericQueryWords.Contains(term));
        int topics = GetEventTopics(normalizedQuery);
        bool soundQuestion = IsSoundQuestion(normalizedQuery);
        bool broadEventQuestion = IsBroadEventQuestion(normalizedQuery);
        bool recentQuestion = ContainsAny(normalizedQuery, "방금", "지금", "현재", "최근", "오늘");
        bool immediateQuestion = ContainsAny(normalizedQuery, "방금", "지금", "현재");
        bool importanceQuestion = ContainsAny(normalizedQuery, "가장 인상", "가장 중요", "가장 소중",
            "가장 놀", "제일 인상", "제일 중요", "제일 놀");
        bool asksAboutEvents = topics != 0 || soundQuestion || broadEventQuestion || importanceQuestion;
        float recentWindow = immediateQuestion ? Mathf.Min(1f, recentCandidateMinutes) : recentCandidateMinutes;

        Vector3 weights = new(relevanceWeight, importanceWeight, recencyWeight);
        if (importanceQuestion)
            weights = Vector3.Lerp(weights, new Vector3(0.25f, 0.65f, 0.1f), 0.75f);
        else if (recentQuestion && topics == 0)
            weights = Vector3.Lerp(weights, new Vector3(0.25f, 0.15f, 0.6f), 0.75f);
        else if (topics != 0 || queryTerms.Length > 0)
            weights = Vector3.Lerp(weights, new Vector3(0.75f, 0.15f, 0.1f), 0.5f);

        float totalWeight = weights.x + weights.y + weights.z;
        if (totalWeight > 0f)
            weights /= totalWeight;
        else
            weights = Vector3.right;

        var scored = new List<ScoredMemory>(memories.Count);

        foreach (NPCMemoryEntry memory in memories)
        {
            if (memory == null || (excludedIds != null && excludedIds.Contains(memory.MemoryId)))
                continue;

            bool eventMemory = memory.EventId != 0 || memory.Type == NPCMemoryType.PlayerAction;
            if (asksAboutEvents && !eventMemory)
                continue;

            double ageMinutes = Math.Max(0d, (now - memory.CreatedUtc).TotalMinutes);
            if (soundQuestion && immediateQuestion && ageMinutes > 1d)
                continue;
            if (topics == 0 && !importanceQuestion && (soundQuestion || broadEventQuestion) &&
                (immediateQuestion || !ContainsAny(normalizedQuery, "전에", "지난", "아까")) &&
                ageMinutes > recentWindow)
                continue;

            string searchable = GetSearchableText(memory);
            float relevance;
            if (topics != 0)
                relevance = (GetEventTopics(searchable) & topics) != 0 ? 1f : 0f;
            else if (soundQuestion)
                relevance = memory.Type == NPCMemoryType.Sound || memory.Type == NPCMemoryType.Impact ||
                    ContainsAny(searchable, "들었다", "안내 방송") ? 1f : 0f;
            else if (broadEventQuestion || importanceQuestion)
                relevance = 1f;
            else
                relevance = CalculateRelevance(searchable, normalizedQuery, queryTerms);

            if (relevance <= 0f)
                continue;

            float recency = recentQuestion && topics == 0
                ? 1f - Mathf.Clamp01((float)ageMinutes / Mathf.Max(0.01f, recentWindow))
                : Mathf.Exp(-(float)ageMinutes / 30f);
            float score =
                relevance * weights.x +
                memory.Importance * weights.y +
                recency * weights.z;

            scored.Add(new ScoredMemory(memory, score));
        }

        scored.Sort((left, right) =>
        {
            int byScore = right.Score.CompareTo(left.Score);
            return byScore != 0 ? byScore : right.Memory.CreatedUtc.CompareTo(left.Memory.CreatedUtc);
        });

        var results = new List<NPCMemoryEntry>(Mathf.Min(resultCount, scored.Count));
        for (int index = 0; index < scored.Count && index < resultCount; index++)
            results.Add(scored[index].Memory);

        if (cacheKey != null)
            AddCache(cacheKey, results);
        return results;
    }

    /// <summary>모든 기억을 지운다 (테스트·시연 초기화용).</summary>
    public void ClearMemories()
    {
        memories.Clear();
        compressionPending = false;
        compressionSourceMemories.Clear();
        personaRefreshPending = false;
        discardPersonaResult = true;
        if (interaction != null && interaction.CharacterPrompt == GeneratedPlayerImpression)
            interaction.SetCharacterPrompt(AuthoredCharacterPrompt);
        GeneratedPlayerImpression = null;
        memoryVersion++;
        ClearCache();
    }

    private void AddMemory(NPCMemoryEntry memory)
    {
        memories.Add(memory);
        TrimMemories();
        memoryVersion++;
        ClearCache();
        ScheduleCompressionIfNeeded();
    }

    private bool ContainsEvent(long eventId)
    {
        foreach (NPCMemoryEntry memory in memories)
        {
            if (memory.EventId == eventId)
                return true;
        }

        return false;
    }

    private void TrimMemories()
    {
        int limit = Mathf.Max(1, maxMemories);
        while (memories.Count > limit)
        {
            int removeIndex = 0;
            float lowestKeepScore = float.MaxValue;

            for (int index = 0; index < memories.Count; index++)
            {
                NPCMemoryEntry memory = memories[index];
                bool protectedMemory = memory.EventId != 0 ||
                    (memory.Type == NPCMemoryType.Dialogue && !IsRoutineDialogue(GetPlayerText(memory)));
                float keepScore = (protectedMemory ? 1f : 0f) +
                    memory.Importance * 0.7f + CalculateRecency(memory.CreatedUtc) * 0.3f;
                if (keepScore < lowestKeepScore)
                {
                    lowestKeepScore = keepScore;
                    removeIndex = index;
                }
            }

            memories.RemoveAt(removeIndex);
        }
    }

    private static float CalculateRelevance(
        string searchable,
        string normalizedQuery,
        string[] queryTokens)
    {
        if (queryTokens.Length == 0)
            return 0f;
        if (searchable.Contains(normalizedQuery))
            return 1f;

        int matches = 0;
        foreach (string token in queryTokens)
        {
            if (searchable.Contains(TrimQueryParticle(token)))
                matches++;
        }

        return matches / (float)queryTokens.Length;
    }

    private static string GetSearchableText(NPCMemoryEntry memory)
    {
        if (memory.Type == NPCMemoryType.Dialogue)
            return Normalize(GetPlayerText(memory));
        if (memory.Type == NPCMemoryType.DialogueSummary)
            return Normalize(string.Join(" ", memory.Tags));
        return Normalize(memory.Content + " " + string.Join(" ", memory.Tags));
    }

    internal static string GetPlayerText(NPCMemoryEntry memory)
    {
        const string prefix = "플레이어:";
        string content = memory.Content;
        int separator = content.IndexOf(" / ", StringComparison.Ordinal);
        return content.StartsWith(prefix, StringComparison.Ordinal) && separator > prefix.Length
            ? content.Substring(prefix.Length, separator - prefix.Length).Trim()
            : string.Empty;
    }

    private static bool IsRoutineDialogue(string playerText)
    {
        if (ContainsImportantDialogueWord(playerText))
            return false;
        string original = playerText.Trim();
        string text = original.TrimEnd('?', '!', '.', ' ');
        if (text.IndexOfAny(new[] { '.', '!', '?' }) >= 0)
            return false;
        if (text is "안녕" or "반가워" or "잘가" or "잘 가" or "고마워")
            return true;
        bool asksQuestion = original.EndsWith("?") || text.EndsWith("말해줘") || text.EndsWith("설명해줘");
        return asksQuestion && ContainsAny(text, "지금 기분", "짧게 인사해", "오늘 무엇을 했", "주변 상황을",
                "좋아하는 것을", "좋아하는 음식", "싫어하는 것을", "지금 가장 하고 싶은");
    }

    internal static bool UsesSoundContext(string question)
    {
        string query = Normalize(question);
        int topics = GetEventTopics(query);
        return (topics & 0b1111) != 0 || IsSoundQuestion(query) ||
            (topics == 0 && IsBroadEventQuestion(query));
    }

    internal static bool MatchesSoundTopic(string question, string soundDescription)
    {
        int topics = GetEventTopics(Normalize(question));
        return topics == 0 || (topics & GetEventTopics(Normalize(soundDescription))) != 0;
    }

    private static int GetEventTopics(string text)
    {
        int result = 0;
        for (int index = 0; index < EventTopics.Length; index++)
        {
            if (ContainsAny(text, EventTopics[index]))
                result |= 1 << index;
        }
        return result;
    }

    private static bool IsSoundQuestion(string text)
    {
        return ContainsAny(text, "소리", "들리는", "들었", "들은", "들린") &&
            !ContainsAny(text, "네 말", "내 말", "이야기를 들었");
    }

    private static bool IsBroadEventQuestion(string text)
    {
        return ContainsAny(text, "무슨 일", "어떤 일이", "일이 있었", "일이 일어", "기억나는 일",
            "놀랐던 일", "주변 상황");
    }

    private static bool ContainsAny(string text, params string[] terms)
    {
        foreach (string term in terms)
        {
            if (text.Contains(term, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    private static string TrimQueryParticle(string token)
    {
        if (token.Length > 2 && "은는이가는을를의에과와도".IndexOf(token[token.Length - 1]) >= 0)
            return token.Substring(0, token.Length - 1);
        return token;
    }

    private static float CalculateRecency(DateTime createdUtc)
    {
        double ageMinutes = Math.Max(0.0, (DateTime.UtcNow - createdUtc).TotalMinutes);
        return Mathf.Exp(-(float)ageMinutes / 30f);
    }

    private void AddCache(string key, List<NPCMemoryEntry> results)
    {
        int limit = Mathf.Max(1, cacheCapacity);
        while (cacheOrder.Count >= limit)
        {
            string oldestKey = cacheOrder.Dequeue();
            retrievalCache.Remove(oldestKey);
        }

        retrievalCache[key] = results;
        cacheOrder.Enqueue(key);
    }

    private void ClearCache()
    {
        retrievalCache.Clear();
        cacheOrder.Clear();
    }

    private static string CleanText(string value)
    {
        return string.IsNullOrWhiteSpace(value)
            ? string.Empty
            : value.Replace('\r', ' ').Replace('\n', ' ').Trim();
    }

    private static string Normalize(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        var builder = new StringBuilder(value.Length);
        bool previousWasSpace = false;
        foreach (char character in value.ToLowerInvariant())
        {
            char normalized = char.IsLetterOrDigit(character) ? character : ' ';
            if (normalized == ' ')
            {
                if (previousWasSpace)
                    continue;
                previousWasSpace = true;
            }
            else
            {
                previousWasSpace = false;
            }

            builder.Append(normalized);
        }

        return builder.ToString().Trim();
    }

    private static string[] Tokenize(string value)
    {
        return string.IsNullOrWhiteSpace(value)
            ? Array.Empty<string>()
            : value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    }

    internal static string[] ExtractTags(string value)
    {
        string[] tokens = Tokenize(Normalize(value));
        var tags = new List<string>(8);

        foreach (string token in tokens)
        {
            if (token.Length < 2 || tags.Contains(token))
                continue;

            tags.Add(token);
            if (tags.Count >= 8)
                break;
        }

        return tags.ToArray();
    }

    private static bool ContainsImportantDialogueWord(string content)
    {
        return content.Contains("이름", StringComparison.Ordinal) ||
               content.Contains("약속", StringComparison.Ordinal) ||
               content.Contains("기억", StringComparison.Ordinal) ||
               content.Contains("비밀", StringComparison.Ordinal);
    }

    private readonly struct ScoredMemory
    {
        public readonly NPCMemoryEntry Memory;
        public readonly float Score;

        public ScoredMemory(NPCMemoryEntry memory, float score)
        {
            Memory = memory;
            Score = score;
        }
    }
}
