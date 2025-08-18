using UnityEngine;

public class ResetManager : MonoBehaviour
{
    public GameObject targetFolder;
    public OpacityUIManager opacityManager;
    public ZoomManager ZoomManager;


    public void ResetAll()
    {
        foreach (Transform obj in targetFolder.transform)
        {
            obj.localPosition = Vector3.zero;
            obj.localRotation = Quaternion.identity;
            obj.localScale = Vector3.one;
        }

        // Reset opacity via manager
        if (opacityManager != null)
            opacityManager.ResetAll();

        if (ZoomManager != null)
            ZoomManager.ResetScale();
    }
}