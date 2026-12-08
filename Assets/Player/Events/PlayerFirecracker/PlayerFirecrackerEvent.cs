using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using GameEngineering.Perception.AudioSaliency;

/// <summary>Player action only. NPC perception/decisions remain with the team's systems.</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(PlayerInteraction))]
[DefaultExecutionOrder(1000)]
public sealed class PlayerFirecrackerEvent : MonoBehaviour
{
    [SerializeField] private Key triggerKey = Key.F;
    [SerializeField] private Camera aimCamera;
    [SerializeField] private AudioClip explosionClip;
    [Tooltip("Optional override for the built-in firecracker sound profile.")]
    [SerializeField] private SoundProfile profile;
    [SerializeField, Min(0.1f)] private float throwSpeed = 8f;
    [SerializeField, Min(0f)] private float upwardSpeed = 2f;
    [SerializeField, Min(0.1f)] private float fuseSeconds = 1.2f;
    [SerializeField, Min(0.1f)] private float cooldown = 2.5f;
    [SerializeField, Range(0.01f, 1f)] private float volume = 0.7f;
    [SerializeField] private LayerMask obstructionMask = ~0;
    [SerializeField] private TMP_FontAsset feedbackFont;
    [SerializeField] private bool logToConsole = true;

    private PlayerInteraction interaction;
    private SoundProfile defaultProfile;
    private PlayerNoiseFeedback feedback;
    private float nextAllowedTime;
    private bool pending;
    private bool warnedMissingClip;

    private void Awake()
    {
        interaction = GetComponent<PlayerInteraction>();
        if (aimCamera == null) aimCamera = Camera.main;
        if (profile == null)
            defaultProfile = Resources.Load<SoundProfile>("PlayerEvents/Sound_Firecracker");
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
        if (!CanAct() || Time.time < nextAllowedTime) return;
        if (aimCamera == null) aimCamera = Camera.main;
        if (aimCamera == null) return;
        if (explosionClip == null || (profile == null && defaultProfile == null))
        {
            if (!warnedMissingClip)
                Debug.LogWarning("[PlayerFirecracker] Assign Explosion Clip and ensure the bundled Sound_Firecracker resource exists (or assign Profile). Nothing was thrown.", this);
            warnedMissingClip = true;
            return;
        }
        warnedMissingClip = false;
        Vector3 origin = transform.TransformPoint(new Vector3(0f, 1.3f, 0f));
        Vector3 direction = aimCamera.transform.forward;
        Vector3 spawn = origin + direction * 0.65f;
        if (IsBlocked(origin, spawn))
        {
            if (logToConsole) Debug.Log("[PlayerFirecracker] Throw blocked by nearby geometry.", this);
            return;
        }
        nextAllowedTime = Time.time + Mathf.Max(0.1f, cooldown);
        var projectileObject = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        projectileObject.name = "PlayerFirecracker";
        projectileObject.transform.position = spawn;
        projectileObject.transform.localScale = Vector3.one * 0.14f;
        var collider = projectileObject.GetComponent<Collider>();
        foreach (var playerCollider in GetComponentsInChildren<Collider>())
            if (playerCollider != null) Physics.IgnoreCollision(collider, playerCollider, true);
        var body = projectileObject.AddComponent<Rigidbody>();
        body.mass = 0.1f;
        body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        body.interpolation = RigidbodyInterpolation.Interpolate;
        body.linearVelocity = direction * throwSpeed + Vector3.up * upwardSpeed;
        projectileObject.AddComponent<PlayerFirecrackerProjectile>().Initialize(
            explosionClip, profile != null ? profile : defaultProfile,
            Mathf.Max(0.1f, fuseSeconds), volume, logToConsole);

        if (feedback == null)
        {
            var labelObject = new GameObject("PlayerFirecrackerFeedback");
            labelObject.transform.SetParent(transform, false);
            feedback = labelObject.AddComponent<PlayerNoiseFeedback>();
        }
        feedback.Show(feedbackFont, new Vector3(0f, 2.3f, 0f), 1.2f, "폭죽!", "BOOM!");
    }

    private bool IsOther(Collider hit) => hit != null &&
        hit.transform != transform && !hit.transform.IsChildOf(transform);

    private bool IsBlocked(Vector3 origin, Vector3 destination)
    {
        const float radius = 0.08f;
        foreach (var hit in Physics.OverlapSphere(origin, radius, obstructionMask, QueryTriggerInteraction.Ignore))
            if (IsOther(hit)) return true;
        foreach (var hit in Physics.OverlapSphere(destination, radius, obstructionMask, QueryTriggerInteraction.Ignore))
            if (IsOther(hit)) return true;
        Vector3 delta = destination - origin;
        foreach (var hit in Physics.SphereCastAll(origin, radius, delta.normalized, delta.magnitude,
                     obstructionMask, QueryTriggerInteraction.Ignore))
            if (IsOther(hit.collider)) return true;
        return false;
    }

    private void OnDisable()
    {
        pending = false;
        if (feedback != null) feedback.Hide();
    }

    private void OnDestroy()
    {
        if (feedback != null) Destroy(feedback.gameObject);
    }
}
