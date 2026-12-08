using UnityEngine;
using UnityEngine.Audio;

/// <summary>
/// One instance per scene. Listens to ThrowableImpact without changing AI event data.
/// Reuses a fixed set of 3D sources anchored at each collision position.
/// </summary>
[DisallowMultipleComponent]
public sealed class ThrowableImpactAudio : MonoBehaviour
{
    [Header("Sound")]
    [SerializeField] private AudioClip impactClip;
    [SerializeField] private AudioMixerGroup outputMixer;
    [SerializeField, Range(0f, 1f)] private float maxVolume = 0.8f;
    [SerializeField, Range(0f, 1f)] private float quietVolume = 0.15f;
    [SerializeField, Min(0.1f)] private float fullVolumeSpeed = 10f;

    [Header("3D Distance (from AudioListener)")]
    [SerializeField, Min(0.01f)] private float minDistance = 2f;
    [SerializeField, Min(0.02f)] private float maxDistance = 25f;

    [Header("Capacity")]
    [SerializeField, Range(1, 32)] private int maxVoices = 12;

    private AudioSource[] voices;

    private void Awake()
    {
        if (impactClip == null)
        {
            Debug.LogError("ThrowableImpactAudio: Assign Impact Clip before Play.", this);
            enabled = false;
            return;
        }

        voices = new AudioSource[Mathf.Clamp(maxVoices, 1, 32)];
        for (int i = 0; i < voices.Length; i++)
        {
            var voiceObject = new GameObject("ImpactVoice_" + i);
            voiceObject.transform.SetParent(transform, false);
            AudioSource source = voiceObject.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.loop = false;
            source.spatialBlend = 1f;
            source.rolloffMode = AudioRolloffMode.Linear;
            source.dopplerLevel = 0f;
            source.pitch = 1f;
            voices[i] = source;
        }
    }

    private void OnEnable()
    {
        // Awake completes before the initial subscription.
        if (voices == null) return;
        ThrowableImpact.ImpactOccurred -= OnImpact;
        ThrowableImpact.ImpactOccurred += OnImpact;
    }

    private void OnDisable()
    {
        ThrowableImpact.ImpactOccurred -= OnImpact;
        if (voices == null) return;
        foreach (AudioSource voice in voices)
            if (voice != null) voice.Stop();
    }

    private void OnImpact(ThrowableImpact.ImpactInfo info)
    {
        if (!isActiveAndEnabled || impactClip == null || voices == null) return;
        if (float.IsNaN(info.RelativeSpeed) || float.IsInfinity(info.RelativeSpeed)) return;

        float intensity = Mathf.Clamp01(info.RelativeSpeed / Mathf.Max(0.1f, fullVolumeSpeed));
        float loud = Mathf.Clamp01(maxVolume);
        float quiet = Mathf.Clamp(quietVolume, 0f, loud);
        float volume = Mathf.Lerp(quiet, loud, intensity);
        if (volume <= 0f) return;

        foreach (AudioSource voice in voices)
        {
            if (voice == null || voice.isPlaying) continue;
            voice.transform.position = info.Position;
            voice.minDistance = Mathf.Max(0.01f, minDistance);
            voice.maxDistance = Mathf.Max(voice.minDistance + 0.01f, maxDistance);
            voice.outputAudioMixerGroup = outputMixer;
            voice.clip = impactClip;
            voice.volume = volume;
            voice.Play();
            return;
        }
        // At capacity, omit this sound instead of allocating or cutting off an existing one.
        // The original collision event is still available to other subscribers.
    }

    private void OnValidate()
    {
        maxVolume = Mathf.Clamp01(maxVolume);
        quietVolume = Mathf.Clamp(quietVolume, 0f, maxVolume);
        fullVolumeSpeed = Mathf.Max(0.1f, fullVolumeSpeed);
        minDistance = Mathf.Max(0.01f, minDistance);
        maxDistance = Mathf.Max(minDistance + 0.01f, maxDistance);
        maxVoices = Mathf.Clamp(maxVoices, 1, 32);
    }
}
