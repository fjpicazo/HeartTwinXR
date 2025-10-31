using UnityEngine;

/// Simple color-mode helper: cycles through a 10-color palette (1 dark),
/// applies the chosen color via MPB to the object's renderer.
public class ColorModeLibrary : MonoBehaviour
{
    [Header("Color Mode Settings")]
    public Material colorMat;

    // 10 colors, mostly bright; only the last one is dark.
    public Color[] palette = new Color[]
    {
        Color.red,                               // 0
        new Color(1f, 0.5f, 0f),                 // 1 - orange
        Color.yellow,                            // 2
        new Color(0.2f, 1f, 0.2f),               // 3 - bright green
        Color.cyan,                              // 4
        new Color(0.2f, 0.6f, 1f),               // 5 - sky blue
        new Color(1f, 0.2f, 0.6f),               // 6 - pink
        Color.magenta,                           // 7
        new Color(0.6f, 0.0f, 1f),               // 8 - purple
        new Color(0.15f, 0.15f, 0.15f)           // 9 - single dark
    };

    // URP/Built-in color properties
    private static readonly int ID_BaseColor = Shader.PropertyToID("_BaseColor");
    private static readonly int ID_Color     = Shader.PropertyToID("_Color");

    // Internal cycling index
    [SerializeField] private int cycleIndex = 0;

    /// Call this before looping a new batch if you want to start colors from the first entry again.
    public void ResetCycle()
    {
        cycleIndex = 0;
    }

    /// Apply colored mode to a single object (no recursion). Uses the next color in the cycle.
    public void ApplyToObject(GameObject obj)
    {
        if (!obj || colorMat == null || palette == null || palette.Length == 0) return;

        var r    = obj.GetComponentInChildren<Renderer>(true);
        var mesh = TryGetMesh(obj);
        if (!r || !mesh) return;

        // Use next color, then advance
        var col = palette[cycleIndex % palette.Length];
        cycleIndex++;

        // Fill all submesh slots with the same color material
        int subCount = Mathf.Max(1, mesh.subMeshCount);
        var mats = new Material[subCount];
        for (int i = 0; i < subCount; i++) mats[i] = colorMat;
        r.sharedMaterials = mats;

        // MPB tint (no material instantiation)
        var mpb = GetOrNewMPB();
        r.GetPropertyBlock(mpb);
        TrySetColor(r, mpb, ID_BaseColor, col);
        TrySetColor(r, mpb, ID_Color,     col);
        r.SetPropertyBlock(mpb);
    }

    /// Clear MPB tint from a single object (call after restoring original materials).
    public void ClearFromObject(GameObject obj)
    {
        if (!obj) return;
        var r = obj.GetComponentInChildren<Renderer>(true);
        if (!r) return;

        var mpb = GetOrNewMPB(); // empty clears overrides
        r.SetPropertyBlock(mpb);
    }

    // ---------- internals ----------
    private static Mesh TryGetMesh(GameObject go)
    {
        if (!go) return null;
        var mf = go.GetComponentInChildren<MeshFilter>(true);
        if (mf && mf.sharedMesh) return mf.sharedMesh;
        var smr = go.GetComponentInChildren<SkinnedMeshRenderer>(true);
        if (smr && smr.sharedMesh) return smr.sharedMesh;
        return null;
    }

    private static MaterialPropertyBlock _mpbCache;
    private static MaterialPropertyBlock GetOrNewMPB()
    {
        if (_mpbCache == null) _mpbCache = new MaterialPropertyBlock();
        else _mpbCache.Clear();
        return _mpbCache;
    }

    private static void TrySetColor(Renderer r, MaterialPropertyBlock mpb, int propId, Color c)
    {
        var mats = r.sharedMaterials;
        for (int i = 0; i < mats.Length; i++)
        {
            var m = mats[i];
            if (m && m.HasProperty(propId))
            {
                mpb.SetColor(propId, c);
                return;
            }
        }
    }
}
