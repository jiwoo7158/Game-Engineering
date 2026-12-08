using UnityEngine;

namespace GameEngineering.Perception.AudioSaliency
{
    /// <summary>
    /// 거리에 따른 소리 감쇠 규칙. AudioSource의 3D 설정을 그대로 옮겨 와서,
    /// 플레이어(AudioListener)가 듣는 감쇠와 NPC가 판단하는 감쇠를 일치시킨다.
    /// AudioSource 정보가 없으면 역거리 법칙(거리 2배마다 −6dB)을 쓴다.
    /// </summary>
    public readonly struct SoundAttenuation
    {
        public readonly bool HasValue;
        public readonly AudioRolloffMode Mode;
        public readonly float MinDistance;
        public readonly float MaxDistance;
        public readonly float SpatialBlend;
        public readonly AnimationCurve CustomCurve;

        public SoundAttenuation(AudioRolloffMode mode, float minDistance, float maxDistance,
            float spatialBlend = 1f, AnimationCurve customCurve = null)
        {
            HasValue = true;
            Mode = mode;
            MinDistance = Mathf.Max(0.01f, minDistance);
            MaxDistance = Mathf.Max(MinDistance + 0.01f, maxDistance);
            SpatialBlend = Mathf.Clamp01(spatialBlend);
            CustomCurve = customCurve;
        }

        /// <summary>
        /// 거리 d에서의 볼륨 배율(0~1). Unity 오디오 감쇠 규칙을 따른다.
        /// referenceDistance는 HasValue가 false일 때(역거리 법칙) 기준 거리.
        /// </summary>
        public float Gain(float distance, float referenceDistance)
        {
            float d = Mathf.Max(0f, distance);
            if (!HasValue)
                return Mathf.Min(1f, Mathf.Max(0.0001f, referenceDistance) / Mathf.Max(d, 0.0001f));

            float gain3D;
            switch (Mode)
            {
                case AudioRolloffMode.Linear:
                    gain3D = Mathf.Clamp01(1f - (d - MinDistance) / (MaxDistance - MinDistance));
                    break;
                case AudioRolloffMode.Custom:
                    gain3D = CustomCurve != null
                        ? Mathf.Clamp01(CustomCurve.Evaluate(Mathf.Clamp01(d / MaxDistance)))
                        : Mathf.Min(1f, MinDistance / Mathf.Max(d, 0.0001f));
                    break;
                default: // Logarithmic: 최소 거리 안에서는 1, 최대 거리 이후에는 더 줄지 않는다.
                    float clamped = Mathf.Clamp(d, MinDistance, MaxDistance);
                    gain3D = MinDistance / clamped;
                    break;
            }

            // spatialBlend가 1보다 작으면 2D(감쇠 없음) 성분이 섞인다.
            return Mathf.Lerp(1f, gain3D, SpatialBlend);
        }

        /// <summary>
        /// AudioSource Max Distance 밖인가(Logarithmic만). Unity는 이 밖에서도 소리를 줄이지 않지만,
        /// Saliency는 Max Distance를 '소리가 닿는 거리'로 보고 들리지 않음으로 처리할 때 쓴다(Config 옵션).
        /// Linear는 이미 Max Distance에서 0이 되고, Custom은 곡선이 정한다.
        /// </summary>
        public bool IsBeyondLogMaxDistance(float distance) =>
            HasValue && Mode == AudioRolloffMode.Logarithmic && SpatialBlend > 0f && distance > MaxDistance;

        /// <summary>볼륨 배율을 dB로. 0이면 매우 작은 값(−100dB)으로 처리.</summary>
        public static float GainToDb(float gain) => 20f * Mathf.Log10(Mathf.Max(0.00001f, gain));
    }
}
