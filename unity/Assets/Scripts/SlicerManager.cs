using UnityEngine;
using System.Collections;
using System.Collections.Generic;
using EzySlice;
using UnityEngine.InputSystem;
using Debug = UnityEngine.Debug; // Force Debug to always mean Unity's

public class SlicerManager : MonoBehaviour
{
    public GameObject CTComponentsPrefab;
    public GameObject ParentObject;

     public Material crossSectionMaterial;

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

            if (Physics.Raycast(ray, out RaycastHit hit))
            {
                if (hit.collider.CompareTag("Slicable"))
                {
                    HandleSliceClick(hit.point, hit.collider.gameObject);
                }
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

        Vector3 cutLine = (pointB - pointA).normalized;
        Camera cam = CameraProxy.Instance.GetCamera();
        Vector3 screenForward = cam.transform.forward;

        Vector3 planeNormal = Vector3.Cross(cutLine, screenForward).normalized;
        Vector3 planePoint = pointA;

        EzySlice.Plane plane = new EzySlice.Plane();
        plane.Compute(planePoint, planeNormal);

        Debug.DrawLine(pointA, pointB, Color.green, 5f);
        Debug.DrawRay(planePoint, planeNormal * 2f, Color.red, 5f);
        Debug.DrawRay(planePoint, screenForward * 2f, Color.blue, 5f);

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

        Vector3 localPoint = meshTransform.InverseTransformPoint(worldPoint);
        Vector3 localNormal = meshTransform.InverseTransformDirection(worldPlane.normal).normalized;

        EzySlice.Plane localPlane = new EzySlice.Plane();
        localPlane.Compute(localPoint, localNormal);

        Debug.Log($"[SliceObject] Target: {target.name}, Local plane point: {localPoint}, Local plane normal: {localNormal}, World plane point: {worldPoint}, World plane normal: {worldPlane.normal}");

        SlicedHull hull = mfObj.Slice(localPlane);
        if (hull == null)
        {
            Debug.Log($"[SliceObject] Slice failed on {target.name} (plane may not intersect mesh).");
            return;
        }

        GameObject top = hull.CreateUpperHull(mfObj, crossSectionMaterial);
        GameObject bottom = hull.CreateLowerHull(mfObj,crossSectionMaterial);

        if (top != null)
        {
            CopyTransform(mf.transform, top.transform);
            top.name = target.name + "_Top";
            RemoveCaps(top);
            GameObject wrappedTop = WrapWithCT(top);
            StartCoroutine(DecimateMeshForColliderAsync(wrappedTop, 0.001f));
        }

        if (bottom != null)
        {
            CopyTransform(mf.transform, bottom.transform);
            bottom.name = target.name + "_Bottom";
            RemoveCaps(bottom);
            GameObject wrappedBottom = WrapWithCT(bottom);
            StartCoroutine(DecimateMeshForColliderAsync(wrappedBottom, 0.001f));
        }

        Debug.Log($"[SliceObject] Destroying original object: {target.name}");
        Destroy(target);
    }

    GameObject WrapWithCT(GameObject piece)
    {
        if (piece == null || CTComponentsPrefab == null) return null;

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

        return wrapper;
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

   IEnumerator DecimateMeshForColliderAsync(GameObject wrapper, float quality)
    {
        if (wrapper == null)
            yield break;

        MeshFilter mf = wrapper.GetComponentInChildren<MeshFilter>();
        if (mf == null || mf.sharedMesh == null)
            yield break;

        Mesh sourceMesh = mf.sharedMesh;

        // Run simplification on main thread, but yield every frame to avoid blocking
        Mesh simplifiedMesh = null;
        bool done = false;

        // Small coroutine wrapper to avoid freeze
        yield return new WaitForEndOfFrame(); // optional: let scene finish loading

        try
        {
            var simplifier = new UnityMeshSimplifier.MeshSimplifier();
            simplifier.Initialize(sourceMesh);

            // Optionally, you can split SimplifyMesh into chunks manually if you want a "progressive" simplification
            simplifier.SimplifyMesh(quality);
            simplifiedMesh = simplifier.ToMesh();

            simplifiedMesh.RecalculateBounds();
            simplifiedMesh.RecalculateNormals();

            done = true;
        }
        catch (System.Exception e)
        {
            Debug.LogError($"Mesh simplification failed: {e}");
            yield break;
        }

        // Assign simplified mesh to MeshCollider
        MeshCollider mc = wrapper.GetComponent<MeshCollider>() ?? wrapper.AddComponent<MeshCollider>();
        mc.sharedMesh = simplifiedMesh;
        mc.convex = true;

        yield return null;
    }
}
