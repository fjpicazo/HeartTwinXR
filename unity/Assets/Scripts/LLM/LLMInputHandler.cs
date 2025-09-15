 using UnityEngine;
using UnityEngine.InputSystem;

public class LLMInputHandler : MonoBehaviour
{
    private PlayerInputActions inputActions;

    void Awake()
    {
        inputActions = new PlayerInputActions();
    }

    void OnEnable()
    {
        inputActions.Enable();
        inputActions.XR.OpenLLM.performed += ctx => TryOpenLLM();
    }

    void OnDisable()
    {
        inputActions.XR.OpenLLM.performed -= ctx => TryOpenLLM();
        inputActions.Disable();
    }

    void TryOpenLLM()
    {
        Ray ray;

        // If you're using XR, use center of headset view or ray interactor origin
        if (Camera.main != null)
        {
            ray = new Ray(Camera.main.transform.position, Camera.main.transform.forward);
        }
        else
        {
            Debug.LogWarning("No main camera found for raycast.");
            return;
        }

        if (Physics.Raycast(ray, out RaycastHit hit, 100f))
        {
            var clickable = hit.collider.GetComponent<LLMClickable>();
            if (clickable != null)
            {
                clickable.OnClicked();
            }
            else
            {
                Debug.Log("Hit something, but it's not clickable.");
            }
        }
        else
        {
            Debug.Log("Nothing was hit.");
        }
    }
}