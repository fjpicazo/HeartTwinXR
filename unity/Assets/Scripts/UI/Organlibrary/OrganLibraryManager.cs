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

    // 🧠 Track what has been spawned using unique identifiers
    private Dictionary<(string group, string part), int> spawnedIDs = new Dictionary<(string group, string part), int>();

    // 📋 Keep quick access to UI buttons for synchronization
    private Dictionary<(string group, string part), Button> partButtons = new Dictionary<(string group, string part), Button>();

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
    // 🎨 Helper - Button Color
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
        bool isFullActive = spawnedIDs.ContainsKey((organGroup.organName, "_FULL_"));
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
    // 🧩 TOGGLE: Full Organ
    // ---------------------------------------------------------------------
    void ToggleFullOrgan(OrganGroupData organGroup, Button button)
    {
        var fullKey = (organGroup.organName, "_FULL_");

        // If currently active → delete everything
        if (spawnedIDs.ContainsKey(fullKey))
        {
            foreach (var pair in new Dictionary<(string, string), int>(spawnedIDs))
            {
                if (pair.Key.Item1 == organGroup.organName)
                {
                    objectManager.RemoveCTObject(pair.Value);
                    spawnedIDs.Remove(pair.Key);

                    if (partButtons.TryGetValue(pair.Key, out Button partBtn))
                        SetButtonColor(partBtn, false);
                }
            }

            SetButtonColor(button, false);
            Debug.Log($"🗑️ Deleted full organ: {organGroup.organName}");

            // ✅ NEW: remove classifier panel when group becomes empty
            RemoveResultsForGroup(organGroup);

            return;
        }

        // Otherwise → spawn only missing parts
        bool allSpawned = true;

        foreach (OrganPartData part in organGroup.parts)
        {
            var partKey = (organGroup.organName, part.organPartName);
            if (spawnedIDs.ContainsKey(partKey))
                continue;

            if (part.organPartPrefab == null && string.IsNullOrEmpty(part.filePath))
            {
                Debug.LogWarning($"⚠️ Missing prefab or file path for {organGroup.organName}/{part.organPartName}");
                allSpawned = false;
                continue;
            }

            int id = -1;

            if (!string.IsNullOrEmpty(part.filePath))
            {
                RuntimeCtScanLoader loader = FindObjectOfType<RuntimeCtScanLoader>();
                if (loader != null)
                    id = loader.LoadCtModel(part.filePath);
            }
            else if (part.organPartPrefab != null)
            {
                id = objectManager.SpawnCTPrefab(part.organPartPrefab, part.organPartName);
            }

            if (id != -1)
            {
                spawnedIDs[partKey] = id;
                if (partButtons.TryGetValue(partKey, out Button partBtn))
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
            Debug.Log($"✅ Fully spawned organ group: {organGroup.organName}");
            ShowToast($"{organGroup.organName} loaded.", 2.5f);

            // ✅ NEW: show classifier panel if that folder has results
            ShowResultsForGroupIfPresent(organGroup);
        }
        else
        {
            SetButtonColor(button, false);
            Debug.Log($"🟡 Partially spawned organ group: {organGroup.organName}");
            ShowToast($"{organGroup.organName} partially loaded. Check console.", 3f);
        }
    }



    // ---------------------------------------------------------------------
    // 🧩 TOGGLE: Individual Organ Part
    // ---------------------------------------------------------------------
    void ToggleOrganPart(OrganGroupData organGroup, OrganPartData part, Button button)
    {
        var key = (organGroup.organName, part.organPartName);

        // --- Delete existing
        if (spawnedIDs.ContainsKey(key))
        {
            objectManager.RemoveCTObject(spawnedIDs[key]);
            spawnedIDs.Remove(key);
            SetButtonColor(button, false);
            Debug.Log($"🗑️ Removed part: {organGroup.organName}/{part.organPartName}");

            // ✅ NEW: if no parts remain for this group, remove panel
            if (!GroupHasAnySpawned(organGroup.organName))
            {
                RemoveResultsForGroup(organGroup);
            }
            return;
        }

        // --- Spawn new
        bool hadAnyBefore = GroupHasAnySpawned(organGroup.organName); // ✅ NEW

        int newID = -1;

        if (!string.IsNullOrEmpty(part.filePath))
        {
            RuntimeCtScanLoader loader = FindObjectOfType<RuntimeCtScanLoader>();
            if (loader != null)
            {
                newID = loader.LoadCtModel(part.filePath);
            }
            else
            {
                Debug.LogError("❌ Could not find RuntimeCtScanLoader in scene!");
                return;
            }
        }
        else if (part.organPartPrefab != null)
        {
            newID = objectManager.SpawnCTPrefab(part.organPartPrefab, part.organPartName);
        }
        else
        {
            Debug.LogWarning($"⚠️ No prefab or file path for {organGroup.organName}/{part.organPartName}");
            return;
        }

        if (newID != -1)
        {
            spawnedIDs[key] = newID;
            SetButtonColor(button, true);
            Debug.Log($"✅ Spawned runtime organ part: {organGroup.organName}/{part.organPartName}");
            ShowToast($"{part.organPartName} loaded.", 2f);

            // ✅ NEW: if this is the first spawned part for the group, show panel
            if (!hadAnyBefore)
            {
                ShowResultsForGroupIfPresent(organGroup);
            }
        }
    }



    

    // ---------------------------------------------------------------------
    // 🔹 My Models Section (unchanged)
    // ---------------------------------------------------------------------
    public void PopulateUIFromRuntimeLoadDirect()
    {
        // Clear any old buttons
        foreach (Transform child in dynamicContentContainer)
            Destroy(child.gameObject);

        // 🔍 Find the loader that built the runtime organ library
        RuntimeCtScanLoader loader = FindObjectOfType<RuntimeCtScanLoader>();

        if (loader == null || loader.runtimeLibrary == null || loader.runtimeLibrary.organs == null)
        {
            Debug.LogWarning("⚠️ No runtime organ library found — load a CT model folder first.");
            return;
        }

        Debug.Log($"📚 Populating 'My Models' with {loader.runtimeLibrary.organs.Count} runtime organ groups...");

        // Just reuse the same UI logic for normal libraries
        PopulateUI(loader.runtimeLibrary);
    }

    private static void ShowToast(string message, float seconds)
    {
        var toast = ToastNotificationController.Instance;
        if (toast != null)
            toast.ShowToast(message, seconds);
    }

    // Add inside OrganLibraryManager class

private bool GroupHasAnySpawned(string groupName)
{
    foreach (var kv in spawnedIDs)
        if (kv.Key.Item1 == groupName) return true;
    return false;
}

    private string TryGetFolderPathForGroup(OrganGroupData organGroup)
    {
        // Prefer any runtime-loaded file path; they all share the same folder
        foreach (var p in organGroup.parts)
            if (!string.IsNullOrEmpty(p.filePath))
                return Path.GetDirectoryName(p.filePath);
        return null; // preloaded prefabs only
    }

    private void ShowResultsForGroupIfPresent(OrganGroupData organGroup)
    {
        string folderPath = TryGetFolderPathForGroup(organGroup);
        if (string.IsNullOrEmpty(folderPath)) return; // nothing to read

        var loader = FindObjectOfType<RuntimeCtScanLoader>();
        loader?.ShowFolderResultsIfAny(folderPath, organGroup.organName);
    }

    private void RemoveResultsForGroup(OrganGroupData organGroup)
    {
        ResultsManager.Instance?.NotifyFolderUnloaded(organGroup.organName);
    }
}
