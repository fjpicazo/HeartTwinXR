using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;

/// <summary>
/// Simple XRGrabInteractable that preserves the grab offset
/// and aligns the attachTransform to the object's collider.
/// Works for normal, pre-existing meshes.
/// </summary>
[RequireComponent(typeof(Collider))]
public class MaintainGrabOffset : UnityEngine.XR.Interaction.Toolkit.Interactables.XRGrabInteractable
{
    private Vector3 originalAttachLocalPos;
    private Quaternion originalAttachLocalRot;

    protected override void Awake()
    {
        base.Awake();

        // Ensure attachTransform exists
        if (!attachTransform)
        {
            GameObject attachPoint = new GameObject("Attach Point");
            attachPoint.transform.SetParent(transform, false);
            attachTransform = attachPoint.transform;
        }

        // Set attachTransform to the center of the collider
        RecomputeAttachFromCollider();
    }

    /// <summary>
    /// Align attachTransform to the bounds center of the first child collider.
    /// Use this if the collider changes (e.g., after replacement).
    /// </summary>
    public void RecomputeAttachFromCollider()
    {
        Collider col = GetComponentInChildren<Collider>();
        if (col == null)
        {
            Debug.LogWarning($"{name}: No collider found for attach computation!");
            return;
        }

        Vector3 localCenter = transform.InverseTransformPoint(col.bounds.center);
        attachTransform.localPosition = localCenter;
        attachTransform.localRotation = Quaternion.identity;

        originalAttachLocalPos = attachTransform.localPosition;
        originalAttachLocalRot = attachTransform.localRotation;

        Debug.Log($"{name}: Attach point aligned to collider center {localCenter}");
    }

    protected override void OnSelectEntering(SelectEnterEventArgs args)
    {
        Transform interactorAttach = args.interactorObject.GetAttachTransform(this);

        // Convert interactor attach pose to local space
        Vector3 localPos = transform.InverseTransformPoint(interactorAttach.position);
        Quaternion localRot = Quaternion.Inverse(transform.rotation) * interactorAttach.rotation;

        attachTransform.SetParent(transform, false);
        attachTransform.localPosition = localPos;
        attachTransform.localRotation = localRot;

        base.OnSelectEntering(args);
    }

    protected override void OnSelectExited(SelectExitEventArgs args)
    {
        base.OnSelectExited(args);

        // Restore baseline for next grab
        attachTransform.localPosition = originalAttachLocalPos;
        attachTransform.localRotation = originalAttachLocalRot;
    }
}
