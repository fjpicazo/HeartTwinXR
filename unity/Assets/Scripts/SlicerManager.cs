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
        if (Mouse.current != null && Mouse.current.rightButton.wasPressedThisFrame)
        {
            Ray ray = Camera.main.ScreenPointToRay(Mouse.current.position.ReadValue());

            RaycastHit[] hits = Physics.RaycastAll(ray);
            List<RaycastHit> validHits = new List<RaycastHit>();

            foreach (var h in hits)
            {
                if (h.collider.gameObject.CompareTag("Slicable"))
                    validHits.Add(h);
            }

            if (validHits.Count > 0)
            {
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
        PlaceMarker(hitPoint);

        MeshFilter mf = hitObject.GetComponentInChildren<MeshFilter>();
        if (mf == null)
        {
            Debug.LogWarning($"{hitObject.name} has no MeshFilter, cannot slice.");
            return;
        }

        if (firstClickPos == null)
        {
            firstClickPos = hitPoint;
            firstClickedObject = hitObject;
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

            Renderer r = marker.GetComponent<Renderer>();
            if (r != null)
            {
                r.material = new Material(Shader.Find("Standard"));
                r.material.color = markerColor;
            }

            Destroy(marker.GetComponent<Collider>());
        }

        marker.name = "SliceMarker";
    }

        void PerformSlice(Vector3 pointA, Vector3 pointB, GameObject target)
    {
        Debug.Log($"--- PerformSlice called ---");
        Debug.Log($"PointA: {pointA}, PointB: {pointB}");

        // Direction between A and B
        Vector3 cutLine = (pointB - pointA).normalized;

        // Camera forward vector
        Camera cam = CameraProxy.Instance.GetCamera();
        Vector3 screenForward = cam.transform.forward;

        // ✅ Build plane normal so it includes both A and B:
        // cross(cutLine, screenForward) gives a vector perpendicular to both,
        // which ensures the plane contains line AB and is oriented to the camera.
        Vector3 planeNormal = Vector3.Cross(cutLine, screenForward).normalized;

        // Use A as the anchor point
        Vector3 planePoint = pointA;

        // Construct the plane explicitly
        EzySlice.Plane plane = new EzySlice.Plane();
        plane.Compute(planePoint, planeNormal);

        // Debug
        Debug.DrawLine(pointA, pointB, Color.green, 5f);                 // line between clicks
        Debug.DrawRay(planePoint, planeNormal * 2f, Color.red, 5f);      // plane normal
        Debug.DrawRay(planePoint, screenForward * 2f, Color.blue, 5f);   // camera forward

        Debug.Log($"Final Plane created. Normal: {plane.normal}, Point: {planePoint}");
  

        SliceObject(target, plane, planePoint);
    }


    void SliceObject(GameObject target, EzySlice.Plane worldPlane, Vector3 worldPoint)
{
    if (target == null)
    {
        Debug.LogWarning("SliceObject called with null target!");
        return;
    }

    MeshFilter mf = target.GetComponentInChildren<MeshFilter>();
    if (mf == null)
    {
        Debug.LogWarning($"[SliceObject] {target.name} has no valid MeshFilter, cannot slice.");
        return;
    }

    GameObject mfObj = mf.gameObject;
    Transform meshTransform = mfObj.transform;

    // ✅ Convert world plane to local plane
    Vector3 localPoint = meshTransform.InverseTransformPoint(worldPoint);
    Vector3 localNormal = meshTransform.InverseTransformDirection(worldPlane.normal).normalized;

    EzySlice.Plane localPlane = new EzySlice.Plane();
    localPlane.Compute(localPoint, localNormal);

    Debug.Log($"[SliceObject] Target: {target.name}, " +
              $"Local plane point: {localPoint}, " +
              $"Local plane normal: {localNormal}, " +
              $"World plane point: {worldPoint}, " +
              $"World plane normal: {worldPlane.normal}");

    // Attempt slice
    SlicedHull hull = mfObj.Slice(localPlane);
    if (hull == null)
    {
        Debug.Log($"[SliceObject] Slice failed on {target.name} (plane may not intersect mesh).");
        return;
    }

    // Build hulls
    GameObject top = hull.CreateUpperHull(mfObj, crossSectionMaterial);
    GameObject bottom = hull.CreateLowerHull(mfObj, crossSectionMaterial);

    if (top != null)
    {
        CopyTransform(mf.transform, top.transform);
        top.name = target.name + "_Top";
        Debug.Log($"[SliceObject] Created TOP hull: {top.name}");
        RemoveCaps(top);
        WrapWithCT(top);
    }

    if (bottom != null)
    {
        CopyTransform(mf.transform, bottom.transform);
        bottom.name = target.name + "_Bottom";
        Debug.Log($"[SliceObject] Created BOTTOM hull: {bottom.name}");
        RemoveCaps(bottom);
        WrapWithCT(bottom);
    }

    Debug.Log($"[SliceObject] Destroying original object: {target.name}");
    Destroy(target);
}


    void WrapWithCT(GameObject piece)
    {
        if (piece == null || CTComponentsPrefab == null) return;

        GameObject wrapper = Instantiate(
            CTComponentsPrefab,
            piece.transform.position,
            piece.transform.rotation,
            ParentObject.transform
        );

        wrapper.transform.localScale = piece.transform.lossyScale;
        wrapper.name = piece.name;
        wrapper.tag = "Slicable";
        piece.transform.SetParent(wrapper.transform, true);

        Rigidbody rb = wrapper.GetComponent<Rigidbody>();
        if (rb != null)
        {
            rb.mass = piece.GetComponent<Rigidbody>() != null
                ? piece.GetComponent<Rigidbody>().mass
                : 1f;
        }
    }

    void CopyTransform(Transform source, Transform target)
    {
        target.position = source.position;
        target.rotation = source.rotation;
        target.localScale = source.lossyScale;
    }

    void RemoveCaps(GameObject obj)
    {
        MeshFilter mf = obj.GetComponent<MeshFilter>();
        if (mf != null)
        {
            Mesh mesh = mf.mesh;
            if (mesh.subMeshCount > 1)
            {
                mesh.subMeshCount = 1;
            }
        }
    }
}
