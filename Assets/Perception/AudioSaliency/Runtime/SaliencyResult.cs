namespace GameEngineering.Perception.AudioSaliency
{
    /// <summary>
    /// 한 NPC가 한 소리를 들었을 때의 계산 결과. Threat·Curiosity 같은 의미 정보는 넣지 않는다
    /// (받는 쪽이 Sound.Profile에서 조회).
    /// </summary>
    public readonly struct SaliencyResult
    {
        public readonly string ListenerId;
        public readonly SoundEvent Sound;
        /// <summary>듣는 NPC가 있는 장소(주변 소음 기준).</summary>
        public readonly string ZoneName;
        /// <summary>예상 정도·습관화를 판단한 장소(소리가 난 장소, 없으면 듣는 장소). 장소가 없으면 SaliencyCalculator.RarityLabel.</summary>
        public readonly string SourceZoneName;

        public readonly float Distance;
        public readonly float ReceivedDb;
        public readonly float AmbientDb;
        public readonly float SnrDb;
        public readonly bool Audible;

        public readonly float RelativeLoudness;
        public readonly float Unexpectedness;
        public readonly float Novelty;
        public readonly float Suddenness;

        public readonly float BaseScore;
        public readonly float HabituationFactor;
        public readonly float Total;
        public readonly bool Perceived;
        public readonly float EvaluatedAt;

        public SoundProfile Profile => Sound.Profile;

        public SaliencyResult(
            string listenerId,
            in SoundEvent sound,
            string zoneName,
            string sourceZoneName,
            float distance,
            float receivedDb,
            float ambientDb,
            float snrDb,
            bool audible,
            float relativeLoudness,
            float unexpectedness,
            float novelty,
            float suddenness,
            float baseScore,
            float habituationFactor,
            float total,
            bool perceived,
            float evaluatedAt)
        {
            ListenerId = listenerId;
            Sound = sound;
            ZoneName = zoneName;
            SourceZoneName = sourceZoneName;
            Distance = distance;
            ReceivedDb = receivedDb;
            AmbientDb = ambientDb;
            SnrDb = snrDb;
            Audible = audible;
            RelativeLoudness = relativeLoudness;
            Unexpectedness = unexpectedness;
            Novelty = novelty;
            Suddenness = suddenness;
            BaseScore = baseScore;
            HabituationFactor = habituationFactor;
            Total = total;
            Perceived = perceived;
            EvaluatedAt = evaluatedAt;
        }

        public override string ToString() =>
            $"{ListenerId} <- {Sound.SoundName}: Total={Total:0.00} " +
            $"(L={RelativeLoudness:0.00}, U={Unexpectedness:0.00}, N={Novelty:0.00}, S={Suddenness:0.00}, " +
            $"SNR={SnrDb:0.0}dB, {(Perceived ? "perceived" : Audible ? "ignored" : "masked")})";
    }
}
