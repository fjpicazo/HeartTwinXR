using UnityEngine;

public class VolumeBindingSmokeTest : MonoBehaviour
{
    public VolumeTextureLoader source; // drag your loader here

    void Start()
    {
        var r = GetComponent<Renderer>();
        if (!r || !source || source.volumeTex == null) { Debug.LogError("Missing refs"); return; }

        // Use the actual MATERIAL (not shared) for a quick test
        var mat = r.material;
        mat.shader = Shader.Find("CT/VolumeSurfaceURP");

        // Bind the texture as a material property (skip MPB for now)
        mat.SetTexture("_VolumeTex", source.volumeTex);

        // Force a visible grayscale (normalized space): full window/level
        mat.SetVector("_WindowLevel", new Vector4(1f, 0.5f, 0, 0));
        mat.SetFloat("_UseLUT", 0f);
        mat.SetFloat("_Opacity", 1f);
        mat.SetColor("_Tint", Color.white);

        // Object-locked: capture mapping RIGHT NOW
        Matrix4x4 objectToVolume = source.worldToVolume * transform.localToWorldMatrix;
        mat.SetMatrix("_ObjectToVolume", objectToVolume);
        mat.SetFloat("_LockToObject", 1f);

        // No clip while testing
        mat.SetVector("_ClipPlane", Vector4.zero);

        Debug.Log("SmokeTest: bound _VolumeTex & matrices to renderer.material");
    }
}
