using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using GameEngineering.Perception.AudioSaliency;
using GameEngineering.Perception.AudioSaliency.Integration;
using NPCLevel = INPCLevelBehaviour.NPCLevel;

[DisallowMultipleComponent]
public sealed class PlayerDistanceLevelController : MonoBehaviour
{
    // Preserve existing scene fields and debug zones.
    public float level1Radius = 15f;
    public float level2Radius = 10f;
    public float level3Radius = 5f;
    [SerializeField] private NPCDistanceZone level1Zone;
    [SerializeField] private NPCDistanceZone level2Zone;
    [SerializeField] private NPCDistanceZone level3Zone;

    // Preserve existing serialized values; append the budgeted comparison mode.
    public enum SelectionMode { DistanceOnly = 0, DistanceCharacterEvent = 1, DistanceOnlyBudgeted = 2 }
    [Header("Selection (opt in to the new policy)")]
    [SerializeField] private SelectionMode selectionMode = SelectionMode.DistanceOnly;
    [SerializeField, Min(0.05f)] private float evaluationInterval = 0.25f;
    [SerializeField, Min(0.1f)] private float npcRefreshInterval = 2f;
    [SerializeField, Min(0.1f)] private float distanceScoreRange = 20f;
    [SerializeField, Range(0f, 1f)] private float defaultCharacterImportance = 0.2f;
    [SerializeField, Min(0f)] private float distanceWeight = 0.55f;
    [SerializeField, Min(0f)] private float characterWeight = 0.25f;
    [SerializeField, Min(0f)] private float eventWeight = 0.2f;
    [Header("Level 2 budget (bounded distance always uses this cap)")]
    [SerializeField] private bool limitLevel2Count = true;
    [SerializeField, Min(0)] private int maxLevel2NPCs = 2;
    [SerializeField] private int allocatedLevel2Count;
    [SerializeField] private int conversationCount;
    [Header("Level 2 thresholds")]
    [SerializeField, Range(0.01f, 1f)] private float promoteThreshold = 0.5f;
    [SerializeField, Range(0.01f, 1f)] private float demoteThreshold = 0.35f;
    [SerializeField, Range(0.01f, 1f)] private float eventPromoteThreshold = 0.4f;
    [SerializeField, Range(0.01f, 1f)] private float eventDemoteThreshold = 0.25f;
    [SerializeField, Min(0f)] private float minimumLevel2Seconds = 2f;
    [Header("Perceived event priority (not memory storage)")]
    [SerializeField, Min(0.1f)] private float eventDecaySeconds = 3f;
    [SerializeField, Min(0.1f)] private float eventLifetime = 10f;
    [SerializeField] private bool logTransitions = true;

    [Serializable]
    public sealed class Decision
    {
        public string npcId;
        public string npcName;
        public string role;
        public float distanceMetres;
        public float distanceScore;
        public float characterImportance;
        public float eventImportance;
        public long eventId;
        public float totalScore;
        public float allocationPriority;
        public NPCLevel distanceLevel;
        public NPCLevel requestedLevel;
        public NPCLevel processingLevel;
        public bool budgetDeferred;
        public NPCLevel actualLevel;
        public string reason;
        [NonSerialized] public NPCLevelController controller;
        [NonSerialized] public NPCIdentity identity;
        [NonSerialized] public NPCImportanceSettings settings;
        [NonSerialized] public SaliencyListener listener;
        [NonSerialized] public float holdUntil;
        [NonSerialized] public bool evaluated;
        [NonSerialized] public NPCInteraction interaction;
    }

    [Header("Runtime diagnostics (read only)")]
    [SerializeField] private List<Decision> decisions = new();
    public IReadOnlyList<Decision> Decisions => decisions;
    public bool IsFixedProcessingLevel => fixedProcessingLevel.HasValue;
    public SelectionMode CurrentSelectionMode => selectionMode;
    public bool IsBudgetLimited => selectionMode == SelectionMode.DistanceOnlyBudgeted ||
        (selectionMode == SelectionMode.DistanceCharacterEvent && limitLevel2Count);
    public int EffectiveLevel2Limit => IsBudgetLimited ? Mathf.Max(0, maxLevel2NPCs) : -1;
    public int AllocatedLevel2Count => allocatedLevel2Count;
    public int ConversationCount => conversationCount;
    public long EvaluationSequence { get; private set; }
    // Synchronous diagnostic hook. Rows are reused next evaluation; subscribers must copy values now.
    public event Action<PlayerDistanceLevelController> AllocationEvaluated;

    [Serializable]
    public sealed class PolicySettings
    {
        public string mode;
        public int modeValue;
        public bool budgetLimited;
        public int effectiveLimit;
        public bool combinedLimitEnabled;
        public float evaluationInterval, npcRefreshInterval;
        public float level2Radius, level3Radius, distanceScoreRange, defaultCharacterImportance;
        public bool usesLevel2Zone, usesLevel3Zone, greetingCoordinatorEnabled;
        public float distanceWeight, characterWeight, eventWeight;
        public float promoteThreshold, demoteThreshold, eventPromoteThreshold, eventDemoteThreshold;
        public float minimumLevel2Seconds, eventDecaySeconds, eventLifetime;
    }

    public PolicySettings CapturePolicySettings()
    {
        var greeting = GetComponent<PlayerGreetingCoordinator>();
        return new PolicySettings
        {
            mode = selectionMode.ToString(), modeValue = (int)selectionMode,
            budgetLimited = IsBudgetLimited, effectiveLimit = EffectiveLevel2Limit,
            combinedLimitEnabled = limitLevel2Count,
            evaluationInterval = evaluationInterval, npcRefreshInterval = npcRefreshInterval,
            level2Radius = level2Radius, level3Radius = level3Radius,
            distanceScoreRange = distanceScoreRange, defaultCharacterImportance = defaultCharacterImportance,
            usesLevel2Zone = level2Zone != null, usesLevel3Zone = level3Zone != null,
            greetingCoordinatorEnabled = greeting != null && greeting.isActiveAndEnabled,
            distanceWeight = distanceWeight, characterWeight = characterWeight, eventWeight = eventWeight,
            promoteThreshold = promoteThreshold, demoteThreshold = demoteThreshold,
            eventPromoteThreshold = eventPromoteThreshold, eventDemoteThreshold = eventDemoteThreshold,
            minimumLevel2Seconds = minimumLevel2Seconds,
            eventDecaySeconds = eventDecaySeconds, eventLifetime = eventLifetime
        };
    }
    private readonly List<SaliencyResult> recentEvents = new();
    private readonly List<NPCLevelBudget.Candidate> candidates = new();
    private readonly HashSet<int> selected = new();
    private bool visible;
    private bool dirty = true;
    private float nextEvaluation;
    private float nextRefresh;
    private SelectionMode lastMode;
    private NPCLevel? fixedProcessingLevel;

    internal void SetFixedProcessingLevel(NPCLevel? level)
    {
        if (fixedProcessingLevel == level)
            return;

        fixedProcessingLevel = level;
        if (level.HasValue)
        {
            RefreshNPCs();
            ApplyFixedLevels(level.Value);
        }
        else
        {
            foreach (var npc in FindObjectsByType<NPCLevelController>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                npc.SetFixedProcessingLevel(null);
            nextRefresh = 0f;
            nextEvaluation = 0f;
            dirty = true;
        }
    }

    private void OnEnable()
    {
        AudioSaliency.OnSoundPerceived += OnSoundPerceived;
        dirty = true;
        nextRefresh = 0f;
    }

    private void OnDisable()
    {
        AudioSaliency.OnSoundPerceived -= OnSoundPerceived;
    }

    private void Start()
    {
        UpdateZoneSizes();
        SetZonesVisible(false);
    }

    private void Update()
    {
        if (Keyboard.current != null && Keyboard.current.digit1Key.wasPressedThisFrame)
        {
            visible = !visible;
            SetZonesVisible(visible);
        }
        if (Time.timeScale <= 0f) return;
        if (Time.time >= nextRefresh)
        {
            RefreshNPCs();
            nextRefresh = Time.time + Mathf.Max(0.1f, npcRefreshInterval);
            dirty = true;
        }
        if (selectionMode != lastMode) { lastMode = selectionMode; dirty = true; }
        if (!dirty && Time.time < nextEvaluation) return;
        dirty = false;
        nextEvaluation = Time.time + Mathf.Max(0.05f, evaluationInterval);
        UpdateZoneSizes();
        if (fixedProcessingLevel is NPCLevel fixedLevel)
        {
            ApplyFixedLevels(fixedLevel);
            return;
        }
        foreach (Decision row in decisions) Evaluate(row);
        AllocateAndApply();
    }

    private void ApplyFixedLevels(NPCLevel level)
    {
        allocatedLevel2Count = 0;
        conversationCount = 0;
        foreach (Decision row in decisions)
        {
            if (row.controller == null || !row.controller.isActiveAndEnabled)
                continue;

            row.controller.SetFixedProcessingLevel(level);
            row.actualLevel = row.controller.CurrentLevel;
            row.budgetDeferred = false;
            row.evaluated = false;
            row.reason = "Manual level " + level;
            if (row.interaction != null && row.interaction.IsTalking)
                conversationCount++;
        }
    }

    private void OnSoundPerceived(string listenerId, SaliencyResult result)
    {
        // Read each NPC's own perceived history at the next update; never broadcast knowledge.
        if (result.Perceived) dirty = true;
    }

    private void RefreshNPCs()
    {
        var existing = new Dictionary<NPCLevelController, Decision>();
        foreach (var row in decisions)
            if (row.controller != null) existing[row.controller] = row;
        decisions.Clear();
        foreach (var npc in FindObjectsByType<NPCLevelController>(FindObjectsSortMode.None))
        {
            if (!npc.isActiveAndEnabled) continue;
            if (!existing.TryGetValue(npc, out var row)) row = new Decision { controller = npc };
            row.identity = npc.GetComponent<NPCIdentity>();
            row.settings = npc.GetComponent<NPCImportanceSettings>();
            row.listener = npc.GetComponent<SaliencyListener>();
            row.interaction = npc.GetComponent<NPCInteraction>();
            decisions.Add(row);
        }
    }

    private void Evaluate(Decision row)
    {
        var npc = row.controller;
        if (npc == null || !npc.isActiveAndEnabled) return;
        row.npcId = row.identity != null ? row.identity.Id : "";
        row.npcName = row.identity != null ? row.identity.DisplayName : npc.name;
        row.role = row.settings != null ? row.settings.CharacterRole.ToString() : "Unconfigured";
        row.distanceMetres = Vector3.Distance(transform.position, npc.transform.position);
        row.distanceScore = NPCImportancePolicy.DistanceScore(row.distanceMetres, distanceScoreRange);
        row.characterImportance = row.settings != null ? row.settings.CharacterImportance : defaultCharacterImportance;
        // Retain the original trigger-based distance mode; missing zones use geometric fallback.
        bool near = (level2Zone != null ? level2Zone.Contains(npc) : row.distanceMetres <= level2Radius) ||
                    (level3Zone != null ? level3Zone.Contains(npc) : row.distanceMetres <= level3Radius);
        row.distanceLevel = near ? NPCLevel.Level2 : NPCLevel.Level1;
        row.eventImportance = 0f;
        row.eventId = 0;
        string listenerId = row.listener != null ? row.listener.Id : row.npcId;
        if (!string.IsNullOrEmpty(listenerId))
        {
            AudioSaliency.GetRecentPerceived(listenerId, eventLifetime, recentEvents);
            foreach (var result in recentEvents)
            {
                float importance = NPCImportancePolicy.Decay(
                    SaliencyInterpretation.EventImportance(in result),
                    Time.time - result.EvaluatedAt, eventDecaySeconds, eventLifetime);
                if (importance <= row.eventImportance) continue;
                row.eventImportance = importance;
                row.eventId = result.Sound.EventId;
            }
        }
        row.totalScore = NPCImportancePolicy.Score(row.distanceScore, row.characterImportance,
            row.eventImportance, distanceWeight, characterWeight, eventWeight);
        NPCLevel previous = row.processingLevel;
        NPCLevel target = row.distanceLevel;
        row.reason = selectionMode == SelectionMode.DistanceOnlyBudgeted
            ? "Distance zone; nearest eligible NPCs within budget" : "Distance zone";
        if (selectionMode == SelectionMode.DistanceCharacterEvent)
        {
            bool wasLevel2 = row.evaluated && previous == NPCLevel.Level2;
            bool promote = NPCImportancePolicy.WantsLevel2(wasLevel2, row.totalScore, row.eventImportance,
                promoteThreshold, demoteThreshold, eventPromoteThreshold, eventDemoteThreshold);
            float eventGate = wasLevel2 ? Mathf.Min(eventDemoteThreshold, eventPromoteThreshold) : eventPromoteThreshold;
            row.reason = !promote ? "Below thresholds" : row.eventImportance >= eventGate
                ? "Perceived event priority" : "Combined score";
            if (!promote && wasLevel2 && Time.time < row.holdUntil)
            {
                promote = true;
                row.reason = "Minimum Level2 hold";
            }
            target = promote ? NPCLevel.Level2 : NPCLevel.Level1;

        }
        row.requestedLevel = target;
    }

    private void AllocateAndApply()
    {
        bool bounded = IsBudgetLimited;
        candidates.Clear();
        selected.Clear();
        conversationCount = 0;
        foreach (var row in decisions)
        {
            if (row.controller == null || !row.controller.isActiveAndEnabled) continue;
            row.allocationPriority = 0f;
            bool talking = row.interaction != null && row.interaction.IsTalking;
            if (talking) { conversationCount++; continue; }
            if (row.requestedLevel != NPCLevel.Level2) continue;
            var candidate = selectionMode == SelectionMode.DistanceOnlyBudgeted
                ? NPCLevelBudget.Candidate.ByDistance(row.controller.GetInstanceID(), row.npcId, row.distanceMetres)
                : new NPCLevelBudget.Candidate(row.controller.GetInstanceID(), row.npcId,
                    row.totalScore, row.eventImportance, row.evaluated && row.processingLevel == NPCLevel.Level2);
            row.allocationPriority = candidate.Priority;
            candidates.Add(candidate);
        }
        NPCLevelBudget.Select(candidates, bounded ? Mathf.Max(0, maxLevel2NPCs) : candidates.Count, selected);
        allocatedLevel2Count = selected.Count;
        // Release old slots first, then promote recipients: never transiently exceed the cap.
        foreach (var row in decisions)
            if (row.controller != null && row.controller.isActiveAndEnabled && !selected.Contains(row.controller.GetInstanceID()))
                Apply(row, NPCLevel.Level1, bounded);
        foreach (var row in decisions)
            if (row.controller != null && row.controller.isActiveAndEnabled && selected.Contains(row.controller.GetInstanceID()))
                Apply(row, NPCLevel.Level2, bounded);
        EvaluationSequence++;
        var listeners = AllocationEvaluated;
        if (listeners != null)
            foreach (Action<PlayerDistanceLevelController> listener in listeners.GetInvocationList())
                try { listener(this); }
                catch (Exception error) { Debug.LogException(error, this); }
    }

    private void Apply(Decision row, NPCLevel target, bool bounded)
    {
        var npc = row.controller;
        bool talking = row.interaction != null && row.interaction.IsTalking;
        NPCLevel previous = row.processingLevel;
        bool previouslyDeferred = row.budgetDeferred;
        row.budgetDeferred = bounded && !talking &&
            row.requestedLevel == NPCLevel.Level2 && target != NPCLevel.Level2;
        if (row.budgetDeferred) row.reason = "Level2 budget deferred; " + row.reason;
        if (target == NPCLevel.Level2 && (!row.evaluated || previous != target))
            row.holdUntil = Time.time + minimumLevel2Seconds;
        row.processingLevel = target;
        // L3 dialogue reserves no L2 slot.
        npc.SetProcessingLevel(target, row.distanceLevel);
        row.actualLevel = npc.CurrentLevel;
        if (talking) row.reason = "Conversation L3 (outside L2 budget); " + row.reason;
        if (logTransitions && (!row.evaluated || target != previous || row.budgetDeferred != previouslyDeferred))
            Debug.Log($"[NPCPriority] NPC={row.npcId} Requested={row.requestedLevel} Base={target} Actual={row.actualLevel} " +
                $"D={row.distanceScore:F2} C={row.characterImportance:F2} E={row.eventImportance:F2} " +
                $"Score={row.totalScore:F2} Event={row.eventId} Deferred={row.budgetDeferred} Reason={row.reason}", npc);
        row.evaluated = true;
    }

    private void UpdateZoneSizes()
    {
        SetZoneRadius(level1Zone, level1Radius);
        SetZoneRadius(level2Zone, level2Radius);
        SetZoneRadius(level3Zone, level3Radius);
    }

    private static void SetZoneRadius(NPCDistanceZone zone, float radius)
    {
        if (zone != null) zone.transform.localScale = new Vector3(Mathf.Max(0.1f, radius) * 2f, 1f, Mathf.Max(0.1f, radius) * 2f);
    }

    private void SetZonesVisible(bool value)
    {
        level1Zone?.SetVisible(value);
        level2Zone?.SetVisible(value);
        level3Zone?.SetVisible(value);
    }
}
