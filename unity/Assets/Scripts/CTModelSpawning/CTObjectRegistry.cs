// ======================= CTObjectRegistry.cs =======================
using UnityEngine;
using System.Collections.Generic;

// Manages ID assignment, object ancestry tracking, and path mapping for CT objects.
// Pure data management - no Unity-specific logic.
public class CTObjectRegistry
{
    // === IDs / Mappings ===
    private int nextID = 0;
    private readonly Dictionary<int, GameObject> idToObject = new();
    private readonly Dictionary<GameObject, int> objectToId = new(); // Reverse lookup for O(1) GetIdByObject
    private readonly Dictionary<int, List<GameObject>> idToChildren = new(); // also used as "root bucket"

    // Path/Folder bookkeeping (one canonical string per object)
    private readonly Dictionary<int, string> objectIdToPath = new();

    // Logical ancestry (no Transform parenting required)
    // parentOf[childId] = direct parent id, or -1 for a root
    private readonly Dictionary<int, int> parentOf = new();
    // rootOf[anyId] = root id for the group
    private readonly Dictionary<int, int> rootOf = new();

    // ======================================================================
    // ID MANAGEMENT
    // ======================================================================

    // Get or assign a unique ID for an object. Returns existing ID if already registered.
    public int EnsureId(GameObject obj)
    {
        if (objectToId.TryGetValue(obj, out int existingId))
            return existingId;
        
        int newId = nextID++;
        idToObject[newId] = obj;
        objectToId[obj] = newId;
        return newId;
    }

    // Get GameObject by ID. Returns null if ID doesn't exist.
    public GameObject GetObjectByID(int id)
        => idToObject.TryGetValue(id, out var obj) ? obj : null;

    // Get ID by GameObject. Returns -1 if object is not registered or is null.
    public int GetIdByObject(GameObject obj)
    {
        if (!obj) return -1;
        return objectToId.TryGetValue(obj, out int id) ? id : -1;
    }

    // ======================================================================
    // ANCESTRY MANAGEMENT
    // ======================================================================

    // Get the root ID for a given object ID. Returns the ID itself if it's a root.
    public int GetRootId(int id)
    {
        return rootOf.TryGetValue(id, out var rid) ? rid : id;
    }

    // Mark an object as a root (has no parent).
    public void SetAsRoot(int id)
    {
        parentOf[id] = -1;
        rootOf[id] = id;
    }

    // Establish parent-child relationship between two objects.
    // childId: ID of the child object
    // parentId: ID of the parent object, or -1 if child is a root
    // rootId: ID of the root object in this hierarchy
    public void SetParentChild(int childId, int parentId, int rootId)
    {
        parentOf[childId] = (parentId != -1) ? parentId : -1;
        rootOf[childId] = rootId;
    }

    // Add a child GameObject to a root's child list (used for tracking all descendants).
    public void AddChildToList(int key, GameObject child)
    {
        if (!idToChildren.TryGetValue(key, out var list))
            idToChildren[key] = list = new List<GameObject>();
        list.Add(child);
    }

    // Check if an object is a root (has no parent).
    public bool IsRoot(int id)
    {
        return parentOf.TryGetValue(id, out var pid) ? (pid == -1) : true;
    }

    // Get all descendant IDs that should be deleted when deleting an object.
    // For roots: returns root + all children. For non-roots: returns object + all its descendants.
    public List<int> GetDescendantsToDelete(int id)
    {
        var toDelete = new List<int>();
        bool isRoot = IsRoot(id);

        if (isRoot)
        {
            // Delete root and all its tracked children
            toDelete.Add(id);
            if (idToChildren.TryGetValue(id, out var allDescendants))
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
            // Delete this node and all its descendants (walk the tree)
            var queue = new Queue<int>();
            queue.Enqueue(id);

            while (queue.Count > 0)
            {
                int cur = queue.Dequeue();
                toDelete.Add(cur);

                // Find all direct children
                foreach (var kv in parentOf)
                {
                    if (kv.Value == cur) queue.Enqueue(kv.Key);
                }
            }
        }

        return toDelete;
    }

    // Remove an ID and all its mappings from the registry.
    public void RemoveId(int id)
    {
        if (idToObject.TryGetValue(id, out var go))
            objectToId.Remove(go);
        
        idToObject.Remove(id);
        parentOf.Remove(id);
        rootOf.Remove(id);
        idToChildren.Remove(id);
    }

    // ======================================================================
    // PATH / FOLDER BOOKKEEPING
    // ======================================================================

    // Bind a folder path to an object ID. Empty paths are ignored.
    public void BindCtPathToObject(int id, string path)
    {
        if (string.IsNullOrEmpty(path)) return;
        objectIdToPath[id] = path;
    }

    // Remove the path binding for an object ID.
    public void UnbindPathForId(int id)
    {
        objectIdToPath.Remove(id);
    }

    // Try to get the folder path for an object ID. Returns false if not found.
    public bool TryGetPathForId(int id, out string path)
    {
        return objectIdToPath.TryGetValue(id, out path);
    }
}

