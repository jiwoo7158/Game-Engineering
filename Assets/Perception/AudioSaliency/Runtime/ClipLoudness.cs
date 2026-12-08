using System.Collections.Generic;
using UnityEngine;

namespace GameEngineering.Perception.AudioSaliency
{
    /// <summary>
    /// AudioClip의 디지털 크기(dBFS)를 파형에서 계산해 캐시한다(클립당 한 번).
    /// 전체 평균 대신 "가장 큰 50ms 구간의 RMS"를 쓴다. 충돌음처럼 짧게 터지고 꼬리가 긴 소리가
    /// 평균 때문에 작게 계산되는 것을 막기 위함이다.
    ///
    /// 파형을 읽으려면 클립의 Load Type이 Decompress On Load여야 한다(Unity 기본값).
    /// 읽을 수 없으면 null을 반환하고, 호출한 쪽은 SoundProfile의 수동 dB로 대체한다.
    /// </summary>
    public static class ClipLoudness
    {
        private const float WindowSeconds = 0.05f;
        private static readonly Dictionary<AudioClip, float?> s_cache = new();
        private static readonly HashSet<AudioClip> s_warned = new();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            s_cache.Clear();
            s_warned.Clear();
        }

        /// <summary>클립의 대표 크기(dBFS, 0이 최대). 계산할 수 없으면 null.</summary>
        public static float? GetDbfs(AudioClip clip)
        {
            if (clip == null)
                return null;
            if (s_cache.TryGetValue(clip, out float? cached))
                return cached;

            float? result = Compute(clip);
            s_cache[clip] = result;
            if (result == null && s_warned.Add(clip))
            {
                Debug.LogWarning($"[AudioSaliency] '{clip.name}'의 파형을 읽을 수 없어 SoundProfile의 수동 dB를 씁니다. " +
                                 "오디오 임포트 설정의 Load Type을 Decompress On Load로 바꾸면 자동 계산됩니다.", clip);
            }
            return result;
        }

        private static float? Compute(AudioClip clip)
        {
            try
            {
                if (clip.loadState != AudioDataLoadState.Loaded)
                    clip.LoadAudioData();

                int channels = Mathf.Max(1, clip.channels);
                int frames = clip.samples;
                if (frames <= 0)
                    return null;

                var data = new float[frames * channels];
                if (!clip.GetData(data, 0))
                    return null;

                int window = Mathf.Max(1, Mathf.RoundToInt(clip.frequency * WindowSeconds)) * channels;
                int stride = Mathf.Max(channels, window / 2);
                double bestMeanSquare = 0;

                if (data.Length <= window)
                {
                    bestMeanSquare = MeanSquare(data, 0, data.Length);
                }
                else
                {
                    for (int start = 0; start + window <= data.Length; start += stride)
                    {
                        double ms = MeanSquare(data, start, window);
                        if (ms > bestMeanSquare) bestMeanSquare = ms;
                    }
                }

                if (bestMeanSquare <= 1e-12)
                    return -120f;
                return (float)(10.0 * System.Math.Log10(bestMeanSquare));
            }
            catch (System.Exception)
            {
                return null;
            }
        }

        private static double MeanSquare(float[] data, int start, int count)
        {
            double sum = 0;
            for (int i = start; i < start + count; i++)
                sum += data[i] * (double)data[i];
            return sum / count;
        }
    }
}
