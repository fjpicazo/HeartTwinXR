
using System;
using System.IO;
using UnityEngine;

[Serializable]
public class CTVolumeMeta
{
    public int[] shape_xyz;      // [X,Y,Z]
    public string dtype;         // "R8" or "RHalf"
}

public class Volume3DTextureLoaderSimple : MonoBehaviour
{
    [Header("Folder with ct_volume.bytes + ct_volume.json")]
    public string volumeFolder = "scanToObjOutput/meshes_uv_only";

    [Header("Target material (CT/VolumeProjector3D_Local)")]
    public Material targetMaterial;

    [Header("Property name")]
    public string texProp = "_VolumeTex";

    void Awake()
    {
        if (!LoadAndAssign()) enabled = false;
    }

    bool LoadAndAssign()
    {
        try
        {
            string metaPath = Path.Combine(volumeFolder, "ct_volume.json");
            string rawPath  = Path.Combine(volumeFolder, "ct_volume.bytes");
            if (!File.Exists(metaPath) || !File.Exists(rawPath))
            {
                Debug.LogError($"[LoaderSimple] Missing meta/raw in {volumeFolder}");
                return false;
            }

            var meta = JsonUtility.FromJson<CTVolumeMeta>(File.ReadAllText(metaPath));
            int X = meta.shape_xyz[0];
            int Y = meta.shape_xyz[1];
            int Z = meta.shape_xyz[2];
            byte[] bytes = File.ReadAllBytes(rawPath);

            Texture3D tex;
            if (meta.dtype == "R8")
            {
                tex = new Texture3D(X, Y, Z, TextureFormat.R8, false);
                tex.wrapMode = TextureWrapMode.Clamp;
                tex.filterMode = FilterMode.Trilinear;
                tex.SetPixelData<byte>(bytes, 0);
                tex.Apply(false, false);
            }
            else // RHalf
            {
                if (bytes.Length != X*Y*Z*2)
                    Debug.LogWarning("[LoaderSimple] RHalf byte count unexpected; continuing.");
                ushort[] halfData = new ushort[bytes.Length/2];
                Buffer.BlockCopy(bytes, 0, halfData, 0, bytes.Length);
                tex = new Texture3D(X, Y, Z, TextureFormat.RHalf, false);
                tex.wrapMode = TextureWrapMode.Clamp;
                tex.filterMode = FilterMode.Trilinear;
                tex.SetPixelData<ushort>(halfData, 0);
                tex.Apply(false, false);
            }

            if (targetMaterial)
            {
                targetMaterial.SetTexture(texProp, tex);
            }
            else
            {
                Debug.LogWarning("[LoaderSimple] No target material set; texture created but not assigned.");
            }

            return true;
        }
        catch (Exception e)
        {
            Debug.LogError($"[LoaderSimple] {e}");
            return false;
        }
    }
}


