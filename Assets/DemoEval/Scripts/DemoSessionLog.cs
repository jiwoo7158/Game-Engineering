using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

namespace GameEngineering.DemoEval
{
    /// <summary>NPC 한 명의 이벤트 인지 결과.</summary>
    public sealed class NpcEventRecord
    {
        public string NpcId = "";
        public string NpcName = "";
        public string LevelAtEvent = "";
        public float Distance = -1f;
        public bool HasPerception;
        public bool Expected;
        public bool Perceived;
        public int NewMemoryCount;
        public string NewMemories = "";
        public string Detail = "";

        public bool Match => !HasPerception || Expected == Perceived;
    }

    /// <summary>발생한 이벤트 1건의 기록 (언제, 어디서, 무엇이, 누가 인지했는가).</summary>
    public sealed class DemoEventRecord
    {
        public int Sequence;
        public string Name = "";
        public string GroundTruth = "";
        public string Mode = "";
        public Vector3 ClickPoint;
        public float GameTime;
        public DateTime WallTime;
        public DemoEventHandle Handle;
        public bool HasArea;
        public Vector3 Center;
        public float Radius;
        public bool Evaluated;
        public readonly List<NpcEventRecord> Npcs = new();

        internal readonly Dictionary<NPCInteraction, Snapshot> Snapshots = new();

        public int MismatchCount => Npcs.Count(npc => !npc.Match);
        public int PerceivedCount => Npcs.Count(npc => npc.HasPerception && npc.Perceived);
        public int ExpectedCount => Npcs.Count(npc => npc.HasPerception && npc.Expected);

        internal sealed class Snapshot
        {
            public string Level = "";
            public readonly HashSet<string> MemoryIds = new();
        }
    }

    /// <summary>
    /// 세션 로그. 프로젝트 폴더/Logs/DemoEval/ 에 저장한다 (Logs는 ignore.conf에서 버전 관리 제외 → 팀원에게 공유되지 않음).
    ///  - 날짜_시간_events.csv : 이벤트 × NPC 1행. 인지해야 했는가 / 인지했는가 / 일치 여부
    ///  - 날짜_시간_answers.csv : 질문 × NPC 1행. 답변과 인지 판정
    ///  - 날짜_시간_report.txt : 사람이 읽는 요약 (내보내기 버튼, 종료 시 자동)
    /// </summary>
    public sealed class DemoSessionLog : IDisposable
    {
        private readonly List<object> _timeline = new();
        private readonly string _stamp;
        private readonly DateTime _startedAt = DateTime.Now;
        private DemoCsvWriter _eventsCsv;
        private DemoCsvWriter _answersCsv;
        private SurveyBatch _currentBatch;

        public string Folder { get; }
        public string LastReportPath { get; private set; } = "";
        public int EventCount => _timeline.OfType<DemoEventRecord>().Count();
        public bool HasContent => _timeline.Count > 0;

        public DemoSessionLog()
        {
            Folder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Logs", "DemoEval"));
            _stamp = _startedAt.ToString("yyyyMMdd_HHmmss");
        }

        public void Dispose()
        {
            _eventsCsv?.Dispose();
            _answersCsv?.Dispose();
        }

        // ───────── 이벤트 ─────────

        /// <summary>Trigger 직전에 호출: NPC 레벨과 기억 목록을 저장한다.</summary>
        public DemoEventRecord CaptureBeforeEvent(string mode)
        {
            var record = new DemoEventRecord { Mode = mode, GameTime = Time.time, WallTime = DateTime.Now };
            foreach (NPCInteraction npc in NpcSurveyRunner.FindNpcs())
            {
                var snapshot = new DemoEventRecord.Snapshot { Level = LevelOf(npc) };
                if (npc.TryGetComponent(out NPCMemoryStore store))
                    foreach (NPCMemoryEntry memory in store.Memories)
                        if (memory != null)
                            snapshot.MemoryIds.Add(memory.MemoryId);
                record.Snapshots[npc] = snapshot;
            }
            return record;
        }

        /// <summary>Trigger 성공 후 호출.</summary>
        public void AttachEvent(DemoEventRecord record, DemoEventHandle handle, Vector3 clickPoint)
        {
            record.Handle = handle;
            record.Sequence = handle.Sequence;
            record.Name = handle.Definition != null ? handle.Definition.DisplayName : "";
            record.GroundTruth = handle.Definition != null ? handle.Definition.GroundTruth : "";
            record.ClickPoint = clickPoint;
            record.GameTime = handle.TriggeredAt;
            _timeline.Add(record);
        }

        /// <summary>이벤트가 끝난 뒤 누가 인지했는지 판정해 events.csv에 쓴다. 여러 번 불러도 한 번만 기록.</summary>
        public void EvaluateEvent(DemoEventRecord record)
        {
            if (record == null || record.Evaluated)
                return;
            record.Evaluated = true;

            DemoEventDefinition definition = record.Handle?.Definition;
            if (definition != null && definition.TryGetPerceptionArea(record.Handle, out Vector3 center, out float radius))
            {
                record.HasArea = true;
                record.Center = center;
                record.Radius = radius;
            }

            foreach (KeyValuePair<NPCInteraction, DemoEventRecord.Snapshot> pair in record.Snapshots)
            {
                NPCInteraction npc = pair.Key;
                if (npc == null)
                    continue;
                var entry = new NpcEventRecord { LevelAtEvent = pair.Value.Level };
                FillIdentity(npc, out entry.NpcId, out entry.NpcName);

                if (definition != null)
                {
                    try
                    {
                        if (definition.TryEvaluatePerception(record.Handle, npc, out PerceptionResult perception))
                        {
                            entry.HasPerception = true;
                            entry.Expected = perception.Expected;
                            entry.Perceived = perception.Perceived;
                            entry.Distance = perception.Distance;
                        }
                        entry.Detail = definition.DescribeNpc(record.Handle, npc);
                    }
                    catch (Exception error)
                    {
                        Debug.LogException(error, definition);
                    }
                }
                if (entry.Distance < 0f)
                    entry.Distance = HorizontalDistance(npc.transform.position, record.HasArea ? record.Center : record.ClickPoint);

                List<NPCMemoryEntry> added = NewMemories(record, npc);
                entry.NewMemoryCount = added.Count;
                entry.NewMemories = JoinMemories(added);
                record.Npcs.Add(entry);
            }
            record.Npcs.Sort((a, b) => string.CompareOrdinal(a.NpcName, b.NpcName));

            _eventsCsv ??= new DemoCsvWriter(FilePath("events.csv"),
                "wall_time", "game_time_s", "event_seq", "event_name", "mode",
                "click_x", "click_y", "click_z", "center_x", "center_y", "center_z", "perceive_radius_m",
                "npc_id", "npc_name", "level_at_event", "distance_m",
                "should_perceive", "perceived", "judgement", "new_memory_count", "new_memories", "detail", "ground_truth");
            foreach (NpcEventRecord npc in record.Npcs)
            {
                _eventsCsv.WriteRow(record.WallTime.ToString("HH:mm:ss"), record.GameTime, record.Sequence, record.Name, record.Mode,
                    record.ClickPoint.x, record.ClickPoint.y, record.ClickPoint.z,
                    record.HasArea ? record.Center.x : (object)null, record.HasArea ? record.Center.y : (object)null,
                    record.HasArea ? record.Center.z : (object)null, record.HasArea ? record.Radius : (object)null,
                    npc.NpcId, npc.NpcName, npc.LevelAtEvent, npc.Distance,
                    npc.HasPerception ? YesNo(npc.Expected) : "", npc.HasPerception ? YesNo(npc.Perceived) : "",
                    npc.HasPerception ? (npc.Match ? "OK" : "MISMATCH") : "",
                    npc.NewMemoryCount, npc.NewMemories, npc.Detail, record.GroundTruth);
            }

            if (record.MismatchCount > 0)
                Debug.LogWarning($"[DemoEval] 이벤트 #{record.Sequence}: 인지 판정 불일치 {record.MismatchCount}명", null);
        }

        public List<NPCMemoryEntry> NewMemories(DemoEventRecord record, NPCInteraction npc)
        {
            if (record == null || npc == null || !npc.TryGetComponent(out NPCMemoryStore store))
                return new List<NPCMemoryEntry>();
            record.Snapshots.TryGetValue(npc, out DemoEventRecord.Snapshot snapshot);
            return store.Memories
                .Where(memory => memory != null && (snapshot == null || !snapshot.MemoryIds.Contains(memory.MemoryId)))
                .ToList();
        }

        // ───────── 질문 ─────────

        public void BeginSurvey(DemoEventRecord record, string mode, string question)
        {
            _currentBatch = new SurveyBatch { Record = record, Mode = mode, Question = question, WallTime = DateTime.Now };
            _timeline.Add(_currentBatch);
        }

        public void AddAnswer(SurveyRow row)
        {
            _currentBatch?.Rows.Add(row);
            _answersCsv ??= new DemoCsvWriter(FilePath("answers.csv"),
                "wall_time", "event_seq", "event_name", "mode", "asked_time_s",
                "npc_id", "npc_name", "level_at_event", "level_at_question", "distance_m",
                "should_perceive", "perceived", "judgement", "new_memory_count", "new_memories",
                "evidence_memory_count", "evidence_memories", "evidence_sound_count", "evidence_sounds", "prior_evidence",
                "question", "answer", "says_nothing", "suspicion", "latency_s", "status", "ground_truth", "provider", "prompt");
            _answersCsv.WriteRow(DateTime.Now.ToString("HH:mm:ss"),
                row.HasEvent ? row.EventSequence : (object)null, row.EventName, row.Mode, row.AskedTime,
                row.NpcId, row.NpcName, row.LevelAtEvent, row.LevelAtQuestion, row.Distance >= 0f ? row.Distance : (object)null,
                row.HasPerception ? YesNo(row.Expected) : "", row.HasPerception ? YesNo(row.Perceived) : "",
                row.HasPerception ? (row.Expected == row.Perceived ? "OK" : "MISMATCH") : "",
                row.NewMemoryCount, row.NewMemories,
                row.EvidenceMemoryCount, row.EvidenceMemories,
                row.SoundChannelActive ? row.EvidenceSoundCount : (object)null, row.EvidenceSounds, row.PriorEvidence,
                row.Question, row.Answer, row.Status == "ok" ? row.SaysNothing : (object)null, row.Suspicion,
                row.LatencySeconds, row.Status, row.GroundTruth, row.Provider, row.Prompt);
        }

        public void Note(string text) => _timeline.Add(new NoteEntry { WallTime = DateTime.Now, Text = text });

        // ───────── 보고서 ─────────

        public string ExportReport()
        {
            Directory.CreateDirectory(Folder);
            var text = new StringBuilder();
            text.AppendLine($"DemoEval 세션 보고서  {_startedAt:yyyy-MM-dd HH:mm:ss} ~ {DateTime.Now:HH:mm:ss}");
            text.AppendLine($"이벤트 {EventCount}건 · 불일치(인지해야 하는데 못함/안 해야 하는데 함) " +
                            $"{_timeline.OfType<DemoEventRecord>().Sum(record => record.MismatchCount)}건");
            text.AppendLine(new string('=', 60));

            foreach (object entry in _timeline)
            {
                text.AppendLine();
                switch (entry)
                {
                    case DemoEventRecord record:
                        AppendEvent(text, record);
                        break;
                    case SurveyBatch batch:
                        AppendSurvey(text, batch);
                        break;
                    case NoteEntry note:
                        text.AppendLine($"[{note.WallTime:HH:mm:ss}] {note.Text}");
                        break;
                }
            }

            LastReportPath = FilePath("report.txt");
            File.WriteAllText(LastReportPath, text.ToString(), new UTF8Encoding(true));
            return LastReportPath;
        }

        private static void AppendEvent(StringBuilder text, DemoEventRecord record)
        {
            text.AppendLine($"[{record.WallTime:HH:mm:ss}] 이벤트 #{record.Sequence} {record.Name} · {record.Mode} (게임 {record.GameTime:0.0}s)");
            text.Append($"  위치 {Vec(record.ClickPoint)}");
            if (record.HasArea)
                text.Append($" · 인지 범위: 중심 {Vec(record.Center)}, 반경 {record.Radius:0.0}m");
            text.AppendLine();
            if (!string.IsNullOrEmpty(record.GroundTruth))
                text.AppendLine($"  정답: {record.GroundTruth}");
            if (!record.Evaluated)
            {
                text.AppendLine("  (인지 판정 전)");
                return;
            }

            text.AppendLine($"  인지: 해야 함 {record.ExpectedCount}명 / 실제 {record.PerceivedCount}명 / " +
                            (record.MismatchCount == 0 ? "모두 일치" : $"⚠ 불일치 {record.MismatchCount}명"));
            foreach (NpcEventRecord npc in record.Npcs)
            {
                string judgement = npc.HasPerception
                    ? $"해야 함 {OX(npc.Expected)} · 실제 {OX(npc.Perceived)} · {(npc.Match ? "일치" : "⚠불일치")}"
                    : "판정 없음";
                text.AppendLine($"  - {npc.NpcName,-8} {npc.LevelAtEvent,-7} {npc.Distance,5:0.0}m  {judgement}  새 기억 {npc.NewMemoryCount}" +
                                (string.IsNullOrEmpty(npc.Detail) ? "" : $"  ({npc.Detail})"));
            }
        }

        private static void AppendSurvey(StringBuilder text, SurveyBatch batch)
        {
            string target = batch.Record != null ? $"이벤트 #{batch.Record.Sequence} {batch.Record.Name}" : "이벤트 없이";
            text.AppendLine($"[{batch.WallTime:HH:mm:ss}] 질문 ({target}) · {batch.Mode}: {batch.Question}");
            foreach (SurveyRow row in batch.Rows)
            {
                string perceived = row.HasPerception ? (row.Perceived ? "인지O" : "인지X") : "";
                string answer = row.Status == "ok" ? $"\"{row.Answer}\"" : $"({row.Status})";
                string suspicion = string.IsNullOrEmpty(row.Suspicion) ? "" : $"  ⚠ {row.Suspicion}";
                text.AppendLine($"  - {row.NpcName,-8} {row.LevelAtQuestion,-7} {perceived,-4} {answer}  [{row.LatencySeconds:0.0}s]{suspicion}");
                if (row.HasEvent)
                    text.AppendLine($"      근거: 기억 {row.EvidenceMemoryCount}" +
                                    (row.EvidenceMemoryCount > 0 ? $" ({row.EvidenceMemories})" : "") +
                                    (row.SoundChannelActive ? $" · 소리 {row.EvidenceSoundCount}" + (row.EvidenceSoundCount > 0 ? $" ({row.EvidenceSounds})" : "") : " · 소리 채널 없음") +
                                    (row.PriorEvidenceCount > 0 ? $" · 이전 사건 {row.PriorEvidenceCount} ({row.PriorEvidence})" : ""));
            }
        }

        // ───────── 도우미 ─────────

        private string FilePath(string suffix) => Path.Combine(Folder, $"DemoEval_{_stamp}_{suffix}");

        private static string JoinMemories(IEnumerable<NPCMemoryEntry> memories) =>
            string.Join(" | ", memories.Select(memory => $"[{memory.Type}] {memory.Content}"));

        internal static void FillIdentity(Component npc, out string id, out string name)
        {
            if (npc != null && npc.TryGetComponent(out NPCIdentity identity))
            {
                id = identity.Id;
                name = identity.DisplayName;
            }
            else
            {
                id = "";
                name = npc != null ? npc.name : "";
            }
        }

        internal static string LevelOf(Component npc) =>
            npc != null && npc.TryGetComponent(out NPCLevelController controller) ? controller.CurrentLevel.ToString() : "";

        internal static float HorizontalDistance(Vector3 a, Vector3 b)
        {
            Vector3 offset = a - b;
            offset.y = 0f;
            return offset.magnitude;
        }

        private static string YesNo(bool value) => value ? "Y" : "N";
        private static string OX(bool value) => value ? "O" : "X";
        private static string Vec(Vector3 value) => $"({value.x:0.0}, {value.y:0.0}, {value.z:0.0})";

        private sealed class SurveyBatch
        {
            public DemoEventRecord Record;
            public string Mode = "";
            public string Question = "";
            public DateTime WallTime;
            public readonly List<SurveyRow> Rows = new();
        }

        private sealed class NoteEntry
        {
            public DateTime WallTime;
            public string Text = "";
        }
    }
}
