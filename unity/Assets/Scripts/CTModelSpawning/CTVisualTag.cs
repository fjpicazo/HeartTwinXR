using UnityEngine;

public class CTVisualTag : MonoBehaviour
{   
    public Renderer targetRenderer;
    public Material[] savedSharedMaterials;

    void Awake()
    {
        if (targetRenderer == null)
            targetRenderer = GetComponentInChildren<Renderer>(true);
    }


    // Save current sharedMaterials (all sub-material slots) without instantiating.
    public void SaveMaterials()
    {
        if (targetRenderer == null) return;

        var mats = targetRenderer.sharedMaterials;
        savedSharedMaterials = new Material[mats.Length];
        System.Array.Copy(mats, savedSharedMaterials, mats.Length);
    }

    /// Restore previously saved sharedMaterials exactly.
    public void RestoreMaterials()
    {
        if (targetRenderer == null || savedSharedMaterials == null) return;
        targetRenderer.sharedMaterials = savedSharedMaterials;
    }

    public Material[] GetSavedMaterials()
    {
        if (savedSharedMaterials == null) return null;
        var copy = new Material[savedSharedMaterials.Length];
        System.Array.Copy(savedSharedMaterials, copy, savedSharedMaterials.Length);
        return copy; // safe copy of your saved snapshot
    }
}
