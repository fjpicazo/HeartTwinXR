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

    // CRITICAL: Dictionaries to store state for restoration
    private Dictionary<Renderer, MaterialPropertyBlock> originalBlocks =
        new Dictionary<Renderer, MaterialPropertyBlock>();
    private Dictionary<Renderer, Material> originalBaseMaterials =
        new Dictionary<Renderer, Material>();



    // 🔹 ID-based tracking
    private int nextID = 0;
    private Dictionary<int, GameObject> idToObject = new Dictionary<int, GameObject>();
    private Dictionary<int, List<GameObject>> idToChildren = new Dictionary<int, List<GameObject>>();

    private void Awake()
    {
        if (Instance == null) Instance = this;
        else { Destroy(gameObject); return; }

        if (ctRootParent == null)
        {
            Debug.LogError("CTObjectManager: ctRootParent is not assigned.");
            return;
        }

        // Pre-existing children under ctRootParent get registered and tagged based on texture presence.
        foreach (Transform child in ctRootParent.transform)
        {

            var mr = child.GetComponentInChildren<MeshRenderer>(true);
            if (mr != null)
            {
                // If no material assigned, apply based on name
                if (mr.sharedMaterial == null)
                {
                    materialManager.ApplyMaterial(child.gameObject, child.gameObject.name); // give it something
                }

                RegisterCTObject(child.gameObject);
            }
            else{
                Debug.LogWarning($"⚠️ No MeshRenderer found in pre-existing child '{child.name}' of ctRootParent.");
            }
        }
    }

    // -------------------------------------------------------------------
    // ✅ SPAWN FUNCTIONS (return integer IDs)
    // -------------------------------------------------------------------
    public int SpawnCTObject(string name, Mesh mesh, Material mat = null)
    {
        GameObject obj = SpawnCTObjectInternal(name, mesh, ctRootParent, mat, false);
        return GetIdByObject(obj);
    }

    public GameObject SpawnCTObjectChild(string name, Mesh mesh, GameObject parent, Material mat = null)
    {
        if (parent == null)
        {
            Debug.LogWarning("⚠️ Tried to spawn child with null parent.");
            return null;
        }

        GameObject obj = SpawnCTObjectInternal(name, mesh, parent, mat, true);

        // Find parent’s ID (register if not already tracked)
        int parentID = -1;
        foreach (var pair in idToObject)
        {
            if (pair.Value == parent)
            {
                parentID = pair.Key;
                break;
            }
        }

        if (parentID == -1)
        {
            parentID = GetIdByObject(parent);
            Debug.Log($"ℹ️ Auto-registered parent '{parent.name}' with new ID: {parentID}");
        }

        // Track under parent ID
        if (!idToChildren.ContainsKey(parentID))
            idToChildren[parentID] = new List<GameObject>();
        idToChildren[parentID].Add(obj);
        GetIdByObject(obj);

        return obj;
    }

    public GameObject SpawnCTObjectChild(string name, Mesh mesh, int parentID, Material mat = null)
    {
        if (!idToObject.TryGetValue(parentID, out GameObject parent))
        {
            Debug.LogWarning($"⚠️ Invalid parent ID {parentID}");
            return null;
        }

        GameObject obj = SpawnCTObjectInternal(name, mesh, parent, mat, true);

        if (!idToChildren.ContainsKey(parentID))
            idToChildren[parentID] = new List<GameObject>();
        idToChildren[parentID].Add(obj);
        GetIdByObject(obj);
        return obj;
    }

    private GameObject SpawnCTObjectInternal(string name, Mesh mesh, GameObject parent, Material mat, bool isChild)
    {
        if (parent == null) parent = ctRootParent;

        // instantiate base object
        GameObject obj = Instantiate(
            ctObjectBasePrefab,
            parent.transform.position,
            parent.transform.rotation,
            ctRootParent.transform
        );
        obj.name = name;


        // Apply mesh and material 
        ApplyMeshAndMaterial(obj, mesh, mat);

        if (isChild)
        {
            obj.transform.localScale = parent.transform.localScale;
            RegisterCTObjectChild(obj, parent);
        }
        else
        {
            ApplyMeshCollider(obj);
            obj.transform.localScale = Vector3.one;
            RegisterCTObject(obj);
        }

        return obj;
    }

    // Prefab path (fully modeled assets) → uses existing materials when textured,
    // auto-colors if any renderer lacks a material or has a material without a texture.
    public int SpawnCTPrefab(GameObject prefab, string name = null)
    {
        if (prefab == null) return -1;

        GameObject obj = Instantiate(prefab, ctRootParent.transform);
        if (!string.IsNullOrEmpty(name))
            obj.name = name;

        if (obj.GetComponentInChildren<Renderer>(true).sharedMaterial == null)
        {
            MaterialManager.Instance.ApplyMaterial(obj, obj.name);
        }

        

        RegisterCTObject(obj);
        return GetIdByObject(obj);
    }



    private void ApplyMeshAndMaterial(GameObject obj, Mesh mesh, Material explicitMat)
    {   
        // Set up RenderChild
        Transform renderChild = obj.transform.Find("RenderChild");
        if (renderChild == null)
        {
            GameObject child = new GameObject("RenderChild");
            child.transform.SetParent(obj.transform, false);
            renderChild = child.transform;
        }

        // Apply mesh 
        MeshFilter mf = renderChild.GetComponent<MeshFilter>();
        if (mf == null) mf = renderChild.gameObject.AddComponent<MeshFilter>();
        mf.sharedMesh = mesh;

        MeshRenderer mr = renderChild.GetComponent<MeshRenderer>();
        if (mr == null) mr = renderChild.gameObject.AddComponent<MeshRenderer>();


        // apply material according to rules
        if (mr.sharedMaterial != null) // already has a material
        {
            // keep the same
        }
        else if (explicitMat != null) // explicit material provided
        {
            mr.sharedMaterial = explicitMat;
            MaterialManager.Instance.ApplyMaterial(obj, explicitMat);
        }
        else // no material; try to assign based on name
        {
            MaterialManager.Instance.ApplyMaterial(obj, obj.name);
        }
    }

    private void ApplyMeshCollider(GameObject obj)
    {
        Transform renderChild = obj.transform.Find("RenderChild");
        if (renderChild == null) return;

        MeshFilter mf = renderChild.GetComponent<MeshFilter>();
        if (mf == null || mf.sharedMesh == null) return;

        MeshCollider mc = obj.GetComponent<MeshCollider>();
        if (mc == null) mc = obj.AddComponent<MeshCollider>();
        mc.sharedMesh = mf.sharedMesh;
    }

    public void RegisterCTObject(GameObject obj)
    {   
        // Register in ID tracking
        if (!idToObject.ContainsValue(obj))
            idToObject.Add(nextID++, obj);

        CTRowHolder holder = obj.GetComponent<CTRowHolder>() ?? obj.AddComponent<CTRowHolder>();
        holder.isOriginalObject = true;
        holder.uiSubMenu = opacityUIManager != null ? opacityUIManager.CreateOriginalRow(obj.transform) : null;

        if (heartBeatController != null)
            heartBeatController.AttachOrConfigure(obj);

        materialManager.RegisterObject(obj);
    }

    public void RegisterCTObjectChild(GameObject obj, GameObject parent)
    {   
        // Register in ID tracking
        if (!idToObject.ContainsValue(obj))
            idToObject.Add(nextID++, obj);

        CTRowHolder holder = obj.GetComponent<CTRowHolder>() ?? obj.AddComponent<CTRowHolder>();
        holder.isOriginalObject = false;

        CTRowHolder parentHolder = parent.GetComponent<CTRowHolder>();
        holder.uiSubMenu = parentHolder != null ? parentHolder.uiSubMenu : null;

        if (opacityUIManager != null && holder.uiSubMenu != null)
            opacityUIManager.CreateSubRow(obj.transform, holder.uiSubMenu.transform);

        if (heartBeatController != null)
            heartBeatController.AttachChildWithInheritance(obj, parent);

        materialManager.RegisterObject(obj);
    }

    // -------------------------------------------------------------------
    // ✅ DELETION AND RETRIEVAL HELPERS (Unchanged)
    // -------------------------------------------------------------------
    public void RemoveCTObject(int id)
    {
        if (!idToObject.TryGetValue(id, out GameObject obj))
        {
            Debug.LogWarning($"⚠️ Tried to delete invalid or missing ID: {id}");
            return;
        }

        if (idToChildren.TryGetValue(id, out List<GameObject> children))
        {
            foreach (var child in children)
            {
                if (child != null)
                    InternalDeleteObject(child);
            }
            idToChildren.Remove(id);
        }

        InternalDeleteObject(obj);

        idToObject.Remove(id);
        idToObject.Remove(GetIdByObject(obj));
    }

    private void InternalDeleteObject(GameObject obj)
    {
        if (obj == null) return;

        // Deregister from MaterialManager
        materialManager.UnregisterObject(obj);

        // Clean tracking for this object's renderer(s)
        foreach (var rend in obj.GetComponentsInChildren<Renderer>(true))
        {
            originalBlocks.Remove(rend);
            originalBaseMaterials.Remove(rend);
        }

        CTRowHolder holder = obj.GetComponent<CTRowHolder>();
        if (holder != null && opacityUIManager != null)
        {
            if (holder.isOriginalObject)
                opacityUIManager.DeleteOriginalRow(obj.transform);
            else
            {
                CTRowHolder parentHolder = FindParentHolder(obj);
                if (parentHolder != null && parentHolder.uiSubMenu != null)
                    opacityUIManager.DeleteSubRow(obj.transform, parentHolder.uiSubMenu.transform);
            }
        }

        Destroy(obj);
    }

    // Helper to find parent CTRowHolder based on UI submenu
    private CTRowHolder FindParentHolder(GameObject obj)
    {
        foreach (var kv in idToObject)
        {
            GameObject o = kv.Value;
            if (o == null || o == obj) continue;
            CTRowHolder holder = o.GetComponent<CTRowHolder>();
            if (holder != null && holder.uiSubMenu != null)
            {
                foreach (Transform child in holder.uiSubMenu)
                {
                    if (child.name == obj.name)
                        return holder;
                }
            }
        }
        return null;
    }

    public GameObject GetObjectByID(int id)
    {
        if (idToObject.TryGetValue(id, out GameObject obj))
        {
            if (obj != null)
                return obj;
            else
            {
                idToObject.Remove(id);
                Debug.LogWarning($"⚠️ Object with ID {id} was destroyed but not deregistered.");
            }
        }
        return null;
    }

    // Returns the ID for this object, or -1 if not found.
    public int GetIdByObject(GameObject obj)
    {
        if (!obj) return -1;
        foreach (var kv in idToObject)
            if (kv.Value == obj)
                return kv.Key;
        return -1;
    }


    
}
