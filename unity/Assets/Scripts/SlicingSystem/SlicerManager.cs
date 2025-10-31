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

    // === Volume shader wiring (OBJECT-LOCKED) ===
    [Header("Volume Rendering (Object-Locked)")]
    public VolumeTextureLoader volumeSource;        // Loader that builds Texture3D + worldToVolume
    public Material volumeMaterialTemplate;         // Material using "CT/VolumeSurfaceURP"
    public Vector2 windowLevel = new Vector2(2000, 1200);
    public bool previewClipWhileSlicing = true;     // Optional: broadcast live clip plane during selection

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

            // Optional: clear preview clip plane after slicing
            if (previewClipWhileSlicing)
                BroadcastClipPlane(new Vector4(0, 0, 0, 0));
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

        // Optional live clip preview (for all current volume-shaded meshes)
        if (previewClipWhileSlicing)
        {
            var clip = BuildClipPlane(planePoint, planeNormal);
            BroadcastClipPlane(clip);
        }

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
                Material[] parentsMats = target.GetComponentInChildren<CTVisualTag>()?.GetSavedMaterials();
                wrappedTop = ctObjectManager.SpawnCTObjectChild(childName, upMesh, target, parentsMats);

                if (wrappedTop != null)
                {
                    if (ParentObject != null) wrappedTop.transform.SetParent(ParentObject.transform, true);
                    else wrappedTop.transform.SetParent(target.transform.parent, true);

                    var dstMR = wrappedTop.GetComponentInChildren<MeshRenderer>();
                    if (dstMR != null && upMats != null && upMats.Length > 0)
                        dstMR.sharedMaterials = upMats;

                    // ✅ apply object-locked volume mapping to the new piece
                    ApplyObjectLockedVolume(wrappedTop);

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

                Material[] parentsMats = target.GetComponentInChildren<CTVisualTag>()?.GetSavedMaterials();
                wrappedBottom = ctObjectManager.SpawnCTObjectChild(childName, loMesh, target, parentsMats);

                if (wrappedBottom != null)
                {
                    if (ParentObject != null) wrappedBottom.transform.SetParent(ParentObject.transform, true);
                    else wrappedBottom.transform.SetParent(target.transform.parent, true);

                    var dstMR = wrappedBottom.GetComponentInChildren<MeshRenderer>();
                    if (dstMR != null && loMats != null && loMats.Length > 0)
                        dstMR.sharedMaterials = loMats;

                    // ✅ apply object-locked volume mapping to the new piece
                    ApplyObjectLockedVolume(wrappedBottom);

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

    // ===== Volume helpers (OBJECT-LOCKED) =====

    // Build (n, d) for shader from a point+normal in WORLD space: dot(n,X)+d=0
    static Vector4 BuildClipPlane(Vector3 planePoint, Vector3 planeNormal)
    {
        planeNormal = planeNormal.normalized;
        float d = -Vector3.Dot(planeNormal, planePoint);
        return new Vector4(planeNormal.x, planeNormal.y, planeNormal.z, d);
    }

    // Push clip plane to all current volume-shaded renderers (global preview/cleanup)
    void BroadcastClipPlane(Vector4 clipPlane)
    {
        if (ctObjectManager == null || ctObjectManager.gameObject == null) return;
        var rs = ctObjectManager.gameObject.GetComponentsInChildren<Renderer>(true);
        var mpb = new MaterialPropertyBlock();
        foreach (var r in rs)
        {
            if (r == null) continue;

            // only touch renderers using the volume shader
            var sm = r.sharedMaterials;
            bool hasVolume = false;
            for (int i = 0; i < sm.Length; i++)
            {
                if (sm[i] && sm[i].shader && sm[i].shader.name == "CT/VolumeSurfaceURP")
                {
                    hasVolume = true;
                    break;
                }
            }
            if (!hasVolume) continue;

            r.GetPropertyBlock(mpb);
            mpb.SetVector("_ClipPlane", clipPlane);
            r.SetPropertyBlock(mpb);
        }
    }

    // Ensure the volume material is present and capture an OBJECT-LOCKED mapping for all renderers under 'go'
    void ApplyObjectLockedVolume(GameObject go)
    {
        if (!go || volumeSource == null || volumeSource.volumeTex == null)
        {
            Debug.LogWarning("ApplyObjectLockedVolume: missing target or volumeSource/texture.");
            return;
        }

        var renderers = go.GetComponentsInChildren<Renderer>(true);
        foreach (var r in renderers)
        {
            if (!r) continue;

            // Ensure the renderer uses the volume material (all submeshes)
            var mats = r.materials; // instanced array
            if (mats == null || mats.Length == 0)
            {
                if (volumeMaterialTemplate != null)
                    r.materials = new[] { new Material(volumeMaterialTemplate) };
            }
            else
            {
                if (volumeMaterialTemplate != null)
                {
                    for (int i = 0; i < mats.Length; i++)
                        mats[i] = new Material(volumeMaterialTemplate);
                    r.materials = mats;
                }
            }

            // Capture mapping at slice time: Object→World (now) then World→Volume
            Matrix4x4 objToWorldAtSlice = r.transform.localToWorldMatrix;
            Matrix4x4 objectToVolume = volumeSource.worldToVolume * objToWorldAtSlice;

            // Push MPB
            var mpb = new MaterialPropertyBlock();
            r.GetPropertyBlock(mpb);
            mpb.SetTexture("_VolumeTex", volumeSource.volumeTex);
            mpb.SetMatrix("_ObjectToVolume", objectToVolume);
            mpb.SetFloat("_LockToObject", 1.0f); // stick to object
            mpb.SetVector("_WindowLevel", new Vector4(windowLevel.x, windowLevel.y, 0, 0));
            // Pieces usually don't need the global clip; leave off (0,0,0,0). Add if desired.
            mpb.SetVector("_ClipPlane", new Vector4(0, 0, 0, 0));
            r.SetPropertyBlock(mpb);
        }
    }

    // ===== Existing helpers =====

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

    // OPTIONAL: remove all cap submeshes (use for physics copy)
    static void RemoveAllCaps(Mesh mesh)
    {
        if (mesh == null) return;
        if (mesh.subMeshCount > 1)
            mesh.subMeshCount = 1;
    }

    // Makes a simpler, convex collider for a sliced object (runs async)
    IEnumerator AssignConvexColliderSafely(GameObject wrapper, float quality)
    {
        if (wrapper == null) yield break;

        MeshFilter mf = wrapper.GetComponentInChildren<MeshFilter>();
        if (mf == null || mf.sharedMesh == null)
        {
            Debug.LogWarning($"AssignConvexColliderSafely: No MeshFilter found on {wrapper.name}.");
            yield break;
        }

        // Physics mesh copy, remove caps to avoid spiky colliders
        Mesh physicsMeshCopy = Instantiate(mf.sharedMesh);
        RemoveAllCaps(physicsMeshCopy);

        yield return null;

        Mesh simplifiedMesh = physicsMeshCopy;
        MeshSimplifier simplifier = null;

        try
        {
            simplifier = new MeshSimplifier();
            simplifier.Initialize(physicsMeshCopy);
        }
        catch (System.Exception e)
        {
            Debug.LogWarning($"MeshSimplifier initialization failed for {wrapper.name}: {e.Message}");
        }

        yield return null;

        Task<MeshSimplifier> simplifyTask = null;
        if (simplifier != null)
        {
            try
            {
                // Replace with your own async call if different
                simplifyTask = MeshSimplificationHelper.SimplifyMeshAsync(simplifier, quality);
            }
            catch (System.Exception e)
            {
                Debug.LogWarning($"Failed to start mesh simplification task for {wrapper.name}: {e.Message}");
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
                }
                else
                {
                    Debug.LogWarning($"Mesh simplification result was null for {wrapper.name}.");
                }
            }
            else if (simplifyTask != null)
            {
                Debug.LogWarning($"Mesh simplification task failed for {wrapper.name}: {simplifyTask.Exception?.Message}. Using capless original.");
            }
        }
        catch (System.Exception e)
        {
            Debug.LogWarning($"Mesh simplification failed during result retrieval for {wrapper.name}: {e.Message}");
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
