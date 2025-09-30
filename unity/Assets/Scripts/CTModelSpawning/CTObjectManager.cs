using UnityEngine;
using System.Collections.Generic;

public class CTObjectManager : MonoBehaviour
{
    public static CTObjectManager Instance;

    [Header("Prefabs")]
    public GameObject ctObjectBasePrefab;   // Prefab with CT components/scripts, no mesh yet
    public OpacityUIManager opacityUIManager;

    [Header("Parents")]
    public GameObject ctRootParent; // Where CT objects get spawned in the hierarchy if no parent given



    private List<GameObject> ctObjects = new List<GameObject>();

    private void Awake()
    {
        if (Instance == null)
            Instance = this;
        else
            Destroy(gameObject);
    }

    void Start()
    {
       
        foreach (Transform child in ctRootParent.transform)
        {
            RegisterCTObject(child.gameObject);
            
        }
        
    }
    
    /// <summary>
    /// Spawns a CT object with a dynamically assigned mesh + material at the root.
    /// </summary>
    public GameObject SpawnCTObject(string name, Mesh mesh)
    {
        return SpawnCTObjectInternal(name, mesh, ctRootParent, isChild: false, null);
    }

    public GameObject SpawnCTObjectChild(string name, Mesh mesh, GameObject parent, Material mat = null)
    {
        if (parent == null) parent = ctRootParent;
        return SpawnCTObjectInternal(name, mesh, parent, isChild: true, mat);
    }

    private GameObject SpawnCTObjectInternal(string name, Mesh mesh, GameObject parent, bool isChild, Material mat)
    {
        if (parent == null) parent = ctRootParent;

        // Instantiate under ctRootParent (scene hierarchy stays clean)
        GameObject obj = Instantiate(
            ctObjectBasePrefab,
            parent.transform.position,
            parent.transform.rotation,
            ctRootParent.transform
        );
        obj.name = name;


        // Apply mesh + material based on obj name
        ApplyMeshAndMaterial(obj, mesh, mat);

        // Register in UI
        if (isChild){
            obj.transform.localScale = parent.transform.localScale; // match parent scale
            RegisterCTObjectChild(obj, parent); // parent relationship only for UI
        } else
        {
            ApplyMeshCollider(obj); // ensure collider is set
            obj.transform.localScale = Vector3.one; // reset scale
            RegisterCTObject(obj);
        }

        return obj;
    }




    /// <summary>
    /// Spawns a prefab as a CT object at the root.
    /// </summary>
    public GameObject SpawnCTPrefab(GameObject prefab, string name = null, GameObject parent = null)
    {
        if (prefab == null)
        {
            Debug.LogError("CTObjectManager: Tried to spawn null prefab!");
            return null;
        }

        if (parent == null) parent = ctRootParent;

        // Instantiate prefab
        GameObject obj = Instantiate(prefab, parent.transform);

        // Apply name if provided
        if (!string.IsNullOrEmpty(name))
            obj.name = name;

        // Reset local transform
        obj.transform.localPosition = Vector3.zero;
        obj.transform.localRotation = Quaternion.identity;
        obj.transform.localScale = Vector3.one;

        // Register for bookkeeping + UI
        RegisterCTObject(obj);

        return obj;
    }

    /// <summary>
    /// Adds MeshFilter + MeshRenderer to a child under CT components, then assigns mesh + material.
    /// Falls back to defaultMaterial if no material given.
    /// </summary>
    private void ApplyMeshAndMaterial(GameObject obj, Mesh mesh, Material mat)
    {
        // Look for or create "RenderChild"
        Transform renderChild = obj.transform.Find("RenderChild");
        if (renderChild == null)
        {
            GameObject child = new GameObject("RenderChild");
            child.transform.SetParent(obj.transform, false);
            renderChild = child.transform;
        }

        // Add MeshFilter + MeshRenderer on the RenderChild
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


    /// <summary>
    /// Applies/updates a MeshCollider using the RenderChild's Mesh.
    /// </summary>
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


    public void HideCTObject(GameObject obj)
    {
        if (obj == null) return;
        obj.SetActive(false);
    }

    public void ShowCTObject(GameObject obj)
    {
        if (obj == null) return;
        obj.SetActive(true);
    }

    public void RegisterCTObject(GameObject obj)
    {
        if (!ctObjects.Contains(obj))
            ctObjects.Add(obj);

        CTRowHolder holder = obj.GetComponent<CTRowHolder>();
        if (holder == null)
            holder = obj.AddComponent<CTRowHolder>();

        // This is a top-level/original object
        holder.isOriginalObject = true;
        holder.uiSubMenu = opacityUIManager.CreateOriginalRow(obj.transform); // returns the submenu transform
    }

    public void RegisterCTObjectChild(GameObject obj, GameObject parent)
    {
        if (!ctObjects.Contains(obj))
            ctObjects.Add(obj);

        CTRowHolder holder = obj.GetComponent<CTRowHolder>();
        if (holder == null)
            holder = obj.AddComponent<CTRowHolder>();

        holder.isOriginalObject = false;


        CTRowHolder parentHolder = parent.GetComponent<CTRowHolder>();

        // Link the child to the parent's UI submenu
        holder.uiSubMenu = parentHolder.uiSubMenu;

        // Add a subrow in that submenu
        opacityUIManager.CreateSubRow(obj.transform, holder.uiSubMenu.transform);
        
    }
    
    public void RemoveCTObject(GameObject obj)
    {
        if (obj == null) return;

        ctObjects.Remove(obj);
        Destroy(obj);
    }
}
