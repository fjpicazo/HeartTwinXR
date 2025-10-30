using UnityEngine;
using System.Collections.Generic;
using Unity.VisualScripting;

public class MaterialManager : MonoBehaviour
{
    public static MaterialManager Instance;
    public MaterialLibrary materialLibrary;

   
    [Header("Color Mode Materials")]
    public Material colorModeMat;

    [Header("Colors for Color Mode")]
    public Color[] colorModeColors = new Color[]
    {
        Color.red,
        Color.green,
        Color.blue,
        Color.yellow,
        Color.cyan,
        Color.magenta,
        Color.gray,
        Color.black
    };


    // Stores the CTVisualTag components for registered objects
    private Dictionary<GameObject, CTVisualTag> registeredObjects = new Dictionary<GameObject, CTVisualTag>();


    private void Awake()
    {
        if (Instance == null) Instance = this;
        else Destroy(gameObject);
    }

    // Registers the object's current materials in a CTVisualTag component
    public void RegisterObject(GameObject obj)
    {
        var visualTag = obj.GetComponent<CTVisualTag>();
        if (visualTag == null)
        {
            obj.AddComponent<CTVisualTag>();
        }
        visualTag = obj.GetComponent<CTVisualTag>();
        visualTag.SaveMaterials();

        registeredObjects[obj] = visualTag;
    }
    
    public void UnregisterObject(GameObject obj)
    {
        if (registeredObjects.ContainsKey(obj))
        {
            registeredObjects.Remove(obj);
        }
    }

    //applys a material corresponding from the bodyparts name to the mesh render in the object
    public void ApplyMaterial(GameObject obj, string bodyPart)
    {
        var mat = materialLibrary.GetBestMaterial(bodyPart); // get material from library based on name

        if (mat == null) {
            Debug.LogWarning($"⚠️ No material found for body part: {bodyPart}");
            return;
        }

        // 🔎 Search children too
        MeshRenderer mr = obj.GetComponentInChildren<MeshRenderer>();
        if (mr != null)
        {
            mr.sharedMaterial = mat;
            getCTVisualTag(obj)?.SaveMaterials();
        }

        else
            Debug.LogWarning($"⚠️ No MeshRenderer found in {obj.name} or its children.");
    }

    // Applies a material to the mesh renderer in the object
    public void ApplyMaterial(GameObject obj, Material mat)
    {

        MeshRenderer mr = obj.GetComponentInChildren<MeshRenderer>();
        if (mr != null)
        {
            mr.sharedMaterial = mat;
            getCTVisualTag(obj)?.SaveMaterials();
        }
        else
            Debug.LogWarning($"⚠️ No MeshRenderer found in {obj.name} or its children.");
    }


    // Retrieves the CTVisualTag component for a registered object
    private CTVisualTag getCTVisualTag(GameObject obj)
    {
        if (registeredObjects.TryGetValue(obj, out CTVisualTag tag))
        {
            return tag;
        }
        // If the object is not registered, return null
        return null;
    }

}

