using System;
using GameEngineering.Perception.AudioSaliency;
using GameEngineering.Perception.AudioSaliency.Integration;
using UnityEngine;

[Serializable]
public sealed class NPCEmotionValues
{
    [SerializeField, Range(0f, 100f)] private float fear;
    [SerializeField, Range(0f, 100f)] private float sadness;
    [SerializeField, Range(0f, 100f)] private float happiness;
    [SerializeField, Range(0f, 100f)] private float anger;

    public float Fear => fear;
    public float Sadness => sadness;
    public float Happiness => happiness;
    public float Anger => anger;

    public void Add(NPCEmotion emotion, float amount)
    {
        switch (emotion)
        {
            case NPCEmotion.Fear:
                fear = Mathf.Clamp(fear + amount, 0f, 100f);
                break;
            case NPCEmotion.Sad:
                sadness = Mathf.Clamp(sadness + amount, 0f, 100f);
                break;
            case NPCEmotion.Happy:
                happiness = Mathf.Clamp(happiness + amount, 0f, 100f);
                break;
            case NPCEmotion.Angry:
                anger = Mathf.Clamp(anger + amount, 0f, 100f);
                break;
        }
    }

    public void Decay(float amount)
    {
        if (amount <= 0f)
        {
            return;
        }

        fear = Mathf.Max(0f, fear - amount);
        sadness = Mathf.Max(0f, sadness - amount);
        happiness = Mathf.Max(0f, happiness - amount);
        anger = Mathf.Max(0f, anger - amount);
    }

    public NPCEmotion GetDominantEmotion(float defaultThreshold = 20f)
    {
        float highestValue = Mathf.Max(Mathf.Max(fear, sadness), Mathf.Max(happiness, anger));
        if (highestValue < defaultThreshold)
        {
            return NPCEmotion.Default;
        }

        if (highestValue == fear)
        {
            return NPCEmotion.Fear;
        }
        if (highestValue == sadness)
        {
            return NPCEmotion.Sad;
        }
        if (highestValue == happiness)
        {
            return NPCEmotion.Happy;
        }
        return NPCEmotion.Angry;
    }
}

[DisallowMultipleComponent]
public sealed class NPCEmotionState : MonoBehaviour
{
    private const float ImpactEmotionRange = 8f;
    private const float FullImpactSpeed = 8f;
    private const float MaxImpactFear = 24f;
    private const float MaxFirecrackerFear = 45f;
    private const float MaxHornEmotion = 32f;
    private const float HornRepeatWindowSeconds = 8f;

    [SerializeField] private NPCEmotionValues values = new();
    [SerializeField, Range(0f, 100f)] private float defaultThreshold = 20f;
    [SerializeField, Min(0f)] private float decayPerSecond = 1f;

    private bool decayPaused;
    private NPCHearingSensor hearingSensor;
    private SaliencyListener saliencyListener;
    private long lastHornEventId;
    private float lastHornTime = float.NegativeInfinity;

    public NPCEmotionValues Values => values;
    public NPCEmotion CurrentEmotion => values.GetDominantEmotion(defaultThreshold);
    public bool IsDecayPaused => decayPaused;

    private void OnEnable()
    {
        hearingSensor = GetComponent<NPCHearingSensor>();
        if (hearingSensor != null)
            hearingSensor.ImpactHeard += OnImpactHeard;

        AudioSaliency.OnSoundPerceived += OnSoundPerceived;
    }

    private void OnDisable()
    {
        if (hearingSensor != null)
            hearingSensor.ImpactHeard -= OnImpactHeard;

        AudioSaliency.OnSoundPerceived -= OnSoundPerceived;
    }

    private void OnImpactHeard(NPCHearingSensor.HeardImpact impact)
    {
        float proximity = 1f - Mathf.Clamp01(impact.Distance / ImpactEmotionRange);
        float intensity = Mathf.Clamp01(impact.Impact.RelativeSpeed / FullImpactSpeed);
        float strength = Mathf.Lerp(0.5f, 1f, intensity);
        float emotionChange = AddEventEmotion(NPCEmotion.Fear, MaxImpactFear * proximity * strength);
        if (TryGetComponent(out NPCLevel3Behaviour level3))
            level3.RequestEventDecision(impact.EventId, NPCEventKind.BallImpact,
                "공이 부딪치는 소리를 들었다.",
                impact.Position, impact.Distance, intensity, emotionChange: emotionChange);
    }

    private void OnSoundPerceived(string listenerId, SaliencyResult result)
    {
        string sourceId = result.Sound.SourceId ?? string.Empty;
        bool isHorn = sourceId == "PlayerNoiseEmitter" ||
                      sourceId.StartsWith("DemoNoise_", StringComparison.Ordinal);
        bool isFirecracker = sourceId == "PlayerFirecracker" ||
                             sourceId.StartsWith("DemoFirecracker_", StringComparison.Ordinal);
        if (!result.Perceived || (!isHorn && !isFirecracker))
            return;

        // The audio bootstrap may attach this listener after the emotion state is enabled.
        if (saliencyListener == null && !TryGetComponent(out saliencyListener))
            return;
        if (!saliencyListener.isActiveAndEnabled || saliencyListener.Id != listenerId)
            return;

        if (isHorn && lastHornEventId == result.Sound.EventId)
            return;

        bool repeatedHorn = isHorn && result.EvaluatedAt - lastHornTime <= HornRepeatWindowSeconds;
        if (isHorn)
        {
            lastHornEventId = result.Sound.EventId;
            lastHornTime = result.EvaluatedAt;
        }

        float strength = Mathf.Clamp01(result.Total);
        float maxChange = isFirecracker ? MaxFirecrackerFear : MaxHornEmotion;
        float emotionChange = AddEventEmotion(repeatedHorn ? NPCEmotion.Angry : NPCEmotion.Fear, maxChange * strength);
        float threat = result.Profile != null ? result.Profile.Threat : 0f;
        string sound = isFirecracker ? "폭죽 폭발음" : "경적 소리";
        string repetition = repeatedHorn ? " 짧은 시간 안에 다시 들린 경적이다." : "";
        string situation = $"{result.Distance:0.0}m 거리에서 {sound}를 들었다.{repetition}";
        if (TryGetComponent(out NPCMemoryStore store))
        {
            float importance = 0.25f + 0.35f * strength + 0.15f * Mathf.Clamp01(threat);
            store.AddEventWithEmotionChange(NPCMemoryType.Sound, situation, sourceId,
                result.Sound.EventId, importance, -emotionChange / 100f, emotionChange, result.Sound.Position);
        }

        if (TryGetComponent(out NPCLevel2Behaviour level2))
        {
            if (isFirecracker)
                level2.ReactToFirecracker(result.Sound.Position, emotionChange, situation);
            else
                level2.ReactToHorn(result.Sound.Position, situation);
        }
        if (TryGetComponent(out NPCLevel3Behaviour level3))
        {
            NPCEventKind kind = isFirecracker ? NPCEventKind.Firecracker : NPCEventKind.Horn;
            level3.RequestEventDecision(result.Sound.EventId, kind,
                $"주변에서 {sound}를 들었다.",
                result.Sound.Position, result.Distance, result.Total, threat, emotionChange, repeatedHorn);
        }
    }

    private void Update()
    {
        if (!decayPaused)
        {
            values.Decay(decayPerSecond * Time.deltaTime);
        }
    }

    public void AddEmotion(NPCEmotion emotion, float amount)
    {
        values.Add(emotion, amount);
    }

    internal float AddEventEmotion(NPCEmotion emotion, float amount)
    {
        float before = emotion switch
        {
            NPCEmotion.Fear => values.Fear,
            NPCEmotion.Happy => values.Happiness,
            NPCEmotion.Sad => values.Sadness,
            NPCEmotion.Angry => values.Anger,
            _ => 100f
        };
        AddEmotion(emotion, amount);
        return Mathf.Clamp(before + amount, 0f, 100f) - before;
    }

    public void PauseDecay()
    {
        decayPaused = true;
    }

    public void ResumeDecay()
    {
        decayPaused = false;
    }
}
