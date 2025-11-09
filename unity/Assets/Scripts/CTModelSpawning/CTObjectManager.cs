// ======================= CTObjectManager.cs =======================
using UnityEngine;
using System.Collections.Generic;

// Main coordinator/facade for CT object management.
// Orchestrates registry, group management, spawning, and lifecycle.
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

    // Component instances
    private CTObjectRegistry registry;
    private CTGroupManager groupManager;
    private CTObjectSpawner spawner;

    private void Awake()
    {
        if (Instance == null) Instance = this;
        else { Destroy(gameObject); return; }

        if (!ctRootParent)
            Debug.LogError("CTObjectManager: ctRootParent is not assigned.");

        // Initialize components
        registry = new CTObjectRegistry();
        groupManager = new CTGroupManager(ctRootParent, groupSpawnPosition, ctObjectBasePrefab, registry);
        spawner = new CTObjectSpawner(ctObjectBasePrefab, ctRootParent);
    }

    // Spawn a CT object from a prefab. Returns the object ID, or -1 if prefab is null.
    public int SpawnCTPrefab(GameObject prefab, string name, string ctPathOrFolder)
    {
        if (!prefab) return -1;

        GameObject parent = groupManager.GetOrCreateGroupParent(ctPathOrFolder);
        GameObject obj = spawner.SpawnPrefab(prefab, name, parent);

        // Register the spawned object and add it to the group
        RegisterCTObject(obj, ctPathOrFolder);
        groupManager.AddObjectToFolderGroup(obj, ctPathOrFolder);
        return registry.GetIdByObject(obj);
    }

    // Spawn a CT object from a mesh. Returns the object ID.
    public int SpawnCTObject(string name, Mesh mesh, Material mat, string ctPathOrFolder)
    {
        Material[] mats = (mat != null) ? new[] { mat } : null;
        GameObject parent = groupManager.GetOrCreateGroupParent(ctPathOrFolder);
        GameObject obj = spawner.SpawnCTObjectInternal(name, mesh, parent, mats, false);

        RegisterCTObject(obj, ctPathOrFolder);
        groupManager.AddObjectToFolderGroup(obj, ctPathOrFolder);
        return registry.GetIdByObject(obj);
    }

    // Spawn a child CT object (e.g., from slicing). Child is placed under the same group parent as its parent,
    // but matches the parent's scale, position, and rotation. Returns the spawned GameObject.
    public GameObject SpawnCTObjectChild(string name, Mesh mesh, GameObject parent, Material[] mats)
    {
        // Get the group parent for the parent object (where child should be placed)
        GameObject groupParent = groupManager.GetGroupParentForObject(parent);
        Vector3 parentLocalScale = parent.transform.localScale;
        
        // Spawn as child (no collider, scale handled separately)
        GameObject obj = spawner.SpawnCTObjectInternal(name, mesh, groupParent, mats, true);
        obj.transform.localScale = parentLocalScale;
        obj.transform.position = parent.transform.position;
        obj.transform.rotation = parent.transform.rotation;

        // Register child relationship
        int parentId = registry.GetIdByObject(parent);
        if (parentId != -1)
            registry.AddChildToList(parentId, obj);

        registry.TryGetPathForId(parentId, out string parentPath);
        RegisterCTObjectChild(obj, parent, parentPath);
        return obj;
    }

    // Register a root CT object. Sets up ID, path binding, UI, heartbeat, and materials.
    public void RegisterCTObject(GameObject obj, string ctPathOrFolder)
    {
        int id = registry.EnsureId(obj);
        registry.BindCtPathToObject(id, ctPathOrFolder);
        registry.SetAsRoot(id);

        // Setup UI row for original object
        var holder = obj.GetComponent<CTRowHolder>() ?? obj.AddComponent<CTRowHolder>();
        holder.isOriginalObject = true;
        holder.uiSubMenu = opacityUIManager ? opacityUIManager.CreateOriginalRow(obj.transform) : null;

        // Attach heartbeat and register with material manager
        heartBeatController?.AttachOrConfigure(obj);
        materialManager?.RegisterObject(obj, ctPathOrFolder);
    }

    // Register a child CT object. Establishes parent-child relationship and sets up UI as a sub-row.
    public void RegisterCTObjectChild(GameObject obj, GameObject parent, string ctPathOrFolder)
    {
        int id = registry.EnsureId(obj);
        int parentId = registry.GetIdByObject(parent);
        int rootId = (parentId != -1) ? registry.GetRootId(parentId) : id;

        // Setup ancestry tracking
        registry.SetParentChild(id, parentId, rootId);
        registry.AddChildToList(rootId, obj);
        registry.BindCtPathToObject(id, ctPathOrFolder);

        // Setup UI as sub-row under parent's menu
        var holder = obj.GetComponent<CTRowHolder>() ?? obj.AddComponent<CTRowHolder>();
        holder.isOriginalObject = false;

        var parentHolder = parent ? parent.GetComponent<CTRowHolder>() : null;
        holder.uiSubMenu = parentHolder ? parentHolder.uiSubMenu : null;

        if (opacityUIManager && holder.uiSubMenu)
            opacityUIManager.CreateSubRow(obj.transform, holder.uiSubMenu.transform);

        // Attach heartbeat with inheritance and register with material manager
        heartBeatController?.AttachChildWithInheritance(obj, parent);
        materialManager?.RegisterObject(obj, ctPathOrFolder);
    }

    // Remove a CT object by ID. Also removes all descendants and cleans up group tracking.
    public void RemoveCTObject(int id)
    {
        GameObject obj = registry.GetObjectByID(id);
        if (!obj)
        {
            Debug.LogWarning($"⚠️ Tried to delete invalid/missing ID: {id}");
            return;
        }

        registry.TryGetPathForId(id, out string folderPath);
        List<int> toDelete = registry.GetDescendantsToDelete(id);

        // Remove from group tracking before deletion
        if (!string.IsNullOrEmpty(folderPath))
        {
            var objsToRemove = new List<GameObject>();
            foreach (int cur in toDelete)
            {
                GameObject go = registry.GetObjectByID(cur);
                if (go) objsToRemove.Add(go);
            }
            groupManager.RemoveObjectsFromGroup(objsToRemove, folderPath);
        }

        // Delete all objects and clean up registry
        foreach (int cur in toDelete)
        {
            registry.UnbindPathForId(cur);
            GameObject go = registry.GetObjectByID(cur);
            if (go) InternalDeleteObject(go);
            registry.RemoveId(cur);
        }

        // Clean up group parent if folder is now empty
        if (!string.IsNullOrEmpty(folderPath))
            groupManager.CleanupGroupParent(folderPath);
    }

    // Internal deletion: unregister from managers, clean up UI, destroy GameObject.
    private void InternalDeleteObject(GameObject obj)
    {
        if (!obj) return;

        materialManager?.UnregisterObject(obj);

        var holder = obj.GetComponent<CTRowHolder>();
        if (holder && opacityUIManager)
        {
            if (holder.isOriginalObject)
                opacityUIManager.DeleteOriginalRow(obj.transform);
            // Sub-row deletion handled by UI if needed
        }

        Destroy(obj);
    }

    // Get GameObject by ID. Returns null if ID doesn't exist.
    public GameObject GetObjectByID(int id)
        => registry.GetObjectByID(id);

    // Get ID by GameObject. Returns -1 if object is not registered.
    public int GetIdByObject(GameObject obj)
        => registry.GetIdByObject(obj);
}
