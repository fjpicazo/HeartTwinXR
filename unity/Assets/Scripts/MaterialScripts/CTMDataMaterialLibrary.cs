using UnityEngine;
using System.Collections.Generic;
using System.IO;
using System.Text; 

/// <summary>
/// Manages CT3DMaterialApplicator instances per folder/path.
/// Acts as the central controller for windowing settings.
/// </summary>
public class CTDataMaterialLibrary : MonoBehaviour
{
    [Header("CT Projector Material (for new applicators)")]
    [SerializeField] private Material projectorMaterialAsset;  

    [Header("CT File Names")]
    [SerializeField] private string metaName = "ct_volume.json";
    [SerializeField] private string rawName  = "ct_volume.bytes";

    private readonly Dictionary<string, Entry> _byPath = new();
    private readonly Dictionary<GameObject, string> _objToPath = new();

    // --- These MUST match your Python script's normalization range ---
    private const float SCRIPT_HU_MIN = -1000f;
    private const float SCRIPT_HU_MAX = 2000f;
    private const float SCRIPT_HU_RANGE = SCRIPT_HU_MAX - SCRIPT_HU_MIN; // 3000f

    // --- Public properties for the UI controller ---
    [Header("Current Window State (HU)")]
    public float CurrentLevel { get; private set; } = 40f;  // Default to Soft Tissue Level
    public float CurrentWidth { get; private set; } = 400f; // Default to Soft Tissue Width
    
    // Shader property IDs
    private static readonly int ID_ClampMin = Shader.PropertyToID("_ClampMin");
    private static readonly int ID_ClampMax = Shader.PropertyToID("_ClampMax");

    private class Entry
    {
        public CT3DMaterialApplicator app;
        public int refCount;
        public bool valid;
        public GameObject go;
    }

    private void Start()
    {
        // Set the initial state on load
        SetWindowLevelAndWidth(CurrentLevel, CurrentWidth);
    }
    
    // -----------------------------------------------------------------
    // --- ⬇️ PUBLIC COMMANDS FOR YOUR UI ⬇️ ---
    // -----------------------------------------------------------------

    /// <summary>
    /// Sets the Level (center) of the HU window.
    /// </summary>
    public void SetLevel(float newLevel)
    {
        SetWindowLevelAndWidth(newLevel, CurrentWidth);
    }

    /// <summary>
    /// Sets the Width (range) of the HU window.
    /// </summary>
    public void SetWidth(float newWidth)
    {
        SetWindowLevelAndWidth(CurrentLevel, newWidth);
    }

    /// <summary>
    /// Central function to set the window and broadcast the change.
    /// </summary>
    public void SetWindowLevelAndWidth(float level, float width)
    {
        CurrentLevel = level;
        CurrentWidth = Mathf.Max(width, 1f); // Ensure width is at least 1

        // 1. Convert Level/Width to HU Min/Max
        float huMin = CurrentLevel - (CurrentWidth / 2f);
        float huMax = CurrentLevel + (CurrentWidth / 2f);

        // 2. Convert HU values to the shader's [0,1] clamp values
        float clampMin = (huMin - SCRIPT_HU_MIN) / SCRIPT_HU_RANGE;
        float clampMax = (huMax - SCRIPT_HU_MIN) / SCRIPT_HU_RANGE;

        // 3. Broadcast this new setting to all active materials
        foreach (var entry in _byPath.Values)
        {
            if (entry.valid && entry.app != null && entry.app.MaterialInstance != null)
            {
                entry.app.MaterialInstance.SetFloat(ID_ClampMin, clampMin);
                entry.app.MaterialInstance.SetFloat(ID_ClampMax, clampMax);
            }
        }
    }
    
    // --- PRESET BUTTONS (using Level/Width) ---
    
    public void SetPresetOnAll_SoftTissue()
    {
        // L=40, W=400
        SetWindowLevelAndWidth(40f, 400f);
    }

    public void SetPresetOnAll_Bone()
    {
        // L=700, W=1500
        SetWindowLevelAndWidth(700f, 1500f);
    }

    public void SetPresetOnAll_Lungs()
    {
        // L=-600, W=1500
        SetWindowLevelAndWidth(-600f, 1500f);
    }
    
    // -----------------------------------------------
    // --- (Your existing functions are below) ---
    // -----------------------------------------------

    public void RegisterForPath(GameObject obj, string path, CTVisualTag tag)
    {
        if (!obj || string.IsNullOrEmpty(path) || tag == null) return;

        if (_objToPath.TryGetValue(obj, out var oldPath) && oldPath != path)
        {
            InternalRelease(obj, oldPath);
        }

        if (!_byPath.TryGetValue(path, out var e))
        {
            e = new Entry { refCount = 0, valid = false, app = null, go = null };

            string meta = Path.Combine(path, metaName);
            string raw  = Path.Combine(path, rawName);
            
            // Debug: Log CT volume lookup for this folder
            Debug.Log($"[CTData] Registering object '{obj.name}' for CT folder: {path}");

            if (!File.Exists(meta))
            {
                if (StreamingAssetExtractor.TryEnsureStreamingFile(meta, out string persistentMeta))
                    meta = persistentMeta;
            }

            if (!File.Exists(raw))
            {
                if (StreamingAssetExtractor.TryEnsureStreamingFile(raw, out string persistentRaw))
                    raw = persistentRaw;
            }
            
            if (File.Exists(meta) && File.Exists(raw) && projectorMaterialAsset != null)
            {
                Debug.Log($"[CTData] ✅ CT volume files found in '{path}'. Initializing CT3DMaterialApplicator...");
                
                var go  = new GameObject($"CT3D_{PathSafeTail(path)}");
                var app = go.AddComponent<CT3DMaterialApplicator>();

                bool ok = app.Initialize(projectorMaterialAsset, path); 
                if (ok)
                {
                    e.app = app; e.go = go; e.valid = true;
                    Debug.Log($"[CTData] ✅ CT3DMaterialApplicator initialized successfully for '{path}'. This CT volume will be used for all objects in this folder.");

                    // 🔁 make it visible to the foreach *first*
                    _byPath[path] = e;

                    // now this will hit the new material too
                    SetWindowLevelAndWidth(CurrentLevel, CurrentWidth);
                }
                else
                {
                    Debug.LogError($"[CTData] ❌ Failed to initialize CT3DMaterialApplicator for '{path}'. Check console for details.");
                    Destroy(go);
                    e.app = null; e.go = null; e.valid = false;

                    // still record it so ref counting/unregister stays sane
                    _byPath[path] = e;
                }
            }
            else
            {
                if (!File.Exists(meta))
                    Debug.LogWarning($"[CTData] ⚠️ CT volume metadata not found: {meta}");
                if (!File.Exists(raw))
                    Debug.LogWarning($"[CTData] ⚠️ CT volume data not found: {raw}");
                if (projectorMaterialAsset == null)
                    Debug.LogWarning($"[CTData] ⚠️ Projector material asset is null. Cannot initialize CT3DMaterialApplicator.");
                
                Debug.LogWarning($"[CTData] ⚠️ CT volume files missing in '{path}'. Objects in this folder will not display CT intensity.");
                e.valid = false;
                _byPath[path] = e; // keep structure consistent
            }
        }


        e.refCount++;
        _objToPath[obj] = path;

        if (e.valid && e.app != null)
        {
            tag.SetCTMaterialApplicator(e.app);
        }
    }

    public void Unregister(GameObject obj)
    {
        if (!obj) return;
        if (!_objToPath.TryGetValue(obj, out var path)) return;

        InternalRelease(obj, path);
    }

    private void InternalRelease(GameObject obj, string path)
    {
        _objToPath.Remove(obj);

        if (_byPath.TryGetValue(path, out var e))
        {
            e.refCount = Mathf.Max(0, e.refCount - 1);
            if (e.refCount == 0)
            {
                if (e.go) Destroy(e.go);
                _byPath.Remove(path);
            }
        }
    }

    private static string PathSafeTail(string full)
    {
        if (string.IsNullOrEmpty(full)) return "empty";
        string tail = full.Replace('\\', '/');
        int idx = tail.LastIndexOf('/');
        if (idx >= 0 && idx < tail.Length - 1) tail = tail.Substring(idx + 1);
        StringBuilder sb = new(tail.Length); 
        foreach (char c in tail)
        {
            if (char.IsLetterOrDigit(c) || c == '-' || c == '_' || c == '.')
                sb.Append(c);
            else
                sb.Append('_');
        }
        return sb.ToString();
    }
}
