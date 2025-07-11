using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;

[RequireComponent(typeof(UnityEngine.XR.Interaction.Toolkit.Interactables.XRGrabInteractable))]
public class MaintainGrabOffset : MonoBehaviour
{
    private UnityEngine.XR.Interaction.Toolkit.Interactables.XRGrabInteractable grabInteractable;
    private Transform attachTransform;

    void Awake()
    {
        grabInteractable = GetComponent<UnityEngine.XR.Interaction.Toolkit.Interactables.XRGrabInteractable>();

        if (!grabInteractable.attachTransform)
        {
            GameObject attachPoint = new GameObject("Attach Point");
            attachPoint.transform.SetParent(transform, false);
            grabInteractable.attachTransform = attachPoint.transform;
        }

        attachTransform = grabInteractable.attachTransform;
        grabInteractable.selectEntered.AddListener(OnGrab);
    }

    void OnDestroy()
    {
        grabInteractable.selectEntered.RemoveListener(OnGrab);
    }

    private void OnGrab(SelectEnterEventArgs args)
    {
        // Use the pose of the interactor's attach transform
        Transform interactorAttach = args.interactorObject.GetAttachTransform(grabInteractable);

        // Match the attach point to where the controller touched the object
        attachTransform.position = interactorAttach.position;
        attachTransform.rotation = interactorAttach.rotation;
    }
}