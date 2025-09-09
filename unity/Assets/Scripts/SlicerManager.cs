using UnityEngine;
using System.Collections.Generic;
using EzySlice;
using UnityEngine.InputSystem; 

public class SlicerManager : MonoBehaviour
{
    public Material crossSectionMaterial;
    public GameObject CTComponentsPrefab;

    private Vector3? firstClickPos = null;
    private GameObject firstClickedObject = null;

    void Update()
    {
        // Right mouse button with new Input System
        if (Mouse.current != null && Mouse.current.rightButton.wasPressedThisFrame)
        {
            Ray ray = Camera.main.ScreenPointToRay(Mouse.current.position.ReadValue());

            // Use RaycastAll to avoid duplicates
            RaycastHit[] hits = Physics.RaycastAll(ray);

            // Filter only objects with the "Slicable" tag
            List<RaycastHit> validHits = new List<RaycastHit>();
            foreach (var h in hits)
            {
                if (h.collider.gameObject.CompareTag("Slicable"))
                    validHits.Add(h);
            }

            if (validHits.Count > 0)
            {
                // Pick the closest hit
                RaycastHit closestHit = validHits[0];
                float minDist = closestHit.distance;

                foreach (var h in validHits)
                {
                    if (h.distance < minDist)
                    {
                        closestHit = h;
                        minDist = h.distance;
                    }
                }

                HandleSliceClick(closestHit.point, closestHit.collider.gameObject);
            }
        }
    }

    void HandleSliceClick(Vector3 hitPoint, GameObject hitObject)
{
    // Find the mesh root (in case we clicked a parent with only colliders)
    MeshFilter mf = hitObject.GetComponentInChildren<MeshFilter>();
    if (mf == null)
    {
        Debug.LogWarning($"{hitObject.name} has no MeshFilter, cannot slice.");
        return;
    }

    GameObject meshObject = mf.gameObject;

    if (firstClickPos == null)
    {
        firstClickPos = hitPoint;
        firstClickedObject = meshObject;
        Debug.Log($"First slice point set on {meshObject.name} at {hitPoint}");
    }
    else
    {
        Vector3 secondClickPos = hitPoint;
        Debug.Log($"Second slice point set: {secondClickPos}");

        if (firstClickedObject != null)
        {
            PerformSlice(firstClickPos.Value, secondClickPos, firstClickedObject);
        }

        firstClickPos = null;
        firstClickedObject = null;
    }
}


    void PerformSlice(Vector3 pointA, Vector3 pointB, GameObject target)
    {
        // Midpoint between clicks
        Vector3 planePoint = (pointA + pointB) / 2f;

        // Normal = cross product of the cut line and camera forward
        Vector3 cutLine = (pointB - pointA).normalized;
        Vector3 planeNormal = Vector3.Cross(cutLine, Camera.main.transform.forward).normalized;

        // Build slice plane
        EzySlice.Plane plane = new EzySlice.Plane(planeNormal, planePoint);

        // Slice the clicked object
        SliceObject(target, plane);
    }

    void SliceObject(GameObject target, EzySlice.Plane plane)
    {
        if (target == null) return;

        SlicedHull hull = target.Slice(plane);
        if (hull == null)
        {
            Debug.Log($"Slice failed on {target.name} (plane didn’t hit mesh)");
            return;
        }

        GameObject top = hull.CreateUpperHull(target, crossSectionMaterial);
        GameObject bottom = hull.CreateLowerHull(target, crossSectionMaterial);

        WrapWithCT(top);
        WrapWithCT(bottom);

        Destroy(target);
    }

    void WrapWithCT(GameObject piece)
    {
        if (piece == null || CTComponentsPrefab == null) return;

        GameObject wrapper = Instantiate(CTComponentsPrefab, piece.transform.position, piece.transform.rotation);
        piece.transform.SetParent(wrapper.transform, true);
    }
}
