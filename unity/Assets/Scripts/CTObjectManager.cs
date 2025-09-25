using UnityEngine;
using System.Collections.Generic;

public class CTObjectManager : MonoBehaviour
{
    public static CTObjectManager Instance;
    private List<GameObject> ctObjects = new List<GameObject>();

    [Header("Prefabs")]
    public GameObject ctObjectBasePrefab;   // Prefab with CT components/scripts, no mesh yet
    public OpacityUIManager opacityUIManager;

    [Header("Parents")]
    public Transform ctRootParent; // Where CT objects get spawned in the hierarchy if no parent given

    private void Awake()
    {
        if (Instance == null)
            Instance = this;
        else
            Destroy(gameObject);
    }

    void Start()
    {
        foreach (Transform child in ctRootParent)
        {
            RegisterCTObject(child.gameObject);
        }
    }
    
    /// <summary>
    /// Spawns a CT object with a dynamically assigned mesh + material at the root.
    /// </summary>
    public GameObject SpawnCTObject(string name, Mesh mesh, Material mat)
    {
        return SpawnCTObject(name, mesh, mat, ctRootParent);
    }

    /// <summary>
    /// Spawns a CT object with a dynamically assigned mesh + material under a parent CT object.
    /// </summary>
    public GameObject SpawnCTObject(string name, Mesh mesh, Material mat, Transform parent)
    {
        if (parent == null) parent = ctRootParent;

        // Spawn base prefab (already has CT scripts)
        GameObject obj = Instantiate(ctObjectBasePrefab, parent);
        obj.name = name;

        // Reset local transform so it aligns with parent
        obj.transform.localPosition = Vector3.zero;
        obj.transform.localRotation = Quaternion.identity;
        obj.transform.localScale = Vector3.one;

        // Dynamically add mesh + renderer
        ApplyMeshAndMaterial(obj, mesh, mat);


        RegisterCTObject(obj);
        return obj;
    }

    /// <summary>
    /// Adds MeshFilter + MeshRenderer to a CT object if missing, then assigns mesh + material.
    /// </summary>
    private void ApplyMeshAndMaterial(GameObject obj, Mesh mesh, Material mat)
    {
        MeshFilter mf = obj.GetComponent<MeshFilter>();
        if (mf == null) mf = obj.AddComponent<MeshFilter>();
        mf.sharedMesh = mesh;

        MeshRenderer mr = obj.GetComponent<MeshRenderer>();
        if (mr == null) mr = obj.AddComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
    }

    /// <summary>
    /// Hides (disables) a CT object.
    /// </summary>
    public void HideCTObject(GameObject obj)
    {
        if (obj == null) return;
        obj.SetActive(false);
    }

    /// <summary>
    /// Shows (enables) a CT object.
    /// </summary>
    public void ShowCTObject(GameObject obj)
    {
        if (obj == null) return;
        obj.SetActive(true);
    }

    /// <summary>
    /// Adds object to the bookkeeping list + registers it with the UI.
    /// </summary>
    private void RegisterCTObject(GameObject obj)
    {
        if (!ctObjects.Contains(obj))
            ctObjects.Add(obj);

        if (opacityUIManager != null)
            opacityUIManager.CreateOriginalRow(obj.transform);
    }
    
     /// <summary>
    /// Removes a CT object.
    /// </summary>
    public void RemoveCTObject(GameObject obj)
    {
        if (obj == null) return;

        ctObjects.Remove(obj);
        Destroy(obj);
    }

}
