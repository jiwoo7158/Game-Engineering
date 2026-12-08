using UnityEngine;
using GameEngineering.Perception.AudioSaliency;
using GameEngineering.Perception.AudioSaliency.Integration;

/// <summary>Fuse, local effects and a single sound report. Does not apply damage or NPC emotions.</summary>
public sealed class PlayerFirecrackerProjectile : MonoBehaviour
{
    private AudioClip clip;
    private SaliencySound sound;
    private float burstAt;
    private float burstStartedAt;
    private float volume;
    private bool logToConsole;
    private bool initialized;
    private bool exploded;
    private Light flash;
    private Transform[] sparks;
    private Vector3[] sparkVelocities;
    private Vector3 burstPosition;

    public void Initialize(AudioClip audioClip, SoundProfile profile, float fuse, float gain, bool log)
    {
        if (initialized) return;
        initialized = true;
        clip = audioClip;
        volume = gain;
        logToConsole = log;
        burstAt = Time.time + fuse;
        var source = gameObject.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.spatialBlend = 1f;
        source.rolloffMode = AudioRolloffMode.Logarithmic;
        source.minDistance = 1f;
        source.maxDistance = 50f;
        source.dopplerLevel = 0f;
        sound = gameObject.AddComponent<SaliencySound>();
        sound.SetProfile(profile);
        Tint(GetComponent<Renderer>(), new Color(1f, 0.2f, 0.05f));
        // Also bounds lifetime if disabled before its fuse expires.
        Destroy(gameObject, fuse + Mathf.Max(audioClip.length, 0.8f) + 1f);
    }

    private void Update()
    {
        if (!initialized) return;
        if (!exploded)
        {
            if (Time.time >= burstAt) Explode();
            return;
        }
        float age = Time.time - burstStartedAt;
        if (flash != null) flash.intensity = Mathf.Max(0f, 2f * (1f - age / 0.15f));
        if (sparks == null) return;
        for (int i = 0; i < sparks.Length; i++)
        {
            if (sparks[i] == null) continue;
            if (age >= 0.55f) { Destroy(sparks[i].gameObject); continue; }
            sparks[i].position = burstPosition + sparkVelocities[i] * age + Vector3.down * (2f * age * age);
            float size = 0.06f * (1f - age / 0.55f);
            // Projectile's scale is 0.14; counter it so spark sizes are in world metres.
            sparks[i].localScale = Vector3.one * (size / 0.14f);
        }
    }

    private void Explode()
    {
        if (exploded) return;
        exploded = true;
        burstStartedAt = Time.time;
        burstPosition = transform.position;
        GetComponent<Rigidbody>().isKinematic = true;
        GetComponent<Collider>().enabled = false;
        GetComponent<Renderer>().enabled = false;
        CreateBurst();
        // Exactly one event at the detonation location; impacts do not report another event.
        // No owner/target claims are supplied as NPC-perceived information.
        SaliencyReport report = sound.Play(clip, volume, 0, null);
        if (!logToConsole) return;
        Debug.Log($"[PlayerFirecracker] Event={report.EventId} Position={burstPosition:F2} PerceivedBy={report.PerceivedCount}", this);
        foreach (var result in report.Results)
            Debug.Log($"[PlayerFirecracker] Event={report.EventId} NPC={result.ListenerId} " +
                $"Distance={result.Distance:F1}m Perceived={result.Perceived} Saliency={result.Total:F2}", this);
    }

    private void CreateBurst()
    {
        var lightObject = new GameObject("FirecrackerFlash");
        lightObject.transform.SetParent(transform, false);
        flash = lightObject.AddComponent<Light>();
        flash.type = LightType.Point;
        flash.color = new Color(1f, 0.65f, 0.15f);
        flash.range = 3f;
        flash.intensity = 2f;
        flash.shadows = LightShadows.None;
        sparks = new Transform[16];
        sparkVelocities = new Vector3[sparks.Length];
        for (int i = 0; i < sparks.Length; i++)
        {
            var spark = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            spark.name = "FirecrackerSpark";
            // Disable immediately; Destroy only removes the collider at the end of the frame.
            var collider = spark.GetComponent<Collider>();
            collider.enabled = false;
            Destroy(collider);
            spark.transform.SetParent(transform, false);
            spark.transform.localScale = Vector3.one * (0.06f / 0.14f);
            Tint(spark.GetComponent<Renderer>(), new Color(1f, 0.75f, 0.1f));
            sparks[i] = spark.transform;
            float angle = i * Mathf.PI * 2f / sparks.Length;
            sparkVelocities[i] = new Vector3(Mathf.Cos(angle), 0.3f + (i % 3) * 0.4f, Mathf.Sin(angle)) * 2f;
        }
    }

    private static void Tint(Renderer renderer, Color color)
    {
        if (renderer == null) return;
        var properties = new MaterialPropertyBlock();
        properties.SetColor("_BaseColor", color);
        properties.SetColor("_Color", color);
        renderer.SetPropertyBlock(properties);
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
    }
}
