using UnityEngine;

public class CTVisualTag : MonoBehaviour
{
    // The Renderer whose materials we want to manage.
    public Renderer targetRenderer;
    // Saved snapshot of sharedMaterials.
    public Material[] savedSharedMaterials;
    // Reference to the specific CT3DMaterialApplicator that holds the CT scan data for this specific object if it has one.
    public CT3DMaterialApplicator CTMaterialApplicator;
    void Awake()
    {
        if (targetRenderer == null)
            targetRenderer = GetComponentInChildren<Renderer>(true);
    }

    public void ApplyCT()
    {
        if (CTMaterialApplicator != null)
        {
            CTMaterialApplicator.ApplyToObject(this.gameObject);
        }
    }

    public void ApplyCTMaterialApplicator(CT3DMaterialApplicator applicator)
    {
        CTMaterialApplicator = applicator;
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
