using UnityEngine;
using System.Collections.Generic;
using TMPro;
using NUnit.Framework.Internal.Commands;

public class MaterialManager : MonoBehaviour
{
    public static MaterialManager Instance;
    public CTMaterialLibrary materialLibrary;
    public ColorModeLibrary colorLibary;  // ← assign the ColorModeLibrary component here


    enum MaterialMode
    {
        Original,
        ColorMode,
        CTScan,
    }
    
    public int currentModeIndex = 0;

    // Registered objects -> CTVisualTag snapshot
    private readonly Dictionary<GameObject, CTVisualTag> registeredObjects = new Dictionary<GameObject, CTVisualTag>();

    private void Awake()
    {
        if (Instance == null) Instance = this;
        else { Destroy(gameObject); return; }
    }

    public void ToggleMode()
    {
        currentModeIndex = (currentModeIndex + 1) % System.Enum.GetValues(typeof(MaterialMode)).Length;
        applyCurrentMode();
    }

    public void applyCurrentMode()
    {
        if (currentModeIndex == (int)MaterialMode.Original)
        {
            RemoveColorModeAftereffects();
            SetOriginalMode();
        }
        else if (currentModeIndex == (int)MaterialMode.ColorMode)
        {
            SetColorMode();
        }
        else if (currentModeIndex == (int)MaterialMode.CTScan)
        {
            RemoveColorModeAftereffects();
            SetCTScanMode();
        }
    }


    public void ApplyCurrentModeToObject(GameObject obj)
    {
        if (currentModeIndex == (int)MaterialMode.Original)
        {
            colorLibary.ClearFromObject(obj);
            var tag = getCTVisualTag(obj);
            tag?.RestoreMaterials();
        }
        else if (currentModeIndex == (int)MaterialMode.ColorMode)
        {
            ApplyColorToObject(obj);
        }
        else if (currentModeIndex == (int)MaterialMode.CTScan)
        {
            colorLibary.ClearFromObject(obj);
            var tag = getCTVisualTag(obj);
            tag?.ApplyCT();
        }
    }


    // --- Mode set methods ---
    // These loop through all registered objects and apply the appropriate materials.

    // Restore original materials
    public void SetOriginalMode()
    {
        // Restore original materials
        var keys = new List<GameObject>(registeredObjects.Keys);
        foreach (var obj in keys)
        {
            var tag = registeredObjects[obj];
            tag.RestoreMaterials();
        }
    }
    // Apply color mode materials
    public void SetColorMode()
    {
        var keys = new List<GameObject>(registeredObjects.Keys);
        foreach (var obj in keys) ApplyColorToObject(obj);

    }
    // Apply CT scan materials
    public void SetCTScanMode()
    {
        // Apply CT scan materials
        var keys = new List<GameObject>(registeredObjects.Keys);
        foreach (var obj in keys)
        {
            var tag = registeredObjects[obj];
            tag.ApplyCT();
        }
    }

    public void RemoveColorModeAftereffects()
    {
        var keys = new List<GameObject>(registeredObjects.Keys);
        foreach (var obj in keys)
        {
            colorLibary.ClearFromObject(obj);
        }
    }

    // --- Single-object color apply/clear (so you can loop however you want) ---
    public void ApplyColorToObject(GameObject obj)
    {
        if (colorLibary == null) return;
        colorLibary.ApplyToObject(obj);
    }

    // --- Registration ---
    public void RegisterObject(GameObject obj, CT3DMaterialApplicator applicator = null)
    {
        if (!obj) return;

        var tag = obj.GetComponent<CTVisualTag>();
        if (tag == null) tag = obj.AddComponent<CTVisualTag>();
        tag.SaveMaterials();

        // Link the CT3DMaterialApplicator if provided
        if (applicator != null)
        {
            tag.ApplyCTMaterialApplicator(applicator);
        }
        
        // Stores tag for future reference
        registeredObjects[obj] = tag;

        // Immediately apply the current mode to the newly registered object
        applyCurrentMode();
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
