// VolumeTextureLoader.cs
using System.IO;
using UnityEngine;

#if UNITY_EDITOR
using UnityEditor;
#endif

[ExecuteAlways]
public class VolumeTextureLoader : MonoBehaviour
{
    [Header("Raw volume files (normalized 0..1 R8)")]
    public TextAsset rawBytes;     // ct_volume.bytes
    public TextAsset metaJson;     // ct_volume.json

    [Header("Generated")]
    public Texture3D volumeTex;
    public Vector3 volumeSizeMM = new Vector3(1,1,1);                // dims * spacing (mm)
    public Matrix4x4 worldToVolume = Matrix4x4.identity;             // world -> [0,1]^3

    [Header("Format")]
    public bool useR8 = true; // else RHalf (not implemented below)

    // World-space AABB size the volume should occupy (meters), centered at this GO
    [Tooltip("World-space size (meters) of the volume box centered on this object.")]
    public Vector3 volumeWorldSize = new Vector3(0.2f, 0.2f, 0.2f);

    [System.Serializable]
    class Meta { public int[] shape; public string order; public float[] spacing; public float hu_min; public float hu_max; }

    void OnEnable()
    {
        if (rawBytes == null || metaJson == null) return;

        var meta = JsonUtility.FromJson<Meta>(metaJson.text);
        if (meta == null || meta.shape == null || meta.shape.Length < 3)
        {
            Debug.LogError("VolumeTextureLoader: bad meta .json");
            return;
        }

        int width = meta.shape[0], height = meta.shape[1], depth = meta.shape[2];

        // Build Texture3D
        var format = useR8 ? TextureFormat.R8 : TextureFormat.RHalf;
        volumeTex = new Texture3D(width, height, depth, format, false)
        {
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
            anisoLevel = 0
        };

        // Load pixels
        var bytes = rawBytes.bytes;
        if (useR8)
        {
            int expected = width * height * depth;
            if (bytes == null || bytes.Length < expected)
            {
                Debug.LogError($"VolumeTextureLoader: bytes length {bytes?.Length} < expected {expected}");
                return;
            }

            // Pack to Color[] for SetPixels (R channel used)
            var cols = new Color[expected];
            for (int i = 0; i < expected; i++)
            {
                float v = bytes[i] / 255f;
                cols[i] = new Color(v, 0, 0, 1);
            }
            volumeTex.SetPixels(cols);
        }
        else
        {
            Debug.LogError("RHalf path not implemented in this snippet.");
            return;
        }

        volumeTex.Apply(false, false);

        // Compute real-world size (mm)
        Vector3 spacing = new Vector3(meta.spacing[0], meta.spacing[1], meta.spacing[2]); // mm/voxel
        volumeSizeMM = new Vector3(width, height, depth);
        volumeSizeMM.Scale(spacing);

        // Build world→[0,1]^3 mapping:
        // uvw = Translate(0.5) * Scale(1/sizeWorld) * (world→local)
        var localToNormalized =
            Matrix4x4.Translate(Vector3.one * 0.5f) *
            Matrix4x4.Scale(new Vector3(
                1f / Mathf.Max(1e-8f, volumeWorldSize.x),
                1f / Mathf.Max(1e-8f, volumeWorldSize.y),
                1f / Mathf.Max(1e-8f, volumeWorldSize.z)
            ));

        worldToVolume = localToNormalized * transform.worldToLocalMatrix;

        // One-time sanity
#if UNITY_EDITOR
        if (!Application.isPlaying)
#endif
        {
            var cols = volumeTex.GetPixels();
            float mn = 1f, mx = 0f; int nz = 0;
            for (int i = 0; i < cols.Length; i++)
            {
                float v = cols[i].r; if (v < mn) mn = v; if (v > mx) mx = v; if (v > 0f) nz++;
            }
            Debug.Log($"[VolumeTex] {volumeTex.width}x{volumeTex.height}x{volumeTex.depth} nonzero={nz}/{cols.Length} min={mn:F3} max={mx:F3}");
        }
    }

    // =========================
    // SAVE OPTIONS
    // =========================

    // 1) Save as a .asset (Editor only) — best for reusing in Project
#if UNITY_EDITOR
    [ContextMenu("Save/Save Texture3D as .asset (Editor)")]
    void SaveAsAsset()
    {
        if (!volumeTex) { Debug.LogError("No volumeTex to save"); return; }
        string path = EditorUtility.SaveFilePanelInProject("Save Texture3D Asset", "CT_Volume.asset", "asset", "Pick a location in your project");
        if (string.IsNullOrEmpty(path)) return;

        // Create a copy so the asset is independent
        var copy = Instantiate(volumeTex);
        AssetDatabase.CreateAsset(copy, path);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log($"Saved Texture3D asset at: {path}");
    }
#endif

    // 2) Save raw R8 bytes (+ meta JSON) to disk — works in Editor & builds
    [ContextMenu("Save/Export raw .bytes + meta (Runtime OK)")]
    void SaveRawBytesAndMeta()
    {
        if (!volumeTex) { Debug.LogError("No volumeTex"); return; }

        // Pack back to R8 bytes
        var cols = volumeTex.GetPixels();
        byte[] outBytes = new byte[cols.Length];
        for (int i = 0; i < cols.Length; i++)
        {
            float v = Mathf.Clamp01(cols[i].r);
            outBytes[i] = (byte)Mathf.RoundToInt(v * 255f);
        }

        // Default path under persistentDataPath
        string dir =
#if UNITY_EDITOR
            EditorUtility.SaveFolderPanel("Choose export folder", Application.dataPath, "CT_Volume_Export");
#else
            Path.Combine(Application.persistentDataPath, "CT_Volume_Export");
#endif
        if (string.IsNullOrEmpty(dir)) return;
        if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);

        string bytesPath = Path.Combine(dir, "ct_volume.bytes");
        File.WriteAllBytes(bytesPath, outBytes);

        // Reuse/forward meta (if present), else write a minimal one
        string metaPath = Path.Combine(dir, "ct_volume.json");
        if (metaJson != null) File.WriteAllText(metaPath, metaJson.text);
        else
        {
            var meta = new
            {
                shape = new int[] { volumeTex.width, volumeTex.height, volumeTex.depth },
                order = "WH D", // document your order; adjust to your exporter
                spacing = new float[] { 1, 1, 1 }, // unknown here; fill if you have it
                hu_min = 0f,
                hu_max = 1f
            };
            File.WriteAllText(metaPath, JsonUtility.ToJson(meta));
        }

        Debug.Log($"Exported raw bytes + meta to:\n{bytesPath}\n{metaPath}");
    }

    // 3) Bake all slices to a tiled PNG atlas (Editor only) — for quick inspection
#if UNITY_EDITOR
    [ContextMenu("Save/Export slices atlas PNG (Editor)")]
    void SaveSlicesAtlasPng()
    {
        if (!volumeTex) { Debug.LogError("No volumeTex"); return; }
        int W = volumeTex.width, H = volumeTex.height, D = volumeTex.depth;

        // Layout: grid ~square
        int colsCount = Mathf.CeilToInt(Mathf.Sqrt(D));
        int rowsCount = Mathf.CeilToInt((float)D / colsCount);

        int pad = 0;
        int atlasW = colsCount * (W + pad) - pad;
        int atlasH = rowsCount * (H + pad) - pad;

        var atlas = new Texture2D(atlasW, atlasH, TextureFormat.RGB24, false);
        atlas.wrapMode = TextureWrapMode.Clamp;
        atlas.filterMode = FilterMode.Point;

        var all = volumeTex.GetPixels(); // z-major contiguous
        for (int z = 0; z < D; z++)
        {
            int cx = z % colsCount;
            int cy = z / colsCount;

            int ox = cx * (W + pad);
            int oy = (rowsCount - 1 - cy) * (H + pad); // top-down

            // copy slice z into temp RowMajor block
            var slice = new Color[W * H];
            int sliceOffset = z * (W * H);
            for (int i = 0; i < slice.Length; i++)
            {
                float v = all[sliceOffset + i].r;
                slice[i] = new Color(v, v, v, 1);
            }
            atlas.SetPixels(ox, oy, W, H, slice);
        }

        atlas.Apply(false, false);

        string path = EditorUtility.SaveFilePanel("Save atlas PNG", Application.dataPath, "CT_Slices_Atlas.png", "png");
        if (string.IsNullOrEmpty(path)) return;

        var png = atlas.EncodeToPNG();
        File.WriteAllBytes(path, png);
        Debug.Log($"Saved slice atlas: {path}");

        // Clean up temp texture in editor
        Object.DestroyImmediate(atlas);
    }
#endif
}
