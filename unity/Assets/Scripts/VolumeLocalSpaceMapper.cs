
using UnityEngine;

public class VolumeLocalSpaceMapper : MonoBehaviour
{
    [Header("Root containing ALL segmented parts from one scan")]
    public Transform ctRoot;

    [Header("Projector material (CT/VolumeProjector3D_Local)")]
    public Material projectorMaterial;

    [Header("Shader property names")]
    public string objectToVolumeProp = "_ObjectToVolume";

    public Matrix4x4 ObjectToVolume { get; private set; }

    private Vector3 ctMin, ctMax, ctSize;

    void Start()
    {
        if (!ctRoot || !projectorMaterial)
        {
            Debug.LogError("VolumeLocalSpaceMapper: assign ctRoot + projectorMaterial.");
            enabled = false; return;
        }

        ComputeCTBounds();
        BuildMapping();
        ApplyToChildren();
    }

    void ComputeCTBounds()
    {
        bool first = true;
        foreach (var mf in ctRoot.GetComponentsInChildren<MeshFilter>(true))
        {
            if (!mf.sharedMesh) continue;
            var b = mf.sharedMesh.bounds; // object-space bounds
            if (first)
            {
                ctMin = b.min; ctMax = b.max; first = false;
            }
            else
            {
                ctMin = Vector3.Min(ctMin, b.min);
                ctMax = Vector3.Max(ctMax, b.max);
            }
        }
        ctSize = ctMax - ctMin;
        ctSize.x = Mathf.Max(ctSize.x, 1e-6f);
        ctSize.y = Mathf.Max(ctSize.y, 1e-6f);
        ctSize.z = Mathf.Max(ctSize.z, 1e-6f);

        Debug.Log($"[VolumeLocalSpaceMapper] CT bounds local: min={ctMin} max={ctMax} size={ctSize}");
    }

    void BuildMapping()
    {
        Vector3 invSize = new Vector3(
            1f / Mathf.Max(ctSize.x, 1e-6f),
            1f / Mathf.Max(ctSize.y, 1e-6f),
            1f / Mathf.Max(ctSize.z, 1e-6f)
        );
        Matrix4x4 S = Matrix4x4.Scale(invSize);
        Matrix4x4 T = Matrix4x4.Translate(-ctMin);
        ObjectToVolume = S * T; // uvw = (posOS - ctMin)/ctSize
    }

    void ApplyToChildren()
    {
        var rends = ctRoot.GetComponentsInChildren<Renderer>(true);
        int count = 0;
        foreach (var r in rends)
        {
            if (!r) continue;

            // Apply/ensure projector material (replace; or add as 2nd slot if desired)
            r.sharedMaterial = projectorMaterial;

            // If a per-renderer override exists, let it handle the matrix
            var ov = r.GetComponent<VolumeLocalSpaceOverride>();
            if (ov)
            {
                ov.Apply(ObjectToVolume, objectToVolumeProp);
                count++;
                continue;
            }

            var mpb = new MaterialPropertyBlock();
            r.GetPropertyBlock(mpb);
            mpb.SetMatrix(objectToVolumeProp, ObjectToVolume);
            r.SetPropertyBlock(mpb);
            count++;
        }
        Debug.Log($"[VolumeLocalSpaceMapper] Applied _ObjectToVolume to {count} renderers.");
    }
}
