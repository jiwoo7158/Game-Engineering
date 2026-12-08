using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using GameEngineering.Perception.AudioSaliency;
using GameEngineering.Perception.AudioSaliency.Integration;
using UnityEngine;
using NPCLevel = INPCLevelBehaviour.NPCLevel;

namespace GameEngineering.DemoEval
{
    /// <summary>NPC 한 명의 답변 1건.</summary>
    public sealed class SurveyRow
    {
        public int EventSequence;
        public string EventName = "";
        public string GroundTruth = "";
        public string Mode = "";
        public bool HasEvent;
        public float AskedTime;
        public string NpcId = "";
        public string NpcName = "";
        public string LevelAtEvent = "";
        public string LevelAtQuestion = "";
        public float Distance = -1f;
        public bool HasPerception;
        public bool Expected;
        public bool Perceived;
        public int NewMemoryCount;
        public string NewMemories = "";
        public string Question = "";
        public string Answer = "";
        public float LatencySeconds;
        public string Status = "";
        public string Provider = "";

        // ── 답변 근거 진단 (질문 직전에 계산) ──
        /// <summary>이번 이벤트 이후 생긴 기억 중 이번 질문으로 검색돼 프롬프트에 들어간 것</summary>
        public int EvidenceMemoryCount;
        public string EvidenceMemories = "";
        /// <summary>이번 이벤트 이후 인지한 소리(Saliency) 중 프롬프트 '주변 소리' 블록에 들어갈 것</summary>
        public int EvidenceSoundCount;
        public string EvidenceSounds = "";
        /// <summary>Saliency가 켜진 NPC인가 (꺼져 있으면 소리 근거는 판단하지 않음)</summary>
        public bool SoundChannelActive;
        /// <summary>실제로 모델에 보낸 시스템 프롬프트 (+ 캐릭터 페르소나)</summary>
        public string Prompt = "";
        /// <summary>답변이 '못 봤다/모른다' 류인가 (키워드 추정)</summary>
        public bool SaysNothing;
        /// <summary>근거 없음 + 사건 언급 = 지어냄 의심 / 근거 있음 + 모른다 = 누락 의심</summary>
        public string Suspicion = "";

        /// <summary>이번 이벤트 '전'의 정보 중 프롬프트에 들어가는 것 (이전 사건 기억·대화, 최근 1분 안의 이전 소리)</summary>
        public int PriorEvidenceCount;
        public string PriorEvidence = "";

        public bool HasEvidence => EvidenceMemoryCount > 0 || EvidenceSoundCount > 0;
    }

    /// <summary>
    /// 이벤트 후 모든 NPC에게 같은 질문을 순서대로 던지고 답변을 모은다.
    /// 설문 답변은 평가 로그에 기록한다.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class NpcSurveyRunner : MonoBehaviour
    {
        [SerializeField] private bool playReplyPresentation = true;
        [Tooltip("비우면 씬에서 활성화된 Provider를 찾는다(LocalQwen 우선)")]
        [SerializeField] private DialogueReplyProvider replyProvider;
        [SerializeField, TextArea] private string question = "방금 무슨 일이 일어났어?";
        [Tooltip("이벤트가 끝난 뒤 질문까지 대기 시간(초). 0이면 즉시")]
        [SerializeField, Min(0f)] private float delaySeconds = 3f;
        [Tooltip("NPC 한 명당 답변 대기 한도(초). 넘으면 '시간 초과'로 기록하고 다음 NPC로")]
        [SerializeField, Min(1f)] private float perNpcTimeoutSeconds = 90f;

        private static readonly string[] NothingKeywords =
        {
            "못 봤", "못봤", "못 들", "못들", "모르", "모름", "없었", "없어", "아무 일", "아무일", "아무것도", "아무 소리", "조용했", "별일"
        };

        private readonly List<SurveyRow> _latestRows = new();
        private DemoEventRecord _record;

        public bool IsRunning { get; private set; }
        public string Status { get; private set; } = "대기";
        public int Progress { get; private set; }
        public int Total { get; private set; }
        public IReadOnlyList<SurveyRow> LatestRows => _latestRows;
        public DialogueReplyProvider Provider => replyProvider;
        public DemoSessionLog Log { get; set; }

        /// <summary>질문 수집이 끝나면 호출 (결과 팝업용).</summary>
        public event Action Completed;

        public string Question
        {
            get => question;
            set => question = string.IsNullOrWhiteSpace(value) ? question : value;
        }

        public float DelaySeconds
        {
            get => delaySeconds;
            set => delaySeconds = Mathf.Max(0f, value);
        }

        private void Awake()
        {
            if (replyProvider == null)
                replyProvider = FindProvider();
        }

        /// <summary>새 이벤트를 등록한다. autoAsk면 지연 후 바로 질문한다.</summary>
        public void RegisterEvent(DemoEventRecord record, bool autoAsk)
        {
            _record = record;
            if (autoAsk)
                StartSurvey(record?.Mode ?? "", true);
            else
                Status = $"이벤트 #{record?.Sequence} 발생 · G로 질문";
        }

        /// <summary>가장 최근 이벤트(없으면 이벤트 없이)에 대해 질문한다.</summary>
        public bool StartSurvey(string modeLabel, bool waitDelay)
        {
            if (IsRunning)
                return false;
            StartCoroutine(RunSurvey(_record, modeLabel, waitDelay));
            return true;
        }

        public void ClearResults() => _latestRows.Clear();

        private IEnumerator RunSurvey(DemoEventRecord record, string modeLabel, bool waitDelay)
        {
            IsRunning = true;
            Progress = 0;
            Total = 0;
            try
            {
                DemoEventHandle handle = record?.Handle;
                while (handle != null && !handle.IsSettled)
                {
                    Status = $"이벤트 #{record.Sequence} 진행 중";
                    yield return null;
                }

                if (waitDelay && delaySeconds > 0f)
                {
                    float until = Time.time + delaySeconds;
                    while (Time.time < until)
                    {
                        Status = $"질문까지 {until - Time.time:0.0}초";
                        yield return null;
                    }
                }

                Log?.EvaluateEvent(record);

                if (replyProvider == null || !replyProvider.isActiveAndEnabled)
                    replyProvider = FindProvider();
                if (replyProvider == null)
                {
                    Status = "질문 실패: 활성화된 DialogueReplyProvider 없음";
                    Debug.LogWarning("[DemoEval] " + Status, this);
                    yield break;
                }

                List<NPCInteraction> npcs = FindNpcs();
                var surveyProvider = replyProvider as LocalQwenDialogueReplyProvider;
                bool presentsReply = playReplyPresentation || surveyProvider == null;
                _latestRows.Clear();
                string askedQuestion = question;
                Total = npcs.Count;
                Log?.BeginSurvey(record, modeLabel, askedQuestion);

                for (int index = 0; index < npcs.Count; index++)
                {
                    NPCInteraction npc = npcs[index];
                    if (npc == null || !npc.isActiveAndEnabled)
                        continue;

                    SurveyRow row = BuildRow(record, npc, modeLabel, askedQuestion);
                    Progress = index + 1;
                    Status = $"질문 중 {Progress}/{Total}: {row.NpcName}";

                    string reply = null;
                    bool done = false;
                    float started = Time.realtimeSinceStartup;
                    Action<string> onReply = text =>
                    {
                        reply = text;
                        done = true;
                    };
                    StartCoroutine(surveyProvider != null
                        ? surveyProvider.RequestSurveyReply(npc, askedQuestion, onReply, presentsReply)
                        : replyProvider.RequestReply(npc, askedQuestion, onReply));
                    while (!done && Time.realtimeSinceStartup - started < perNpcTimeoutSeconds)
                        yield return null;

                    row.LatencySeconds = Time.realtimeSinceStartup - started;
                    row.Answer = done ? reply ?? string.Empty : string.Empty;
                    row.Status = done ? "ok" : "timeout";
                    JudgeAnswer(row);
                    _latestRows.Add(row);
                    Log?.AddAnswer(row);

                    if (presentsReply && done &&
                        DemoSessionLog.LevelOf(npc) != NPCLevel.Level3.ToString())
                        StartCoroutine(RestoreIdleAnimation(npc, row.Answer));
                }

                Status = $"완료: {_latestRows.Count}명 답변";
            }
            finally
            {
                IsRunning = false;
            }

            Completed?.Invoke();
        }

        private SurveyRow BuildRow(DemoEventRecord record, NPCInteraction npc, string modeLabel, string askedQuestion)
        {
            var row = new SurveyRow
            {
                Mode = modeLabel,
                Question = askedQuestion,
                AskedTime = Time.time,
                LevelAtQuestion = DemoSessionLog.LevelOf(npc),
                Provider = replyProvider != null ? replyProvider.GetType().Name : string.Empty
            };
            DemoSessionLog.FillIdentity(npc, out row.NpcId, out row.NpcName);
            row.Prompt = CapturePrompt(npc, askedQuestion);

            if (record == null)
                return row;

            row.HasEvent = true;
            row.EventSequence = record.Sequence;
            row.EventName = record.Name;
            row.GroundTruth = record.GroundTruth;
            NpcEventRecord perception = record.Npcs.FirstOrDefault(entry => entry.NpcId == row.NpcId && entry.NpcName == row.NpcName);
            if (perception != null)
            {
                row.LevelAtEvent = perception.LevelAtEvent;
                row.Distance = perception.Distance;
                row.HasPerception = perception.HasPerception;
                row.Expected = perception.Expected;
                row.Perceived = perception.Perceived;
            }

            // 이벤트 이후 새로 생긴 기억 (이 NPC에게 묻기 전에 확인하므로 이번 질문 대화는 포함되지 않음)
            IReadOnlyList<NPCMemoryEntry> promptMemories = npc.TryGetComponent(out NPCMemoryStore store)
                ? store.Retrieve(askedQuestion)
                : Array.Empty<NPCMemoryEntry>();
            if (Log != null)
            {
                List<NPCMemoryEntry> added = Log.NewMemories(record, npc);
                row.NewMemoryCount = added.Count;
                row.NewMemories = string.Join(" | ", added.Select(memory => $"[{memory.Type}] {memory.Content}"));

                // 프롬프트에 실제로 들어가는 기억 = 이번 질문으로 검색되는 기억. 그중 이벤트 이후 생긴 것만 근거로 본다.
                if (promptMemories.Count > 0)
                {
                    var addedIds = new HashSet<string>(added.Select(memory => memory.MemoryId));
                    List<NPCMemoryEntry> retrieved = promptMemories
                        .Where(memory => addedIds.Contains(memory.MemoryId) &&
                            memory.Type != NPCMemoryType.Dialogue && memory.Type != NPCMemoryType.DialogueSummary)
                        .ToList();
                    row.EvidenceMemoryCount = retrieved.Count;
                    row.EvidenceMemories = string.Join(" | ", retrieved.Select(memory => memory.Content));

                    List<NPCMemoryEntry> prior = promptMemories.Where(memory => !addedIds.Contains(memory.MemoryId)).ToList();
                    row.PriorEvidenceCount += prior.Count;
                    if (prior.Count > 0)
                        row.PriorEvidence = "기억: " + string.Join(" | ", prior.Select(memory => memory.Content));
                }
            }

            string listenerId = SaliencyDemoEventBase.ListenerIdOf(npc);
            row.SoundChannelActive = !string.IsNullOrEmpty(listenerId) && AudioSaliency.IsActiveFor(listenerId);
            if (row.SoundChannelActive)
            {
                var sounds = SaliencyPromptBridge.GetPromptSounds(npc, askedQuestion, promptMemories, out _);
                string SoundDescription(SaliencyResult sound) =>
                    sound.Profile != null ? sound.Profile.PromptDescription : sound.Sound.SoundName;
                var evidence = sounds.Where(sound => sound.EvaluatedAt >= record.GameTime).ToList();
                row.EvidenceSoundCount = evidence.Count;
                row.EvidenceSounds = string.Join(" | ", evidence.Select(SoundDescription));

                var prior = sounds.Where(sound => sound.EvaluatedAt < record.GameTime).ToList();
                if (prior.Count > 0)
                {
                    row.PriorEvidenceCount += prior.Count;
                    row.PriorEvidence = (string.IsNullOrEmpty(row.PriorEvidence) ? "" : row.PriorEvidence + " / ") +
                                        "소리: " + string.Join(" | ", prior.Select(SoundDescription));
                }
            }
            return row;
        }

        // 기존 Provider가 만들 시스템 프롬프트를 그대로 얻는다(읽기 전용 호출, 상태 변경 없음). LocalQwen이 아니면 빈 문자열.
        private string CapturePrompt(NPCInteraction npc, string message)
        {
            if (replyProvider is not LocalQwenDialogueReplyProvider surveyProvider)
                return string.Empty;
            try
            {
                return surveyProvider.BuildSurveySystemPrompt(npc, message);
            }
            catch (Exception error)
            {
                Debug.LogWarning($"[DemoEval] 프롬프트 기록 실패: {error.GetBaseException().Message}", this);
                return string.Empty;
            }
        }

        private static void JudgeAnswer(SurveyRow row)
        {
            if (row.Status != "ok" || !row.HasEvent)
                return;
            row.SaysNothing = NothingKeywords.Any(keyword => row.Answer.Contains(keyword, StringComparison.Ordinal));
            if (!row.HasEvidence && !row.SaysNothing)
                row.Suspicion = row.PriorEvidenceCount > 0 ? "이전 사건을 말함" : "지어냄 의심";
            else if (row.HasEvidence && row.SaysNothing)
                row.Suspicion = "누락 의심";
        }

        // 1·2레벨 NPC에게 질문하면 기존 Provider가 3레벨 말하기 연출(PlayReply)을 켠다.
        // 3레벨이 아니면 그 연출을 끌 주체가 없으므로, 말하는 시간만큼 기다린 뒤 기본 애니메이션으로 돌린다.
        private IEnumerator RestoreIdleAnimation(NPCInteraction npc, string reply)
        {
            float talkDuration = Mathf.Clamp((reply ?? string.Empty).Length * 0.05f, 1.5f, 5f);
            yield return new WaitForSeconds(talkDuration);
            if (npc == null || DemoSessionLog.LevelOf(npc) == NPCLevel.Level3.ToString())
                yield break;
            if (npc.TryGetComponent(out NavMeshPingPongPatrol patrol))
                patrol.SetAnimationState(NPCEmotion.Default, false);
        }

        public static List<NPCInteraction> FindNpcs()
        {
            return FindObjectsByType<NPCInteraction>(FindObjectsSortMode.None)
                .Where(npc => npc != null && npc.isActiveAndEnabled)
                .OrderBy(npc => npc.name, StringComparer.Ordinal)
                .ToList();
        }

        private static DialogueReplyProvider FindProvider()
        {
            DialogueReplyProvider[] providers = FindObjectsByType<DialogueReplyProvider>(FindObjectsSortMode.None)
                .Where(provider => provider != null && provider.isActiveAndEnabled)
                .ToArray();
            return providers.FirstOrDefault(provider => provider is LocalQwenDialogueReplyProvider)
                   ?? providers.FirstOrDefault();
        }
    }
}
