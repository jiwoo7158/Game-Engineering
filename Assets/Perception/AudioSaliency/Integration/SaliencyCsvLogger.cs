using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using GameEngineering.Perception.AudioSaliency;
using UnityEngine;
using UnityEngine.InputSystem;

namespace GameEngineering.Perception.AudioSaliency.Integration
{
    /// <summary>
    /// 계산 결과를 CSV로 저장한다(소리 1회 × 범위 안 NPC 1명 = 1행, 마스킹 포함).
    /// 저장 위치: 에디터는 프로젝트 폴더/Logs/SaliencyLogs, 빌드는 실행 파일 옆/Logs/SaliencyLogs.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("Audio Saliency/Saliency CSV Logger")]
    public sealed class SaliencyCsvLogger : MonoBehaviour
    {
        private const string Header =
            "time,event_id,sound,source,source_db,level_origin,source_x,source_z,source_zone," +
            "listener_id,listener_name,listener_x,listener_z,zone,distance_m," +
            "received_db,ambient_db,snr_db,audible,relative_loudness,unexpectedness,novelty,suddenness," +
            "base_score,habituation_factor,total,perceived,attention_now,event_importance,memory_importance," +
            "reaction_preview,npc_level,legacy_sensor_heard";

        // 기존 청각 센서와 같은 충돌 이벤트를 순서 없이 받으므로, 행을 모아 두었다가 LateUpdate에서 쓴다.
        private struct PendingRow
        {
            public SaliencyResult Result;
            public SaliencyListener Listener;
            public string ListenerName;
            public Vector3 ListenerPosition;
            public string Level;
            public float AttentionNow;
        }

        private readonly List<PendingRow> _pending = new();

        [SerializeField] private bool recordOnStart = true;
        [SerializeField] private Key toggleKey = Key.F9;
        [Tooltip("프로젝트 폴더(빌드는 실행 파일 폴더) 기준 상대 경로. Logs/는 UVCS ignore 대상이라 체크인 목록에 뜨지 않는다.")]
        [SerializeField] private string folderName = "Logs/SaliencyLogs";

        private StreamWriter _writer;
        private string _path;

        public bool IsRecording => _writer != null;
        public string CurrentPath => _path;

        private void Start()
        {
            if (recordOnStart)
                StartRecording();
        }

        private void Update()
        {
            if (toggleKey == Key.None || Keyboard.current == null || !Keyboard.current[toggleKey].wasPressedThisFrame)
                return;
            if (IsRecording) StopRecording();
            else StartRecording();
        }

        private void LateUpdate() => Flush();

        private void OnDisable() => StopRecording();
        private void OnApplicationQuit() => StopRecording();

        public void StartRecording()
        {
            if (IsRecording)
                return;
            try
            {
                string directory = Path.GetFullPath(Path.Combine(Application.dataPath, "..", folderName));
                Directory.CreateDirectory(directory);
                _path = Path.Combine(directory, $"saliency_{DateTime.Now:yyyyMMdd_HHmmss}.csv");
                // Excel에서 한글이 깨지지 않도록 BOM 포함 UTF-8.
                _writer = new StreamWriter(_path, false, new UTF8Encoding(true)) { AutoFlush = true };
                _writer.WriteLine(Header);
                AudioSaliency.OnSoundEvaluated += OnEvaluated;
                Debug.Log($"[AudioSaliency] CSV 기록 시작: {_path}", this);
            }
            catch (Exception error)
            {
                Debug.LogException(error, this);
                _writer = null;
            }
        }

        public void StopRecording()
        {
            AudioSaliency.OnSoundEvaluated -= OnEvaluated;
            if (_writer == null)
                return;
            Flush();
            _writer.Dispose();
            _writer = null;
            Debug.Log($"[AudioSaliency] CSV 저장 완료: {_path}", this);
        }

        private void OnEvaluated(SaliencyResult r)
        {
            if (_writer == null)
                return;

            var row = new PendingRow
            {
                Result = r,
                ListenerName = r.ListenerId,
                Level = "-",
                AttentionNow = AudioSaliency.GetCurrentSaliency(r.ListenerId)
            };
            foreach (IHearingAgent agent in AudioSaliency.Agents)
            {
                if (agent.Id != r.ListenerId) continue;
                row.ListenerName = agent.DisplayName;
                row.ListenerPosition = agent.EarPosition;
                if (agent is SaliencyListener listener)
                {
                    row.Listener = listener;
                    row.Level = listener.CurrentLevelLabel;
                }
                break;
            }
            _pending.Add(row);
        }

        private void Flush()
        {
            if (_writer == null || _pending.Count == 0)
                return;

            AudioSaliencyConfig config = AudioSaliency.Config;
            foreach (PendingRow row in _pending)
            {
                SaliencyResult r = row.Result;
                bool? legacy = row.Listener != null ? row.Listener.LegacyHeard(r.Sound.EventId) : null;

                var line = new StringBuilder(320);
                Append(line, r.EvaluatedAt);
                Append(line, r.Sound.EventId.ToString(CultureInfo.InvariantCulture));
                Append(line, r.Sound.SoundName);
                Append(line, r.Sound.SourceId);
                Append(line, r.Sound.SourceLevelDb);
            Append(line, r.Sound.LevelOrigin);
                Append(line, r.Sound.Position.x);
                Append(line, r.Sound.Position.z);
                Append(line, r.SourceZoneName);
                Append(line, r.ListenerId);
                Append(line, row.ListenerName);
                Append(line, row.ListenerPosition.x);
                Append(line, row.ListenerPosition.z);
                Append(line, r.ZoneName);
                Append(line, r.Distance);
                Append(line, r.ReceivedDb);
                Append(line, r.AmbientDb);
                Append(line, r.SnrDb);
                Append(line, r.Audible ? "1" : "0");
                Append(line, r.RelativeLoudness);
                Append(line, r.Unexpectedness);
                Append(line, r.Novelty);
                Append(line, r.Suddenness);
                Append(line, r.BaseScore);
                Append(line, r.HabituationFactor);
                Append(line, r.Total);
                Append(line, r.Perceived ? "1" : "0");
                Append(line, row.AttentionNow);
                Append(line, SaliencyInterpretation.EventImportance(in r));
                Append(line, SaliencyInterpretation.MemoryImportance(in r));
                Append(line, SaliencyInterpretation.SuggestReaction(in r, config).ToString());
                Append(line, row.Level);
                Append(line, legacy.HasValue ? (legacy.Value ? "1" : "0") : "", last: true);

                try { _writer.WriteLine(line.ToString()); }
                catch (Exception error) { Debug.LogException(error, this); }
            }
            _pending.Clear();
        }

        private static void Append(StringBuilder line, float value, bool last = false) =>
            Append(line, value.ToString("0.####", CultureInfo.InvariantCulture), last);

        private static void Append(StringBuilder line, string value, bool last = false)
        {
            value ??= string.Empty;
            if (value.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0)
                value = "\"" + value.Replace("\"", "\"\"") + "\"";
            line.Append(value);
            if (!last) line.Append(',');
        }
    }
}
