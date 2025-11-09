// ======================= CTObjectSpawner.cs =======================
using UnityEngine;

// Handles object instantiation and setup for CT objects.
// Pure spawning logic, no state management.
public class CTObjectSpawner
{
    private readonly GameObject ctObjectBasePrefab;
    private readonly GameObject ctRootParent;

    public CTObjectSpawner(GameObject ctObjectBasePrefab, GameObject ctRootParent)
    {
        this.ctObjectBasePrefab = ctObjectBasePrefab;
        this.ctRootParent = ctRootParent;
    }

    // ======================================================================
    // SPAWN METHODS
    // ======================================================================

    // Spawn a CT object from a mesh. Creates the object structure with RenderChild and components.
    // If isChild is false, adds MeshCollider and sets localScale to one. If true, scale is handled externally.
    public GameObject SpawnCTObjectInternal(string name, Mesh mesh, GameObject parent, Material[] mats, bool isChild)
    {
        if (!parent) parent = ctRootParent;

        // Instantiate base prefab as child of parent
        GameObject obj = Object.Instantiate(
            ctObjectBasePrefab,
            parent.transform.position,
            parent.transform.rotation,
            parent.transform
        );
        obj.name = name;

        // Setup RenderChild with mesh and renderer
        Transform renderChild = CTObjectUtils.GetOrCreateImmediateChild(obj.transform, "RenderChild");
        var mf = Ensure<MeshFilter>(renderChild.gameObject);
        var mr = Ensure<MeshRenderer>(renderChild.gameObject);
        mf.sharedMesh = mesh;

        // Apply materials if provided, otherwise let MaterialManager handle it
        if (mats != null && mats.Length > 0)
        {
            int subCount = Mathf.Max(1, mf.sharedMesh ? mf.sharedMesh.subMeshCount : 1);
            mr.sharedMaterials = Fit(mats, subCount);
        }
        else if (mr.sharedMaterial == null)
        {
            MaterialManager.Instance?.ApplyMaterial(obj, obj.name);
        }

        // Root objects get colliders and default scale
        if (!isChild)
        {
            var mc = obj.GetComponent<MeshCollider>() ?? obj.AddComponent<MeshCollider>();
            mc.sharedMesh = mf.sharedMesh;
            obj.transform.localScale = Vector3.one;
        }

        return obj;
    }

    // Spawn a prefab as a CT object. Prefab keeps its original structure and transforms.
    public GameObject SpawnPrefab(GameObject prefab, string name, GameObject parent)
    {
        if (!prefab) return null;

        GameObject obj = Object.Instantiate(prefab, parent.transform);
        if (!string.IsNullOrEmpty(name)) obj.name = name;

        // Apply material if renderer has none
        var mr = obj.GetComponentInChildren<Renderer>(true);
        if (mr && mr.sharedMaterial == null)
            MaterialManager.Instance?.ApplyMaterial(obj, obj.name);

        return obj;
    }

    // Get or add a component of type T to a GameObject.
    private static T Ensure<T>(GameObject go) where T : Component
    {
        if (!go.TryGetComponent<T>(out var comp))
            comp = go.AddComponent<T>();
        return comp;
    }

    // Fit a material array to match the required submesh count.
    // Repeats the last material if there are more submeshes than materials.
    private static Material[] Fit(Material[] src, int subMeshCount)
    {
        var dst = new Material[subMeshCount];
        for (int i = 0; i < subMeshCount; i++)
            dst[i] = src[Mathf.Min(i, src.Length - 1)]; // Repeat last material if needed
        return dst;
    }
}

