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
    public HeartBeatController heartBeatController; // ← link in inspector if available

    private List<GameObject> ctObjects = new List<GameObject>();

    private void Awake()
    {
        if (Instance == null)
            Instance = this;
        else
            Destroy(gameObject);
            


        // registers any default children of the ctRootParent
        foreach (Transform child in ctRootParent.transform)
            {
                RegisterCTObject(child.gameObject);

                MeshRenderer mr = child.GetComponent<MeshRenderer>();
                if (mr != null && mr.sharedMaterial == null && defaultMaterial != null)
                    mr.sharedMaterial = defaultMaterial;
            }
    }

    void Start()
    {
        
    }

    // -------------------------------------------------------------------
    // Spawn Functions
    // -------------------------------------------------------------------
    public GameObject SpawnCTObject(string name, Mesh mesh, Material mat = null)
    {
        return SpawnCTObjectInternal(name, mesh, ctRootParent, mat, false);
    }

    public GameObject SpawnCTObjectChild(string name, Mesh mesh, GameObject parent, Material mat = null)
    {
        if (parent == null) parent = ctRootParent;
        return SpawnCTObjectInternal(name, mesh, parent, mat, true);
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

    // -------------------------------------------------------------------
    // Prefab Spawning
    // -------------------------------------------------------------------
    public GameObject SpawnCTPrefab(GameObject prefab, string name = null, GameObject parent = null)
    {
        if (prefab == null) return null;
        if (parent == null) parent = ctRootParent;

        GameObject obj = Instantiate(prefab, parent.transform);
        if (!string.IsNullOrEmpty(name))
            obj.name = name;

        //obj.transform.localPosition = Vector3.zero;
        //obj.transform.localRotation = Quaternion.identity;
        //obj.transform.localScale = Vector3.one;

        MeshRenderer mr = obj.GetComponent<MeshRenderer>();
        if (mr != null && mr.sharedMaterial == null && defaultMaterial != null)
            mr.sharedMaterial = defaultMaterial;

        RegisterCTObject(obj);
        return obj;
    }

    // -------------------------------------------------------------------
    // Mesh Setup
    // -------------------------------------------------------------------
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

        // Apply material by parameter, else by name lookup, else default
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

    // -------------------------------------------------------------------
    // Registration
    // -------------------------------------------------------------------
    public void RegisterCTObject(GameObject obj)
    {
        if (!ctObjects.Contains(obj))
            ctObjects.Add(obj);

        CTRowHolder holder = obj.GetComponent<CTRowHolder>() ?? obj.AddComponent<CTRowHolder>();
        holder.isOriginalObject = true;
        holder.uiSubMenu = opacityUIManager.CreateOriginalRow(obj.transform);

        // ✅ Attach heartbeat animation if applicable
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

        // ✅ Attach heartbeat animation with inheritance if applicable
        if (heartBeatController != null)
            heartBeatController.AttachChildWithInheritance(obj, parent);
    }

    public void RemoveCTObject(GameObject obj)
    {
        if (obj == null) return;
        ctObjects.Remove(obj);
        Destroy(obj);
    }
}
