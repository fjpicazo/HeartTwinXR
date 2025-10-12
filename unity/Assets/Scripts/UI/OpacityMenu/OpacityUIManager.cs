using UnityEngine;
using UnityEngine.UI;
using TMPro;
using System.Collections.Generic;
using System.Collections;

public class OpacityUIManager : MonoBehaviour
{
    public GameObject targetRootObject;
    public GameObject originalRowPrefab;
    public GameObject subRowPrefab;
    public Transform contentPanel;

    private Dictionary<Transform, Slider> objectToSlider = new Dictionary<Transform, Slider>();
    private Dictionary<Transform, GameObject> objectToSubRow = new Dictionary<Transform, GameObject>();

    // -------------------------------------------------------------------
    // Create Rows
    // -------------------------------------------------------------------
    public Transform CreateOriginalRow(Transform child)
    {
        GameObject row = Instantiate(originalRowPrefab, contentPanel);
        row.name = child.name + "_UIRow";

        // Label setup
        TextMeshProUGUI label = row.transform.Find("MainControls/Label")?.GetComponent<TextMeshProUGUI>();
        if (label != null) label.text = child.name;

        Slider slider = row.transform.Find("MainControls/OpacitySlider")?.GetComponent<Slider>();
        Button button = row.transform.Find("MainControls/IsolateButton")?.GetComponent<Button>();
        Transform subMenu = row.transform.Find("SubMenu");

        Renderer rend = child.GetComponentInChildren<Renderer>();

        objectToSlider[child] = slider;

        // === Slider listener ===
        slider.onValueChanged.AddListener(opacity =>
        {
            ApplyOpacity(child, rend, opacity);
            foreach (Transform subRow in subMenu)
            {
                Slider subSlider = subRow.Find("OpacitySlider")?.GetComponent<Slider>();
                if (subSlider != null)
                    subSlider.value = opacity;
            }
        });

        // === Isolate button ===
        button.onClick.AddListener(() =>
        {
            foreach (Transform rowT in contentPanel)
            {
                Slider rowSlider = rowT.Find("MainControls/OpacitySlider")?.GetComponent<Slider>();
                bool isTargetRow = (rowSlider == objectToSlider[child]);
                if (rowSlider != null)
                    rowSlider.value = isTargetRow ? 1f : 0f;

                Transform subMenuT = rowT.Find("SubMenu");
                if (subMenuT != null)
                {
                    foreach (Transform subRow in subMenuT)
                    {
                        Slider subSlider = subRow.Find("OpacitySlider")?.GetComponent<Slider>();
                        if (subSlider != null)
                            subSlider.value = isTargetRow ? 1f : 0f;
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

        GameObject subRow = Instantiate(subRowPrefab, subMenu);
        subRow.name = subChild.name + "_SubUI";

        TextMeshProUGUI label = subRow.transform.Find("Label")?.GetComponent<TextMeshProUGUI>();
        if (label != null) label.text = subChild.name;

        Slider slider = subRow.transform.Find("OpacitySlider")?.GetComponent<Slider>();
        Renderer rend = subChild.GetComponentInChildren<Renderer>();

        objectToSlider[subChild] = slider;
        objectToSubRow[subChild] = subRow;

        slider.onValueChanged.AddListener(opacity => ApplyOpacity(subChild, rend, opacity));

        Button subIsolateButton = subRow.transform.Find("IsolateButton")?.GetComponent<Button>();
        if (subIsolateButton != null)
        {
            subIsolateButton.onClick.AddListener(() =>
            {
                foreach (Transform parentRow in contentPanel)
                {
                    Slider parentSlider = parentRow.Find("MainControls/OpacitySlider")?.GetComponent<Slider>();
                    bool isParentOfTarget = (subRow.transform.parent == parentRow.Find("SubMenu"));

                    if (parentSlider != null)
                        parentSlider.value = isParentOfTarget ? 1f : 0f;

                    Transform subMenuT = parentRow.Find("SubMenu");
                    if (subMenuT != null)
                    {
                        foreach (Transform siblingSub in subMenuT)
                        {
                            Slider siblingSlider = siblingSub.Find("OpacitySlider")?.GetComponent<Slider>();
                            if (siblingSlider != null)
                                siblingSlider.value = (siblingSub == subRow) ? 1f : 0f;
                        }
                    }
                }

                if (objectToSlider.TryGetValue(subChild, out Slider targetSlider))
                    targetSlider.value = 1f;
            });
        }

        if (wasEmpty)
        {
            Transform mainControls = subMenu.parent.Find("MainControls");
            Button openButton = mainControls?.Find("OpenSubMenuContainer/OpenSubMenuButton")?.GetComponent<Button>();
            if (openButton != null)
                openButton.gameObject.SetActive(true);
        }
    }

    // -------------------------------------------------------------------
    // Deletion
    // -------------------------------------------------------------------

    /// <summary>Removes an entire main CT row and all its subrows.</summary>
    public void DeleteOriginalRow(Transform ctTransform)
    {
        if (ctTransform == null) return;

        if (objectToSlider.ContainsKey(ctTransform))
            objectToSlider.Remove(ctTransform);

        // Find its UI row by matching the label
        foreach (Transform row in contentPanel)
        {
            TextMeshProUGUI label = row.Find("MainControls/Label")?.GetComponent<TextMeshProUGUI>();
            if (label != null && label.text == ctTransform.name)
            {
                Destroy(row.gameObject);
                break;
            }
        }
    }

    /// <summary>Removes a single subrow entry and updates the parent submenu state.</summary>
    public void DeleteSubRow(Transform subChild, Transform subMenu)
    {
        if (subChild == null || subMenu == null)
            return;

        if (objectToSubRow.TryGetValue(subChild, out GameObject row))
        {
            Destroy(row);
            objectToSubRow.Remove(subChild);
        }

        if (objectToSlider.ContainsKey(subChild))
            objectToSlider.Remove(subChild);

        StartCoroutine(CheckIfSubMenuEmptyNextFrame(subMenu));
    }

    private IEnumerator CheckIfSubMenuEmptyNextFrame(Transform subMenu)
    {
        yield return null;
        if (subMenu.childCount == 0)
        {
            Transform mainControls = subMenu.parent.Find("MainControls");
            Button openButton = mainControls?.Find("OpenSubMenuContainer/OpenSubMenuButton")?.GetComponent<Button>();
            if (openButton != null)
                openButton.gameObject.SetActive(false);

            subMenu.gameObject.SetActive(false);
        }
    }

    // -------------------------------------------------------------------
    // Opacity
    // -------------------------------------------------------------------
    private void ApplyOpacity(Transform obj, Renderer rend, float opacity)
    {
        if (obj.GetComponent<DisabledBySlice>() != null)
            return;

        if (rend != null && rend.sharedMaterial != null)
        {
            Material mat = rend.material;

            if (opacity < 1f)
                SetMaterialMode(mat, true);
            else
                SetMaterialMode(mat, false);

            Color c = mat.color;
            c.a = opacity;
            mat.color = c;

            obj.gameObject.SetActive(opacity > 0f);
        }
    }

    public static void SetMaterialMode(Material mat, bool transparent)
    {
        if (transparent)
        {
            mat.SetFloat("_Surface", 1);
            mat.SetFloat("_Mode", 3);
            mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            mat.SetInt("_ZWrite", 0);
            mat.EnableKeyword("_ALPHABLEND_ON");
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
        }
        else
        {
            mat.SetFloat("_Surface", 0);
            mat.SetFloat("_Mode", 0);
            mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.One);
            mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.Zero);
            mat.SetInt("_ZWrite", 1);
            mat.DisableKeyword("_ALPHABLEND_ON");
            mat.renderQueue = -1;
        }
    }

    public void ResetAll()
    {
        foreach (var kvp in objectToSlider)
            kvp.Value.value = 1f;
    }
}
