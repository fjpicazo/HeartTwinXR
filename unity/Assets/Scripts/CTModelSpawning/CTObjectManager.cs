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
        new Color(1.0f, 0.0f, 0.66f)   // Deep Pink/Fuschia
    };
    private int colorIndex = 0; // Counter to cycle through the palette

    // CRITICAL: Dictionaries to store state for restoration
    private Dictionary<Renderer, MaterialPropertyBlock> originalBlocks =
        new Dictionary<Renderer, MaterialPropertyBlock>();
    private Dictionary<Renderer, Material> originalBaseMaterials =
        new Dictionary<Renderer, Material>();
    // ----------------------------

    private List<GameObject> ctObjects = new List<GameObject>();

    // 🔹 ID-based tracking
    private int nextID = 0;
    private Dictionary<int, GameObject> idToObject = new Dictionary<int, GameObject>();
    private Dictionary<int, List<GameObject>> idToChildren = new Dictionary<int, List<GameObject>>();

    private void Awake()
    {
        if (Instance == null)
            Instance = this;
        else
            Destroy(gameObject);

        foreach (Transform child in ctRootParent.transform)
        {
            RegisterCTObject(child.gameObject);

            MeshRenderer mr = child.GetComponent<MeshRenderer>();
            if (mr != null && mr.sharedMaterial == null && defaultMaterial != null)
                mr.sharedMaterial = defaultMaterial;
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

        // Apply mesh and unique color/material
        ApplyMeshAndMaterial(obj, mesh, mat);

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

    public int SpawnCTPrefab(GameObject prefab, string name = null)
    {
        if (prefab == null) return -1;

        GameObject obj = Instantiate(prefab, ctRootParent.transform);
        if (!string.IsNullOrEmpty(name))
            obj.name = name;

        MeshRenderer mr = obj.GetComponent<MeshRenderer>();
        if (mr != null && mr.sharedMaterial == null && defaultMaterial != null)
            mr.sharedMaterial = defaultMaterial;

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

    private void ApplyMeshAndMaterial(GameObject obj, Mesh mesh, Material mat)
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

        // --- STEP 1: Apply Base Material ---
        Renderer rend = mr;
        if (segmentColorMaterials.Length > 0)
        {
            // Apply the cycling material
            Material assignedBaseMat = segmentColorMaterials[colorIndex % segmentColorMaterials.Length];
            mr.sharedMaterial = assignedBaseMat;

            // CRITICAL: Store the assigned base material reference
            originalBaseMaterials[rend] = assignedBaseMat;
        }
        else if (mat != null)
        {
            mr.sharedMaterial = mat;
        }
        else
        {
            mr.sharedMaterial = defaultMaterial;
        }

        // --- STEP 2: Apply Unique Color via MaterialPropertyBlock ---

        if (segmentColorPalette.Length > 0)
        {
            // Get the color for this segment and advance the index
            Color uniqueColor = segmentColorPalette[colorIndex % segmentColorPalette.Length];
            colorIndex++;

            // Create and set the Property Block
            MaterialPropertyBlock block = new MaterialPropertyBlock();
            block.SetColor("_Color", uniqueColor);

            // Apply the block to the renderer
            rend.SetPropertyBlock(block);

            // Store the block reference for later material toggling
            originalBlocks[rend] = block;
        }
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
    /// Toggles between the color-coded (unique color per segment) and the single flesh texture view.
    /// </summary>
    public void ToggleColorMode()
    {
        isColorCoded = !isColorCoded;

        foreach (GameObject obj in ctObjects)
        {
            Renderer rend = obj.GetComponentInChildren<Renderer>();
            if (rend == null) continue;

            if (isColorCoded)
            {
                // SWITCH TO COLORS: Restore the unique color block AND original base material

                // 1. Restore the base segment color material (Color 1, Color 2, etc.)
                if (originalBaseMaterials.ContainsKey(rend))
                {
                    rend.sharedMaterial = originalBaseMaterials[rend];
                }

                // 2. Restore the unique color block (This restores the custom tint)
                if (originalBlocks.ContainsKey(rend))
                {
                    rend.SetPropertyBlock(originalBlocks[rend]);
                }
            }
            else
            {
                // SWITCH TO FLESH: Apply the single flesh material
                if (standardFleshMaterial != null)
                {
                    // Restore the base shared material to the universal flesh texture
                    rend.sharedMaterial = standardFleshMaterial;
                }
                // Clear the property block to ensure the flesh texture's color is fully visible
                rend.SetPropertyBlock(null);
            }
        }
    }
    // -----------------------------------

    public void RegisterCTObject(GameObject obj)
    {
        if (!ctObjects.Contains(obj))
            ctObjects.Add(obj);

        CTRowHolder holder = obj.GetComponent<CTRowHolder>() ?? obj.AddComponent<CTRowHolder>();
        holder.isOriginalObject = true;
        holder.uiSubMenu = opacityUIManager.CreateOriginalRow(obj.transform);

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
        holder.uiSubMenu = parentHolder.uiSubMenu;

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
}