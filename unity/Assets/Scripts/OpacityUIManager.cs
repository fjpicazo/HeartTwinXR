using UnityEngine;
using UnityEngine.UI;
using TMPro; // If using TextMeshPro
using System.Collections.Generic;

public class OpacityUIManager : MonoBehaviour
{
    public GameObject targetFolder; // The folder containing all objects
    public GameObject rowPrefab; // The prefab with label + slider
    public Transform contentPanel; // ScrollView Content object
    public Material opaqueMaterial;
    public Material transparentMaterial;

    void Start()
    {
        foreach (Transform child in targetFolder.transform)
        {
            GameObject row = Instantiate(rowPrefab, contentPanel);

            // Set label
            TextMeshProUGUI label = row.transform.Find("Label").GetComponent<TextMeshProUGUI>();
            label.text = child.name;

            // Set slider
            Slider slider = row.transform.Find("OpacitySlider").GetComponent<Slider>();
            Renderer rend = child.GetComponentInChildren<Renderer>();
            Material mat = rend != null ? rend.material : null;

            if (mat != null)
            {
                slider.onValueChanged.AddListener(opacity =>
                {
                    if (rend != null)
                    {
                        // Switch material if needed
                        if (opacity < 1f && rend.sharedMaterial != transparentMaterial)
                        {
                            rend.sharedMaterial = new Material(transparentMaterial);
                        }
                        else if (opacity >= 1f && rend.sharedMaterial != opaqueMaterial)
                        {
                            rend.sharedMaterial = new Material(opaqueMaterial);
                        }

                        // Set opacity if using transparent material
                        Material mat = rend.material;
                        Color c = mat.color;
                        c.a = opacity;
                        mat.color = c;

                        rend.enabled = opacity > 0f;
                    }
                });
            }
            else
            {
                slider.interactable = false;
                label.text += " (No Renderer)";
            }
        }
    }
}