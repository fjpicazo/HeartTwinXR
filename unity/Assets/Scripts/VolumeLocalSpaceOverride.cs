
using UnityEngine;

[DisallowMultipleComponent]
public class VolumeLocalSpaceOverride : MonoBehaviour
{
    [Header("Optional pre-transform (object space) applied before global O2V")]
    public Vector3 preOffset = Vector3.zero;    // add before mapping
    public Vector3 preScale  = Vector3.one;     // multiply before mapping
    public Vector3 preEuler  = Vector3.zero;    // rotate before mapping (degrees)

    public void Apply(Matrix4x4 globalO2V, string objectToVolumeProp)
    {
        var r = GetComponent<Renderer>();
        if (!r) return;

        // Pre = T(offset) * R(euler) * S(scale)
        Matrix4x4 S = Matrix4x4.Scale(new Vector3(
            Mathf.Abs(preScale.x) < 1e-6f ? 1e-6f : preScale.x,
            Mathf.Abs(preScale.y) < 1e-6f ? 1e-6f : preScale.y,
            Mathf.Abs(preScale.z) < 1e-6f ? 1e-6f : preScale.z));
        Matrix4x4 R = Matrix4x4.Rotate(Quaternion.Euler(preEuler));
        Matrix4x4 T = Matrix4x4.Translate(preOffset);
        Matrix4x4 Pre = T * R * S;

        Matrix4x4 O2V_eff = globalO2V * Pre; // uvw = globalO2V * (Pre * posOS)

        var mpb = new MaterialPropertyBlock();
        r.GetPropertyBlock(mpb);
        mpb.SetMatrix(objectToVolumeProp, O2V_eff);
        r.SetPropertyBlock(mpb);
    }
}


