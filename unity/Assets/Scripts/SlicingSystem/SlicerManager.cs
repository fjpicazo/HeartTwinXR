using UnityEngine;
using System.Collections;
using EzySlice;
using UnityEngine.InputSystem;
using Debug = UnityEngine.Debug;
using UnityMeshSimplifier;
using System.Collections.Generic;
using System.Threading.Tasks;
using Unity.Mathematics;
public class SlicerManager : MonoBehaviour
{
    [Header("Slicing Settings")]
    public GameObject CTComponentsPrefab;
    public GameObject ParentObject;
    
    

    [Header("Input Settings")]
    public InputActionReference PCSliceObjAction; 
    public InputActionReference XRSliceObjAction; 
    public GameObject rightController;


    [Header("Marker Settings")]
    public GameObject markerPrefab;    
    public float markerSize = 0.05f;   
    public Color markerColor = Color.red;

    [Header("History Manager")]
    public SlicerHistory slicerHistory;  // drag your SlicerHistory GameObject in the inspector
    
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
            Vector2 screenPos;

            // Use mouse position if the cursor is visible and on screen
            if (Mouse.current != null && Mouse.current.position.IsActuated())
            {
                screenPos = Mouse.current.position.ReadValue();
            }
            else
            {
                // Fallback to center of screen
                screenPos = new Vector2(Screen.width / 2f, Screen.height / 2f);
            }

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

    // Perform raycast and handle slicing logic
    private void CheckSlice(Ray ray, float distance = 100f)
    {
        if (Physics.Raycast(ray, out RaycastHit hit, distance))
        {   
            // Check if the hit object is sliceable
            if (hit.collider.CompareTag("Sliceable"))
            {   
                // Check if slicing is allowed based on if animations are enabled
                if (CanSlice(hit.collider.gameObject))
                {
                    HandleSliceClick(hit.point, hit.collider.gameObject);
                    return;
                }
            }


        }
    }

    // Call this before executing the slice
    // Returns true if slicing is allowed
    private bool CanSlice(GameObject target)
    {
        var heartbeat = target.GetComponentInParent<HeartBeatPart>();

        // If no heartbeat component, or if animations are disabled, allow slicing
        // If heartbeat exists and animations are enabled, block slicing
        if (heartbeat == null)
            return true;
        else if (heartbeat != null && HeartBeatController.Instance != null && HeartBeatController.Instance.animationsEnabled)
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
            // Only create a marker if there isn’t one already
            if (markerInstance == null)
                PlaceMarker(hitPoint);
            firstClickPos = hitPoint;
            firstClickedObject = hitObject;
        }
        else
        {
            // Destroy previous marker
            if (markerInstance != null)
            {
                Destroy(markerInstance);
                markerInstance = null; // Reset marker instance
            }
            Vector3 secondClickPos = hitPoint;
            if (firstClickedObject != null)
            {
                PerformSlice(firstClickPos.Value, secondClickPos, firstClickedObject);
            }

            //Reset for next slice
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

        // Convert plane to local space
        Vector3 localPoint = mfObj.transform.InverseTransformPoint(worldPoint);
        Vector3 localNormal = mfObj.transform.InverseTransformDirection(worldPlane.normal).normalized;

        EzySlice.Plane localPlane = new EzySlice.Plane();
        localPlane.Compute(localPoint, localNormal);

        // Slice
        SlicedHull hull = mfObj.Slice(localPlane);
        if (hull == null) return;

        GameObject wrappedTop = null;
        GameObject wrappedBottom = null;

        // --- Handle Top Hull ---
GameObject top = hull.CreateUpperHull(mfObj);
if (top != null)
{
    CopyTransform(mf.transform, top.transform);
    top.name = target.name + "_Top";

    RemoveCaps(top); // keep it open

    Mesh topMesh = top.GetComponentInChildren<MeshFilter>().sharedMesh;

    // 🔵 ADD: hole-aware cap on the top half
    {
        // localPlane was computed in mfObj (original) space. topMesh is in 'top' local space,
        // but EzySlice clones keep vertex positions in the same local as the source child MeshFilter
        // so we can reuse the same local plane expressed in that mesh space.
        Vector3 planePointLocal = localPoint;    // already mfObj-local
        Vector3 planeNormalLocal = localNormal;  // already mfObj-local

        // If the MeshFilter inside 'top' is not the same space as mfObj, transform the plane accordingly:
        // (This is usually unnecessary with EzySlice, but keep for safety)
        var topMF = top.GetComponentInChildren<MeshFilter>();
        var from = mfObj.transform; var to = topMF.transform;
        var M = to.worldToLocalMatrix * from.localToWorldMatrix;
        planePointLocal = M.MultiplyPoint3x4(planePointLocal);
        planeNormalLocal = M.MultiplyVector(planeNormalLocal).normalized;

        HoleAwareCapper.AddCapWithHoles(topMesh, planePointLocal, planeNormalLocal, flipNormal:false);
    }

    Destroy(top); // remove temporary hull

    // Spawn wrapped
    wrappedTop = ctObjectManager.SpawnCTObjectChild(
        top.name, 
        topMesh, 
        target, 
        target.GetComponentInChildren<Renderer>().sharedMaterial);

    StartCoroutine(AssignConvexColliderSafely(wrappedTop, 0.001f));
}

// --- Handle Bottom Hull ---
GameObject bottom = hull.CreateLowerHull(mfObj);
if (bottom != null)
{
    CopyTransform(mf.transform, bottom.transform);
    bottom.name = target.name + "_Bottom";

    RemoveCaps(bottom);

    Mesh bottomMesh = bottom.GetComponentInChildren<MeshFilter>().sharedMesh;

    // 🔵 ADD: hole-aware cap on the bottom half (flip normal)
    {
        var bottomMF = bottom.GetComponentInChildren<MeshFilter>();
        Vector3 planePointLocal = localPoint;
        Vector3 planeNormalLocal = localNormal;
        var M = bottomMF.transform.worldToLocalMatrix * mfObj.transform.localToWorldMatrix;
        planePointLocal = M.MultiplyPoint3x4(planePointLocal);
        planeNormalLocal = M.MultiplyVector(planeNormalLocal).normalized;

        HoleAwareCapper.AddCapWithHoles(bottomMesh, planePointLocal, planeNormalLocal, flipNormal:true);
    }

    Destroy(bottom);

    wrappedBottom = ctObjectManager.SpawnCTObjectChild(
        bottom.name, 
        bottomMesh, 
        target, 
        target.GetComponentInChildren<Renderer>().sharedMaterial);

    StartCoroutine(AssignConvexColliderSafely(wrappedBottom, 0.001f));
}


        // Add record to slicer history
        slicerHistory.AddRecord(target, wrappedTop, wrappedBottom);

        //delete subrow if not original object as we dont make subrows of subrows
        if (target.GetComponent<CTRowHolder>().isOriginalObject == false)
        {
            opacityUIManager.DeleteSubRow(target.transform, target.GetComponent<CTRowHolder>().uiSubMenu.transform);
        }

        // Hide original object
        target.SetActive(false);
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
        Renderer rend = obj.GetComponent<Renderer>();

        if (mf == null || rend == null) return;

        Mesh mesh = mf.mesh;
        Material[] mats = rend.materials;

        // Cap is always the last submesh
        if (mesh.subMeshCount > 1 && mats.Length > 1)
        {
            mesh.subMeshCount -= 1; // drop last submesh

            Material[] newMats = new Material[mats.Length - 1];
            for (int i = 0; i < newMats.Length; i++)
                newMats[i] = mats[i];

            rend.materials = newMats;
        }
    }


    // Coroutine for decimation + convex collider assignment so it doesnt lag the main thread
    IEnumerator AssignConvexColliderSafely(GameObject wrapper, float quality)
    {
        if (wrapper == null) yield break;

        MeshFilter mf = wrapper.GetComponentInChildren<MeshFilter>();
        if (mf == null || mf.sharedMesh == null) yield break;

        // Copy mesh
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
            try
            {
                simplifyTask = MeshSimplificationHelper.SimplifyMeshAsync(simplifier, quality);
            }
            catch (System.Exception e)
            {
                Debug.LogWarning($"Failed to start mesh simplification task: {e.Message}");
            }
        }

        if (simplifyTask != null)
        {
            while (!simplifyTask.IsCompleted)
                yield return null;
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

        // --- Collider setup ---
        MeshCollider mc = wrapper.GetComponent<MeshCollider>();
        if (mc == null)
            mc = wrapper.AddComponent<MeshCollider>();

        mc.sharedMesh = null;
        mc.convex = true;
        mc.sharedMesh = simplifiedMesh;

        yield return null;

        // --- FIX: Recompute attach point for grabbing ---
        MaintainGrabOffset grab = wrapper.GetComponent<MaintainGrabOffset>();
        if (grab == null)
            grab = wrapper.AddComponent<MaintainGrabOffset>();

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
