using UnityEngine;
using System.Collections;
using EzySlice;
using UnityEngine.InputSystem;
using Debug = UnityEngine.Debug;
using UnityMeshSimplifier;
using System.Collections.Generic;
public class SlicerManager : MonoBehaviour
{
    [Header("Slicing Settings")]
    public GameObject CTComponentsPrefab;
    public GameObject ParentObject;
    public Material crossSectionMaterial;

    [Header("Marker Settings")]
    public GameObject markerPrefab;    
    public float markerSize = 0.05f;   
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
        }
        else
        {
            Vector3 secondClickPos = hitPoint;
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
        Vector3 cutLine = (pointB - pointA).normalized;
        Camera cam = CameraProxy.Instance.GetCamera();
        Vector3 screenForward = cam.transform.forward;

        Vector3 planeNormal = Vector3.Cross(cutLine, screenForward).normalized;
        Vector3 planePoint = pointA;

        EzySlice.Plane plane = new EzySlice.Plane();
        plane.Compute(planePoint, planeNormal);

        SliceObject(target, plane, planePoint);
    }

    void SliceObject(GameObject target, EzySlice.Plane worldPlane, Vector3 worldPoint)
    {
        if (target == null) return;

        MeshFilter mf = target.GetComponentInChildren<MeshFilter>();
        if (mf == null) return;

        GameObject mfObj = mf.gameObject;

        Vector3 localPoint = mfObj.transform.InverseTransformPoint(worldPoint);
        Vector3 localNormal = mfObj.transform.InverseTransformDirection(worldPlane.normal).normalized;

        EzySlice.Plane localPlane = new EzySlice.Plane();
        localPlane.Compute(localPoint, localNormal);

        SlicedHull hull = mfObj.Slice(localPlane);
        if (hull == null) return;

        GameObject top = hull.CreateUpperHull(mfObj, crossSectionMaterial);
        GameObject bottom = hull.CreateLowerHull(mfObj, crossSectionMaterial);

        if (top != null)
        {
            CopyTransform(mf.transform, top.transform);
            top.name = target.name + "_Top";
            RemoveCaps(top);
            GameObject wrappedTop = WrapWithCT(top);
            StartCoroutine(AssignConvexColliderSafely(wrappedTop, 0.001f));
        }

        if (bottom != null)
        {
            CopyTransform(mf.transform, bottom.transform);
            bottom.name = target.name + "_Bottom";
            RemoveCaps(bottom);
            GameObject wrappedBottom = WrapWithCT(bottom);
            StartCoroutine(AssignConvexColliderSafely(wrappedBottom, 0.001f));
        }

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

        wrapper.transform.localScale = Vector3.one;
        wrapper.name = piece.name;
        wrapper.tag = "Slicable";

        piece.transform.SetParent(wrapper.transform, true);

        Rigidbody rb = wrapper.GetComponent<Rigidbody>();
        if (rb == null)
            rb = wrapper.AddComponent<Rigidbody>();
        rb.mass = 1f;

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
        if (mf != null && mf.mesh.subMeshCount > 1)
            mf.mesh.subMeshCount = 1;
    }

    // Coroutine for decimation + convex collider with safety checks
   IEnumerator AssignConvexColliderSafely(GameObject wrapper, float quality)
{
    if (wrapper == null) yield break;

    MeshFilter mf = wrapper.GetComponentInChildren<MeshFilter>();
    if (mf == null || mf.sharedMesh == null) yield break;

    // Copy mesh
    Mesh meshCopy = Instantiate(mf.sharedMesh);
    yield return null;

    // Remove degenerate triangles
    List<int> cleanTris = new List<int>();
    int[] tris = meshCopy.triangles;
    Vector3[] verts = meshCopy.vertices;

    for (int i = 0; i < tris.Length; i += 3)
    {
        if (i + 2 >= tris.Length) continue;
        int a = tris[i], b = tris[i + 1], c = tris[i + 2];

        // Skip degenerate triangles
        if (a == b || b == c || a == c) continue;
        if (a >= verts.Length || b >= verts.Length || c >= verts.Length) continue;

        cleanTris.Add(a); cleanTris.Add(b); cleanTris.Add(c);

        if (i % 3000 == 0) yield return null; // yield often
    }

    meshCopy.triangles = cleanTris.ToArray();
    meshCopy.RecalculateBounds();
    meshCopy.RecalculateNormals();
    yield return null;

    Mesh simplifiedMesh = meshCopy;

    // Only simplify if the mesh is large enough
    if (meshCopy.vertexCount >= 20 && cleanTris.Count >= 3)
    {
        MeshSimplifier simplifier = null;
        bool simplificationSucceeded = false;

        try
        {
            simplifier = new MeshSimplifier();
            simplifier.Initialize(meshCopy);
        }
        catch (System.Exception e)
        {
            Debug.LogWarning($"MeshSimplifier initialization failed: {e.Message}");
        }

        // Yield outside try-catch
        yield return null;

        if (simplifier != null)
        {
            try
            {
                simplifier.SimplifyMesh(quality);
                simplifiedMesh = simplifier.ToMesh();
                simplifiedMesh.RecalculateBounds();
                simplifiedMesh.RecalculateNormals();
                simplificationSucceeded = true;
            }
            catch (System.Exception e)
            {
                Debug.LogWarning($"Mesh simplification failed, using original mesh: {e.Message}");
            }
        }

        // Yield after simplification
        yield return null;
    }

    // Assign convex MeshCollider
    MeshCollider mc = wrapper.GetComponent<MeshCollider>();
    if (mc == null) mc = wrapper.AddComponent<MeshCollider>();
    mc.sharedMesh = simplifiedMesh;
    mc.convex = true;

    yield return null;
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
}
