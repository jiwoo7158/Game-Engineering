using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using NPCLevel = INPCLevelBehaviour.NPCLevel;

/// <summary>Observes completed allocations. Does not call AI, change levels or store NPC knowledge.</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(PlayerDistanceLevelController))]
public sealed class NPCAllocationRecorder : MonoBehaviour
{
    [Tooltip("Experiment label, e.g. distant-event-distance or distant-event-combined. Changing it starts a new file.")]
    [SerializeField] private string conditionLabel = "unlabelled";
    [Tooltip("Optional check-in number / model / scene setup notes for joining the team's measurements.")]
    [SerializeField] private string experimentNotes = "";
    [SerializeField, Min(0.1f)] private float flushIntervalSeconds = 1f;
    [Header("Runtime status")]
    [SerializeField] private string runId;
    [SerializeField] private string csvPath;
    [SerializeField] private long recordedSnapshots;
    [SerializeField] private string status = "Waiting for allocation";

    [Serializable]
    private sealed class RunSettings
    {
        public int schemaVersion = 1;
        public string scope = "allocation-only; not AI cost, perception, memory or action completion";
        public string runId, startedUtc, scenePath, conditionLabel, experimentNotes, unityVersion;
        public int controllerInstanceId;
        public PlayerDistanceLevelController.PolicySettings policy;
    }

    private PlayerDistanceLevelController controller;
    private StreamWriter writer;
    private string settingsKey;
    private string activeConditionLabel;
    private double startedRealtime;
    private double nextFlush;
    private bool failed;
    private readonly List<PlayerDistanceLevelController.Decision> activeRows = new();
    private readonly HashSet<string> identities = new(StringComparer.Ordinal);

    private const string Header = "row_type,run_id,condition,utc,evaluation_sequence,frame,game_time,realtime,elapsed_real_seconds,time_scale,policy,budget_limited,effective_limit,active_npcs,candidate_l2,allocated_l2,actual_l2,actual_l3,conversations,ids_valid,npc_id,npc_name,role,npc_instance_id,player_x,player_y,player_z,npc_x,npc_y,npc_z,distance_m,distance_score,character_importance,event_importance,combined_score,allocation_priority,selected_priority_event_id,distance_level,requested_level,processing_level,actual_level,budget_deferred,greeting_requested,talking,force_level3_test,reason";

    private void OnEnable()
    {
        controller = GetComponent<PlayerDistanceLevelController>();
        failed = false;
        controller.AllocationEvaluated -= OnAllocation;
        controller.AllocationEvaluated += OnAllocation;
        status = "Waiting for allocation";
    }

    private void OnDisable()
    {
        if (controller != null) controller.AllocationEvaluated -= OnAllocation;
        CloseRun("recorder_disabled");
    }

    private void OnApplicationQuit() => CloseRun("application_quit");

    private void LateUpdate()
    {
        if (writer == null) return;
        if (controller == null || !controller.isActiveAndEnabled)
        {
            CloseRun("allocator_disabled");
            return;
        }
        if (controller.IsFixedProcessingLevel)
        {
            CloseRun("fixed_level_mode");
            return;
        }
        if (Time.realtimeSinceStartupAsDouble < nextFlush) return;
        try
        {
            writer.Flush();
            nextFlush = Time.realtimeSinceStartupAsDouble + Mathf.Max(0.1f, flushIntervalSeconds);
        }
        catch (Exception error) { Fail(error); }
    }

    [ContextMenu("Start New Recording Run")]
    public void StartNewRecordingRun()
    {
        if (!Application.isPlaying) return;
        CloseRun("manual_new_run");
        failed = false;
        status = "Waiting for next allocation";
    }

    private void OnAllocation(PlayerDistanceLevelController source)
    {
        if (!isActiveAndEnabled || failed) return;
        try
        {
            var settings = source.CapturePolicySettings();
            string key = JsonUtility.ToJson(settings) + "\n" + conditionLabel + "\n" +
                experimentNotes + "\n" + gameObject.scene.path;
            if (writer == null || settingsKey != key)
            {
                CloseRun("settings_changed");
                if (failed) return;
                OpenRun(settings, key);
            }

            activeRows.Clear();
            identities.Clear();
            bool validIds = true;
            int candidates = 0, actualL2 = 0, actualL3 = 0;
            foreach (var row in source.Decisions)
            {
                if (row.controller == null || !row.controller.isActiveAndEnabled) continue;
                activeRows.Add(row);
                if (string.IsNullOrWhiteSpace(row.npcId) || !identities.Add(row.npcId)) validIds = false;
                bool talking = row.interaction != null && row.interaction.IsTalking;
                if (!talking && row.requestedLevel == NPCLevel.Level2) candidates++;
                if (row.actualLevel == NPCLevel.Level2) actualL2++;
                if (row.actualLevel == NPCLevel.Level3) actualL3++;
            }
            // Serialize synchronously: Decision objects are mutable and reused by the allocator.
            string utc = DateTime.UtcNow.ToString("O");
            double realtime = Time.realtimeSinceStartupAsDouble;
            if (activeRows.Count == 0)
                WriteRow("empty", null, utc, realtime, candidates, actualL2, actualL3, validIds);
            else
                foreach (var row in activeRows)
                    WriteRow("snapshot", row, utc, realtime, candidates, actualL2, actualL3, validIds);
            recordedSnapshots++;
            status = validIds ? "Recording allocations" : "Recording: empty or duplicate NPC IDs";
        }
        catch (Exception error) { Fail(error); }
    }

    private void OpenRun(PlayerDistanceLevelController.PolicySettings settings, string key)
    {
        runId = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fff") + "_" + Guid.NewGuid().ToString("N");
        string directory;
#if UNITY_EDITOR
        directory = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Logs", "NPCAllocation"));
#else
        directory = Path.Combine(Application.persistentDataPath, "Logs", "NPCAllocation");
#endif
        Directory.CreateDirectory(directory);
        string stem = Path.Combine(directory, "NPCAllocation_" + runId);
        var metadata = new RunSettings
        {
            runId = runId, startedUtc = DateTime.UtcNow.ToString("O"),
            scenePath = gameObject.scene.path, conditionLabel = conditionLabel,
            experimentNotes = experimentNotes, unityVersion = Application.unityVersion,
            controllerInstanceId = controller.GetInstanceID(), policy = settings
        };
        File.WriteAllText(stem + "_settings.json", JsonUtility.ToJson(metadata, true), new UTF8Encoding(false));
        csvPath = stem + "_allocations.csv";
        writer = new StreamWriter(new FileStream(csvPath, FileMode.CreateNew, FileAccess.Write, FileShare.Read), new UTF8Encoding(true));
        writer.WriteLine(Header);
        writer.Flush();
        settingsKey = key;
        activeConditionLabel = conditionLabel;
        startedRealtime = Time.realtimeSinceStartupAsDouble;
        nextFlush = startedRealtime + Mathf.Max(0.1f, flushIntervalSeconds);
        recordedSnapshots = 0;
        Debug.Log($"[NPCAllocation] Run={runId} Policy={settings.mode} Limit={settings.effectiveLimit} CSV={csvPath}", this);
    }

    private void WriteRow(string kind, PlayerDistanceLevelController.Decision row, string utc,
        double realtime, int candidates, int actualL2, int actualL3, bool validIds)
    {
        Vector3 playerPosition = controller.transform.position;
        Vector3 npcPosition = row != null ? row.controller.transform.position : Vector3.zero;
        bool talking = row != null && row.interaction != null && row.interaction.IsTalking;
        writer.WriteLine(NPCAllocationCsv.Row(
            kind, runId, activeConditionLabel, utc, controller.EvaluationSequence, Time.frameCount,
            Time.time, realtime, realtime - startedRealtime, Time.timeScale,
            controller.CurrentSelectionMode, controller.IsBudgetLimited, controller.EffectiveLevel2Limit,
            activeRows.Count, candidates, controller.AllocatedLevel2Count, actualL2, actualL3,
            controller.ConversationCount, validIds,
            row?.npcId, row?.npcName, row?.role, row != null ? (object)row.controller.GetInstanceID() : null,
            playerPosition.x, playerPosition.y, playerPosition.z,
            row != null ? (object)npcPosition.x : null, row != null ? (object)npcPosition.y : null, row != null ? (object)npcPosition.z : null,
            row?.distanceMetres, row?.distanceScore, row?.characterImportance, row?.eventImportance,
            row?.totalScore, row?.allocationPriority, row?.eventId, row?.distanceLevel, row?.requestedLevel,
            // Reserved legacy column: greeting-based allocation was removed upstream.
            row?.processingLevel, row?.actualLevel, row?.budgetDeferred, false,
            row != null ? (object)talking : null, row != null ? (object)row.controller.IsLevel3TestOverride : null, row?.reason));
    }

    private void CloseRun(string reason)
    {
        var closing = writer;
        writer = null;
        settingsKey = null;
        if (closing == null) return;
        try
        {
            // Terminal timestamp only; not an additional allocation sample.
            var cells = new object[46];
            cells[0] = "run_end"; cells[1] = runId; cells[2] = activeConditionLabel;
            cells[3] = DateTime.UtcNow.ToString("O"); cells[5] = Time.frameCount;
            cells[6] = Time.time; cells[7] = Time.realtimeSinceStartupAsDouble;
            cells[8] = Time.realtimeSinceStartupAsDouble - startedRealtime; cells[45] = reason;
            closing.WriteLine(NPCAllocationCsv.Row(cells));
        }
        catch (Exception error) { failed = true; Debug.LogWarning($"[NPCAllocation] Close failed: {error.Message}", this); }
        finally
        {
            try { closing.Dispose(); }
            catch (Exception error) { failed = true; Debug.LogWarning($"[NPCAllocation] Flush failed: {error.Message}", this); }
        }
        status = failed ? "Stopped: file error" : "Stopped: " + reason;
    }

    private void Fail(Exception error)
    {
        failed = true;
        CloseRun("file_error");
        status = "Stopped: " + error.Message;
        Debug.LogWarning($"[NPCAllocation] Recording stopped; allocation continues. {error.Message}", this);
    }
}
