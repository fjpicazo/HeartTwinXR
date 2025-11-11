// ======================= OrganLibraryManager.cs =======================
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using System.Collections.Generic;
using System.IO;

public class OrganLibraryManager : MonoBehaviour
{
    [Header("Library Data Sets")]
    public OrganLibraryData uploadedLibrary;
    public OrganLibraryData preloadedLibrary;
    public OrganLibraryData highResLibrary;

    [Header("UI")]
    public GameObject organButtonPrefab;
    public Transform dynamicContentContainer;
    public Button uploadedButton;
    public Button preloadedButton;
    public Button highResButton;

    [Header("Object Controller")]
    public CTObjectManager objectManager;

    private OrganLibraryData currentLibrary;

    // Track spawned parts by (group, part) -> objectId
    private readonly Dictionary<(string group, string part), int> spawnedIDs = new();

    // Buttons for quick color sync
    private readonly Dictionary<(string group, string part), Button> partButtons = new();

    void Awake()
    {
        // Convert asset paths to filesystem paths at startup
        ConvertAssetPathsToFilesystemPaths();
    }

    void Start()
    {
        if (preloadedButton != null)
            preloadedButton.onClick.AddListener(() => PopulateUI(preloadedLibrary));

        if (highResButton != null)
            highResButton.onClick.AddListener(() => PopulateUI(highResLibrary));

        if (uploadedButton != null)
            uploadedButton.onClick.AddListener(() => PopulateUIFromRuntimeLoadDirect());
    }

    // ---------------------------------------------------------------------
    // 🎨 UI helpers
    // ---------------------------------------------------------------------
    private void SetButtonColor(Button button, bool isActive)
    {
        if (button == null) return;

        ColorBlock colors = button.colors;
        Color normal = new Color32(255, 255, 255, 255);
        Color active = new Color32(100, 200, 255, 255);
        colors.normalColor = isActive ? active : normal;
        colors.highlightedColor = isActive ? active : normal;
        colors.pressedColor = isActive ? active : normal;
        button.colors = colors;
    }

    // ---------------------------------------------------------------------
    // 📚 Populate Category UI
    // ---------------------------------------------------------------------
    public void PopulateUI(OrganLibraryData library)
    {
        // Clear UI
        foreach (Transform child in dynamicContentContainer)
            Destroy(child.gameObject);
        partButtons.Clear();

        currentLibrary = library;
        if (library == null || library.organs == null)
        {
            Debug.LogWarning("Organ library is empty or not assigned.");
            return;
        }

        foreach (OrganGroupData organGroup in library.organs)
        {
            GameObject groupButtonGO = Instantiate(organButtonPrefab, dynamicContentContainer);
            TextMeshProUGUI label = groupButtonGO.GetComponentInChildren<TextMeshProUGUI>();
            if (label != null) label.text = organGroup.organName;

            Button groupButton = groupButtonGO.GetComponent<Button>();
            groupButton.onClick.AddListener(() => ExpandOrganGroup(organGroup));
        }
    }

    // ---------------------------------------------------------------------
    // 🔹 “My Models” section (runtime-loaded library)
    // ---------------------------------------------------------------------
    public void PopulateUIFromRuntimeLoadDirect()
    {
        foreach (Transform child in dynamicContentContainer)
            Destroy(child.gameObject);
        partButtons.Clear();

        RuntimeCtScanLoader loader = FindObjectOfType<RuntimeCtScanLoader>();
        if (loader == null || loader.runtimeLibrary == null || loader.runtimeLibrary.organs == null)
        {
            Debug.LogWarning("⚠️ No runtime organ library found — load a CT model folder first.");
            return;
        }

        Debug.Log($"📚 Populating 'My Models' with {loader.runtimeLibrary.organs.Count} runtime groups...");
        PopulateUI(loader.runtimeLibrary);
    }

    // ---------------------------------------------------------------------
    // 📦 Expand Organ Group
    // ---------------------------------------------------------------------
    void ExpandOrganGroup(OrganGroupData organGroup)
    {
        foreach (Transform child in dynamicContentContainer)
            Destroy(child.gameObject);

        partButtons.Clear();

        // === FULL MODEL BUTTON ===
        GameObject fullButtonGO = Instantiate(organButtonPrefab, dynamicContentContainer);
        TextMeshProUGUI fullLabel = fullButtonGO.GetComponentInChildren<TextMeshProUGUI>();
        if (fullLabel != null) fullLabel.text = organGroup.organName + " (Full Model)";

        Button fullButton = fullButtonGO.GetComponent<Button>();
        bool isFullActive = GroupHasAnySpawned(organGroup.organName);
        SetButtonColor(fullButton, isFullActive);

        fullButton.onClick.AddListener(() =>
        {
            ToggleFullOrgan(organGroup, fullButton);
        });

        // === INDIVIDUAL PART BUTTONS ===
        foreach (OrganPartData part in organGroup.parts)
        {
            GameObject partButtonGO = Instantiate(organButtonPrefab, dynamicContentContainer);
            TextMeshProUGUI partLabel = partButtonGO.GetComponentInChildren<TextMeshProUGUI>();
            if (partLabel != null) partLabel.text = part.organPartName;

            Button partButton = partButtonGO.GetComponent<Button>();
            bool isPartActive = spawnedIDs.ContainsKey((organGroup.organName, part.organPartName));
            SetButtonColor(partButton, isPartActive);

            partButtons[(organGroup.organName, part.organPartName)] = partButton;

            partButton.onClick.AddListener(() =>
            {
                ToggleOrganPart(organGroup, part, partButton);
            });
        }
    }

    // ---------------------------------------------------------------------
    // 🧩 TOGGLE: Full Organ (spawn/delete whole section)
    // ---------------------------------------------------------------------
    void ToggleFullOrgan(OrganGroupData organGroup, Button button)
    {
        string group = organGroup.organName;
        var fullKey = (group, "_FULL_");

        // If currently active → delete everything
        if (GroupHasAnySpawned(group))
        {
            // Remove all parts for this group
            var keysToRemove = new List<(string,string)>();
            foreach (var kv in spawnedIDs)
                if (kv.Key.Item1 == group) keysToRemove.Add(kv.Key);

            foreach (var key in keysToRemove)
            {
                objectManager.RemoveCTObject(spawnedIDs[key]);
                spawnedIDs.Remove(key);

                if (partButtons.TryGetValue(key, out var partBtn))
                    SetButtonColor(partBtn, false);
            }

            SetButtonColor(button, false);
            Debug.Log($"🗑️ Unloaded organ group: {group}");

            // Results UI stays (or clear if you want)
            RemoveResultsForGroup(organGroup);
            return;
        }

        // Otherwise → spawn all parts (missing ones)
        bool allSpawned = true;
        foreach (OrganPartData part in organGroup.parts)
        {
            var partKey = (group, part.organPartName);
            if (spawnedIDs.ContainsKey(partKey))
                continue;

            int id = SpawnPart(organGroup, part);
            if (id != -1)
            {
                spawnedIDs[partKey] = id;
                if (partButtons.TryGetValue(partKey, out var partBtn))
                    SetButtonColor(partBtn, true);
            }
            else
            {
                allSpawned = false;
            }
        }

        if (allSpawned)
        {
            spawnedIDs[fullKey] = -1;
            SetButtonColor(button, true);
            Debug.Log($"✅ Fully loaded organ group: {group}");
            ShowToast($"{group} loaded.", 2.5f);
            ShowResultsForGroupIfPresent(organGroup);
        }
        else
        {
            SetButtonColor(button, false);
            Debug.Log($"🟡 Partially loaded organ group: {group}");
            ShowToast($"{group} partially loaded. Check console.", 3f);
        }
    }

    // ---------------------------------------------------------------------
    // 🧩 TOGGLE: Individual Organ Part
    // ---------------------------------------------------------------------
    void ToggleOrganPart(OrganGroupData organGroup, OrganPartData part, Button button)
    {
        string group = organGroup.organName;
        var key = (group, part.organPartName);

        // Delete existing
        if (spawnedIDs.ContainsKey(key))
        {
            objectManager.RemoveCTObject(spawnedIDs[key]);
            spawnedIDs.Remove(key);
            SetButtonColor(button, false);
            Debug.Log($"🗑️ Removed part: {group}/{part.organPartName}");

            // If group is now empty → tear down results (no material-applicator logic here)
            if (!GroupHasAnySpawned(group))
            {
                RemoveResultsForGroup(organGroup);
                Debug.Log($"🧹 Group now empty: {group}");
            }
            return;
        }

        // Spawn new
        bool hadAnyBefore = GroupHasAnySpawned(group);

        int newID = SpawnPart(organGroup, part);
        if (newID == -1) return;

        spawnedIDs[key] = newID;
        SetButtonColor(button, true);
        Debug.Log($"✅ Spawned part: {group}/{part.organPartName}");
        ShowToast($"{part.organPartName} loaded.", 2f);

        // If first in group → show results panel (optional)
        if (!hadAnyBefore)
            ShowResultsForGroupIfPresent(organGroup);
    }

    // ---------------------------------------------------------------------
    // 🧪 Spawning helper
    // ---------------------------------------------------------------------
    private int SpawnPart(OrganGroupData organGroup, OrganPartData part)
    {
        string group = organGroup.organName;

        if (string.IsNullOrEmpty(part.filePath))
        {
            Debug.LogWarning($"⚠️ No file path for {group}/{part.organPartName}");
            return -1;
        }

        // Use group's folderPath if available (set during startup conversion), otherwise extract from part
        string folderPath = !string.IsNullOrEmpty(organGroup.folderPath) 
            ? organGroup.folderPath 
            : Path.GetDirectoryName(part.filePath);

        // Check if this group uses .obj files or prefabs
        if (organGroup.usesObjFiles)
        {
            // Use .obj file loading (same as runtime objects)
            var loader = FindObjectOfType<RuntimeCtScanLoader>();
            if (!loader)
            {
                Debug.LogError("❌ RuntimeCtScanLoader not found");
                return -1;
            }

            // For .obj files, filePath should point to the .obj file
            // If it's a prefab path, construct the .obj path from folderPath and part name
            string objPath = part.filePath;
            if (part.filePath.EndsWith(".prefab"))
            {
                // Construct .obj path from folder and part name
                objPath = Path.Combine(folderPath, part.organPartName + ".obj");
            }

            string resolvedFolderPath = folderPath;
            if (StreamingAssetExtractor.TryEnsureStreamingFile(objPath, out string persistentObjPath))
            {
                objPath = persistentObjPath;
                resolvedFolderPath = Path.GetDirectoryName(persistentObjPath);
            }
            else if (!File.Exists(objPath))
            {
                Debug.LogWarning($"⚠️ OBJ file not found for {group}/{part.organPartName}: {objPath}");
                return -1;
            }

            // Update stored paths so downstream systems read from the persistent copy.
            if (!string.IsNullOrEmpty(resolvedFolderPath))
            {
                organGroup.folderPath = resolvedFolderPath;
                folderPath = resolvedFolderPath;
            }
            part.filePath = objPath;

            // Load CT model using .obj file
            int id = loader.LoadCtModel(objPath);
            return id;
        }
        else
        {
            // Use prefab loading
            if (part.filePath.EndsWith(".prefab"))
            {
                // Convert filesystem path to Resources path for loading
                string resourcesPath = AssetPathUtils.GetResourcesPathFromFilesystemPath(part.filePath);
                
                if (string.IsNullOrEmpty(resourcesPath))
                {
                    Debug.LogError($"❌ Prefab path is not in Resources folder: {part.filePath}");
                    return -1;
                }

                // Load prefab from Resources
                GameObject prefab = Resources.Load<GameObject>(resourcesPath);
                if (prefab == null)
                {
                    Debug.LogError($"❌ Prefab not found in Resources: {resourcesPath} (from {part.filePath})");
                    return -1;
                }

                // Spawn using the group's folder path for material/classifier lookup (unified with runtime objects)
                int id = objectManager.SpawnCTPrefab(prefab, part.organPartName, folderPath);
                return id;
            }
            else
            {
                Debug.LogWarning($"⚠️ Expected .prefab file for {group}/{part.organPartName}, got: {part.filePath}");
                return -1;
            }
        }
    }

    // ---------------------------------------------------------------------
    // 🔹 Path Conversion Helpers
    // ---------------------------------------------------------------------
    
    /// <summary>
    /// Converts all asset paths to filesystem paths in preloaded libraries at startup.
    /// This makes filePath fields consistently contain filesystem paths (like runtime objects).
    /// </summary>
    private void ConvertAssetPathsToFilesystemPaths()
    {
        // Convert paths in preloadedLibrary
        if (preloadedLibrary != null && preloadedLibrary.organs != null)
        {
            ConvertLibraryAssetPaths(preloadedLibrary);
        }

        // Convert paths in highResLibrary
        if (highResLibrary != null && highResLibrary.organs != null)
        {
            ConvertLibraryAssetPaths(highResLibrary);
        }

        // Runtime library already has filesystem paths, so skip it
    }

    /// <summary>
    /// Converts asset paths to filesystem paths for all parts in a library.
    /// Also sets the group's folderPath to the common folder containing all parts.
    /// </summary>
    private void ConvertLibraryAssetPaths(OrganLibraryData library)
    {
        foreach (OrganGroupData organGroup in library.organs)
        {
            // Skip runtime-created groups (they already have filesystem paths and folderPath)
            if (organGroup.isCreatedAtRuntime)
                continue;

            if (organGroup.parts == null || organGroup.parts.Count == 0)
                continue;

            string commonFolderPath = null;

            // Convert all part filePaths and find common folder
            foreach (OrganPartData part in organGroup.parts)
            {
                if (string.IsNullOrEmpty(part.filePath))
                    continue;

                // Check if this is an asset path (starts with "Assets/")
                if (part.filePath.StartsWith("Assets/"))
                {
                    // Convert asset path to full filesystem path using utility
                    string filesystemPath = AssetPathUtils.ConvertAssetPathToFilesystemPath(part.filePath);
                    
                    if (filesystemPath != null)
                    {
                        // Update the filePath in-memory
                        part.filePath = filesystemPath;
                        Debug.Log($"🔄 Converted asset path to filesystem: {part.filePath}");
                    }
                }

                // Extract folder path from filePath (now filesystem path)
                if (!string.IsNullOrEmpty(part.filePath))
                {
                    string partFolder = Path.GetDirectoryName(part.filePath);
                    
                    // Set common folder (all parts should be in the same folder)
                    if (commonFolderPath == null)
                    {
                        commonFolderPath = partFolder;
                    }
                    else if (commonFolderPath != partFolder)
                    {
                        // If parts are in different folders, use the parent folder or first part's folder
                        Debug.LogWarning($"⚠️ Parts in group {organGroup.organName} are in different folders. Using: {commonFolderPath}");
                    }
                }
            }

            // Set the group's folderPath for material/classifier lookup
            // Only set if not already set (may have been set by editor auto-population)
            if (!string.IsNullOrEmpty(commonFolderPath))
            {
                // Convert asset folder path to filesystem path if it's still an asset path
                if (organGroup.folderPath != null && organGroup.folderPath.StartsWith("Assets/"))
                {
                    // folderPath is already set from editor, convert it to filesystem path
                    organGroup.folderPath = AssetPathUtils.ConvertAssetPathToFilesystemPath(organGroup.folderPath);
                    Debug.Log($"📁 Converted folderPath for group {organGroup.organName}: {organGroup.folderPath}");
                }
                else if (string.IsNullOrEmpty(organGroup.folderPath))
                {
                    // folderPath not set, use common folder from parts
                    organGroup.folderPath = commonFolderPath;
                    Debug.Log($"📁 Set folderPath for group {organGroup.organName}: {commonFolderPath}");
                }
                // else: folderPath already set (possibly from editor), keep it
            }
            else if (!string.IsNullOrEmpty(organGroup.folderPath) && organGroup.folderPath.StartsWith("Assets/"))
            {
                // folderPath was set in editor but no parts found, convert it anyway
                organGroup.folderPath = AssetPathUtils.ConvertAssetPathToFilesystemPath(organGroup.folderPath);
                Debug.Log($"📁 Converted folderPath for group {organGroup.organName}: {organGroup.folderPath}");
            }
        }
    }

    // ---------------------------------------------------------------------
    // 🔹 Helpers
    // ---------------------------------------------------------------------
    private static void ShowToast(string message, float seconds)
    {
        var toast = ToastNotificationController.Instance;
        if (toast != null)
            toast.ShowToast(message, seconds);
    }

    private bool GroupHasAnySpawned(string groupName)
    {
        foreach (var kv in spawnedIDs)
            if (kv.Key.Item1 == groupName) return true;
        return false;
    }

    private string TryGetFolderPathForGroup(OrganGroupData organGroup)
    {
        // Use group's folderPath if available (set during startup conversion)
        if (!string.IsNullOrEmpty(organGroup.folderPath))
            return organGroup.folderPath;

        // Fallback: extract folder from first part's filePath
        if (organGroup.parts != null)
        {
            foreach (var p in organGroup.parts)
            {
                if (!string.IsNullOrEmpty(p.filePath))
                {
                    string folderPath = Path.GetDirectoryName(p.filePath);
                    if (!string.IsNullOrEmpty(folderPath))
                        return folderPath;
                }
            }
        }
        
        // Final fallback to organ name
        return organGroup.organName;
    }

    private void ShowResultsForGroupIfPresent(OrganGroupData organGroup)
    {
        string folderPath = TryGetFolderPathForGroup(organGroup);
        if (string.IsNullOrEmpty(folderPath)) return;

        var loader = FindObjectOfType<RuntimeCtScanLoader>();
        loader?.ShowFolderResultsIfAny(folderPath, organGroup.organName);
    }

    private void RemoveResultsForGroup(OrganGroupData organGroup)
    {
        ResultsManager.Instance?.NotifyFolderUnloaded(organGroup.organName);
    }
}
