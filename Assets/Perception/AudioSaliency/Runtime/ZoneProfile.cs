using System;
using System.Collections.Generic;
using UnityEngine;

namespace GameEngineering.Perception.AudioSaliency
{
    /// <summary>
    /// 장소의 소리 맥락. 주변 소음(마스킹 기준)과 "이 장소에서 예상되는 소리" 목록.
    /// 목록에 없는 소리는 defaultExpectedness(기본 0 = 완전히 예상 밖)를 쓴다.
    /// </summary>
    [CreateAssetMenu(menuName = "Audio Saliency/Zone Profile", fileName = "Zone_New")]
    public sealed class ZoneProfile : ScriptableObject
    {
        [Serializable]
        public struct ExpectedSound
        {
            public SoundProfile sound;
            [Range(0f, 1f)] public float expectedness;
        }

        [SerializeField] private string displayName = "";

        [Tooltip("주변 소음(dB). 도서관 35, 광장 55, 공사장 80 정도")]
        [SerializeField, Range(0f, 130f)] private float ambientDb = 50f;

        [Tooltip("목록에 없는 소리의 예상 정도. 0이면 처음 듣는 종류는 모두 '예상 밖'")]
        [SerializeField, Range(0f, 1f)] private float defaultExpectedness = 0f;

        [SerializeField] private List<ExpectedSound> expectedSounds = new();

        public string DisplayName => string.IsNullOrWhiteSpace(displayName) ? name : displayName;
        public float AmbientDb => ambientDb;
        public float DefaultExpectedness => defaultExpectedness;
        public IReadOnlyList<ExpectedSound> ExpectedSounds => expectedSounds;

        public float GetExpectedness(SoundProfile sound)
        {
            if (sound != null)
            {
                foreach (ExpectedSound entry in expectedSounds)
                {
                    if (entry.sound == sound)
                        return Mathf.Clamp01(entry.expectedness);
                }
            }
            return defaultExpectedness;
        }

        /// <summary>테스트·런타임 생성용.</summary>
        public static ZoneProfile CreateRuntime(
            string name,
            float ambientDb,
            float defaultExpectedness = 0f,
            params (SoundProfile sound, float expectedness)[] expected)
        {
            var zone = CreateInstance<ZoneProfile>();
            zone.name = name;
            zone.displayName = name;
            zone.ambientDb = ambientDb;
            zone.defaultExpectedness = Mathf.Clamp01(defaultExpectedness);
            zone.expectedSounds = new List<ExpectedSound>();
            if (expected != null)
            {
                foreach (var (sound, value) in expected)
                    zone.expectedSounds.Add(new ExpectedSound { sound = sound, expectedness = value });
            }
            return zone;
        }
    }
}
