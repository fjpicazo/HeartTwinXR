using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.EventSystems;

[RequireComponent(typeof(CharacterController))]
public class NewInputPlayerController : MonoBehaviour
{
    [Header("Camera Settings")]
    public Transform playerCamera;
    public float lookSensitivity = 2.5f;
    public float lookClamp = 90f;
    public float controllerLookSensitivity = 150f; // for gamepad sticks

    [Header("Movement Settings")]
    public float walkSpeed = 6f;
    public float jumpHeight = 3f;
    public float gravity = -9.81f;
    public Transform groundCheck;
    public float groundRadius = 0.3f;
    public LayerMask groundLayer;

    private CharacterController controller;
    private PlayerInputActions inputActions;
    private Vector2 moveInput;
    private Vector2 lookInput;
    private float cameraPitch;
    private Vector3 velocity;
    private bool isGrounded;

    void Awake()
    {
        controller = GetComponent<CharacterController>();
        inputActions = new PlayerInputActions();

        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;
    }

    void OnEnable()
    {
        inputActions.Player.Enable();

        // Movement
        inputActions.Player.Move.performed += ctx => moveInput = ctx.ReadValue<Vector2>();
        inputActions.Player.Move.canceled += _ => moveInput = Vector2.zero;

        // Look
        inputActions.Player.Look.performed += ctx => lookInput = ctx.ReadValue<Vector2>();
        inputActions.Player.Look.canceled += _ => lookInput = Vector2.zero;

        // Jump
        inputActions.Player.Jump.performed += _ => TryJump();
    }

    void OnDisable()
    {
        inputActions.Player.Disable();
    }

    void Update()
    {
        HandleLook();
        HandleMovement();

        // Unlock cursor with Escape
        if (Keyboard.current.escapeKey.wasPressedThisFrame)
        {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        // Left click raycast
        if (Mouse.current.leftButton.wasPressedThisFrame)
        {
            // 🚫 Prevent raycast if clicking on UI
            if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
                return;

            Ray ray;

            if (Cursor.lockState == CursorLockMode.Locked)
            {
                Vector2 screenCenter = new Vector2(Screen.width / 2f, Screen.height / 2f);
                ray = Camera.main.ScreenPointToRay(screenCenter);
            }
            else
            {
                ray = Camera.main.ScreenPointToRay(Mouse.current.position.ReadValue());
            }

            if (Physics.Raycast(ray, out RaycastHit hit))
            {
                GameObject clickedObject = hit.collider.gameObject;
                Debug.Log($"🖱️ Clicked on: {clickedObject.name}");
                clickedObject.GetComponent<LLMClickable>()?.OnClicked();
            }
        }
    }

    private void HandleLook()
    {
        // Distinguish between mouse and controller look
        Vector2 mouseDelta = lookInput * lookSensitivity; // raw mouse delta
        Vector2 stickDelta = lookInput * controllerLookSensitivity * Time.deltaTime; // controller stick needs deltaTime

        Vector2 look = Mouse.current != null && Mouse.current.delta.IsActuated()
            ? mouseDelta
            : stickDelta;

        // Clamp rare spikes (safety)
        look = Vector2.ClampMagnitude(look, 50f);

        // Apply pitch (camera up/down)
        cameraPitch -= look.y;
        cameraPitch = Mathf.Clamp(cameraPitch, -lookClamp, lookClamp);
        playerCamera.localEulerAngles = Vector3.right * cameraPitch;

        // Apply yaw (player left/right)
        transform.Rotate(Vector3.up * look.x);
    }

    private void HandleMovement()
    {
        isGrounded = Physics.CheckSphere(groundCheck.position, groundRadius, groundLayer);
        if (isGrounded && velocity.y < 0f)
            velocity.y = -2f;

        Vector3 move = transform.right * moveInput.x + transform.forward * moveInput.y;
        controller.Move(move * walkSpeed * Time.deltaTime);

        velocity.y += gravity * Time.deltaTime;
        controller.Move(velocity * Time.deltaTime);
    }

    private void TryJump()
    {
        if (isGrounded)
            velocity.y = Mathf.Sqrt(jumpHeight * -2f * gravity);
    }
}