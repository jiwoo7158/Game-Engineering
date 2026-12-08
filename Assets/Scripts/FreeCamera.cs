using UnityEngine;
using UnityEngine.InputSystem;

[DisallowMultipleComponent]
[RequireComponent(typeof(Camera))]
public sealed class FreeCameraController : MonoBehaviour
{
    [Header("Movement")]
    [SerializeField, Min(0f)]
    private float moveSpeed = 5f;

    [SerializeField, Min(1f)]
    private float sprintMultiplier = 3f;

    [Header("Look")]
    [Tooltip("Mouse sensitivity in degrees per pixel.")]
    [SerializeField, Range(0.005f, 0.2f)]
    private float mouseSensitivity = 0.03f;

    [SerializeField, Range(1f, 89f)]
    private float maxPitch = 85f;

    [Header("Cursor")]
    [SerializeField]
    private bool lockCursorOnStart = true;

    private float _yaw;
    private float _pitch;

    private Keyboard _keyboard;
    private Mouse _mouse;

    private void Awake()
    {
        _keyboard = Keyboard.current;
        _mouse = Mouse.current;

        Vector3 currentRotation = transform.eulerAngles;

        _yaw = currentRotation.y;

        // 0~360도를 -180~180도로 변환
        _pitch = Mathf.DeltaAngle(0f, currentRotation.x);
        _pitch = Mathf.Clamp(_pitch, -maxPitch, maxPitch);
    }

    private void Start()
    {
        if (lockCursorOnStart)
        {
            LockCursor();
        }
    }

    private void Update()
    {
        // 장치가 없는 환경에 대한 방어
        _keyboard ??= Keyboard.current;
        _mouse ??= Mouse.current;

        if (_keyboard == null || _mouse == null)
            return;

        HandleCursor();

        if (Cursor.lockState == CursorLockMode.Locked)
        {
            HandleLook();
        }

        HandleMovement();
    }

    private void HandleLook()
    {
        Vector2 mouseDelta = _mouse.delta.ReadValue();

        _yaw += mouseDelta.x * mouseSensitivity;
        _pitch -= mouseDelta.y * mouseSensitivity;

        _pitch = Mathf.Clamp(_pitch, -maxPitch, maxPitch);

        transform.rotation = Quaternion.Euler(
            _pitch,
            _yaw,
            0f
        );
    }

    private void HandleMovement()
    {
        Vector3 input = Vector3.zero;

        if (_keyboard.wKey.isPressed)
            input += Vector3.forward;

        if (_keyboard.sKey.isPressed)
            input += Vector3.back;

        if (_keyboard.aKey.isPressed)
            input += Vector3.left;

        if (_keyboard.dKey.isPressed)
            input += Vector3.right;

        if (_keyboard.eKey.isPressed)
            input += Vector3.up;

        if (_keyboard.qKey.isPressed)
            input += Vector3.down;

        if (input.sqrMagnitude > 1f)
        {
            input.Normalize();
        }

        float speed = moveSpeed;

        if (_keyboard.leftShiftKey.isPressed)
        {
            speed *= sprintMultiplier;
        }

        // 좌우/앞뒤는 카메라 기준
        // 위/아래는 월드 기준
        Vector3 movement =
            transform.right * input.x +
            transform.forward * input.z +
            Vector3.up * input.y;

        transform.position += movement * speed * Time.deltaTime;
    }

    private void HandleCursor()
    {
        if (_keyboard.escapeKey.wasPressedThisFrame)
        {
            UnlockCursor();
            return;
        }

        if (_mouse.leftButton.wasPressedThisFrame &&
            Cursor.lockState != CursorLockMode.Locked)
        {
            LockCursor();
        }
    }

    private static void LockCursor()
    {
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;
    }

    private static void UnlockCursor()
    {
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    private void OnDisable()
    {
        UnlockCursor();
    }
}