using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

// Attach to the same player root as PlayerInteraction.
[DisallowMultipleComponent]
[RequireComponent(typeof(PlayerInteraction))]
[DefaultExecutionOrder(1000)]
public sealed class PlayerThrow : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private Rigidbody ballPrefab;
    [SerializeField] private Transform throwPoint;
    [SerializeField] private Camera aimCamera;

    [Header("Throw")]
    [SerializeField, Min(0.1f)] private float throwSpeed = 12f;
    [SerializeField, Min(0f)] private float upwardSpeed = 2f;
    [SerializeField, Min(0.05f)] private float cooldown = 0.4f;
    [SerializeField, Min(1f)] private float lifetime = 20f;

    [Header("Spawn Safety (world-space radius for the 0.2m ball)")]
    [SerializeField, Min(0.01f)] private float spawnRadius = 0.11f;
    [SerializeField] private Vector3 localCheckOrigin = new Vector3(0f, 1.3f, 0f);
    [SerializeField] private LayerMask obstructionMask = ~0;

    private PlayerInteraction interaction;
    private float nextThrowTime;
    private bool pendingThrow;

    private void Awake()
    {
        interaction = GetComponent<PlayerInteraction>();
        if (aimCamera == null) aimCamera = Camera.main;

        if (ballPrefab == null || throwPoint == null || aimCamera == null ||
            !throwPoint.IsChildOf(transform))
        {
            Debug.LogError("PlayerThrow: Assign Ball Prefab, child ThrowPoint, and MainCamera.", this);
            enabled = false;
            return;
        }

        if (ballPrefab.isKinematic || !ballPrefab.gameObject.activeSelf ||
            ballPrefab.GetComponentInChildren<Collider>() == null)
        {
            Debug.LogError("PlayerThrow: Ball prefab must be active, non-kinematic, and have a collider.", this);
            enabled = false;
        }
    }

    private bool CanThrow()
    {
        return interaction != null && interaction.isActiveAndEnabled &&
               !interaction.IsTalking && Cursor.lockState == CursorLockMode.Locked &&
               Application.isFocused && Time.timeScale > 0f;
    }

    private void Update()
    {
        pendingThrow = false;
        if (!CanThrow() || Time.time < nextThrowTime) return;

        Mouse mouse = Mouse.current;
        if (mouse == null || !mouse.leftButton.wasPressedThisFrame) return;
        if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()) return;
        pendingThrow = true;
    }

    private void LateUpdate()
    {
        // Recheck after this frame's dialogue/UI updates.
        if (!pendingThrow) return;
        pendingThrow = false;
        if (!CanThrow() || aimCamera == null || throwPoint == null || ballPrefab == null) return;

        nextThrowTime = Time.time + cooldown;
        if (IsSpawnBlocked()) return;

        // No parent: the released ball must not follow the player.
        Rigidbody ball = Instantiate(ballPrefab, throwPoint.position, Quaternion.identity);

        if (ball.TryGetComponent<ThrowableImpact>(out var impact))
        {
            impact.Initialize(gameObject);
        }

        Collider[] playerColliders = GetComponentsInChildren<Collider>();
        Collider[] ballColliders = ball.GetComponentsInChildren<Collider>();
        foreach (Collider ballCollider in ballColliders)
        {
            foreach (Collider playerCollider in playerColliders)
            {
                if (ballCollider != null && playerCollider != null)
                    Physics.IgnoreCollision(ballCollider, playerCollider, true);
            }
        }

        // Set initial velocity once; gravity handles the rest.
        ball.linearVelocity = aimCamera.transform.forward * throwSpeed + Vector3.up * upwardSpeed;
        Destroy(ball.gameObject, lifetime);
    }

    private bool BelongsToPlayer(Collider other)
    {
        return other.transform == transform || other.transform.IsChildOf(transform);
    }

    private bool IsSpawnBlocked()
    {
        Vector3 origin = transform.TransformPoint(localCheckOrigin);
        Vector3 destination = throwPoint.position;
        // These queries run only on a throw attempt, not every frame.
        foreach (Collider hit in Physics.OverlapSphere(origin, spawnRadius, obstructionMask,
                     QueryTriggerInteraction.Ignore))
            if (!BelongsToPlayer(hit)) return true;

        foreach (Collider hit in Physics.OverlapSphere(destination, spawnRadius, obstructionMask,
                     QueryTriggerInteraction.Ignore))
            if (!BelongsToPlayer(hit)) return true;

        Vector3 delta = destination - origin;
        float distance = delta.magnitude;
        if (distance > 0.001f)
        {
            foreach (RaycastHit hit in Physics.SphereCastAll(origin, spawnRadius,
                         delta / distance, distance, obstructionMask, QueryTriggerInteraction.Ignore))
                if (!BelongsToPlayer(hit.collider)) return true;
        }
        return false;
    }

    private void OnDisable() => pendingThrow = false;
}
