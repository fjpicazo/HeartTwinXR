using UnityEngine;
using System.Collections.Generic;

public class MaterialManager : MonoBehaviour
{
    public static MaterialManager Instance;

    [Header("Heart Materials (specific overrides)")]
    public Material heartMyocardiumMat;
    public Material leftAtriumMat;
    public Material leftVentricleMat;
    public Material rightAtriumMat;
    public Material rightVentricleMat;
    public Material aortaMat;
    public Material pulmonaryArteryMat;

    [Header("Category Materials (defaults)")]
    public Material boneMat;
    public Material lungMat;
    public Material vesselMat;
    public Material organMat;
    public Material muscleMat;

    [Header("Fallback")]
    public Material defaultMat;

    private Dictionary<string, Material> materialLookup;

    private void Awake()
    {
        if (Instance == null) Instance = this;
        else Destroy(gameObject);

        BuildLookup();
    }

    private void BuildLookup()
    {
        materialLookup = new Dictionary<string, Material>();

        // -------------------------
        // 🔹 Heart Overrides
        // -------------------------
        Add("heart_myocardium", heartMyocardiumMat);
        Add("heart_atrium_left", leftAtriumMat);
        Add("heart_ventricle_left", leftVentricleMat);
        Add("heart_atrium_right", rightAtriumMat);
        Add("heart_ventricle_right", rightVentricleMat);
        Add("aorta", aortaMat);
        Add("pulmonary_artery", pulmonaryArteryMat);

        // -------------------------
        // 🔹 Bones
        // -------------------------
        string[] vertebrae = {
            "vertebrae_L5","vertebrae_L4","vertebrae_L3","vertebrae_L2","vertebrae_L1",
            "vertebrae_T12","vertebrae_T11","vertebrae_T10","vertebrae_T9","vertebrae_T8","vertebrae_T7","vertebrae_T6",
            "vertebrae_T5","vertebrae_T4","vertebrae_T3","vertebrae_T2","vertebrae_T1",
            "vertebrae_C7","vertebrae_C6","vertebrae_C5","vertebrae_C4","vertebrae_C3","vertebrae_C2","vertebrae_C1"
        };
        string[] ribs = {
            "rib_left_1","rib_left_2","rib_left_3","rib_left_4","rib_left_5","rib_left_6",
            "rib_left_7","rib_left_8","rib_left_9","rib_left_10","rib_left_11","rib_left_12",
            "rib_right_1","rib_right_2","rib_right_3","rib_right_4","rib_right_5","rib_right_6",
            "rib_right_7","rib_right_8","rib_right_9","rib_right_10","rib_right_11","rib_right_12"
        };
        string[] otherBones = {
            "humerus_left","humerus_right","scapula_left","scapula_right",
            "clavicula_left","clavicula_right","femur_left","femur_right",
            "hip_left","hip_right","sacrum","face"
        };
        AddRange(vertebrae, boneMat);
        AddRange(ribs, boneMat);
        AddRange(otherBones, boneMat);

        // -------------------------
        // 🔹 Lungs
        // -------------------------
        string[] lungs = {
            "lung_upper_lobe_left","lung_lower_lobe_left",
            "lung_upper_lobe_right","lung_middle_lobe_right","lung_lower_lobe_right"
        };
        AddRange(lungs, lungMat);

        // -------------------------
        // 🔹 Vessels
        // -------------------------
        string[] vessels = {
            "inferior_vena_cava","portal_vein_and_splenic_vein",
            "iliac_artery_left","iliac_artery_right",
            "iliac_vena_left","iliac_vena_right"
        };
        AddRange(vessels, vesselMat);

        // -------------------------
        // 🔹 Other Organs
        // -------------------------
        string[] organs = {
            "spleen","kidney_right","kidney_left","gallbladder","liver","stomach","pancreas",
            "adrenal_gland_right","adrenal_gland_left","esophagus","trachea","brain",
            "small_bowel","duodenum","colon","urinary_bladder"
        };
        AddRange(organs, organMat);

        // -------------------------
        // 🔹 Muscles
        // -------------------------
        string[] muscles = {
            "gluteus_maximus_left","gluteus_maximus_right",
            "gluteus_medius_left","gluteus_medius_right",
            "gluteus_minimus_left","gluteus_minimus_right",
            "autochthon_left","autochthon_right",
            "iliopsoas_left","iliopsoas_right"
        };
        AddRange(muscles, muscleMat);
    }

    private void Add(string part, Material mat)
    {
        if (!string.IsNullOrWhiteSpace(part) && mat != null)
        {
            materialLookup[part.ToLower()] = mat;
        }
    }

    private void AddRange(IEnumerable<string> parts, Material mat)
    {
        foreach (var part in parts) Add(part, mat);
    }

    public Material GetMaterialForBodyPart(string bodyPart)
    {
        if (string.IsNullOrWhiteSpace(bodyPart)) return defaultMat;

        bodyPart = bodyPart.ToLower();
        if (materialLookup.TryGetValue(bodyPart, out Material mat))
            return mat;

        Debug.LogWarning($"⚠️ No material assigned for body part: {bodyPart}");
        return defaultMat;
    }

    //applys a material corresponding from the bodyparts name to the mesh render in the object
    public void ApplyMaterial(GameObject obj, string bodyPart)
    {
        var mat = GetMaterialForBodyPart(bodyPart);
        if (mat == null) return;

        // 🔎 Search children too
        MeshRenderer mr = obj.GetComponentInChildren<MeshRenderer>();
        if (mr != null)
            mr.sharedMaterial = mat;
        else
            Debug.LogWarning($"⚠️ No MeshRenderer found in {obj.name} or its children.");
    }

    //applys a material to the mesh render in the object
    public void ApplyMaterial(GameObject obj, Material mat)
    {

        MeshRenderer mr = obj.GetComponentInChildren<MeshRenderer>();
        if (mr != null)
            mr.sharedMaterial = mat;
        else
            Debug.LogWarning($"⚠️ No MeshRenderer found in {obj.name} or its children.");
    }
}

