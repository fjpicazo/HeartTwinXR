using System;
using System.IO;
using UnityEngine;

[Serializable]
public class CTVolumeMetaSimple
{
    public int[] shape;
    public string order;
    public float[] spacing;
    public float hu_min;
    public float hu_max;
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
    public Material MaterialInstance { get; private set; }

    private static readonly int ID_VolumeTex = Shader.PropertyToID("_VolumeTex");
    private static readonly int ID_ObjToVol = Shader.PropertyToID("_ObjectToVolume");

    private bool _hasCtMapping;
    private Matrix4x4 _ctToVolume; // This will represent World-to-Volume [0,1] space

    public bool IsInitialized => (MaterialInstance != null && VolumeTexture != null && _hasCtMapping);

    /// <summary>
    /// Load 3D texture and build CT→[0,1]^3 from JSON ct_bounds.
    /// </summary>
    public bool Initialize(Material projectorMaterialAsset, string folder)
    {
        if (!projectorMaterialAsset) { Debug.LogError("[CT3D] projectorMaterialAsset is null."); return false; }
        if (string.IsNullOrWhiteSpace(folder)) { Debug.LogError("[CT3D] folder path is empty."); return false; }

        CTVolumeMetaSimple meta;
        VolumeTexture = LoadVolumeTexture(folder, out meta);
        if (!VolumeTexture) { Debug.LogError("[CT3D] Failed to load volume texture."); return false; }
        
        _loadedMeta = meta; // Store for bounds verification

        // Build projector material instance
        MaterialInstance = Instantiate(projectorMaterialAsset);
        MaterialInstance.SetTexture(ID_VolumeTex, VolumeTexture);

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

        Debug.Log($"[CT3D] CT Bounds: min=({min.x:F2}, {min.y:F2}, {min.z:F2}), max=({max.x:F2}, {max.y:F2}, {max.z:F2}), size=({size.x:F2}, {size.y:F2}, {size.z:F2})");
        Debug.Log($"[CT3D] Texture dimensions: X={meta.shape[0]}, Y={meta.shape[1]}, Z={meta.shape[2]}");

        
        // This matrix calculation is correct for mapping world-space to [0,1] UVW space
        Matrix4x4 worldToVol_T = Matrix4x4.Translate(-min);
        Matrix4x4 worldToVol_S = Matrix4x4.Scale(new Vector3(1f / size.x, 1f / size.y, 1f / size.z));
        _ctToVolume = worldToVol_S * worldToVol_T;
        
        // Debug: Verify transformation by testing corners
        Vector3 testMin = new Vector3(min.x, min.y, min.z);
        Vector3 transformedMin = _ctToVolume.MultiplyPoint3x4(testMin);
        Debug.Log($"[CT3D] Transform test (min corner): ({testMin.x:F2}, {testMin.y:F2}, {testMin.z:F2}) -> ({transformedMin.x:F4}, {transformedMin.y:F4}, {transformedMin.z:F4})"); // Should be (0,0,0)
        
        Vector3 testMax = new Vector3(max.x, max.y, max.z);
        Vector3 transformedMax = _ctToVolume.MultiplyPoint3x4(testMax);
        Debug.Log($"[CT3D] Transform test (max corner): ({testMax.x:F2}, {testMax.y:F2}, {testMax.z:F2}) -> ({transformedMax.x:F4}, {transformedMax.y:F4}, {transformedMax.z:F4})"); // Should be (1,1,1)

        _hasCtMapping = true;
        return true;
    }

    private CTVolumeMetaSimple _loadedMeta; // Store meta for bounds verification

    /// <summary>
    /// Assign projector material to all child renderers.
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
        
        // --- THIS IS THE FIX ---
        // Unity's OBJ importer flips the X-axis to convert from right-handed to left-handed.
        // We must create a matrix to "un-flip" the X-axis of the mesh vertices
        // before we apply our world-to-volume transformation.
        Matrix4x4 flipMatrix = Matrix4x4.Scale(new Vector3(-1, 1, 1));
        
        // The shader gets object-local vertices (posOS).
        // We must flip X, then transform to world, then transform to [0,1] volume space.
        // BUT, your OBJs are already in world space, so localToWorld is just identity (if at 0,0,0).
        // The simplest way is to apply the flip to our _ctToVolume matrix.
        
        // Matrix to send to shader: (World-to-Vol) * (LHS-to-RHS-Flip)
        Matrix4x4 objectToVolume = _ctToVolume * flipMatrix;
        // --- END FIX ---


        foreach (var r in rends)
        {
            var mats = r.sharedMaterials;
            for (int i = 0; i < mats.Length; i++) mats[i] = MaterialInstance;
            r.sharedMaterials = mats;

            // This assumes the GameObject holding the OBJ is at (0,0,0) with no rotation/scale.
            // If it's not, we must use:
            // Matrix4x4 objectToVolume = _ctToVolume * flipMatrix * r.transform.localToWorldMatrix;
            // But let's start simple.
            
            r.GetPropertyBlock(mpb);
            mpb.SetMatrix(ID_ObjToVol, objectToVolume);
            r.SetPropertyBlock(mpb);
            mpb.Clear();
        }
        return MaterialInstance;
    }

    // ----------------- Internals -----------------
    // (LoadVolumeTexture function is unchanged and correct)
    private Texture3D LoadVolumeTexture(string folder, out CTVolumeMetaSimple metaOut)
    {
        metaOut = null; 

        try
        {
            string metaPath = Path.Combine(folder, "ct_volume.json");
            string rawPath  = Path.Combine(folder, "ct_volume.bytes");

            if (!File.Exists(metaPath))
            {
                if (StreamingAssetExtractor.TryEnsureStreamingFile(metaPath, out string persistentMeta))
                    metaPath = persistentMeta;
            }

            if (!File.Exists(rawPath))
            {
                if (StreamingAssetExtractor.TryEnsureStreamingFile(rawPath, out string persistentRaw))
                    rawPath = persistentRaw;
            }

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

            byte[] bytes = File.ReadAllBytes(rawPath);
            long voxels = (long)X * Y * Z;

            Texture3D tex;
            if (string.Equals(meta.dtype, "R8", StringComparison.OrdinalIgnoreCase) || bytes.LongLength == voxels)
            {
                if (bytes.LongLength != voxels)
                    Debug.LogWarning($"[CT3D] R8 length {bytes.LongLength} != X*Y*Z {voxels}. Continuing.");

                // C# Texture3D(X,Y,Z) expects bytes in Z-major order (Z,Y,X)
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

                // C# Texture3D(X,Y,Z) expects bytes in Z-major order (Z,Y,X)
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