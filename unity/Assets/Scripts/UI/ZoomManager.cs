using UnityEngine;
using UnityEngine.UI;

public class ZoomManager : MonoBehaviour
{
    [Header("Assign in Inspector")]
    public Slider scaleSlider; // Drag your slider here
    public Transform targetObject; // The object you want to scale

    [Header("Scale Settings")]
    public float minScale = 0.01f;
    public float maxScale = 0.1f;
    public float startingScale = 0.05f;

    private void Start()
    {
        if (scaleSlider != null)
        {
            // Listen for changes
            scaleSlider.onValueChanged.AddListener(OnSliderValueChanged);

            // Ensure slider goes from 0 to 1
            scaleSlider.minValue = 0;
            scaleSlider.maxValue = 1;
            scaleSlider.value = (startingScale - minScale) / (maxScale - minScale);

 
        }
    }

    private void OnSliderValueChanged(float value)
    {
        // Lerp between min and max scale
        float scale = Mathf.Lerp(minScale, maxScale, value);
        targetObject.localScale = new Vector3(scale, scale, scale);
    }

    public void ResetScale()
    {
        if (scaleSlider != null)
        {
            scaleSlider.value = (startingScale - minScale) / (maxScale - minScale);; // Reset slider to starting scale
        }
    }
}