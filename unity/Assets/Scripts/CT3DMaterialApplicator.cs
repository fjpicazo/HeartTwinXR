using System;
using System.IO;
using UnityEngine;

[Serializable]
public class CTVolumeMetaSimple
{
    // {
    //   "shape":[X,Y,Z], "order":"ZYX", "spacing":[sx,sy,sz],
    //   "hu_min":-1000, "hu_max":2000, "dtype":"R8"|"RHalf",
    //   "ct_bounds":{ "min":[x,y,z], "max":[x,y,z] }
    // }
    public int[]  shape;
    public string order;
    public float[] spacing;
    public float  hu_min;
    public float  hu_max;
    public string dtype;
    public BoundsDTO ct_bounds;

    [Serializable] public class BoundsDTO { public float[] min; public float[] max; }
}

/// <summary>
/// Usage:
///   var app = new GameObject("CT3D").AddComponent<CT3DMaterialApplicator>();
///   app.Initialize(projectorMaterialAsset, folderWithCtVolume);  // requires ct_bounds in JSON
///   app.ApplyToObject(aortaGO);                                   // per organ
/// </summary>
public class CT3DMaterialApplicator : MonoBehaviour
{
    public Texture3D VolumeTexture { get; private set; }
    public Material  MaterialInstance { get; private set; }

    private static readonly int ID_VolumeTex  = Shader.PropertyToID("_VolumeTex");
    private static readonly int ID_ObjToVol   = Shader.PropertyToID("_ObjectToVolume");
    private static readonly int ID_HU_Min     = Shader.PropertyToID("_HU_Min");
    private static readonly int ID_HU_Max     = Shader.PropertyToID("_HU_Max");

    // Single mapping for the whole scan (CT/object space -> [0..1]^3)
    private bool _hasCtMapping;
    private Matrix4x4 _ctToVolume;

    public bool IsInitialized => (MaterialInstance != null && VolumeTexture != null && _hasCtMapping);

    /// <summary>
    /// Load 3D texture and build CT→[0..1]^3 from JSON ct_bounds (no runtime baking).
    /// </summary>
    public bool Initialize(Material projectorMaterialAsset, string folder)
    {
        if (!projectorMaterialAsset) { Debug.LogError("[CT3D] projectorMaterialAsset is null."); return false; }
        if (string.IsNullOrWhiteSpace(folder)) { Debug.LogError("[CT3D] folder path is empty."); return false; }

        float? huMin, huMax;
        CTVolumeMetaSimple meta;
        VolumeTexture = LoadVolumeTexture(folder, out huMin, out huMax, out meta);
        if (!VolumeTexture) { Debug.LogError("[CT3D] Failed to load volume texture."); return false; }

        // Build projector material instance
        MaterialInstance = Instantiate(projectorMaterialAsset);
        MaterialInstance.SetTexture(ID_VolumeTex, VolumeTexture);
        if (huMin.HasValue && MaterialInstance.HasProperty(ID_HU_Min)) MaterialInstance.SetFloat(ID_HU_Min, huMin.Value);
        if (huMax.HasValue && MaterialInstance.HasProperty(ID_HU_Max)) MaterialInstance.SetFloat(ID_HU_Max, huMax.Value);

        // Require ct_bounds in JSON (no baking)
        if (meta == null || meta.ct_bounds == null ||
            meta.ct_bounds.min == null || meta.ct_bounds.max == null ||
            meta.ct_bounds.min.Length != 3 || meta.ct_bounds.max.Length != 3)
        {
            Debug.LogError("[CT3D] ct_volume.json is missing ct_bounds {min:[x,y,z], max:[x,y,z]}. Exporter must provide it.");
            return false;
        }

        Vector3 min = new Vector3(meta.ct_bounds.min[0], meta.ct_bounds.min[1], meta.ct_bounds.min[2]);
        Vector3 max = new Vector3(meta.ct_bounds.max[0], meta.ct_bounds.max[1], meta.ct_bounds.max[2]);
        Vector3 size = max - min;
        size.x = Mathf.Max(size.x, 1e-6f);
        size.y = Mathf.Max(size.y, 1e-6f);
        size.z = Mathf.Max(size.z, 1e-6f);

        _ctToVolume =
            Matrix4x4.Scale(new Vector3(1f / size.x, 1f / size.y, 1f / size.z)) *
            Matrix4x4.Translate(-min);

        _hasCtMapping = true;
        return true;
    }

    /// <summary>
    /// Assign projector material to all child renderers and set per-renderer _ObjectToVolume (same matrix for all).
    /// </summary>
    public Material ApplyToObject(GameObject obj)
    {
        if (!IsInitialized) { Debug.LogError("[CT3D] Not initialized (or ct_bounds missing)."); return null; }
        if (!obj) { Debug.LogError("[CT3D] obj is null."); return null; }

        var rends = obj.GetComponentsInChildren<Renderer>(true);
        if (rends == null || rends.Length == 0)
        {
            Debug.LogWarning($"[CT3D] No renderers under '{obj.name}'.");
            return MaterialInstance;
        }

        var mpb = new MaterialPropertyBlock();
        int slots = 0;

        foreach (var r in rends)
        {
            // Ensure ALL submesh slots use the same projector material
            var mats = r.sharedMaterials;
            for (int i = 0; i < mats.Length; i++) mats[i] = MaterialInstance;
            r.sharedMaterials = mats;
            slots += mats.Length;

            r.GetPropertyBlock(mpb);
            mpb.SetMatrix(ID_ObjToVol, _ctToVolume);
            r.SetPropertyBlock(mpb);
            mpb.Clear();
        }

        // Debug.Log($"[CT3D] Applied material+_ObjectToVolume | renderers={rends.Length}, slots={slots}");
        return MaterialInstance;
    }

    // ----------------- Internals -----------------

    private Texture3D LoadVolumeTexture(string folder, out float? huMin, out float? huMax, out CTVolumeMetaSimple metaOut)
    {
        huMin = null; huMax = null; metaOut = null;

        try
        {
            string metaPath = Path.Combine(folder, "ct_volume.json");
            string rawPath  = Path.Combine(folder, "ct_volume.bytes");

            if (!File.Exists(metaPath) || !File.Exists(rawPath))
            {
                Debug.LogError($"[CT3D] Missing files:\n  {metaPath}\n  {rawPath}");
                return null;
            }

            // Parse JSON
            var metaJson = File.ReadAllText(metaPath);
            var meta = JsonUtility.FromJson<CTVolumeMetaSimple>(metaJson);
            metaOut = meta;

            if (meta == null || meta.shape == null || meta.shape.Length != 3)
            {
                Debug.LogError("[CT3D] Invalid ct_volume.json (expected 'shape':[X,Y,Z]).");
                return null;
            }

            int X = meta.shape[0], Y = meta.shape[1], Z = meta.shape[2];
            if (X <= 0 || Y <= 0 || Z <= 0)
            {
                Debug.LogError("[CT3D] Non-positive dimensions in 'shape'.");
                return null;
            }

            huMin = meta.hu_min;
            huMax = meta.hu_max;

            byte[] bytes = File.ReadAllBytes(rawPath);
            long voxels = (long)X * Y * Z;

            // Prefer dtype hint, but also verify against file length
            Texture3D tex;
            if (string.Equals(meta.dtype, "R8", StringComparison.OrdinalIgnoreCase) || bytes.LongLength == voxels)
            {
                if (bytes.LongLength != voxels)
                    Debug.LogWarning($"[CT3D] R8 length {bytes.LongLength} != X*Y*Z {voxels}. Continuing.");

                tex = new Texture3D(X, Y, Z, TextureFormat.R8, false)
                {
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Trilinear
                };
                tex.SetPixelData(bytes, 0);
                tex.Apply(false, false);
                return tex;
            }
            else if (string.Equals(meta.dtype, "RHalf", StringComparison.OrdinalIgnoreCase) || bytes.LongLength == voxels * 2)
            {
                if (bytes.LongLength != voxels * 2)
                    Debug.LogWarning($"[CT3D] RHalf length {bytes.LongLength} != 2*X*Y*Z {voxels * 2}. Continuing.");

                // 16-bit; upload as half (Unity expects 16-bit floats for RHalf)
                ushort[] halfData = new ushort[bytes.LongLength / 2];
                Buffer.BlockCopy(bytes, 0, halfData, 0, bytes.Length);

                tex = new Texture3D(X, Y, Z, TextureFormat.RHalf, false)
                {
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Trilinear
                };
                tex.SetPixelData(halfData, 0);
                tex.Apply(false, false);
                return tex;
            }
            else
            {
                Debug.LogError($"[CT3D] Byte count {bytes.LongLength} doesn't match R8 ({voxels}) or RHalf ({voxels * 2}).");
                return null;
            }
        }
        catch (Exception e)
        {
            Debug.LogError($"[CT3D] {e}");
            return null;
        }
    }
}
