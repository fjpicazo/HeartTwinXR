using UnityEngine;

public class CameraProxy : MonoBehaviour
{
    public static CameraProxy Instance { get; private set; }

    [Tooltip("The camera currently in use (PC or VR).")]
    public Camera assignedCamera;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Debug.LogWarning("⚠️ Multiple CameraProxy instances found. Destroying duplicate.");
            Destroy(gameObject);
            return;
        }

        Instance = this;
        DontDestroyOnLoad(gameObject); // optional: keep across scenes
    }

    public Camera GetCamera() => assignedCamera;
}