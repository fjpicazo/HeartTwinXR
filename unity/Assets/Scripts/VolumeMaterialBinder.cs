// VolumeMaterialBinder.cs
using UnityEngine;

[RequireComponent(typeof(Renderer))]
public class VolumeMaterialBinder : MonoBehaviour
{
    public VolumeTextureLoader source;   // assign the loader with the Texture3D
    public Vector2 windowLevel = new Vector2(2000, 1200); // (Window, Level) in normalized space
    public Vector4 clipPlaneWorld = new Vector4(0,0,0,0); // (n.xyz, d)

    private Renderer rend;
    private MaterialPropertyBlock mpb;

    void OnEnable()
    {
        rend = GetComponent<Renderer>();
        mpb = new MaterialPropertyBlock();
        Apply();
    }

    public void Apply()
    {
        if (!rend || source == null || source.volumeTex == null) return;
        rend.GetPropertyBlock(mpb);
        mpb.SetTexture("_VolumeTex", source.volumeTex);
        mpb.SetMatrix("_WorldToVolume", source.worldToVolume);
        mpb.SetVector("_WindowLevel", windowLevel);
        mpb.SetVector("_ClipPlane", clipPlaneWorld);
        rend.SetPropertyBlock(mpb);
    }

    // Call this from your SlicerManager whenever the plane changes
    public void SetClipPlane(Vector3 normal, float d)
    {
        clipPlaneWorld = new Vector4(normal.x, normal.y, normal.z, d);
        Apply();
    }
}
