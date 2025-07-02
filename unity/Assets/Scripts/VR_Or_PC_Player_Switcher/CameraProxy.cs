using UnityEngine;

public class CameraProxy : MonoBehaviour
{
    public Camera assignedCamera;

    public Camera GetCamera() => assignedCamera;
}