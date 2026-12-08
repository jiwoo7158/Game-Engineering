using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using UnityEngine;
using Debug = UnityEngine.Debug;

[DisallowMultipleComponent]
public sealed class AIMetricsRecorder : MonoBehaviour
{
    [SerializeField, Min(0.1f)] private float hardwareSampleInterval = 1f;
    [SerializeField] private bool excludeFirstRequestAsWarmup = true;

    [Header("Automatic Dialogue Measurement")]
    [SerializeField] private NPCInteraction automaticMeasurementNpc;
    [SerializeField] private LocalQwenDialogueReplyProvider automaticDialogueProvider;
    [SerializeField, Min(1)] private int automaticRequestCount = 10;
    [SerializeField, Min(0f)] private float automaticRequestInterval = 0.25f;
    [SerializeField, TextArea] private string[] automaticPrompts =
    {
        "안녕? 지금 기분을 짧게 말해줘.",
        "오늘 무엇을 했는지 짧게 말해줘.",
        "지금 주변 상황을 짧게 설명해줘.",
        "좋아하는 것을 하나만 말해줘.",
        "나에게 짧게 인사해줘.",
        "너의 이름을 짧게 알려줘.",
        "지금 가장 하고 싶은 일을 말해줘.",
        "최근에 기억나는 일을 하나 말해줘.",
        "좋아하는 음식 하나를 말해줘.",
        "싫어하는 것을 하나 말해줘.",
        "지금 어디로 가고 있는지 말해줘.",
        "플레이어를 보고 어떤 생각이 드는지 말해줘.",
        "오늘의 목표를 한 문장으로 말해줘.",
        "최근에 놀랐던 일을 짧게 말해줘.",
        "지금 걱정되는 것이 있는지 말해줘.",
        "기분이 좋아지는 일을 하나 말해줘.",
        "쉬는 시간에는 무엇을 하는지 말해줘.",
        "가장 소중한 기억을 짧게 말해줘.",
        "도움이 필요한 일이 있는지 말해줘.",
        "나에게 질문 하나를 해줘.",
        "지금 들리는 소리가 있는지 말해줘.",
        "오늘 만난 사람에 대해 말해줘.",
        "가고 싶은 장소를 하나 말해줘.",
        "지금 상태를 한 단어로 말해줘.",
        "대화를 마치며 짧게 인사해줘."
    };

    private static readonly object RequestLock = new();
    private static readonly List<RequestRecord> Requests = new();
    private static int nextRequestId;
    private static int activeRequestId;
    private static int modelInitialized;
    private static int recordingEnabled;

    private readonly Dictionary<int, PerformanceAggregate> performanceByRequest = new();
    private readonly FrameTiming[] frameTimings = new FrameTiming[1];

    private Process process;
    private TimeSpan previousCpuTime;
    private long previousCpuTimestamp;
    private float hardwareTimer;
    private double latestCpuPercent = double.NaN;
    private double latestGpuPercent = double.NaN;
    private DateTime sessionStartedAt;
    private bool recordingActive;
    private bool liveDisplay;
    private bool saved;
    private Coroutine automaticMeasurementRoutine;
    private NPCMemoryStore recordedMemoryStore;
    private readonly HashSet<string> memoryIdsAtRecordingStart = new();

    internal event Action<double, double> HardwareSampled;

    internal void SetLiveDisplay(bool active)
    {
        if (liveDisplay == active)
            return;
        liveDisplay = active;
        if (active && !recordingActive && process != null)
        {
            hardwareTimer = 0f;
            previousCpuTime = process.TotalProcessorTime;
            previousCpuTimestamp = Stopwatch.GetTimestamp();
        }
    }

#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
    private WindowsGpuSampler gpuSampler;
#endif

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStaticState()
    {
        lock (RequestLock)
        {
            Requests.Clear();
            nextRequestId = 0;
            activeRequestId = 0;
            modelInitialized = 0;
            recordingEnabled = 0;
        }
    }

    private void Awake()
    {
        sessionStartedAt = DateTime.Now;
        process = Process.GetCurrentProcess();
        previousCpuTime = process.TotalProcessorTime;
        previousCpuTimestamp = Stopwatch.GetTimestamp();

#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
        gpuSampler = new WindowsGpuSampler(process.Id);
#endif
    }

    private void Update()
    {
        bool collectCsv = recordingActive && Volatile.Read(ref modelInitialized) != 0;
        if (!collectCsv && !liveDisplay)
        {
            return;
        }

        PerformanceAggregate aggregate = null;
        if (collectCsv)
        {
            aggregate = GetAggregate(Volatile.Read(ref activeRequestId));
            double frameTimeMs = Time.unscaledDeltaTime * 1000.0;
            if (frameTimeMs > 0.0)
                aggregate.AddFrame(frameTimeMs);

            FrameTimingManager.CaptureFrameTimings();
            if (FrameTimingManager.GetLatestTimings(1, frameTimings) > 0)
                aggregate.AddFrameTiming(frameTimings[0].cpuFrameTime, frameTimings[0].gpuFrameTime);
        }

        hardwareTimer += Time.unscaledDeltaTime;
        if (hardwareTimer < hardwareSampleInterval)
        {
            return;
        }

        hardwareTimer = 0f;
        SampleCpuUsage();
        double liveGpuPercent = double.NaN;

#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
        if (gpuSampler != null && gpuSampler.TrySample(out double gpuPercent))
        {
            latestGpuPercent = gpuPercent;
            liveGpuPercent = gpuPercent;
        }
#endif

        aggregate?.AddHardware(latestCpuPercent, latestGpuPercent);
        if (liveDisplay)
            HardwareSampled?.Invoke(latestCpuPercent, liveGpuPercent);
    }

    private void OnApplicationQuit()
    {
        if (recordingActive)
        {
            Interlocked.Exchange(ref recordingEnabled, 0);
            SaveCsv();
            recordingActive = false;
        }
    }

    private void OnDestroy()
    {
        if (recordingActive)
        {
            Interlocked.Exchange(ref recordingEnabled, 0);
            SaveCsv();
            recordingActive = false;
        }

#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
        gpuSampler?.Dispose();
        gpuSampler = null;
#endif

        process?.Dispose();
        process = null;
    }

    internal static int BeginRequest()
    {
        if (Volatile.Read(ref recordingEnabled) == 0)
        {
            return 0;
        }

        int id = Interlocked.Increment(ref nextRequestId);
        var record = new RequestRecord
        {
            Id = id,
            StartedTimestamp = Stopwatch.GetTimestamp()
        };

        lock (RequestLock)
        {
            Requests.Add(record);
        }

        Interlocked.Exchange(ref activeRequestId, id);
        return id;
    }

    internal static void NotifyModelInitialized()
    {
        Interlocked.Exchange(ref modelInitialized, 1);
    }

    [ContextMenu("측정 시작")]
    public void StartRecording()
    {
        if (!Application.isPlaying)
        {
            Debug.LogWarning("AI 성능 측정은 플레이 중에만 시작할 수 있습니다.", this);
            return;
        }
        if (recordingActive)
        {
            return;
        }

        lock (RequestLock)
        {
            Requests.Clear();
            nextRequestId = 0;
            activeRequestId = 0;
        }

        performanceByRequest.Clear();
        CaptureMemoryBaseline();
        sessionStartedAt = DateTime.Now;
        hardwareTimer = 0f;
        saved = false;

        if (process != null)
        {
            previousCpuTime = process.TotalProcessorTime;
            previousCpuTimestamp = Stopwatch.GetTimestamp();
        }

        recordingActive = true;
        Interlocked.Exchange(ref recordingEnabled, 1);
        Debug.Log("AI 성능 측정을 시작했습니다.", this);
    }

    [ContextMenu("자동 NPC 대화 측정 시작")]
    public void StartAutomaticDialogueMeasurement()
    {
        if (!Application.isPlaying)
        {
            Debug.LogWarning("자동 NPC 대화 측정은 플레이 중에만 시작할 수 있습니다.", this);
            return;
        }
        if (recordingActive || automaticMeasurementRoutine != null)
        {
            Debug.LogWarning("이미 AI 성능 측정이 진행 중입니다.", this);
            return;
        }
        if (automaticMeasurementNpc == null || automaticDialogueProvider == null)
        {
            Debug.LogWarning("자동 측정 대상 NPC와 대화 Provider를 지정해 주세요.", this);
            return;
        }
        if (!automaticMeasurementNpc.TryGetComponent(out NPCMemoryStore _))
        {
            Debug.LogWarning("자동 측정 대상 NPC에 NPCMemoryStore가 없습니다.", automaticMeasurementNpc);
            return;
        }
        if (automaticPrompts == null || automaticPrompts.Length == 0)
        {
            Debug.LogWarning("자동 측정에 사용할 대사를 하나 이상 입력해 주세요.", this);
            return;
        }

        automaticMeasurementRoutine = StartCoroutine(RunAutomaticDialogueMeasurement());
    }

    private IEnumerator RunAutomaticDialogueMeasurement()
    {
        StartRecording();

        int requestCount = Mathf.Max(1, automaticRequestCount);
        for (int index = 0; index < requestCount; index++)
        {
            string prompt = automaticPrompts[index % automaticPrompts.Length];
            if (string.IsNullOrWhiteSpace(prompt))
                prompt = "짧게 인사해줘.";

            Debug.Log(
                $"[AI Metrics] 자동 질문 {index + 1}/{requestCount}: {prompt}",
                this);

            yield return automaticDialogueProvider.RequestMeasuredReply(
                automaticMeasurementNpc,
                prompt,
                _ => { });

            if (automaticRequestInterval > 0f && index + 1 < requestCount)
                yield return new WaitForSecondsRealtime(automaticRequestInterval);
        }

        StopRecordingAndSave();
        automaticMeasurementRoutine = null;
    }

    [ContextMenu("측정 종료 및 저장")]
    public void StopRecordingAndSave()
    {
        if (!recordingActive)
        {
            return;
        }
        if (Volatile.Read(ref activeRequestId) != 0)
        {
            Debug.LogWarning("AI 응답 생성이 끝난 뒤 측정을 종료해 주세요.", this);
            return;
        }

        Interlocked.Exchange(ref recordingEnabled, 0);
        SaveCsv();
        recordingActive = false;
    }

    internal static void EndRequest(
        int requestId,
        bool success,
        int promptTokens,
        int generatedTokens,
        string error)
    {
        long finishedTimestamp = Stopwatch.GetTimestamp();

        lock (RequestLock)
        {
            RequestRecord record = Requests.Find(item => item.Id == requestId);
            if (record != null && !record.Completed)
            {
                record.Completed = true;
                record.Success = success;
                record.PromptTokens = promptTokens;
                record.GeneratedTokens = generatedTokens;
                record.Error = error ?? string.Empty;
                record.ResponseMilliseconds =
                    (finishedTimestamp - record.StartedTimestamp) * 1000.0 / Stopwatch.Frequency;
            }
        }

        Interlocked.CompareExchange(ref activeRequestId, 0, requestId);
    }

    private PerformanceAggregate GetAggregate(int requestId)
    {
        if (!performanceByRequest.TryGetValue(requestId, out PerformanceAggregate aggregate))
        {
            aggregate = new PerformanceAggregate();
            performanceByRequest.Add(requestId, aggregate);
        }

        return aggregate;
    }

    private void SampleCpuUsage()
    {
        if (process == null)
        {
            return;
        }

        long currentTimestamp = Stopwatch.GetTimestamp();
        TimeSpan currentCpuTime = process.TotalProcessorTime;
        double elapsedSeconds =
            (currentTimestamp - previousCpuTimestamp) / (double)Stopwatch.Frequency;

        if (elapsedSeconds > 0.0)
        {
            double usedCpuSeconds = (currentCpuTime - previousCpuTime).TotalSeconds;
            latestCpuPercent = Math.Max(
                0.0,
                Math.Min(100.0, usedCpuSeconds / elapsedSeconds / Environment.ProcessorCount * 100.0));
        }

        previousCpuTime = currentCpuTime;
        previousCpuTimestamp = currentTimestamp;
    }

    private void SaveCsv()
    {
        if (saved)
        {
            return;
        }
        saved = true;

        List<RequestRecord> requests;
        lock (RequestLock)
        {
            requests = Requests.Select(item => item.Copy()).ToList();
        }

        string directory = GetOutputDirectory();
        Directory.CreateDirectory(directory);

        string fileName = $"AI_Metrics_{sessionStartedAt:yyyyMMdd_HHmmss}.csv";
        string path = Path.Combine(directory, fileName);
        var csv = new StringBuilder();
        csv.AppendLine(
            "RowType,Memory,RelatedEntityId,Importance,Sentiment,Tags," +
            "RequestId,IsWarmup,Success,ResponseMs,PromptTokens,OutputTokens," +
            "TotalTokens,TotalCalls,MeasuredCalls,SuccessfulCalls,FailedCalls," +
            "AverageResponseMs,P95ResponseMs,AverageFPS,AverageFrameTimeMs," +
            "P95FrameTimeMs,AverageCPUPercent,AverageGPUPercent," +
            "AverageCPUFrameTimeMs,AverageGPUFrameTimeMs,Error");

        performanceByRequest.TryGetValue(0, out PerformanceAggregate idlePerformance);
        AppendRow(csv, "Idle", 0, false, true, 0.0, 0, 0, 0, 0, 0, 0, 0,
            0.0, 0.0, idlePerformance, string.Empty, null);

        Queue<NPCMemoryEntry> dialogueMemories = GetNewDialogueMemories();

        foreach (RequestRecord request in requests)
        {
            bool isWarmup = excludeFirstRequestAsWarmup && request.Id == 1;
            performanceByRequest.TryGetValue(request.Id, out PerformanceAggregate performance);
            NPCMemoryEntry memory = request.Success && dialogueMemories.Count > 0
                ? dialogueMemories.Dequeue()
                : null;
            AppendRow(
                csv,
                "Request",
                request.Id,
                isWarmup,
                request.Success,
                request.ResponseMilliseconds,
                request.PromptTokens,
                request.GeneratedTokens,
                request.PromptTokens + request.GeneratedTokens,
                0,
                0,
                0,
                0,
                0.0,
                0.0,
                performance,
                request.Error,
                memory);
        }

        List<RequestRecord> measuredRequests = requests
            .Where(item => item.Completed && (!excludeFirstRequestAsWarmup || item.Id != 1))
            .ToList();
        List<RequestRecord> successfulMeasuredRequests = measuredRequests
            .Where(item => item.Success)
            .ToList();

        var measuredPerformance = new PerformanceAggregate();
        foreach (RequestRecord request in measuredRequests)
        {
            if (performanceByRequest.TryGetValue(request.Id, out PerformanceAggregate performance))
            {
                measuredPerformance.Merge(performance);
            }
        }

        double averageResponse = successfulMeasuredRequests.Count > 0
            ? successfulMeasuredRequests.Average(item => item.ResponseMilliseconds)
            : 0.0;
        double p95Response = Percentile95(
            successfulMeasuredRequests.Select(item => item.ResponseMilliseconds).ToList());

        AppendRow(
            csv,
            "Summary",
            0,
            false,
            measuredRequests.All(item => item.Success),
            0.0,
            successfulMeasuredRequests.Sum(item => item.PromptTokens),
            successfulMeasuredRequests.Sum(item => item.GeneratedTokens),
            successfulMeasuredRequests.Sum(item => item.PromptTokens + item.GeneratedTokens),
            requests.Count,
            measuredRequests.Count,
            measuredRequests.Count(item => item.Success),
            measuredRequests.Count(item => !item.Success),
            averageResponse,
            p95Response,
            measuredPerformance,
            string.Empty,
            null);

        File.WriteAllText(path, csv.ToString(), new UTF8Encoding(true));

#if UNITY_EDITOR
        UnityEditor.AssetDatabase.Refresh();
#endif

        Debug.Log($"AI 성능 측정 결과 저장 완료: {path}", this);
    }

    private static string GetOutputDirectory()
    {
#if UNITY_EDITOR
        return Path.GetFullPath(Path.Combine(Application.dataPath, "AI", "Metrics"));
#else
        return Path.GetFullPath(Path.Combine(Application.dataPath, "..", "AI_Metrics"));
#endif
    }

    private static void AppendRow(
        StringBuilder csv,
        string rowType,
        int requestId,
        bool isWarmup,
        bool success,
        double responseMs,
        int promptTokens,
        int outputTokens,
        int totalTokens,
        int totalCalls,
        int measuredCalls,
        int successfulCalls,
        int failedCalls,
        double averageResponseMs,
        double p95ResponseMs,
        PerformanceAggregate performance,
        string error,
        NPCMemoryEntry memory)
    {
        csv.Append(Csv(rowType)).Append(',')
            .Append(Csv(memory?.Content)).Append(',')
            .Append(Csv(memory?.RelatedEntityId)).Append(',')
            .Append(memory != null ? Number(memory.Importance) : string.Empty).Append(',')
            .Append(memory != null ? Number(memory.Sentiment) : string.Empty).Append(',')
            .Append(Csv(memory != null ? string.Join("|", memory.Tags) : string.Empty)).Append(',')
            .Append(requestId).Append(',')
            .Append(isWarmup ? "true" : "false").Append(',')
            .Append(success ? "true" : "false").Append(',')
            .Append(Number(responseMs)).Append(',')
            .Append(promptTokens).Append(',')
            .Append(outputTokens).Append(',')
            .Append(totalTokens).Append(',')
            .Append(totalCalls).Append(',')
            .Append(measuredCalls).Append(',')
            .Append(successfulCalls).Append(',')
            .Append(failedCalls).Append(',')
            .Append(Number(averageResponseMs)).Append(',')
            .Append(Number(p95ResponseMs)).Append(',')
            .Append(Number(performance?.AverageFps ?? double.NaN)).Append(',')
            .Append(Number(performance?.AverageFrameTimeMs ?? double.NaN)).Append(',')
            .Append(Number(performance?.P95FrameTimeMs ?? double.NaN)).Append(',')
            .Append(Number(performance?.AverageCpuPercent ?? double.NaN)).Append(',')
            .Append(Number(performance?.AverageGpuPercent ?? double.NaN)).Append(',')
            .Append(Number(performance?.AverageCpuFrameTimeMs ?? double.NaN)).Append(',')
            .Append(Number(performance?.AverageGpuFrameTimeMs ?? double.NaN)).Append(',')
            .Append(Csv(error))
            .AppendLine();
    }

    private void CaptureMemoryBaseline()
    {
        memoryIdsAtRecordingStart.Clear();
        recordedMemoryStore = null;

        if (automaticMeasurementNpc == null ||
            !automaticMeasurementNpc.TryGetComponent(out recordedMemoryStore))
        {
            return;
        }

        foreach (NPCMemoryEntry memory in recordedMemoryStore.Memories)
            memoryIdsAtRecordingStart.Add(memory.MemoryId);
    }

    private Queue<NPCMemoryEntry> GetNewDialogueMemories()
    {
        var result = new Queue<NPCMemoryEntry>();
        if (recordedMemoryStore == null)
            return result;

        IEnumerable<NPCMemoryEntry> memories = recordedMemoryStore.Memories
            .Where(memory =>
                memory.Type == NPCMemoryType.Dialogue &&
                !memoryIdsAtRecordingStart.Contains(memory.MemoryId))
            .OrderBy(memory => memory.CreatedUtc);

        foreach (NPCMemoryEntry memory in memories)
            result.Enqueue(memory);

        return result;
    }

    private static string Number(double value)
    {
        return double.IsNaN(value)
            ? string.Empty
            : value.ToString("0.###", CultureInfo.InvariantCulture);
    }

    private static string Csv(string value)
    {
        string safe = value ?? string.Empty;
        return '"' + safe.Replace("\"", "\"\"") + '"';
    }

    private static double Percentile95(List<double> values)
    {
        if (values.Count == 0)
        {
            return 0.0;
        }

        values.Sort();
        int index = Math.Max(0, (int)Math.Ceiling(values.Count * 0.95) - 1);
        return values[index];
    }

    private sealed class RequestRecord
    {
        public int Id;
        public long StartedTimestamp;
        public bool Completed;
        public bool Success;
        public int PromptTokens;
        public int GeneratedTokens;
        public double ResponseMilliseconds;
        public string Error = string.Empty;

        public RequestRecord Copy()
        {
            return (RequestRecord)MemberwiseClone();
        }
    }

    private sealed class PerformanceAggregate
    {
        private readonly List<double> frameTimes = new();
        private double frameTimeTotal;
        private double cpuPercentTotal;
        private int cpuPercentCount;
        private double gpuPercentTotal;
        private int gpuPercentCount;
        private double cpuFrameTimeTotal;
        private int cpuFrameTimeCount;
        private double gpuFrameTimeTotal;
        private int gpuFrameTimeCount;

        public double AverageFrameTimeMs => frameTimes.Count > 0
            ? frameTimeTotal / frameTimes.Count
            : double.NaN;
        public double AverageFps => frameTimes.Count > 0 && frameTimeTotal > 0.0
            ? frameTimes.Count * 1000.0 / frameTimeTotal
            : double.NaN;
        public double P95FrameTimeMs => frameTimes.Count > 0
            ? Percentile95(new List<double>(frameTimes))
            : double.NaN;
        public double AverageCpuPercent => cpuPercentCount > 0
            ? cpuPercentTotal / cpuPercentCount
            : double.NaN;
        public double AverageGpuPercent => gpuPercentCount > 0
            ? gpuPercentTotal / gpuPercentCount
            : double.NaN;
        public double AverageCpuFrameTimeMs => cpuFrameTimeCount > 0
            ? cpuFrameTimeTotal / cpuFrameTimeCount
            : double.NaN;
        public double AverageGpuFrameTimeMs => gpuFrameTimeCount > 0
            ? gpuFrameTimeTotal / gpuFrameTimeCount
            : double.NaN;

        public void AddFrame(double frameTimeMs)
        {
            frameTimes.Add(frameTimeMs);
            frameTimeTotal += frameTimeMs;
        }

        public void AddHardware(double cpuPercent, double gpuPercent)
        {
            if (!double.IsNaN(cpuPercent))
            {
                cpuPercentTotal += cpuPercent;
                cpuPercentCount++;
            }

            if (!double.IsNaN(gpuPercent))
            {
                gpuPercentTotal += gpuPercent;
                gpuPercentCount++;
            }
        }

        public void AddFrameTiming(double cpuFrameTimeMs, double gpuFrameTimeMs)
        {
            if (cpuFrameTimeMs > 0.0)
            {
                cpuFrameTimeTotal += cpuFrameTimeMs;
                cpuFrameTimeCount++;
            }

            if (gpuFrameTimeMs > 0.0)
            {
                gpuFrameTimeTotal += gpuFrameTimeMs;
                gpuFrameTimeCount++;
            }
        }

        public void Merge(PerformanceAggregate other)
        {
            frameTimes.AddRange(other.frameTimes);
            frameTimeTotal += other.frameTimeTotal;
            cpuPercentTotal += other.cpuPercentTotal;
            cpuPercentCount += other.cpuPercentCount;
            gpuPercentTotal += other.gpuPercentTotal;
            gpuPercentCount += other.gpuPercentCount;
            cpuFrameTimeTotal += other.cpuFrameTimeTotal;
            cpuFrameTimeCount += other.cpuFrameTimeCount;
            gpuFrameTimeTotal += other.gpuFrameTimeTotal;
            gpuFrameTimeCount += other.gpuFrameTimeCount;
        }
    }

#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
    private sealed class WindowsGpuSampler : IDisposable
    {
        private const uint PdhFormatDouble = 0x00000200;
        private const uint PdhMoreData = 0x800007D2;

        private readonly string processMarker;
        private IntPtr query;
        private IntPtr counter;

        public WindowsGpuSampler(int processId)
        {
            processMarker = $"pid_{processId}_";

            if (PdhOpenQuery(null, IntPtr.Zero, out query) != 0 ||
                PdhAddEnglishCounter(
                    query,
                    @"\GPU Engine(*)\Utilization Percentage",
                    IntPtr.Zero,
                    out counter) != 0)
            {
                Dispose();
                return;
            }

            PdhCollectQueryData(query);
        }

        public bool TrySample(out double percent)
        {
            percent = 0.0;
            if (query == IntPtr.Zero || counter == IntPtr.Zero || PdhCollectQueryData(query) != 0)
            {
                return false;
            }

            uint bufferSize = 0;
            uint itemCount = 0;
            uint status = PdhGetFormattedCounterArray(
                counter,
                PdhFormatDouble,
                ref bufferSize,
                ref itemCount,
                IntPtr.Zero);
            if (status != PdhMoreData || bufferSize == 0 || itemCount == 0)
            {
                return false;
            }

            IntPtr buffer = Marshal.AllocHGlobal((int)bufferSize);
            try
            {
                status = PdhGetFormattedCounterArray(
                    counter,
                    PdhFormatDouble,
                    ref bufferSize,
                    ref itemCount,
                    buffer);
                if (status != 0)
                {
                    return false;
                }

                int itemSize = Marshal.SizeOf<PdhCounterValueItem>();
                double total = 0.0;
                for (int index = 0; index < itemCount; index++)
                {
                    IntPtr itemPointer = IntPtr.Add(buffer, index * itemSize);
                    PdhCounterValueItem item =
                        Marshal.PtrToStructure<PdhCounterValueItem>(itemPointer);
                    string instanceName = Marshal.PtrToStringUni(item.Name) ?? string.Empty;

                    if (instanceName.IndexOf(processMarker, StringComparison.OrdinalIgnoreCase) >= 0 &&
                        item.Value.Status == 0 &&
                        !double.IsNaN(item.Value.DoubleValue))
                    {
                        total += Math.Max(0.0, item.Value.DoubleValue);
                    }
                }

                percent = Math.Min(100.0, total);
                return true;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        public void Dispose()
        {
            if (query != IntPtr.Zero)
            {
                PdhCloseQuery(query);
                query = IntPtr.Zero;
                counter = IntPtr.Zero;
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PdhCounterValue
        {
            public uint Status;
            public double DoubleValue;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PdhCounterValueItem
        {
            public IntPtr Name;
            public PdhCounterValue Value;
        }

        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        private static extern uint PdhOpenQuery(
            string dataSource,
            IntPtr userData,
            out IntPtr query);

        [DllImport("pdh.dll", EntryPoint = "PdhAddEnglishCounterW", CharSet = CharSet.Unicode)]
        private static extern uint PdhAddEnglishCounter(
            IntPtr query,
            string fullCounterPath,
            IntPtr userData,
            out IntPtr counter);

        [DllImport("pdh.dll")]
        private static extern uint PdhCollectQueryData(IntPtr query);

        [DllImport("pdh.dll", EntryPoint = "PdhGetFormattedCounterArrayW")]
        private static extern uint PdhGetFormattedCounterArray(
            IntPtr counter,
            uint format,
            ref uint bufferSize,
            ref uint itemCount,
            IntPtr itemBuffer);

        [DllImport("pdh.dll")]
        private static extern uint PdhCloseQuery(IntPtr query);
    }
#endif
}
