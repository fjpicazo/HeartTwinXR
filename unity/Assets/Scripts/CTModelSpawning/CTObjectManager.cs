using UnityEngine;
using System.Collections.Generic;

public class CTObjectManager : MonoBehaviour
{
    public static CTObjectManager Instance;

    [Header("Prefabs")]
    public GameObject ctObjectBasePrefab;
    public OpacityUIManager opacityUIManager;

    [Header("Parents")]
    public GameObject ctRootParent;

    [Header("Defaults")]
    public Material defaultMaterial;
    public HeartBeatController heartBeatController;

    // --- Material Color Coding ---
    [Header("Material Color Coding")]
    public Material[] segmentColorMaterials; // Assign your 7 Color 1-7 materials here
    public Material standardFleshMaterial;   // Assign the 'standardFlesh' material here

    private bool isColorCoded = true; // State tracker: Starts in color mode

    private Color[] segmentColorPalette = new Color[]
    {
        new Color(1.0f, 0.4f, 0.0f),  // Bright Orange
        new Color(0.0f, 0.6f, 1.0f),  // Bright Blue
        new Color(0.6f, 0.0f, 0.6f),  // Deep Violet/Magenta
        new Color(0.6f, 1.0f, 0.0f),  // Lime Green
        new Color(1.0f, 1.0f, 0.0f),  // Bright Yellow
        new Color(0.0f, 1.0f, 0.75f), // Light Teal
        new Color(1.0f, 0.0f, 0.66f)  // Deep Pink/Fuschia
    };
    private int colorIndex = 0; // Counter to cycle through the palette

    // CRITICAL: Dictionaries to store state for restoration
    private Dictionary<Renderer, MaterialPropertyBlock> originalBlocks =
        new Dictionary<Renderer, MaterialPropertyBlock>();
    private Dictionary<Renderer, Material> originalBaseMaterials =
        new Dictionary<Renderer, Material>();

    // Track only renderers that we auto-colored (safe for toggling)
    private HashSet<Renderer> autoColorTargets = new HashSet<Renderer>();

    private List<GameObject> ctObjects = new List<GameObject>();

    // 🔹 ID-based tracking
    private int nextID = 0;
    private Dictionary<int, GameObject> idToObject = new Dictionary<int, GameObject>();
    private Dictionary<int, List<GameObject>> idToChildren = new Dictionary<int, List<GameObject>>();

    private void Awake()
    {
        if (Instance == null) Instance = this;
        else { Destroy(gameObject); return; }

        if (ctRootParent == null)
        {
            Debug.LogError("CTObjectManager: ctRootParent is not assigned.");
            return;
        }

        // Pre-existing children under ctRootParent get registered and tagged based on texture presence.
        foreach (Transform child in ctRootParent.transform)
        {
            RegisterCTObject(child.gameObject);

            var mr = child.GetComponentInChildren<MeshRenderer>(true);
            if (mr != null)
            {
                if (mr.sharedMaterial == null && defaultMaterial != null)
                {
                    mr.sharedMaterial = defaultMaterial; // give it something
                }

                // Tag pre-existing objects: textured => locked, otherwise auto-color (but do NOT recolor here)
                var tag = child.GetComponent<CTVisualTag>() ?? child.gameObject.AddComponent<CTVisualTag>();
                tag.style = MaterialHasTexture(mr.sharedMaterial)
                    ? CTVisualTag.VisualStyle.MaterialLocked
                    : CTVisualTag.VisualStyle.AutoColor;
            }
        }
    }

    // -------------------------------------------------------------------
    // ✅ SPAWN FUNCTIONS (return integer IDs)
    // -------------------------------------------------------------------
    public int SpawnCTObject(string name, Mesh mesh, Material mat = null)
    {
        GameObject obj = SpawnCTObjectInternal(name, mesh, ctRootParent, mat, false);
        return RegisterAndReturnID(obj);
    }

    public GameObject SpawnCTObjectChild(string name, Mesh mesh, GameObject parent, Material mat = null)
    {
        if (parent == null)
        {
            Debug.LogWarning("⚠️ Tried to spawn child with null parent.");
            return null;
        }

        GameObject obj = SpawnCTObjectInternal(name, mesh, parent, mat, true);

        // Find parent’s ID (register if not already tracked)
        int parentID = -1;
        foreach (var pair in idToObject)
        {
            if (pair.Value == parent)
            {
                parentID = pair.Key;
                break;
            }
        }

        if (parentID == -1)
        {
            parentID = RegisterAndReturnID(parent);
            Debug.Log($"ℹ️ Auto-registered parent '{parent.name}' with new ID: {parentID}");
        }

        // Track under parent ID
        if (!idToChildren.ContainsKey(parentID))
            idToChildren[parentID] = new List<GameObject>();
        idToChildren[parentID].Add(obj);
        RegisterAndReturnID(obj);

        return obj;
    }

    public GameObject SpawnCTObjectChild(string name, Mesh mesh, int parentID, Material mat = null)
    {
        if (!idToObject.TryGetValue(parentID, out GameObject parent))
        {
            Debug.LogWarning($"⚠️ Invalid parent ID {parentID}");
            return null;
        }

        GameObject obj = SpawnCTObjectInternal(name, mesh, parent, mat, true);

        if (!idToChildren.ContainsKey(parentID))
            idToChildren[parentID] = new List<GameObject>();
        idToChildren[parentID].Add(obj);
        RegisterAndReturnID(obj);
        return obj;
    }

    private GameObject SpawnCTObjectInternal(string name, Mesh mesh, GameObject parent, Material mat, bool isChild)
    {
        if (parent == null) parent = ctRootParent;

        GameObject obj = Instantiate(
            ctObjectBasePrefab,
            parent.transform.position,
            parent.transform.rotation,
            ctRootParent.transform
        );
        obj.name = name;

        // If child, inherit the parent's visual style; else decide automatically
        CTVisualTag.VisualStyle? inherit = null;
        if (isChild)
        {
            var pTag = parent.GetComponent<CTVisualTag>();
            if (pTag != null) inherit = pTag.style;
        }

        // Apply mesh and material based on rules + tagging
        ApplyMeshAndMaterial(obj, mesh, mat, inherit);

        if (isChild)
        {
            obj.transform.localScale = parent.transform.localScale;
            RegisterCTObjectChild(obj, parent);
        }
        else
        {
            ApplyMeshCollider(obj);
            obj.transform.localScale = Vector3.one;
            RegisterCTObject(obj);
        }

        return obj;
    }

    // Prefab path (fully modeled assets) → uses existing materials when textured,
    // auto-colors if any renderer lacks a material or has a material without a texture.
    public int SpawnCTPrefab(GameObject prefab, string name = null)
    {
        if (prefab == null) return -1;

        GameObject obj = Instantiate(prefab, ctRootParent.transform);
        if (!string.IsNullOrEmpty(name))
            obj.name = name;

        var rootTag = obj.GetComponent<CTVisualTag>() ?? obj.AddComponent<CTVisualTag>();

        var renderers = obj.GetComponentsInChildren<MeshRenderer>(true);
        bool anyAutoColored = false;
        bool sawAnyRenderer = false;

        foreach (var mr in renderers)
        {
            if (mr == null) continue;
            sawAnyRenderer = true;

            if (mr.sharedMaterial == null)
            {
                // No material => auto-color
                ApplyAutoColorToRenderer(mr);
                anyAutoColored = true;
            }
            else
            {
                bool hasTex = MaterialHasTexture(mr.sharedMaterial);
                if (hasTex)
                {
                    // Textured => material-locked; remove any auto-color tracking/overrides
                    var rend = (Renderer)mr;
                    rend.SetPropertyBlock(null);
                    originalBlocks.Remove(rend);
                    originalBaseMaterials.Remove(rend);
                    autoColorTargets.Remove(rend);
                }
                else
                {
                    // Material but no texture => treat as auto-color
                    ApplyAutoColorToRenderer(mr);
                    anyAutoColored = true;
                }
            }
        }

        if (!sawAnyRenderer)
        {
            // No renderers at all; just mark as AutoColor so future children inherit sane default
            rootTag.style = CTVisualTag.VisualStyle.AutoColor;
        }
        else
        {
            rootTag.style = anyAutoColored ? CTVisualTag.VisualStyle.AutoColor
                                           : CTVisualTag.VisualStyle.MaterialLocked;
        }

        RegisterCTObject(obj);
        return RegisterAndReturnID(obj);
    }

    // -------------------------------------------------------------------
    // ✅ REGISTRATION HELPERS
    // -------------------------------------------------------------------
    private int RegisterAndReturnID(GameObject obj)
    {
        int id = nextID++;
        idToObject[id] = obj;
        if (!ctObjects.Contains(obj))
            ctObjects.Add(obj);
        return id;
    }

    private void ApplyMeshAndMaterial(GameObject obj, Mesh mesh, Material explicitMat, CTVisualTag.VisualStyle? forcedStyle = null)
    {
        Transform renderChild = obj.transform.Find("RenderChild");
        if (renderChild == null)
        {
            GameObject child = new GameObject("RenderChild");
            child.transform.SetParent(obj.transform, false);
            renderChild = child.transform;
        }

        MeshFilter mf = renderChild.GetComponent<MeshFilter>();
        if (mf == null) mf = renderChild.gameObject.AddComponent<MeshFilter>();
        mf.sharedMesh = mesh;

        MeshRenderer mr = renderChild.GetComponent<MeshRenderer>();
        if (mr == null) mr = renderChild.gameObject.AddComponent<MeshRenderer>();

        Renderer rend = mr;

        // Decide/assign initial material
        Material chosen = explicitMat != null ? explicitMat
                          : (mr.sharedMaterial != null ? mr.sharedMaterial
                          : defaultMaterial);

        if (chosen != null) mr.sharedMaterial = chosen;

        // Tag with style (forced if provided, else by texture presence)
        var tag = obj.GetComponent<CTVisualTag>() ?? obj.AddComponent<CTVisualTag>();
        if (forcedStyle.HasValue)
        {
            tag.style = forcedStyle.Value;
        }
        else
        {
            bool hasTex = MaterialHasTexture(mr.sharedMaterial);
            tag.style = hasTex ? CTVisualTag.VisualStyle.MaterialLocked
                               : CTVisualTag.VisualStyle.AutoColor;
        }

        // Reset any previous tracking/overrides
        autoColorTargets.Remove(rend);
        originalBaseMaterials.Remove(rend);
        originalBlocks.Remove(rend);
        rend.SetPropertyBlock(null);

        // Apply auto-color only for AutoColor style
        if (tag.style == CTVisualTag.VisualStyle.AutoColor)
        {
            ApplyAutoColorToRenderer(mr);
        }
        // else MaterialLocked: leave the material as-is
    }

    private void ApplyMeshCollider(GameObject obj)
    {
        Transform renderChild = obj.transform.Find("RenderChild");
        if (renderChild == null) return;

        MeshFilter mf = renderChild.GetComponent<MeshFilter>();
        if (mf == null || mf.sharedMesh == null) return;

        MeshCollider mc = obj.GetComponent<MeshCollider>();
        if (mc == null) mc = obj.AddComponent<MeshCollider>();
        mc.sharedMesh = mf.sharedMesh;
    }

    // --- Material Switching Logic ---
    /// <summary>
    /// Toggles between the color-coded (unique color per segment) and the single flesh texture view
    /// for auto-colored renderers only.
    /// </summary>
    public void ToggleColorMode()
    {
        isColorCoded = !isColorCoded;

        foreach (Renderer rend in autoColorTargets)
        {
            if (rend == null) continue;

            if (isColorCoded)
            {
                if (originalBaseMaterials.TryGetValue(rend, out var baseMat) && baseMat != null)
                    rend.sharedMaterial = baseMat;

                if (originalBlocks.TryGetValue(rend, out var block) && block != null)
                    rend.SetPropertyBlock(block);
            }
            else
            {
                if (standardFleshMaterial != null)
                    rend.sharedMaterial = standardFleshMaterial;

                rend.SetPropertyBlock(null);
            }
        }
    }

    public void RegisterCTObject(GameObject obj)
    {
        if (!ctObjects.Contains(obj))
            ctObjects.Add(obj);

        CTRowHolder holder = obj.GetComponent<CTRowHolder>() ?? obj.AddComponent<CTRowHolder>();
        holder.isOriginalObject = true;
        holder.uiSubMenu = opacityUIManager != null ? opacityUIManager.CreateOriginalRow(obj.transform) : null;

        if (heartBeatController != null)
            heartBeatController.AttachOrConfigure(obj);
    }

    public void RegisterCTObjectChild(GameObject obj, GameObject parent)
    {
        if (!ctObjects.Contains(obj))
            ctObjects.Add(obj);

        CTRowHolder holder = obj.GetComponent<CTRowHolder>() ?? obj.AddComponent<CTRowHolder>();
        holder.isOriginalObject = false;

        CTRowHolder parentHolder = parent.GetComponent<CTRowHolder>();
        holder.uiSubMenu = parentHolder != null ? parentHolder.uiSubMenu : null;

        if (opacityUIManager != null && holder.uiSubMenu != null)
            opacityUIManager.CreateSubRow(obj.transform, holder.uiSubMenu.transform);

        if (heartBeatController != null)
            heartBeatController.AttachChildWithInheritance(obj, parent);
    }

    // -------------------------------------------------------------------
    // ✅ DELETION AND RETRIEVAL HELPERS (Unchanged)
    // -------------------------------------------------------------------
    public void RemoveCTObject(int id)
    {
        if (!idToObject.TryGetValue(id, out GameObject obj))
        {
            Debug.LogWarning($"⚠️ Tried to delete invalid or missing ID: {id}");
            return;
        }

        if (idToChildren.TryGetValue(id, out List<GameObject> children))
        {
            foreach (var child in children)
            {
                if (child != null)
                    InternalDeleteObject(child);
            }
            idToChildren.Remove(id);
        }

        InternalDeleteObject(obj);

        idToObject.Remove(id);
        ctObjects.Remove(obj);
    }

    private void InternalDeleteObject(GameObject obj)
    {
        if (obj == null) return;

        // Clean tracking for this object's renderer(s)
        foreach (var rend in obj.GetComponentsInChildren<Renderer>(true))
        {
            autoColorTargets.Remove(rend);
            originalBlocks.Remove(rend);
            originalBaseMaterials.Remove(rend);
        }

        CTRowHolder holder = obj.GetComponent<CTRowHolder>();
        if (holder != null && opacityUIManager != null)
        {
            if (holder.isOriginalObject)
                opacityUIManager.DeleteOriginalRow(obj.transform);
            else
            {
                CTRowHolder parentHolder = FindParentHolder(obj);
                if (parentHolder != null && parentHolder.uiSubMenu != null)
                    opacityUIManager.DeleteSubRow(obj.transform, parentHolder.uiSubMenu.transform);
            }
        }

        Destroy(obj);
    }

    private CTRowHolder FindParentHolder(GameObject obj)
    {
        foreach (GameObject o in ctObjects)
        {
            CTRowHolder holder = o.GetComponent<CTRowHolder>();
            if (holder != null && holder.uiSubMenu != null)
            {
                foreach (Transform child in holder.uiSubMenu)
                {
                    if (child.name == obj.name)
                        return holder;
                }
            }
        }
        return null;
    }

    public GameObject GetObjectByID(int id)
    {
        if (idToObject.TryGetValue(id, out GameObject obj))
        {
            if (obj != null)
                return obj;
            else
            {
                idToObject.Remove(id);
                Debug.LogWarning($"⚠️ Object with ID {id} was destroyed but not deregistered.");
            }
        }
        return null;
    }

    // =========================
    // Helpers
    // =========================

    private static bool MaterialHasTexture(Material m)
    {
        if (m == null) return false;
        if (m.HasProperty("_BaseMap") && m.GetTexture("_BaseMap") != null) return true; // URP/HDRP
        if (m.HasProperty("_MainTex") && m.GetTexture("_MainTex") != null) return true; // Built-in
        // Add others here if you use them (e.g., _BaseColorMap)
        return false;
    }

    private void ApplyAutoColorToRenderer(MeshRenderer mr)
    {
        if (mr == null) return;

        // Choose a cycling base material if available; else default or existing
        Material baseMat = (segmentColorMaterials != null && segmentColorMaterials.Length > 0)
            ? segmentColorMaterials[colorIndex % segmentColorMaterials.Length]
            : (mr.sharedMaterial != null ? mr.sharedMaterial : defaultMaterial);

        mr.sharedMaterial = baseMat;

        var rend = (Renderer)mr;

        // Store base
        originalBaseMaterials[rend] = baseMat;

        // Apply per-segment tint
        if (segmentColorPalette != null && segmentColorPalette.Length > 0)
        {
            Color unique = segmentColorPalette[colorIndex % segmentColorPalette.Length];
            colorIndex++;

            var block = new MaterialPropertyBlock();
            block.SetColor("_Color", unique);
            rend.SetPropertyBlock(block);
            originalBlocks[rend] = block;
        }
        else
        {
            // Ensure no stale MPB
            rend.SetPropertyBlock(null);
            originalBlocks.Remove(rend);
        }

        autoColorTargets.Add(rend);

        // Tag the owner as AutoColor (if present)
        var tag = mr.GetComponentInParent<CTVisualTag>();
        if (tag != null) tag.style = CTVisualTag.VisualStyle.AutoColor;
    }
}
