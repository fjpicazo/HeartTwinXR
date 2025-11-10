// ======================= CTGroupManager.cs =======================
using UnityEngine;
using System.Collections.Generic;
using System.IO;
using Dummiesman;

// Manages group parent creation, bounds calculation, and positioning for CT object folders.
// Handles all folder/group positioning logic.
public class CTGroupManager
{
    // === Group Centering ===
    // Track group parents for each folder path
    private readonly Dictionary<string, GameObject> folderToGroupParent = new();
    // Track objects in each folder group
    private readonly Dictionary<string, List<GameObject>> folderToObjects = new();
    // Track if bounds have been computed for each folder (to avoid recomputation)
    private readonly HashSet<string> folderBoundsComputed = new();

    private readonly GameObject ctRootParent;
    private readonly Transform groupSpawnPosition;
    private readonly GameObject ctObjectBasePrefab;
    private readonly CTObjectRegistry registry;

    public CTGroupManager(GameObject ctRootParent, Transform groupSpawnPosition, GameObject ctObjectBasePrefab, CTObjectRegistry registry)
    {
        this.ctRootParent = ctRootParent;
        this.groupSpawnPosition = groupSpawnPosition;
        this.ctObjectBasePrefab = ctObjectBasePrefab;
        this.registry = registry;
    }

    // ======================================================================
    // GROUP PARENT MANAGEMENT
    // ======================================================================

    // Get or create a group parent GameObject for a folder path.
    // On first creation, calculates bounds from ALL files in folder and sets position ONCE.
    // Position is NEVER updated after initialization.
    public GameObject GetOrCreateGroupParent(string folderPath)
    {
        if (string.IsNullOrEmpty(folderPath))
        {
            return ctRootParent;
        }

        // Check if group parent already exists
        if (folderToGroupParent.TryGetValue(folderPath, out GameObject existingParent))
        {
            if (existingParent != null)
                return existingParent;
            else
                folderToGroupParent.Remove(folderPath);
        }

        string folderName = Path.GetFileName(folderPath) ?? "Unknown_Group";
        GameObject groupParent = new GameObject($"{folderName}_Group");
        groupParent.transform.SetParent(ctRootParent.transform, false);
        groupParent.transform.localScale = Vector3.one; // Ensure group parent has uniform scale
        
        // Initialize folder tracking
        folderToGroupParent[folderPath] = groupParent;
        folderToObjects[folderPath] = new List<GameObject>();

        // Calculate bounds from ALL files in folder and set position ONCE
        // This happens BEFORE any objects are spawned, so position is set correctly from the start
        if (!folderBoundsComputed.Contains(folderPath))
        {
            InitializeGroupParentPosition(folderPath, groupParent);
        }

        Debug.Log($"📦 Created group parent: {folderName}_Group at position {groupParent.transform.position}");
        return groupParent;
    }

    // Get the group parent GameObject for a given object (if it has a folder path).
    public GameObject GetGroupParentForObject(GameObject obj)
    {
        int objId = registry.GetIdByObject(obj);
        if (objId == -1) return ctRootParent;

        if (registry.TryGetPathForId(objId, out string folderPath) && !string.IsNullOrEmpty(folderPath))
        {
            if (folderToGroupParent.TryGetValue(folderPath, out GameObject groupParent))
                return groupParent;
        }

        return ctRootParent;
    }

    // Initialize group parent position based on bounds from ALL files in folder.
    // Calculate where objects are, find where they should be, move parent.
    private void InitializeGroupParentPosition(string folderPath, GameObject groupParent)
    {
        if (string.IsNullOrEmpty(folderPath) || groupParent == null)
            return;

        if (folderBoundsComputed.Contains(folderPath))
            return;

        // Calculate bounds from ALL files/prefabs (group parent is currently at origin)
        Bounds combinedBounds = CalculateBoundsFromAllFilesInFolder(folderPath, groupParent);
        
        // If no .obj files found, bounds will be zero - we'll calculate from first spawned object instead
        if (combinedBounds.size == Vector3.zero)
        {
            Debug.Log($"📦 No .obj files in {folderPath}, will calculate bounds from first spawned object");
            // Don't mark as computed yet - we'll compute when first object is spawned
            return;
        }

        // Set position based on calculated bounds
        SetGroupParentPositionFromBounds(groupParent, combinedBounds, folderPath);
        folderBoundsComputed.Add(folderPath);
    }

    // Set group parent position based on calculated bounds.
    private void SetGroupParentPositionFromBounds(GameObject groupParent, Bounds bounds, string folderPath)
    {
        // Where we want the back-right corner to be (world space)
        Vector3 targetPos = groupSpawnPosition != null ? groupSpawnPosition.position : Vector3.zero;
        
        // Where the back-right corner currently is (world space)
        Vector3 currentCorner = MeshBoundsCalculator.GetBackRightCorner(bounds);
        
        // How much to move the group parent in world space
        Vector3 worldOffset = targetPos - currentCorner;
        
        // Convert world offset to local offset relative to ctRootParent
        Vector3 currentWorldPos = groupParent.transform.position;
        Vector3 newWorldPos = currentWorldPos + worldOffset;
        
        // Convert to local position relative to parent
        if (groupParent.transform.parent != null)
        {
            groupParent.transform.localPosition = groupParent.transform.parent.InverseTransformPoint(newWorldPos);
        }
        else
        {
            groupParent.transform.position = newWorldPos;
        }
        
        Debug.Log($"✅ {Path.GetFileName(folderPath)}: corner at {currentCorner}, target {targetPos}, moved parent by {worldOffset} to worldPos {groupParent.transform.position}, localPos {groupParent.transform.localPosition}");
    }

    // Calculate combined bounds from all .obj files and prefabs in a folder.
    // Load each file/prefab, create temp object, get bounds, combine them.
    private Bounds CalculateBoundsFromAllFilesInFolder(string folderPath, GameObject groupParent)
    {
        List<GameObject> tempObjects = new List<GameObject>();

        // First, try .obj files
        if (Directory.Exists(folderPath))
        {
            string[] objFiles = Directory.GetFiles(folderPath, "*.obj");
            foreach (string objFile in objFiles)
            {
                try
                {
                    GameObject loaded = new OBJLoader().Load(objFile);
                    if (loaded == null) continue;

                    MeshFilter mf = loaded.GetComponentInChildren<MeshFilter>();
                    if (mf == null || mf.sharedMesh == null)
                    {
                        Object.Destroy(loaded);
                        continue;
                    }

                    // Create temp object same way as SpawnCTObjectInternal to get accurate bounds
                    GameObject tempObj = Object.Instantiate(ctObjectBasePrefab, groupParent.transform);
                    tempObj.transform.localPosition = Vector3.zero;
                    tempObj.transform.localRotation = Quaternion.identity;
                    tempObj.transform.localScale = Vector3.one;

                    // Setup mesh renderer for bounds calculation
                    Transform renderChild = CTObjectUtils.GetOrCreateImmediateChild(tempObj.transform, "RenderChild");
                    MeshFilter tempMf = renderChild.gameObject.AddComponent<MeshFilter>();
                    MeshRenderer tempMr = renderChild.gameObject.AddComponent<MeshRenderer>();
                    tempMf.sharedMesh = mf.sharedMesh;
                    tempMr.enabled = true; // Must be enabled for bounds calculation

                    tempObjects.Add(tempObj);
                    Object.Destroy(loaded);
                }
                catch (System.Exception e)
                {
                    Debug.LogWarning($"⚠️ Failed to load {objFile}: {e.Message}");
                }
            }
        }

        // Also try to get prefabs from OrganLibraryManager (for prefab-only folders)
        // CalculateBoundsFromPrefabs will skip groups that use .obj files (usesObjFiles = true)
        tempObjects.AddRange(CalculateBoundsFromPrefabs(folderPath, groupParent));

        if (tempObjects.Count == 0)
            return new Bounds(Vector3.zero, Vector3.zero);

        // Get combined bounds in world space
        Bounds bounds = MeshBoundsCalculator.CalculateCombinedBoundsFromObjects(tempObjects);

        // Cleanup
        foreach (GameObject obj in tempObjects)
            if (obj != null) Object.Destroy(obj);

        return bounds;
    }

    // Calculate bounds from prefabs in OrganLibraryManager for a given folder/group name.
    // Now loads prefabs from Resources using filePath (unified with runtime objects).
    private List<GameObject> CalculateBoundsFromPrefabs(string folderPath, GameObject groupParent)
    {
        List<GameObject> tempObjects = new List<GameObject>();
        
        // Try to find OrganLibraryManager and get prefabs for this folder
        OrganLibraryManager libManager = Object.FindObjectOfType<OrganLibraryManager>();
        if (libManager == null) return tempObjects;

        // Normalize folder path for comparison
        string normalizedPath = folderPath.Replace("\\", "/");
        OrganLibraryData[] libraries = { libManager.uploadedLibrary, libManager.preloadedLibrary, libManager.highResLibrary };
        
        // Search through all libraries for matching organ group
        foreach (var library in libraries)
        {
            if (library?.organs == null) continue;
            
            foreach (var organGroup in library.organs)
            {
                // Skip groups that use .obj files (they're handled in CalculateBoundsFromAllFilesInFolder)
                if (organGroup.usesObjFiles)
                    continue;

                // Match by folderPath (preferred) or by folder name
                bool matches = false;
                if (!string.IsNullOrEmpty(organGroup.folderPath))
                {
                    string normalizedGroupPath = organGroup.folderPath.Replace("\\", "/");
                    matches = normalizedGroupPath == normalizedPath || 
                              normalizedPath.EndsWith(normalizedGroupPath) ||
                              normalizedGroupPath.EndsWith(normalizedPath);
                }
                
                if (!matches)
                {
                    // Fallback: match by organ name or folder name
                    string folderName = Path.GetFileName(folderPath) ?? folderPath;
                    matches = organGroup.organName == folderName || 
                              normalizedPath.EndsWith(organGroup.organName);
                }
                
                if (!matches) continue;

                // Use folderPath from organGroup (set during startup conversion)
                string groupFolderPath = !string.IsNullOrEmpty(organGroup.folderPath) 
                    ? organGroup.folderPath 
                    : folderPath;

                // Load and instantiate all prefabs in this group to calculate combined bounds
                foreach (var part in organGroup.parts)
                {
                    if (string.IsNullOrEmpty(part.filePath) || !part.filePath.EndsWith(".prefab"))
                        continue;

                    try
                    {
                        // Convert filesystem path to Resources path and load prefab
                        string resourcesPath = AssetPathUtils.GetResourcesPathFromFilesystemPath(part.filePath);
                        if (string.IsNullOrEmpty(resourcesPath))
                        {
                            Debug.LogWarning($"⚠️ Prefab path not in Resources folder: {part.filePath}");
                            continue;
                        }

                        GameObject prefab = Resources.Load<GameObject>(resourcesPath);
                        if (prefab == null)
                        {
                            Debug.LogWarning($"⚠️ Prefab not found in Resources: {resourcesPath}");
                            continue;
                        }

                        // Instantiate prefab same way as SpawnCTPrefab (preserves original transforms)
                        GameObject tempPrefab = Object.Instantiate(prefab, groupParent.transform);
                        tempPrefab.name = "TempBounds_" + part.organPartName;
                        tempObjects.Add(tempPrefab);
                    }
                    catch (System.Exception e)
                    {
                        Debug.LogWarning($"⚠️ Failed to load/instantiate prefab {part.organPartName}: {e.Message}");
                    }
                }
                
                // Found matching group with prefabs, return early
                if (tempObjects.Count > 0) return tempObjects;
            }
        }

        return tempObjects;
    }

    // Add an object to folder group tracking.
    // If bounds weren't computed yet (no .obj files), calculate from spawned objects.
    public void AddObjectToFolderGroup(GameObject obj, string folderPath)
    {
        if (string.IsNullOrEmpty(folderPath) || !folderToObjects.TryGetValue(folderPath, out var objects))
            return;
        
        objects.Add(obj);
        
        // If bounds weren't computed (no .obj files), calculate from spawned objects
        if (!folderBoundsComputed.Contains(folderPath) && folderToGroupParent.TryGetValue(folderPath, out GameObject groupParent))
        {
            // Calculate bounds from all currently spawned objects
            Bounds combinedBounds = MeshBoundsCalculator.CalculateCombinedBoundsFromObjects(objects);
            
            if (combinedBounds.size != Vector3.zero)
            {
                SetGroupParentPositionFromBounds(groupParent, combinedBounds, folderPath);
                folderBoundsComputed.Add(folderPath);
                Debug.Log($"✅ Calculated bounds from {objects.Count} spawned objects for {folderPath}");
            }
        }
    }

    // Clean up group parent after objects are removed.
    // Bounds are not recomputed after initial calculation (as per requirement).
    public void CleanupGroupParent(string folderPath)
    {
        if (string.IsNullOrEmpty(folderPath) || !folderToObjects.TryGetValue(folderPath, out var objects))
            return;

        // Remove null entries from the list
        objects.RemoveAll(obj => obj == null);

        if (objects.Count == 0)
        {
            if (folderToGroupParent.TryGetValue(folderPath, out GameObject groupParent))
            {
                Debug.Log($"🗑️ Deleting empty group parent: {groupParent.name}");
                Object.Destroy(groupParent);
                folderToGroupParent.Remove(folderPath);
            }
            folderToObjects.Remove(folderPath);
            folderBoundsComputed.Remove(folderPath);
        }
    }

    // Remove multiple objects from a folder group.
    public void RemoveObjectsFromGroup(System.Collections.Generic.IEnumerable<GameObject> objs, string folderPath)
    {
        if (string.IsNullOrEmpty(folderPath) || !folderToObjects.TryGetValue(folderPath, out var objects))
            return;
        
        foreach (var obj in objs)
            objects.Remove(obj);
    }
}

