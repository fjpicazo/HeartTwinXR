using UnityEngine;
using System.Collections.Generic;
using System.IO;

/// Manages CT3DMaterialApplicator instances per folder/path
/// - On first object for a path: if ct data exists, create applicator and bind to the object.
/// - On subsequent objects for the same path: reuse applicator.
/// - When last object for a path is unregistered: destroy applicator GameObject.
///
/// Expectation: CTObjectManager already hands a non-empty, sanitized path string.
public class CTDataMaterialLibrary : MonoBehaviour
{
    [Header("CT Projector Material (for new applicators)")]
    [SerializeField] private Material projectorMaterialAsset;  // assign your VolumeProjector3D material

    // File names we look for (meta/raw)
    [Header("CT File Names")]
    [SerializeField] private string metaName = "ct_volume.json";
    [SerializeField] private string rawName  = "ct_volume.bytes";

    // Cache of path -> applicator entry
    private readonly Dictionary<string, Entry> _byPath = new();
    // Track object -> path (to release on unregistration)
    private readonly Dictionary<GameObject, string> _objToPath = new();

    private class Entry
    {
        public CT3DMaterialApplicator app;
        public int refCount;
        public bool valid;    // true if ct data existed and initializer succeeded
        public GameObject go; // host GO for cleanup
    }

    /// Register an object for CT path. If CT data exists:
    ///  - Ensure/reuse applicator for the path
    ///  - Bind applicator to the object's CTVisualTag
    /// If CT data not found: no-op (but still records obj->path so release is consistent).
    public void RegisterForPath(GameObject obj, string path, CTVisualTag tag)
    {
        if (!obj || string.IsNullOrEmpty(path) || tag == null) return;

        // Already registered? Release old, then rebind (defensive)
        if (_objToPath.TryGetValue(obj, out var oldPath) && oldPath != path)
        {
            InternalRelease(obj, oldPath);
        }

        // Ensure entry
        if (!_byPath.TryGetValue(path, out var e))
        {
            e = new Entry { refCount = 0, valid = false, app = null, go = null };

            // Check for ct files
            string meta = Path.Combine(path, metaName);
            string raw  = Path.Combine(path, rawName);
            if (File.Exists(meta) && File.Exists(raw) && projectorMaterialAsset != null)
            {
                // Create applicator GameObject
                var go = new GameObject($"CT3D_{PathSafeTail(path)}");
                var app = go.AddComponent<CT3DMaterialApplicator>();
                bool ok = app.Initialize(projectorMaterialAsset, path);
                if (ok)
                {
                    e.app   = app;
                    e.go    = go;
                    e.valid = true;
                }
                else
                {
                    Debug.LogError($"[CTData] Failed to initialize CT3DMaterialApplicator for '{path}'.");
                    Destroy(go);
                    e.app = null; e.go = null; e.valid = false;
                }
            }
            else
            {
                // No CT data or missing projector material: leave as invalid
                e.valid = false;
            }

            _byPath[path] = e;
        }

        // Bump ref count & remember mapping
        e.refCount++;
        _objToPath[obj] = path;

        // If we have a valid applicator, bind it to this object's tag
        if (e.valid && e.app != null)
        {
            tag.SetCTMaterialApplicator(e.app);
        }
        // If invalid: do nothing (per requirements)
    }

    /// Unregister an object. If path entry hits zero, destroy applicator.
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
                // no more users → destroy applicator and remove entry
                if (e.go) Destroy(e.go);
                _byPath.Remove(path);
                // Debug.Log($"[CTData] Disposed CT applicator for '{path}'.");
            }
            else
            {
                _byPath[path] = e; // update back just in case (struct-like handling)
            }
        }
    }

    // Utility: make a short, filesystem-safe-ish tail for name
    private static string PathSafeTail(string full)
    {
        if (string.IsNullOrEmpty(full)) return "empty";
        // Try get last folder/file name
        string tail = full.Replace('\\', '/');
        int idx = tail.LastIndexOf('/');
        if (idx >= 0 && idx < tail.Length - 1) tail = tail.Substring(idx + 1);
        // Clean to a simple token
        System.Text.StringBuilder sb = new(tail.Length);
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
