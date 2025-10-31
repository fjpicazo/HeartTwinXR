// VolumeTextureLoader.cs
using System.IO;
using UnityEngine;

[ExecuteAlways]
public class VolumeTextureLoader : MonoBehaviour
{
    [Header("Raw volume files")]
    public TextAsset rawBytes;      // drag ct_volume.bytes
    public TextAsset metaJson;      // drag ct_volume.json

    [Header("Generated")]
    public Texture3D volumeTex;
    public Vector3 volumeSizeMM = new Vector3(1,1,1); // updated from meta spacing * dims
    public Matrix4x4 worldToVolume = Matrix4x4.identity; // set in Awake/OnEnable

    [Header("Format")]
    public bool useR8 = true; // else use RHalf

    // Bounds in world space that the volume occupies (centered on this GO)
    public Vector3 volumeWorldSize = new Vector3(0.2f, 0.2f, 0.2f); // meters; tune to match mesh

    [System.Serializable]
    class Meta { public int[] shape; public string order; public float[] spacing; public float hu_min; public float hu_max; }

    void OnEnable()
    {
        if (rawBytes == null || metaJson == null) return;

        var meta = JsonUtility.FromJson<Meta>(metaJson.text);
        int width = meta.shape[0], height = meta.shape[1], depth = meta.shape[2];

        // Build Texture3D
        var format = useR8 ? TextureFormat.R8 : TextureFormat.RHalf;
        volumeTex = new Texture3D(width, height, depth, format, /*mipChain*/ false);
        volumeTex.wrapMode = TextureWrapMode.Clamp;
        volumeTex.filterMode = FilterMode.Bilinear;
        volumeTex.anisoLevel = 0;

        // Load pixels
        var bytes = rawBytes.bytes;
        if (useR8)
        {
            // R8 expects a Color[]; pack R channel only
            var cols = new Color[width * height * depth];
            for (int i = 0; i < cols.Length; i++)
            {
                float v = bytes[i] / 255f;
                cols[i] = new Color(v, 0, 0, 1);
            }
            volumeTex.SetPixels(cols);
        }
        else
        {
            // Half-float path if you write 16-bit; omitted here for brevity.
            Debug.LogError("RHalf path not implemented in this snippet.");
        }

        volumeTex.Apply(false, false);

        // Compute volumeSize in mm and worldToVolume transform
        Vector3 spacing = new Vector3(meta.spacing[0], meta.spacing[1], meta.spacing[2]);
        volumeSizeMM = new Vector3(width, height, depth);
        volumeSizeMM.Scale(spacing);

        // Map world -> [0,1]^3 : assume the volume is axis-aligned and centered on this transform.
        // First, world -> local
        // Then local -> normalized [0,1]: divide by world extents and shift.
        // We'll pass this matrix to the shader.
        // localPos in meters → normalized = (localPos / volumeWorldSize + 0.5)
        var localToNormalized =
            Matrix4x4.Translate(Vector3.one * 0.5f) *
            Matrix4x4.Scale(new Vector3(1f / volumeWorldSize.x, 1f / volumeWorldSize.y, 1f / volumeWorldSize.z)) *
            Matrix4x4.Translate(-Vector3.zero); // assuming centered at local origin

        worldToVolume = localToNormalized * transform.worldToLocalMatrix;
    }
}
