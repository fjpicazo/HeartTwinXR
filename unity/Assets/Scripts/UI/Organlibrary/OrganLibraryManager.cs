using UnityEngine;
using UnityEngine.UI;
using TMPro;
using System.Collections.Generic;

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

            // ✅ Add this part ↓↓↓↓↓↓↓↓↓↓↓↓↓↓↓↓↓↓↓↓↓↓↓↓↓↓↓↓↓↓↓↓↓↓↓↓↓↓↓↓↓↓↓↓↓↓↓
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
            // ✅ End of addition ↑↑↑↑↑↑↑↑↑↑↑↑↑↑↑↑↑↑↑↑↑↑↑↑↑↑↑↑↑↑↑↑↑↑↑↑↑↑↑↑↑↑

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

        // ✅ Mark group as fully spawned if all loaded successfully
        if (allSpawned)
        {
            spawnedIDs[fullKey] = -1;
            SetButtonColor(button, true);
            Debug.Log($"✅ Fully spawned organ group: {organGroup.organName}");
        }
        else
        {
            SetButtonColor(button, false);
            Debug.Log($"🟡 Partially spawned organ group: {organGroup.organName}");
        }
    }



    // ---------------------------------------------------------------------
    // 🧩 TOGGLE: Individual Organ Part
    // ---------------------------------------------------------------------
    void ToggleOrganPart(OrganGroupData organGroup, OrganPartData part, Button button)
    {
        var key = (organGroup.organName, part.organPartName);

        // 🔻 Delete existing
        if (spawnedIDs.ContainsKey(key))
        {
            int id = spawnedIDs[key];
            objectManager.RemoveCTObject(id);
            spawnedIDs.Remove(key);
            SetButtonColor(button, false);
            Debug.Log($"🗑️ Removed part: {organGroup.organName}/{part.organPartName}");
            return;
        }

        // 🔺 Spawn new
        int newID = -1;

        // ✅ CASE 1: Runtime-loaded file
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
        // ✅ CASE 2: Preloaded prefab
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
        }
    }


    

    // ---------------------------------------------------------------------
    // 🔹 My Models Section (unchanged)
    // ---------------------------------------------------------------------
    public void PopulateUIFromRuntimeLoadDirect()
    {
        foreach (Transform child in dynamicContentContainer)
            Destroy(child.gameObject);

        GameObject ctModelRoot = GameObject.Find("CT_Model");

        if (ctModelRoot != null && ctModelRoot.transform.childCount > 0)
        {
            GameObject fullButtonGO = Instantiate(organButtonPrefab, dynamicContentContainer);
            TextMeshProUGUI fullLabel = fullButtonGO.GetComponentInChildren<TextMeshProUGUI>();
            if (fullLabel != null) fullLabel.text = "Toggle Full Scan";

            Button fullButton = fullButtonGO.GetComponent<Button>();
            GameObject rootObject = ctModelRoot;

            SetButtonColor(fullButton, rootObject.activeSelf);

            fullButton.onClick.AddListener(() =>
            {
                rootObject.SetActive(!rootObject.activeSelf);
                SetButtonColor(fullButton, rootObject.activeSelf);
            });

            foreach (Transform partTransform in ctModelRoot.transform)
            {
                if (partTransform.GetComponent<CTRowHolder>() == null)
                    continue;

                GameObject partButtonGO = Instantiate(organButtonPrefab, dynamicContentContainer);
                TextMeshProUGUI partLabel = partButtonGO.GetComponentInChildren<TextMeshProUGUI>();
                if (partLabel != null) partLabel.text = partTransform.name;

                Button partButton = partButtonGO.GetComponent<Button>();
                GameObject partGO = partTransform.gameObject;

                SetButtonColor(partButton, partGO.activeSelf);

                partButton.onClick.AddListener(() =>
                {
                    partGO.SetActive(!partGO.activeSelf);
                    SetButtonColor(partButton, partGO.activeSelf);
                });
            }
        }
        else
        {
            Debug.Log("No runtime CT models found to populate the library.");
        }
    }
}
