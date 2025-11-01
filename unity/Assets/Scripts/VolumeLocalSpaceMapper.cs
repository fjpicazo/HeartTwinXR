using UnityEngine;

/// Compute one World→Volume mapping for a CT root and push it to a shared material.
/// Call Initialize(...) once after all meshes are spawned and positioned.
public class VolumeWorldSpaceMapperSimple : MonoBehaviour
{
    public Matrix4x4 WorldToVolume { get; private set; }

    /// <summary>
    /// Compute union AABB in world space over all children of ctRoot,
    /// build uvw = (posWS - min) / size, and set on projectorMaterial.
    /// </summary>
    public bool Initialize(Transform ctRoot, Material projectorMaterial, string worldToVolProp = "_WorldToVolume")
    {
        if (!ctRoot || !projectorMaterial)
        {
            Debug.LogError("[VolumeWorldSpaceMapperSimple] ctRoot and projectorMaterial are required.");
            return false;
        }

        if (!TryComputeWorldAABB(ctRoot, out Bounds worldAabb))
        {
            Debug.LogError("[VolumeWorldSpaceMapperSimple] Could not compute world AABB (no renderers?).");
            return false;
        }

        Vector3 min = worldAabb.min;
        Vector3 size = worldAabb.size;

        // Guard against degenerate axes
        size.x = Mathf.Max(size.x, 1e-6f);
        size.y = Mathf.Max(size.y, 1e-6f);
        size.z = Mathf.Max(size.z, 1e-6f);

        // uvw = (posWS - min) / size
        var S = Matrix4x4.Scale(new Vector3(1f / size.x, 1f / size.y, 1f / size.z));
        var T = Matrix4x4.Translate(-min);
        WorldToVolume = S * T;

        projectorMaterial.SetMatrix(worldToVolProp, WorldToVolume);
        return true;
    }

    private bool TryComputeWorldAABB(Transform root, out Bounds aabb)
    {
        aabb = new Bounds();
        bool hasAny = false;

        var renderers = root.GetComponentsInChildren<Renderer>(true);
        foreach (var r in renderers)
        {
            // Renderer.bounds is already in world space and includes all submeshes
            if (!hasAny)
            {
                aabb = r.bounds;
                hasAny = true;
            }
            else
            {
                aabb.Encapsulate(r.bounds);
            }
        }
        return hasAny;
    }
}
