// ======================= CTObjectManager.cs =======================
using UnityEngine;
using System.Collections.Generic;
using System.IO;
using Dummiesman;

public class CTObjectManager : MonoBehaviour
{
    public static CTObjectManager Instance;

    [Header("Prefabs")]
    public GameObject ctObjectBasePrefab;

    [Header("Managers")]
    public OpacityUIManager opacityUIManager;
    public MaterialManager materialManager;
    public HeartBeatController heartBeatController;

    [Header("Parents")]
    public GameObject ctRootParent;
    
    [Header("Group Centering")]
    public Transform groupSpawnPosition; // Configurable spawn position for groups (defaults to origin if null)

    // === IDs / Mappings ===
    private int nextID = 0;
    private readonly Dictionary<int, GameObject> idToObject = new();
    private readonly Dictionary<GameObject, int> objectToId = new(); // Reverse lookup for O(1) GetIdByObject
    private readonly Dictionary<int, List<GameObject>> idToChildren = new(); // also used as "root bucket"

    // Path/Folder bookkeeping (one canonical string per object)
    private readonly Dictionary<int, string> objectIdToPath = new();

    // 🔽 NEW: logical ancestry (no Transform parenting required)
    // parentOf[childId] = direct parent id, or -1 for a root
    private readonly Dictionary<int, int> parentOf = new();
    // rootOf[anyId] = root id for the group
    private readonly Dictionary<int, int> rootOf = new();
    
    // === Group Centering ===
    // Track group parents for each folder path
    private readonly Dictionary<string, GameObject> folderToGroupParent = new();
    // Track objects in each folder group
    private readonly Dictionary<string, List<GameObject>> folderToObjects = new();
    // Track if bounds have been computed for each folder (to avoid recomputation)
    private readonly HashSet<string> folderBoundsComputed = new();

    private void Awake()
    {
        if (Instance == null) Instance = this;
        else { Destroy(gameObject); return; }

        if (!ctRootParent)
            Debug.LogError("CTObjectManager: ctRootParent is not assigned.");
    }

    // ======================================================================
    // GROUP PARENT MANAGEMENT
    // ======================================================================

    /// <summary>
    /// Get or create a group parent GameObject for a folder path
    /// On first creation, calculates bounds from ALL files in folder and sets position ONCE
    /// Position is NEVER updated after initialization
    /// </summary>
    private GameObject GetOrCreateGroupParent(string folderPath)
    {
        if (string.IsNullOrEmpty(folderPath))
        {
            return ctRootParent;
        }

        // Check if group parent already exists
        if (folderToGroupParent.TryGetValue(folderPath, out GameObject existingParent))
        {
            if (existingParent != null)
                return existingParent;
            else
                folderToGroupParent.Remove(folderPath);
        }

        // Create new group parent - start at origin temporarily
        string folderName = System.IO.Path.GetFileName(folderPath);
        if (string.IsNullOrEmpty(folderName))
            folderName = "Unknown_Group";

        GameObject groupParent = new GameObject($"{folderName}_Group");
        groupParent.transform.SetParent(ctRootParent.transform, false);
        groupParent.transform.localScale = Vector3.one; // Ensure group parent has uniform scale
        
        // Initialize folder tracking
        folderToGroupParent[folderPath] = groupParent;
        folderToObjects[folderPath] = new List<GameObject>();

        // Calculate bounds from ALL files in folder and set position ONCE
        // This happens BEFORE any objects are spawned, so position is set correctly from the start
        if (!folderBoundsComputed.Contains(folderPath))
        {
            InitializeGroupParentPosition(folderPath, groupParent);
        }

        Debug.Log($"📦 Created group parent: {folderName}_Group at position {groupParent.transform.position}");
        return groupParent;
    }

    /// <summary>
    /// Get the group parent GameObject for a given object (if it has a folder path)
    /// </summary>
    private GameObject GetGroupParentForObject(GameObject obj)
    {
        int objId = GetIdByObject(obj);
        if (objId == -1) return ctRootParent;

        if (objectIdToPath.TryGetValue(objId, out string folderPath) && !string.IsNullOrEmpty(folderPath))
        {
            if (folderToGroupParent.TryGetValue(folderPath, out GameObject groupParent))
                return groupParent;
        }

        return ctRootParent;
    }


    /// <summary>
    /// Initialize group parent position based on bounds from ALL files in folder
    /// Simple: Calculate where objects are, find where they should be, move parent
    /// </summary>
    private void InitializeGroupParentPosition(string folderPath, GameObject groupParent)
    {
        if (string.IsNullOrEmpty(folderPath) || groupParent == null)
            return;

        if (folderBoundsComputed.Contains(folderPath))
            return;

        // Calculate bounds from ALL files/prefabs (group parent is currently at origin)
        Bounds combinedBounds = CalculateBoundsFromAllFilesInFolder(folderPath, groupParent);
        
        // If no .obj files found, bounds will be zero - we'll calculate from first spawned object instead
        if (combinedBounds.size == Vector3.zero)
        {
            Debug.Log($"📦 No .obj files in {folderPath}, will calculate bounds from first spawned object");
            // Don't mark as computed yet - we'll compute when first object is spawned
            return;
        }

        // Set position based on calculated bounds
        SetGroupParentPositionFromBounds(groupParent, combinedBounds, folderPath);
        folderBoundsComputed.Add(folderPath);
    }

    /// <summary>
    /// Set group parent position based on calculated bounds
    /// </summary>
    private void SetGroupParentPositionFromBounds(GameObject groupParent, Bounds bounds, string folderPath)
    {
        // Where we want the back-right corner to be (world space)
        Vector3 targetPos = groupSpawnPosition != null ? groupSpawnPosition.position : Vector3.zero;
        
        // Where the back-right corner currently is (world space)
        Vector3 currentCorner = MeshBoundsCalculator.GetBackRightCorner(bounds);
        
        // How much to move the group parent in world space
        Vector3 worldOffset = targetPos - currentCorner;
        
        // Convert world offset to local offset relative to ctRootParent
        Vector3 currentWorldPos = groupParent.transform.position;
        Vector3 newWorldPos = currentWorldPos + worldOffset;
        
        // Convert to local position relative to parent
        if (groupParent.transform.parent != null)
        {
            groupParent.transform.localPosition = groupParent.transform.parent.InverseTransformPoint(newWorldPos);
        }
        else
        {
            groupParent.transform.position = newWorldPos;
        }
        
        Debug.Log($"✅ {Path.GetFileName(folderPath)}: corner at {currentCorner}, target {targetPos}, moved parent by {worldOffset} to worldPos {groupParent.transform.position}, localPos {groupParent.transform.localPosition}");
    }

    /// <summary>
    /// Calculate combined bounds from all .obj files and prefabs in a folder
    /// Simple: Load each file/prefab, create temp object, get bounds, combine them
    /// </summary>
    private Bounds CalculateBoundsFromAllFilesInFolder(string folderPath, GameObject groupParent)
    {
        List<GameObject> tempObjects = new List<GameObject>();

        // First, try .obj files
        if (Directory.Exists(folderPath))
        {
            string[] objFiles = Directory.GetFiles(folderPath, "*.obj");
            foreach (string objFile in objFiles)
            {
                try
                {
                    GameObject loaded = new OBJLoader().Load(objFile);
                    if (loaded == null) continue;

                    MeshFilter mf = loaded.GetComponentInChildren<MeshFilter>();
                    if (mf == null || mf.sharedMesh == null)
                    {
                        Destroy(loaded);
                        continue;
                    }

                    // Create temp object same way as SpawnCTObjectInternal
                    GameObject tempObj = Instantiate(ctObjectBasePrefab, groupParent.transform);
                    tempObj.transform.localPosition = Vector3.zero;
                    tempObj.transform.localRotation = Quaternion.identity;
                    tempObj.transform.localScale = Vector3.one;

                    Transform renderChild = GetOrCreateImmediateChild(tempObj.transform, "RenderChild");
                    MeshFilter tempMf = renderChild.gameObject.AddComponent<MeshFilter>();
                    MeshRenderer tempMr = renderChild.gameObject.AddComponent<MeshRenderer>();
                    tempMf.sharedMesh = mf.sharedMesh;
                    tempMr.enabled = true;

                    tempObjects.Add(tempObj);
                    Destroy(loaded);
                }
                catch (System.Exception e)
                {
                    Debug.LogWarning($"⚠️ Failed to load {objFile}: {e.Message}");
                }
            }
        }

        // Also try to get prefabs from OrganLibraryManager (for prefab-only folders or mixed)
        // Note: We include prefabs even if .obj files exist, in case folder has both
        tempObjects.AddRange(CalculateBoundsFromPrefabs(folderPath, groupParent));

        if (tempObjects.Count == 0)
            return new Bounds(Vector3.zero, Vector3.zero);

        // Get combined bounds in world space
        Bounds bounds = MeshBoundsCalculator.CalculateCombinedBoundsFromObjects(tempObjects);

        // Cleanup
        foreach (GameObject obj in tempObjects)
            if (obj != null) Destroy(obj);

        return bounds;
    }

    /// <summary>
    /// Calculate bounds from prefabs in OrganLibraryManager for a given folder/group name
    /// </summary>
    private List<GameObject> CalculateBoundsFromPrefabs(string folderPath, GameObject groupParent)
    {
        List<GameObject> tempObjects = new List<GameObject>();
        
        // Try to find OrganLibraryManager and get prefabs for this folder
        OrganLibraryManager libManager = FindObjectOfType<OrganLibraryManager>();
        if (libManager == null) return tempObjects;

        // Get the organ name from folder path (folder path might be the organ name for prefabs)
        string organName = Path.GetFileName(folderPath);
        if (string.IsNullOrEmpty(organName))
            organName = folderPath;

        // Check all libraries for this organ group
        OrganLibraryData[] libraries = { libManager.uploadedLibrary, libManager.preloadedLibrary, libManager.highResLibrary };
        
        foreach (var library in libraries)
        {
            if (library == null || library.organs == null) continue;
            
            foreach (var organGroup in library.organs)
            {
                // Match by organ name (exact match) or if folder path ends with organ name
                bool nameMatches = organGroup.organName == organName;
                bool pathMatches = !string.IsNullOrEmpty(folderPath) && 
                                  (folderPath.EndsWith(organGroup.organName) || 
                                   folderPath.Replace("\\", "/").EndsWith(organGroup.organName));
                
                if (!nameMatches && !pathMatches)
                    continue;

                // Create temp objects from all prefabs in this group
                foreach (var part in organGroup.parts)
                {
                    if (part.organPartPrefab == null) continue;

                    try
                    {
                        // Instantiate prefab same way as SpawnCTPrefab (preserves original transforms)
                        GameObject tempPrefab = Instantiate(part.organPartPrefab, groupParent.transform);
                        tempPrefab.name = "TempBounds_" + part.organPartName;
                        tempObjects.Add(tempPrefab);
                    }
                    catch (System.Exception e)
                    {
                        Debug.LogWarning($"⚠️ Failed to instantiate prefab {part.organPartName}: {e.Message}");
                    }
                }
                
                // Found the group, no need to check other libraries
                if (tempObjects.Count > 0)
                    break;
            }
            
            if (tempObjects.Count > 0)
                break;
        }

        return tempObjects;
    }

    /// <summary>
    /// Add an object to folder group tracking
    /// If bounds weren't computed yet (no .obj files), calculate from spawned objects
    /// </summary>
    private void AddObjectToFolderGroup(GameObject obj, string folderPath)
    {
        if (string.IsNullOrEmpty(folderPath) || !folderToObjects.TryGetValue(folderPath, out var objects))
            return;
        
        objects.Add(obj);
        
        // If bounds weren't computed (no .obj files), calculate from spawned objects
        if (!folderBoundsComputed.Contains(folderPath) && folderToGroupParent.TryGetValue(folderPath, out GameObject groupParent))
        {
            // Calculate bounds from all currently spawned objects
            Bounds combinedBounds = MeshBoundsCalculator.CalculateCombinedBoundsFromObjects(objects);
            
            if (combinedBounds.size != Vector3.zero)
            {
                SetGroupParentPositionFromBounds(groupParent, combinedBounds, folderPath);
                folderBoundsComputed.Add(folderPath);
                Debug.Log($"✅ Calculated bounds from {objects.Count} spawned objects for {folderPath}");
            }
        }
    }

    // ======================================================================
    // SPAWN HELPERS (overloads accept an optional ctPathOrFolder)
    // ======================================================================

    // Prefab (with explicit path or folder)
    public int SpawnCTPrefab(GameObject prefab, string name, string ctPathOrFolder)
    {
        if (!prefab) return -1;

        // Get or create group parent for this folder
        GameObject parent = GetOrCreateGroupParent(ctPathOrFolder);
        
        // Instantiate prefab - Unity will preserve the prefab's original local scale
        // The CT_Model's 0.02 scale is intentional and will affect all objects uniformly
        GameObject obj = Instantiate(prefab, parent.transform);
        if (!string.IsNullOrEmpty(name)) obj.name = name;
        
        // Prefab keeps its original scale from the asset (no compensation needed)
        // The 0.02 scale from CT_Model parent will apply naturally to keep objects small

        var mr = obj.GetComponentInChildren<Renderer>(true);
        if (mr && mr.sharedMaterial == null)
            MaterialManager.Instance?.ApplyMaterial(obj, obj.name);

        RegisterCTObject(obj, ctPathOrFolder);
        AddObjectToFolderGroup(obj, ctPathOrFolder);
        return GetIdByObject(obj);
    }

    // Mesh → root (with explicit path or folder)
    public int SpawnCTObject(string name, Mesh mesh, Material mat, string ctPathOrFolder)
    {
        Material[] mats = (mat != null) ? new[] { mat } : null;
        
        // Get or create group parent for this folder
        GameObject parent = GetOrCreateGroupParent(ctPathOrFolder);
        
        GameObject obj = SpawnCTObjectInternal(name, mesh, parent, mats, false);

        RegisterCTObject(obj, ctPathOrFolder);
        AddObjectToFolderGroup(obj, ctPathOrFolder);
        return GetIdByObject(obj);
    }

    // Mesh → child (logical child; placed under group parent, not under target)
    public GameObject SpawnCTObjectChild(string name, Mesh mesh, GameObject parent, Material[] mats)
    {
        // Get the group parent for this object's folder path (where it should be placed)
        GameObject groupParent = GetGroupParentForObject(parent);
        
        // Get parent's LOCAL scale (not world scale) - this is what we want to match
        // Both parent and child are under the same hierarchy (CT_Model with 0.02 scale),
        // so using local scale ensures they appear the same size
        Vector3 parentLocalScale = parent.transform.localScale;
        
        // Spawn under group parent
        GameObject obj = SpawnCTObjectInternal(name, mesh, groupParent, mats, true);
        
        // Match the parent's local scale so the sliced piece appears the same size
        // Both objects are in the same hierarchy, so local scale matching = same visual size
        obj.transform.localScale = parentLocalScale;
        
        // Preserve world position and rotation from parent
        obj.transform.position = parent.transform.position;
        obj.transform.rotation = parent.transform.rotation;

        int parentId = GetIdByObject(parent);
        if (parentId != -1)
        {
            // keep immediate child list if you want it
            AddChildToList(idToChildren, parentId, obj);
        }

        // Register as child with same path as parent
        objectIdToPath.TryGetValue(parentId, out var parentPath);
        RegisterCTObjectChild(obj, parent, parentPath);
        return obj;
    }

    private GameObject SpawnCTObjectInternal(string name, Mesh mesh, GameObject parent, Material[] mats, bool isChild)
    {
        if (!parent) parent = ctRootParent;

        // Instantiate as child of the provided parent (group parent or ctRootParent)
        GameObject obj = Instantiate(
            ctObjectBasePrefab,
            parent.transform.position,
            parent.transform.rotation,
            parent.transform
        );
        obj.name = name;

        // Ensure RenderChild + Components
        Transform renderChild = GetOrCreateImmediateChild(obj.transform, "RenderChild");
        var mf = Ensure<MeshFilter>(renderChild.gameObject);
        var mr = Ensure<MeshRenderer>(renderChild.gameObject);

        // Assign mesh
        mf.sharedMesh = mesh;

        // Materials
        if (mats != null && mats.Length > 0)
        {
            int subCount = Mathf.Max(1, mf.sharedMesh ? mf.sharedMesh.subMeshCount : 1);
            mr.sharedMaterials = Fit(mats, subCount);
        }
        else if (mr.sharedMaterial == null)
        {
            MaterialManager.Instance?.ApplyMaterial(obj, obj.name);
        }

        // Collider for roots (optional)
        if (!isChild)
        {
            var mc = obj.GetComponent<MeshCollider>() ?? obj.AddComponent<MeshCollider>();
            mc.sharedMesh = mf.sharedMesh;
            // Root objects have scale 1,1,1 - the CT_Model's 0.02 scale will apply naturally
            obj.transform.localScale = Vector3.one;
        }
        // For children, scale is handled by SpawnCTObjectChild to match parent's local scale
        // Don't set scale here - it will be set after instantiation in SpawnCTObjectChild

        return obj;
    }

    private static Material[] Fit(Material[] src, int subMeshCount)
    {
        var dst = new Material[subMeshCount];
        for (int i = 0; i < subMeshCount; i++)
            dst[i] = src[Mathf.Min(i, src.Length - 1)];
        return dst;
    }

    // ======================================================================
    // REGISTRATION (bind only if a non-empty path is provided)
    // ======================================================================

    public void RegisterCTObject(GameObject obj, string ctPathOrFolder)
    {
        int id = EnsureId(obj);
        BindCtPathToObject(id, ctPathOrFolder);

        // mark as root in logical ancestry
        parentOf[id] = -1;
        rootOf[id]   = id;

        // UI row (original/root object)
        var holder = obj.GetComponent<CTRowHolder>() ?? obj.AddComponent<CTRowHolder>();
        holder.isOriginalObject = true;
        holder.uiSubMenu = opacityUIManager ? opacityUIManager.CreateOriginalRow(obj.transform) : null;

        heartBeatController?.AttachOrConfigure(obj);
        materialManager?.RegisterObject(obj, objectIdToPath[id]);
    }

    public void RegisterCTObjectChild(GameObject obj, GameObject parent, string ctPathOrFolder)
    {
        int id = EnsureId(obj);

        int parentId = GetIdByObject(parent);
        int rootId   = (parentId != -1) ? GetRootId(parentId) : id; // fall back to self if needed

        // inherit ancestry
        parentOf[id] = (parentId != -1) ? parentId : -1;
        rootOf[id]   = rootId;

        // bucket this descendant under the ORIGINAL root
        AddChildToList(idToChildren, rootId, obj);

        // path binding
        BindCtPathToObject(id, ctPathOrFolder);

        // UI wiring
        var holder = obj.GetComponent<CTRowHolder>() ?? obj.AddComponent<CTRowHolder>();
        holder.isOriginalObject = false;

        var parentHolder = parent ? parent.GetComponent<CTRowHolder>() : null;
        holder.uiSubMenu = parentHolder ? parentHolder.uiSubMenu : null;

        if (opacityUIManager && holder.uiSubMenu)
            opacityUIManager.CreateSubRow(obj.transform, holder.uiSubMenu.transform);

        heartBeatController?.AttachChildWithInheritance(obj, parent);
        materialManager?.RegisterObject(obj, objectIdToPath[id]);
    }

    private int EnsureId(GameObject obj)
    {
        if (objectToId.TryGetValue(obj, out int existingId))
            return existingId;
        
        int newId = nextID++;
        idToObject[newId] = obj;
        objectToId[obj] = newId;
        return newId;
    }

    // ======================================================================
    // PATH / FOLDER BOOKKEEPING
    // ======================================================================

    private void BindCtPathToObject(int id, string path)
    {
        if (string.IsNullOrEmpty(path)) return;
        objectIdToPath[id] = path;
    }


    // ======================================================================
    // REMOVE
    // ======================================================================

    private void UnbindPathForId(int id)
    {
        objectIdToPath.Remove(id);
    }

    public void RemoveCTObject(int id)
    {
        if (!idToObject.TryGetValue(id, out GameObject obj) || !obj)
        {
            Debug.LogWarning($"⚠️ Tried to delete invalid/missing ID: {id}");
            return;
        }

        // Get folder path before deletion for group cleanup
        string folderPath = objectIdToPath.TryGetValue(id, out var path) ? path : null;

        bool isRoot = parentOf.TryGetValue(id, out var pid) ? (pid == -1) : true;

        // Collect all IDs to delete
        var toDelete = new List<int>();

        if (isRoot)
        {
            // delete every member in this root bucket
            int rootId = id;
            toDelete.Add(rootId);

            if (idToChildren.TryGetValue(rootId, out var allDescendants))
            {
                foreach (var go in allDescendants)
                {
                    int cid = GetIdByObject(go);
                    if (cid != -1) toDelete.Add(cid);
                }
            }
        }
        else
        {
            // delete the node + any descendants (walk parent links)
            var queue = new Queue<int>();
            queue.Enqueue(id);

            while (queue.Count > 0)
            {
                int cur = queue.Dequeue();
                toDelete.Add(cur);

                // find direct children by parentOf
                foreach (var kv in parentOf)
                {
                    if (kv.Value == cur) queue.Enqueue(kv.Key);
                }
            }
        }

        // Remove objects from group tracking before deletion
        if (!string.IsNullOrEmpty(folderPath) && folderToObjects.TryGetValue(folderPath, out var objects))
        {
            foreach (int cur in toDelete)
            {
                if (idToObject.TryGetValue(cur, out var go) && go)
                {
                    objects.Remove(go);
                }
            }
        }

        // Bottom-up cleanup (objects before maps is fine since we hold their ids)
        foreach (int cur in toDelete)
        {
            // unbind path
            UnbindPathForId(cur);

            // Get GameObject once for deletion and reverse dictionary cleanup
            if (idToObject.TryGetValue(cur, out var go) && go)
            {
                InternalDeleteObject(go);
                objectToId.Remove(go);
            }

            idToObject.Remove(cur);
            parentOf.Remove(cur);
            rootOf.Remove(cur);
            idToChildren.Remove(cur); // remove any bucket keyed by this id
        }

        // Also prune the root's bucket if we deleted a root (safe even if not present)
        idToChildren.Remove(id);

        // Handle group cleanup after objects are deleted
        if (!string.IsNullOrEmpty(folderPath))
        {
            CleanupGroupParent(folderPath);
        }
    }

    /// <summary>
    /// Clean up group parent after objects are removed
    /// Bounds are not recomputed after initial calculation (as per requirement)
    /// </summary>
    private void CleanupGroupParent(string folderPath)
    {
        if (string.IsNullOrEmpty(folderPath) || !folderToObjects.TryGetValue(folderPath, out var objects))
            return;

        // Remove null entries from the list
        objects.RemoveAll(obj => obj == null);

        if (objects.Count == 0)
        {
            // Last object removed - delete group parent and clear bounds computation flag
            if (folderToGroupParent.TryGetValue(folderPath, out GameObject groupParent))
            {
                if (groupParent != null)
                {
                    Debug.Log($"🗑️ Deleting empty group parent: {groupParent.name}");
                    Destroy(groupParent);
                }
                folderToGroupParent.Remove(folderPath);
            }
            folderToObjects.Remove(folderPath);
            // Clear the bounds computed flag so bounds can be recomputed if objects are added again
            folderBoundsComputed.Remove(folderPath);
        }
        // Note: We don't recompute bounds when objects remain - bounds are computed once and cached
    }

    private void InternalDeleteObject(GameObject obj)
    {
        if (!obj) return;

        materialManager?.UnregisterObject(obj);

        var holder = obj.GetComponent<CTRowHolder>();
        if (holder && opacityUIManager)
        {
            if (holder.isOriginalObject)
                opacityUIManager.DeleteOriginalRow(obj.transform);
            // (Sub-row deletion handled by your UI if needed)
        }

        Destroy(obj);
    }

    // ======================================================================
    // UTILS
    // ======================================================================

    public GameObject GetObjectByID(int id)
        => idToObject.TryGetValue(id, out var obj) ? obj : null;

    public int GetIdByObject(GameObject obj)
    {
        if (!obj) return -1;
        return objectToId.TryGetValue(obj, out int id) ? id : -1;
    }

    private static Transform GetOrCreateImmediateChild(Transform parent, string childName)
    {
        Transform found = null;
        for (int i = 0; i < parent.childCount; i++)
        {
            var c = parent.GetChild(i);
            if (c.name == childName) { found = c; break; }
        }

        if (!found)
        {
            var go = new GameObject(childName);
            go.transform.SetParent(parent, false);
            found = go.transform;
        }
        return found;
    }

    private static T Ensure<T>(GameObject go) where T : Component
    {
        if (!go.TryGetComponent<T>(out var comp))
            comp = go.AddComponent<T>();
        return comp;
    }

    // ---- NEW small helpers ----
    private int GetRootId(int id)
    {
        return rootOf.TryGetValue(id, out var rid) ? rid : id;
    }

    private static void AddChildToList(Dictionary<int, List<GameObject>> map, int key, GameObject child)
    {
        if (!map.TryGetValue(key, out var list))
            map[key] = list = new List<GameObject>();
        list.Add(child);
    }
}
