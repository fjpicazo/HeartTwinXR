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

    [Header("Defaults")]
    public Material defaultMaterial; // <- assign in Inspector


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

            // Ensure child has a material
            MeshRenderer mr = child.GetComponent<MeshRenderer>();
            if (mr != null && mr.sharedMaterial == null && defaultMaterial != null)
            {
                mr.sharedMaterial = defaultMaterial;
            }
        }
    }
    
    /// <summary>
    /// Spawns a CT object with a dynamically assigned mesh + material at the root.
    /// </summary>
    public GameObject SpawnCTObject(string name, Mesh mesh, Material mat = null)
    {
        return SpawnCTObjectInternal(name, mesh, ctRootParent, mat, isChild: false);
    }

    public GameObject SpawnCTObjectChild(string name, Mesh mesh, GameObject parent, Material mat = null)
    {
        if (parent == null) parent = ctRootParent;
        return SpawnCTObjectInternal(name, mesh, parent, mat, isChild: true);
    }

    private GameObject SpawnCTObjectInternal(string name, Mesh mesh, GameObject parent, Material mat, bool isChild)
    {
        GameObject obj = Instantiate(ctObjectBasePrefab, parent.transform);
        obj.name = name;

        obj.transform.localPosition = Vector3.zero;
        obj.transform.localRotation = Quaternion.identity;
        obj.transform.localScale = Vector3.one;

        ApplyMeshAndMaterial(obj, mesh, mat);

        if (isChild)
            RegisterCTObjectChild(obj, parent);
        else
            RegisterCTObject(obj);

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

        // Ensure it has a renderer and material
        MeshRenderer mr = obj.GetComponent<MeshRenderer>();
        if (mr != null && mr.sharedMaterial == null && defaultMaterial != null)
        {
            mr.sharedMaterial = defaultMaterial;
        }

        // Register for bookkeeping + UI
        RegisterCTObject(obj);

        return obj;
    }

    /// <summary>
    /// Adds MeshFilter + MeshRenderer to a CT object if missing, then assigns mesh + material.
    /// Falls back to defaultMaterial if no material given.
    /// </summary>
    private void ApplyMeshAndMaterial(GameObject obj, Mesh mesh, Material mat)
    {
        MeshFilter mf = obj.GetComponent<MeshFilter>();
        if (mf == null) mf = obj.AddComponent<MeshFilter>();
        mf.sharedMesh = mesh;

        MeshRenderer mr = obj.GetComponent<MeshRenderer>();
        if (mr == null) mr = obj.AddComponent<MeshRenderer>();

        // Use passed material or fallback
        if (mat != null)
            mr.sharedMaterial = mat;
        else if (defaultMaterial != null)
            mr.sharedMaterial = defaultMaterial;
        else
            Debug.LogWarning($"CTObjectManager: No material provided and no defaultMaterial assigned for {obj.name}");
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
        opacityUIManager.CreateSubRow(obj.transform, holder.uiSubMenu);
        
    }
    
    public void RemoveCTObject(GameObject obj)
    {
        if (obj == null) return;

        ctObjects.Remove(obj);
        Destroy(obj);
    }
}
