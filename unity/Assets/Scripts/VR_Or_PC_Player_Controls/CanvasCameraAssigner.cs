using UnityEngine;

[RequireComponent(typeof(Canvas))]
public class CanvasCameraAssigner : MonoBehaviour
{
    private Canvas canvas;
    private Camera lastAssignedCamera;

    private void Awake()
    {
        canvas = GetComponent<Canvas>();
        UpdateCamera();
    }

    private void Update()
    {
        if (CameraProxy.Instance != null)
        {
            Camera currentCamera = CameraProxy.Instance.assignedCamera;
            if (currentCamera != lastAssignedCamera)
            {
                UpdateCamera();
            }
        }
    }

    private void UpdateCamera()
    {
        if (canvas != null && CameraProxy.Instance != null)
        {
            lastAssignedCamera = CameraProxy.Instance.assignedCamera;
            canvas.worldCamera = lastAssignedCamera;
        }
    }
}