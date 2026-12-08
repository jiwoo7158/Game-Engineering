using System.Collections.Generic;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.AI;
using GameEngineering.Perception.AudioSaliency;
using GameEngineering.Perception.AudioSaliency.Integration;
using NPCLevel = INPCLevelBehaviour.NPCLevel;

/// <summary>Presents Level 2 greetings and coordinates AI greeting decisions for Level 3.</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(PlayerInteraction), typeof(PlayerDistanceLevelController))]
[DefaultExecutionOrder(-50)]
public sealed class PlayerGreetingCoordinator : MonoBehaviour
{
    [SerializeField] private Camera viewCamera;
    [SerializeField] private TMP_FontAsset greetingFont;
    [SerializeField, Min(0.5f)] private float greetingDistance = 5f;
    [Header("Return visits")]
    [SerializeField, Min(0f)] private float revisitCooldown = 60f;
    [SerializeField, Min(0.5f)] private float departureDistance = 7f;
    [SerializeField, Min(0f)] private float minimumAwaySeconds = 2f;
    [SerializeField, Range(1f, 180f)] private float npcFieldOfView = 120f;
    [SerializeField] private LayerMask obstructionMask = ~0;
    [SerializeField, Min(0.05f)] private float scanInterval = 0.2f;
    [SerializeField, Min(0.1f)] private float greetingDuration = 4f;
    [Tooltip("Additional minimum gap for the SAME NPC after its greeting duration. Does not delay other NPCs.")]
    [SerializeField, Min(0f)] private float gapBetweenGreetings = 6f;
    [SerializeField, Min(0.1f)] private float encounterTimeout = 20f;
    [SerializeField, Range(0f, 1f)] private float eventSuppressionThreshold = 0.15f;
    [SerializeField] private bool logToConsole = true;
    [Header("AI LOD")]
    [Tooltip("Enable AI thoughts for all Level 2 NPC events and greetings that start at Level 2.")]
    [SerializeField] private bool enableLevel2AiThoughts = true;
    [Header("Runtime status (read only)")]
    [SerializeField] private string state = "Idle";
    [SerializeField] private string offeredNpcId = "";

    [System.Serializable]
    public sealed class CandidateStatus
    {
        public string npcId;
        public string npcName;
        public float distance;
        public string reason;
    }
    [SerializeField] private List<CandidateStatus> candidateStatus = new();
    private readonly Dictionary<string, string> lastBlockReasons = new();

    private static NPCGreetingHistory history = new();
    private static PlayerGreetingCoordinator thoughtSettings;
    private static int thoughtSettingsScene = int.MinValue;
    private readonly List<SaliencyResult> sounds = new();
    private readonly HashSet<string> scannedIds = new();
    private readonly HashSet<string> duplicateIds = new();
    private PlayerInteraction player;
    private PlayerDistanceLevelController allocator;
    private PlayerDistanceLevelController.Decision chosen;
    private NPCLevel chosenLevel;
    private NPCLevel2Behaviour chosenLevel2;
    private NPCLevel3Behaviour chosenLevel3;
    private Collider chosenCollider;
    private NPCGreetingBubble bubble;
    private Task<string> greetingLineTask;
    private string level3GreetingLine;
    private bool discardGreetingLine;
    private float greetingAiMessageAvailableAt;
    private float deadline;
    private float nextScan;
    private float nextObservation;
    private bool showing;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetSession()
    {
        history = new NPCGreetingHistory();
        thoughtSettings = null;
        thoughtSettingsScene = int.MinValue;
    }

    internal static bool Level2AiThoughtsEnabled
    {
        get
        {
            int scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().handle;
            if (thoughtSettingsScene != scene)
            {
                thoughtSettingsScene = scene;
                thoughtSettings = FindFirstObjectByType<PlayerGreetingCoordinator>(FindObjectsInactive.Include);
            }
            return thoughtSettings == null || thoughtSettings.enableLevel2AiThoughts;
        }
    }

    internal bool EnableLevel2AiThoughts
    {
        get => enableLevel2AiThoughts;
        set => enableLevel2AiThoughts = value;
    }

    private void Awake()
    {
        if (gameObject.scene == UnityEngine.SceneManagement.SceneManager.GetActiveScene())
        {
            thoughtSettingsScene = gameObject.scene.handle;
            thoughtSettings = this;
        }
        player = GetComponent<PlayerInteraction>();
        allocator = GetComponent<PlayerDistanceLevelController>();
        if (viewCamera == null) viewCamera = Camera.main;
    }

    private void OnEnable() => AudioSaliency.OnSoundPerceived += OnSoundPerceived;

    private bool PlayerAvailable() => player != null && player.isActiveAndEnabled && !player.IsTalking &&
        allocator != null && allocator.isActiveAndEnabled && Application.isFocused &&
        Time.timeScale > 0f && Cursor.lockState == CursorLockMode.Locked;

    private void Update()
    {
        CompleteGreetingLineIfReady();

        if (viewCamera == null) viewCamera = Camera.main;
        ObserveVisits();
        if (player != null && player.IsTalking && player.CurrentTarget != null)
        {
            var identity = player.CurrentTarget.GetComponentInParent<NPCIdentity>();
            if (identity != null) history.MarkInteracted(identity.Id, Time.time);
        }
        if (!PlayerAvailable() || viewCamera == null || !viewCamera.isActiveAndEnabled) { Cancel("Player unavailable"); return; }
        if (chosen != null)
        {
            if (Time.time >= deadline) { Cancel("Expired"); return; }
            if (!CanContinueGreeting())
            { Cancel("Conditions changed"); return; }
            return;
        }
        if (Time.time < nextScan) return;
        nextScan = Time.time + Mathf.Max(0.05f, scanInterval);
        candidateStatus.Clear();
        PlayerDistanceLevelController.Decision best = null;
        Collider bestCollider = null;
        float bestPriority = float.NegativeInfinity;
        scannedIds.Clear();
        duplicateIds.Clear();
        foreach (var row in allocator.Decisions)
            if (row.identity != null && !scannedIds.Add(row.identity.Id)) duplicateIds.Add(row.identity.Id);
        foreach (var row in allocator.Decisions)
        {
            // Reject empty/duplicate IDs rather than treating GameObject names as identities.
            if (row.identity == null || string.IsNullOrWhiteSpace(row.identity.Id)) continue;
            if (duplicateIds.Contains(row.identity.Id)) continue;
            string blocked = history.OfferBlockReason(row.identity.Id, Time.time);
            if (blocked == null) Eligible(row, true, out blocked);
            if (blocked == null)
            {
                blocked = row.controller.CurrentLevel switch
                {
                    NPCLevel.Level2 when row.controller.TryGetComponent(out NPCLevel2Behaviour level2) &&
                        level2.CanStartGreeting => null,
                    NPCLevel.Level2 => "레벨 2 인사 불가 또는 사건 반응 중",
                    NPCLevel.Level3 when history.HasAttemptedEncounter(row.identity.Id) => "이번 방문에서 이미 인사를 판단함",
                    NPCLevel.Level3 when row.controller.TryGetComponent<NPCLevel3Behaviour>(out _) => null,
                    NPCLevel.Level3 => "레벨 3 행동 없음",
                    _ => "인사는 레벨 2 또는 레벨 3에서 시작"
                };
            }
            Collider target = blocked == null ? FindInteractionCollider(row.controller) : null;
            if (blocked == null && target == null) blocked = "NPC Layers에 해당하는 활성 Collider 없음";
            RecordCandidate(row, blocked ?? "조건 충족: 인사 후보");
            if (blocked != null) continue;
            float distance = Vector3.Distance(transform.position, row.controller.transform.position);
            float score = row.settings.CharacterImportance * 0.6f +
                (1f - Mathf.Clamp01(distance / Mathf.Max(0.5f, greetingDistance))) * 0.4f;
            if (best != null && (score < bestPriority || (score == bestPriority &&
                string.CompareOrdinal(row.identity.Id, best.identity.Id) >= 0))) continue;
            best = row;
            bestCollider = target;
            bestPriority = score;
        }
        if (best == null) { state = "No eligible candidate"; return; }
        chosen = best;
        chosenLevel = best.controller.CurrentLevel;
        chosenCollider = bestCollider;
        offeredNpcId = best.identity.Id;
        deadline = Time.time + Mathf.Max(0.1f, encounterTimeout);
        if (chosenLevel == NPCLevel.Level2)
        {
            chosenLevel2 = best.controller.GetComponent<NPCLevel2Behaviour>();
            if (!chosenLevel2.BeginGreeting(transform) || !TryShowGreeting())
                Cancel("Level2 greeting unavailable");
            return;
        }

        chosenLevel3 = best.controller.GetComponent<NPCLevel3Behaviour>();
        if (!chosenLevel3.RequestPlayerEncounter(this, transform, history.HasMet(offeredNpcId)))
        {
            Cancel("Encounter decision unavailable");
            return;
        }

        history.MarkEncounterAttempt(offeredNpcId);
        state = "Waiting for Level3 encounter decision";
        if (logToConsole) Debug.Log($"[NPCGreetingCheck] NPC={offeredNpcId} Level3 만남 판단 요청", chosen.controller);
    }

    private void ObserveVisits()
    {
        // Observe distance even when the NPC is off-screen or no greeting is being considered.
        if (allocator == null || !allocator.isActiveAndEnabled || !Application.isFocused ||
            Time.timeScale <= 0f || Time.time < nextObservation) return;
        float interval = Mathf.Max(0.05f, scanInterval);
        nextObservation = Time.time + interval;
        scannedIds.Clear();
        duplicateIds.Clear();
        foreach (var row in allocator.Decisions)
            if (row.identity != null && !scannedIds.Add(row.identity.Id)) duplicateIds.Add(row.identity.Id);
        foreach (var row in allocator.Decisions)
        {
            if (row.identity == null || row.controller == null || !row.controller.isActiveAndEnabled ||
                duplicateIds.Contains(row.identity.Id)) continue;
            history.Observe(row.identity.Id, Vector3.Distance(transform.position, row.controller.transform.position),
                Time.time, greetingDistance, departureDistance, minimumAwaySeconds, revisitCooldown,
                Mathf.Max(0.75f, interval * 3f));
        }
    }

    private bool CanContinueGreeting() =>
        chosen != null && Time.time < deadline && PlayerAvailable() &&
        viewCamera != null && viewCamera.isActiveAndEnabled &&
        chosenCollider != null && chosenCollider.enabled &&
        chosen.controller != null && chosen.controller.CurrentLevel == chosenLevel &&
        (chosenLevel != NPCLevel.Level2 || (chosenLevel2 != null && chosenLevel2.IsGreeting)) &&
        Eligible(chosen, false);

    internal bool CanContinueEncounter(NPCLevel3Behaviour npc) =>
        npc != null && npc == chosenLevel3 && CanContinueGreeting();

    internal void EndEncounter(NPCLevel3Behaviour npc)
    {
        if (npc != null && npc == chosenLevel3)
            Cancel("Level3 encounter finished");
    }

    internal bool TryShowEncounterGreeting(NPCLevel3Behaviour npc, string line) =>
        npc != null && npc == chosenLevel3 && TryShowGreeting(line);

    private bool TryShowGreeting(string line = null)
    {
        if (showing || !CanContinueGreeting())
            return false;

        if (bubble == null)
        {
            var go = new GameObject("NPCGreetingFeedback");
            go.transform.SetParent(transform, false);
            bubble = go.AddComponent<NPCGreetingBubble>();
        }
        bool returning = history.HasMet(offeredNpcId);
        if (!bubble.Show(chosen.controller.transform, chosen.identity.DisplayName, greetingFont, viewCamera, returning))
        { Cancel("No display font/camera"); return false; }
        if (!history.MarkShown(offeredNpcId, Time.time, greetingDuration + gapBetweenGreetings))
        { Cancel("Revisit conditions not met"); return false; }
        showing = true;
        greetingAiMessageAvailableAt = Time.time + 1f;
        deadline = Time.time + Mathf.Max(0.1f, greetingDuration);
        player.SetConversationOffer(chosenCollider, deadline, IsOfferValid);
        state = returning ? "Return greeting shown; E accepts" : "First greeting shown; E accepts";
        if (chosenLevel == NPCLevel.Level2)
            StartGreetingLine(returning);
        else
            level3GreetingLine = line;
        if (logToConsole) Debug.Log($"[NPCGreeting] NPC={offeredNpcId} Level={chosenLevel} Kind={(returning ? "Return" : "First")} greeting shown; E accepts.", chosen.controller);
        return true;
    }

    private void StartGreetingLine(bool returning)
    {
        if (greetingLineTask != null ||
            (chosenLevel == NPCLevel.Level2 && !Level2AiThoughtsEnabled))
            return;

        NPCEmotionState emotionState = chosen.controller.GetComponent<NPCEmotionState>();
        discardGreetingLine = false;
        greetingLineTask = GenerateGreetingLineAsync(returning,
            emotionState != null ? emotionState.CurrentEmotion : NPCEmotion.Default,
            chosen.interaction.CharacterPrompt,
            QwenRequestContext.ForNpc(chosen.controller, "플레이어 인사말 생성"));
    }

    private static async Task<string> GenerateGreetingLineAsync(
        bool returning, NPCEmotion emotion, string characterPrompt, QwenRequestContext requestContext)
    {
        await LocalQwen.InitializeForRequestAsync(requestContext);
        string visit = returning ? "다시 만난 플레이어" : "처음 만난 플레이어";
        return await LocalQwen.GenerateAsync(
            "너는 게임 NPC다. 플레이어에게 직접 건네는 자연스러운 한국어 인사 한 문장만 말한다. " +
            "설명, 따옴표, 감정 태그 없이 실제 대사만 출력한다.",
            characterPrompt, $"상대: {visit}\n현재 감정: {emotion}", 48, requestContext);
    }

    private void CompleteGreetingLineIfReady()
    {
        if (!string.IsNullOrWhiteSpace(level3GreetingLine) && Time.time >= greetingAiMessageAvailableAt)
        {
            if (IsOfferValid())
                bubble?.SetMessage(chosen.identity.DisplayName, level3GreetingLine);
            level3GreetingLine = null;
        }

        if (greetingLineTask != null && chosenLevel == NPCLevel.Level2 && !Level2AiThoughtsEnabled)
            discardGreetingLine = true;

        if (greetingLineTask == null || !greetingLineTask.IsCompleted ||
            (!discardGreetingLine && Time.time < greetingAiMessageAvailableAt))
            return;

        Task<string> completedTask = greetingLineTask;
        greetingLineTask = null;

        if (completedTask.IsFaulted)
        {
            System.Exception error = completedTask.Exception?.GetBaseException();
            Debug.LogException(
                error ?? new System.Exception("NPC greeting line generation failed."),
                this);
            return;
        }

        if (completedTask.IsCanceled || discardGreetingLine || !IsOfferValid() ||
            string.IsNullOrWhiteSpace(completedTask.Result))
        {
            return;
        }

        bubble?.SetMessage(chosen.identity.DisplayName, completedTask.Result);
    }

    private bool IsOfferValid() => isActiveAndEnabled && showing && CanContinueGreeting();

    private bool Eligible(PlayerDistanceLevelController.Decision row, bool checkFacing) => Eligible(row, checkFacing, out _);

    private bool Eligible(PlayerDistanceLevelController.Decision row, bool checkFacing, out string reason)
    {
        reason = null;
        if (row.controller == null || !row.controller.isActiveAndEnabled || row.identity == null)
            { reason = "NPC 컨트롤러 비활성/ID 없음"; return false; }
        if (row.settings == null || !row.settings.isActiveAndEnabled || !row.settings.AllowProactiveGreeting)
            { reason = "인사 설정 없음 또는 허용 꺼짐"; return false; }
        if (row.interaction == null || !row.interaction.isActiveAndEnabled || row.interaction.IsTalking)
            { reason = "NPC 대화 중 또는 Interaction 비활성"; return false; }
        if (!row.controller.TryGetComponent<NavMeshAgent>(out var agent) || !agent.isActiveAndEnabled || !agent.isOnNavMesh)
            { reason = "NavMeshAgent 비활성 또는 NavMesh 밖"; return false; }
        Vector3 delta = transform.position - row.controller.transform.position;
        if (delta.magnitude > Mathf.Max(0.5f, greetingDistance))
            { reason = "인사 거리 밖"; return false; }
        if (checkFacing)
        {
            delta.y = 0;
            Vector3 forward = row.controller.transform.forward; forward.y = 0;
            if (delta.sqrMagnitude > 0.001f && Vector3.Angle(forward, delta) > npcFieldOfView * 0.5f)
                { reason = "NPC 앞쪽 시야 밖 (뒤/옆에서 접근)"; return false; }
        }
        Vector3 npcEye = row.controller.transform.position + Vector3.up * 1.6f;
        Vector3 playerEye = transform.position + Vector3.up * 1.3f;
        Vector3 screen = viewCamera.WorldToViewportPoint(npcEye);
        if (screen.z <= 0 || screen.x < 0 || screen.x > 1 || screen.y < 0 || screen.y > 1)
            { reason = "플레이어 카메라 화면 밖"; return false; }
        if (Blocked(npcEye, playerEye, row.controller.transform))
            { reason = "NPC와 플레이어 사이 장애물"; return false; }
        if (Blocked(viewCamera.transform.position, npcEye, row.controller.transform))
            { reason = "카메라와 NPC 사이 장애물"; return false; }
        if (checkFacing || row.controller.CurrentLevel == NPCLevel.Level2)
        {
            string listenerId = row.listener != null ? row.listener.Id : row.identity.Id;
            AudioSaliency.GetRecentPerceived(listenerId, 3f, sounds);
            foreach (var sound in sounds)
                if (SaliencyInterpretation.EventImportance(in sound) >= eventSuppressionThreshold)
                    { reason = "최근 인지 사건 우선: 인사 보류"; return false; }
        }
        return true;
    }

    private void RecordCandidate(PlayerDistanceLevelController.Decision row, string reason)
    {
        float distance = row.controller != null ? Vector3.Distance(transform.position, row.controller.transform.position) : -1f;
        candidateStatus.Add(new CandidateStatus { npcId = row.identity.Id, npcName = row.identity.DisplayName, distance = distance, reason = reason });
        if (logToConsole && distance >= 0f && distance <= greetingDistance &&
            (!lastBlockReasons.TryGetValue(row.identity.Id, out string last) || last != reason))
            Debug.Log($"[NPCGreetingCheck] NPC={row.identity.DisplayName} ID={row.identity.Id} Distance={distance:F1}m Reason={reason}", row.controller);
        lastBlockReasons[row.identity.Id] = reason;
    }

    private bool Blocked(Vector3 origin, Vector3 end, Transform npc)
    {
        Vector3 delta = end - origin;
        if (delta.sqrMagnitude < 0.001f) return false;
        foreach (var hit in Physics.RaycastAll(origin, delta.normalized, delta.magnitude,
                     obstructionMask, QueryTriggerInteraction.Ignore))
        {
            var t = hit.collider.transform;
            if (t == transform || t.IsChildOf(transform) || t == npc || t.IsChildOf(npc)) continue;
            return true;
        }
        return false;
    }

    private Collider FindInteractionCollider(NPCLevelController npc)
    {
        foreach (var collider in npc.GetComponentsInChildren<Collider>())
            if (collider.enabled && !collider.isTrigger && player.IsNpcInteractionLayer(collider.gameObject.layer)) return collider;
        return null;
    }

    private void OnSoundPerceived(string id, SaliencyResult sound)
    {
        if (chosen == null || chosenLevel != NPCLevel.Level2 || !sound.Perceived) return;
        string listenerId = chosen.listener != null ? chosen.listener.Id : offeredNpcId;
        if (id == listenerId && SaliencyInterpretation.EventImportance(in sound) >= eventSuppressionThreshold)
            Cancel("Perceived event takes priority");
    }

    private void Cancel(string reason)
    {
        if (chosen == null) return;
        if (logToConsole && !showing) Debug.Log($"[NPCGreetingCheck] NPC={offeredNpcId} 인사 전 취소: {reason}", this);
        if (player != null) player.ClearConversationOffer(chosenCollider);
        if (!showing) history.Defer(offeredNpcId, Time.time, 3f);
        if (bubble != null) bubble.Hide();
        NPCLevel2Behaviour level2 = chosenLevel2;
        NPCLevel3Behaviour level3 = chosenLevel3;
        chosen = null;
        chosenLevel2 = null;
        chosenLevel3 = null;
        chosenCollider = null;
        discardGreetingLine = true;
        level3GreetingLine = null;
        showing = false;
        offeredNpcId = "";
        state = reason;
        if (level2 != null)
            level2.EndGreeting();
        if (level3 != null)
            level3.CancelPlayerEncounter(this);
    }

    private void OnDisable()
    {
        AudioSaliency.OnSoundPerceived -= OnSoundPerceived;
        Cancel("Coordinator disabled");
    }

    private void OnDestroy() { if (bubble != null) Destroy(bubble.gameObject); }
}
