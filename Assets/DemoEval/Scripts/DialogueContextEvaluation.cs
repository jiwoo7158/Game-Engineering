using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace GameEngineering.DemoEval
{
    internal sealed class DialogueContextEvaluation : IDisposable
    {
        internal static DialogueContextEvaluation Active { get; private set; }

        private readonly DemoCsvWriter writer;
        private readonly NPCInteraction target;
        private readonly string condition;
        private readonly string eventName;
        private readonly string mode;
        private readonly Vector3 eventPoint;
        private readonly Vector3 targetAtEvent;
        private readonly Dictionary<int, int> turnsBySession = new();
        private bool disposed;

        internal string Path => writer.Path;

        internal DialogueContextEvaluation(NPCInteraction target, string condition,
            string eventName, string mode, Vector3 eventPoint, Vector3 targetAtEvent)
        {
            this.target = target;
            this.condition = condition;
            this.eventName = eventName;
            this.mode = mode;
            this.eventPoint = eventPoint;
            this.targetAtEvent = targetAtEvent;
            string file = $"DialogueEval_{DateTime.Now:yyyyMMdd_HHmmss}_{Guid.NewGuid():N}.csv";
            writer = new DemoCsvWriter(System.IO.Path.Combine(Application.dataPath, "..", "Logs", "DialogueEval", file),
                "timestamp", "app_version", "build_guid", "editor", "model", "backend",
                "condition", "event", "mode", "event_x", "event_y", "event_z",
                "target_at_event_x", "target_at_event_y", "target_at_event_z",
                "npc_id", "npc_name", "npc_level", "session", "turn", "question",
                "prior_turn_count", "memory_count", "prompt", "answer", "status", "elapsed_s");
            Active = this;
        }

        internal static Turn Begin(NPCInteraction npc, int session, string question)
        {
            var run = Active;
            if (run == null || run.disposed || run.target != npc)
                return null;

            run.turnsBySession.TryGetValue(session, out int turn);
            run.turnsBySession[session] = ++turn;
            DemoSessionLog.FillIdentity(npc, out string id, out string name);
            string level = npc.TryGetComponent(out NPCLevelController controller)
                ? controller.CurrentLevel.ToString() : "";
            return new Turn(run, session, turn, id, name, level, question);
        }

        public void Dispose()
        {
            disposed = true;
            if (Active == this)
                Active = null;
            writer.Dispose();
        }

        internal sealed class Turn : IDisposable
        {
            private readonly DialogueContextEvaluation run;
            private readonly int session;
            private readonly int turn;
            private readonly string id;
            private readonly string name;
            private readonly string level;
            private readonly string question;
            private readonly double started = Time.realtimeSinceStartupAsDouble;
            private string status = "cancelled";
            private string answer;
            private string prompt;
            private int priorTurns;
            private int memories;

            internal Turn(DialogueContextEvaluation run, int session, int turn, string id,
                string name, string level, string question)
            {
                this.run = run;
                this.session = session;
                this.turn = turn;
                this.id = id;
                this.name = name;
                this.level = level;
                this.question = question;
            }

            internal void SetPrompt(string value, int turnCount, int memoryCount)
            {
                prompt = value;
                priorTurns = turnCount;
                memories = memoryCount;
            }

            internal void Complete(string result, string reply = null)
            {
                status = result;
                answer = reply;
            }

            public void Dispose()
            {
                if (run.disposed)
                    return;

                QwenDiagnostics.Snapshot(new List<QwenDiagnostics.Request>(), out _, out string backend, out _, out _);
                Vector3 point = run.eventPoint;
                Vector3 targetPosition = run.targetAtEvent;
                try
                {
                    run.writer.WriteRow(DateTimeOffset.Now.ToString("o"), Application.version,
                        Application.buildGUID, Application.isEditor, LocalQwen.ModelFileName, backend,
                        run.condition, run.eventName, run.mode, point.x, point.y, point.z,
                        targetPosition.x, targetPosition.y, targetPosition.z,
                        id, name, level, session, turn, question, priorTurns, memories, prompt, answer,
                        status, Time.realtimeSinceStartupAsDouble - started);
                }
                catch (IOException error)
                {
                    Debug.LogError($"[DialogueEval] CSV 저장 실패: {error.Message}");
                }
                catch (UnauthorizedAccessException error)
                {
                    Debug.LogError($"[DialogueEval] CSV 저장 실패: {error.Message}");
                }
            }
        }
    }
}
