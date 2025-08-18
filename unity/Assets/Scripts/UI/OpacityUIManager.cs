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
            row.name = child.name; // So contentPanel.Find(child.name) works

            //gets row label
            TextMeshProUGUI label = row.transform.Find("Label").GetComponent<TextMeshProUGUI>();
            label.text = child.name;

            Slider slider = row.transform.Find("OpacitySlider").GetComponent<Slider>();
            Renderer rend = child.GetComponentInChildren<Renderer>();
            Material mat = rend != null ? rend.material : null;
            Button button = row.transform.Find("IsolateButton").GetComponent<Button>();


            Transform thisChild = child;
            Renderer thisRend = rend;
            Slider thisSlider = slider;

            
            //makes slider control opacity when its moved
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

                    thisRend.enabled = opacity > 0f;
                }
            });
            
      
            //makes button 
            button.onClick.AddListener(() =>
            {
                foreach (Transform newChild in targetFolder.transform)
                {
                    Transform rowToUpdate = contentPanel.Find(newChild.name);
                    Slider otherSlider = rowToUpdate.Find("OpacitySlider")?.GetComponent<Slider>();

                    //checks if the row is the one the button is on
                    //if it is it will set the slider to 1 and make the respective model opaque
                    //if it isnt it will set the slider to 0 and make the respective model transparent
                    if(newChild == thisChild)
                    {
                        otherSlider.value = 1f;
                    }
                    else
                    {
                        otherSlider.value = 0f;
                    }
                    
                }
            });
        }
    }


    //resets model to be fully opaque
    public void ResetAll()
    {
        foreach(Transform child in contentPanel.transform)
        {
            Slider slider = child.Find("OpacitySlider")?.GetComponent<Slider>();
            slider.value = 1f; 
        }
    }
}