using UnityEngine;
using System.Collections.Generic;
using EzySlice;
using UnityEngine.InputSystem;

public class SlicerManager : MonoBehaviour
{
    public Material crossSectionMaterial;
    public GameObject CTComponentsPrefab;
    public GameObject ParentObject;

    [Header("Marker Settings")]
    public GameObject markerPrefab;    // Assign a red sphere/cube prefab in inspector
    public float markerSize = 0.05f;   // Default size if no prefab
    public Color markerColor = Color.red;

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
        // Place a marker at clicked point
        PlaceMarker(hitPoint);

        // Find the mesh root (in case we clicked a parent with only colliders)
        MeshFilter mf = hitObject.GetComponentInChildren<MeshFilter>();
        if (mf == null)
        {
            Debug.LogWarning($"{hitObject.name} has no MeshFilter, cannot slice.");
            return;
        }

        if (firstClickPos == null)
        {
            firstClickPos = hitPoint;
            firstClickedObject = hitObject; // Store the original object to slice
            Debug.Log($"First slice point set on {firstClickedObject.name} at {hitPoint}");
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

    void PlaceMarker(Vector3 position)
    {
        GameObject marker;

        if (markerPrefab != null)
        {
            marker = Instantiate(markerPrefab, position, Quaternion.identity);
        }
        else
        {
            marker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            marker.transform.position = position;
            marker.transform.localScale = Vector3.one * markerSize;

            // Make it red
            Renderer r = marker.GetComponent<Renderer>();
            if (r != null)
            {
                r.material = new Material(Shader.Find("Standard"));
                r.material.color = markerColor;
            }

            // Remove collider so it doesn’t interfere
            Destroy(marker.GetComponent<Collider>());
        }

        marker.name = "SliceMarker";
    }

    void PerformSlice(Vector3 pointA, Vector3 pointB, GameObject target)
    {
        // Midpoint between clicks
        Vector3 planePoint = (pointA + pointB) / 2f;

        // Vector between clicks
        Vector3 cutLine = (pointB - pointA).normalized;

        // Determine if the line is more horizontal or vertical in world space
        Vector3 horizontal = Vector3.right; // world X
        Vector3 vertical = Vector3.up;      // world Y

        float horizontalDot = Mathf.Abs(Vector3.Dot(cutLine, horizontal));
        float verticalDot = Mathf.Abs(Vector3.Dot(cutLine, vertical));

        Vector3 planeNormal;

        if (verticalDot > horizontalDot)
        {
            // Line is mostly vertical → slice along world X axis
            planeNormal = Vector3.right;
        }
        else
        {
            // Line is mostly horizontal → slice along world Y axis
            planeNormal = Vector3.up;
        }

        // Build slice plane
        EzySlice.Plane plane = new EzySlice.Plane(planeNormal, planePoint);

        SliceObject(target, plane);
    }

    void SliceObject(GameObject target, EzySlice.Plane plane)
    {
        if (target == null) return;

        GameObject mf = target.GetComponentInChildren<MeshFilter>().gameObject;
        if (mf == null)
        {
            Debug.LogWarning($"{target.name} has no valid MeshFilter, cannot slice.");
            return;
        }

        SlicedHull hull = mf.gameObject.Slice(plane);
        if (hull == null)
        {
            Debug.Log($"Slice failed on {target.name} (plane didn’t hit mesh)");
            return;
        }

        // Create hulls
        GameObject top = hull.CreateUpperHull(mf, crossSectionMaterial);
        GameObject bottom = hull.CreateLowerHull(mf, crossSectionMaterial);

        if (top != null)
        {
            CopyTransform(mf.transform, top.transform);
            top.name = target.name + "_Top";
            RemoveCaps(top);   // <-- strip capping
            WrapWithCT(top);
        }

        if (bottom != null)
        {
            CopyTransform(mf.transform, bottom.transform);
            bottom.name = target.name + "_Bottom";
            RemoveCaps(bottom);   // <-- strip capping
            WrapWithCT(bottom);
        }

        Destroy(target);
    }

    void WrapWithCT(GameObject piece)
    {
        if (piece == null || CTComponentsPrefab == null) return;

        // Instantiate wrapper at piece's world transform
        GameObject wrapper = Instantiate(
            CTComponentsPrefab,
            piece.transform.position,
            piece.transform.rotation,
            ParentObject.transform
        );

        wrapper.transform.localScale = piece.transform.lossyScale; // preserve scale
        wrapper.name = piece.name;

        // Reparent while preserving world transform
        piece.transform.SetParent(wrapper.transform, true);

        Rigidbody rb = wrapper.GetComponent<Rigidbody>();
        if (rb != null)
        {
            rb.mass = piece.GetComponent<Rigidbody>() != null
                ? piece.GetComponent<Rigidbody>().mass
                : 1f;
        }
    }

    // Utility to copy world transform (position, rotation, scale)
    void CopyTransform(Transform source, Transform target)
    {
        target.position = source.position;
        target.rotation = source.rotation;
        target.localScale = source.lossyScale;
    }
    
    //removes the caps of the new mesh so that if there is a hollow space between the cut it is kept hollow
    void RemoveCaps(GameObject obj)
    {
        MeshFilter mf = obj.GetComponent<MeshFilter>();
        if (mf != null)
        {
            Mesh mesh = mf.mesh;

            // EzySlice usually stores the original mesh as submesh 0,
            // and the generated caps as additional submeshes.
            if (mesh.subMeshCount > 1)
            {
                // Keep only submesh 0 (original triangles), discard caps
                mesh.subMeshCount = 1;
            }
        }
    }
}