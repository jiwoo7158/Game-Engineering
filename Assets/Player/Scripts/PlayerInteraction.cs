using System;
using StarterAssets;
using UnityEngine;
using UnityEngine.InputSystem;

[DisallowMultipleComponent]
[RequireComponent(typeof(StarterAssetsInputs), typeof(ThirdPersonController))]
public sealed class PlayerInteraction : MonoBehaviour
{
    [Header("Detection")]
    [SerializeField] private Camera interactionCamera;
    [SerializeField, Min(0.1f)] private float rayDistance = 6f;
    [SerializeField] private LayerMask npcLayers;
    [Tooltip("Walls and environment layers. Exclude the player layer.")]
    [SerializeField] private LayerMask obstructionLayers;

    private StarterAssetsInputs _inputs;
    private ThirdPersonController _controller;
    private Animator _animator;
    private bool _isTalking;
    private bool _controllerWasEnabled;
    private bool _previousLookInput;
    private bool _previousCursorLocked;
    private bool _previousCursorVisible;
    private CursorLockMode _previousLockMode;
    private Collider _offeredTarget;
    private float _offerExpiresAt;
    private Func<bool> _offerIsValid;
    private Collider _talkTarget;
    private NPCInteraction _talkingNpc;

    private static readonly int SpeedId = Animator.StringToHash("Speed");
    private static readonly int MotionSpeedId = Animator.StringToHash("MotionSpeed");
    private bool _hasSpeed;
    private bool _hasMotionSpeed;

    public bool IsTalking => _isTalking;
    public Collider CurrentTarget { get; private set; }

    private void Awake()
    {
        _inputs = GetComponent<StarterAssetsInputs>();
        _controller = GetComponent<ThirdPersonController>();
        _animator = GetComponentInChildren<Animator>();

        if (interactionCamera == null)
            interactionCamera = Camera.main;

        if (interactionCamera == null || npcLayers.value == 0)
        {
            Debug.LogError("PlayerInteraction: Assign a Camera and NPC Layers.", this);
            enabled = false;
            return;
        }

        if (_animator != null)
        {
            foreach (AnimatorControllerParameter parameter in _animator.parameters)
            {
                if (parameter.type != AnimatorControllerParameterType.Float)
                    continue;
                if (parameter.nameHash == SpeedId) _hasSpeed = true;
                if (parameter.nameHash == MotionSpeedId) _hasMotionSpeed = true;
            }
        }
    }

    private void Update()
    {
        // Consume the request even when no NPC is being aimed at.
        bool interactPressed = _inputs.interact;
        _inputs.interact = false;

        if (_isTalking)
        {
            ClearInputs();
            if (_talkTarget == null || !_talkTarget.gameObject.activeInHierarchy ||
                _talkingNpc == null || !_talkingNpc.IsTalking ||
                (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame))
            {
                EndDialogue();
            }
            return;
        }

        CurrentTarget = GetValidConversationOffer();
        if (CurrentTarget == null) CurrentTarget = FindTarget();
        if (interactPressed && CurrentTarget != null)
            BeginDialogue(CurrentTarget);
    }

    // A greeting proposes a target; this method never starts a conversation or locks input.
    public void SetConversationOffer(Collider target, float expiresAt, Func<bool> validator)
    {
        if (_isTalking || target == null || validator == null) return;
        _offeredTarget = target;
        _offerExpiresAt = expiresAt;
        _offerIsValid = validator;
    }

    public void ClearConversationOffer(Collider target)
    {
        if (_offeredTarget != target) return;
        _offeredTarget = null;
        _offerIsValid = null;
    }

    public bool IsNpcInteractionLayer(int layer) => (npcLayers.value & (1 << layer)) != 0;

    private Collider GetValidConversationOffer()
    {
        if (_offeredTarget == null) { _offerIsValid = null; return null; }
        if (Time.time >= _offerExpiresAt || !_offeredTarget.enabled ||
            !_offeredTarget.gameObject.activeInHierarchy ||
            !IsNpcInteractionLayer(_offeredTarget.gameObject.layer) ||
            Vector3.Distance(transform.position, _offeredTarget.transform.position) > rayDistance ||
            _offerIsValid == null || !_offerIsValid())
        {
            ClearConversationOffer(_offeredTarget);
            return null;
        }
        return _offeredTarget;
    }

    private Collider FindTarget()
    {
        if (interactionCamera == null)
            return null;

        Ray ray = interactionCamera.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
        int mask = npcLayers.value | obstructionLayers.value;
        if (!Physics.Raycast(ray, out RaycastHit hit, rayDistance,
                mask, QueryTriggerInteraction.Ignore))
            return null;

        // The nearest hit must be an NPC, not a wall.
        return (npcLayers.value & (1 << hit.collider.gameObject.layer)) != 0
            ? hit.collider : null;
    }

    private void BeginDialogue(Collider target)
    {
        if (_isTalking) return;

        NPCInteraction npc = target.GetComponentInParent<NPCInteraction>();
        if (npc == null)
        {
            Debug.LogWarning("Add NPCInteraction to the NPC root above this collider.", target);
            return;
        }
        npc.GetComponent<NPCLevel3Behaviour>()?.PrepareForPlayerConversation();
        if (!npc.StartConversation(transform))
            return;
        _talkingNpc = npc;
        ClearConversationOffer(_offeredTarget);

        _controllerWasEnabled = _controller.enabled;
        _previousLookInput = _inputs.cursorInputForLook;
        _previousCursorLocked = _inputs.cursorLocked;
        _previousLockMode = Cursor.lockState;
        _previousCursorVisible = Cursor.visible;

        _isTalking = true;
        _talkTarget = target;
        _controller.enabled = false;
        _inputs.cursorInputForLook = false;
        _inputs.cursorLocked = false;
        ClearInputs();

        // Avoid leaving the default Starter Assets running animation active.
        if (_animator != null)
        {
            if (_hasSpeed) _animator.SetFloat(SpeedId, 0f);
            if (_hasMotionSpeed) _animator.SetFloat(MotionSpeedId, 0f);
        }

        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
        Debug.Log($"Dialogue started: {target.name}", target);
        // Connect your dialogue UI here later.
    }

    // May also be called by a dialogue UI close button.
    public void EndDialogue()
    {
        if (!_isTalking) return;
        _isTalking = false;
        if (_talkingNpc != null)
            _talkingNpc.EndConversation();
        _talkingNpc = null;
        _talkTarget = null;
        CurrentTarget = null;

        if (_inputs != null)
        {
            ClearInputs();
            _inputs.cursorInputForLook = _previousLookInput;
            _inputs.cursorLocked = _previousCursorLocked;
        }
        if (_controller != null)
            _controller.enabled = _controllerWasEnabled;

        Cursor.lockState = _previousLockMode;
        Cursor.visible = _previousCursorVisible;
        Debug.Log("Dialogue ended.", this);
    }

    private void ClearInputs()
    {
        _inputs.move = Vector2.zero;
        _inputs.look = Vector2.zero;
        _inputs.jump = false;
        _inputs.sprint = false;
        _inputs.interact = false;
    }

    private void OnDisable()
    {
        ClearConversationOffer(_offeredTarget);
        EndDialogue();
    }
}
