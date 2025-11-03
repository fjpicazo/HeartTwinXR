using UnityEngine;
using UnityEngine.UI;
using TMPro; // Use TextMeshPro!

public class Windowing_UI_Controller : MonoBehaviour
{
    [Header("Main Library")]
    [Tooltip("Drag your CTDataMaterialLibrary here")]
    [SerializeField] private CTDataMaterialLibrary materialLibrary;

    [Header("Level Controls")]
    [SerializeField] private Slider levelSlider;
    [SerializeField] private TextMeshProUGUI levelValueText;
    
    [Header("Width Controls")]
    [SerializeField] private Slider widthSlider;
    [SerializeField] private TextMeshProUGUI widthValueText;

    private void Start()
    {
        if (materialLibrary == null)
        {
            Debug.LogError("Windowing_UI_Controller: Material Library is not assigned!");
            return;
        }

        // --- Hook up listeners ---
        levelSlider.onValueChanged.AddListener(OnLevelSliderChanged);
        widthSlider.onValueChanged.AddListener(OnWidthSliderChanged);

        // --- Set initial state ---
        // --- MODIFIED ---
        // Get the default values from the library, which is the "source of truth"
        levelSlider.value = materialLibrary.CurrentLevel;
        widthSlider.value = materialLibrary.CurrentWidth;

        // Update text to match initial values
        OnLevelSliderChanged(levelSlider.value);
        OnWidthSliderChanged(widthSlider.value);
    }

    /// <summary>
    /// This is called by the Level Slider's event.
    /// </summary>
    public void OnLevelSliderChanged(float newValue)
    {
        // 1. Update the Text
        if (levelValueText != null)
        {
            levelValueText.text = newValue.ToString("F0");
        }
        
        // 2. Tell the material library to update all applicators
        // --- MODIFIED ---
        if (materialLibrary != null)
        {
            materialLibrary.SetLevel(newValue);
        }
    }
    
    /// <summary>
    /// This is called by the Width Slider's event.
    /// </summary>
    public void OnWidthSliderChanged(float newValue)
    {
        // 1. Update the Text
        if (widthValueText != null)
        {
            widthValueText.text = newValue.ToString("F0");
        }
        
        // 2. Tell the material library to update all applicators
        // --- MODIFIED ---
        if (materialLibrary != null)
        {
            materialLibrary.SetWidth(newValue);
        }
    }

    // --------------------------------------------------------------------
    // --- PRESET BUTTONS ---
    // (These are unchanged and correct)
    // --------------------------------------------------------------------
    
    public void OnPresetBoneClicked()
    {
        materialLibrary.SetPresetOnAll_Bone();
        UpdateSlidersFromPresets();
    }

    public void OnPresetLungsClicked()
    {
        materialLibrary.SetPresetOnAll_Lungs();
        UpdateSlidersFromPresets();
    }

    public void OnPresetSoftTissueClicked()
    {
        materialLibrary.SetPresetOnAll_SoftTissue();
        UpdateSlidersFromPresets();
    }

    /// <summary>
    /// This makes the sliders "snap" to the preset
    /// values, which in turn updates the text fields.
    /// </summary>
    private void UpdateSlidersFromPresets()
    {
        // --- MODIFIED ---
        // Read the new values from the library
        if (materialLibrary != null)
        {
            levelSlider.SetValueWithoutNotify(materialLibrary.CurrentLevel);
            widthSlider.SetValueWithoutNotify(materialLibrary.CurrentWidth);
            
            // Manually update the text fields
            levelValueText.text = materialLibrary.CurrentLevel.ToString("F0");
            widthValueText.text = materialLibrary.CurrentWidth.ToString("F0");
        }
    }
}