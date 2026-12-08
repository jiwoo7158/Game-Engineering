using System.Collections.Generic;

namespace GameEngineering.Perception.AudioSaliency
{
    /// <summary>
    /// 소리 하나에 대한 계산 결과 묶음. Emit / Report / SaliencySound.Play가 반환한다.
    /// 이벤트를 만든 쪽이 "이 소리를 누가 얼마나 신경 썼는지"를 바로 확인할 때 쓴다.
    /// </summary>
    public sealed class SaliencyReport
    {
        public static readonly SaliencyReport Empty = new(default, new List<SaliencyResult>());

        private readonly List<SaliencyResult> _results;

        public SaliencyReport(SoundEvent sound, List<SaliencyResult> results)
        {
            Sound = sound;
            _results = results ?? new List<SaliencyResult>();
            foreach (SaliencyResult r in _results)
                if (r.Perceived) PerceivedCount++;
        }

        public SoundEvent Sound { get; }
        public long EventId => Sound.EventId;

        /// <summary>범위 안 NPC별 결과(못 들은 NPC 포함, Audible=false).</summary>
        public IReadOnlyList<SaliencyResult> Results => _results;

        /// <summary>인지 임계값을 넘은 NPC 수.</summary>
        public int PerceivedCount { get; }

        public bool TryGet(string npcId, out SaliencyResult result)
        {
            foreach (SaliencyResult r in _results)
            {
                if (r.ListenerId == npcId)
                {
                    result = r;
                    return true;
                }
            }
            result = default;
            return false;
        }
    }
}
