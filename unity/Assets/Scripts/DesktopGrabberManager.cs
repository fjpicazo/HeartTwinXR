using UnityEngine;
using UnityEngine.InputSystem;

public class DesktopGrabber : MonoBehaviour
{
    [Header("Input Actions")]
    public InputActionReference grabAction; // assign in inspector

    [Header("Grab Settings")]
    public float grabRange = 5f;
    public float holdDistance = 2f;
    public float followSpeed = 20f; // higher = snappier

    private Camera cam;
    private GameObject grabbedObject;
    private Vector3 grabOffset; // local offset from hit point
    private int defaultLayerMask;

    [Header("Debugging")]
    public bool enableLogs = true;

    private void Log(string msg)
    {
        if (enableLogs) Debug.Log(msg);
    }

    private void Start()
    {
        defaultLayerMask = LayerMask.GetMask("Default");
        RefreshCamera();
    }

    private void Update()
    {
        RefreshCamera(); // in case CameraProxy changes

        if (grabbedObject != null)
        {
            MoveObject();
        }
    }

    private void OnEnable()
    {
        if (grabAction != null && grabAction.action != null)
        {
            grabAction.action.performed += OnGrabPressed;
            grabAction.action.canceled += OnGrabReleased;
            grabAction.action.Enable();
            Log("✅ Grab action enabled");
        }
        else
        {
            Debug.LogError("❌ Grab action not assigned!");
        }
    }

    private void OnDisable()
    {
        if (grabAction != null && grabAction.action != null)
        {
            grabAction.action.performed -= OnGrabPressed;
            grabAction.action.canceled -= OnGrabReleased;
            grabAction.action.Disable();
            Log("⏸ Grab action disabled");
        }
    }

    private void OnGrabPressed(InputAction.CallbackContext ctx)
    {
        if (grabbedObject == null)
        {
            TryGrab();
        }
    }

    private void OnGrabReleased(InputAction.CallbackContext ctx)
    {
        if (grabbedObject != null)
        {
            Release();
        }
    }

    private void TryGrab()
    {
        if (cam == null) return;

        Vector2 mousePos = Mouse.current.position.ReadValue();
        Ray ray = cam.ScreenPointToRay(mousePos);
        Debug.DrawRay(ray.origin, ray.direction * grabRange, Color.green, 1f);
        Log($"📡 Ray from mouse: {mousePos}");

        if (Physics.Raycast(ray, out RaycastHit hit, grabRange, defaultLayerMask))
        {
            grabbedObject = hit.rigidbody != null ? hit.rigidbody.gameObject : hit.collider.gameObject;

            // calculate offset from object pivot to hit point
            grabOffset = grabbedObject.transform.position - hit.point;

            Log($"✅ Grabbed {grabbedObject.name} at {hit.point}, offset {grabOffset}");
        }
        else
        {
            Log("❌ No object hit on Default layer at " + mousePos);
        }
    }

    private void Release()
    {
        Log("🔓 Released object: " + grabbedObject.name);
        grabbedObject = null;
    }

    private void MoveObject()
    {
        // target grab position in front of camera
        Vector3 targetGrabPoint = cam.transform.position + cam.transform.forward * holdDistance;

        // keep object relative to the grab offset
        Vector3 targetPos = targetGrabPoint + grabOffset;

        // smooth movement
        grabbedObject.transform.position = Vector3.Lerp(
            grabbedObject.transform.position,
            targetPos,
            Time.deltaTime * followSpeed
        );
    }

    private void RefreshCamera()
    {
        if (CameraProxy.Instance != null)
        {
            Camera proxyCam = CameraProxy.Instance.GetCamera();
            if (proxyCam != null && proxyCam != cam)
            {
                cam = proxyCam;
                Log("📷 Camera updated from CameraProxy");
            }
        }

        if (cam == null && Camera.main != null)
        {
            cam = Camera.main;
            Log("📷 Camera fallback to main camera");
        }
    }
}
