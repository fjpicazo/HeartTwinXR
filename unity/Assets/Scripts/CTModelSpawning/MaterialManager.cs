using UnityEngine;
using System.Collections.Generic;
using TMPro;

public class MaterialManager : MonoBehaviour
{
    public static MaterialManager Instance;
    public CTMaterialLibrary materialLibrary;

    [Header("Color Mode")]
    public bool colorModeEnabled = false;
    public ColorModeLibrary colorMode;  // ← assign the ColorModeLibrary component here

    // Registered objects -> CTVisualTag snapshot
    private readonly Dictionary<GameObject, CTVisualTag> registeredObjects = new Dictionary<GameObject, CTVisualTag>();

    private void Awake()
    {
        if (Instance == null) Instance = this;
        else { Destroy(gameObject); return; }
    }

    // --- Color mode toggle (loops your objects and calls single-object apply/clear) ---
    public void ToggleColorMode() => SetColorMode(!colorModeEnabled);

    public void SetColorMode(bool enabled)
    {
        colorModeEnabled = enabled;
        var keys = new List<GameObject>(registeredObjects.Keys);

        if (enabled)
        {
            foreach (var obj in keys) ApplyColorToObject(obj);
        }
        else
        {
            foreach (var obj in keys)
            {
                // 1) restore originals
                if (registeredObjects.TryGetValue(obj, out var tag) && tag != null)
                    tag.RestoreMaterials();
                // 2) clear tint
                colorMode.ClearFromObject(obj);
            }
        }
    }

    // --- Single-object color apply/clear (so you can loop however you want) ---
    public void ApplyColorToObject(GameObject obj)
    {
        if (!colorModeEnabled || colorMode == null) return;
        colorMode.ApplyToObject(obj);
    }

    // --- Registration (unchanged) ---
    public void RegisterObject(GameObject obj)
    {
        if (!obj) return;

        var tag = obj.GetComponent<CTVisualTag>();
        if (tag == null) tag = obj.AddComponent<CTVisualTag>();
        tag.SaveMaterials();
        registeredObjects[obj] = tag;

        if (colorModeEnabled) ApplyColorToObject(obj);
    }

    public void UnregisterObject(GameObject obj)
    {
        if (obj) registeredObjects.Remove(obj);
    }

    public void ApplyMaterial(GameObject obj, string bodyPart)
    {
        var mat = materialLibrary != null ? materialLibrary.GetBestMaterial(bodyPart) : null;
        if (mat == null)
        {
            Debug.LogWarning($"⚠️ No material found for body part: {bodyPart}");
            return;
        }

        var mr = obj.GetComponentInChildren<MeshRenderer>(true);
        if (mr != null)
        {
            mr.sharedMaterial = mat;
            getCTVisualTag(obj)?.SaveMaterials();
        }
        else Debug.LogWarning($"⚠️ No MeshRenderer found in {obj.name} or its children.");
    }

    public void ApplyMaterial(GameObject obj, Material mat)
    {
        var mr = obj.GetComponentInChildren<MeshRenderer>(true);
        if (mr != null)
        {
            mr.sharedMaterial = mat;
            getCTVisualTag(obj)?.SaveMaterials();

        }
        else Debug.LogWarning($"⚠️ No MeshRenderer found in {obj.name} or its children.");
    }

    private CTVisualTag getCTVisualTag(GameObject obj)
    {
        if (obj != null && registeredObjects.TryGetValue(obj, out var tag)) return tag;
        return null;
    }
}
