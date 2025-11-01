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

    [Header("CT Volume Projector")]
    public Material projectorMaterialAsset; // <- assign your CT/VolumeProjector3D_* material

    private OrganLibraryData currentLibrary;

    // Track spawned parts by (group, part) -> objectId
    private readonly Dictionary<(string group, string part), int> spawnedIDs = new();

    // Buttons for quick color sync
    private readonly Dictionary<(string group, string part), Button> partButtons = new();

    // One CT applicator per ORGAN GROUP (i.e., per scan folder)
    private readonly Dictionary<string, CT3DMaterialApplicator> ctAppsByGroup = new();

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

            // Tear down classifier UI and CT applicator
            RemoveResultsForGroup(organGroup);
            DisposeCtApplicatorForGroup(group);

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

                // Ensure CT applicator exists for this group (once we know the folder)
                EnsureCtApplicatorForGroup(organGroup);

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

            // If group is now empty → tear down UI + CT applicator
            if (!GroupHasAnySpawned(group))
            {
                RemoveResultsForGroup(organGroup);
                DisposeCtApplicatorForGroup(group);
                Debug.Log($"🧹 Group now empty → disposed CT applicator for: {group}");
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

        // Ensure CT applicator for this group
        EnsureCtApplicatorForGroup(organGroup);
 

        // If first in group → show results panel
        if (!hadAnyBefore)
            ShowResultsForGroupIfPresent(organGroup);
    }

    // ---------------------------------------------------------------------
    // 🧪 Spawning helper
    // ---------------------------------------------------------------------
    private int SpawnPart(OrganGroupData organGroup, OrganPartData part)
    {
        string group  = organGroup.organName;
        string folder = TryGetFolderPathForGroup(organGroup); // null for prefab-only groups

        // Runtime OBJ path
        if (!string.IsNullOrEmpty(part.filePath))
        {
            var loader = FindObjectOfType<RuntimeCtScanLoader>();
            if (!loader) { Debug.LogError("❌ RuntimeCtScanLoader not found"); return -1; }

            // Your loader should return the spawned object ID (or you can map from GameObject).
            int id = loader.LoadCtModel(part.filePath);
  
            return id;
        }

        // Prefab path (hand folder directly on spawn)
        if (part.organPartPrefab)
            return objectManager.SpawnCTPrefab(part.organPartPrefab, part.organPartName, folder);

        Debug.LogWarning($"⚠️ No prefab or file path for {group}/{part.organPartName}");
        return -1;
    }


    // ---------------------------------------------------------------------
    // 🧊 CT Applicator lifecycle (per group)
    // ---------------------------------------------------------------------
    private CT3DMaterialApplicator EnsureCtApplicatorForGroup(OrganGroupData organGroup)
    {
        string group = organGroup.organName;
        if (ctAppsByGroup.ContainsKey(group)) return ctAppsByGroup[group];

        string folder = TryGetFolderPathForGroup(organGroup);
        if (string.IsNullOrEmpty(folder))
        {
            Debug.Log($"[CT] No folder for group '{group}' (likely prefabs only) — skipping CT applicator.");
            return null;
        }

        string meta = Path.Combine(folder, "ct_volume.json");
        string raw  = Path.Combine(folder, "ct_volume.bytes");
        if (!File.Exists(meta) || !File.Exists(raw))
        {
            Debug.Log($"[CT] Missing ct_volume files in '{folder}' — skipping CT applicator for '{group}'.");
            return null;
        }

        if (!projectorMaterialAsset)
        {
            Debug.LogWarning($"[CT] projectorMaterialAsset not set — cannot create applicator for '{group}'.");
            return null;
        }

        var go = new GameObject($"CT3D_{group}");
        var app = go.AddComponent<CT3DMaterialApplicator>();
        if (!app.Initialize(projectorMaterialAsset, folder))
        {
            Debug.LogError($"[CT] Failed to initialize applicator for '{group}'.");
            Destroy(go);
            return null;
        }

        ctAppsByGroup[group] = app;
        Debug.Log($"🧩 CT applicator created for group '{group}' (folder: {folder}).");
        return app;
    }

    private void DisposeCtApplicatorForGroup(string group)
    {
        if (ctAppsByGroup.TryGetValue(group, out var app) && app)
        {
            Destroy(app.gameObject);
        }
        ctAppsByGroup.Remove(group);
    }

    // Optionally call this if you ever hard-reset everything
    private void DisposeAllCtApplicators()
    {
        foreach (var kv in ctAppsByGroup)
            if (kv.Value) Destroy(kv.Value.gameObject);
        ctAppsByGroup.Clear();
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
        // Prefer any runtime-loaded file path; all parts should share the same folder
        foreach (var p in organGroup.parts)
            if (!string.IsNullOrEmpty(p.filePath))
                return Path.GetDirectoryName(p.filePath);
        return null; // preloaded prefabs only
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
