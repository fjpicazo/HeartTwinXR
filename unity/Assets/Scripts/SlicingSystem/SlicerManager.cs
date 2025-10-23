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

    void OnEnable()
    {
        PCSliceObjAction?.action?.Enable();
        XRSliceObjAction?.action?.Enable();
        ToastNotificationController.Instance?.ShowToast("Slice mode active. Drag gizmo to move plane.", 3f);
    }

    void OnDisable()
    {
        PCSliceObjAction?.action?.Disable();
        XRSliceObjAction?.action?.Disable();
    }

    void Update()
    {
        // PC input
        if (PCSliceObjAction != null && PCSliceObjAction.action.WasPressedThisFrame())
        {
            Vector2 screenPos = (Mouse.current != null && Mouse.current.position.IsActuated())
                ? Mouse.current.position.ReadValue()
                : new Vector2(Screen.width / 2f, Screen.height / 2f);

            Ray ray = Camera.main.ScreenPointToRay(screenPos);
            CheckSlice(ray);
        }

        // XR input
        if (XRSliceObjAction != null && XRSliceObjAction.action.WasPressedThisFrame() && rightController != null)
        {
            Ray ray = new Ray(rightController.transform.position, rightController.transform.forward);
            CheckSlice(ray);
        }
    }

    private void CheckSlice(Ray ray, float distance = 100f)
    {
        if (!Physics.Raycast(ray, out RaycastHit hit, distance)) return;

        if (hit.collider.CompareTag("Sliceable") && CanSlice(hit.collider.gameObject))
        {
            HandleSliceClick(hit.point, hit.collider.gameObject);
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
            if (markerInstance == null) PlaceMarker(hitPoint);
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
        var cam = CameraProxy.Instance != null ? CameraProxy.Instance.GetCamera() : Camera.main;
        if (cam == null) { Debug.LogWarning("No camera found for slicing."); return; }
        Vector3 screenForward = cam.transform.forward;

        Vector3 planeNormal = Vector3.Cross(cutLine, screenForward).normalized;
        Vector3 planePoint = pointA;

        var plane = new EzySlice.Plane();
        plane.Compute(planePoint, planeNormal);

        SliceObject(target, plane, planePoint);
    }

    void SliceObject(GameObject target, EzySlice.Plane worldPlane, Vector3 worldPoint)
    {
        if (target == null) return;

        MeshFilter mf = target.GetComponentInChildren<MeshFilter>();
        if (mf == null) return;

        GameObject mfObj = mf.gameObject;

        // Convert plane to local space of the original mesh filter
        Vector3 localPoint = mfObj.transform.InverseTransformPoint(worldPoint);
        Vector3 localNormal = mfObj.transform.InverseTransformDirection(worldPlane.normal).normalized;

        var localPlane = new EzySlice.Plane();
        localPlane.Compute(localPoint, localNormal);

        // Slice
        SlicedHull hull = mfObj.Slice(localPlane);
        if (hull == null) return;

        GameObject wrappedTop = null;
        GameObject wrappedBottom = null;

        // --- TOP ---
        GameObject top = hull.CreateUpperHull(mfObj);
        if (top != null)
        {
            CopyTransform(mf.transform, top.transform);
            top.name = target.name + "_Top";

            var topMFTemp = top.GetComponentInChildren<MeshFilter>();
            Mesh topMesh = topMFTemp != null ? Instantiate(topMFTemp.sharedMesh) : null;

            if (topMesh != null)
            {
                DropLastSubmeshIfAny(topMesh);

                // Map plane into temp mesh space
                var M_top = topMFTemp.transform.worldToLocalMatrix * mfObj.transform.localToWorldMatrix;
                Vector3 planePointLocalTop = M_top.MultiplyPoint3x4(localPoint);
                Vector3 planeNormalLocalTop = M_top.MultiplyVector(localNormal).normalized;

                try
                {
                    // Optional visual cleanup (remove baked cap polys)
                    StripTrianglesOnPlane(topMesh, planePointLocalTop, planeNormalLocalTop, 2e-4f);

                    // Build cap from geometric section (holes preserved)
                    bool ok = HoleAwareCapper.AddCapFromPlaneSection(
                        topMesh,
                        planePointLocalTop,
                        planeNormalLocalTop,
                        flipNormal: false,
                        weldEps: 5e-4f,
                        tolOnPlane: 2e-4f,
                        minLoopArea: 1e-5f);

                    if (!ok) Debug.LogWarning("Top cap: no section loops found.");
                }
                catch (System.Exception ex)
                {
                    Debug.LogWarning($"Top cap tessellation failed: {ex.Message} — proceeding without cap.");
                }
            }

            Destroy(top);

            if (topMesh != null)
            {
                var srcMat = target.GetComponentInChildren<Renderer>()?.sharedMaterial;
                wrappedTop = ctObjectManager.SpawnCTObjectChild(top.name, topMesh, target, srcMat);
                EnsureRenderableMaterial(wrappedTop);
                StartCoroutine(AssignConvexColliderSafely(wrappedTop, 0.001f));
            }
        }

        // --- BOTTOM ---
        GameObject bottom = hull.CreateLowerHull(mfObj);
        if (bottom != null)
        {
            CopyTransform(mf.transform, bottom.transform);
            bottom.name = target.name + "_Bottom";

            var bottomMFTemp = bottom.GetComponentInChildren<MeshFilter>();
            Mesh bottomMesh = bottomMFTemp != null ? Instantiate(bottomMFTemp.sharedMesh) : null;

            if (bottomMesh != null)
            {
                DropLastSubmeshIfAny(bottomMesh);

                var M_bot = bottomMFTemp.transform.worldToLocalMatrix * mfObj.transform.localToWorldMatrix;
                Vector3 planePointLocalBot = M_bot.MultiplyPoint3x4(localPoint);
                Vector3 planeNormalLocalBot = M_bot.MultiplyVector(localNormal).normalized;

                try
                {
                    StripTrianglesOnPlane(bottomMesh, planePointLocalBot, planeNormalLocalBot, 2e-4f);

                    bool ok = HoleAwareCapper.AddCapFromPlaneSection(
                        bottomMesh,
                        planePointLocalBot,
                        planeNormalLocalBot,
                        flipNormal: true,
                        weldEps: 5e-4f,
                        tolOnPlane: 2e-4f,
                        minLoopArea: 1e-5f);

                    if (!ok) Debug.LogWarning("Bottom cap: no section loops found.");
                }
                catch (System.Exception ex)
                {
                    Debug.LogWarning($"Bottom cap tessellation failed: {ex.Message} — proceeding without cap.");
                }
            }

            Destroy(bottom);

            if (bottomMesh != null)
            {
                var srcMat = target.GetComponentInChildren<Renderer>()?.sharedMaterial;
                wrappedBottom = ctObjectManager.SpawnCTObjectChild(bottom.name, bottomMesh, target, srcMat);
                EnsureRenderableMaterial(wrappedBottom);
                StartCoroutine(AssignConvexColliderSafely(wrappedBottom, 0.001f));
            }
        }

        // History + UI cleanup
        slicerHistory.AddRecord(target, wrappedTop, wrappedBottom);

        var row = target.GetComponent<CTRowHolder>();
        if (row != null && opacityUIManager != null && row.isOriginalObject == false)
        {
            opacityUIManager.DeleteSubRow(target.transform, row.uiSubMenu.transform);
        }

        // Hide original regardless of cap success on halves
        target.SetActive(false);
    }

    static void EnsureRenderableMaterial(GameObject go)
    {
        if (go == null) return;
        var rend = go.GetComponentInChildren<Renderer>();
        if (rend == null) return;

#if USING_URP
        var fallback = new Material(Shader.Find("Universal Render Pipeline/Lit"));
#else
        var fallback = new Material(Shader.Find("Standard"));
#endif
        var mats = rend.sharedMaterials;
        bool needsFix = (mats == null || mats.Length == 0);
        if (!needsFix)
        {
            foreach (var m in mats)
            {
                if (m == null || m.shader == null || m.shader.name.Contains("Hidden")) { needsFix = true; break; }
            }
        }
        if (needsFix) rend.sharedMaterial = fallback;
    }

    static void DropLastSubmeshIfAny(Mesh mesh)
    {
        if (mesh == null) return;
        int sc = mesh.subMeshCount;
        if (sc <= 1) return;

        var all = new List<int>(mesh.vertexCount * 3);
        for (int s = 0; s < sc - 1; s++)
        {
            var tris = mesh.GetTriangles(s);
            if (tris != null && tris.Length > 0) all.AddRange(tris);
        }
        mesh.subMeshCount = 1;
        mesh.SetTriangles(all, 0);
    }

    // Remove any triangles whose three vertices lie on the given plane (in mesh local space).
    static void StripTrianglesOnPlane(Mesh mesh, Vector3 planePointLocal, Vector3 planeNormalLocal, float tol = 1e-5f)
    {
        if (mesh == null) return;
        planeNormalLocal = planeNormalLocal.normalized;

        var verts = mesh.vertices;
        var tris  = mesh.triangles;
        if (verts == null || verts.Length == 0 || tris == null || tris.Length == 0) return;

        var keep = new List<int>(tris.Length);

        for (int t = 0; t < tris.Length; t += 3)
        {
            int i0 = tris[t], i1 = tris[t+1], i2 = tris[t+2];
            Vector3 p0 = verts[i0], p1 = verts[i1], p2 = verts[i2];

            float d0 = Vector3.Dot(p0 - planePointLocal, planeNormalLocal);
            float d1 = Vector3.Dot(p1 - planePointLocal, planeNormalLocal);
            float d2 = Vector3.Dot(p2 - planePointLocal, planeNormalLocal);

            bool coplanar =
                Mathf.Abs(d0) <= tol &&
                Mathf.Abs(d1) <= tol &&
                Mathf.Abs(d2) <= tol;

            if (!coplanar)
            {
                keep.Add(i0); keep.Add(i1); keep.Add(i2);
            }
        }

        // If we removed anything, write back clean triangles
        if (keep.Count != tris.Length)
        {
            mesh.triangles = keep.ToArray();
            mesh.RecalculateBounds();
        }
    }

    void CopyTransform(Transform source, Transform target)
    {
        if (source == null || target == null) return;
        target.position = source.position;
        target.rotation = source.rotation;
        target.localScale = source.lossyScale;
    }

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
            }
        }
        catch (System.Exception e)
        {
            Debug.LogWarning($"Mesh simplification failed during result retrieval: {e.Message}");
        }

        // Collider setup
        MeshCollider mc = wrapper.GetComponent<MeshCollider>();
        if (mc == null) mc = wrapper.AddComponent<MeshCollider>();

        mc.sharedMesh = null;
        mc.convex = true;
        mc.sharedMesh = simplifiedMesh;

        yield return null;

        // Recompute grab attach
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
