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
        ToastNotificationController.Instance?.ShowToast("Slice mode active. Click two points on a sliceable object.", 3f);
    }

    void OnDisable()
    {
        PCSliceObjAction.action.Disable();
        XRSliceObjAction.action.Disable();
    }

    void Update()
    {
        // PC input → raycast from mouse (or screen center if no mouse)
        if (PCSliceObjAction.action.WasPressedThisFrame())
        {
            Vector2 screenPos = (Mouse.current != null && Mouse.current.position.IsActuated())
                ? Mouse.current.position.ReadValue()
                : new Vector2(Screen.width / 2f, Screen.height / 2f);

            Ray ray = Camera.main.ScreenPointToRay(screenPos);
            CheckSlice(ray);
        }

        // XR input → raycast from controller
        if (XRSliceObjAction.action.WasPressedThisFrame() && rightController != null)
        {
            Ray ray = new Ray(rightController.transform.position, rightController.transform.forward);
            CheckSlice(ray);
        }
    }

    // Raycast and gate by tag + heartbeat animation state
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

    // Block slicing if the heartbeat animation is running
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

    // Two-click workflow: first click marks the start; second click slices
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

    // Build slice plane from two points and camera forward (stable/intuitive normal)
    void PerformSlice(Vector3 pointA, Vector3 pointB, GameObject target)
    {
        Vector3 cutLine = (pointB - pointA).normalized;
        Camera cam = CameraProxy.Instance != null ? CameraProxy.Instance.GetCamera() : Camera.main;
        if (cam == null)
        {
            Debug.LogError("SlicerManager: No camera found for slicing.");
            return;
        }

        Vector3 screenForward = cam.transform.forward;
        Vector3 planeNormal = Vector3.Cross(cutLine, screenForward).normalized;
        Vector3 planePoint = pointA;

        EzySlice.Plane plane = new EzySlice.Plane();
        plane.Compute(planePoint, planeNormal);

        SliceObject(target, plane, planePoint);
    }

    // MAIN: slice via SliceInstantiate in WORLD space
    // - Preserves original submeshes/materials
    // - Adds cap as the LAST submesh/material
    // - We KEEP caps by default
    void SliceObject(GameObject target, EzySlice.Plane worldPlane, Vector3 worldPoint)
    {
        if (target == null) return;

        MeshFilter mf = target.GetComponentInChildren<MeshFilter>();
        if (mf == null) return;

        GameObject mfObj = mf.gameObject;
        var srcRenderer = mfObj.GetComponent<MeshRenderer>();

        GameObject[] pieces = mfObj.SliceInstantiate(worldPoint, worldPlane.normal, null);
        if (pieces == null || pieces.Length == 0) return;

        // Place temp hulls at the source transform for consistent cap UV projection
        GameObject tempUpper = null, tempLower = null;
        foreach (var p in pieces)
        {
            CopyTransform(mf.transform, p.transform);

            if (p.name.Contains("Upper_Hull")) tempUpper = p;
            else if (p.name.Contains("Lower_Hull")) tempLower = p;
            else
            {
                // Fallback side detection
                if (Vector3.Dot(p.transform.position - worldPoint, worldPlane.normal) >= 0) tempUpper = p;
                else tempLower = p;
            }
        }

        GameObject wrappedTop = null;
        GameObject wrappedBottom = null;

        // ---- TOP HULL ----
        if (tempUpper != null)
        {
            // Normalize cap UVs to a single 0..1 tile (prevents heavy tiling)
            FixCapUVs(tempUpper, worldPlane.normal);

            var upMF = tempUpper.GetComponentInChildren<MeshFilter>();
            var upMR = tempUpper.GetComponentInChildren<MeshRenderer>();
            if (upMF != null && upMR != null)
            {
                Mesh upMesh = upMF.sharedMesh;
                Material[] upMats = upMR.sharedMaterials; // includes cap as last entry

                // If you want NO CAPS later, uncomment this line:
                // RemoveAllCaps(upMesh);

                string childName = target.name + "_Top";
                Destroy(tempUpper);

                // Spawn child via your manager (keeps your components/prefab)
                Material[] parentsMats = target.GetComponentInChildren<CTVisualTag>().GetSavedMaterials();
                wrappedTop = ctObjectManager.SpawnCTObjectChild(childName, upMesh, target, parentsMats);

                if (wrappedTop != null)
                {
                    if (ParentObject != null) wrappedTop.transform.SetParent(ParentObject.transform, true);
                    else wrappedTop.transform.SetParent(target.transform.parent, true);

                    // Apply full materials array (keeps cap material)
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

        // ---- BOTTOM HULL ----
        if (tempLower != null)
        {
            FixCapUVs(tempLower, worldPlane.normal);

            var loMF = tempLower.GetComponentInChildren<MeshFilter>();
            var loMR = tempLower.GetComponentInChildren<MeshRenderer>();
            if (loMF != null && loMR != null)
            {
                Mesh loMesh = loMF.sharedMesh;
                Material[] loMats = loMR.sharedMaterials;

                // If you want NO CAPS later, uncomment this line:
                // RemoveAllCaps(loMesh);

                string childName = target.name + "_Bottom";
                Destroy(tempLower);

                Material[] parentsMats = target.GetComponentInChildren<CTVisualTag>().GetSavedMaterials();
                wrappedBottom = ctObjectManager.SpawnCTObjectChild(childName, loMesh, target, parentsMats);

                if (wrappedBottom != null)
                {
                    if (ParentObject != null) wrappedBottom.transform.SetParent(ParentObject.transform, true);
                    else wrappedBottom.transform.SetParent(target.transform.parent, true);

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

        // History/UI like before
        slicerHistory.AddRecord(target, wrappedTop, wrappedBottom);

        var row = target.GetComponent<CTRowHolder>();
        if (row != null && row.isOriginalObject == false)
        {
            opacityUIManager.DeleteSubRow(target.transform, row.uiSubMenu.transform);
        }

        // Hide original
        target.SetActive(false);
    }

    // ===== Helpers =====

    // Copy pos/rot/scale exactly
    void CopyTransform(Transform source, Transform target)
    {
        target.position = source.position;
        target.rotation = source.rotation;
        target.localScale = source.lossyScale;
    }

    // Build two axes on the plane normal
    static void BuildPlaneBasis(Vector3 n, out Vector3 u, out Vector3 v)
    {
        Vector3 refAxis = (Mathf.Abs(Vector3.Dot(n, Vector3.up)) < 0.9f) ? Vector3.up : Vector3.right;
        u = Vector3.Normalize(Vector3.Cross(refAxis, n));
        v = Vector3.Cross(n, u);
    }

    // Recompute UVs for the LAST submesh (cap) so it maps once (0..1) across the cut
    static void FixCapUVs(GameObject hullGO, Vector3 planeNormal)
    {
        var mf = hullGO.GetComponentInChildren<MeshFilter>();
        if (mf == null || mf.sharedMesh == null) return;

        var mesh = mf.sharedMesh;
        int capSub = mesh.subMeshCount - 1;
        if (capSub < 0) return;

        var tris = mesh.GetTriangles(capSub);
        if (tris == null || tris.Length == 0) return;

        var verts = mesh.vertices;
        var uvs = mesh.uv;
        if (uvs == null || uvs.Length != verts.Length) uvs = new Vector2[verts.Length];

        BuildPlaneBasis(planeNormal.normalized, out var U, out var V);

        // gather unique vertex indices used by the cap
        var used = new HashSet<int>();
        for (int i = 0; i < tris.Length; i++) used.Add(tris[i]);

        // compute projected bounds in world space
        float minU = float.PositiveInfinity, minV = float.PositiveInfinity;
        float maxU = float.NegativeInfinity, maxV = float.NegativeInfinity;

        foreach (int vi in used)
        {
            Vector3 wp = hullGO.transform.TransformPoint(verts[vi]); // local -> world
            float pu = Vector3.Dot(wp, U);
            float pv = Vector3.Dot(wp, V);
            if (pu < minU) minU = pu; if (pu > maxU) maxU = pu;
            if (pv < minV) minV = pv; if (pv > maxV) maxV = pv;
        }

        float du = Mathf.Max(1e-6f, maxU - minU);
        float dv = Mathf.Max(1e-6f, maxV - minV);

        // write normalized UVs 0..1
        foreach (int vi in used)
        {
            Vector3 wp = hullGO.transform.TransformPoint(verts[vi]);
            float pu = Vector3.Dot(wp, U);
            float pv = Vector3.Dot(wp, V);
            uvs[vi] = new Vector2((pu - minU) / du, (pv - minV) / dv);
        }

        mesh.uv = uvs;
    }

    // OPTIONAL: remove the cap by deleting all submeshes which include the caps from slices.
    // Usage: uncomment calls in TOP/BOTTOM hull sections above.
        static void RemoveAllCaps(Mesh mesh)
    {
        if (mesh == null)
        {
            return;
        }

        // If the mesh has more than one submesh (e.g., original + caps)
        if (mesh.subMeshCount > 1)
        {
            // This command instantly discards all submesh data
            // except for the very first one (index 0).
            mesh.subMeshCount = 1;
        }
    }

    // Makes a simpler, convex collider for a sliced object.
    // It runs in the background to prevent lag.
    // It fixes the "spiky collider" bug by removing all sliced caps
    // *only* for the physics mesh.
    IEnumerator AssignConvexColliderSafely(GameObject wrapper, float quality)
    {
        if (wrapper == null) 
            yield break;

        // 1. Get the object's visual mesh
        MeshFilter mf = wrapper.GetComponentInChildren<MeshFilter>();
        if (mf == null || mf.sharedMesh == null)
        {
            Debug.LogWarning($"AssignConvexColliderSafely: No MeshFilter found on {wrapper.name}.");
            yield break;
        }

        // ------------------------------------------
        // 🔹 The Fix for Spiky Colliders
        // ------------------------------------------

        // 1. Create a copy of the mesh. This copy will be used for physics.
        Mesh physicsMeshCopy = Instantiate(mf.sharedMesh);
        
        // 2. ** APPLY THE FIX **
        // Remove all cap submeshes from the mesh itself using our helper.
        // This leaves only the original mesh (submesh 0) and makes it "clean"
        // for the simplifier, preventing the collider from randomly bulging out if the cap was slightly off.
        RemoveAllCaps(physicsMeshCopy);

        // Wait a frame before starting the heavy lifting.
        yield return null;

        // ------------------------------------------
        // 🔹 Run Simplification in Background
        // ------------------------------------------
        
        // This will be our final, simple physics mesh
        Mesh simplifiedMesh = physicsMeshCopy; 
        MeshSimplifier simplifier = null;

        // Set up the simplifier
        try
        {
            simplifier = new MeshSimplifier();
            // Initialize with our "clean" capless mesh (physicsMeshCopy)
            simplifier.Initialize(physicsMeshCopy); 
        }
        catch (System.Exception e)
        {
            Debug.LogWarning($"MeshSimplifier initialization failed for {wrapper.name}: {e.Message}");
        }

        yield return null;

        // Start the async task (runs on another thread so it doesn't freeze the game)
        Task<MeshSimplifier> simplifyTask = null;
        if (simplifier != null)
        {
            try 
            { 
                simplifyTask = MeshSimplificationHelper.SimplifyMeshAsync(simplifier, quality); 
            }
            catch (System.Exception e) 
            { 
                Debug.LogWarning($"Failed to start mesh simplification task for {wrapper.name}: {e.Message}"); 
            }
        }

        // Wait here (without freezing) until the task is done
        if (simplifyTask != null)
        {
            while (!simplifyTask.IsCompleted) 
                yield return null;
        }

        // ------------------------------------------
        // 🔹 Get the Result and Apply to Collider
        // ------------------------------------------
        try
        {
            // Check if the task finished and was successful
            if (simplifyTask != null && simplifyTask.IsCompletedSuccessfully)
            {
                MeshSimplifier simplifiedResult = simplifyTask.Result;
                if (simplifiedResult != null)
                {
                    // Success! Get the simple mesh.
                    simplifiedMesh = simplifiedResult.ToMesh();
                    simplifiedMesh.RecalculateBounds();
                }
                else
                {
                    Debug.LogWarning($"Mesh simplification result was null for {wrapper.name}.");
                }
            }
            else if (simplifyTask != null)
            {
                // Task failed, just use the un-simplified (but capless) mesh
                Debug.LogWarning($"Mesh simplification task failed for {wrapper.name}: {simplifyTask.Exception.Message}. Using capless original.");
            }
        }
        catch (System.Exception e)
        {
            Debug.LogWarning($"Mesh simplification failed during result retrieval for {wrapper.name}: {e.Message}");
        }

        // Find or add the MeshCollider component
        MeshCollider mc = wrapper.GetComponent<MeshCollider>();
        if (mc == null) 
            mc = wrapper.AddComponent<MeshCollider>();

        // Apply our new, simple, safe mesh to the collider
        mc.sharedMesh = null; // Clear the old one first
        mc.convex = true;
        mc.sharedMesh = simplifiedMesh; // This is the simple, capless mesh

        yield return null;

        // ------------------------------------------
        // 🔹 Final Setup
        // ------------------------------------------

        // Tell the grab script to update its settings based on the new collider
        MaintainGrabOffset grab = wrapper.GetComponent<MaintainGrabOffset>();
        if (grab == null) 
            grab = wrapper.AddComponent<MaintainGrabOffset>();
            
        grab.RecomputeAttachFromCollider();
    }

    // Small visual to confirm first click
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
