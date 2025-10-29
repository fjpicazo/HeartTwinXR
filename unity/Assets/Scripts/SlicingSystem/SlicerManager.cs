using UnityEngine;
using System.Collections;
using EzySlice;
using UnityEngine.InputSystem;
using Debug = UnityEngine.Debug;
using UnityMeshSimplifier;
using System.Collections.Generic;
using System.Threading.Tasks;

public class SlicerManager : MonoBehaviour
{
    [Header("Slicing Settings")]
    public GameObject CTComponentsPrefab;
    public GameObject ParentObject;

    [Header("Cap Settings")]
    public Material capMaterial; // ← optional: assign to control cap look (kept as last submesh)

    [Header("Input Settings")]
    public InputActionReference PCSliceObjAction;
    public InputActionReference XRSliceObjAction;
    public GameObject rightController;

    [Header("Marker Settings")]
    public GameObject markerPrefab;
    public float markerSize = 0.05f;
    public Color markerColor = Color.red;

    [Header("History Manager")]
    public SlicerHistory slicerHistory;

    [Header("Managers")]
    public CTObjectManager ctObjectManager;
    public OpacityUIManager opacityUIManager;

    private GameObject markerInstance;
    private Vector3? firstClickPos = null;
    private GameObject firstClickedObject = null;

    private class slicedObjectInfo
    {
        public GameObject originalObject;
        public GameObject upperHull;
        public GameObject lowerHull;
    }

    void OnEnable()
    {
        PCSliceObjAction.action.Enable();
        XRSliceObjAction.action.Enable();
        ToastNotificationController.Instance?.ShowToast("Slice mode active. Drag gizmo to move plane.", 3f);
    }

    void OnDisable()
    {
        PCSliceObjAction.action.Disable();
        XRSliceObjAction.action.Disable();
    }

    void Update()
    {
        // PC input
        if (PCSliceObjAction.action.WasPressedThisFrame())
        {
            Vector2 screenPos = (Mouse.current != null && Mouse.current.position.IsActuated())
                ? Mouse.current.position.ReadValue()
                : new Vector2(Screen.width / 2f, Screen.height / 2f);

            Ray ray = Camera.main.ScreenPointToRay(screenPos);
            CheckSlice(ray);
        }

        // XR input
        if (XRSliceObjAction.action.WasPressedThisFrame() && rightController != null)
        {
            Ray ray = new Ray(rightController.transform.position, rightController.transform.forward);
            CheckSlice(ray);
        }
    }

    private void CheckSlice(Ray ray, float distance = 100f)
    {
        if (Physics.Raycast(ray, out RaycastHit hit, distance))
        {
            if (hit.collider.CompareTag("Sliceable") && CanSlice(hit.collider.gameObject))
            {
                HandleSliceClick(hit.point, hit.collider.gameObject);
                return;
            }
        }
    }

    private bool CanSlice(GameObject target)
    {
        var heartbeat = target.GetComponentInParent<HeartBeatPart>();
        if (heartbeat == null) return true;

        if (HeartBeatController.Instance != null && HeartBeatController.Instance.animationsEnabled)
        {
            Debug.LogWarning($"⛔ Slice blocked — '{heartbeat.gameObject.name}' is currently animated.");
            return false;
        }
        return true;
    }

    void HandleSliceClick(Vector3 hitPoint, GameObject hitObject)
    {
        MeshFilter mf = hitObject.GetComponentInChildren<MeshFilter>();
        if (mf == null)
        {
            Debug.LogWarning($"{hitObject.name} has no MeshFilter, cannot slice.");
            return;
        }

        if (firstClickPos == null)
        {
            if (markerInstance == null)
                PlaceMarker(hitPoint);
            firstClickPos = hitPoint;
            firstClickedObject = hitObject;
        }
        else
        {
            if (markerInstance != null)
            {
                Destroy(markerInstance);
                markerInstance = null;
            }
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

    // Keep caps: do NOT call RemoveCaps; pass capMaterial into SliceInstantiate
    void SliceObject(GameObject target, EzySlice.Plane worldPlane, Vector3 worldPoint)
    {
        if (target == null) return;

        MeshFilter mf = target.GetComponentInChildren<MeshFilter>();
        if (mf == null) return;

        GameObject mfObj = mf.gameObject;
        var srcRenderer = mfObj.GetComponent<MeshRenderer>();

        // Use capMaterial so the last submesh = cap uses your chosen material (or default if null)
        GameObject[] pieces = mfObj.SliceInstantiate(worldPoint, worldPlane.normal, capMaterial);
        if (pieces == null || pieces.Length == 0) return;

        GameObject tempUpper = null, tempLower = null;
        foreach (var p in pieces)
        {
            CopyTransform(mf.transform, p.transform);

            if (p.name.Contains("Upper_Hull")) tempUpper = p;
            else if (p.name.Contains("Lower_Hull")) tempLower = p;
            else
            {
                if (Vector3.Dot(p.transform.position - worldPoint, worldPlane.normal) >= 0) tempUpper = p;
                else tempLower = p;
            }
        }

        GameObject wrappedTop = null;
        GameObject wrappedBottom = null;

        if (tempUpper != null)
        {
            var upMF = tempUpper.GetComponentInChildren<MeshFilter>();
            var upMR = tempUpper.GetComponentInChildren<MeshRenderer>();
            if (upMF != null && upMR != null)
            {
                // KEEP caps: do not strip last submesh
                Mesh upMesh = upMF.sharedMesh;
                Material[] upMats = upMR.sharedMaterials; // includes cap as last entry

                string childName = target.name + "_Top";
                Destroy(tempUpper);

                // Spawn child with a placeholder material, then immediately restore full array
                Material firstMat = (upMats != null && upMats.Length > 0) ? upMats[0] : (srcRenderer != null ? srcRenderer.sharedMaterial : null);
                wrappedTop = ctObjectManager.SpawnCTObjectChild(childName, upMesh, target, firstMat);

                if (wrappedTop != null)
                {
                    if (ParentObject != null) wrappedTop.transform.SetParent(ParentObject.transform, true);
                    else wrappedTop.transform.SetParent(target.transform.parent, true);

                    try { wrappedTop.tag = target.tag; } catch {}
                    wrappedTop.layer = target.layer;

                    var dstMR = wrappedTop.GetComponentInChildren<MeshRenderer>();
                    if (dstMR != null && upMats != null && upMats.Length > 0)
                        dstMR.sharedMaterials = upMats;

                    StartCoroutine(AssignConvexColliderSafely(wrappedTop, 0.001f));
                }
            }
            else
            {
                Destroy(tempUpper);
            }
        }

        if (tempLower != null)
        {
            var loMF = tempLower.GetComponentInChildren<MeshFilter>();
            var loMR = tempLower.GetComponentInChildren<MeshRenderer>();
            if (loMF != null && loMR != null)
            {
                Mesh loMesh = loMF.sharedMesh;
                Material[] loMats = loMR.sharedMaterials; // includes cap as last entry

                string childName = target.name + "_Bottom";
                Destroy(tempLower);

                Material firstMat = (loMats != null && loMats.Length > 0) ? loMats[0] : (srcRenderer != null ? srcRenderer.sharedMaterial : null);
                wrappedBottom = ctObjectManager.SpawnCTObjectChild(childName, loMesh, target, firstMat);

                if (wrappedBottom != null)
                {
                    if (ParentObject != null) wrappedBottom.transform.SetParent(ParentObject.transform, true);
                    else wrappedBottom.transform.SetParent(target.transform.parent, true);

                    try { wrappedBottom.tag = target.tag; } catch {}
                    wrappedBottom.layer = target.layer;

                    var dstMR = wrappedBottom.GetComponentInChildren<MeshRenderer>();
                    if (dstMR != null && loMats != null && loMats.Length > 0)
                        dstMR.sharedMaterials = loMats;

                    StartCoroutine(AssignConvexColliderSafely(wrappedBottom, 0.001f));
                }
            }
            else
            {
                Destroy(tempLower);
            }
        }

        // history + UI
        slicerHistory.AddRecord(target, wrappedTop, wrappedBottom);

        var row = target.GetComponent<CTRowHolder>();
        if (row != null && row.isOriginalObject == false)
        {
            opacityUIManager.DeleteSubRow(target.transform, row.uiSubMenu.transform);
        }

        // hide original
        target.SetActive(false);
    }

    void CopyTransform(Transform source, Transform target)
    {
        target.position = source.position;
        target.rotation = source.rotation;
        target.localScale = source.lossyScale;
    }

    // Kept for reference, but unused now that caps are wanted.
    void RemoveCaps(GameObject obj) { /* intentionally unused */ }

    IEnumerator AssignConvexColliderSafely(GameObject wrapper, float quality)
    {
        if (wrapper == null) yield break;

        MeshFilter mf = wrapper.GetComponentInChildren<MeshFilter>();
        if (mf == null || mf.sharedMesh == null) yield break;

        Mesh meshCopy = Instantiate(mf.sharedMesh);
        yield return null;

        Mesh simplifiedMesh = meshCopy;

        MeshSimplifier simplifier = null;
        try
        {
            simplifier = new MeshSimplifier();
            simplifier.Initialize(meshCopy);
        }
        catch (System.Exception e)
        {
            Debug.LogWarning($"MeshSimplifier initialization failed: {e.Message}");
        }

        yield return null;

        Task<MeshSimplifier> simplifyTask = null;
        if (simplifier != null)
        {
            try { simplifyTask = MeshSimplificationHelper.SimplifyMeshAsync(simplifier, quality); }
            catch (System.Exception e) { Debug.LogWarning($"Failed to start mesh simplification task: {e.Message}"); }
        }

        if (simplifyTask != null)
        {
            while (!simplifyTask.IsCompleted) yield return null;
        }

        try
        {
            if (simplifyTask != null && simplifyTask.IsCompletedSuccessfully)
            {
                MeshSimplifier simplifiedResult = simplifyTask.Result;
                if (simplifiedResult != null)
                {
                    simplifiedMesh = simplifiedResult.ToMesh();
                    simplifiedMesh.RecalculateBounds();
                    simplifiedMesh.RecalculateNormals();
                }
                else
                {
                    Debug.LogWarning("Mesh simplification task failed, using original mesh.");
                }
            }
            else
            {
                Debug.LogWarning("Mesh simplification task did not complete successfully. Using original mesh.");
            }
        }
        catch (System.Exception e)
        {
            Debug.LogWarning($"Mesh simplification failed during result retrieval: {e.Message}");
        }

        MeshCollider mc = wrapper.GetComponent<MeshCollider>();
        if (mc == null) mc = wrapper.AddComponent<MeshCollider>();

        mc.sharedMesh = null;
        mc.convex = true;
        mc.sharedMesh = simplifiedMesh;

        yield return null;

        MaintainGrabOffset grab = wrapper.GetComponent<MaintainGrabOffset>();
        if (grab == null) grab = wrapper.AddComponent<MaintainGrabOffset>();
        grab.RecomputeAttachFromCollider();
    }

    void PlaceMarker(Vector3 position)
    {
        if (markerPrefab != null)
        {
            markerInstance = Instantiate(markerPrefab, position, Quaternion.identity);
        }
        else
        {
            markerInstance = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            markerInstance.transform.position = position;
            markerInstance.transform.localScale = Vector3.one * markerSize;

            Renderer r = markerInstance.GetComponent<Renderer>();
            if (r != null)
            {
                r.material = new Material(Shader.Find("Standard"));
                r.material.color = markerColor;
            }

            Destroy(markerInstance.GetComponent<Collider>());
        }
        markerInstance.name = "SliceMarker";
    }
}
