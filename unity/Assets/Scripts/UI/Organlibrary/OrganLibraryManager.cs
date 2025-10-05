using UnityEngine;
using UnityEngine.UI;
using TMPro;

public class OrganLibraryManager : MonoBehaviour
{
    [Header("Library Data Sets")]
    public OrganLibraryData uploadedLibrary;
    public OrganLibraryData preloadedLibrary;
    public OrganLibraryData highResLibrary;

    [Header("UI")]
    public GameObject organButtonPrefab;
    public Transform dynamicContentContainer; // Parent for dynamically created organ buttons (Content panel)
    public Button uploadedButton;              // top-level category buttons (assigned to 'My Models')
    public Button preloadedButton;
    public Button highResButton;

    [Header("Object Controller")]
    public CTObjectManager objectManager;

    private OrganLibraryData currentLibrary;

    void Start()
    {
        if (preloadedButton != null)
            preloadedButton.onClick.AddListener(() => PopulateUI(preloadedLibrary));

        if (highResButton != null)
            highResButton.onClick.AddListener(() => PopulateUI(highResLibrary));

        // CRITICAL: Link 'My Models' (uploadedButton) to the dynamic loading method
        if (uploadedButton != null)
            uploadedButton.onClick.AddListener(() => PopulateUIFromRuntimeLoadDirect());
    }

    // Helper function to apply color based on the active state
    private void SetButtonColor(Button button, bool isActive)
    {
        ColorBlock colors = button.colors;

        // Define your colors (These are example colors)
        Color normalColor = new Color32(255, 255, 255, 255);
        Color activeColor = new Color32(100, 200, 255, 255);

        colors.normalColor = isActive ? activeColor : normalColor;
        colors.highlightedColor = isActive ? activeColor : normalColor;
        colors.pressedColor = isActive ? activeColor : normalColor;

        button.colors = colors;
    }

    public void PopulateUI(OrganLibraryData library)
    {
        foreach (Transform child in dynamicContentContainer)
            Destroy(child.gameObject);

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
            groupButton.onClick.AddListener(() => ExpandOrganGroup(organGroup, groupButtonGO.transform));
        }
    }

    // This method is called when 'My Models' is clicked.
    public void PopulateUIFromRuntimeLoadDirect()
    {
        foreach (Transform child in dynamicContentContainer)
            Destroy(child.gameObject);

        GameObject ctModelRoot = GameObject.Find("CT_Model");

        if (ctModelRoot != null && ctModelRoot.transform.childCount > 0)
        {
            // === STEP 1: ADD 'TOGGLE FULL SCAN' BUTTON ===
            GameObject fullButtonGO = Instantiate(organButtonPrefab, dynamicContentContainer);
            TextMeshProUGUI fullLabel = fullButtonGO.GetComponentInChildren<TextMeshProUGUI>();
            if (fullLabel != null) fullLabel.text = "Toggle Full Scan";

            Button fullButton = fullButtonGO.GetComponent<Button>();
            GameObject rootObject = ctModelRoot;

            // Set initial color
            SetButtonColor(fullButton, rootObject.activeSelf);

            fullButton.onClick.AddListener(() =>
            {
                rootObject.SetActive(!rootObject.activeSelf); // Toggle the object
                SetButtonColor(fullButton, rootObject.activeSelf); // Update button color
            });


            // === STEP 2: ADD EACH INDIVIDUAL PART AS A TOGGLE BUTTON ===
            foreach (Transform partTransform in ctModelRoot.transform)
            {
                if (partTransform.GetComponent<CTRowHolder>() == null)
                    continue;

                GameObject partButtonGO = Instantiate(organButtonPrefab, dynamicContentContainer);

                TextMeshProUGUI partLabel = partButtonGO.GetComponentInChildren<TextMeshProUGUI>();
                if (partLabel != null) partLabel.text = partTransform.name;

                Button partButton = partButtonGO.GetComponent<Button>();
                GameObject partGO = partTransform.gameObject;

                // Set initial color
                SetButtonColor(partButton, partGO.activeSelf);

                partButton.onClick.AddListener(() =>
                {
                    partGO.SetActive(!partGO.activeSelf); // Toggle the object
                    SetButtonColor(partButton, partGO.activeSelf); // Update button color
                });
            }
        }
        else
        {
            Debug.Log("No runtime CT models found to populate the library.");
        }
    }


    void ExpandOrganGroup(OrganGroupData organGroup, Transform parentButton)
    {
        Debug.Log($"Expanding organ group: {organGroup.organName}");

        foreach (Transform child in dynamicContentContainer)
            Destroy(child.gameObject);

        GameObject fullButtonGO = Instantiate(organButtonPrefab, dynamicContentContainer);
        TextMeshProUGUI fullLabel = fullButtonGO.GetComponentInChildren<TextMeshProUGUI>();
        if (fullLabel != null) fullLabel.text = organGroup.organName + " (Full Model)";

        Button fullButton = fullButtonGO.GetComponent<Button>();
        fullButton.onClick.AddListener(() => SpawnFullOrgan(organGroup));

        foreach (OrganPartData part in organGroup.parts)
        {
            GameObject partButtonGO = Instantiate(organButtonPrefab, dynamicContentContainer);

            TextMeshProUGUI partLabel = partButtonGO.GetComponentInChildren<TextMeshProUGUI>();
            if (partLabel != null) partLabel.text = part.organPartName;

            Button partButton = partButtonGO.GetComponent<Button>();
            partButton.onClick.AddListener(() => SpawnOrganPart(organGroup, part));
        }
    }

    void SpawnFullOrgan(OrganGroupData organGroup)
    {
        Debug.Log($"Spawning full model of: {organGroup.organName}");

        foreach (OrganPartData part in organGroup.parts)
        {
            if (part.organPartPrefab != null)
            {
                GameObject instance = objectManager.SpawnCTPrefab(part.organPartPrefab);
                instance.name = part.organPartName;

                OrganDataReference reference = instance.GetComponent<OrganDataReference>();
                if (reference == null) reference = instance.AddComponent<OrganDataReference>();

                reference.partData = part;
                reference.groupData = organGroup;
            }
        }
    }

    void SpawnOrganPart(OrganGroupData organGroup, OrganPartData part)
    {
        Debug.Log($"Spawning organ part: {part.organPartName}");

        if (part.organPartPrefab != null)
        {
            GameObject instance = objectManager.SpawnCTPrefab(part.organPartPrefab);
            instance.name = part.organPartName;

            OrganDataReference reference = instance.GetComponent<OrganDataReference>();
            if (reference == null) reference = instance.AddComponent<OrganDataReference>();

            reference.partData = part;
            reference.groupData = organGroup;
        }
        else
        {
            Debug.LogWarning($"Missing prefab for organ part: {part.organPartName}");
        }
    }
}