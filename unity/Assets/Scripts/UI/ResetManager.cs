using UnityEngine;

public class ResetManager : MonoBehaviour
{
    public GameObject targetFolder;
    public OpacityUIManager opacityManager;
    public ZoomManager ZoomManager;


    public void ResetAll()
    {
        // Resets transforms of all ct objects in the target folder
        foreach (Transform obj in targetFolder.transform) // Iterate through all ct folder parents
        {
            foreach (Transform child in obj) // Iterate through all ct objects in the folder
            {
                child.localPosition = Vector3.zero;
                child.localRotation = Quaternion.identity;
            }
            
        }

        // Reset opacity via manager
        if (opacityManager != null)
            opacityManager.ResetAll();

        if (ZoomManager != null)
            ZoomManager.ResetScale();
    }
}