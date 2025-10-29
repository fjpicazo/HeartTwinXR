using UnityEngine;
using System.Collections;
using EzySlice; // Make sure this namespace is correct for your modified EzySlice
using UnityEngine.InputSystem;
using Debug = UnityEngine.Debug;
using UnityMeshSimplifier;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Linq;

public class SlicerManager : MonoBehaviour
{
    [Header("Slicing Settings")]
    public GameObject CTComponentsPrefab;
    public GameObject ParentObject; // Optional parent for newly sliced objects
    public Material capMaterial; // <-- Assign your desired cap material here in the Inspector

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
    public CTObjectManager ctObjectManager; // Assuming this helps manage CT objects
    public OpacityUIManager opacityUIManager; // Assuming this handles UI rows

    private GameObject markerInstance;
    private Vector3? firstClickPos = null;
    private GameObject firstClickedObject = null; // Stores the object with the MESH to slice

    void OnEnable()
    {
        PCSliceObjAction?.action?.Enable();
        XRSliceObjAction?.action?.Enable();
        ToastNotificationController.Instance?.ShowToast("Slice mode active. Click twice on an object to slice.", 3f);
    }

    void OnDisable()
    {
        PCSliceObjAction?.action?.Disable();
        XRSliceObjAction?.action?.Disable();
    }

    void Update()
    {
        // Handle PC slicing input
        if (PCSliceObjAction != null && PCSliceObjAction.action.WasPressedThisFrame())
        {
            Vector2 screenPos = (Mouse.current != null && Mouse.current.position.IsActuated())
                ? Mouse.current.position.ReadValue()
                : new Vector2(Screen.width / 2f, Screen.height / 2f); // Default to center if no mouse

            Ray ray = Camera.main.ScreenPointToRay(screenPos);
            CheckSlice(ray);
        }

        // Handle XR slicing input
        if (XRSliceObjAction != null && XRSliceObjAction.action.WasPressedThisFrame() && rightController != null)
        {
            Ray ray = new Ray(rightController.transform.position, rightController.transform.forward);
            CheckSlice(ray);
        }
    }

    // Performs raycast and initiates slicing if applicable
    private void CheckSlice(Ray ray, float distance = 100f)
    {
        if (!Physics.Raycast(ray, out RaycastHit hit, distance)) return;

        // Check if the hit object (the one with the collider) is sliceable
        if (hit.collider.CompareTag("Sliceable") && CanSlice(hit.collider.gameObject))
        {
            HandleSliceClick(hit.point, hit.collider.gameObject);
        }
    }

    // Custom logic to determine if an object can be sliced (e.g., check animation state)
    private bool CanSlice(GameObject target) // Target here is the object with the collider
    {
        var heartbeat = target.GetComponentInParent<HeartBeatPart>(); // Example check
        if (heartbeat != null && HeartBeatController.Instance != null && HeartBeatController.Instance.animationsEnabled)
        {
            Debug.LogWarning($"⛔ Slice blocked — '{target.name}' is currently animated.");
            return false;
        }
        return true;
    }

    // Handles the two-click slicing logic
    void HandleSliceClick(Vector3 hitPoint, GameObject hitObjectWithCollider)
    {
        // IMPORTANT: Find the child object that actually contains the MeshFilter
        MeshFilter mf = hitObjectWithCollider.GetComponentInChildren<MeshFilter>();
        if (mf == null || mf.sharedMesh == null)
        {
            Debug.LogWarning($"{hitObjectWithCollider.name} or its children have no valid MeshFilter/Mesh, cannot slice.");
            return;
        }
        GameObject objectToSlice = mf.gameObject; // This is the object we actually pass to EzySlice

        if (firstClickPos == null) // This is the first click
        {
            if (markerInstance == null) PlaceMarker(hitPoint);
            firstClickPos = hitPoint;
            firstClickedObject = objectToSlice; // Store the object with the MESH
            Debug.Log($"First slice point set on {objectToSlice.name} at {hitPoint}");
        }
        else // This is the second click
        {
            if (markerInstance != null)
            {
                Destroy(markerInstance);
                markerInstance = null;
            }
            Vector3 secondClickPos = hitPoint;

            // Verify the second click hit the same logical object (check its mesh object)
            MeshFilter mf2 = hitObjectWithCollider.GetComponentInChildren<MeshFilter>();
            GameObject objectHitOnSecondClick = (mf2 != null) ? mf2.gameObject : null;

            if (firstClickedObject != null && firstClickedObject == objectHitOnSecondClick)
            {
                Debug.Log($"Second slice point set on {objectHitOnSecondClick.name} at {secondClickPos}. Performing slice.");
                PerformSlice(firstClickPos.Value, secondClickPos, firstClickedObject); // Pass the MESH object
            }
            else if (firstClickedObject != null)
            {
                Debug.LogWarning($"Second slice click hit {objectHitOnSecondClick?.name}, but first hit {firstClickedObject.name}. Resetting slice.");
            }
            else {
                 Debug.LogWarning($"Second slice click occurred, but first clicked object was lost. Resetting slice.");
            }


            // Always reset after the second click attempt
            firstClickPos = null;
            firstClickedObject = null;
        }
    }

    // Performs the actual slicing using the modified EzySlice
    void PerformSlice(Vector3 pointA, Vector3 pointB, GameObject targetObjectWithMesh)
    {
        // Define the cutting plane in world space
        Vector3 cutLineDirection = (pointB - pointA).normalized;
        var cam = CameraProxy.Instance != null ? CameraProxy.Instance.GetCamera() : Camera.main;
        if (cam == null) { Debug.LogError("SlicerManager: No camera found for determining slice plane normal."); return; }
        Vector3 cameraForward = cam.transform.forward;
        Vector3 planeNormal = Vector3.Cross(cutLineDirection, cameraForward).normalized;
        Vector3 planePoint = pointA; // A point on the plane in world space

        // Get the original parent/wrapper object (which holds collider, scripts, etc.)
        GameObject originalWrapper = targetObjectWithMesh.transform.parent?.gameObject;
        if(originalWrapper == null) {
            Debug.LogError($"Cannot slice {targetObjectWithMesh.name}: It has no parent object to act as the wrapper.");
            return;
        }


        Debug.Log($"Attempting slice on {targetObjectWithMesh.name} (parent: {originalWrapper.name})");

        // --- Call the modified EzySlice using the extension method ---
        // SliceInstantiate takes world space plane point and normal.
        // It returns NEW GameObjects containing the sliced meshes.
        GameObject[] slicedResultObjects = targetObjectWithMesh.SliceInstantiate(planePoint, planeNormal, capMaterial);

        if (slicedResultObjects != null && slicedResultObjects.Length > 0)
        {
            Debug.Log($"Slice successful. Generated {slicedResultObjects.Length} mesh pieces.");
            GameObject upperHullWrapper = null;
            GameObject lowerHullWrapper = null;

            // Process each new mesh object created by EzySlice
            foreach (var newMeshObject in slicedResultObjects)
            {
                 if (newMeshObject.name.Contains("Upper_Hull"))
                 {
                     // Create a new wrapper and configure it
                     upperHullWrapper = SetupSlicedObject(newMeshObject, originalWrapper, "_Top");
                 }
                 else if (newMeshObject.name.Contains("Lower_Hull"))
                 {
                     lowerHullWrapper = SetupSlicedObject(newMeshObject, originalWrapper, "_Bottom");
                 }
                 else // Fallback if naming is unexpected
                 {
                     Debug.LogWarning($"Unexpected sliced object name: {newMeshObject.name}. Applying default setup.");
                     GameObject wrapper = SetupSlicedObject(newMeshObject, originalWrapper, "_Slice");
                     // Rough guess based on position relative to the plane
                     if (Vector3.Dot(wrapper.transform.position - planePoint, planeNormal) > 0) upperHullWrapper = wrapper;
                     else lowerHullWrapper = wrapper;
                 }
            }

            // Record the slice in history (using the wrappers)
            slicerHistory?.AddRecord(originalWrapper, upperHullWrapper, lowerHullWrapper);

            // Update UI if necessary (referencing the original wrapper's UI row)
            var originalRow = originalWrapper.GetComponent<CTRowHolder>();
            if (originalRow != null && opacityUIManager != null && !originalRow.isOriginalObject)
            {
                opacityUIManager.DeleteSubRow(originalWrapper.transform, originalRow.uiSubMenu.transform);
            }

            // Deactivate the original wrapper object
            originalWrapper.SetActive(false);
            Debug.Log($"Deactivated original object: {originalWrapper.name}");
        }
        else
        {
            // This log now correctly indicates that EzySlice itself failed or found no intersection
            Debug.LogWarning($"Slice on {targetObjectWithMesh.name} (parent: {originalWrapper.name}) did not result in any pieces. The plane might not intersect the mesh, or EzySlice failed.");
        }
    }

    // Configures a new wrapper GameObject for a sliced mesh piece
    GameObject SetupSlicedObject(GameObject slicedMeshObject, GameObject originalWrapper, string nameSuffix)
    {
        if (slicedMeshObject == null || originalWrapper == null)
        {
            Debug.LogError("SetupSlicedObject received null input.");
            return null;
        }

        // 1. Create the new wrapper GameObject
        GameObject newWrapper = new GameObject(originalWrapper.name + nameSuffix + "_Wrapper");

        // 2. Match the wrapper's world transform to the original wrapper's transform
        newWrapper.transform.SetPositionAndRotation(originalWrapper.transform.position, originalWrapper.transform.rotation);
        newWrapper.transform.localScale = originalWrapper.transform.lossyScale; // Use lossyScale for robustness
        newWrapper.tag = originalWrapper.tag; // Copy the tag (e.g., "Sliceable")

        // 3. Parent the mesh object (from EzySlice) under the new wrapper
        slicedMeshObject.transform.SetParent(newWrapper.transform, true); // Keep its current world position temporarily

        // 4. Reset the mesh object's LOCAL transform relative to the new wrapper
        slicedMeshObject.transform.localPosition = Vector3.zero;
        slicedMeshObject.transform.localRotation = Quaternion.identity;
        slicedMeshObject.transform.localScale = Vector3.one;
        slicedMeshObject.name = originalWrapper.name + nameSuffix; // Give the mesh object a clear name

        // 5. Copy necessary components from the original wrapper to the new wrapper
        // Add components that define the object's behavior and identity
        var originalRow = originalWrapper.GetComponent<CTRowHolder>();
        if (originalRow != null)
        {
            var newRow = newWrapper.AddComponent<CTRowHolder>();
            newRow.isOriginalObject = false; // Mark as derived from a slice
            // TODO: Copy any other relevant properties from originalRow if needed
            // e.g., newRow.uiPrefab = originalRow.uiPrefab;
        }
        // Example: Copy Rigidbody settings if physics is involved (adjust as needed)
        var originalRb = originalWrapper.GetComponent<Rigidbody>();
        if (originalRb != null && newWrapper.GetComponent<Rigidbody>() == null) {
            var newRb = newWrapper.AddComponent<Rigidbody>();
            newRb.isKinematic = originalRb.isKinematic;
            newRb.useGravity = originalRb.useGravity;
            newRb.mass = originalRb.mass / 2f; // Example: Split mass
            // Copy other relevant Rigidbody properties
        }


        // 6. Set the new wrapper's parent in the scene hierarchy
        if (ParentObject != null)
        {
            newWrapper.transform.SetParent(ParentObject.transform, true);
        } else {
             // Default to the same parent as the original wrapper
             newWrapper.transform.SetParent(originalWrapper.transform.parent, true);
        }

        // 7. Initiate asynchronous collider generation on the new wrapper
        StartCoroutine(AssignConvexColliderSafely(newWrapper, slicedMeshObject, 0.001f));

        Debug.Log($"Setup complete for {newWrapper.name}");
        return newWrapper; // Return the configured wrapper GameObject
    }


    // Generates a simplified convex collider for the wrapper, excluding the cap mesh
    IEnumerator AssignConvexColliderSafely(GameObject wrapper, GameObject meshObject, float quality)
    {
        if (wrapper == null || meshObject == null) yield break;
        var mf = meshObject.GetComponent<MeshFilter>(); // Get mesh from the child object
        if (mf == null || mf.sharedMesh == null)
        {
            Debug.LogError($"[{wrapper.name}] Cannot generate collider: MeshFilter or sharedMesh is missing on {meshObject.name}.");
            yield break;
        }

        // Create a temporary mesh using only non-cap geometry for the collider
        Mesh colliderMesh = new Mesh();
        var verts = mf.sharedMesh.vertices;
        var allNonCapTris = new List<int>();
        int subMeshCount = mf.sharedMesh.subMeshCount;
        int capSubmeshIndex = subMeshCount - 1; // Assume cap is the last submesh

        if (subMeshCount <= 0)
        {
             Debug.LogError($"[{wrapper.name}] Cannot generate collider: Mesh has no submeshes.");
             yield break;
        }

        // Collect triangles from all submeshes *except* the last one
        for (int s = 0; s < capSubmeshIndex; s++)
        {
            // Check if submesh index is valid before getting triangles
             if (s < subMeshCount) {
                 mf.sharedMesh.GetTriangles(allNonCapTris, s);
             }
        }

        // Handle cases where there might be only one submesh (potentially the cap itself)
        // or where non-cap submeshes were empty
        if (allNonCapTris.Count == 0 && subMeshCount > 0)
        {
            // If only one submesh exists, use it (might be cap or just uncapped geometry)
            if (subMeshCount == 1) {
                 Debug.LogWarning($"[{wrapper.name}] Mesh has only one submesh. Using it for collider (might include cap).");
                 mf.sharedMesh.GetTriangles(allNonCapTris, 0);
            }
             else {
                 Debug.LogWarning($"[{wrapper.name}] No non-cap triangles found for collider. Using submesh 0 as fallback.");
                 mf.sharedMesh.GetTriangles(allNonCapTris, 0); // Try submesh 0 as a last resort
             }
        }

        if (allNonCapTris.Count == 0)
        {
            Debug.LogError($"[{wrapper.name}] CRITICAL: No triangles found for collider mesh generation!");
            yield break; // Cannot proceed without triangles
        }

        // Set vertices and the collected non-cap triangles
        try {
            colliderMesh.SetVertices(verts); // Use all vertices from the original mesh part
            colliderMesh.SetTriangles(allNonCapTris, 0); // Put all triangles into submesh 0 for the collider mesh
            colliderMesh.RecalculateBounds();
        } catch (System.Exception e) {
            Debug.LogError($"[{wrapper.name}] Error setting collider mesh data: {e.Message}");
            Destroy(colliderMesh);
            yield break;
        }


        // --- Mesh Simplification ---
        Mesh meshCopy = Instantiate(colliderMesh);
        Destroy(colliderMesh); // Clean up intermediate mesh
        yield return null; // Wait a frame

        Mesh simplifiedMesh = meshCopy; // Start with the non-simplified version
        MeshSimplifier simplifier = null;
        try {
            simplifier = new MeshSimplifier();
            simplifier.Initialize(meshCopy);
        }
        catch (System.Exception e) {
            Debug.LogWarning($"[{wrapper.name}] MeshSimplifier initialization failed: {e.Message}. Using unsimplified mesh for collider.");
            simplifiedMesh = meshCopy; // Keep unsimplified mesh
            simplifier = null;
        }

        yield return null; // Wait a frame

        Task<MeshSimplifier> simplifyTask = null;
        if (simplifier != null)
        {
            try { simplifyTask = MeshSimplificationHelper.SimplifyMeshAsync(simplifier, quality); }
            catch (System.Exception e) { Debug.LogWarning($"[{wrapper.name}] Failed to start mesh simplification task: {e.Message}"); simplifyTask = null; }
        }

        if (simplifyTask != null)
        {
            while (!simplifyTask.IsCompleted) yield return null; // Async wait

            try
            {
                if (simplifyTask.IsCompletedSuccessfully && simplifyTask.Result != null)
                {
                    simplifiedMesh = simplifyTask.Result.ToMesh(); // Use simplified mesh
                    simplifiedMesh.RecalculateBounds();
                    Debug.Log($"[{wrapper.name}] Successfully simplified collider mesh.");
                } else if (simplifyTask.IsFaulted) {
                     Debug.LogWarning($"[{wrapper.name}] Mesh simplification task failed: {simplifyTask.Exception}. Using unsimplified mesh.");
                     simplifiedMesh = meshCopy; // Fallback to unsimplified
                }
            }
            catch (System.Exception e)
            {
                Debug.LogWarning($"[{wrapper.name}] Mesh simplification result retrieval failed: {e.Message}. Using unsimplified mesh.");
                simplifiedMesh = meshCopy; // Fallback
            }
        }
        else {
             // If simplification didn't even start, ensure we still have the unsimplified copy
             simplifiedMesh = meshCopy;
        }
         // Safety check: ensure simplifiedMesh is not null
         if (simplifiedMesh == null) {
             Debug.LogError($"[{wrapper.name}] Collider mesh became null after simplification attempt!");
             if (meshCopy != null) simplifiedMesh = meshCopy; // Try to recover unsimplified
             else yield break; // Cannot proceed
         }

        // --- Add MeshCollider to the WRAPPER object ---
        MeshCollider mc = wrapper.GetComponent<MeshCollider>();
        if (mc == null) mc = wrapper.AddComponent<MeshCollider>();

        mc.sharedMesh = null; // Clear first
        mc.convex = true;   // Make it convex
        mc.sharedMesh = simplifiedMesh; // Assign the (potentially simplified) non-cap mesh

        // Optional: Add Rigidbody if needed for physics interactions
        // Rigidbody rb = wrapper.GetComponent<Rigidbody>();
        // if (rb == null) rb = wrapper.AddComponent<Rigidbody>();
        // rb.isKinematic = true; // Or configure as needed

        yield return null; // Wait a frame for physics to potentially update

        // --- Add Grab Component to the WRAPPER object ---
        MaintainGrabOffset grab = wrapper.GetComponent<MaintainGrabOffset>();
        if (grab == null) grab = wrapper.AddComponent<MaintainGrabOffset>();
        grab.RecomputeAttachFromCollider(); // Initialize grab points based on the new collider

         Debug.Log($"[{wrapper.name}] Convex collider and grab offset assigned.");
    }


    // Places a temporary marker at the click position
    void PlaceMarker(Vector3 position)
    {
        // Simple sphere marker if no prefab is assigned
        if (markerPrefab == null)
        {
            markerInstance = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            markerInstance.transform.position = position;
            markerInstance.transform.localScale = Vector3.one * markerSize;

            Renderer r = markerInstance.GetComponent<Renderer>();
            if (r != null)
            {
                // Use a simple unlit material to avoid lighting issues
                r.material = new Material(Shader.Find("Unlit/Color"));
                if(r.material == null) r.material = new Material(Shader.Find("Standard")); // Fallback
                r.material.color = markerColor;
            }

            // Remove collider so it doesn't interfere with subsequent raycasts
            Collider col = markerInstance.GetComponent<Collider>();
            if (col != null) Destroy(col);
        }
        else // Use the provided prefab
        {
            markerInstance = Instantiate(markerPrefab, position, Quaternion.identity);
        }
        markerInstance.name = "SliceMarker_Instance";
    }
}