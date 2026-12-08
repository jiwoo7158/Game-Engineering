using System.Collections.Generic;
using System.Text;
using GameEngineering.Perception.AudioSaliency;
using UnityEngine;
using UnityEngine.InputSystem;

namespace GameEngineering.Perception.AudioSaliency.Integration
{
    /// <summary>
    /// 디버그 화면(IMGUI). NPC 머리 위 점수, 장소 이름, 최근 소리 기록, 조작 안내를 표시한다.
    /// F1 표시 켜기/끄기, F2 NPC 라벨 자세히/간단히. 라벨끼리 겹치면 위로 쌓고 NPC까지 선을 긋는다.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("Audio Saliency/Saliency Overlay")]
    public sealed class SaliencyOverlay : MonoBehaviour
    {
        private sealed class EmissionRecord
        {
            public long EventId;
            public float Time;
            public string Sound;
            public string Source;
            public Vector3 Position;
            public readonly List<SaliencyResult> Results = new();
        }

        private struct Label
        {
            public Rect Rect;
            public Vector2 Anchor;
            public string Text;
            public float Attention;
            public bool Recent;
        }

        [SerializeField] private bool visible = true;
        [SerializeField] private Key toggleKey = Key.F1;
        [SerializeField] private Key detailKey = Key.F2;
        [Tooltip("NPC 라벨을 자세히(음량·예상밖·새로움·돌발 등) 표시")]
        [SerializeField] private bool detailed;
        [SerializeField] private Camera viewCamera;
        [SerializeField, Min(1)] private int historySize = 5;
        [SerializeField, Min(0.1f)] private float headOffset = 0.7f;
        [SerializeField, Min(0.1f)] private float highlightSeconds = 2f;
        [SerializeField] private bool showCrosshair = true;
        [Tooltip("오른쪽 위 조작 안내(테스트 벤치처럼 자체 안내가 있는 씬에서는 끈다)")]
        [SerializeField] private bool showHelp = true;
        [SerializeField] private bool showHistory = true;

        private readonly List<EmissionRecord> _history = new();
        private readonly List<Label> _labels = new();
        private readonly List<Rect> _placed = new();
        private readonly StringBuilder _sb = new();
        private SaliencyTestConsole _console;
        private SaliencySoundEmitter[] _emitters = new SaliencySoundEmitter[0];
        private GUIStyle _box, _boxRecent, _text, _small, _title;
        private Texture2D _white;

        private void OnEnable()
        {
            AudioSaliency.OnSoundEmitted += OnEmitted;
            AudioSaliency.OnSoundEvaluated += OnEvaluated;
        }

        private void OnDisable()
        {
            AudioSaliency.OnSoundEmitted -= OnEmitted;
            AudioSaliency.OnSoundEvaluated -= OnEvaluated;
        }

        private void Start()
        {
            _console = FindAnyObjectByType<SaliencyTestConsole>();
            _emitters = FindObjectsByType<SaliencySoundEmitter>(FindObjectsSortMode.None);
        }

        private void Update()
        {
            Keyboard kb = Keyboard.current;
            if (kb == null) return;
            if (toggleKey != Key.None && kb[toggleKey].wasPressedThisFrame) visible = !visible;
            if (detailKey != Key.None && kb[detailKey].wasPressedThisFrame) detailed = !detailed;
        }

        private void OnEmitted(SoundEvent sound)
        {
            _history.Insert(0, new EmissionRecord
            {
                EventId = sound.EventId,
                Time = sound.Time,
                Sound = sound.SoundName,
                Source = sound.SourceId,
                Position = sound.Position
            });
            while (_history.Count > historySize)
                _history.RemoveAt(_history.Count - 1);
        }

        private void OnEvaluated(SaliencyResult result)
        {
            foreach (EmissionRecord record in _history)
            {
                if (record.EventId == result.Sound.EventId)
                {
                    record.Results.Add(result);
                    return;
                }
            }
        }

        private void OnGUI()
        {
            if (!visible)
                return;

            EnsureStyles();
            Camera cam = viewCamera != null ? viewCamera : Camera.main;
            float scale = Mathf.Max(0.75f, Screen.height / 1080f);
            Matrix4x4 previous = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            float width = Screen.width / scale;
            float height = Screen.height / scale;

            if (cam != null)
            {
                DrawZoneLabels(cam, scale);
                DrawRecentEmissionMarkers(cam, scale);
                DrawListeners(cam, scale);
            }

            if (showCrosshair)
                GUI.Label(new Rect(width * 0.5f - 10f, height * 0.5f - 14f, 20f, 28f), "+", _title);
            if (showHelp)
                DrawHelp(width);
            if (showHistory)
                DrawHistory(height);

            GUI.matrix = previous;
        }

        // ---------- NPC labels ----------

        private void DrawListeners(Camera cam, float scale)
        {
            float now = Time.time;
            _labels.Clear();

            foreach (IHearingAgent agent in AudioSaliency.Agents)
            {
                Vector3 screen = cam.WorldToScreenPoint(agent.EarPosition + Vector3.up * headOffset);
                if (screen.z <= 0f)
                    continue;

                bool hasLast = AudioSaliency.TryGetLastResult(agent.Id, out SaliencyResult last);
                var listener = agent as SaliencyListener;
                string text = detailed ? DetailedText(agent, listener, hasLast, last) : SimpleText(agent, hasLast, last);

                Vector2 size = _text.CalcSize(new GUIContent(text));
                float w = Mathf.Max(96f, size.x + 12f);
                float h = size.y + 16f;
                var anchor = new Vector2(screen.x / scale, (Screen.height - screen.y) / scale);
                _labels.Add(new Label
                {
                    Rect = new Rect(anchor.x - w * 0.5f, anchor.y - h, w, h),
                    Anchor = anchor,
                    Text = text,
                    Attention = AudioSaliency.GetCurrentSaliency(agent.Id),
                    Recent = hasLast && now - last.EvaluatedAt <= highlightSeconds
                });
            }

            // 겹침 해소: 가까운(화면 아래쪽) 라벨부터 두고, 겹치면 위로 올린다.
            _labels.Sort((a, b) => b.Anchor.y.CompareTo(a.Anchor.y));
            _placed.Clear();
            for (int i = 0; i < _labels.Count; i++)
            {
                Label label = _labels[i];
                Rect rect = label.Rect;
                for (int guard = 0; guard < 32; guard++)
                {
                    bool moved = false;
                    foreach (Rect other in _placed)
                    {
                        if (!rect.Overlaps(Inflate(other, 3f)))
                            continue;
                        rect.y = other.y - rect.height - 4f;
                        moved = true;
                    }
                    if (!moved) break;
                }
                label.Rect = rect;
                _labels[i] = label;
                _placed.Add(rect);
            }

            foreach (Label label in _labels)
            {
                Rect r = label.Rect;
                if (r.yMax < label.Anchor.y - 2f) // 위로 밀린 라벨은 NPC까지 선을 긋는다
                    DrawRect(new Rect(label.Anchor.x - 1f, r.yMax, 2f, label.Anchor.y - r.yMax), new Color(1f, 1f, 1f, 0.6f));

                GUI.Box(r, GUIContent.none, label.Recent ? _boxRecent : _box);
                GUI.Label(new Rect(r.x + 6f, r.y + 3f, r.width - 12f, r.height - 14f), label.Text, _text);

                var bar = new Rect(r.x + 6f, r.yMax - 10f, r.width - 12f, 6f);
                DrawRect(bar, new Color(0f, 0f, 0f, 0.6f));
                DrawRect(new Rect(bar.x, bar.y, bar.width * Mathf.Clamp01(label.Attention), bar.height), HeatColor(label.Attention));
            }
        }

        private static string StateWord(in SaliencyResult r) =>
            !r.Audible ? "못 들음" : r.Perceived ? "인지함" : "무시함";

        private string SimpleText(IHearingAgent agent, bool hasLast, in SaliencyResult last)
        {
            _sb.Clear();
            _sb.Append(agent.DisplayName).Append('\n');
            if (hasLast) _sb.Append("점수 ").Append(last.Total.ToString("0.00")).Append(" · ").Append(StateWord(in last));
            else _sb.Append("아직 들은 소리 없음");
            return _sb.ToString();
        }

        private string DetailedText(IHearingAgent agent, SaliencyListener listener, bool hasLast, in SaliencyResult last)
        {
            _sb.Clear();
            ZoneProfile zone = agent.CurrentZone;
            _sb.Append(agent.DisplayName).Append("  [").Append(zone != null ? zone.DisplayName : "장소 없음").Append(']');
            if (listener != null && listener.CurrentLevelLabel != "-") _sb.Append("  ").Append(listener.CurrentLevelLabel);
            _sb.Append("\n현재 주목도 ").Append(AudioSaliency.GetCurrentSaliency(agent.Id).ToString("0.00"));
            if (!hasLast)
                return _sb.ToString();

            _sb.Append("\n마지막: ").Append(last.Sound.SoundName).Append("  점수 ").Append(last.Total.ToString("0.00"))
               .Append(" · ").Append(StateWord(in last));
            _sb.Append("\n음량 ").Append(last.RelativeLoudness.ToString("0.00"))
               .Append(" · 예상밖 ").Append(last.Unexpectedness.ToString("0.00"))
               .Append(" · 새로움 ").Append(last.Novelty.ToString("0.00"))
               .Append(" · 돌발 ").Append(last.Suddenness.ToString("0.00"));
            _sb.Append("\n거리 ").Append(last.Distance.ToString("0.0")).Append("m · 소음 대비 ")
               .Append(last.SnrDb >= 0 ? "+" : "").Append(last.SnrDb.ToString("0")).Append("dB");

            bool? legacy = listener != null ? listener.LegacyHeard(last.Sound.EventId) : null;
            if (legacy.HasValue)
                _sb.Append("\n기존 센서: ").Append(legacy.Value ? "들음" : "못 들음")
                   .Append(legacy.Value == last.Perceived ? "" : " (판정 다름)");
            return _sb.ToString();
        }

        // ---------- other panels ----------

        private void DrawZoneLabels(Camera cam, float scale)
        {
            foreach (AcousticZone zone in AcousticZone.Active)
            {
                if (zone == null || zone.Profile == null)
                    continue;
                Vector3 screen = cam.WorldToScreenPoint(zone.LabelPosition);
                if (screen.z <= 0f)
                    continue;
                string text = $"{zone.Profile.DisplayName}  (주변 소음 {zone.Profile.AmbientDb:0}dB)";
                Vector2 size = _small.CalcSize(new GUIContent(text));
                var rect = new Rect(screen.x / scale - size.x * 0.5f, (Screen.height - screen.y) / scale, size.x + 8f, size.y + 4f);
                Color c = zone.Color;
                DrawRect(rect, new Color(c.r * 0.5f, c.g * 0.5f, c.b * 0.5f, 0.75f));
                GUI.Label(new Rect(rect.x + 4f, rect.y + 2f, size.x, size.y), text, _small);
            }
        }

        private void DrawRecentEmissionMarkers(Camera cam, float scale)
        {
            float now = Time.time;
            foreach (EmissionRecord record in _history)
            {
                float age = now - record.Time;
                if (age > highlightSeconds * 1.5f)
                    continue;
                Vector3 screen = cam.WorldToScreenPoint(record.Position);
                if (screen.z <= 0f)
                    continue;
                var rect = new Rect(screen.x / scale - 90f, (Screen.height - screen.y) / scale - 12f, 180f, 24f);
                Color old = GUI.color;
                GUI.color = new Color(1f, 0.45f, 0.35f, Mathf.Clamp01(1f - age / (highlightSeconds * 1.5f)));
                GUI.Label(rect, "(( " + record.Sound + " ))", _title);
                GUI.color = old;
            }
        }

        private void DrawHelp(float width)
        {
            _sb.Clear();
            _sb.Append("소리 세일리언시 테스트\n");
            _sb.Append("좌클릭: 공 던지기\n");
            if (_console != null)
            {
                foreach (SaliencyTestConsole.Binding binding in _console.Bindings)
                {
                    if (binding.profile == null) continue;
                    _sb.Append(KeyName(binding.key)).Append(": 조준점에서 ").Append(binding.profile.DisplayName).Append('\n');
                }
                _sb.Append(KeyName(_console.ResetKey)).Append(": 습관화 초기화\n");
            }
            foreach (SaliencySoundEmitter emitter in _emitters)
            {
                if (emitter == null || emitter.TriggerKey == Key.None || emitter.Profile == null) continue;
                _sb.Append(KeyName(emitter.TriggerKey)).Append(": ").Append(emitter.name).Append('\n');
            }
            _sb.Append(KeyName(toggleKey)).Append(": 표시 켜기/끄기   ").Append(KeyName(detailKey)).Append(": 라벨 자세히");

            string text = _sb.ToString();
            Vector2 size = _small.CalcSize(new GUIContent(text));
            var rect = new Rect(width - size.x - 24f, 12f, size.x + 12f, size.y + 8f);
            GUI.Box(rect, GUIContent.none, _box);
            GUI.Label(new Rect(rect.x + 6f, rect.y + 4f, size.x, size.y), text, _small);
        }

        private void DrawHistory(float height)
        {
            if (_history.Count == 0)
                return;

            _sb.Clear();
            _sb.Append("최근 소리  (NPC별 점수 · '-' 못 들음 · '*' 인지 · '!' 기존 센서와 판정 다름)\n");
            foreach (EmissionRecord record in _history)
            {
                _sb.Append(record.Time.ToString("0.0")).Append("초  ").Append(record.Sound)
                   .Append(" (").Append(record.Source).Append("):");
                if (record.Results.Count == 0)
                    _sb.Append("  범위 안 NPC 없음");
                foreach (SaliencyResult result in record.Results)
                {
                    _sb.Append("  ").Append(ShortName(result.ListenerId)).Append(' ')
                       .Append(result.Audible ? result.Total.ToString("0.00") : "-");
                    if (result.Perceived) _sb.Append('*');
                    bool? legacy = FindListener(result.ListenerId)?.LegacyHeard(result.Sound.EventId);
                    if (legacy.HasValue && legacy.Value != result.Perceived) _sb.Append('!');
                }
                _sb.Append('\n');
            }

            string text = _sb.ToString().TrimEnd('\n');
            Vector2 size = _small.CalcSize(new GUIContent(text));
            var rect = new Rect(12f, height - size.y - 20f, size.x + 12f, size.y + 8f);
            GUI.Box(rect, GUIContent.none, _box);
            GUI.Label(new Rect(rect.x + 6f, rect.y + 4f, size.x, size.y), text, _small);
        }

        // ---------- helpers ----------

        private static string KeyName(Key key) => key switch
        {
            Key.Digit0 => "0", Key.Digit1 => "1", Key.Digit2 => "2", Key.Digit3 => "3", Key.Digit4 => "4",
            Key.Digit5 => "5", Key.Digit6 => "6", Key.Digit7 => "7", Key.Digit8 => "8", Key.Digit9 => "9",
            _ => key.ToString()
        };

        private static Rect Inflate(Rect r, float by) => new(r.x - by, r.y - by, r.width + by * 2f, r.height + by * 2f);

        private static SaliencyListener FindListener(string id)
        {
            foreach (IHearingAgent agent in AudioSaliency.Agents)
                if (agent.Id == id)
                    return agent as SaliencyListener;
            return null;
        }

        private static string ShortName(string id)
        {
            foreach (IHearingAgent agent in AudioSaliency.Agents)
                if (agent.Id == id)
                    return agent.DisplayName;
            return id;
        }

        private static Color HeatColor(float value) =>
            value < 0.5f
                ? Color.Lerp(new Color(0.3f, 0.8f, 0.3f), new Color(1f, 0.85f, 0.2f), value * 2f)
                : Color.Lerp(new Color(1f, 0.85f, 0.2f), new Color(1f, 0.25f, 0.2f), (value - 0.5f) * 2f);

        private void DrawRect(Rect rect, Color color)
        {
            Color old = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(rect, _white);
            GUI.color = old;
        }

        private void EnsureStyles()
        {
            if (_box != null)
                return;
            _white = Texture2D.whiteTexture;
            _box = SaliencyGuiFont.Box(new Color(0.05f, 0.05f, 0.08f, 0.8f));
            _boxRecent = SaliencyGuiFont.Box(new Color(0.35f, 0.28f, 0.05f, 0.88f));
            _text = SaliencyGuiFont.Label(14);
            _small = SaliencyGuiFont.Label(13);
            _title = SaliencyGuiFont.Label(18, FontStyle.Bold, TextAnchor.MiddleCenter);
        }
    }
}
