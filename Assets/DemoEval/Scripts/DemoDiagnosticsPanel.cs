using System;
using System.Collections.Generic;
using UnityEngine;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace GameEngineering.DemoEval
{
    internal sealed class DemoDiagnosticsPanel : IDisposable
    {
        private const int SampleCount = 60;
        private readonly AIMetricsRecorder recorder;
        private readonly double[] cpu = new double[SampleCount];
        private readonly double[] gpu = new double[SampleCount];
        private readonly List<QwenDiagnostics.Request> waiting = new();
        private QwenDiagnostics.Request running;
        private QwenDiagnostics.Request completed;
        private QwenDiagnostics.ModelState model;
        private string backend;
        private int sampleIndex;
        private int samples;
        private bool collapsed;
        private Vector2 scroll;

        public DemoDiagnosticsPanel(AIMetricsRecorder recorder)
        {
            this.recorder = recorder;
            if (recorder != null)
                recorder.HardwareSampled += AddSample;
        }

        public void Update(bool visible, bool sampleHardware = true)
        {
            if (recorder != null)
                recorder.SetLiveDisplay(visible && sampleHardware && !collapsed);
            if (visible)
                QwenDiagnostics.Snapshot(waiting, out model, out backend, out running, out completed);
        }

        public void Dispose()
        {
            if (recorder == null)
                return;
            recorder.HardwareSampled -= AddSample;
            recorder.SetLiveDisplay(false);
        }

        private void AddSample(double cpuPercent, double gpuPercent)
        {
            cpu[sampleIndex] = cpuPercent;
            gpu[sampleIndex] = gpuPercent;
            sampleIndex = (sampleIndex + 1) % SampleCount;
            samples = Mathf.Min(samples + 1, SampleCount);
        }

        public string NpcStatus(string npcId)
        {
            if (string.IsNullOrEmpty(npcId))
                return null;
            if (running.Id != 0 && running.NpcId == npcId)
                return running.Work + " 중";
            foreach (var request in waiting)
                if (request.NpcId == npcId)
                    return request.Work + " 대기";
            return null;
        }

        public Rect Draw(float width, float height, bool compact,
            GUIStyle box, GUIStyle title, GUIStyle section, GUIStyle label, GUIStyle small, GUIStyle button,
            bool tabbed)
        {
            float panelWidth = tabbed ? Mathf.Min(380f, width - 24f) : Mathf.Min(compact ? 250f : 312f, width * 0.43f);
            float top = tabbed ? 60f : 12f;
            float panelHeight = collapsed ? 42f : Mathf.Min(height - top - 12f, compact ? 166f : 650f);
            var bounds = new Rect(tabbed ? 12f : width - panelWidth - 12f, top, panelWidth, panelHeight);
            GUILayout.BeginArea(bounds, box);
            GUILayout.BeginHorizontal();
            GUILayout.Label("성능 및 AI 상태", title);
            if (!compact && GUILayout.Button(collapsed ? "+" : "−", button, GUILayout.Width(26f)))
                collapsed = !collapsed;
            GUILayout.EndHorizontal();

            if (!collapsed)
            {
                if (!compact)
                    scroll = GUILayout.BeginScrollView(scroll);
                DrawStatus(compact, section, label, small);
                if (!compact)
                    GUILayout.EndScrollView();
            }

            GUILayout.EndArea();
            return bounds;
        }

        private void DrawStatus(bool compact, GUIStyle section, GUIStyle label, GUIStyle small)
        {
            long now = Stopwatch.GetTimestamp();
            string modelLabel = model switch
            {
                QwenDiagnostics.ModelState.Loading => "모델 로드 중",
                QwenDiagnostics.ModelState.Ready => "모델 준비 완료",
                QwenDiagnostics.ModelState.Failed => "모델 로드 실패",
                _ => "모델 로드 전"
            };

            if (!compact)
            {
                GUILayout.Label("Unity 프로세스", section);
                GUILayout.Label("게임과 Qwen 포함 · 최근 60개 샘플", small);
                DrawGraph("CPU", cpu, DemoGui.Accent, label);
                DrawGraph("GPU", gpu, DemoGui.Accent, label);
                GUILayout.Space(10f);
                GUILayout.Label("Qwen", section);
            }
            else
            {
                GUILayout.Label($"Unity CPU {Latest(cpu)}   GPU {Latest(gpu)}", small);
            }

            GUILayout.Label(modelLabel, label);
            if (!compact && !string.IsNullOrEmpty(backend))
                GUILayout.Label(backend, small);
            if (running.Id != 0)
                GUILayout.Label($"추론 중 · {Describe(running)}  {running.RunSeconds(now):0.0}초", label);
            else
                GUILayout.Label("실행 중인 추론 없음", small);
            GUILayout.Label($"대기 {waiting.Count}건", label);
            if (compact)
                return;
            foreach (var item in waiting)
                GUILayout.Label($"{Describe(item)} · {item.WaitSeconds(now):0.0}초 대기", small);

            if (completed.Id == 0)
                return;
            GUILayout.Space(8f);
            GUILayout.Label(completed.Failed ? "최근 실패" : "최근 완료", section);
            GUILayout.Label(Describe(completed), label);
            if (!string.IsNullOrWhiteSpace(completed.Outcome))
                GUILayout.Label(completed.Outcome, small);
            GUILayout.Label($"대기 {completed.WaitSeconds(now):0.00}초 · 추론 {completed.RunSeconds(now):0.00}초", small);
        }

        private static string Describe(QwenDiagnostics.Request request)
        {
            if (string.IsNullOrEmpty(request.Actor))
                return request.Work;
            string subject = string.IsNullOrEmpty(request.Target) ? request.Actor : $"{request.Actor} → {request.Target}";
            return $"{subject} · {request.Work}";
        }

        private string Latest(double[] series)
        {
            if (samples == 0)
                return "—";
            double value = series[(sampleIndex + SampleCount - 1) % SampleCount];
            return double.IsNaN(value) ? "측정 불가" : $"{value:0}%";
        }

        private void DrawGraph(string name, double[] series, Color color, GUIStyle label)
        {
            GUILayout.Label($"{name}  {Latest(series)}", label);
            Rect graph = GUILayoutUtility.GetRect(1f, 44f, GUILayout.ExpandWidth(true));
            if (Event.current.type != EventType.Repaint)
                return;
            DemoGui.Fill(graph, new Color(0.12f, 0.13f, 0.15f));
            DemoGui.Fill(new Rect(graph.x, graph.center.y, graph.width, 1f), new Color(0.24f, 0.25f, 0.27f));
            float bar = graph.width / SampleCount;
            for (int index = 0; index < samples; index++)
            {
                double value = series[(sampleIndex - samples + index + SampleCount) % SampleCount];
                if (double.IsNaN(value))
                    continue;
                float h = Mathf.Max(1f, Mathf.Clamp01((float)value / 100f) * graph.height);
                float x = graph.xMax - (samples - index) * bar;
                DemoGui.Fill(new Rect(x, graph.yMax - h, Mathf.Max(1f, bar - 1f), h), color);
            }
        }
    }
}
