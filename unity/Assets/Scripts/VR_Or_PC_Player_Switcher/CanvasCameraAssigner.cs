using UnityEngine;

public class CanvasCameraAssigner : MonoBehaviour
{
    public CameraProxy cameraProxy;

    void Awake()
    {
        var canvas = GetComponent<Canvas>();
        if (canvas != null && cameraProxy != null)
        {
            canvas.worldCamera = cameraProxy.assignedCamera;
        }
    }
}