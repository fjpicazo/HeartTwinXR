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

    // === IDs / Mappings ===
    private int nextID = 0;
    private readonly Dictionary<int, GameObject> idToObject = new();
    private readonly Dictionary<int, List<GameObject>> idToChildren = new();

    // Path/Folder bookkeeping (one canonical string per object)
    private readonly Dictionary<int, string> objectIdToPath = new();
    private readonly Dictionary<string, int> pathRefCounts = new();

    private void Awake()
    {
        if (Instance == null) Instance = this;
        else { Destroy(gameObject); return; }

        if (!ctRootParent)
            Debug.LogError("CTObjectManager: ctRootParent is not assigned.");
    }

    // ======================================================================
    // SPAWN HELPERS (overloads accept an optional ctPathOrFolder)
    // ======================================================================

    // Prefab (with explicit path or folder)
    public int SpawnCTPrefab(GameObject prefab, string name, string ctPathOrFolder)
    {
        if (!prefab) return -1;

        GameObject obj = Instantiate(prefab, ctRootParent.transform);
        if (!string.IsNullOrEmpty(name)) obj.name = name;

        var mr = obj.GetComponentInChildren<Renderer>(true);
        if (mr && mr.sharedMaterial == null)
            MaterialManager.Instance?.ApplyMaterial(obj, obj.name);

        RegisterCTObject(obj, ctPathOrFolder);
        return GetIdByObject(obj);
    }

    // Mesh → root (with explicit path or folder)
    public int SpawnCTObject(string name, Mesh mesh, Material mat, string ctPathOrFolder)
    {
        Material[] mats = (mat != null) ? new[] { mat } : null;
        GameObject obj = SpawnCTObjectInternal(name, mesh, ctRootParent, mats, false);

        RegisterCTObject(obj, ctPathOrFolder);
        return GetIdByObject(obj);
    }

    // Mesh → child 
    public GameObject SpawnCTObjectChild(string name, Mesh mesh, GameObject parent, Material[] mats)
    {
        GameObject obj = SpawnCTObjectInternal(name, mesh, parent, mats, true);

        int parentId = GetIdByObject(parent);
        if (parentId != -1)
        {
            // Bookkeeping for children
            if (!idToChildren.ContainsKey(parentId))
                idToChildren[parentId] = new List<GameObject>();
            idToChildren[parentId].Add(obj);
        }

        // No path binding here; pass path explicitly via RegisterCTObjectChild if needed.
        RegisterCTObjectChild(obj, parent, null);
        return obj;
    }

    private GameObject SpawnCTObjectInternal(string name, Mesh mesh, GameObject parent, Material[] mats, bool isChild)
    {
        if (!parent) parent = ctRootParent;

        GameObject obj = Instantiate(
            ctObjectBasePrefab,
            parent.transform.position,
            parent.transform.rotation,
            ctRootParent.transform
        );
        obj.name = name;

        // Ensure RenderChild + Components (robust against MissingComponentException)
        Transform renderChild = GetOrCreateImmediateChild(obj.transform, "RenderChild");
        var mf = Ensure<MeshFilter>(renderChild.gameObject);
        var mr = Ensure<MeshRenderer>(renderChild.gameObject);

        // Assign mesh AFTER ensuring MF exists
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

    public void RegisterCTObject(GameObject obj, string ctPathOrFolder = null)
    {
        int id = EnsureId(obj);

        // Only bind if provided (no fallback)
        if (!string.IsNullOrEmpty(ctPathOrFolder))
            BindCtPathToObject(id, ctPathOrFolder);

        // UI row (original/root object)
        var holder = obj.GetComponent<CTRowHolder>() ?? obj.AddComponent<CTRowHolder>();
        holder.isOriginalObject = true;
        holder.uiSubMenu = opacityUIManager ? opacityUIManager.CreateOriginalRow(obj.transform) : null;

        heartBeatController?.AttachOrConfigure(obj);
        materialManager?.RegisterObject(obj);
    }

    public void RegisterCTObjectChild(GameObject obj, GameObject parent, string ctPathOrFolder = null)
    {
        int id = EnsureId(obj);

        // Only bind if provided (no inheritance/fallback)
        if (!string.IsNullOrEmpty(ctPathOrFolder))
            BindCtPathToObject(id, ctPathOrFolder);

        var holder = obj.GetComponent<CTRowHolder>() ?? obj.AddComponent<CTRowHolder>();
        holder.isOriginalObject = false;

        var parentHolder = parent ? parent.GetComponent<CTRowHolder>() : null;
        holder.uiSubMenu = parentHolder ? parentHolder.uiSubMenu : null;

        if (opacityUIManager && holder.uiSubMenu)
            opacityUIManager.CreateSubRow(obj.transform, holder.uiSubMenu.transform);

        heartBeatController?.AttachChildWithInheritance(obj, parent);
        materialManager?.RegisterObject(obj);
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

    private void BindCtPathToObject(int id, string Path)
    {
        if (string.IsNullOrEmpty(Path)) return;
        Path = Normalize(Path);

        // If previously bound, decrement the old ref count
        if (objectIdToPath.TryGetValue(id, out var oldPath))
        {
            oldPath = Normalize(oldPath);
            if (pathRefCounts.ContainsKey(oldPath))
            {
                pathRefCounts[oldPath] = Mathf.Max(0, pathRefCounts[oldPath] - 1);
                if (pathRefCounts[oldPath] == 0) pathRefCounts.Remove(oldPath);
            }
        }

        objectIdToPath[id] = Path;

        if (!pathRefCounts.ContainsKey(Path))
            pathRefCounts[Path] = 0;

        pathRefCounts[Path]++;
    }

    public string GetCtPathForObject(int id)
        => objectIdToPath.TryGetValue(id, out var p) ? p : null;

    public int GetCtPathRefCount(string pathOrFolder)
    {
        string key = Normalize(pathOrFolder);
        return pathRefCounts.TryGetValue(key, out var n) ? n : 0;
    }

    public IReadOnlyList<int> GetObjectIdsForPath(string pathOrFolder)
    {
        string key = Normalize(pathOrFolder);
        var list = new List<int>();
        foreach (var kv in objectIdToPath)
            if (kv.Value == key) list.Add(kv.Key);
        return list;
    }

    // ======================================================================
    // REMOVE
    // ======================================================================

    public void RemoveCTObject(int id)
    {
        if (!idToObject.TryGetValue(id, out GameObject obj) || !obj)
        {
            Debug.LogWarning($"⚠️ Tried to delete invalid/missing ID: {id}");
            return;
        }

        // Unbind path/folder mapping
        if (objectIdToPath.TryGetValue(id, out string previous))
        {
            objectIdToPath.Remove(id);
            string norm = Normalize(previous);
            if (pathRefCounts.ContainsKey(norm))
            {
                pathRefCounts[norm] = Mathf.Max(0, pathRefCounts[norm] - 1);
                if (pathRefCounts[norm] == 0) pathRefCounts.Remove(norm);
            }
        }

        // Remove children first
        if (idToChildren.TryGetValue(id, out var children))
        {
            foreach (var c in children) if (c) InternalDeleteObject(c);
            idToChildren.Remove(id);
        }

        InternalDeleteObject(obj);
        idToObject.Remove(id);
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
            // (Sub-row deletion is handled by your UI if needed)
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

    private static string Normalize(string p) => p?.Replace('\\', '/').TrimEnd('/');

    // ===================== HARDENED HELPERS =====================

    // Find ONLY an immediate child by name; if missing, create it.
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

    // Ensure component exists on GO and return it.
    private static T Ensure<T>(GameObject go) where T : Component
    {
        if (!go.TryGetComponent<T>(out var comp))
            comp = go.AddComponent<T>();
        return comp;
    }
}
