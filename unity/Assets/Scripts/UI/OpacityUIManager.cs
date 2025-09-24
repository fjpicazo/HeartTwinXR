using UnityEngine;
using UnityEngine.UI;
using TMPro;
using System.Collections.Generic;

public class OpacityUIManager : MonoBehaviour
{
    public GameObject targetRootObject;   // The RootObject containing all ct model objects
    public GameObject originalRowPrefab;  // For top-level models
    public GameObject subRowPrefab;       // For sub-objects
    public Transform contentPanel;        // ScrollView Content object
    public Material opaqueMaterial;
    public Material transparentMaterial;

     // Dictionary to map model objects -> their UI slider
     private Dictionary<Transform, Slider> objectToSlider = new Dictionary<Transform, Slider>();


    void Start()
    {
        // Loop through root children and create rows
        foreach (Transform child in targetRootObject.transform)
        {
            CreateOriginalRow(child);
        }
    }


    //Creates a new row in the UI for a top-level object.
    public void CreateOriginalRow(Transform child)
    {
        GameObject row = Instantiate(originalRowPrefab, contentPanel);

        // Set label text
        TextMeshProUGUI label = row.transform.Find("MainControls/Label").GetComponent<TextMeshProUGUI>();
        label.text = child.name;

        Slider slider = row.transform.Find("MainControls/OpacitySlider").GetComponent<Slider>();
        Renderer rend = child.GetComponentInChildren<Renderer>();
        Button button = row.transform.Find("MainControls/IsolateButton").GetComponent<Button>();

        Transform thisChild = child;
        Renderer thisRend = rend;
        Slider thisSlider = slider;

        // Save mapping
        objectToSlider[thisChild] = thisSlider;

        // === SLIDER HANDLER ===
        thisSlider.onValueChanged.AddListener(opacity =>
        {
            if (thisRend != null)
            {
                if (opacity < 1f && thisRend.sharedMaterial != transparentMaterial)
                {
                    thisRend.sharedMaterial = new Material(transparentMaterial);
                }
                else if (opacity >= 1f && thisRend.sharedMaterial != opaqueMaterial)
                {
                    thisRend.sharedMaterial = new Material(opaqueMaterial);
                }

                Material mat = thisRend.material;
                Color c = mat.color;
                c.a = opacity;
                mat.color = c;

                thisChild.gameObject.SetActive(opacity > 0f);
            }
        });

        // === ISOLATE BUTTON HANDLER ===
        button.onClick.AddListener(() =>
        {
            foreach (Transform newChild in targetRootObject.transform)
            {
                if (objectToSlider.TryGetValue(newChild, out Slider otherSlider))
                {
                    if (newChild == thisChild)
                        otherSlider.value = 1f;
                    else
                        otherSlider.value = 0f;
                }
            }
        });
    }


    //Resets all models to be fully opaque.
    public void ResetAll()
    {
        foreach (Transform child in contentPanel.transform)
        {
            Slider slider = child.Find("MainControls/OpacitySlider")?.GetComponent<Slider>();
            if (slider != null)
                slider.value = 1f;
        }
    }
}