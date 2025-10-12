using UnityEngine;
using System.Collections.Generic;

public class CTObjectManager : MonoBehaviour
{
    public static CTObjectManager Instance;

    [Header("Prefabs")]
    public GameObject ctObjectBasePrefab;
    public OpacityUIManager opacityUIManager;

    [Header("Parents")]
    public GameObject ctRootParent;

    [Header("Defaults")]
    public Material defaultMaterial;
    public HeartBeatController heartBeatController;

    private List<GameObject> ctObjects = new List<GameObject>();

    // 🔹 ID-based tracking
    private int nextID = 0;
    private Dictionary<int, GameObject> idToObject = new Dictionary<int, GameObject>();
    private Dictionary<int, List<GameObject>> idToChildren = new Dictionary<int, List<GameObject>>();

    private void Awake()
    {
        if (Instance == null)
            Instance = this;
        else
            Destroy(gameObject);

        foreach (Transform child in ctRootParent.transform)
        {
            RegisterCTObject(child.gameObject);

            MeshRenderer mr = child.GetComponent<MeshRenderer>();
            if (mr != null && mr.sharedMaterial == null && defaultMaterial != null)
                mr.sharedMaterial = defaultMaterial;
        }
    }

    // -------------------------------------------------------------------
    // ✅ SPAWN FUNCTIONS (return integer IDs)
    // -------------------------------------------------------------------
    public int SpawnCTObject(string name, Mesh mesh, Material mat = null)
    {
        GameObject obj = SpawnCTObjectInternal(name, mesh, ctRootParent, mat, false);
        return RegisterAndReturnID(obj);
    }


    // Spawn child using parent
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
            // If the parent wasn’t registered yet, register it now
            parentID = RegisterAndReturnID(parent);
            Debug.Log($"ℹ️ Auto-registered parent '{parent.name}' with new ID: {parentID}");
        }

        // Track under parent ID
        if (!idToChildren.ContainsKey(parentID))
            idToChildren[parentID] = new List<GameObject>();
        idToChildren[parentID].Add(obj);
        RegisterAndReturnID(obj);

        return obj;
    }


    // Spawn child using ID
    public GameObject SpawnCTObjectChild(string name, Mesh mesh, int parentID, Material mat = null)
    {
        if (!idToObject.TryGetValue(parentID, out GameObject parent))
        {
            Debug.LogWarning($"⚠️ Invalid parent ID {parentID}");
            return null;
        }

        GameObject obj = SpawnCTObjectInternal(name, mesh, parent, mat, true);

        // Track under parent ID
        if (!idToChildren.ContainsKey(parentID))
            idToChildren[parentID] = new List<GameObject>();
        idToChildren[parentID].Add(obj);
        RegisterAndReturnID(obj);
        return obj;
    }


    private GameObject SpawnCTObjectInternal(string name, Mesh mesh, GameObject parent, Material mat, bool isChild)
    {
        if (parent == null) parent = ctRootParent;

        GameObject obj = Instantiate(
            ctObjectBasePrefab,
            parent.transform.position,
            parent.transform.rotation,
            ctRootParent.transform
        );
        obj.name = name;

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

    public int SpawnCTPrefab(GameObject prefab, string name = null)
    {
        if (prefab == null) return -1;

        GameObject obj = Instantiate(prefab, ctRootParent.transform);
        if (!string.IsNullOrEmpty(name))
            obj.name = name;

        MeshRenderer mr = obj.GetComponent<MeshRenderer>();
        if (mr != null && mr.sharedMaterial == null && defaultMaterial != null)
            mr.sharedMaterial = defaultMaterial;

        RegisterCTObject(obj);
        return RegisterAndReturnID(obj);
    }

    // -------------------------------------------------------------------
    // ✅ REGISTRATION HELPERS
    // -------------------------------------------------------------------
    private int RegisterAndReturnID(GameObject obj)
    {
        int id = nextID++;
        idToObject[id] = obj;
        if (!ctObjects.Contains(obj))
            ctObjects.Add(obj);
        return id;
    }

    private void ApplyMeshAndMaterial(GameObject obj, Mesh mesh, Material mat)
    {
        Transform renderChild = obj.transform.Find("RenderChild");
        if (renderChild == null)
        {
            GameObject child = new GameObject("RenderChild");
            child.transform.SetParent(obj.transform, false);
            renderChild = child.transform;
        }

        MeshFilter mf = renderChild.GetComponent<MeshFilter>();
        if (mf == null) mf = renderChild.gameObject.AddComponent<MeshFilter>();
        mf.sharedMesh = mesh;

        MeshRenderer mr = renderChild.GetComponent<MeshRenderer>();
        if (mr == null) mr = renderChild.gameObject.AddComponent<MeshRenderer>();

        if (mat != null)
            MaterialManager.Instance.ApplyMaterial(obj, mat);
        else
            MaterialManager.Instance.ApplyMaterial(obj, obj.name);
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
        if (!ctObjects.Contains(obj))
            ctObjects.Add(obj);

        CTRowHolder holder = obj.GetComponent<CTRowHolder>() ?? obj.AddComponent<CTRowHolder>();
        holder.isOriginalObject = true;
        holder.uiSubMenu = opacityUIManager.CreateOriginalRow(obj.transform);

        if (heartBeatController != null)
            heartBeatController.AttachOrConfigure(obj);
    }

    public void RegisterCTObjectChild(GameObject obj, GameObject parent)
    {
        if (!ctObjects.Contains(obj))
            ctObjects.Add(obj);

        CTRowHolder holder = obj.GetComponent<CTRowHolder>() ?? obj.AddComponent<CTRowHolder>();
        holder.isOriginalObject = false;

        CTRowHolder parentHolder = parent.GetComponent<CTRowHolder>();
        holder.uiSubMenu = parentHolder.uiSubMenu;

        opacityUIManager.CreateSubRow(obj.transform, holder.uiSubMenu.transform);

        if (heartBeatController != null)
            heartBeatController.AttachChildWithInheritance(obj, parent);
    }

    // -------------------------------------------------------------------
    // ✅ DELETION BY ID (removes parent + its children)
    // -------------------------------------------------------------------
    public void RemoveCTObject(int id)
    {
        if (!idToObject.TryGetValue(id, out GameObject obj))
        {
            Debug.LogWarning($"⚠️ Tried to delete invalid or missing ID: {id}");
            return;
        }

        // 1️⃣ Delete all registered children
        if (idToChildren.TryGetValue(id, out List<GameObject> children))
        {
            foreach (var child in children)
            {
                if (child != null)
                    InternalDeleteObject(child);
            }
            idToChildren.Remove(id);
        }

        // 2️⃣ Delete the main object itself
        InternalDeleteObject(obj);

        // 3️⃣ Remove ID mapping
        idToObject.Remove(id);
        ctObjects.Remove(obj);
    }

    private void InternalDeleteObject(GameObject obj)
    {
        if (obj == null) return;

        // --- UI cleanup ---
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

        // --- Destroy safely ---
        Destroy(obj);
    }

    private CTRowHolder FindParentHolder(GameObject obj)
    {
        foreach (GameObject o in ctObjects)
        {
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

    // -------------------------------------------------------------------
    // ✅ RETRIEVAL HELPERS
    // -------------------------------------------------------------------
    public GameObject GetObjectByID(int id)
    {
        if (idToObject.TryGetValue(id, out GameObject obj))
        {
            if (obj != null)
                return obj;
            else
            {
                // Cleanup stale reference
                idToObject.Remove(id);
                Debug.LogWarning($"⚠️ Object with ID {id} was destroyed but not deregistered.");
            }
        }
        else
        {
            Debug.LogWarning($"⚠️ No object found for ID {id}");
        }

        return null;
    }
}