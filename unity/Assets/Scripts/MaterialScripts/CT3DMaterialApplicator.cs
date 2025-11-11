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
        
        _loadedMeta = meta;  // Store for bounds verification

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

        // Debug: Log CT bounds and transformation
        Debug.Log($"[CT3D] CT Bounds: min=({min.x:F2}, {min.y:F2}, {min.z:F2}), max=({max.x:F2}, {max.y:F2}, {max.z:F2}), size=({size.x:F2}, {size.y:F2}, {size.z:F2})");
        Debug.Log($"[CT3D] Texture dimensions: X={meta.shape[0]}, Y={meta.shape[1]}, Z={meta.shape[2]}");

        // Build transformation: world space -> CT bounds -> [0,1] texture space
        // This will be combined with objectToWorld in ApplyToObject to get objectToVolume
        _ctToVolume =
            Matrix4x4.Scale(new Vector3(1f / size.x, 1f / size.y, 1f / size.z)) *
            Matrix4x4.Translate(-min);

        // Debug: Verify transformation by testing corners
        Vector3 testMin = new Vector3(min.x, min.y, min.z);
        Vector3 transformedMin = _ctToVolume.MultiplyPoint3x4(testMin);
        Debug.Log($"[CT3D] Transform test (min corner): ({testMin.x:F2}, {testMin.y:F2}, {testMin.z:F2}) -> ({transformedMin.x:F4}, {transformedMin.y:F4}, {transformedMin.z:F4})");
        
        Vector3 testMax = new Vector3(max.x, max.y, max.z);
        Vector3 transformedMax = _ctToVolume.MultiplyPoint3x4(testMax);
        Debug.Log($"[CT3D] Transform test (max corner): ({testMax.x:F2}, {testMax.y:F2}, {testMax.z:F2}) -> ({transformedMax.x:F4}, {transformedMax.y:F4}, {transformedMax.z:F4})");

        _hasCtMapping = true;
        return true;
    }

    private CTVolumeMetaSimple _loadedMeta;  // Store meta for bounds verification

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

            // Direct mapping: object-local (world-space values) -> CT bounds -> [0,1] texture space
            // OBJ vertices are exported in world space (after affine transform in Python)
            // Unity treats OBJ vertices as object-local space
            // We bypass GameObject transform and map object-local positions directly to CT bounds
            // since OBJ vertices are already in world space
            Matrix4x4 objectToVolume = _ctToVolume;
            
            // Debug: Verify mesh bounds match CT bounds (in world space)
            Bounds meshBounds = r.bounds;  // This is in world space
            if (_loadedMeta == null || _loadedMeta.ct_bounds == null) return MaterialInstance;
            
            Vector3 ctMin = new Vector3(_loadedMeta.ct_bounds.min[0], _loadedMeta.ct_bounds.min[1], _loadedMeta.ct_bounds.min[2]);
            Vector3 ctMax = new Vector3(_loadedMeta.ct_bounds.max[0], _loadedMeta.ct_bounds.max[1], _loadedMeta.ct_bounds.max[2]);
            
            // Debug: Log transform info (for reference, but not used in texture sampling)
            Debug.Log($"[CT3D] Renderer '{r.name}' transform: pos=({r.transform.position.x:F2}, {r.transform.position.y:F2}, {r.transform.position.z:F2}), rot=({r.transform.rotation.eulerAngles.x:F1}, {r.transform.rotation.eulerAngles.y:F1}, {r.transform.rotation.eulerAngles.z:F1}), scale=({r.transform.lossyScale.x:F2}, {r.transform.lossyScale.y:F2}, {r.transform.lossyScale.z:F2})");
            Debug.Log($"[CT3D] Renderer '{r.name}' bounds (world): center=({meshBounds.center.x:F2}, {meshBounds.center.y:F2}, {meshBounds.center.z:F2}), size=({meshBounds.size.x:F2}, {meshBounds.size.y:F2}, {meshBounds.size.z:F2})");
            Debug.Log($"[CT3D] Note: Using direct object-local to CT bounds mapping (bypassing GameObject transform for texture sampling)");
            
            // Check if mesh bounds overlap with CT bounds
            bool overlaps = meshBounds.min.x < ctMax.x && meshBounds.max.x > ctMin.x &&
                           meshBounds.min.y < ctMax.y && meshBounds.max.y > ctMin.y &&
                           meshBounds.min.z < ctMax.z && meshBounds.max.z > ctMin.z;
            
            if (!overlaps)
            {
                Debug.LogWarning($"[CT3D] Renderer '{r.name}' bounds do NOT overlap with CT bounds! This indicates a coordinate mismatch.");
                Debug.LogWarning($"[CT3D]   Mesh bounds: min=({meshBounds.min.x:F2}, {meshBounds.min.y:F2}, {meshBounds.min.z:F2}), max=({meshBounds.max.x:F2}, {meshBounds.max.y:F2}, {meshBounds.max.z:F2})");
                Debug.LogWarning($"[CT3D]   CT bounds: min=({ctMin.x:F2}, {ctMin.y:F2}, {ctMin.z:F2}), max=({ctMax.x:F2}, {ctMax.y:F2}, {ctMax.z:F2})");
            }
            else
            {
                Debug.Log($"[CT3D] Renderer '{r.name}' bounds overlap with CT bounds - coordinate mapping should work.");
            }

            r.GetPropertyBlock(mpb);
            mpb.SetMatrix(ID_ObjToVol, objectToVolume);  // Direct mapping: object-local (world-space values) -> CT bounds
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
