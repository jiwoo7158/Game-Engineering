using GameEngineering.Perception.AudioSaliency;
using NUnit.Framework;
using UnityEngine;

namespace GameEngineering.Perception.AudioSaliency.Tests
{
    /// <summary>
    /// 설계 문서의 검증 기준을 그대로 옮긴 EditMode 테스트.
    /// Window > General > Test Runner > EditMode 에서 실행.
    /// </summary>
    public sealed class AudioSaliencyTests
    {
        private sealed class FakeListener : IHearingAgent
        {
            public FakeListener(string id, Vector3 ear, ZoneProfile zone)
            {
                Id = id;
                EarPosition = ear;
                CurrentZone = zone;
            }

            public string Id { get; }
            public string DisplayName => Id;
            public Vector3 EarPosition { get; set; }
            public ZoneProfile CurrentZone { get; set; }
            public HabituationState Habituation { get; } = new HabituationState();
        }

        private AudioSaliencyConfig _config;
        private SoundProfile _ball, _crash, _everyday, _gunshot;
        private ZoneProfile _construction, _library, _street;
        private float _now;
        private AudioSaliencySystem _system;

        [SetUp]
        public void SetUp()
        {
            _config = AudioSaliencyConfig.CreateDefault();
            _ball = SoundProfile.CreateRuntime("Ball", 85f, 0.7f, 0.5f, threat: 0.2f, curiosity: 0.4f);
            _crash = SoundProfile.CreateRuntime("Crash", 110f, 0.9f, 0.25f, threat: 0.6f, curiosity: 0.8f);
            _everyday = SoundProfile.CreateRuntime("Everyday", 65f, 0.2f, 0.6f, threat: 0f, curiosity: 0.1f);
            _gunshot = SoundProfile.CreateRuntime("Gunshot", 140f, 1f, 0.1f, threat: 1f, curiosity: 0.1f);

            _construction = ZoneProfile.CreateRuntime("Construction", 80f, 0f,
                (_crash, 0.9f), (_everyday, 0.6f), (_ball, 0.4f));
            _library = ZoneProfile.CreateRuntime("Library", 35f, 0f,
                (_everyday, 0.7f), (_ball, 0.05f));
            _street = ZoneProfile.CreateRuntime("Street", 55f, 0f,
                (_everyday, 0.9f), (_ball, 0.3f), (_crash, 0.2f));

            _now = 0f;
            _system = new AudioSaliencySystem(_config, () => _now);
        }

        private SaliencyResult EvaluateAt(SoundProfile sound, ZoneProfile zone, float distance, HabituationState habituation = null)
        {
            var e = new SoundEvent(sound, Vector3.zero, _now);
            return SaliencyCalculator.Evaluate(in e, "npc", new Vector3(distance, 0f, 0f), zone, zone, habituation, _config, _now);
        }

        [Test]
        public void SameCrash_IsLowerAtConstructionSiteThanInLibrary()
        {
            SaliencyResult construction = EvaluateAt(_crash, _construction, 10f);
            SaliencyResult library = EvaluateAt(_crash, _library, 10f);

            Assert.That(construction.Total, Is.LessThan(library.Total));
            Assert.That(library.Total - construction.Total, Is.GreaterThan(0.3f), "차이가 행동을 가를 만큼 커야 한다");
        }

        [Test]
        public void Gunshot_IsHighEverywhere()
        {
            foreach (ZoneProfile zone in new[] { _construction, _library, _street, null })
            {
                SaliencyResult result = EvaluateAt(_gunshot, zone, 30f);
                Assert.That(result.Perceived, Is.True, zone != null ? zone.name : "default");
                Assert.That(result.Total, Is.GreaterThan(0.75f), zone != null ? zone.name : "default");
            }
        }

        [Test]
        public void QuietSound_IsMaskedByAmbientNoise()
        {
            SaliencyResult construction = EvaluateAt(_everyday, _construction, 5f);
            SaliencyResult library = EvaluateAt(_everyday, _library, 5f);

            Assert.That(construction.Audible, Is.False);
            Assert.That(construction.Total, Is.EqualTo(0f));
            Assert.That(library.Audible, Is.True);
            Assert.That(library.Total, Is.GreaterThan(0f));
        }

        [Test]
        public void RepeatedSound_DecreasesEveryTime()
        {
            var listener = new FakeListener("npc", new Vector3(5f, 0f, 0f), _library);
            _system.Register(listener);

            float previous = float.MaxValue;
            for (int i = 0; i < 5; i++)
            {
                _now = i * 2f;
                var e = new SoundEvent(_ball, Vector3.zero, _now);
                _system.Emit(in e);
                Assert.That(_system.TryGetLastResult("npc", out SaliencyResult result), Is.True);
                Assert.That(result.Total, Is.LessThan(previous), $"{i + 1}번째");
                previous = result.Total;
            }

            Assert.That(previous, Is.LessThan(0.5f), "5번째에는 반응 임계값 아래로 떨어져야 한다");
        }

        [Test]
        public void Habituation_RecoversAfterQuietPeriod()
        {
            var listener = new FakeListener("npc", new Vector3(5f, 0f, 0f), _library);
            _system.Register(listener);

            var first = new SoundEvent(_ball, Vector3.zero, 0f);
            float firstTotal = _system.Evaluate(in first, listener).Total;
            for (int i = 0; i < 5; i++)
            {
                _now = i;
                var e = new SoundEvent(_ball, Vector3.zero, _now);
                _system.Emit(in e);
            }

            _now = 300f;
            var later = new SoundEvent(_ball, Vector3.zero, _now);
            float recovered = _system.Evaluate(in later, listener).Total;
            Assert.That(recovered, Is.EqualTo(firstTotal).Within(0.02f));
        }

        [Test]
        public void Evaluate_DoesNotChangeState()
        {
            var listener = new FakeListener("npc", new Vector3(5f, 0f, 0f), _library);
            _system.Register(listener);
            var e = new SoundEvent(_ball, Vector3.zero, 0f);

            float a = _system.Evaluate(in e, listener).Total;
            float b = _system.Evaluate(in e, listener).Total;
            float c = _system.Evaluate(in e, listener).Total;

            Assert.That(b, Is.EqualTo(a));
            Assert.That(c, Is.EqualTo(a));
            Assert.That(_system.GetCurrentSaliency("npc"), Is.EqualTo(0f));
        }

        [Test]
        public void Attention_DecaysWithTau()
        {
            var listener = new FakeListener("npc", new Vector3(5f, 0f, 0f), _library);
            _system.Register(listener);
            var e = new SoundEvent(_crash, Vector3.zero, 0f);
            _system.Emit(in e);
            _system.TryGetLastResult("npc", out SaliencyResult result);

            _now = _config.AttentionTau;
            float expected = result.Total * Mathf.Exp(-1f);
            Assert.That(_system.GetCurrentSaliency("npc"), Is.EqualTo(expected).Within(0.001f));
        }

        [Test]
        public void PerceivedEvent_IsRaisedOnlyForPerceivingListeners()
        {
            var inLibrary = new FakeListener("library", new Vector3(5f, 0f, 0f), _library);
            var inConstruction = new FakeListener("construction", new Vector3(-5f, 0f, 0f), _construction);
            _system.Register(inLibrary);
            _system.Register(inConstruction);

            int perceivedLibrary = 0, perceivedConstruction = 0;
            _system.SoundPerceived += (id, _) =>
            {
                if (id == "library") perceivedLibrary++;
                if (id == "construction") perceivedConstruction++;
            };

            var e = new SoundEvent(_everyday, Vector3.zero, 0f);
            _system.Emit(in e);

            Assert.That(perceivedLibrary, Is.EqualTo(1));
            Assert.That(perceivedConstruction, Is.EqualTo(0));
        }

        [Test]
        public void DuplicateListenerId_IsRejected()
        {
            Assert.That(_system.Register(new FakeListener("same", Vector3.zero, null)), Is.True);
            Assert.That(_system.Register(new FakeListener("same", Vector3.one, null)), Is.False);
            Assert.That(_system.Agents.Count, Is.EqualTo(1));
        }

        [Test]
        public void Unexpectedness_UsesWhereTheSoundCameFrom()
        {
            // 도서관에 있는 NPC가 공사장에서 난 우당탕을 들으면 '공사장 소리'로 판단한다.
            var e = new SoundEvent(_crash, Vector3.zero, 0f);
            SaliencyResult fromConstruction = SaliencyCalculator.Evaluate(
                in e, "npc", new Vector3(20f, 0f, 0f), _library, _construction, null, _config, 0f);
            SaliencyResult fromLibrary = SaliencyCalculator.Evaluate(
                in e, "npc", new Vector3(20f, 0f, 0f), _library, _library, null, _config, 0f);

            Assert.That(fromConstruction.Unexpectedness, Is.EqualTo(1f - 0.9f).Within(0.001f));
            Assert.That(fromLibrary.Unexpectedness, Is.EqualTo(1f).Within(0.001f));
            Assert.That(fromConstruction.Total, Is.LessThan(fromLibrary.Total));
            // 주변 소음은 여전히 듣는 장소(도서관) 기준
            Assert.That(fromConstruction.AmbientDb, Is.EqualTo(35f));
        }

        [Test]
        public void Habituation_DoesNotTransferBetweenSourcePlaces()
        {
            _system.ZoneResolver = p => p.x > 50f ? _construction : _library;
            var listener = new FakeListener("npc", new Vector3(55f, 0f, 0f), _library);
            _system.Register(listener);

            for (int i = 0; i < 5; i++)
            {
                _now = i * 2f;
                var nearConstruction = new SoundEvent(_crash, new Vector3(60f, 0f, 0f), _now);
                _system.Emit(in nearConstruction);
            }

            _now = 10f;
            var inLibrary = new SoundEvent(_crash, new Vector3(50f, 0f, 0f), _now);
            Assert.That(_system.Evaluate(in inLibrary, listener).Novelty, Is.EqualTo(1f).Within(0.001f),
                "공사장 소리에 익숙해져도 도서관에서 난 같은 종류의 소리는 새롭다");
        }

        [Test]
        public void BurstOfSameSound_CountsOnceForHabituation()
        {
            var listener = new FakeListener("npc", new Vector3(5f, 0f, 0f), _library);
            _system.Register(listener);

            // 공 하나가 0.2초 간격으로 네 번 튐 → 습관화에는 한 번
            for (int i = 0; i < 4; i++)
            {
                _now = i * 0.2f;
                var bounce = new SoundEvent(_ball, Vector3.zero, _now);
                _system.Emit(in bounce);
            }

            _now = 2f;
            var next = new SoundEvent(_ball, Vector3.zero, _now);
            float expected = Mathf.Exp(-_ball.HabituationRate * Mathf.Exp(-2f / _config.HabituationRecoverySeconds));
            Assert.That(_system.Evaluate(in next, listener).Novelty, Is.EqualTo(expected).Within(0.01f));
        }

        [Test]
        public void EventImportance_IsScaledByPlayerRelevance()
        {
            SaliencyResult result = EvaluateAt(_crash, _library, 10f);
            float full = SaliencyInterpretation.EventImportance(in result);
            Assert.That(SaliencyInterpretation.EventImportance(in result, 0f), Is.EqualTo(0f));
            Assert.That(SaliencyInterpretation.EventImportance(in result, 0.5f), Is.EqualTo(full * 0.5f).Within(0.001f));
        }

        [Test]
        public void WithoutZones_UnexpectednessComesFromRarity()
        {
            SoundProfile rare = SoundProfile.CreateRuntime("Rare", 100f, 0.5f, 0.5f, rarity: 0.9f);
            SoundProfile common = SoundProfile.CreateRuntime("Common", 100f, 0.5f, 0.5f, rarity: 0.1f);
            SaliencyResult a = EvaluateAt(rare, null, 10f);
            SaliencyResult b = EvaluateAt(common, null, 10f);

            Assert.That(a.Unexpectedness, Is.EqualTo(0.9f).Within(0.001f));
            Assert.That(b.Unexpectedness, Is.EqualTo(0.1f).Within(0.001f));
            Assert.That(a.Total, Is.GreaterThan(b.Total));
            Assert.That(a.AmbientDb, Is.EqualTo(_config.DefaultAmbientDb));
            Object.DestroyImmediate(rare);
            Object.DestroyImmediate(common);
        }

        [Test]
        public void LinearRolloff_IsSilentBeyondMaxDistance()
        {
            var attenuation = new SoundAttenuation(AudioRolloffMode.Linear, 2f, 25f);
            var near = new SoundEvent(_crash, Vector3.zero, 0f, 110f, attenuation, "custom");
            SaliencyResult inside = SaliencyCalculator.Evaluate(in near, "npc", new Vector3(10f, 0f, 0f), _library, null, null, _config, 0f);
            SaliencyResult outside = SaliencyCalculator.Evaluate(in near, "npc", new Vector3(30f, 0f, 0f), _library, null, null, _config, 0f);

            // 10m: 1 - (10-2)/(25-2) = 0.652 → −3.7dB
            Assert.That(inside.ReceivedDb, Is.EqualTo(110f + 20f * Mathf.Log10(1f - 8f / 23f)).Within(0.05f));
            Assert.That(outside.Audible, Is.False, "AudioSource 최대 거리 밖은 플레이어도 못 듣고 NPC도 못 듣는다");
        }

        [Test]
        public void LogRolloff_StopsAttenuatingAfterMaxDistance()
        {
            var attenuation = new SoundAttenuation(AudioRolloffMode.Logarithmic, 1f, 20f);
            Assert.That(attenuation.Gain(0.5f, 1f), Is.EqualTo(1f).Within(0.0001f));
            Assert.That(attenuation.Gain(10f, 1f), Is.EqualTo(0.1f).Within(0.0001f));
            Assert.That(attenuation.Gain(40f, 1f), Is.EqualTo(attenuation.Gain(20f, 1f)).Within(0.0001f));
        }

        [Test]
        public void LogRolloff_IsInaudibleBeyondMaxDistance_SoSmallerMaxDistanceNeverReachesFarther()
        {
            // 경적(Max 30m)이 폭죽(Max 50m)보다 멀리 인지되던 역전: 30m 밖에서 크기가 고정돼 주변보다 계속 컸다.
            var horn = new SoundEvent(_crash, Vector3.zero, 0f, 83f,
                new SoundAttenuation(AudioRolloffMode.Logarithmic, 1f, 30f), "custom");
            SaliencyResult inside = SaliencyCalculator.Evaluate(in horn, "npc", new Vector3(20f, 0f, 0f), null, null, null, _config, 0f);
            SaliencyResult outside = SaliencyCalculator.Evaluate(in horn, "npc", new Vector3(60f, 0f, 0f), null, null, null, _config, 0f);

            Assert.That(inside.Audible, Is.True);
            Assert.That(outside.Audible, Is.False, "Max Distance 밖은 들리지 않음(옵션 기본값)");
        }

        [Test]
        public void Emit_ReturnsReportWithEveryListenerInRange()
        {
            _system.Register(new FakeListener("near", new Vector3(5f, 0f, 0f), _library));
            _system.Register(new FakeListener("far", new Vector3(500f, 0f, 0f), _library));
            var e = new SoundEvent(_crash, Vector3.zero, 0f);
            SaliencyReport report = _system.Emit(in e);

            Assert.That(report.Results.Count, Is.EqualTo(1), "최대 청취 거리 밖은 계산하지 않는다");
            Assert.That(report.TryGet("near", out SaliencyResult near), Is.True);
            Assert.That(near.Perceived, Is.True);
            Assert.That(report.PerceivedCount, Is.EqualTo(1));
        }

        [Test]
        public void Prompt_DescribesRecentPerceivedSounds()
        {
            var listener = new FakeListener("npc", new Vector3(4f, 0f, 0f), _library);
            _system.Register(listener);
            var e = new SoundEvent(_crash, Vector3.zero, 0f);
            _system.Emit(in e);
            var recent = new System.Collections.Generic.List<SaliencyResult>();
            _now = 2f;
            _system.GetRecentPerceived("npc", 60f, recent);

            string text = SaliencyPrompt.Build(recent, _now);
            Assert.That(text.Contains("[주변 소리 (네가 직접 들은 것)]"), Is.True);
            Assert.That(text.Contains("방금"), Is.True);
            Assert.That(text.Contains("가까이(약 4m)"), Is.True);
            Assert.That(text.Contains("주의가 확 쏠림"), Is.True);
            Assert.That(text.Contains("너는"), Is.False, "모델이 그대로 읽어 말할 만한 2인칭 문장을 넣지 않는다");

            var excluded = new System.Collections.Generic.HashSet<long> { e.EventId };
            Assert.That(SaliencyPrompt.Build(recent, _now, excluded), Is.EqualTo(string.Empty), "기억에 이미 있는 사건은 뺀다");

            _now = 100f;
            _system.GetRecentPerceived("npc", 60f, recent);
            Assert.That(recent.Count, Is.EqualTo(0), "60초가 지나면 프롬프트에서 빠진다");
            Assert.That(SaliencyPrompt.Build(recent, _now), Is.EqualTo(SaliencyPrompt.NoSoundText),
                "들은 소리가 없으면 '못 들었다'고 답하도록 알려 준다(환각 방지)");
        }

        [TearDown]
        public void TearDown()
        {
            foreach (Object o in new Object[] { _config, _ball, _crash, _everyday, _gunshot, _construction, _library, _street })
                Object.DestroyImmediate(o);
        }
    }
}
