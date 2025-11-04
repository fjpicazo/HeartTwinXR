using System;
using System.IO;
using UnityEngine;

[Serializable]
public class CTVolumeMetaSimple
{
    // (This class is unchanged)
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
/// This component is created by the CTDataMaterialLibrary.
/// It holds the 3D Texture and the Material Instance for one CT scan.
/// </summary>
public class CT3DMaterialApplicator : MonoBehaviour
{
    public Texture3D VolumeTexture { get; private set; }
    public Material  MaterialInstance { get; private set; }

    private static readonly int ID_VolumeTex  = Shader.PropertyToID("_VolumeTex");
    private static readonly int ID_ObjToVol   = Shader.PropertyToID("_ObjectToVolume");
    // --- Removed _HU_Min and _HU_Max ---

    private bool _hasCtMapping;
    private Matrix4x4 _ctToVolume;

    public bool IsInitialized => (MaterialInstance != null && VolumeTexture != null && _hasCtMapping);

    /// <summary>
    /// Load 3D texture and build CT→[0,1]^3 from JSON ct_bounds.
    /// </summary>
    public bool Initialize(Material projectorMaterialAsset, string folder)
    {
        if (!projectorMaterialAsset) { Debug.LogError("[CT3D] projectorMaterialAsset is null."); return false; }
        if (string.IsNullOrWhiteSpace(folder)) { Debug.LogError("[CT3D] folder path is empty."); return false; }

        // --- Simplified LoadVolumeTexture call ---
        CTVolumeMetaSimple meta;
        VolumeTexture = LoadVolumeTexture(folder, out meta);
        if (!VolumeTexture) { Debug.LogError("[CT3D] Failed to load volume texture."); return false; }

        // Build projector material instance
        MaterialInstance = Instantiate(projectorMaterialAsset);
        MaterialInstance.SetTexture(ID_VolumeTex, VolumeTexture);
        // --- Removed SetFloat calls for _HU_Min and _HU_Max ---

        // (Rest of the function is unchanged)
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
    /// Assign projector material to all child renderers.
    /// </summary>
    public Material ApplyToObject(GameObject obj)
    {
        // (This function is unchanged)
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
            var mats = r.sharedMaterials;
            for (int i = 0; i < mats.Length; i++) mats[i] = MaterialInstance;
            r.sharedMaterials = mats;
            slots += mats.Length;

            r.GetPropertyBlock(mpb);
            mpb.SetMatrix(ID_ObjToVol, _ctToVolume);
            r.SetPropertyBlock(mpb);
            mpb.Clear();
        }
        return MaterialInstance;
    }

    // ----------------- Internals -----------------

    // --- Simplified LoadVolumeTexture signature ---
    private Texture3D LoadVolumeTexture(string folder, out CTVolumeMetaSimple metaOut)
    {
        metaOut = null; 

        try
        {
            string metaPath = Path.Combine(folder, "ct_volume.json");
            string rawPath  = Path.Combine(folder, "ct_volume.bytes");

            if (!File.Exists(metaPath) || !File.Exists(rawPath))
            {
                Debug.LogError($"[CT3D] Missing files:\n  {metaPath}\n  {rawPath}");
                return null;
            }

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

            // --- We no longer need to read huMin/huMax from the meta ---
            // huMin = meta.hu_min;
            // huMax = meta.hu_max;

            byte[] bytes = File.ReadAllBytes(rawPath);
            long voxels = (long)X * Y * Z;

            // (Rest of the loading logic is unchanged)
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
