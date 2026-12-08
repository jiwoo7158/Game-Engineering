using UnityEngine;
using TMPro;
using UnityEngine.InputSystem;
using GameEngineering.Perception.AudioSaliency;
using GameEngineering.Perception.AudioSaliency.Integration;

/// <summary>Player-owned noise action. Perception and NPC decisions belong to AudioSaliency/AI.</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(PlayerInteraction))]
[DefaultExecutionOrder(1000)]
public sealed class PlayerNoiseEvent : MonoBehaviour
{
    [SerializeField] private Key triggerKey = Key.N;
    [SerializeField] private AudioClip noiseClip;
    [Tooltip("Optional. Empty uses a runtime noise profile; does not force an NPC emotion.")]
    [SerializeField] private SoundProfile profile;
    [SerializeField, Min(0.1f)] private float cooldown = 2f;
    [SerializeField, Range(0.01f, 1f)] private float volume = 0.6f;
    [SerializeField] private Vector3 localSoundPosition = new Vector3(0f, 1.3f, 0f);
    [SerializeField] private bool logToConsole = true;

    [Header("Action Feedback")]
    [SerializeField] private bool showActionFeedback = true;
    [Tooltip("Assign a Korean TMP font to display 소란!; otherwise falls back to NOISE!.")]
    [SerializeField] private TMP_FontAsset feedbackFont;
    [SerializeField] private Vector3 feedbackOffset = new Vector3(0f, 2.3f, 0f);
    [SerializeField, Min(0.1f)] private float feedbackDuration = 1.2f;

    private PlayerNoiseFeedback feedback;
    private PlayerInteraction interaction;
    private SaliencySound emitter;
    private SoundProfile runtimeProfile;
    private float nextAllowedTime;
    private bool pending;
    private bool warnedMissingClip;

    public SaliencyReport LastReport { get; private set; } = SaliencyReport.Empty;

    private void Awake()
    {
        interaction = GetComponent<PlayerInteraction>();
        // A dedicated runtime child avoids changing any existing player AudioSource.
        var soundObject = new GameObject("PlayerNoiseEmitter");
        soundObject.transform.SetParent(transform, false);
        soundObject.transform.localPosition = localSoundPosition;
        var source = soundObject.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.spatialBlend = 1f;
        source.rolloffMode = AudioRolloffMode.Logarithmic;
        source.minDistance = 1f;
        source.maxDistance = 30f;
        source.dopplerLevel = 0f;
        emitter = soundObject.AddComponent<SaliencySound>();
        if (profile == null)
        {
            runtimeProfile = SoundProfile.CreateRuntime(
                name: "PlayerNoise", sourceLevelDb: 90f, suddenness: 0.8f,
                habituationRate: 0.5f, threat: 0f, curiosity: 0.2f,
                rarity: 0.6f, levelSource: SoundLevelSource.AutoFromAudio,
                promptDescription: "짧고 큰 경적 소리");
        }
        emitter.SetProfile(profile != null ? profile : runtimeProfile);
    }

    private bool CanAct() => isActiveAndEnabled && interaction != null &&
        interaction.isActiveAndEnabled && !interaction.IsTalking &&
        Application.isFocused && Time.timeScale > 0f &&
        Cursor.lockState == CursorLockMode.Locked;

    private void Update()
    {
        pending = CanAct() && Time.time >= nextAllowedTime &&
            triggerKey != Key.None && Keyboard.current != null &&
            Keyboard.current[triggerKey].wasPressedThisFrame;
    }

    private void LateUpdate()
    {
        if (!pending) return;
        pending = false;
        // Recheck after dialogue/UI updates in the same frame.
        if (!CanAct() || Time.time < nextAllowedTime || emitter == null) return;
        if (noiseClip == null)
        {
            if (!warnedMissingClip)
                Debug.LogWarning("[PlayerNoise] Assign Noise Clip. No sound/event was emitted.", this);
            warnedMissingClip = true;
            return;
        }
        warnedMissingClip = false;
        emitter.transform.localPosition = localSoundPosition;
        // One press is one event. Prevent overlapping playback even with a short cooldown.
        nextAllowedTime = Time.time + Mathf.Max(cooldown, noiseClip.length);
        LastReport = emitter.Play(noiseClip, volume, 0, null);
        if (showActionFeedback)
        {
            if (feedback == null)
            {
                var feedbackObject = new GameObject("PlayerNoiseFeedback");
                feedbackObject.transform.SetParent(transform, false);
                feedback = feedbackObject.AddComponent<PlayerNoiseFeedback>();
            }
            feedback.Show(feedbackFont, feedbackOffset, feedbackDuration);
        }
        if (!logToConsole) return;
        Debug.Log($"[PlayerNoise] Event={LastReport.EventId} PerceivedBy={LastReport.PerceivedCount}", this);
        foreach (var result in LastReport.Results)
            Debug.Log($"[PlayerNoise] Event={LastReport.EventId} NPC={result.ListenerId} " +
                $"Distance={result.Distance:F1}m Perceived={result.Perceived} Saliency={result.Total:F2}", this);
    }

    private void OnDisable()
    {
        pending = false;
        if (feedback != null) feedback.Hide();
        if (emitter != null) emitter.Source.Stop();
    }

    private void OnDestroy()
    {
        if (emitter != null) Destroy(emitter.gameObject);
        if (runtimeProfile != null) Destroy(runtimeProfile);
        if (feedback != null) Destroy(feedback.gameObject);
    }
}
