// ======================= CTObjectManager.cs =======================
using UnityEngine;
using System.Collections.Generic;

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
    private readonly Dictionary<int, List<GameObject>> idToChildren = new(); // also used as "root bucket"

    // Path/Folder bookkeeping (one canonical string per object)
    private readonly Dictionary<int, string> objectIdToPath = new();
    private readonly Dictionary<string, int> pathRefCounts = new();

    // 🔽 NEW: logical ancestry (no Transform parenting required)
    // parentOf[childId] = direct parent id, or -1 for a root
    private readonly Dictionary<int, int> parentOf = new();
    // rootOf[anyId] = root id for the group
    private readonly Dictionary<int, int> rootOf = new();
    
    // === Group Centering ===
    // Track group parents for each folder path
    private readonly Dictionary<string, GameObject> folderToGroupParent = new();
    // Track combined bounds for each folder
    private readonly Dictionary<string, Bounds> folderToCombinedBounds = new();
    // Track objects in each folder group
    private readonly Dictionary<string, List<GameObject>> folderToObjects = new();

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

        // Create new group parent
        string folderName = System.IO.Path.GetFileName(folderPath);
        if (string.IsNullOrEmpty(folderName))
            folderName = "Unknown_Group";

        GameObject groupParent = new GameObject($"{folderName}_Group");
        groupParent.transform.SetParent(ctRootParent.transform, false);
        
        // Start at origin - we'll center it after objects are added
        groupParent.transform.position = Vector3.zero;

        folderToGroupParent[folderPath] = groupParent;
        folderToObjects[folderPath] = new List<GameObject>();
        folderToCombinedBounds[folderPath] = new Bounds(Vector3.zero, Vector3.zero);

        Debug.Log($"📦 Created group parent: {folderName}_Group");
        return groupParent;
    }

    /// <summary>
    /// Update group parent position based on combined bounds to align back-right corner with spawn position
    /// The back-right corner represents the back-right location of the bounding rectangle around all objects
    /// </summary>
    private void UpdateGroupParentPosition(string folderPath)
    {
        if (string.IsNullOrEmpty(folderPath) || !folderToGroupParent.TryGetValue(folderPath, out GameObject groupParent))
            return;

        if (!folderToObjects.TryGetValue(folderPath, out var objects) || objects.Count == 0)
            return;

        // Calculate combined bounds from all objects in the group (in world space)
        // This creates a bounding rectangle around all items in the folder
        Bounds combinedBounds = MeshBoundsCalculator.CalculateCombinedBoundsFromObjects(objects);
        
        if (combinedBounds.size == Vector3.zero)
            return;

        // Get target spawn position (this will be the back-right corner position)
        Vector3 targetPosition = groupSpawnPosition != null ? groupSpawnPosition.position : Vector3.zero;

        // Get the back-right corner of the combined bounds (in world space)
        // Back-right corner: max X (right), min Y (bottom), max Z (back)
        // This creates a bounding rectangle, and the back-right corner is the rightmost, bottommost, and backmost point
        Vector3 backRightCorner = MeshBoundsCalculator.GetBackRightCorner(combinedBounds);
        
        // Calculate how much we need to move the group so the back-right corner aligns with target
        // Since all objects are children of groupParent, moving the parent moves all children
        // The offset is simply the difference between target and current back-right corner position
        Vector3 offset = targetPosition - backRightCorner;
        
        // Update group parent position by the calculated offset
        // This moves all child objects with it, maintaining their relative positions
        groupParent.transform.position = groupParent.transform.position + offset;

        // Recalculate bounds after moving to verify the back-right corner is now at target
        combinedBounds = MeshBoundsCalculator.CalculateCombinedBoundsFromObjects(objects);
        folderToCombinedBounds[folderPath] = combinedBounds;
        
        // Log the result for debugging
        Vector3 finalBackRight = MeshBoundsCalculator.GetBackRightCorner(combinedBounds);
        Debug.Log($"📍 Updated group parent for {folderPath}: moved by {offset}, back-right corner = {finalBackRight}, target = {targetPosition}");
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
        
        GameObject obj = Instantiate(prefab, parent.transform);
        if (!string.IsNullOrEmpty(name)) obj.name = name;

        var mr = obj.GetComponentInChildren<Renderer>(true);
        if (mr && mr.sharedMaterial == null)
            MaterialManager.Instance?.ApplyMaterial(obj, obj.name);

        RegisterCTObject(obj, ctPathOrFolder);
        
        // Add to group tracking and update group position
        if (!string.IsNullOrEmpty(ctPathOrFolder))
        {
            folderToObjects[ctPathOrFolder].Add(obj);
            UpdateGroupParentPosition(ctPathOrFolder);
        }
        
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
        
        // Add to group tracking and update group position
        if (!string.IsNullOrEmpty(ctPathOrFolder))
        {
            folderToObjects[ctPathOrFolder].Add(obj);
            UpdateGroupParentPosition(ctPathOrFolder);
        }
        
        return GetIdByObject(obj);
    }

    // Mesh → child (logical child; Transform remains under root if you want)
    public GameObject SpawnCTObjectChild(string name, Mesh mesh, GameObject parent, Material[] mats)
    {
        GameObject obj = SpawnCTObjectInternal(name, mesh, parent, mats, true);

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
            obj.transform.localScale = Vector3.one;
        }
        else
        {
            obj.transform.localScale = parent.transform.localScale;
        }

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
        Debug.Log(objectIdToPath);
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
        if (!idToObject.ContainsValue(obj))
            idToObject.Add(nextID++, obj);
        return GetIdByObject(obj);
    }

    // ======================================================================
    // PATH / FOLDER BOOKKEEPING
    // ======================================================================

    private void BindCtPathToObject(int id, string path)
    {
        if (string.IsNullOrEmpty(path)) return;

        // If previously bound, decrement the old ref count
        if (objectIdToPath.TryGetValue(id, out var oldPath))
        {
            if (pathRefCounts.ContainsKey(oldPath))
            {
                pathRefCounts[oldPath] = Mathf.Max(0, pathRefCounts[oldPath] - 1);
                if (pathRefCounts[oldPath] == 0) pathRefCounts.Remove(oldPath);
            }
        }

        objectIdToPath[id] = path;

        if (!pathRefCounts.ContainsKey(path))
            pathRefCounts[path] = 0;

        pathRefCounts[path]++;
    }

    public string GetCtPathForObject(int id)
        => objectIdToPath.TryGetValue(id, out var p) ? p : null;

    public int GetCtPathRefCount(string pathOrFolder)
    {
        string key = pathOrFolder;
        return pathRefCounts.TryGetValue(key, out var n) ? n : 0;
    }

    public IReadOnlyList<int> GetObjectIdsForPath(string pathOrFolder)
    {
        string key = pathOrFolder;
        var list = new List<int>();
        foreach (var kv in objectIdToPath)
            if (kv.Value == key) list.Add(kv.Key);
        return list;
    }

    // ======================================================================
    // REMOVE
    // ======================================================================

    private void UnbindPathForId(int id)
    {
        if (objectIdToPath.TryGetValue(id, out string previous))
        {
            objectIdToPath.Remove(id);
            if (pathRefCounts.ContainsKey(previous))
            {
                pathRefCounts[previous] = Mathf.Max(0, pathRefCounts[previous] - 1);
                if (pathRefCounts[previous] == 0) pathRefCounts.Remove(previous);
            }
        }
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

            if (idToObject.TryGetValue(cur, out var go) && go)
            {
                InternalDeleteObject(go);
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
    /// </summary>
    private void CleanupGroupParent(string folderPath)
    {
        if (string.IsNullOrEmpty(folderPath) || !folderToObjects.TryGetValue(folderPath, out var objects))
            return;

        // Remove null entries from the list
        objects.RemoveAll(obj => obj == null);

        if (objects.Count == 0)
        {
            // Last object removed - delete group parent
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
            folderToCombinedBounds.Remove(folderPath);
        }
        else
        {
            // Objects remain - recalculate group position
            UpdateGroupParentPosition(folderPath);
        }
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
        foreach (var kv in idToObject) if (kv.Value == obj) return kv.Key;
        return -1;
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
