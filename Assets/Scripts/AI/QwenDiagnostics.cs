using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;

public sealed class QwenRequestContext
{
    internal string Actor { get; }
    internal string NpcId { get; }
    internal string Target { get; }
    internal string Work { get; }
    internal long RequestId { get; set; }

    private QwenRequestContext(string actor, string npcId, string target, string work)
    {
        Actor = actor;
        NpcId = npcId;
        Target = target;
        Work = work;
    }

    public static QwenRequestContext ForNpc(Component npc, string work, string actor = null)
    {
        NPCIdentity identity = npc != null ? npc.GetComponent<NPCIdentity>() : null;
        string name = identity != null ? identity.DisplayName : npc != null ? npc.name : "";
        return new QwenRequestContext(actor ?? name, identity != null ? identity.Id : "",
            actor != null ? name : "", work);
    }
}

internal static class QwenDiagnostics
{
    internal enum ModelState { Unloaded, Loading, Ready, Failed }

    internal struct Request
    {
        public long Id;
        public string Actor;
        public string NpcId;
        public string Target;
        public string Work;
        public long QueuedAt;
        public long StartedAt;
        public long FinishedAt;
        public bool Failed;
        public string Outcome;

        public double WaitSeconds(long now) => Seconds(QueuedAt, StartedAt != 0 ? StartedAt : FinishedAt != 0 ? FinishedAt : now);
        public double RunSeconds(long now) => StartedAt == 0 ? 0 : Seconds(StartedAt, FinishedAt != 0 ? FinishedAt : now);
        private static double Seconds(long start, long end) => (end - start) / (double)Stopwatch.Frequency;
    }

    private static readonly object Sync = new();
    private static readonly List<Request> Waiting = new();
    private static long nextId;
    private static Request running;
    private static Request latest;
    private static ModelState model;
    private static string backend;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Reset()
    {
        lock (Sync)
        {
            Waiting.Clear();
            running = latest = default;
            model = ModelState.Unloaded;
            backend = null;
        }
    }

    internal static void SetModel(ModelState state, string info = null)
    {
        lock (Sync)
        {
            model = state;
            backend = info;
        }
    }

    internal static long Enqueue(QwenRequestContext context)
    {
        lock (Sync)
        {
            if (context != null && context.RequestId != 0 &&
                Waiting.Exists(request => request.Id == context.RequestId))
                return context.RequestId;

            long id = ++nextId;
            Waiting.Add(new Request
            {
                Id = id,
                Actor = context?.Actor,
                NpcId = context?.NpcId,
                Target = context?.Target,
                Work = context?.Work ?? "텍스트 생성",
                QueuedAt = Stopwatch.GetTimestamp()
            });
            if (context != null)
                context.RequestId = id;
            return id;
        }
    }

    internal static void CancelWait(long id)
    {
        lock (Sync)
            Waiting.RemoveAll(request => request.Id == id);
    }

    internal static void Start(long id)
    {
        lock (Sync)
        {
            int index = Waiting.FindIndex(request => request.Id == id);
            if (index < 0)
                return;
            running = Waiting[index];
            Waiting.RemoveAt(index);
            running.StartedAt = Stopwatch.GetTimestamp();
        }
    }

    internal static void Complete(long id, bool failed)
    {
        lock (Sync)
        {
            Request finished;
            if (running.Id == id)
            {
                finished = running;
                running = default;
            }
            else
            {
                int index = Waiting.FindIndex(request => request.Id == id);
                if (index < 0)
                    return;
                finished = Waiting[index];
                Waiting.RemoveAt(index);
            }

            if (finished.FinishedAt == 0)
                finished.FinishedAt = Stopwatch.GetTimestamp();
            finished.Failed = failed;
            latest = finished;
        }
    }

    internal static void StopTiming(long id)
    {
        lock (Sync)
        {
            if (running.Id == id)
                running.FinishedAt = Stopwatch.GetTimestamp();
        }
    }

    internal static void ReportOutcome(long id, string outcome, bool failed = false)
    {
        lock (Sync)
        {
            if (id == 0 || latest.Id != id)
                return;
            latest.Outcome = outcome;
            latest.Failed |= failed;
        }
    }

    internal static void Snapshot(List<Request> waiting,
        out ModelState state, out string info, out Request active, out Request completed)
    {
        lock (Sync)
        {
            waiting.Clear();
            waiting.AddRange(Waiting);
            state = model;
            info = backend;
            active = running;
            completed = latest;
        }
    }
}
