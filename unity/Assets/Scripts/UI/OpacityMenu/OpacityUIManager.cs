using UnityEngine;
using UnityEngine.UI;
using TMPro;
using System.Collections.Generic;
using System.Collections;

public class OpacityUIManager : MonoBehaviour
{
    public GameObject targetRootObject;   // The RootObject containing all ct model objects
    public GameObject originalRowPrefab;  // For top-level models
    public GameObject subRowPrefab;       // For sub-objects
    public Transform contentPanel;        // ScrollView Content object

    // Dictionary to map model objects -> their UI slider
    private Dictionary<Transform, Slider> objectToSlider = new Dictionary<Transform, Slider>();
    // Map model object -> its UI row GameObject
    private Dictionary<Transform, GameObject> objectToSubRow = new Dictionary<Transform, GameObject>();
   
    // Creates a new row in the UI for a top-level object.
    public Transform CreateOriginalRow(Transform child)
    {
        GameObject row = Instantiate(originalRowPrefab, contentPanel);

        // Set label text
        TextMeshProUGUI label = row.transform.Find("MainControls/Label").GetComponent<TextMeshProUGUI>();
        label.text = child.name;

        Slider slider = row.transform.Find("MainControls/OpacitySlider").GetComponent<Slider>();
        Renderer rend = child.GetComponentInChildren<Renderer>();
        Button button = row.transform.Find("MainControls/IsolateButton").GetComponent<Button>();

        Transform subMenu = row.transform.Find("SubMenu");

        Transform thisChild = child;
        Renderer thisRend = rend;
        Slider thisSlider = slider;

        // Save mapping
        objectToSlider[thisChild] = thisSlider;

        // === SLIDER HANDLER (TOP-LEVEL) ===
        thisSlider.onValueChanged.AddListener(opacity =>
        {
            ApplyOpacity(thisChild, thisRend, opacity);

            // Cascade to sub-rows in the submenu
            foreach (Transform subRow in subMenu)
            {
                Slider subSlider = subRow.Find("OpacitySlider")?.GetComponent<Slider>();
                if (subSlider != null)
                {
                    subSlider.value = opacity; // triggers sub-slider handler
                }
            }
        });

        // === ISOLATE BUTTON HANDLER ===
        button.onClick.AddListener(() =>
        {
            // Loop through all top-level rows in the content panel
            foreach (Transform row in contentPanel)
            {
                // Get the main slider of this row
                Slider rowSlider = row.Find("MainControls/OpacitySlider")?.GetComponent<Slider>();
                bool isTargetRow = (rowSlider == objectToSlider[thisChild]);

                if (rowSlider != null)
                    rowSlider.value = isTargetRow ? 1f : 0f;

                // Loop through sub-rows if any
                Transform subMenu = row.Find("SubMenu");
                if (subMenu != null)
                {
                    foreach (Transform subRow in subMenu)
                    {
                        Slider subSlider = subRow.Find("OpacitySlider")?.GetComponent<Slider>();
                        if (subSlider != null)
                        {
                            // Show only if this is the target row, hide others
                            subSlider.value = isTargetRow ? 1f : 0f;
                        }
                    }
                }
            }
        });
        return subMenu;
    }
    

    public void CreateSubRow(Transform subChild, Transform subMenu)
    {
        if (subMenu == null || subChild == null)
            return;

        bool wasEmpty = subMenu.childCount == 0;

        // Instantiate the subrow under the submenu
        GameObject subRow = Instantiate(subRowPrefab, subMenu);
        subRow.name = subChild.name;

        // Set label
        TextMeshProUGUI label = subRow.transform.Find("Label")?.GetComponent<TextMeshProUGUI>();
        if (label != null)
            label.text = subChild.name;

        // Get slider
        Slider slider = subRow.transform.Find("OpacitySlider")?.GetComponent<Slider>();
        if (slider == null)
            return;

        // Get renderer of subChild
        Renderer rend = subChild.GetComponentInChildren<Renderer>();

        // Save mappings
        objectToSlider[subChild] = slider;
        objectToSubRow[subChild] = subRow;

        // Add slider handler
        slider.onValueChanged.AddListener(opacity =>
        {
            ApplyOpacity(subChild, rend, opacity);
        });

        // === ISOLATE BUTTON HANDLER (SUB-OBJECT) ===
        Button subIsolateButton = subRow.transform.Find("IsolateButton")?.GetComponent<Button>();

        subIsolateButton.onClick.AddListener(() =>
        {
            foreach (Transform parentRow in contentPanel)
            {
                // Find the main parent slider
                Slider parentSlider = parentRow.Find("MainControls/OpacitySlider")?.GetComponent<Slider>();

                // Is this the parent of the clicked subRow?
                bool isParentOfTarget = (subRow.transform.parent == parentRow.Find("SubMenu"));

                if (parentSlider != null)
                    parentSlider.value = isParentOfTarget ? 1f : 0f;

                // Handle sub-rows
                Transform subMenuTransform = parentRow.Find("SubMenu");
                if (subMenuTransform != null)
                {
                    foreach (Transform siblingSub in subMenuTransform)
                    {
                        Slider siblingSlider = siblingSub.Find("OpacitySlider")?.GetComponent<Slider>();
                        if (siblingSlider != null)
                            siblingSlider.value = (siblingSub == subRow) ? 1f : 0f;
                    }
                }
            }

            // 🔥 Explicitly force the clicked sub-row’s object visible
            if (objectToSlider.TryGetValue(subChild, out Slider targetSlider))
            {
                targetSlider.value = 1f;
            }
        });


        // Enable OpenSubMenuButton if this is the first subrow
        if (wasEmpty)
        {
            Transform mainControls = subMenu.parent.Find("MainControls");
            Button openButton = mainControls?.Find("OpenSubMenuContainer/OpenSubMenuButton")?.GetComponent<Button>();
            if (openButton != null)
                openButton.gameObject.SetActive(true);
        }
    }

    public void DeleteSubRow(Transform subChild, Transform subMenu)
    {
        if (subChild == null || subMenu == null)
            return;

        // Destroy the UI row if it exists
        if (objectToSubRow.TryGetValue(subChild, out GameObject row))
        {
            Destroy(row);
            objectToSubRow.Remove(subChild);
        }

        // Clean up slider mapping
        if (objectToSlider.ContainsKey(subChild))
            objectToSlider.Remove(subChild);

        // Check if submenu is now empty and disable it and the expand submenu button if so
        StartCoroutine(CheckIfSubMenuEmptyNextFrame(subMenu));
    }
    
    // Waits one frame then checks if submenu is empty, if so disables it and its open button
    private IEnumerator CheckIfSubMenuEmptyNextFrame(Transform subMenu)
    {
        yield return null; // wait one frame
        if (subMenu.childCount == 0)
        {
            Transform mainControls = subMenu.parent.Find("MainControls");
            Button openButton = mainControls?.Find("OpenSubMenuContainer/OpenSubMenuButton")?.GetComponent<Button>();
            if (openButton != null)
                openButton.gameObject.SetActive(false);

            subMenu.gameObject.SetActive(false);
        }
    }


    private void ApplyOpacity(Transform obj, Renderer rend, float opacity)
    {
        if (obj.GetComponent<DisabledBySlice>() != null)
            return;

        if (rend != null && rend.sharedMaterial != null)
        {
            Material mat = rend.material;

            // Toggle mode depending on opacity
            if (opacity < 1f)
                SetMaterialMode(mat, true);  // transparent
            else
                SetMaterialMode(mat, false); // opaque

            // Apply alpha
            Color c = mat.color;
            c.a = opacity;
            mat.color = c;

            obj.gameObject.SetActive(opacity > 0f);
        }
    }

    // Sets the material to either transparent or opaque mode
    public static void SetMaterialMode(Material mat, bool transparent)
{
    if (transparent)
    {
        // Transparent mode
        mat.SetFloat("_Surface", 1); // URP Lit shader keyword
        mat.SetFloat("_Mode", 3);    // Built-in Standard shader (3 = Transparent)
        mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
        mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
        mat.SetInt("_ZWrite", 0);
        mat.EnableKeyword("_ALPHABLEND_ON");
        mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
    }
    else
    {
        // Opaque mode
        mat.SetFloat("_Surface", 0);
        mat.SetFloat("_Mode", 0); // Standard shader (0 = Opaque)
        mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.One);
        mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.Zero);
        mat.SetInt("_ZWrite", 1);
        mat.DisableKeyword("_ALPHABLEND_ON");
        mat.renderQueue = -1;
    }
}


    // Resets all models to be fully opaque.
    public void ResetAll()
    {
        foreach (var kvp in objectToSlider)
        {
            kvp.Value.value = 1f;
        }
    }
}
